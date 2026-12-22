using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using Fika.Core.Main.Players;
using Fika.Core.Modding;
using Fika.Core.Modding.Events;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.LiteNetLib.Utils;
using UnityEngine;

namespace AimDodge;

internal static class FikaCameraLink
{
    private const byte ProtocolVersion = AimDodgePacket.ProtocolVersion;
    private const int V2HelloMaxAttempts = 3;
    private const float V2HelloInterval = 1f;
    private const float HelloInterval = 3f;
    private const int HelloMaxAttempts = 5;
    private const float AckInterval = 1f;
    private const float CameraSendMinInterval = 0.016f;
    private const float DiagInterval = 5f;

    private static FikaServer _server;
    private static FikaClient _client;
    private static bool _initialized;
    private static int _protocol;
    private static bool _capsSynced;
    private static int _v2HelloAttempts;
    private static float _nextV2HelloAt;
    private static int _helloAttempts;
    private static float _nextHelloAt;
    private static float _nextSendAt;
    private static float _nextDiagAt;
    private static int _sentCount;
    private static int _recvCount;
    private static float _nextWarnAt;
    private static int _prevCameraId;
    private static float _prevCameraAt;
    private static Quaternion _prevCameraRotation;
    private static float _cameraYawSpeed;
    private static readonly Dictionary<NetPeer, float> NextAckAt = new();
    private static readonly Dictionary<NetPeer, byte> PeerCaps = new();
    private static readonly NetDataWriter Writer = new(true, 64);
    private static readonly NetPacketProcessor WriteProcessor = new();

    internal static bool IsV2Active => _client != null && _protocol == 2;
    internal static float CurrentCameraYawSpeed => _cameraYawSpeed;

    internal static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        FikaClientPrediction.Initialize();
        FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerCreatedEvent>(OnManagerCreated);
        FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerDestroyedEvent>(OnManagerDestroyed);
        FikaEventDispatcher.SubscribeEvent<PeerDisconnectedEvent>(OnPeerDisconnected);
    }

    private static void OnPeerDisconnected(PeerDisconnectedEvent e)
    {
        if (e?.Peer == null) return;
        PeerCaps.Remove(e.Peer);
        NextAckAt.Remove(e.Peer);
    }

    private static void OnManagerCreated(FikaNetworkManagerCreatedEvent e)
    {
        try
        {
            if (e.Manager is FikaServer server)
            {
                _server = server;
                NextAckAt.Clear();
                PeerCaps.Clear();
                server.RegisterPacket<AimCameraPacket, NetPeer>(OnServerPacket);
                server.RegisterPacket<AimDodgePacket, NetPeer>(OnServerDodgePacket);
                FikaAdapter.AuthorityStateChanged = OnAuthorityStateChanged;
                FikaAdapter.DeferRemoteColdStart = ShouldDeferRemoteColdStart;
                Plugin.Log.LogInfo("[AimDodge] Fika camera-aim sync ready on host (protocol 2, legacy protocol 1).");
            }
            else if (e.Manager is FikaClient client)
            {
                _client = client;
                ResetClientHandshake();
                client.RegisterPacket<AimCameraPacket>(OnClientPacket);
                client.RegisterPacket<AimDodgePacket>(OnClientDodgePacket);
                FikaAdapter.ClientCameraTick = TickClient;
                FikaAdapter.ClientCapabilityChanged = NotifyCapabilityChanged;
                FikaClientPrediction.OnNetworkReady();
                Plugin.Log.LogInfo("[AimDodge] Fika camera-aim sync ready on client (protocol 2, legacy protocol 1).");
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("[AimDodge] Fika camera-aim init failed: " + ex.Message);
        }
    }

    private static void OnManagerDestroyed(FikaNetworkManagerDestroyedEvent e)
    {
        if (ReferenceEquals(e.Manager, _server))
        {
            _server = null;
            NextAckAt.Clear();
            PeerCaps.Clear();
            FikaAdapter.AuthorityStateChanged = null;
            FikaAdapter.DeferRemoteColdStart = null;
        }
        if (ReferenceEquals(e.Manager, _client))
        {
            _client = null;
            _protocol = 0;
            FikaAdapter.ClientCameraTick = null;
            FikaAdapter.ClientCapabilityChanged = null;
            FikaClientPrediction.OnNetworkDestroyed();
        }
    }

    private static void ResetClientHandshake()
    {
        _protocol = 0;
        _capsSynced = false;
        _v2HelloAttempts = 0;
        _nextV2HelloAt = 0f;
        _helloAttempts = 0;
        _nextHelloAt = 0f;
        _nextSendAt = 0f;
        _nextDiagAt = 0f;
        _sentCount = 0;
        _prevCameraId = 0;
        _prevCameraAt = 0f;
        _cameraYawSpeed = 0f;
    }

    private static void OnServerPacket(AimCameraPacket packet, NetPeer peer)
    {
        try
        {
            if (peer == null || packet.Version != AimCameraPacket.ProtocolVersion) return;
            if (packet.Kind == AimCameraPacket.KindHello)
            {
                float now = Time.time;
                if (!NextAckAt.TryGetValue(peer, out var next) || now >= next)
                {
                    NextAckAt[peer] = now + AckInterval;
                    SendAck(peer);
                }
                return;
            }
            if (packet.Kind != AimCameraPacket.KindCamera) return;
            var sender = peer.Player;
            if (sender == null || sender.IsAI) return;
            if (!RemoteAimView.TryCreate(packet.Origin,
                    new Quaternion(packet.RotX, packet.RotY, packet.RotZ, packet.RotW),
                    packet.Proj00, packet.Proj11, packet.YawSpeed, out var view)) return;
            FikaAdapter.StoreRemoteView(sender, view);
            _recvCount++;
            AimDodgeRuntime.OnRemoteViewArrived(sender, view, !IsPredictionPeer(peer));
            if (Plugin.Instance != null && Plugin.Instance.DebugLog && Time.time >= _nextDiagAt)
            {
                _nextDiagAt = Time.time + DiagInterval;
                Plugin.Log.LogInfo($"[AimDodge] fika-camera-recv samples={_recvCount} yawSpeed={view.YawSpeed:0.0} proj={view.Proj00:0.00},{view.Proj11:0.00}.");
            }
        }
        catch (Exception ex)
        {
            if (Plugin.Instance != null && Plugin.Instance.DebugLog && Time.time >= _nextWarnAt)
            {
                _nextWarnAt = Time.time + DiagInterval;
                Plugin.Log.LogWarning("[AimDodge] Fika camera packet failed: " + ex.Message);
            }
        }
    }

    private static void OnServerDodgePacket(AimDodgePacket packet, NetPeer peer)
    {
        try
        {
            if (peer == null || packet.Version != ProtocolVersion) return;
            if (packet.Kind == AimDodgePacket.KindHello)
            {
                PeerCaps[peer] = packet.Caps;
                SendDodgeAck(peer);
                string who = peer.Player != null ? peer.Player.ProfileId : "unassigned";
                Plugin.Log.LogInfo($"[AimDodge] Fika v2 handshake from {who}; caps={packet.Caps} prediction={((packet.Caps & AimDodgePacket.CapPrediction) != 0)}.");
                return;
            }
            if (packet.Kind != AimDodgePacket.KindIntent) return;
            if (!PeerCaps.ContainsKey(peer)) return;
            var sender = peer.Player;
            if (sender == null || sender.IsAI) return;
            if (!RemoteAimView.TryCreate(packet.Origin,
                    new Quaternion(packet.RotX, packet.RotY, packet.RotZ, packet.RotW),
                    packet.Proj00, packet.Proj11, packet.YawSpeed, out var view)) return;
            FikaAdapter.StoreRemoteView(sender, view);
            RemoteIntentResult result = default;
            if (TryFindBotByNetId(packet.BotNetId, out var bot))
            {
                var shotPosition = new Vector3(packet.ShotPosX, packet.ShotPosY, packet.ShotPosZ);
                var shotDirection = new Vector3(packet.ShotDirX, packet.ShotDirY, packet.ShotDirZ);
                result = AimDodgeRuntime.HandleRemoteIntent(sender, bot, view,
                    (DodgeKind)packet.DodgeKindValue, packet.TiltDir, packet.LeanDir,
                    packet.FireSeconds, packet.Seq, shotPosition, shotDirection, packet.FireSeconds > 0f);
            }
            var response = new AimDodgePacket
            {
                Version = ProtocolVersion,
                Kind = AimDodgePacket.KindResult,
                BotNetId = packet.BotNetId,
                Seq = packet.Seq,
                DodgeKindValue = (byte)result.Kind,
                TiltDir = (sbyte)result.TiltDirection,
                LeanDir = (sbyte)result.LeanDirection,
                FireSeconds = packet.FireSeconds,
                Flags = (byte)((result.AppliedExact ? AimDodgePacket.FlagAccepted : 0)
                    | (result.Contested ? AimDodgePacket.FlagContested : 0)
                    | (result.HostActive ? AimDodgePacket.FlagHostActive : 0))
            };
            if (_server != null)
                _server.SendDataToPeer(ref response, DeliveryMethod.ReliableOrdered, peer);
            if (Plugin.Instance != null && Plugin.Instance.DebugLog)
                Plugin.Log.LogInfo($"[AimDodge] fika-intent t={Time.time:0.000} sender={sender.ProfileId} netId={packet.BotNetId} seq={packet.Seq} reqKind={(DodgeKind)packet.DodgeKindValue} reqTilt={packet.TiltDir} reqLean={packet.LeanDir} fire={packet.FireSeconds:0.00} shot={packet.FireSeconds > 0f} -> valid={result.Valid} accepted={result.AppliedExact} hostActive={result.HostActive} hostKind={result.Kind} hostTilt={result.TiltDirection} hostLean={result.LeanDirection} contested={result.Contested}.");
        }
        catch (Exception ex)
        {
            if (Plugin.Instance != null && Plugin.Instance.DebugLog && Time.time >= _nextWarnAt)
            {
                _nextWarnAt = Time.time + DiagInterval;
                Plugin.Log.LogWarning("[AimDodge] Fika dodge packet failed: " + ex.Message);
            }
        }
    }

    private static void OnAuthorityStateChanged(int botNetId, int kindValue, int tiltDirection,
        int leanDirection, bool contested, int seq)
    {
        if (_server == null || PeerCaps.Count == 0) return;
        var packet = new AimDodgePacket
        {
            Version = ProtocolVersion,
            Kind = AimDodgePacket.KindEvent,
            BotNetId = botNetId,
            Seq = seq,
            DodgeKindValue = (byte)kindValue,
            TiltDir = (sbyte)tiltDirection,
            LeanDir = (sbyte)leanDirection,
            Flags = (byte)(contested ? AimDodgePacket.FlagContested : 0)
        };
        if (Plugin.Instance != null && Plugin.Instance.DebugLog)
            Plugin.Log.LogInfo($"[AimDodge] authority-event t={Time.time:0.000} netId={botNetId} seq={seq} kind={(DodgeKind)kindValue} tilt={tiltDirection} lean={leanDirection} contested={contested} peers={PeerCaps.Count}.");
        try
        {
            foreach (var peer in PeerCaps.Keys)
            {
                try { _server.SendDataToPeer(ref packet, DeliveryMethod.ReliableOrdered, peer); }
                catch { }
            }
        }
        catch
        {
        }
    }

    private static void OnClientPacket(AimCameraPacket packet)
    {
        if (packet.Version == AimCameraPacket.ProtocolVersion && packet.Kind == AimCameraPacket.KindAck
            && _protocol == 0)
        {
            _protocol = 1;
            Plugin.Log.LogInfo("[AimDodge] Fika camera-aim sync: host accepted legacy protocol 1.");
        }
    }

    private static void OnClientDodgePacket(AimDodgePacket packet)
    {
        if (packet.Version != ProtocolVersion) return;
        if (packet.Kind == AimDodgePacket.KindAck)
        {
            if (_protocol != 2)
            {
                _protocol = 2;
                _capsSynced = false;
                Plugin.Log.LogInfo("[AimDodge] Fika camera-aim sync: host accepted protocol 2.");
            }
            return;
        }
        if (_protocol != 2) return;
        var kind = (DodgeKind)packet.DodgeKindValue;
        bool contested = (packet.Flags & AimDodgePacket.FlagContested) != 0;
        if (packet.Kind == AimDodgePacket.KindEvent)
        {
            if (Plugin.Instance != null && Plugin.Instance.DebugLog)
                Plugin.Log.LogInfo($"[AimDodge] fika-event-recv t={Time.time:0.000} netId={packet.BotNetId} seq={packet.Seq} kind={kind} tilt={packet.TiltDir} lean={packet.LeanDir} contested={contested}.");
            FikaClientPrediction.OnHostEvent(packet.BotNetId, kind, packet.TiltDir, packet.LeanDir, contested);
        }
        else if (packet.Kind == AimDodgePacket.KindResult)
        {
            bool accepted = (packet.Flags & AimDodgePacket.FlagAccepted) != 0;
            bool hostActive = (packet.Flags & AimDodgePacket.FlagHostActive) != 0;
            if (Plugin.Instance != null && Plugin.Instance.DebugLog)
                Plugin.Log.LogInfo($"[AimDodge] fika-result-recv t={Time.time:0.000} netId={packet.BotNetId} seq={packet.Seq} kind={kind} tilt={packet.TiltDir} lean={packet.LeanDir} accepted={accepted} hostActive={hostActive} contested={contested}.");
            FikaClientPrediction.OnHostResult(packet.Seq, packet.BotNetId, kind, packet.TiltDir,
                packet.LeanDir, accepted, hostActive, contested);
        }
    }

    private static void SendAck(NetPeer peer)
    {
        var packet = default(AimCameraPacket);
        packet.Version = AimCameraPacket.ProtocolVersion;
        packet.Kind = AimCameraPacket.KindAck;
        Writer.Reset();
        Writer.PutEnum(NetworkUtils.EPacketType.Serializable);
        WriteProcessor.WriteNetSerializable(Writer, ref packet);
        peer.Send(Writer.AsReadOnlySpan(), DeliveryMethod.ReliableOrdered);
    }

    private static void SendDodgeAck(NetPeer peer)
    {
        if (_server == null) return;
        var ack = new AimDodgePacket { Version = ProtocolVersion, Kind = AimDodgePacket.KindAck };
        try { _server.SendDataToPeer(ref ack, DeliveryMethod.ReliableOrdered, peer); }
        catch { }
    }

    private static void SendHello()
    {
        if (_client == null) return;
        var packet = default(AimCameraPacket);
        packet.Version = AimCameraPacket.ProtocolVersion;
        packet.Kind = AimCameraPacket.KindHello;
        _client.SendData<AimCameraPacket>(ref packet, DeliveryMethod.ReliableOrdered, false);
    }

    private static void SendDodgeHello()
    {
        if (_client == null) return;
        var packet = new AimDodgePacket
        {
            Version = ProtocolVersion,
            Kind = AimDodgePacket.KindHello,
            Caps = (byte)(Plugin.Instance != null && Plugin.Instance.FikaClientPredictionEnabled
                ? AimDodgePacket.CapPrediction : 0)
        };
        _client.SendData<AimDodgePacket>(ref packet, DeliveryMethod.ReliableOrdered, false);
    }

    internal static void NotifyCapabilityChanged()
    {
        if (_client == null) return;
        if (_protocol == 2)
        {
            _capsSynced = true;
            SendDodgeHello();
        }
    }

    internal static bool SendIntentPacket(ref AimDodgePacket packet)
    {
        var client = _client;
        if (client == null || _protocol != 2) return false;
        try
        {
            client.SendData<AimDodgePacket>(ref packet, DeliveryMethod.ReliableOrdered, false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static bool TryFindFikaPlayer(int netId, out Player player)
    {
        player = null;
        var world = Singleton<GameWorld>.Instance;
        var list = world?.AllAlivePlayersList;
        if (list != null)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var candidate = list[i];
                if (candidate is FikaPlayer fika && fika.NetId == netId)
                {
                    player = candidate;
                    return true;
                }
            }
        }
        var manager = Singleton<IFikaNetworkManager>.Instance;
        var observed = manager?.ObservedPlayers;
        if (observed != null)
        {
            for (int i = 0; i < observed.Count; i++)
            {
                var candidate = observed[i];
                if (candidate != null && candidate.NetId == netId)
                {
                    player = candidate;
                    return true;
                }
            }
        }
        return false;
    }

    private static bool TryFindBotByNetId(int netId, out BotOwner bot)
    {
        bot = null;
        if (!TryFindFikaPlayer(netId, out var player)) return false;
        if (player == null || !player.IsAI) return false;
        var owner = player.AIData?.BotOwner ?? player.GetComponent<BotOwner>();
        if (owner == null || owner.IsDead) return false;
        bot = owner;
        return true;
    }

    private static bool IsPredictionPeer(NetPeer peer)
    {
        return peer != null && PeerCaps.TryGetValue(peer, out var caps)
            && (caps & AimDodgePacket.CapPrediction) != 0;
    }

    private static bool ShouldDeferRemoteColdStart(Player player)
    {
        if (PeerCaps.Count == 0 || player == null) return false;
        foreach (var pair in PeerCaps)
        {
            if ((pair.Value & AimDodgePacket.CapPrediction) == 0) continue;
            var peerPlayer = pair.Key.Player;
            if (peerPlayer == null) continue;
            if (ReferenceEquals(peerPlayer, player)) return true;
            if (FikaAdapter.TryGetNetId(peerPlayer, out int peerNetId)
                && FikaAdapter.TryGetNetId(player, out int playerNetId) && peerNetId == playerNetId)
                return true;
        }
        return false;
    }

    private static void TickClient()
    {
        var client = _client;
        if (client == null || Plugin.Instance == null || !Plugin.Instance.Enabled) return;
        float now = Time.time;
        if (_protocol == 0)
        {
            if (_v2HelloAttempts < V2HelloMaxAttempts)
            {
                if (now < _nextV2HelloAt) return;
                if (client.ServerConnection == null)
                {
                    _nextV2HelloAt = now + 0.25f;
                    return;
                }
                _nextV2HelloAt = now + V2HelloInterval;
                _v2HelloAttempts++;
                SendDodgeHello();
                if (Plugin.Instance.DebugLog)
                    Plugin.Log.LogInfo($"[AimDodge] fika-hello-send protocol=2 attempt={_v2HelloAttempts} prediction={Plugin.Instance.FikaClientPredictionEnabled}.");
                if (_v2HelloAttempts == V2HelloMaxAttempts) _nextHelloAt = now;
                return;
            }
            if (_helloAttempts < HelloMaxAttempts)
            {
                if (now < _nextHelloAt) return;
                if (client.ServerConnection == null)
                {
                    _nextHelloAt = now + 0.5f;
                    return;
                }
                _nextHelloAt = now + HelloInterval;
                _helloAttempts++;
                SendHello();
                if (Plugin.Instance.DebugLog)
                    Plugin.Log.LogInfo($"[AimDodge] fika-hello-send legacy attempt={_helloAttempts}.");
                if (_helloAttempts == HelloMaxAttempts)
                {
                    Plugin.Log.LogWarning("[AimDodge] Fika camera-aim sync: host did not answer; keeping the older aim sync (update AimDodge on the host).");
                }
            }
            return;
        }

        if (_protocol == 2)
        {
            if (!_capsSynced)
            {
                _capsSynced = true;
                SendDodgeHello();
            }
            FikaClientPrediction.Tick(now, true);
        }

        var world = Singleton<GameWorld>.Instance;
        var player = world?.MainPlayer;
        if (player == null || player.IsAI) return;
        var health = player.HealthController;
        if (health == null || !health.IsAlive) return;
        var camera = AimScanner.GetCamera(player);
        if (camera == null) return;
        var cameraTransform = camera.transform;
        var rotation = cameraTransform.rotation;
        UpdateCameraYaw(camera, rotation, now);
        if (now < _nextSendAt) return;
        _nextSendAt = now + Mathf.Max(CameraSendMinInterval, Plugin.Instance.ScanInterval * 0.5f);
        var projectionMatrix = camera.projectionMatrix;
        var packet = default(AimCameraPacket);
        packet.Version = AimCameraPacket.ProtocolVersion;
        packet.Kind = AimCameraPacket.KindCamera;
        packet.Origin = cameraTransform.position;
        packet.RotX = rotation.x;
        packet.RotY = rotation.y;
        packet.RotZ = rotation.z;
        packet.RotW = rotation.w;
        packet.Proj00 = projectionMatrix.m00;
        packet.Proj11 = projectionMatrix.m11;
        packet.YawSpeed = _cameraYawSpeed;
        if (!RemoteAimView.TryCreate(packet.Origin, rotation, packet.Proj00, packet.Proj11,
                packet.YawSpeed, out _))
        {
            if (now >= _nextWarnAt)
            {
                _nextWarnAt = now + DiagInterval;
                Plugin.Log.LogWarning($"[AimDodge] Fika camera sample rejected (proj={packet.Proj00:0.000},{packet.Proj11:0.000}).");
            }
            return;
        }
        client.SendData<AimCameraPacket>(ref packet, DeliveryMethod.Sequenced, false);
        _sentCount++;
        if (Plugin.Instance.DebugLog && now >= _nextDiagAt)
        {
            _nextDiagAt = now + DiagInterval;
            Plugin.Log.LogInfo($"[AimDodge] fika-camera-send samples={_sentCount} yawSpeed={_cameraYawSpeed:0.0} proj={packet.Proj00:0.00},{packet.Proj11:0.00}.");
        }
    }

    private static void UpdateCameraYaw(Camera camera, Quaternion rotation, float now)
    {
        int instanceId = camera.GetInstanceID();
        float elapsed = now - _prevCameraAt;
        if (instanceId != _prevCameraId || elapsed <= 0f || elapsed > 0.25f)
        {
            _prevCameraId = instanceId;
            _prevCameraAt = now;
            _prevCameraRotation = rotation;
            _cameraYawSpeed = 0f;
        }
        else if (elapsed >= 0.008333334f)
        {
            _cameraYawSpeed = DodgePolicy.CalculateCameraYawSpeed(_prevCameraRotation, rotation, elapsed);
            _prevCameraRotation = rotation;
            _prevCameraAt = now;
        }
    }
}
