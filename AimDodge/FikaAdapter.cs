using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using UnityEngine;

namespace AimDodge;

internal delegate bool ClientTiltOverrideDelegate(Player player, ref float tilt);

internal static class FikaAdapter
{
    private const double ReflectionRetrySeconds = 2d;
    private const float RemoteViewMaxAge = 0.5f;
    private static Type _backendType;
    private static Type _coopHandlerType;
    private static Type _fikaPlayerType;
    private static PropertyInfo _clientTypeProperty;
    private static PropertyInfo _isServerProperty;
    private static PropertyInfo _isHeadlessProperty;
    private static PropertyInfo _humanPlayersProperty;
    private static FieldInfo _netIdField;
    private static PropertyInfo _netIdProperty;
    private static UnityEngine.Object _coopHandler;
    private static bool _reflectionAttempted;
    private static double _nextReflectionRetry;
    private static bool _fikaPresence;
    private static bool _presenceProbed;
    private static float _nextPresenceProbe;
    private static float _nextCoopPresenceProbe;
    private static bool _coopPresence;
    private static float _nextAimPrune;
    private static readonly Dictionary<Player, AimRotationSample> AimSamples = new();
    private static readonly List<Player> AimSamplePruneBuffer = new();
    private static readonly Dictionary<string, RemoteViewSample> RemoteViews = new();
    private static bool _cameraLinkTried;
    internal static Action ClientCameraTick;
    internal static Action ClientCapabilityChanged;
    internal static Action ClientReset;
    internal static Action<int, int, int, int, bool, int> AuthorityStateChanged;
    internal static Func<Player, bool> DeferRemoteColdStart;
    internal static Action<Player, Ammo, Vector3, Vector3> ClientLocalShot;
    internal static Action<Player, float> ClientSnapshotPoseObserved;
    internal static Func<Player, bool> ClientSnapshotPoseOverride;
    internal static ClientTiltOverrideDelegate ClientSnapshotTiltOverride;
    internal static Action<Player> ClientHeadBefore;
    internal static Action<Player> ClientHeadAfter;

    private sealed class AimRotationSample
    {
        internal Quaternion Rotation;
        internal float At;
    }

    private readonly struct RemoteViewSample
    {
        internal RemoteAimView View { get; }
        internal float ReceivedAt { get; }

        internal RemoteViewSample(RemoteAimView view, float receivedAt)
        {
            View = view;
            ReceivedAt = receivedAt;
        }
    }

    internal static bool IsFikaSession
    {
        get
        {
            if (!TryEnsureReflection())
                return IsFikaPresent();
            try
            {
                object clientType = _clientTypeProperty?.GetValue(null);
                if (clientType == null) return true;
                int value = Convert.ToInt32(clientType);
                bool hasCoopHandler = value == 0 && HasActiveCoopHandler();
                return IsSessionClientType(value, hasCoopHandler);
            }
            catch
            {
                return true;
            }
        }
    }

    internal static bool IsSessionClientType(int clientType, bool hasActiveCoopHandler)
    {
        return clientType != 0 || hasActiveCoopHandler;
    }

    private static bool HasActiveCoopHandler()
    {
        if (_coopHandler != null)
        {
            _coopPresence = true;
            return true;
        }
        float now = Time.realtimeSinceStartup;
        if (now < _nextCoopPresenceProbe) return _coopPresence;
        _nextCoopPresenceProbe = now + 0.5f;
        try
        {
            _coopHandler = UnityEngine.Object.FindObjectOfType(_coopHandlerType);
            _coopPresence = _coopHandler != null;
        }
        catch
        {
            _coopPresence = true;
        }
        return _coopPresence;
    }

    internal static bool IsAuthority
    {
        get
        {
            if (!TryEnsureReflection()) return false;
            return GetBoolean(_isServerProperty);
        }
    }

    internal static bool IsHeadless
    {
        get
        {
            if (!TryEnsureReflection()) return false;
            return GetBoolean(_isHeadlessProperty);
        }
    }

    internal static IList GetHumanPlayers()
    {
        if (!IsAuthority || !TryEnsureReflection()) return null;
        try
        {
            if (_coopHandler == null)
                _coopHandler = UnityEngine.Object.FindObjectOfType(_coopHandlerType);
            if (_coopHandler == null) return null;
            return _humanPlayersProperty?.GetValue(_coopHandler) as IList;
        }
        catch
        {
            _coopHandler = null;
            return null;
        }
    }

    internal static bool TryGetAimRay(Player player, out Vector3 origin, out Quaternion rotation,
        out float yawSpeed)
    {
        origin = default;
        rotation = Quaternion.identity;
        yawSpeed = 0f;
        if (player == null || player.IsAI || player.IsYourPlayer) return false;
        var health = player.HealthController;
        if (health == null || !health.IsAlive) return false;

        var view = player.Rotation;
        if (!IsFinite(view.x) || !IsFinite(view.y)) return false;
        rotation = Quaternion.Euler(view.y, view.x, 0f);
        var head = player.PlayerBones?.Head;
        origin = head?.Original != null
            ? head.position + rotation * new Vector3(0f, 0f, 0.1f)
            : player.Position + new Vector3(0f, 1.6f, 0f);
        if (!IsFinite(origin)) return false;

        float now = Time.time;
        if (AimSamples.TryGetValue(player, out var sample) && sample != null)
        {
            float elapsed = now - sample.At;
            if (elapsed > 0f && elapsed <= 0.25f)
                yawSpeed = DodgePolicy.CalculateCameraYawSpeed(sample.Rotation, rotation, elapsed);
            if (Quaternion.Angle(sample.Rotation, rotation) > 0.01f)
            {
                sample.Rotation = rotation;
                sample.At = now;
            }
        }
        else
        {
            AimSamples[player] = new AimRotationSample { Rotation = rotation, At = now };
        }
        return true;
    }

    internal static void PruneAimSamples(IList humans, float now)
    {
        if (now < _nextAimPrune) return;
        _nextAimPrune = now + 5f;
        AimSamplePruneBuffer.Clear();
        AimSamplePruneBuffer.AddRange(AimSamples.Keys);
        for (int i = 0; i < AimSamplePruneBuffer.Count; i++)
        {
            var player = AimSamplePruneBuffer[i];
            if (player == null || humans == null || !humans.Contains(player))
                AimSamples.Remove(player);
        }
        AimSamplePruneBuffer.Clear();
    }

    internal static void Reset()
    {
        AimSamples.Clear();
        AimSamplePruneBuffer.Clear();
        RemoteViews.Clear();
        _coopHandler = null;
        _nextAimPrune = 0f;
    }

    internal static void StoreRemoteView(Player player, RemoteAimView view)
    {
        if (player == null) return;
        string profileId = player.ProfileId;
        if (string.IsNullOrEmpty(profileId)) return;
        RemoteViews[profileId] = new RemoteViewSample(view, Time.time);
    }

    internal static bool TryGetRemoteView(Player player, out RemoteAimView view)
    {
        view = default;
        if (player == null) return false;
        string profileId = player.ProfileId;
        if (string.IsNullOrEmpty(profileId) || !RemoteViews.TryGetValue(profileId, out var sample)) return false;
        float age = Time.time - sample.ReceivedAt;
        if (age < 0f || age > RemoteViewMaxAge) return false;
        view = sample.View;
        return true;
    }

    internal static void TryInitializeCameraLink()
    {
        if (_cameraLinkTried || !IsFikaPresent()) return;
        _cameraLinkTried = true;
        try
        {
            Type type = typeof(FikaAdapter).Assembly.GetType("AimDodge.FikaCameraLink", throwOnError: false);
            MethodInfo method = type?.GetMethod("Initialize", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            method?.Invoke(null, null);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("[AimDodge] Fika camera sync init failed: " + ex.Message);
        }
    }

    internal static bool TryGetNetId(Player player, out int netId)
    {
        netId = 0;
        if (player == null) return false;
        if (!TryEnsureReflection())
        {
            try
            {
                var field = player.GetType().GetField("NetId", BindingFlags.Instance | BindingFlags.Public);
                if (field != null && field.FieldType == typeof(int))
                {
                    netId = (int)field.GetValue(player);
                    return true;
                }
            }
            catch { }
            return false;
        }
        try
        {
            if (_netIdField != null)
            {
                netId = (int)_netIdField.GetValue(player);
                return true;
            }
            if (_netIdProperty != null)
            {
                netId = Convert.ToInt32(_netIdProperty.GetValue(player));
                return true;
            }
        }
        catch { }
        return false;
    }

    internal static void NotifyAuthorityState(Player botPlayer, DodgeKind kind, int tiltDirection,
        int leanDirection, bool contested, int seq)
    {
        var callback = AuthorityStateChanged;
        if (callback == null || !TryGetNetId(botPlayer, out int botNetId)) return;
        try { callback(botNetId, (int)kind, tiltDirection, leanDirection, contested, seq); }
        catch { }
    }

    internal static bool ShouldDeferRemoteColdStart(Player player)
    {
        var callback = DeferRemoteColdStart;
        if (callback == null || player == null) return false;
        try { return callback(player); }
        catch { return false; }
    }

    internal static void ResetClientPrediction()
    {
        var callback = ClientReset;
        if (callback == null) return;
        try { callback(); }
        catch { }
    }

    internal static void NotifyClientCapabilityChanged()
    {
        var callback = ClientCapabilityChanged;
        if (callback == null) return;
        try { callback(); }
        catch { }
    }

    internal static void NotifyClientLocalShot(Player player, Ammo ammo, Vector3 shotPosition, Vector3 shotDirection)
    {
        var callback = ClientLocalShot;
        if (callback == null) return;
        try { callback(player, ammo, shotPosition, shotDirection); }
        catch { }
    }

    internal static void ObserveClientSnapshotPose(Player player, float poseLevel)
    {
        var callback = ClientSnapshotPoseObserved;
        if (callback == null) return;
        try { callback(player, poseLevel); }
        catch { }
    }

    internal static bool EnforceClientPredictedPose(Player player)
    {
        var callback = ClientSnapshotPoseOverride;
        if (callback == null || player == null) return false;
        try { return callback(player); }
        catch { return false; }
    }

    internal static bool OverrideClientSnapshotTilt(Player player, ref float tilt)
    {
        var callback = ClientSnapshotTiltOverride;
        if (callback == null || player == null) return false;
        try { return callback(player, ref tilt); }
        catch { return false; }
    }

    internal static void NotifyClientHeadBefore(Player player)
    {
        var callback = ClientHeadBefore;
        if (callback == null || player == null) return;
        try { callback(player); }
        catch { }
    }

    internal static void NotifyClientHeadAfter(Player player)
    {
        var callback = ClientHeadAfter;
        if (callback == null || player == null) return;
        try { callback(player); }
        catch { }
    }

    private static bool TryEnsureReflection()
    {
        IsFikaPresent();
        if (_reflectionAttempted && _clientTypeProperty != null && _isServerProperty != null
            && _isHeadlessProperty != null && _humanPlayersProperty != null) return true;
        double now = Time.realtimeSinceStartup;
        if (_reflectionAttempted && now < _nextReflectionRetry) return false;
        _reflectionAttempted = true;
        _nextReflectionRetry = now + ReflectionRetrySeconds;
        try
        {
            _backendType ??= Type.GetType("Fika.Core.Main.Utils.FikaBackendUtils, Fika.Core", throwOnError: false);
            _coopHandlerType ??= Type.GetType("Fika.Core.Main.Components.CoopHandler, Fika.Core", throwOnError: false);
            _fikaPlayerType ??= Type.GetType("Fika.Core.Main.Players.FikaPlayer, Fika.Core", throwOnError: false);
            if (_fikaPlayerType != null)
            {
                _netIdField ??= _fikaPlayerType.GetField("NetId", BindingFlags.Instance | BindingFlags.Public);
                _netIdProperty ??= _fikaPlayerType.GetProperty("NetId", BindingFlags.Instance | BindingFlags.Public);
            }
            if (_backendType == null || _coopHandlerType == null) return false;
            _clientTypeProperty ??= _backendType.GetProperty("ClientType", BindingFlags.Public | BindingFlags.Static);
            _isServerProperty ??= _backendType.GetProperty("IsServer", BindingFlags.Public | BindingFlags.Static);
            _isHeadlessProperty ??= _backendType.GetProperty("IsHeadless", BindingFlags.Public | BindingFlags.Static);
            _humanPlayersProperty ??= _coopHandlerType.GetProperty("HumanPlayers", BindingFlags.Public | BindingFlags.Instance);
            return _clientTypeProperty != null && _isServerProperty != null
                && _isHeadlessProperty != null && _humanPlayersProperty != null;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsFikaPresent()
    {
        if (_fikaPresence) return true;
        if (!_presenceProbed || Time.realtimeSinceStartup >= _nextPresenceProbe)
        {
            _presenceProbed = true;
            _nextPresenceProbe = Time.realtimeSinceStartup + 5f;
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                var name = assemblies[i].GetName().Name;
                if (name != null && name.StartsWith("Fika", StringComparison.OrdinalIgnoreCase))
                {
                    _fikaPresence = true;
                    break;
                }
            }
        }
        return _fikaPresence;
    }

    private static bool GetBoolean(PropertyInfo property)
    {
        try { return property?.GetValue(null) is true; }
        catch { return false; }
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
}
