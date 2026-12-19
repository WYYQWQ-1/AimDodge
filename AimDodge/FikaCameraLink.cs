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
    private const byte ProtocolVersion = AimCameraPacket.ProtocolVersion;
    private const float HelloInterval = 3f;
    private const int HelloMaxAttempts = 5;
    private const float AckInterval = 1f;
    private const float CameraSendMinInterval = 0.016f;
    private const float DiagInterval = 5f;

    private static FikaServer _server;
    private static FikaClient _client;
    private static bool _initialized;
    private static bool _hostAck;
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
    private static readonly NetDataWriter Writer = new(true, 64);
    private static readonly NetPacketProcessor WriteProcessor = new();

    internal static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerCreatedEvent>(OnManagerCreated);
        FikaEventDispatcher.SubscribeEvent<FikaNetworkManagerDestroyedEvent>(OnManagerDestroyed);
    }

    private static void OnManagerCreated(FikaNetworkManagerCreatedEvent e)
    {
        try
        {
            if (e.Manager is FikaServer server)
            {
                _server = server;
                NextAckAt.Clear();
                server.RegisterPacket<AimCameraPacket, NetPeer>(OnServerPacket);
                Plugin.Log.LogInfo("[AimDodge] Fika camera-aim sync ready on host (protocol 1).");
            }
            else if (e.Manager is FikaClient client)
            {
                _client = client;
                _hostAck = false;
                _helloAttempts = 0;
                _nextHelloAt = 0f;
                _nextSendAt = 0f;
                _nextDiagAt = 0f;
                _sentCount = 0;
                _prevCameraId = 0;
                _prevCameraAt = 0f;
                _cameraYawSpeed = 0f;
                client.RegisterPacket<AimCameraPacket>(OnClientPacket);
                FikaAdapter.ClientCameraTick = TickClient;
                Plugin.Log.LogInfo("[AimDodge] Fika camera-aim sync ready on client (protocol 1).");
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
        }
        if (ReferenceEquals(e.Manager, _client))
        {
            _client = null;
            _hostAck = false;
            FikaAdapter.ClientCameraTick = null;
        }
    }

    private static void OnServerPacket(AimCameraPacket packet, NetPeer peer)
    {
        try
        {
            if (peer == null || packet.Version != ProtocolVersion) return;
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

    private static void OnClientPacket(AimCameraPacket packet)
    {
        if (packet.Version == ProtocolVersion && packet.Kind == AimCameraPacket.KindAck && !_hostAck)
        {
            _hostAck = true;
            Plugin.Log.LogInfo("[AimDodge] Fika camera-aim sync: host accepted (protocol 1).");
        }
    }

    private static void SendAck(NetPeer peer)
    {
        var packet = default(AimCameraPacket);
        packet.Version = ProtocolVersion;
        packet.Kind = AimCameraPacket.KindAck;
        Writer.Reset();
        Writer.PutEnum(NetworkUtils.EPacketType.Serializable);
        WriteProcessor.WriteNetSerializable(Writer, ref packet);
        peer.Send(Writer.AsReadOnlySpan(), DeliveryMethod.ReliableOrdered);
    }

    private static void SendHello()
    {
        if (_client == null) return;
        var packet = default(AimCameraPacket);
        packet.Version = ProtocolVersion;
        packet.Kind = AimCameraPacket.KindHello;
        _client.SendData<AimCameraPacket>(ref packet, DeliveryMethod.ReliableOrdered, false);
    }

    private static void TickClient()
    {
        var client = _client;
        if (client == null || Plugin.Instance == null || !Plugin.Instance.Enabled) return;
        float now = Time.time;
        if (!_hostAck)
        {
            if (_helloAttempts < HelloMaxAttempts && now >= _nextHelloAt)
            {
                if (client.ServerConnection == null)
                {
                    _nextHelloAt = now + 0.5f;
                    return;
                }
                _nextHelloAt = now + HelloInterval;
                _helloAttempts++;
                SendHello();
                if (_helloAttempts == HelloMaxAttempts)
                {
                    Plugin.Log.LogWarning("[AimDodge] Fika camera-aim sync: host did not answer; keeping the older aim sync (update AimDodge on the host).");
                }
            }
            return;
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
        packet.Version = ProtocolVersion;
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
