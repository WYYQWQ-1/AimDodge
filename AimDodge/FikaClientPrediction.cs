using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using Fika.Core.Main.Players;
using UnityEngine;

namespace AimDodge;

internal static class FikaClientPrediction
{
    private const float ScanRetryCooldown = 0.5f;
    private const float ConfirmTimeout = 0.75f;
    private const float HandoffQuietTime = 0.12f;
    private const float PoseTolerance = 0.06f;
    private const float TiltTolerance = 0.08f;

    private sealed class Prediction
    {
        internal Player Player;
        internal int BotNetId;
        internal DodgeKind Kind;
        internal int TiltDirection;
        internal int LeanDirection;
        internal float StartedAt;
        internal float FireUntil;
        internal float RestorePose;
        internal float MaxPose;
        internal float RestoreTilt;
        internal bool CanTilt;
        internal bool HeadActive;
        internal bool Confirmed;
        internal bool PreviewOnly;
        internal bool Rejected;
        internal bool PoseHandedOff;
        internal bool SnapshotPoseMatched;
        internal bool SnapshotTiltMatched;
        internal float LastPoseSnapshotAt;
        internal float LastTiltSnapshotAt;
        internal float LastDesiredPose;
        internal float LastDesiredTilt;
        internal int Seq;
        internal float SentAt;
        internal Transform OwnedNeck;
        internal BifacialTransform OwnedHead;
        internal Quaternion RestoreNeckRotation;
        internal Quaternion RestoreHeadRotation;
        internal Quaternion AppliedNeckRotation;
        internal Quaternion AppliedHeadRotation;
        internal bool HasAppliedNeckRotation;
        internal bool HasAppliedHeadRotation;
        internal bool HeadCaptured;
        internal float HeadYawAngle;
        internal float HeadRollAngle;
        internal string EndReason = "unknown";
    }

    private readonly struct HostState
    {
        internal HostState(DodgeKind kind, int tiltDirection, int leanDirection)
        {
            Kind = kind;
            TiltDirection = tiltDirection;
            LeanDirection = leanDirection;
        }

        internal DodgeKind Kind { get; }
        internal int TiltDirection { get; }
        internal int LeanDirection { get; }
    }

    private static readonly Dictionary<Player, Prediction> ByPlayer = new();
    private static readonly Dictionary<int, Prediction> ByNetId = new();
    private static readonly Dictionary<int, float> NextPredictAt = new();
    private static readonly Dictionary<int, float> HostActiveUntil = new();
    private static readonly Dictionary<int, HostState> HostStates = new();
    private static readonly List<Prediction> MaintainBuffer = new();
    private static readonly List<Prediction> RemoveBuffer = new();
    private static readonly List<int> ClockPruneBuffer = new();
    private static readonly System.Random Random = new();
    private static bool _initialized;
    private static float _nextScanAt;
    private static int _nextSeq;

    internal static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        FikaAdapter.ClientLocalShot = OnLocalShot;
        FikaAdapter.ClientSnapshotPoseObserved = ObserveSnapshotPose;
        FikaAdapter.ClientSnapshotPoseOverride = OverrideSnapshotPose;
        FikaAdapter.ClientSnapshotTiltOverride = OverrideSnapshotTilt;
        FikaAdapter.ClientHeadBefore = OnHeadBefore;
        FikaAdapter.ClientHeadAfter = OnHeadAfter;
        FikaAdapter.ClientReset = ClearAll;
        ClearAll();
    }

    internal static void OnNetworkReady()
    {
        ClearAll();
        _nextScanAt = 0f;
    }

    internal static void OnNetworkDestroyed()
    {
        ClearAll();
    }

    internal static void Tick(float now, bool v2Active)
    {
        if (!CanPredict() || !v2Active)
        {
            if (ByNetId.Count > 0) ClearAll();
            return;
        }
        PruneClocks(now);
        Maintain(now);
        if (now < _nextScanAt) return;
        _nextScanAt = now + Math.Max(0.016f, Plugin.Instance.ScanInterval);
        TryScan(now);
    }

    internal static void OnHostEvent(int botNetId, DodgeKind kind, int tiltDirection, int leanDirection,
        bool contested)
    {
        if (!CanPredict()) return;
        float now = Time.time;
        if (kind == DodgeKind.None)
        {
            HostActiveUntil.Remove(botNetId);
            HostStates.Remove(botNetId);
            if (ByNetId.TryGetValue(botNetId, out var existing) && existing.Confirmed)
                RemovePrediction(existing, true, contested ? "host-none-contested" : "host-none");
            return;
        }
        HostActiveUntil[botNetId] = now + Math.Max(1.2f, Plugin.Instance.Duration + 2f);
        if (ByNetId.TryGetValue(botNetId, out var prediction))
        {
            HostStates[botNetId] = new HostState(kind, tiltDirection, leanDirection);
            prediction.Confirmed = true;
            if (prediction.Kind != kind || prediction.TiltDirection != tiltDirection
                || prediction.LeanDirection != leanDirection)
                SwitchPrediction(prediction, kind, tiltDirection, leanDirection, now);
            return;
        }
        if (HostStates.TryGetValue(botNetId, out var previousState) && previousState.Kind == kind
            && previousState.TiltDirection == tiltDirection && previousState.LeanDirection == leanDirection)
            return;
        if (!FikaCameraLink.TryFindFikaPlayer(botNetId, out var target)) return;
        if (!IsCandidate(target)) return;
        HostStates[botNetId] = new HostState(kind, tiltDirection, leanDirection);
        BeginPrediction(target, botNetId, kind, tiltDirection, leanDirection, now, fireSeconds: 0f,
            previewOnly: true, confirmed: true);
    }

    internal static void OnHostResult(int seq, int botNetId, DodgeKind kind, int tiltDirection,
        int leanDirection, bool accepted, bool hostActive, bool contested)
    {
        if (!CanPredict()) return;
        float now = Time.time;
        bool hasPrediction = ByNetId.TryGetValue(botNetId, out var prediction);
        if (Plugin.Instance.DebugLog)
        {
            string predText = hasPrediction && prediction != null
                ? $"seq={prediction.Seq},kind={prediction.Kind},confirmed={prediction.Confirmed},sinceSendMs={(prediction.SentAt > 0f ? (now - prediction.SentAt) * 1000f : -1f):0.0}"
                : "none";
            Plugin.Log.LogInfo($"[AimDodge] client-result seq={seq} netId={botNetId} kind={kind} tilt={tiltDirection} lean={leanDirection} accepted={accepted} hostActive={hostActive} contested={contested} pred={predText}.");
        }
        if (!hasPrediction || prediction == null) return;
        if (prediction.Seq != seq) return;
        if (hostActive)
        {
            HostActiveUntil[botNetId] = now + Math.Max(1.2f, Plugin.Instance.Duration + 2f);
            if (kind != DodgeKind.None) HostStates[botNetId] = new HostState(kind, tiltDirection, leanDirection);
            else HostStates.Remove(botNetId);
        }
        else
        {
            HostActiveUntil.Remove(botNetId);
            HostStates.Remove(botNetId);
        }
        if (accepted)
        {
            prediction.Confirmed = true;
            return;
        }
        if (hostActive && kind != DodgeKind.None)
        {
            prediction.Confirmed = true;
            NextPredictAt[botNetId] = now + Math.Max(ScanRetryCooldown, Plugin.Instance.Cooldown);
            if (prediction.Kind != kind || prediction.TiltDirection != tiltDirection
                || prediction.LeanDirection != leanDirection)
                SwitchPrediction(prediction, kind, tiltDirection, leanDirection, now);
            return;
        }
        prediction.Rejected = true;
        NextPredictAt[botNetId] = now + Math.Max(ScanRetryCooldown, Plugin.Instance.Cooldown);
        RemovePrediction(prediction, true, "rejected");
    }

    private static bool CanPredict()
    {
        return _initialized && Plugin.Instance != null && Plugin.Instance.Enabled
            && Plugin.Instance.FikaClientPredictionEnabled
            && FikaAdapter.IsFikaSession && !FikaAdapter.IsAuthority;
    }

    private static void PruneClocks(float now)
    {
        PruneClock(NextPredictAt, now);
        PruneClock(HostActiveUntil, now);
        PruneHostStates();
    }

    private static void PruneHostStates()
    {
        if (HostStates.Count == 0) return;
        ClockPruneBuffer.Clear();
        foreach (var pair in HostStates)
        {
            if (!HostActiveUntil.ContainsKey(pair.Key)) ClockPruneBuffer.Add(pair.Key);
        }
        for (int i = 0; i < ClockPruneBuffer.Count; i++) HostStates.Remove(ClockPruneBuffer[i]);
        ClockPruneBuffer.Clear();
    }

    private static void PruneClock(Dictionary<int, float> clocks, float now)
    {
        if (clocks.Count == 0) return;
        ClockPruneBuffer.Clear();
        foreach (var pair in clocks)
        {
            if (now >= pair.Value) ClockPruneBuffer.Add(pair.Key);
        }
        for (int i = 0; i < ClockPruneBuffer.Count; i++) clocks.Remove(ClockPruneBuffer[i]);
        ClockPruneBuffer.Clear();
    }

    private static bool IsSuppressed(int netId, float now)
    {
        if (HostActiveUntil.TryGetValue(netId, out var active) && now < active) return true;
        if (NextPredictAt.TryGetValue(netId, out var next) && now < next) return true;
        return false;
    }

    private static bool IsCandidate(Player player)
    {
        if (player == null || !(player is FikaPlayer fika) || !fika.IsObservedAI) return false;
        var health = player.HealthController;
        return health != null && health.IsAlive;
    }

    private static bool IsCompatible(Player player)
    {
        if (Plugin.Instance.TestMode) return true;
        var settings = player?.Profile?.Info?.Settings;
        int role = settings == null ? -1 : (int)settings.Role;
        string roleName = settings?.Role.ToString();
        var family = BotCompatibilityPolicy.ClassifyIntegrated(role, false, roleName);
        return Plugin.Instance.CompatibilityOptions.IsEnabled(family);
    }

    private static bool TryGetNetId(Player player, out int netId)
    {
        netId = 0;
        if (!(player is FikaPlayer fika)) return false;
        netId = fika.NetId;
        return true;
    }

    private static void TryScan(float now)
    {
        var world = Singleton<GameWorld>.Instance;
        var localPlayer = world?.MainPlayer;
        if (localPlayer == null || localPlayer.IsAI) return;
        var health = localPlayer.HealthController;
        if (health == null || !health.IsAlive) return;
        var camera = AimScanner.GetCamera(localPlayer);
        if (camera == null) return;
        if (!AimScanner.TryFindClientAimTarget(localPlayer, camera, IsCandidate, out var target, out var observation))
            return;
        if (!IsCompatible(target) || !TryGetNetId(target, out int netId)) return;
        if (ByNetId.ContainsKey(netId) || IsSuppressed(netId, now)) return;
        StartFromLocalScan(target, netId, observation, camera, now);
    }

    private static void StartFromLocalScan(Player target, int netId, AimObservation observation, Camera camera, float now)
    {
        int tiltDirection = Random.Next(2) == 0 ? -1 : 1;
        int leanDirection = 0;
        bool canTilt = DodgeState.CanUseHeadTilt(target);
        bool canLean = DodgeState.CanUseBodyLean(target);
        float maxPose = target.Physical?.MaxPoseLevel ?? 1f;
        float restorePose = Mathf.Clamp(target.PoseLevel, 0f, maxPose);
        DodgeKind kind;
        if (Plugin.Instance.TestMode)
        {
            kind = DodgeKind.Crouch;
        }
        else if (Plugin.Instance.AdaptiveEvasion)
        {
            var decision = DodgePolicy.ChooseAdaptive(observation.Region, observation.ViewportOffset.X, 0f,
                false, canTilt, canLean, tiltDirection, observation.LiveAnchorOffset.X);
            kind = decision.Kind;
            tiltDirection = decision.TiltDirection;
            leanDirection = decision.LeanDirection;
        }
        else
        {
            kind = DodgePolicy.Choose(Plugin.Instance.Mode, Random.Next(100), canTilt,
                Plugin.Instance.FallbackToCrouch, Plugin.Instance.CrouchChance);
        }
        if (kind == DodgeKind.None) return;
        var prediction = BeginPrediction(target, netId, kind, tiltDirection, leanDirection, now,
            fireSeconds: 0f, previewOnly: false, confirmed: false);
        if (prediction == null) return;
        NextPredictAt[netId] = now + Math.Max(0.5f, Plugin.Instance.Cooldown);
        SendIntent(prediction, camera, now, 0f, default, default, false);
    }

    private static void OnLocalShot(Player player, Ammo ammo, Vector3 shotPosition, Vector3 shotDirection)
    {
        try
        {
            if (!CanPredict() || !FikaCameraLink.IsV2Active) return;
            if (player == null || !player.IsYourPlayer) return;
            if (!Plugin.Instance.FireDodgeAvailable || !Plugin.Instance.EnableFireDodgeBoost) return;
            var health = player.HealthController;
            if (health == null || !health.IsAlive || ammo == null || ammo.InitialSpeed <= 0f
                || shotDirection.sqrMagnitude <= 0.000001f) return;
            float now = Time.time;
            var camera = AimScanner.GetCamera(player);
            if (camera == null) return;
            if (!AimScanner.TryFindClientFireTarget(player, camera, shotPosition, shotDirection,
                    IsCandidate, out var target, out var observation))
            {
                if (!AimScanner.TryFindClientAimTarget(player, camera, IsCandidate, out target, out observation))
                {
                    if (Plugin.Instance.DebugLog)
                        Plugin.Log.LogInfo("[AimDodge] client-fire no-target.");
                    return;
                }
            }
            if (!IsCompatible(target) || !TryGetNetId(target, out int netId)) return;
            float fireSeconds = Plugin.Instance.FireDodgeDuration;
            if (ByNetId.TryGetValue(netId, out var existing))
            {
                existing.FireUntil = Math.Max(existing.FireUntil, now + fireSeconds);
                if (Plugin.Instance.DebugLog)
                    Plugin.Log.LogInfo($"[AimDodge] client-fire refresh netId={netId} kind={existing.Kind} fire={fireSeconds:0.00}.");
                SendIntent(existing, camera, now, fireSeconds, shotPosition, shotDirection, true);
                return;
            }
            if (IsSuppressed(netId, now))
            {
                if (Plugin.Instance.DebugLog)
                    Plugin.Log.LogInfo($"[AimDodge] client-fire suppressed netId={netId}.");
                return;
            }
            bool canTilt = DodgeState.CanUseHeadTilt(target);
            bool canLean = DodgeState.CanUseBodyLean(target);
            float maxPose = target.Physical?.MaxPoseLevel ?? 1f;
            float restorePose = Mathf.Clamp(target.PoseLevel, 0f, maxPose);
            int tiltDirection = Random.Next(2) == 0 ? -1 : 1;
            int leanDirection = 0;
            DodgeKind kind;
            if (Plugin.Instance.TestMode)
            {
                kind = DodgeKind.Crouch;
            }
            else if (Plugin.Instance.EnableQuickCrouch && DodgePolicy.CanPulseQuickCrouch(restorePose, maxPose))
            {
                kind = DodgeKind.QuickCrouch;
                tiltDirection = 0;
            }
            else if (Plugin.Instance.AdaptiveEvasion)
            {
                var decision = DodgePolicy.ChooseAdaptive(observation.Region, observation.ViewportOffset.X, 0f,
                    false, canTilt, canLean, tiltDirection, observation.LiveAnchorOffset.X);
                kind = decision.Kind;
                tiltDirection = decision.TiltDirection;
                leanDirection = decision.LeanDirection;
            }
            else
            {
                kind = DodgePolicy.Choose(Plugin.Instance.Mode, Random.Next(100), canTilt,
                    Plugin.Instance.FallbackToCrouch, Plugin.Instance.CrouchChance);
            }
            if (kind == DodgeKind.None) return;
            var prediction = BeginPrediction(target, netId, kind, tiltDirection, leanDirection, now,
                fireSeconds, previewOnly: false, confirmed: false);
            if (prediction == null) return;
            prediction.FireUntil = now + fireSeconds;
            NextPredictAt[netId] = now + Math.Max(0.5f, Plugin.Instance.Cooldown);
            SendIntent(prediction, camera, now, fireSeconds, shotPosition, shotDirection, true);
        }
        catch (Exception ex)
        {
            if (Plugin.Instance != null && Plugin.Instance.DebugLog)
                Plugin.Log.LogWarning("[AimDodge] client fire intent failed: " + ex.Message);
        }
    }

    private static Prediction BeginPrediction(Player target, int netId, DodgeKind kind, int tiltDirection,
        int leanDirection, float now, float fireSeconds, bool previewOnly, bool confirmed)
    {
        if (target == null || ByNetId.ContainsKey(netId)) return null;
        float maxPose = target.Physical?.MaxPoseLevel ?? 1f;
        float restorePose = Mathf.Clamp(target.PoseLevel, 0f, maxPose);
        float restoreTilt = target.MovementContext != null ? MovementOutput.GetTilt(target.MovementContext) : 0f;
        bool canTilt = DodgeState.CanUseHeadTilt(target);
        var prediction = new Prediction
        {
            Player = target,
            BotNetId = netId,
            Kind = kind,
            TiltDirection = tiltDirection,
            LeanDirection = leanDirection,
            StartedAt = now,
            FireUntil = fireSeconds > 0f ? now + fireSeconds : 0f,
            RestorePose = restorePose,
            MaxPose = maxPose,
            RestoreTilt = restoreTilt,
            CanTilt = canTilt,
            HeadActive = tiltDirection != 0 && canTilt,
            Confirmed = confirmed,
            PreviewOnly = previewOnly,
            LastPoseSnapshotAt = now,
            LastTiltSnapshotAt = now
        };
        prediction.LastDesiredPose = DesiredPose(prediction, now);
        prediction.LastDesiredTilt = DesiredTilt(prediction);
        ByNetId[netId] = prediction;
        ByPlayer[target] = prediction;
        ApplyPose(prediction, now);
        if (Plugin.Instance.DebugLog)
            Plugin.Log.LogInfo($"[AimDodge] client prediction {(previewOnly ? "preview" : "start")} {target.ProfileId} netId={netId} kind={kind} tilt={tiltDirection} lean={leanDirection} confirmed={confirmed} fire={fireSeconds:0.00} t={now:0.000}.");
        return prediction;
    }

    private static void SendIntent(Prediction prediction, Camera camera, float now, float fireSeconds,
        Vector3 shotPosition, Vector3 shotDirection, bool hasShot)
    {
        if (prediction == null || camera == null) return;
        int seq = ++_nextSeq;
        prediction.Seq = seq;
        prediction.SentAt = now;
        var packet = new AimDodgePacket
        {
            Version = AimDodgePacket.ProtocolVersion,
            Kind = AimDodgePacket.KindIntent,
            BotNetId = prediction.BotNetId,
            Seq = seq,
            DodgeKindValue = (byte)prediction.Kind,
            TiltDir = (sbyte)prediction.TiltDirection,
            LeanDir = (sbyte)prediction.LeanDirection,
            FireSeconds = fireSeconds
        };
        var cameraTransform = camera.transform;
        var rotation = cameraTransform.rotation;
        var projection = camera.projectionMatrix;
        var origin = cameraTransform.position;
        packet.Origin = origin;
        packet.RotX = rotation.x;
        packet.RotY = rotation.y;
        packet.RotZ = rotation.z;
        packet.RotW = rotation.w;
        packet.Proj00 = projection.m00;
        packet.Proj11 = projection.m11;
        packet.YawSpeed = FikaCameraLink.CurrentCameraYawSpeed;
        if (hasShot || fireSeconds > 0f)
        {
            packet.ShotPosX = shotPosition.x;
            packet.ShotPosY = shotPosition.y;
            packet.ShotPosZ = shotPosition.z;
            packet.ShotDirX = shotDirection.x;
            packet.ShotDirY = shotDirection.y;
            packet.ShotDirZ = shotDirection.z;
        }
        bool sent = FikaCameraLink.SendIntentPacket(ref packet);
        if (Plugin.Instance.DebugLog)
            Plugin.Log.LogInfo($"[AimDodge] client-intent t={now:0.000} netId={prediction.BotNetId} seq={seq} kind={prediction.Kind} tilt={prediction.TiltDirection} lean={prediction.LeanDirection} fire={fireSeconds:0.00} shot={hasShot} sent={sent}.");
        if (!sent)
        {
            RemovePrediction(prediction, true, "send-failed");
        }
    }

    private static void Maintain(float now)
    {
        if (ByNetId.Count == 0) return;
        MaintainBuffer.Clear();
        foreach (var pair in ByNetId) MaintainBuffer.Add(pair.Value);
        RemoveBuffer.Clear();
        for (int i = 0; i < MaintainBuffer.Count; i++)
        {
            var prediction = MaintainBuffer[i];
            try
            {
                if (!UpdatePrediction(prediction, now)) RemoveBuffer.Add(prediction);
            }
            catch (Exception ex)
            {
                prediction.EndReason = "update-error";
                if (Plugin.Instance != null && Plugin.Instance.DebugLog)
                    Plugin.Log.LogWarning("[AimDodge] client prediction update failed: " + ex.Message);
                RemoveBuffer.Add(prediction);
            }
        }
        for (int i = 0; i < RemoveBuffer.Count; i++) RemovePrediction(RemoveBuffer[i], true);
        RemoveBuffer.Clear();
        MaintainBuffer.Clear();
    }

    private static bool UpdatePrediction(Prediction prediction, float now)
    {
        if (prediction.Rejected)
        {
            prediction.EndReason = "rejected";
            return false;
        }
        if (prediction.Player == null)
        {
            prediction.EndReason = "player-null";
            return false;
        }
        float elapsed = now - prediction.StartedAt;
        if (!prediction.Confirmed)
        {
            if (elapsed > ConfirmTimeout)
            {
                prediction.EndReason = "confirm-timeout";
                return false;
            }
        }
        else if (!HostActiveUntil.TryGetValue(prediction.BotNetId, out var activeUntil) || now > activeUntil)
        {
            prediction.EndReason = "host-expired";
            return false;
        }

        float desiredPose = DesiredPose(prediction, now);
        float desiredTilt = DesiredTilt(prediction);
        if (Math.Abs(desiredPose - prediction.LastDesiredPose) > 0.05f)
        {
            prediction.LastDesiredPose = desiredPose;
            prediction.SnapshotPoseMatched = false;
        }
        if (Math.Abs(desiredTilt - prediction.LastDesiredTilt) > 0.05f)
        {
            prediction.LastDesiredTilt = desiredTilt;
            prediction.SnapshotTiltMatched = false;
        }

        if (prediction.Confirmed && !prediction.PoseHandedOff)
        {
            bool needsPose = NeedsPoseOverride(prediction.Kind);
            bool needsTilt = prediction.LeanDirection != 0;
            bool poseReady = !needsPose || prediction.SnapshotPoseMatched
                || now - prediction.LastPoseSnapshotAt >= HandoffQuietTime;
            bool tiltReady = !needsTilt || prediction.SnapshotTiltMatched
                || now - prediction.LastTiltSnapshotAt >= HandoffQuietTime;
            if (poseReady && tiltReady)
            {
                prediction.PoseHandedOff = true;
                if (Plugin.Instance.DebugLog)
                    Plugin.Log.LogInfo($"[AimDodge] client-handoff netId={prediction.BotNetId} kind={prediction.Kind} head={prediction.HeadActive} poseMatched={prediction.SnapshotPoseMatched} tiltMatched={prediction.SnapshotTiltMatched} elapsed={elapsed:0.000}.");
                if (!prediction.HeadActive)
                {
                    prediction.EndReason = "handoff";
                    return false;
                }
            }
        }
        if (prediction.PoseHandedOff)
        {
            if (!prediction.HeadActive)
            {
                prediction.EndReason = "handoff";
                return false;
            }
        }
        else
        {
            ApplyPose(prediction, now);
        }
        return true;
    }

    private static bool NeedsPoseOverride(DodgeKind kind)
    {
        return kind == DodgeKind.Crouch || kind == DodgeKind.QuickCrouch || kind == DodgeKind.Stand;
    }

    private static float DesiredPose(Prediction prediction, float now)
    {
        if (prediction.PoseHandedOff) return prediction.Player != null ? prediction.Player.PoseLevel : 1f;
        float target;
        if (prediction.Kind == DodgeKind.QuickCrouch)
            target = now - prediction.StartedAt < Plugin.Instance.QuickCrouchDuration ? 0f : 1f;
        else
            target = DodgePolicy.SelectPhysicalPose(prediction.Kind, prediction.RestorePose);
        return Mathf.Min(target, prediction.MaxPose);
    }

    private static float DesiredTilt(Prediction prediction)
    {
        if (prediction.PoseHandedOff) return prediction.RestoreTilt;
        return prediction.LeanDirection != 0
            ? prediction.LeanDirection * Plugin.Instance.BodyLeanAngle
            : prediction.RestoreTilt;
    }

    private static void ApplyPose(Prediction prediction, float now)
    {
        var player = prediction.Player;
        var context = player?.MovementContext;
        if (context == null) return;
        try
        {
            using (PoseWriteGuard.Enter())
            {
                if (!prediction.PoseHandedOff && NeedsPoseOverride(prediction.Kind))
                {
                    float target = DesiredPose(prediction, now);
                    if (Math.Abs(player.PoseLevel - target) >= 0.001f)
                        context.SetPoseLevel(target, false);
                }
                if (!prediction.PoseHandedOff && prediction.LeanDirection != 0)
                    MovementOutput.SetTilt(context, DesiredTilt(prediction));
            }
        }
        catch
        {
        }
    }

    private static void SwitchPrediction(Prediction prediction, DodgeKind kind, int tiltDirection,
        int leanDirection, float now)
    {
        if (prediction.HeadActive && (tiltDirection == 0 || kind == DodgeKind.None))
            RestoreHead(prediction);
        prediction.Kind = kind;
        prediction.TiltDirection = tiltDirection;
        prediction.LeanDirection = leanDirection;
        prediction.HeadActive = tiltDirection != 0 && prediction.CanTilt;
        prediction.PoseHandedOff = false;
        prediction.SnapshotPoseMatched = false;
        prediction.SnapshotTiltMatched = false;
        prediction.LastPoseSnapshotAt = now;
        prediction.LastTiltSnapshotAt = now;
        prediction.LastDesiredPose = DesiredPose(prediction, now);
        prediction.LastDesiredTilt = DesiredTilt(prediction);
        ApplyPose(prediction, now);
        if (Plugin.Instance.DebugLog)
            Plugin.Log.LogInfo($"[AimDodge] client prediction switch {prediction.Player?.ProfileId} netId={prediction.BotNetId} seq={prediction.Seq} kind={kind} tilt={tiltDirection} lean={leanDirection} t={now:0.000}.");
    }

    private static void ObserveSnapshotPose(Player player, float poseLevel)
    {
        if (player == null || !ByPlayer.TryGetValue(player, out var prediction)) return;
        float now = Time.time;
        prediction.LastPoseSnapshotAt = now;
        if (prediction.PoseHandedOff) return;
        float desired = DesiredPose(prediction, now);
        if (Math.Abs(poseLevel - desired) <= PoseTolerance && !prediction.SnapshotPoseMatched)
        {
            prediction.SnapshotPoseMatched = true;
            if (Plugin.Instance.DebugLog)
                Plugin.Log.LogInfo($"[AimDodge] client-snapshot-pose-match netId={prediction.BotNetId} snapshot={poseLevel:0.00} desired={desired:0.00}.");
        }
    }

    private static bool OverrideSnapshotPose(Player player)
    {
        if (player == null || !ByPlayer.TryGetValue(player, out var prediction)) return false;
        if (prediction.PoseHandedOff || !NeedsPoseOverride(prediction.Kind)) return false;
        var context = player.MovementContext;
        if (context == null) return false;
        float target = DesiredPose(prediction, Time.time);
        try
        {
            if (Math.Abs(player.PoseLevel - target) >= 0.001f)
            {
                using (PoseWriteGuard.Enter()) context.SetPoseLevel(target, false);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool OverrideSnapshotTilt(Player player, ref float tilt)
    {
        if (player == null || !ByPlayer.TryGetValue(player, out var prediction)) return false;
        float now = Time.time;
        float snapshot = tilt;
        prediction.LastTiltSnapshotAt = now;
        if (prediction.PoseHandedOff || prediction.LeanDirection == 0) return false;
        float desired = DesiredTilt(prediction);
        if (Math.Abs(snapshot - desired) <= TiltTolerance && !prediction.SnapshotTiltMatched)
        {
            prediction.SnapshotTiltMatched = true;
            if (Plugin.Instance.DebugLog)
                Plugin.Log.LogInfo($"[AimDodge] client-snapshot-tilt-match netId={prediction.BotNetId} snapshot={snapshot:0.00} desired={desired:0.00}.");
        }
        tilt = desired;
        return true;
    }

    private static void OnHeadBefore(Player player)
    {
        if (player == null || !ByPlayer.TryGetValue(player, out var prediction)) return;
        if (!prediction.HeadActive || player.CustomAnimationsAreProcessing)
        {
            prediction.HeadCaptured = false;
            RestoreHead(prediction);
            return;
        }
        prediction.HeadCaptured = false;
        var neck = prediction.HasAppliedNeckRotation ? prediction.OwnedNeck : player.PlayerBones?.Neck;
        var head = prediction.HasAppliedHeadRotation ? prediction.OwnedHead : player.PlayerBones?.Head;
        if (prediction.HasAppliedNeckRotation && neck == null) prediction.HasAppliedNeckRotation = false;
        if (prediction.HasAppliedHeadRotation && (head == null || head.Original == null))
            prediction.HasAppliedHeadRotation = false;
        if (neck != null && prediction.HasAppliedNeckRotation
            && HeadRotationMath.SameRotation(neck.localRotation, prediction.AppliedNeckRotation))
        {
            neck.localRotation = prediction.RestoreNeckRotation;
        }
        else if (neck != null && prediction.HasAppliedNeckRotation)
        {
            prediction.HasAppliedNeckRotation = false;
        }
        if (head?.Original != null && prediction.HasAppliedHeadRotation
            && HeadRotationMath.SameRotation(head.localRotation, prediction.AppliedHeadRotation))
        {
            head.localRotation = prediction.RestoreHeadRotation;
        }
        else if (head?.Original != null && prediction.HasAppliedHeadRotation)
        {
            prediction.HasAppliedHeadRotation = false;
        }
        prediction.HeadCaptured = true;
    }

    private static void OnHeadAfter(Player player)
    {
        if (player == null || !ByPlayer.TryGetValue(player, out var prediction)
            || !prediction.HeadActive || !prediction.HeadCaptured
            || player.CustomAnimationsAreProcessing) return;
        prediction.HeadCaptured = false;
        var neck = player.PlayerBones?.Neck;
        var head = player.PlayerBones?.Head;
        if (neck == null && head?.Original == null) return;
        float delta = Mathf.Clamp(Time.deltaTime, 1f / 240f, 0.1f);
        float blend = 1f - Mathf.Exp(-delta * 14f);
        prediction.HeadYawAngle = Mathf.Lerp(prediction.HeadYawAngle,
            Plugin.Instance.HeadTurnAngle * prediction.TiltDirection, blend);
        prediction.HeadRollAngle = Mathf.Lerp(prediction.HeadRollAngle,
            Plugin.Instance.HeadTiltAngle * DodgePolicy.HeadRollDirection(prediction.TiltDirection), blend);
        bool hasNeck = neck != null;
        bool hasHead = head?.Original != null;
        float neckShare = hasNeck ? (hasHead ? 0.4f : 1f) : 0f;
        float headShare = hasHead ? (hasNeck ? 0.6f : 1f) : 0f;
        float neckYawShare = hasNeck ? (hasHead ? 0.35f : 1f) : 0f;
        float headYawShare = hasHead ? (hasNeck ? 0.65f : 1f) : 0f;
        var neckOffset = Quaternion.Euler(0f, prediction.HeadYawAngle * neckYawShare,
            prediction.HeadRollAngle * neckShare);
        var headOffset = Quaternion.Euler(0f, prediction.HeadYawAngle * headYawShare,
            prediction.HeadRollAngle * headShare);
        if (hasNeck)
        {
            prediction.OwnedNeck = neck;
            prediction.RestoreNeckRotation = neck.localRotation;
            prediction.AppliedNeckRotation = HeadRotationMath.ApplyOffset(prediction.RestoreNeckRotation, neckOffset);
            neck.localRotation = prediction.AppliedNeckRotation;
            prediction.HasAppliedNeckRotation = true;
        }
        if (hasHead)
        {
            prediction.OwnedHead = head;
            prediction.RestoreHeadRotation = head.localRotation;
            prediction.AppliedHeadRotation = HeadRotationMath.ApplyOffset(prediction.RestoreHeadRotation, headOffset);
            head.localRotation = prediction.AppliedHeadRotation;
            prediction.HasAppliedHeadRotation = true;
        }
        Physics.SyncTransforms();
    }

    private static void RestoreHead(Prediction prediction)
    {
        if (prediction == null) return;
        try
        {
            if (prediction.OwnedNeck != null && prediction.HasAppliedNeckRotation
                && HeadRotationMath.SameRotation(prediction.OwnedNeck.localRotation, prediction.AppliedNeckRotation))
                prediction.OwnedNeck.localRotation = prediction.RestoreNeckRotation;
            if (prediction.OwnedHead?.Original != null && prediction.HasAppliedHeadRotation
                && HeadRotationMath.SameRotation(prediction.OwnedHead.localRotation, prediction.AppliedHeadRotation))
                prediction.OwnedHead.localRotation = prediction.RestoreHeadRotation;
        }
        catch
        {
        }
        prediction.HasAppliedNeckRotation = false;
        prediction.HasAppliedHeadRotation = false;
        prediction.OwnedNeck = null;
        prediction.OwnedHead = null;
        prediction.HeadCaptured = false;
    }

    private static void RemovePrediction(Prediction prediction, bool restore, string reason = null)
    {
        if (prediction == null) return;
        if (reason != null) prediction.EndReason = reason;
        if (ByNetId.TryGetValue(prediction.BotNetId, out var current) && ReferenceEquals(current, prediction))
            ByNetId.Remove(prediction.BotNetId);
        if (prediction.Player != null && ByPlayer.TryGetValue(prediction.Player, out var byPlayer)
            && ReferenceEquals(byPlayer, prediction))
            ByPlayer.Remove(prediction.Player);
        if (restore) RestoreHead(prediction);
        if (Plugin.Instance != null && Plugin.Instance.DebugLog)
            Plugin.Log.LogInfo($"[AimDodge] client prediction end {prediction.Player?.ProfileId} netId={prediction.BotNetId} seq={prediction.Seq} kind={prediction.Kind} confirmed={prediction.Confirmed} preview={prediction.PreviewOnly} rejected={prediction.Rejected} reason={prediction.EndReason} elapsed={Time.time - prediction.StartedAt:0.000} handedOff={prediction.PoseHandedOff}.");
    }

    private static void ClearAll()
    {
        if (ByNetId.Count > 0 && Plugin.Instance != null && Plugin.Instance.DebugLog)
            Plugin.Log.LogInfo($"[AimDodge] client prediction clear count={ByNetId.Count}.");
        foreach (var pair in ByNetId) RestoreHead(pair.Value);
        ByNetId.Clear();
        ByPlayer.Clear();
        NextPredictAt.Clear();
        HostActiveUntil.Clear();
        HostStates.Clear();
        MaintainBuffer.Clear();
        RemoveBuffer.Clear();
        ClockPruneBuffer.Clear();
    }
}
