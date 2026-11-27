using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace AimDodge;

internal sealed class AimDodgeRestoreHost : MonoBehaviour
{
    private readonly List<Plugin> _deferredPlugins = new();
    private Harmony _movementHarmony;
    private Harmony _headHarmony;
    private static AimDodgeRestoreHost _active;
    private static float _nextCleanupWarning;

    internal static bool IsActive => _active != null;

    internal static void Defer(Plugin plugin)
    {
        if (plugin == null) return;
        if (_active == null)
        {
            var gameObject = new GameObject("AimDodge.RestoreHost");
            DontDestroyOnLoad(gameObject);
            _active = gameObject.AddComponent<AimDodgeRestoreHost>();
        }
        if (!_active._deferredPlugins.Contains(plugin)) _active._deferredPlugins.Add(plugin);
    }

    internal static bool TryUnpatch(Harmony harmony)
    {
        if (harmony == null) return true;
        try
        {
            harmony.UnpatchSelf();
            return true;
        }
        catch (Exception ex)
        {
            float now = Time.realtimeSinceStartup;
            if (now >= _nextCleanupWarning)
            {
                _nextCleanupWarning = now + 5f;
                Plugin.Log?.LogWarning($"[AimDodge] Patch cleanup failed; retrying: {ex.GetType().Name}: {ex.Message}");
            }
            return false;
        }
    }

    internal static void Cancel(Plugin plugin)
    {
        _active?._deferredPlugins.Remove(plugin);
    }

    internal static void Retain(Harmony movementHarmony, Harmony headHarmony)
    {
        if (_active != null)
        {
            _active._movementHarmony ??= movementHarmony;
            _active._headHarmony ??= headHarmony;
            return;
        }

        var gameObject = new GameObject("AimDodge.RestoreHost");
        DontDestroyOnLoad(gameObject);
        _active = gameObject.AddComponent<AimDodgeRestoreHost>();
        _active._movementHarmony = movementHarmony;
        _active._headHarmony = headHarmony;
    }

    private void LateUpdate()
    {
        AimDodgeRuntime.MaintainPendingRestores();
        if (AimDodgeRuntime.HasPendingRestores || Plugin.Instance != null) return;
        bool headUnpatched = TryUnpatch(_headHarmony);
        bool movementUnpatched = TryUnpatch(_movementHarmony);
        if (!headUnpatched || !movementUnpatched) return;
        SainApi.ResetPatchState();
#if AIMDODGE_STANDALONE
        var deferredPlugins = _deferredPlugins.ToArray();
#endif
        _deferredPlugins.Clear();
        _active = null;
        Destroy(gameObject);
#if AIMDODGE_STANDALONE
        foreach (var plugin in deferredPlugins)
        {
            if (plugin != null) plugin.StartWhenRestored();
        }
#endif
    }

    private void OnDestroy()
    {
        if (ReferenceEquals(_active, this)) _active = null;
    }
}
