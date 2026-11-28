using System;
using UnityEngine;

namespace AimDodge;

internal sealed class FireReactionRollback
{
    private readonly FireReactionTiming _previousTiming;
    private readonly bool _createdReaction;
    private readonly bool _wasActive;
    private bool _completed;

    internal FireReactionRollback(FireReactionTiming previousTiming, bool createdReaction, bool wasActive)
    {
        _previousTiming = previousTiming;
        _createdReaction = createdReaction;
        _wasActive = wasActive;
    }

    internal void Rollback(Action<FireReactionTiming> restoreTiming, Action removeActive,
        Action removeReaction, Action releaseState)
    {
        if (_completed) return;
        Exception failure = null;
        RunRollbackStep(() => restoreTiming(_previousTiming), ref failure);
        if (!_wasActive) RunRollbackStep(removeActive, ref failure);
        if (_createdReaction) RunRollbackStep(removeReaction, ref failure);
        RunRollbackStep(releaseState, ref failure);
        _completed = true;
        if (failure != null) throw new AggregateException("Fire reaction rollback failed.", failure);
    }

    private static void RunRollbackStep(Action action, ref Exception failure)
    {
        try { action(); }
        catch (Exception ex)
        {
            if (failure == null) failure = ex;
        }
    }

    internal void Commit()
    {
        _completed = true;
    }
}

internal struct FireReactionTiming
{
    private float _lastTriggeredAt;
    private float _until;
    private float _nextAllowedAt;
    private bool _active;

    internal FireReactionTiming(float lastTriggeredAt, float until, float nextAllowedAt, bool active)
    {
        _lastTriggeredAt = lastTriggeredAt;
        _until = until;
        _nextAllowedAt = nextAllowedAt;
        _active = active;
    }

    internal float LastTriggeredAt => _lastTriggeredAt;
    internal float Until => _until;
    internal float NextAllowedAt => _nextAllowedAt;
    internal bool IsActive => _active;

    internal bool TryRefresh(float now, float duration, float cooldown)
    {
        if (_active && now < _until)
        {
            _lastTriggeredAt = now;
            _until = now + Math.Max(0f, duration);
            _nextAllowedAt = _until + Math.Max(0f, cooldown);
            return true;
        }

        _active = false;
        if (now < _nextAllowedAt) return false;
        _lastTriggeredAt = now;
        _until = now + Math.Max(0f, duration);
        _nextAllowedAt = _until + Math.Max(0f, cooldown);
        _active = _until > now;
        return _active;
    }

    internal bool IsActiveAt(float now)
    {
        return _active && now >= _lastTriggeredAt && now < _until;
    }

    internal float SpeedMultiplier(float now, float boostedSpeed)
    {
        return IsActiveAt(now) ? boostedSpeed : 1f;
    }

    internal bool Expire(float now)
    {
        if (!_active || now < _until) return false;
        _active = false;
        return true;
    }

    internal bool Stop()
    {
        if (!_active) return false;
        _active = false;
        return true;
    }
}

internal static class FireTargetGeometry
{
    internal static bool AllowsCrosshairFallback(bool directResolved, bool nearResolved)
    {
        return !directResolved && !nearResolved;
    }

    internal static bool TryScore(Vector3 origin, Vector3 direction, Vector3 anchor,
        float radius, float maximumDistance, out float distanceAlongRay,
        out float perpendicularDistance, out float score)
    {
        distanceAlongRay = 0f;
        perpendicularDistance = 0f;
        score = float.PositiveInfinity;
        double dx = direction.x;
        double dy = direction.y;
        double dz = direction.z;
        double length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        if (!IsFinite(length) || length <= 0.000001 || radius <= 0f || maximumDistance <= 0f)
            return false;
        dx /= length;
        dy /= length;
        dz /= length;

        double rx = anchor.x - origin.x;
        double ry = anchor.y - origin.y;
        double rz = anchor.z - origin.z;
        if (!IsFinite(rx) || !IsFinite(ry) || !IsFinite(rz)) return false;
        double along = rx * dx + ry * dy + rz * dz;
        if (along < 0d || along > maximumDistance) return false;
        double px = rx - dx * along;
        double py = ry - dy * along;
        double pz = rz - dz * along;
        double perpendicular = Math.Sqrt(px * px + py * py + pz * pz);
        if (!IsFinite(perpendicular) || perpendicular > radius) return false;

        distanceAlongRay = (float)along;
        perpendicularDistance = (float)perpendicular;
        score = (float)(perpendicular / radius);
        return true;
    }

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
