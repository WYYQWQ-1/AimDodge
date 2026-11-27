using System;
using System.Collections.Generic;
using UnityEngine;

namespace AimDodge;

internal struct PoseRestoreTracker
{
    private float _restorePose;
    private float _lastObservedPose;

    internal PoseRestoreTracker(float initialPose)
    {
        _restorePose = initialPose;
        _lastObservedPose = initialPose;
    }

    internal float RestorePose => _restorePose;

    internal void NoteExternalIntent(float pose)
    {
        _restorePose = pose;
    }

    internal void ObserveTarget(float target)
    {
        if (Math.Abs(target - _lastObservedPose) >= 0.001f)
            _restorePose = target;
        _lastObservedPose = target;
    }

    internal void SyncObservedTarget(float target)
    {
        _lastObservedPose = target;
    }
}

internal struct AimRegionTracker
{
    private AimRegion _current;
    private AimRegion _candidate;
    private float _candidateSince;
    private bool _initialized;
    private bool _hasCandidate;

    internal AimRegion Current => _current;

    internal void ClearCandidate()
    {
        _hasCandidate = false;
    }

    internal bool Observe(AimRegion observed, float now, float confirmationSeconds, bool immediate = false)
    {
        if (!_initialized)
        {
            _initialized = true;
            _current = observed;
            _candidate = observed;
            _hasCandidate = false;
            return true;
        }
        if (observed == _current)
        {
            _hasCandidate = false;
            return false;
        }
        if (immediate)
        {
            _current = observed;
            _candidate = observed;
            _hasCandidate = false;
            return true;
        }
        if (!_hasCandidate || observed != _candidate)
        {
            _candidate = observed;
            _candidateSince = now;
            _hasCandidate = true;
            return false;
        }
        if (now - _candidateSince < confirmationSeconds) return false;

        _current = observed;
        _hasCandidate = false;
        return true;
    }
}

internal static class AimReferenceMath
{
    internal static Vector3 CaptureLocal(Vector3 rootPosition, Quaternion rootRotation, Vector3 anchor)
    {
        float length = (float)System.Math.Sqrt(rootRotation.x * rootRotation.x
            + rootRotation.y * rootRotation.y + rootRotation.z * rootRotation.z + rootRotation.w * rootRotation.w);
        if (length <= 0f) return anchor - rootPosition;
        var inverse = new Quaternion(-rootRotation.x / length, -rootRotation.y / length,
            -rootRotation.z / length, rootRotation.w / length);
        return inverse * (anchor - rootPosition);
    }

    internal static Vector3 Resolve(Vector3 rootPosition, Quaternion rootRotation, Vector3 localAnchor)
    {
        return rootPosition + rootRotation * localAnchor;
    }
}

internal sealed class ScanCadence
{
    private const int WindowSize = 32;
    private readonly Queue<float> _intervals = new();
    private float _recentMaximum;

    internal float RecentMaximum => _recentMaximum;

    internal void Reset(float initialInterval)
    {
        _intervals.Clear();
        _recentMaximum = Math.Max(0.001f, initialInterval);
        _intervals.Enqueue(_recentMaximum);
    }

    internal void Observe(float interval)
    {
        float observed = Math.Max(0.001f, interval);
        if (_intervals.Count == WindowSize) _intervals.Dequeue();
        _intervals.Enqueue(observed);
        _recentMaximum = 0.001f;
        foreach (float value in _intervals)
            _recentMaximum = Math.Max(_recentMaximum, value);
    }
}

internal struct FireManeuverRequest
{
    private const int RejectionCapacity = 8;
    private const float RejectionDuration = 0.5f;
    private bool _requested;
    private float _nextAllowedAt;
    private RejectedManeuver[] _rejected;
    private int _rejectionCount;

    private struct RejectedManeuver
    {
        internal ManeuverDecision Decision;
        internal float ExpiresAt;
    }

    internal bool Requested => _requested;
    internal float NextAllowedAt => _nextAllowedAt;

    internal void Request()
    {
        if (!_requested) _rejected = null;
        _requested = true;
    }

    internal void ResetRejections()
    {
        _rejected = null;
        _rejectionCount = 0;
    }

    internal void Reject(ManeuverDecision decision, float now)
    {
        if (_rejected == null) _rejected = new RejectedManeuver[RejectionCapacity];
        for (int i = 0; i < _rejectionCount; i++)
        {
            if (_rejected[i].ExpiresAt <= now || !SameManeuver(_rejected[i].Decision, decision)) continue;
            _rejected[i].ExpiresAt = now + RejectionDuration;
            if (i > 0)
            {
                _rejected[i] = _rejected[0];
                _rejected[0] = new RejectedManeuver { Decision = decision, ExpiresAt = now + RejectionDuration };
            }
            return;
        }
        int count = Math.Min(_rejectionCount + 1, RejectionCapacity);
        for (int i = count - 1; i > 0; i--) _rejected[i] = _rejected[i - 1];
        _rejected[0] = new RejectedManeuver { Decision = decision, ExpiresAt = now + RejectionDuration };
        _rejectionCount = count;
    }

    internal bool WasRejected(ManeuverDecision decision, float now)
    {
        if (_rejected == null) return false;
        for (int i = 0; i < _rejectionCount; i++)
            if (_rejected[i].ExpiresAt > now && SameManeuver(_rejected[i].Decision, decision)) return true;
        return false;
    }

    private static bool SameManeuver(ManeuverDecision left, ManeuverDecision right)
    {
        return left.Kind == right.Kind && left.TiltDirection == right.TiltDirection
            && left.LeanDirection == right.LeanDirection;
    }

    internal bool Ready(float now)
    {
        return _requested && DodgePolicy.CanForceFireManeuver(now, _nextAllowedAt);
    }

    internal void Complete(float now, float minimumInterval, bool applied)
    {
        if (!applied) return;
        _requested = false;
        _rejected = null;
        _rejectionCount = 0;
        _nextAllowedAt = now + Math.Max(0f, minimumInterval);
    }
}

internal static class DodgePolicy
{
    internal const float LiveDirectionThreshold = 0.035f;
    private const float CameraYawThreshold = 0.3f;

    internal static DodgeKind Choose(DodgeMode mode, int randomPercent, bool canTilt, bool fallbackToCrouch, int crouchChance)
    {
        if (mode == DodgeMode.Crouch) return DodgeKind.Crouch;
        if (mode == DodgeMode.HeadTilt)
        {
            if (canTilt) return DodgeKind.HeadTilt;
            return fallbackToCrouch ? DodgeKind.Crouch : DodgeKind.None;
        }

        if (randomPercent < crouchChance) return DodgeKind.Crouch;
        if (canTilt) return DodgeKind.HeadTilt;
        return fallbackToCrouch ? DodgeKind.Crouch : DodgeKind.None;
    }

    internal static bool Expired(float now, float lastSeenAt, float duration)
    {
        return now - lastSeenAt >= duration;
    }

    internal static bool Expired(float now, float lastSeenAt, float duration,
        float observationGrace, float firePressureUntil)
    {
        return now >= firePressureUntil
            && Expired(now, lastSeenAt, duration + Math.Max(0f, observationGrace));
    }

    internal static DodgeKind NextTestKind(int step, bool canTilt)
    {
        if (!canTilt) return step % 2 == 0 ? DodgeKind.Crouch : DodgeKind.Stand;
        return (step % 4) switch
        {
            0 => DodgeKind.Crouch,
            1 => DodgeKind.HeadTilt,
            2 => DodgeKind.HeadTilt,
            _ => DodgeKind.Stand,
        };
    }

    internal static int TestTiltDirection(int step) => step % 4 == 1 ? -1 : 1;

    internal static DodgeKind NextFinalTestKind(int step, bool canTilt, bool canLean)
    {
        return (step % 8) switch
        {
            0 => DodgeKind.Crouch,
            1 => canTilt ? DodgeKind.HeadTilt : DodgeKind.Stand,
            2 => canTilt ? DodgeKind.HeadTilt : DodgeKind.Crouch,
            3 => canLean ? DodgeKind.BodyLean : DodgeKind.Stand,
            4 => canLean ? DodgeKind.BodyLean : DodgeKind.Crouch,
            5 => DodgeKind.Crouch,
            6 => canTilt ? DodgeKind.HeadTilt : DodgeKind.Stand,
            _ => DodgeKind.Stand,
        };
    }

    internal static int TestLeanDirection(int step)
    {
        return (step % 8) switch
        {
            3 or 5 => -1,
            4 => 1,
            _ => 0,
        };
    }

    internal static ManeuverDecision ChooseAdaptive(AimRegion region, float offsetX, float velocityX,
        bool fastAim, bool canTilt, bool canLean, int fallbackDirection, float liveOffsetX = float.NaN)
    {
        int direction = SelectDirection(offsetX, velocityX, liveOffsetX, fallbackDirection);

        return region switch
        {
            AimRegion.Head when canTilt => new ManeuverDecision(DodgeKind.HeadTilt, direction,
                canLean ? direction : 0),
            AimRegion.Head when canLean => new ManeuverDecision(DodgeKind.BodyLean, 0, direction),
            AimRegion.Head => new ManeuverDecision(DodgeKind.Crouch),
            AimRegion.Chest when canLean => new ManeuverDecision(DodgeKind.BodyLean, 0, direction),
            AimRegion.Chest when canTilt => new ManeuverDecision(DodgeKind.HeadTilt, direction),
            AimRegion.Chest => new ManeuverDecision(DodgeKind.Crouch),
            AimRegion.Stomach when canLean => new ManeuverDecision(DodgeKind.BodyLean, 0, direction),
            AimRegion.Stomach when canTilt => new ManeuverDecision(DodgeKind.HeadTilt, direction),
            AimRegion.Stomach => new ManeuverDecision(DodgeKind.Crouch),
            AimRegion.Limb when canLean => new ManeuverDecision(DodgeKind.BodyLean, 0, direction),
            AimRegion.Limb when canTilt => new ManeuverDecision(DodgeKind.HeadTilt, direction),
            AimRegion.Limb => new ManeuverDecision(DodgeKind.Stand),
            _ when canLean => new ManeuverDecision(DodgeKind.BodyLean, 0, direction),
            _ when canTilt => new ManeuverDecision(DodgeKind.HeadTilt, direction),
            _ => new ManeuverDecision(DodgeKind.Stand),
        };
    }

    internal static float CalculateTrackingPressure(float offsetX, float offsetY,
        float velocityX, float velocityY, float fastAimThreshold,
        float liveOffsetX = float.NaN, float liveOffsetY = float.NaN)
    {
        float errorX = float.IsNaN(liveOffsetX) || float.IsInfinity(liveOffsetX) ? offsetX : liveOffsetX;
        float errorY = float.IsNaN(liveOffsetY) || float.IsInfinity(liveOffsetY) ? offsetY : liveOffsetY;
        float horizontalError = Math.Min(Math.Abs(errorX) / 0.22f, 1f);
        float verticalError = Math.Min(Math.Abs(errorY) / 0.28f, 1f);
        float centeredness = 1f - Math.Max(horizontalError, verticalError);
        float motion = CalculateClosingMotion(offsetX, offsetY, velocityX, velocityY, fastAimThreshold);
        return Math.Max(0f, Math.Min(1f, centeredness * 0.75f + motion * 0.25f));
    }

    internal static ManeuverDecision ChooseAdaptiveState(AimRegion region, float offsetX, float offsetY,
        float velocityX, float velocityY, float fastAimThreshold, DodgeKind currentKind,
        bool canTilt, bool canLean, int fallbackDirection, float pressureDelta = 0f,
        float liveOffsetX = float.NaN, float pressureLiveOffsetX = float.NaN,
        float pressureLiveOffsetY = float.NaN)
    {
        int direction = SelectDirection(offsetX, velocityX, liveOffsetX, fallbackDirection);
        int headDirection = canTilt ? direction : 0;
        int leanDirection = canLean ? direction : 0;

        if (region == AimRegion.Head)
        {
            if (canTilt) return new ManeuverDecision(DodgeKind.HeadTilt, headDirection, leanDirection);
            if (canLean) return new ManeuverDecision(DodgeKind.BodyLean, 0, leanDirection);
            return new ManeuverDecision(DodgeKind.Crouch);
        }

        if (region == AimRegion.Chest || region == AimRegion.Stomach)
        {
            if (canLean) return new ManeuverDecision(DodgeKind.BodyLean, headDirection, leanDirection);
            if (canTilt) return new ManeuverDecision(DodgeKind.HeadTilt, headDirection);
            return new ManeuverDecision(DodgeKind.Crouch);
        }

        if (region == AimRegion.Limb)
        {
            if (canLean) return new ManeuverDecision(DodgeKind.BodyLean, headDirection, leanDirection);
            if (canTilt) return new ManeuverDecision(DodgeKind.HeadTilt, headDirection);
            return new ManeuverDecision(DodgeKind.Stand);
        }

        if (canLean) return new ManeuverDecision(DodgeKind.BodyLean, headDirection, leanDirection);
        if (canTilt) return new ManeuverDecision(DodgeKind.HeadTilt, headDirection);
        return new ManeuverDecision(DodgeKind.Stand);
    }

    internal static bool ManeuverOutputChanged(ManeuverOutput previous, ManeuverOutput current)
    {
        return Math.Abs(previous.Pose - current.Pose) >= 0.001f
            || previous.HeadDirection != current.HeadDirection
            || previous.LeanDirection != current.LeanDirection;
    }

    internal static ManeuverOutput ResolveManeuverOutput(DodgeKind kind, int tiltDirection,
        int leanDirection, bool headActive, float restorePose, float maxPose)
    {
        float pose = Math.Min(SelectPhysicalPose(kind, restorePose), maxPose);
        return new ManeuverOutput(pose, headActive ? tiltDirection : 0, leanDirection);
    }

    internal static bool CanEvaluateAdaptiveDecision(bool testMode, bool adaptiveEvasion,
        bool forceManeuver, bool firePressure, bool selfMotionSettling, bool decisionReady)
    {
        if (testMode || (!adaptiveEvasion && !forceManeuver)) return false;
        if (!firePressure && selfMotionSettling) return false;
        return forceManeuver || decisionReady;
    }

    internal static bool CanForceFireManeuver(float now, float nextAllowedAt)
    {
        return now >= nextAllowedAt;
    }

    internal static ManeuverDecision ChooseFireManeuver(ManeuverDecision adaptive,
        DodgeKind currentKind, ManeuverOutput currentOutput, bool canTilt, bool canLean,
        bool canPhysical, float restorePose, float maxPose)
    {
        return ChooseFireManeuver(adaptive, currentKind, currentOutput, canTilt, canLean,
            canPhysical, restorePose, maxPose, new FireManeuverRequest(), 0f);
    }

    internal static ManeuverDecision ChooseFireManeuver(ManeuverDecision adaptive,
        DodgeKind currentKind, ManeuverOutput currentOutput, bool canTilt, bool canLean,
        bool canPhysical, float restorePose, float maxPose, FireManeuverRequest request, float now)
    {
        return ChooseFireManeuver(adaptive, currentKind, currentOutput, canTilt, canLean,
            canPhysical, restorePose, maxPose, request, now, true, true);
    }

    internal static ManeuverDecision ChooseFireManeuver(ManeuverDecision adaptive,
        DodgeKind currentKind, ManeuverOutput currentOutput, bool canTilt, bool canLean,
        bool canPhysical, float restorePose, float maxPose, FireManeuverRequest request, float now,
        bool quickCrouchEnabled, bool quickCrouchReady)
    {
        if (currentKind == DodgeKind.QuickCrouch) return new ManeuverDecision(DodgeKind.QuickCrouch);
        if (adaptive.Kind == DodgeKind.QuickCrouch || adaptive.Kind == DodgeKind.None) return adaptive;
        int tilt = canTilt ? (adaptive.TiltDirection != 0 ? adaptive.TiltDirection : 1) : 0;
        int lean = canLean && canPhysical
            ? (adaptive.LeanDirection != 0 ? adaptive.LeanDirection : 1) : 0;
        bool canTiltTransition = canTilt && (canPhysical || !IsPhysicalManeuver(currentKind));
        bool quickAvailable = quickCrouchEnabled && quickCrouchReady && canPhysical
            && CanPulseQuickCrouch(restorePose, maxPose);
        bool ChangesOutput(ManeuverDecision next) => !request.WasRejected(next, now)
            && FireManeuverChangesOutput(next, currentOutput, restorePose, maxPose);
        if (quickAvailable && ChangesOutput(new ManeuverDecision(DodgeKind.QuickCrouch,
                currentOutput.HeadDirection, currentOutput.LeanDirection)))
            return new ManeuverDecision(DodgeKind.QuickCrouch, currentOutput.HeadDirection,
                currentOutput.LeanDirection);
        var adaptiveKind = adaptive.Kind == DodgeKind.Crouch
            ? quickAvailable ? DodgeKind.QuickCrouch : DodgeKind.Stand
            : adaptive.Kind;
        if (ShouldHoldStandingFireOutput(currentKind, canPhysical)) adaptiveKind = DodgeKind.Stand;
        if (!FireManeuverAvailable(adaptiveKind, canTilt, canLean, canPhysical)
            || adaptiveKind == DodgeKind.HeadTilt && !canTiltTransition)
        {
            if (IsPhysicalManeuver(currentKind) && !canPhysical) adaptiveKind = currentKind;
            else if (canTiltTransition) adaptiveKind = DodgeKind.HeadTilt;
            else if (canLean && canPhysical) adaptiveKind = DodgeKind.BodyLean;
            else if (quickAvailable) adaptiveKind = DodgeKind.QuickCrouch;
            else if (canPhysical) adaptiveKind = DodgeKind.Stand;
            else return new ManeuverDecision(currentKind, currentOutput.HeadDirection, currentOutput.LeanDirection);
        }
        var candidate = adaptiveKind == DodgeKind.QuickCrouch
            ? new ManeuverDecision(DodgeKind.QuickCrouch, currentOutput.HeadDirection,
                currentOutput.LeanDirection)
            : new ManeuverDecision(adaptiveKind, tilt, lean);
        if (ChangesOutput(candidate)) return candidate;

        if (currentKind == DodgeKind.Crouch)
        {
            if (canTiltTransition && ChangesOutput(new ManeuverDecision(DodgeKind.HeadTilt, tilt, lean)))
                return new ManeuverDecision(DodgeKind.HeadTilt, tilt, lean);
            if (canLean && canPhysical && ChangesOutput(new ManeuverDecision(DodgeKind.BodyLean, 0, lean)))
                return new ManeuverDecision(DodgeKind.BodyLean, 0, lean);
            if (quickAvailable && ChangesOutput(new ManeuverDecision(DodgeKind.QuickCrouch, currentOutput.HeadDirection,
                currentOutput.LeanDirection)))
                return new ManeuverDecision(DodgeKind.QuickCrouch, currentOutput.HeadDirection,
                currentOutput.LeanDirection);
            if (canPhysical && ChangesOutput(new ManeuverDecision(DodgeKind.Stand)))
                return new ManeuverDecision(DodgeKind.Stand);
        }
        else if (currentKind == DodgeKind.HeadTilt)
        {
            if (canLean && canPhysical && ChangesOutput(new ManeuverDecision(DodgeKind.BodyLean, 0, lean)))
                return new ManeuverDecision(DodgeKind.BodyLean, 0, lean);
            if (quickAvailable && ChangesOutput(new ManeuverDecision(DodgeKind.QuickCrouch, currentOutput.HeadDirection,
                currentOutput.LeanDirection)))
                return new ManeuverDecision(DodgeKind.QuickCrouch, currentOutput.HeadDirection,
                currentOutput.LeanDirection);
            if (canPhysical && ChangesOutput(new ManeuverDecision(DodgeKind.Stand)))
                return new ManeuverDecision(DodgeKind.Stand);
        }
        else if (currentKind == DodgeKind.BodyLean)
        {
            if (canTiltTransition && ChangesOutput(new ManeuverDecision(DodgeKind.HeadTilt, tilt, lean)))
                return new ManeuverDecision(DodgeKind.HeadTilt, tilt, lean);
            if (quickAvailable && ChangesOutput(new ManeuverDecision(DodgeKind.QuickCrouch, currentOutput.HeadDirection,
                currentOutput.LeanDirection)))
                return new ManeuverDecision(DodgeKind.QuickCrouch, currentOutput.HeadDirection,
                currentOutput.LeanDirection);
            if (canPhysical && ChangesOutput(new ManeuverDecision(DodgeKind.Stand)))
                return new ManeuverDecision(DodgeKind.Stand);
        }

        if (canTilt && currentOutput.HeadDirection != 0
            && ChangesOutput(new ManeuverDecision(currentKind, -currentOutput.HeadDirection,
                currentOutput.LeanDirection)))
            return new ManeuverDecision(currentKind, -currentOutput.HeadDirection, currentOutput.LeanDirection);
        if (canLean && canPhysical && currentOutput.LeanDirection != 0
            && ChangesOutput(new ManeuverDecision(currentKind, currentOutput.HeadDirection,
                -currentOutput.LeanDirection)))
            return new ManeuverDecision(currentKind, currentOutput.HeadDirection, -currentOutput.LeanDirection);
        return new ManeuverDecision(currentKind, currentOutput.HeadDirection, currentOutput.LeanDirection);
    }

    private static bool FireManeuverChangesOutput(ManeuverDecision decision, ManeuverOutput current,
        float restorePose, float maxPose)
    {
        return ManeuverOutputChanged(current, ResolveManeuverOutput(decision.Kind,
            decision.TiltDirection, decision.LeanDirection, decision.TiltDirection != 0,
            restorePose, maxPose));
    }

    private static bool IsPhysicalManeuver(DodgeKind kind)
    {
        return kind == DodgeKind.Crouch || kind == DodgeKind.QuickCrouch
            || kind == DodgeKind.Stand || kind == DodgeKind.BodyLean;
    }

    private static bool FireManeuverAvailable(DodgeKind kind, bool canTilt, bool canLean,
        bool canPhysical)
    {
        return kind switch
        {
            DodgeKind.HeadTilt => canTilt,
            DodgeKind.BodyLean => canLean && canPhysical,
            DodgeKind.Crouch or DodgeKind.Stand or DodgeKind.QuickCrouch => canPhysical,
            _ => true,
        };
    }

    internal static ManeuverDecision HoldCurrentManeuver(DodgeKind currentKind, int tiltDirection,
        int leanDirection, bool canTilt, bool canLean)
    {
        int tilt = canTilt ? tiltDirection : 0;
        int lean = canLean ? leanDirection : 0;
        return currentKind switch
        {
            DodgeKind.HeadTilt => new ManeuverDecision(DodgeKind.HeadTilt, tilt, lean),
            DodgeKind.BodyLean => new ManeuverDecision(DodgeKind.BodyLean, 0, lean),
            DodgeKind.Crouch => new ManeuverDecision(DodgeKind.Crouch, tilt, lean),
            DodgeKind.QuickCrouch => new ManeuverDecision(DodgeKind.QuickCrouch, tilt, lean),
            DodgeKind.Stand => new ManeuverDecision(DodgeKind.Stand, tilt, lean),
            _ => new ManeuverDecision(currentKind),
        };
    }

    internal static ScreenOffset CalculateScreenOffset(float viewportX, float viewportY)
    {
        return new ScreenOffset(
            Math.Max(-1f, Math.Min(1f, (viewportX - 0.5f) * 2f)),
            Math.Max(-1f, Math.Min(1f, (viewportY - 0.5f) * 2f)));
    }

    internal static AimMotion ObserveAim(AimMotion previous, ScreenOffset offset, float elapsed,
        bool resetVelocity = false)
    {
        if (!previous.HasPrevious || resetVelocity)
            return new AimMotion(true, offset.X, offset.Y, 0f, 0f);

        float delta = Math.Max(1f / 120f, elapsed);
        float velocityX = (offset.X - previous.OffsetX) / delta;
        float velocityY = (offset.Y - previous.OffsetY) / delta;
        float blend = 1f - (float)Math.Exp(-delta * 12f);
        return new AimMotion(true, offset.X, offset.Y,
            previous.VelocityX + (velocityX - previous.VelocityX) * blend,
            previous.VelocityY + (velocityY - previous.VelocityY) * blend);
    }

    internal static float CalculateObservationPeriod(float scanInterval, int activeCount, int maxChecksPerScan)
    {
        int checks = Math.Max(1, maxChecksPerScan);
        int scansPerRound = Math.Max(1, (Math.Max(1, activeCount) + checks - 1) / checks);
        return Math.Max(0.001f, scanInterval) * scansPerRound;
    }

    internal static float CalculateObservationGap(float observationPeriod)
    {
        return Math.Max(0.1f, observationPeriod * 2.5f);
    }

    internal static bool IsAimSampleSettled(float now, float settleUntil)
    {
        return now >= settleUntil;
    }

    internal static bool ShouldResetAimVelocity(bool hasPrevious, bool regionChanged,
        bool referenceChanged, bool observationGap)
    {
        return hasPrevious && (regionChanged || referenceChanged || observationGap);
    }

    internal static bool IsCenteredAim(float offsetX, float velocityX)
    {
        return Math.Abs(offsetX) < 0.03f && Math.Abs(velocityX) < 0.15f;
    }

    internal static int SelectFallbackDirection(int previous)
    {
        return previous == 0 ? 1 : previous;
    }

    internal static int HeadRollDirection(int yawDirection) => -yawDirection;

    internal static int SelectDirection(float offsetX, float velocityX, float liveOffsetX, int fallbackDirection)
    {
        if (!float.IsNaN(liveOffsetX) && !float.IsInfinity(liveOffsetX))
        {
            if (Math.Abs(liveOffsetX) >= LiveDirectionThreshold) return Sign(liveOffsetX);
            return fallbackDirection == 0 ? 1 : fallbackDirection;
        }
        int direction = Math.Abs(offsetX) < LiveDirectionThreshold
            ? fallbackDirection
            : Math.Abs(velocityX) >= 0.15f ? Sign(velocityX) : Sign(offsetX);
        return direction == 0 ? 1 : direction;
    }

    internal static bool ShouldUseLiveDirection(float stableOffsetX, float directionReferenceOffsetX,
        float cameraYawSpeed, bool firePressure = false)
    {
        if (firePressure) return true;
        if (float.IsNaN(stableOffsetX) || float.IsInfinity(stableOffsetX)
            || float.IsNaN(directionReferenceOffsetX) || float.IsInfinity(directionReferenceOffsetX)
            || float.IsNaN(cameraYawSpeed) || float.IsInfinity(cameraYawSpeed)) return false;
        return Math.Abs(stableOffsetX - directionReferenceOffsetX) >= LiveDirectionThreshold
            || Math.Abs(cameraYawSpeed) >= CameraYawThreshold;
    }

    internal static bool ShouldBypassDirectionCooldown(bool hasConfirmedLiveDirection,
        float liveOffsetX, int currentDirection)
    {
        return hasConfirmedLiveDirection && !float.IsNaN(liveOffsetX)
            && !float.IsInfinity(liveOffsetX) && Sign(liveOffsetX) != currentDirection;
    }

    internal static float CalculateCameraYawSpeed(Quaternion previousRotation,
        Quaternion currentRotation, float elapsed)
    {
        if (elapsed < 1f / 240f || elapsed > 0.25f) return 0f;
        var previousInverse = Normalize(new Quaternion(-previousRotation.x, -previousRotation.y,
            -previousRotation.z, previousRotation.w));
        var current = Normalize(currentRotation);
        var delta = Normalize(current * previousInverse);
        if (delta.w < 0f) delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
        float clamped = Math.Max(-1f, Math.Min(1f, delta.w));
        float angle = 2f * (float)Math.Acos(clamped);
        float halfAngleSine = (float)Math.Sqrt(Math.Max(0f, 1f - clamped * clamped));
        if (angle <= 0.000001f || halfAngleSine <= 0.000001f) return 0f;
        float worldYaw = delta.y / halfAngleSine * angle;
        return worldYaw / elapsed;
    }

    private static Quaternion Normalize(Quaternion rotation)
    {
        float length = (float)Math.Sqrt(rotation.x * rotation.x + rotation.y * rotation.y
            + rotation.z * rotation.z + rotation.w * rotation.w);
        return length <= 0.000001f ? Quaternion.identity
            : new Quaternion(rotation.x / length, rotation.y / length,
                rotation.z / length, rotation.w / length);
    }

    internal static bool ShouldUseLiveAnchor(AimRegion observedRegion, AimRegion stableRegion,
        bool selfMotionPending, bool firePressure = false)
    {
        return observedRegion == stableRegion && (!selfMotionPending || firePressure);
    }

    internal static ManeuverDecision HoldStandingFireDecision(ManeuverDecision decision,
        DodgeKind currentKind, bool firePressure, bool canPhysical, bool forceManeuver)
    {
        return ShouldHoldStandingFireOutput(currentKind, canPhysical) && firePressure && !forceManeuver
            ? new ManeuverDecision(DodgeKind.Stand, decision.TiltDirection, decision.LeanDirection)
            : decision;
    }

    internal static bool ShouldHoldStandingFireOutput(DodgeKind currentKind, bool canPhysical)
    {
        return currentKind == DodgeKind.Stand && canPhysical;
    }

    internal static bool CanPulseQuickCrouch(float restorePose, float maxPoseLevel)
    {
        if (maxPoseLevel <= 0f) return false;
        return Math.Min(restorePose, maxPoseLevel) >= 0.2f;
    }

    internal static bool ShouldKeepQuickCrouchPose(float now, float holdUntil,
        float restoreDeadline, float physicalPose, float smoothedPose, float maxPoseLevel)
    {
        if (now < holdUntil) return true;
        float visiblePose = Math.Min(0.35f, maxPoseLevel * 0.35f);
        bool visible = Math.Abs(physicalPose) < 0.1f
            && Math.Abs(smoothedPose) <= visiblePose;
        return !visible && now < restoreDeadline;
    }

    internal static DodgeKind SelectFireStartKind(DodgeKind requestedKind, float firePressureDuration)
    {
        return firePressureDuration > 0f ? DodgeKind.Stand : requestedKind;
    }

    internal static float SelectPhysicalPose(DodgeKind kind, float restorePose)
    {
        return kind == DodgeKind.Crouch || kind == DodgeKind.QuickCrouch ? 0f
            : kind == DodgeKind.Stand ? 1f : restorePose;
    }

    internal static float CalculateClosingMotion(float offsetX, float offsetY,
        float velocityX, float velocityY, float fastAimThreshold)
    {
        float speed = (float)Math.Sqrt(velocityX * velocityX + velocityY * velocityY);
        float offsetLength = (float)Math.Sqrt(offsetX * offsetX + offsetY * offsetY);
        float closingSpeed = speed;
        if (offsetLength >= 0.03f)
        {
            float radialVelocity = (offsetX * velocityX + offsetY * velocityY) / offsetLength;
            closingSpeed = Math.Max(0f, -radialVelocity);
        }
        return Math.Min(closingSpeed / Math.Max(fastAimThreshold, 0.01f), 1f);
    }

    private static int Sign(float value) => value > 0f ? 1 : value < 0f ? -1 : 0;

    internal static bool IsRestorePending(bool active, bool releaseAttempted, bool ownsPose)
    {
        return !active && releaseAttempted && ownsPose;
    }

    internal static bool CanReleasePendingRestoreSlot(bool ownerDestroyed, bool hasPendingRestore)
    {
        return ownerDestroyed || !hasPendingRestore;
    }

    internal static bool ShouldAdoptSainTarget(float? current, float? observed, float? written)
    {
        if (!current.HasValue) return false;
        bool differsFromOurWrite = written.HasValue && Math.Abs(current.Value - written.Value) >= 0.001f;
        bool differsFromObservation = !observed.HasValue || Math.Abs(current.Value - observed.Value) >= 0.001f;
        return differsFromOurWrite || (!written.HasValue && differsFromObservation);
    }

    internal static float SelectSainRestoreTarget(float sainTarget, bool hasVanillaTarget,
        float vanillaTarget, int lastSainSequence, int lastVanillaSequence)
    {
        return hasVanillaTarget && lastVanillaSequence > lastSainSequence ? vanillaTarget : sainTarget;
    }

    internal static bool ShouldRestoreSprintAfterStand(DodgeKind kind, int leanDirection)
    {
        return kind == DodgeKind.Stand && leanDirection == 0;
    }

    internal static bool ShouldSuppressSprint(DodgeKind kind, float targetPose)
    {
        return kind == DodgeKind.Crouch || kind == DodgeKind.QuickCrouch || targetPose < 0.999f;
    }

    internal static bool ShouldRestoreSprintBeforeLean(DodgeKind kind, int leanDirection, bool canLean)
    {
        return kind != DodgeKind.HeadTilt || leanDirection == 0 || !canLean;
    }

    internal static bool ShouldRestoreMoverSprint(bool targetStand, bool requested) => targetStand && requested;

    internal static bool ShouldRestorePhysicalSprint(bool targetStand, bool requestedPhysical,
        bool requestedMover, bool hasMoverLease)
    {
        return targetStand && requestedPhysical && (!hasMoverLease || requestedMover);
    }

    internal static bool UpdatePhysicalSprintIntent(bool current, bool requested, bool preserveIntent)
    {
        return preserveIntent ? current : requested;
    }

    internal static bool CanFinishSprintRestore(float pose, float smoothedPose, float targetPose)
    {
        if (targetPose < 0.999f)
            return Math.Abs(pose - targetPose) < 0.001f && Math.Abs(smoothedPose - targetPose) < 0.001f;
        return pose >= 0.999f && smoothedPose >= 0.999f;
    }
}

internal static class HeadRotationMath
{
    internal static bool SameRotation(Quaternion first, Quaternion second)
    {
        return Quaternion.Angle(first, second) < 0.01f;
    }

    internal static Quaternion RemoveOwnedRotation(Quaternion current, Quaternion applied, Quaternion restore)
    {
        return SameRotation(current, applied) ? restore : current;
    }

    internal static Quaternion ApplyOffset(Quaternion baseline, Quaternion offset)
    {
        return baseline * offset;
    }
}
