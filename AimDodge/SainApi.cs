using System;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace AimDodge;

internal static class SainApi
{
    private const string ComponentTypeName = "SAIN.Components.BotComponent";
    private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static Type _componentType;
    private static MethodInfo _getComponent;
    private static PropertyInfo _botOwnerProperty;
    private static PropertyInfo _moverProperty;
    private static MethodInfo _setTargetPose;
    private static PropertyInfo _poseProperty;
    private static Type _poseType;
    private static MethodInfo _setPlayerPoseLevel;
    private static PropertyInfo _poseValueProperty;
    private static PropertyInfo _targetValueProperty;
    private static PropertyInfo _lastSmoothedValueProperty;
    private static PropertyInfo _sainLayersActiveProperty;
    private static PropertyInfo _hasEnemyProperty;
    private static Type _poseValueType;
    private static readonly ConditionalWeakTable<object, BotOwner> MoverOwners = new();
    private static bool _posePatchInstalled;
    private static bool _targetPosePatchInstalled;
    private static bool _echoPatchInstalled;
    private static float _nextTypeProbe;

    internal static SainPoseLease TryAttach(BotOwner bot)
    {
        if (bot == null) return null;
        try
        {
            EnsureType();
            if (_componentType == null) return null;
            TryInstallPosePatch(Plugin.Instance?.Harmony);
            if (!_posePatchInstalled) return null;

            var component = _getComponent?.Invoke(bot.gameObject, new object[] { _componentType });
            if (component == null || !ReferenceEquals(_botOwnerProperty?.GetValue(component), bot)) return null;

            var mover = _moverProperty?.GetValue(component);
            if (mover == null || _setTargetPose == null) return null;

            var pose = _poseProperty?.GetValue(mover);
            var poseValue = _poseValueProperty?.GetValue(pose);
            var target = _targetValueProperty?.GetValue(poseValue);
            if (mover != null) MoverOwners.GetValue(mover, _ => bot);
            if (target is not float value) return null;
            var lease = new SainPoseLease(mover, _setTargetPose, poseValue, _poseValueType, _targetValueProperty,
                _lastSmoothedValueProperty, component, _sainLayersActiveProperty, _hasEnemyProperty);
            lease.OriginalTarget = value;
            lease.HasOriginalTarget = true;
            return lease;
        }
        catch
        {
            return null;
        }
    }

    internal static bool SetTargetPose(SainPoseLease lease, float pose)
    {
        return lease?.SetTargetPose(pose) ?? false;
    }

    internal static void NoteExternalTargetPose(object mover, float pose)
    {
        if (MoverOwners.TryGetValue(mover, out var bot))
            AimDodgeRuntime.NoteExternalSainPose(bot, pose);
    }

    internal static void ResetPatchState()
    {
        _posePatchInstalled = false;
        _targetPosePatchInstalled = false;
        _echoPatchInstalled = false;
    }

    internal static void TryInstallPosePatch(Harmony harmony)
    {
        if (_posePatchInstalled || harmony == null || _setTargetPose == null || _setPlayerPoseLevel == null) return;
        try
        {
            if (!_targetPosePatchInstalled)
            {
                harmony.Patch(_setTargetPose, prefix: new HarmonyMethod(
                    AccessTools.Method(typeof(SainPoseWritePatch), nameof(SainPoseWritePatch.BeforeMoverSetTargetPose))));
                _targetPosePatchInstalled = true;
            }
            if (!_echoPatchInstalled)
            {
                harmony.Patch(_setPlayerPoseLevel, prefix: new HarmonyMethod(
                    AccessTools.Method(typeof(SainPoseWritePatch), nameof(SainPoseWritePatch.BeforeSetPlayerPoseLevel))),
                    finalizer: new HarmonyMethod(
                        AccessTools.Method(typeof(SainPoseWritePatch), nameof(SainPoseWritePatch.FinalizeSetPlayerPoseLevel))));
                _echoPatchInstalled = true;
            }
            _posePatchInstalled = _targetPosePatchInstalled && _echoPatchInstalled;
            if (_posePatchInstalled)
                Plugin.Log?.LogInfo("[AimDodge] Installed SAIN pose intent and echo guards.");
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[AimDodge] SAIN pose patch failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void EnsureType()
    {
        if (_componentType != null) return;
        float now = Time.realtimeSinceStartup;
        if (now < _nextTypeProbe) return;
        _nextTypeProbe = now + 10f;

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                _componentType = assembly.GetType(ComponentTypeName, false);
                if (_componentType != null) break;
            }
            catch { }
        }
        if (_componentType == null) return;

        _getComponent = typeof(GameObject).GetMethod("GetComponent", new[] { typeof(Type) });
        _botOwnerProperty = _componentType.GetProperty("BotOwner", InstanceFlags);
        _sainLayersActiveProperty = _componentType.GetProperty("SAINLayersActive", InstanceFlags);
        _hasEnemyProperty = _componentType.GetProperty("HasEnemy", InstanceFlags);
        _moverProperty = _componentType.GetProperty("Mover", InstanceFlags);
        var moverType = _moverProperty?.PropertyType;
        _setTargetPose = moverType?.GetMethod("SetTargetPose", new[] { typeof(float) });
        _poseProperty = moverType?.GetProperty("Pose", InstanceFlags);
        _poseType = _poseProperty?.PropertyType;
        _setPlayerPoseLevel = _poseType?.GetMethod("SetPlayerPoseLevel", InstanceFlags);
        _poseValueProperty = _poseType?.GetProperty("PoseValue", InstanceFlags);
        _poseValueType = _poseValueProperty?.PropertyType;
        _targetValueProperty = _poseValueType?.GetProperty("TargetValue", InstanceFlags);
        _lastSmoothedValueProperty = _poseValueType?.GetProperty("LastSmoothedValue", InstanceFlags);
        if (_getComponent == null || _botOwnerProperty == null || _moverProperty == null || _setTargetPose == null
            || _sainLayersActiveProperty == null || _hasEnemyProperty == null || _poseType == null || _setPlayerPoseLevel == null
            || _poseValueProperty == null || _targetValueProperty == null || _lastSmoothedValueProperty == null)
            _componentType = null;
    }
}

internal sealed class SainPoseLease
{
    private readonly object _mover;
    private readonly object _poseValue;
    private readonly MethodInfo _setTargetPoseMethod;
    private readonly Type _poseValueType;
    private readonly PropertyInfo _targetValueProperty;
    private readonly PropertyInfo _lastSmoothedValueProperty;
    private readonly object _component;
    private readonly PropertyInfo _sainLayersActiveProperty;
    private readonly PropertyInfo _hasEnemyProperty;
    private readonly Func<object, float, bool> _setTargetPose;
    private readonly Func<object, float?> _getTargetPose;
    private readonly Func<object, float?> _getSmoothedPose;
    private readonly Func<object, bool> _getSainLayersActive;
    private readonly Func<object, bool> _getHasEnemy;
    private readonly object[] _arguments = new object[1];

    internal SainPoseLease(object mover, MethodInfo setTargetPose, object poseValue,
        Type poseValueType, PropertyInfo targetValueProperty, PropertyInfo lastSmoothedValueProperty,
        object component, PropertyInfo sainLayersActiveProperty, PropertyInfo hasEnemyProperty)
    {
        _mover = mover;
        _poseValue = poseValue;
        _setTargetPoseMethod = setTargetPose;
        _poseValueType = poseValueType;
        _targetValueProperty = targetValueProperty;
        _lastSmoothedValueProperty = lastSmoothedValueProperty;
        _component = component;
        _sainLayersActiveProperty = sainLayersActiveProperty;
        _hasEnemyProperty = hasEnemyProperty;
        try
        {
            var instance = Expression.Parameter(typeof(object), "instance");
            var pose = Expression.Parameter(typeof(float), "pose");
            var call = Expression.Call(Expression.Convert(instance, setTargetPose.DeclaringType), setTargetPose, pose);
            _setTargetPose = Expression.Lambda<Func<object, float, bool>>(call, instance, pose).Compile();

            var value = Expression.Parameter(typeof(object), "poseValue");
            var target = Expression.Property(Expression.Convert(value, poseValueType), targetValueProperty);
            _getTargetPose = Expression.Lambda<Func<object, float?>>(Expression.Convert(target, typeof(float?)), value).Compile();
            var smoothed = Expression.Property(Expression.Convert(value, poseValueType), lastSmoothedValueProperty);
            _getSmoothedPose = Expression.Lambda<Func<object, float?>>(Expression.Convert(smoothed, typeof(float?)), value).Compile();

            var componentValue = Expression.Parameter(typeof(object), "component");
            var active = Expression.Property(Expression.Convert(componentValue, sainLayersActiveProperty.DeclaringType), sainLayersActiveProperty);
            _getSainLayersActive = Expression.Lambda<Func<object, bool>>(active, componentValue).Compile();
            var hasEnemy = Expression.Property(Expression.Convert(componentValue, hasEnemyProperty.DeclaringType), hasEnemyProperty);
            _getHasEnemy = Expression.Lambda<Func<object, bool>>(hasEnemy, componentValue).Compile();
        }
        catch { }
    }

    internal float OriginalTarget { get; set; }
    internal bool HasOriginalTarget { get; set; }
    internal bool ControlsPose
    {
        get
        {
            try
            {
                bool active = _getSainLayersActive != null
                    ? _getSainLayersActive(_component)
                    : _sainLayersActiveProperty?.GetValue(_component) is bool layersActive && layersActive;
                if (!active) return false;
                return _getHasEnemy != null
                    ? _getHasEnemy(_component)
                    : _hasEnemyProperty?.GetValue(_component) is bool hasEnemy && hasEnemy;
            }
            catch { return false; }
        }
    }
    internal float? CurrentTarget
    {
        get
        {
            try
            {
                if (_getTargetPose != null) return _getTargetPose(_poseValue);
                return _targetValueProperty?.GetValue(_poseValue) as float?;
            }
            catch { return null; }
        }
    }

    internal float? CurrentSmoothedTarget
    {
        get
        {
            try
            {
                if (_getSmoothedPose != null) return _getSmoothedPose(_poseValue);
                return _lastSmoothedValueProperty?.GetValue(_poseValue) as float?;
            }
            catch { return null; }
        }
    }

    internal bool SetTargetPose(float pose)
    {
        if (!HasOriginalTarget || _mover == null) return false;
        try
        {
            if (_setTargetPose != null) _setTargetPose(_mover, pose);
            else
            {
                _arguments[0] = pose;
                _setTargetPoseMethod.Invoke(_mover, _arguments);
            }
        }
        catch
        {
            if (TargetMatches(pose)) return true;
            throw;
        }
        return TargetMatches(pose);
    }

    internal bool TargetMatches(float pose)
    {
        return CurrentTarget is float current && Math.Abs(current - pose) < 0.001f;
    }

    internal bool Restore()
    {
        return HasOriginalTarget && SetTargetPose(OriginalTarget);
    }
}
