using System;
using System.Runtime.CompilerServices;
using EFT;
using UnityEngine;

namespace AimDodge;

internal sealed class DodgeState
{
    private readonly BotOwner _bot;
    private readonly Player _player;
    private readonly string _profileId;
    private PoseRestoreTracker _poseRestore;
    private float? _unconfirmedNativePose;
    private bool _hasForcedPose;
    private float? _lastObservedSainPose;
    private float? _lastWrittenSainPose;
    private bool _hasForcedSainPose;
    private bool _hasDeferredPoseRestore;
    private bool _hasDeferredSainRestore;
    private bool _hasDeferredSprintRestore;
    private bool _deferredRestoreMoverSprint;
    private bool _deferredRestorePhysicalSprint;
    private bool _hasSuppressedMoverSprint;
    private bool _hasSuppressedPhysicalSprint;
    private bool _restoreMoverSprinting;
    private bool _restorePhysicalSprinting;
    private bool _sainControlsPose;
    private bool _hasPendingVanillaPose;
    private float _pendingVanillaPose;
    private int _intentSequence;
    private int _lastSainIntentSequence;
    private int _lastVanillaIntentSequence;
    private DodgeKind _kind;
    private DodgeKind _kindBeforeQuickCrouch;
    private int _tiltDirectionBeforeQuickCrouch;
    private int _leanDirectionBeforeQuickCrouch;
    private bool _headActiveBeforeQuickCrouch;
    private float _quickCrouchUntil;
    private float _quickCrouchRestoreDeadline;
    private float _nextQuickCrouchAt;
    private bool _quickCrouchRestoring;
    private bool _quickCrouchFromFire;
    private ScreenOffset _liveAimOffset;
    private bool _hasLiveAimOffset;
    private bool _hasConfirmedLiveDirection;
    private float _cameraYawSpeed;
    private float _directionReferenceOffsetX;
    private bool _hasDirectionReference;
    private int _tiltDirection;
    private int _leanDirection;
    private int _appliedLeanDirection;
    private bool _hasForcedTilt;
    private float _restoreTilt;
    private float _lastObservedTilt;
    private float _leanTarget;
    private AimRegion _aimRegion;
    private AimRegion _observedAimRegion;
    private AimRegionTracker _aimRegions;
    private Vector3 _referenceLocalAnchor;
    private bool _hasReferenceAnchor;
    private bool _referenceUsesImitation;
    private bool _referenceUsesAccumulation;
    private bool _referenceRootUsesImitation;
    private bool _referenceRootUsesAccumulation;
    private bool _wasSelfMotionSettling;
    private bool _resetAimVelocityOnNextSample;
    private float _selfMotionSettleUntil;
    private int _referenceAnchorId;
    private int _referenceRootId;
    private int _referenceRootOriginalId;
    private AimMotion _aimMotion;
    private float? _lastAimAt;
    private float _firePressureUntil;
    private FireManeuverRequest _fireManeuverRequest;
    private float _nextAdaptiveDecision;
    private float _nextManeuverChange;
    private float _maneuverHold;
    private float _nextDirectionChange;
    private float _trackingPressure;
    private float? _previousTrackingPressure;
    private Quaternion _restoreNeckRotation;
    private Quaternion _restoreHeadRotation;
    private Quaternion _appliedNeckRotation;
    private Quaternion _appliedHeadRotation;
    private Transform _ownedNeck;
    private BifacialTransform _ownedHead;
    private float _headYawAngle;
    private float _headRollAngle;
    private bool _hasHeadRotation;
    private bool _headActive;
    private bool _hasAppliedNeckRotation;
    private bool _hasAppliedHeadRotation;
    private bool _pendingPhysicsSync;
    private bool _headRotationCaptured;
    private bool _active = true;
    private bool _releaseAttempted;
    private string _lastPoseFailure;
    private float _nextPoseFailureLog;
    private SainPoseLease _sain;
    private float _nextSainAttach;
    private int _testStep;
    private float? _nextTestSwitch;

    private DodgeState(BotOwner bot, Player player, DodgeKind kind, int tiltDirection, int leanDirection)
    {
        _bot = bot;
        _player = player;
        _profileId = bot.ProfileId;
        _kind = kind;
        _poseRestore = new PoseRestoreTracker(bot.Mover is BotMoverBTR ? player.PoseLevel : bot.Mover?.TargetPose ?? player.PoseLevel);
        _tiltDirection = tiltDirection;
        _leanDirection = leanDirection;
        _headActive = tiltDirection != 0 && CanUseHeadTilt(player);
        _maneuverHold = Plugin.Instance.ManeuverHold;
        _restoreTilt = MovementOutput.GetTilt(player.MovementContext);
        _lastObservedTilt = _restoreTilt;
    }

    internal static DodgeState Start(BotOwner bot, DodgeKind kind, int tiltDirection, int leanDirection = 0)
    {
        var player = bot?.GetPlayer;
        return player == null ? null : new DodgeState(bot, player, kind, tiltDirection, leanDirection);
    }

    internal BotOwner Bot => _bot;
    internal Player Player => _player;
    internal string ProfileId => _profileId;
    internal DodgeKind Kind => _kind;
    internal int TiltDirection => _tiltDirection;
    internal int LeanDirection => _leanDirection;
    internal bool IsActive => _active;
    internal bool HasSain => _sain != null;
    internal string LastPoseFailure => _lastPoseFailure;
    internal bool HasPendingRestore => DodgePolicy.IsRestorePending(
        _active, _releaseAttempted, _hasForcedPose || _hasForcedSainPose || _hasDeferredPoseRestore
        || _hasDeferredSainRestore || _hasDeferredSprintRestore || _hasForcedTilt
        || _hasAppliedNeckRotation || _hasAppliedHeadRotation || _pendingPhysicsSync || HasSuppressedSprint);
    internal bool CanRetryRestore => _bot != null && !_bot.IsDead && _bot.Mover != null && _player != null;
    internal bool IsDestroyed => _bot == null || _player == null || _bot.IsDead;
    internal bool HasPendingHeadRestore => _hasAppliedNeckRotation || _hasAppliedHeadRotation || _pendingPhysicsSync;
    internal float LastSeenAt { get; private set; }
    internal float ReadyAt { get; private set; }
    internal Transform Neck => _player?.PlayerBones?.Neck;
    internal BifacialTransform Head => _player?.PlayerBones?.Head;
    internal bool CanTilt => CanUseHeadTilt(_player);
    internal static bool CanUseHeadTilt(Player player)
    {
        var head = player?.PlayerBones?.Head;
        return player != null && Plugin.Instance.HeadPatchAvailable && !player.UsedSimplifiedSkeleton
            && (player.EnabledAnimators & Player.EAnimatorMask.IK) != 0
            && player.PlayerBones?.Neck != null && head?.Original != null
            && !head.UseImitation && !head.AccumulatePositionAndRotation;
    }
    internal bool HeadOutputRequired => _headActive;
    internal bool ControlsPhysicalPose => _active && IsPhysicalKind(_kind) && CanDrivePhysicalPose();
    internal bool ControlsLeanOutput => (_active || HasPendingRestore) && _hasForcedTilt && CanLean;
    internal bool ControlsHeadOutput => _active && _headActive;
    internal bool CanLean => CanUseBodyLean(_player);
    internal static bool CanUseBodyLean(Player player)
    {
        return Plugin.Instance != null && Plugin.Instance.EnableBodyLean && Plugin.Instance.TiltPatchAvailable
            && player?.MovementContext != null && !player.UsedSimplifiedSkeleton
            && !player.MovementContext.InMountState;
    }

    internal void Observe(float now, AimObservation observation, Camera camera, float expectedObservationGap,
        bool extendsAimLease = true)
    {
        if (!_nextTestSwitch.HasValue)
            _nextTestSwitch = now + Plugin.Instance.TestSwitchInterval;
        float elapsed = _lastAimAt.HasValue ? now - _lastAimAt.Value : 0f;
        bool fireDriven = !extendsAimLease;
        bool firePressure = fireDriven || now < _firePressureUntil;
        bool selfMotionPending = !DodgePolicy.IsAimSampleSettled(now, _selfMotionSettleUntil);
        bool observationGap = _lastAimAt.HasValue && elapsed > expectedObservationGap;
        if (observationGap)
        {
            _aimRegions.ClearCandidate();
            _previousTrackingPressure = null;
        }
        _observedAimRegion = observation.Region;
        float regionConfirmation = Math.Max(0.15f, Plugin.Instance.ManeuverHold);
        bool regionChanged = _aimRegions.Observe(observation.Region, now, regionConfirmation, fireDriven);
        _aimRegion = _aimRegions.Current;
        bool referenceChanged = !_hasReferenceAnchor || _referenceAnchorId != observation.ReferenceAnchorId
            || _referenceRootId != observation.ReferenceRootId
            || _referenceRootOriginalId != observation.ReferenceRootOriginalId
            || _referenceUsesImitation != observation.ReferenceUsesImitation
            || _referenceUsesAccumulation != observation.ReferenceUsesAccumulation
            || _referenceRootUsesImitation != observation.ReferenceRootUsesImitation
            || _referenceRootUsesAccumulation != observation.ReferenceRootUsesAccumulation;
        if (referenceChanged)
        {
            _referenceAnchorId = observation.ReferenceAnchorId;
            _referenceRootId = observation.ReferenceRootId;
            _referenceRootOriginalId = observation.ReferenceRootOriginalId;
            _referenceUsesImitation = observation.ReferenceUsesImitation;
            _referenceUsesAccumulation = observation.ReferenceUsesAccumulation;
            _referenceRootUsesImitation = observation.ReferenceRootUsesImitation;
            _referenceRootUsesAccumulation = observation.ReferenceRootUsesAccumulation;
            _referenceLocalAnchor = AimReferenceMath.CaptureLocal(observation.ReferenceRootPosition,
                observation.ReferenceRootRotation, observation.ReferenceAnchor);
            _hasReferenceAnchor = true;
        }
        if (regionChanged) _previousTrackingPressure = null;

        var referenceAnchor = AimReferenceMath.Resolve(observation.ReferenceRootPosition,
            observation.ReferenceRootRotation, _referenceLocalAnchor);
        ScreenOffset offset;
        if (camera == null)
        {
            offset = observation.ViewportOffset;
        }
        else if (!AimScanner.TryCalculateOffset(camera, referenceAnchor, out offset))
        {
            _hasReferenceAnchor = false;
            _hasLiveAimOffset = false;
            return;
        }

        if (extendsAimLease) LastSeenAt = now;
        _cameraYawSpeed = observation.CameraYawSpeed;
        _hasLiveAimOffset = DodgePolicy.ShouldUseLiveAnchor(observation.Region, _aimRegion,
            selfMotionPending, firePressure);
        if (_hasLiveAimOffset) _liveAimOffset = observation.LiveAnchorOffset;
        bool resetVelocity = _resetAimVelocityOnNextSample
            || DodgePolicy.ShouldResetAimVelocity(_lastAimAt.HasValue,
                regionChanged, referenceChanged, observationGap);
        _resetAimVelocityOnNextSample = false;
        _wasSelfMotionSettling = selfMotionPending && !firePressure;
        _aimMotion = DodgePolicy.ObserveAim(_aimMotion, offset, elapsed, resetVelocity);
        _lastAimAt = now;
        if (referenceChanged || observationGap || !_hasDirectionReference)
        {
            _directionReferenceOffsetX = _aimMotion.OffsetX;
            _hasDirectionReference = true;
        }
        if (elapsed == 0f)
        {
            _nextManeuverChange = now + Math.Max(_maneuverHold, 0.35f);
        }
    }

    internal void RefreshFirePressure(float now, float duration)
    {
        if (now >= _firePressureUntil) _fireManeuverRequest.ResetRejections();
        _firePressureUntil = Math.Max(_firePressureUntil, now + Math.Max(0f, duration));
        _fireManeuverRequest.Request();
        if (_fireManeuverRequest.Ready(now)) _nextAdaptiveDecision = 0f;
    }

    internal void MarkReleased(float now)
    {
        ReadyAt = now + (Plugin.Instance.TestMode ? Plugin.Instance.TestCooldown : Plugin.Instance.Cooldown);
    }

    internal bool Expired(float now)
    {
        return Expired(now, 0f);
    }

    internal bool Expired(float now, float observationGrace)
    {
        float duration = Plugin.Instance.TestMode ? Plugin.Instance.TestAimLossHold : Plugin.Instance.Duration;
        return DodgePolicy.Expired(now, LastSeenAt, duration, observationGrace, _firePressureUntil);
    }

    internal bool IsValid()
    {
        return _bot != null && _bot.Mover != null && _player != null && !_bot.IsDead;
    }

    internal void AdvanceTestMode(float now)
    {
        if (!Plugin.Instance.TestMode || now < (_nextTestSwitch ?? now)) return;

        _nextTestSwitch = now + Plugin.Instance.TestSwitchInterval;
        _testStep++;
        bool canTilt = CanTilt;
        bool canLean = CanLean;
        var nextKind = DodgePolicy.NextFinalTestKind(_testStep, canTilt, canLean);
        int nextTilt = DodgePolicy.TestTiltDirection(_testStep);
        int nextLean = canLean ? DodgePolicy.TestLeanDirection(_testStep) : 0;
        bool previousHeadActive = _headActive;
        if (_kind == DodgeKind.HeadTilt && nextKind != DodgeKind.HeadTilt)
        {
            RestoreHead();
            _headActive = false;
        }
        if (nextKind == DodgeKind.HeadTilt) _headActive = true;
        if (nextKind == DodgeKind.HeadTilt && IsPhysicalKind(_kind))
        {
            var previousKind = _kind;
            int previousLean = _leanDirection;
            _kind = DodgeKind.HeadTilt;
            _leanDirection = 0;
            if (!RestorePose(false))
            {
                _kind = previousKind;
                _leanDirection = previousLean;
                _headActive = previousHeadActive;
                return;
            }
        }

        _kind = nextKind;
        _tiltDirection = nextTilt;
        _leanDirection = nextLean;
        if (IsPhysicalKind(_kind) || _leanDirection != 0 || _tiltDirection != 0)
            BeginSelfMotionSettle(now, Math.Max(_maneuverHold, 0.2f));
        if (IsPhysicalKind(_kind) && !ApplyPose(now))
            SwitchToHeadTilt();
    }

    internal bool ApplyImmediateFireReaction(float now)
    {
        if (!UpdateAdaptiveDecision(now)) return false;
        return ApplyPose(now) || SwitchToHeadTilt();
    }

    internal bool ApplyInitialPose(float now)
    {
        if (IsPhysicalKind(_kind) || _leanDirection != 0 || _tiltDirection != 0)
            BeginSelfMotionSettle(now, Math.Max(_maneuverHold, 0.2f));
        return ApplyPose(now);
    }

    internal bool UpdateAdaptiveDecision(float now)
    {
        bool canDrivePhysical = CanDrivePhysicalPose();
        bool deferredReady = canDrivePhysical && (!HasDeferredPhysicalRestore || RestoreDeferredPhysicalOutput());
        bool physicalFallback = IsPhysicalKind(_kind) && (!canDrivePhysical || !deferredReady);
        if (!canDrivePhysical && (physicalFallback || HasSuppressedSprint
                || _hasForcedPose || _hasForcedSainPose))
            AbandonPhysicalOutput();
        if (physicalFallback)
        {
            if (CanTilt)
                SwitchToHeadTilt();
            else
            {
                _kind = DodgeKind.Stand;
                _tiltDirection = 0;
                _leanDirection = 0;
                _headActive = false;
                RestoreTilt();
                RestoreHead();
            }
        }
        if (!CanLean && _hasForcedTilt)
        {
            _leanDirection = 0;
            RestoreTilt();
        }
        if (_kind == DodgeKind.QuickCrouch)
        {
            bool updated = UpdateQuickCrouch(now);
            if (updated && _kind != DodgeKind.QuickCrouch && now < _firePressureUntil
                && _fireManeuverRequest.Ready(now)) return UpdateAdaptiveDecision(now);
            return updated;
        }
        bool firePressure = now < _firePressureUntil;
        bool forceManeuver = firePressure && _fireManeuverRequest.Ready(now);
        bool quickCrouchReady = Plugin.Instance.EnableQuickCrouch && now >= _nextQuickCrouchAt
            && CanDrivePhysicalPose()
            && DodgePolicy.CanPulseQuickCrouch(_poseRestore.RestorePose, _player.Physical.MaxPoseLevel);
        bool fireSwitchLimited = firePressure && now < _fireManeuverRequest.NextAllowedAt;
        bool selfMotionSettling = _wasSelfMotionSettling
            || !DodgePolicy.IsAimSampleSettled(now, _selfMotionSettleUntil);
        if (!DodgePolicy.CanEvaluateAdaptiveDecision(Plugin.Instance.TestMode,
                Plugin.Instance.AdaptiveEvasion, forceManeuver, firePressure,
                selfMotionSettling, now >= _nextAdaptiveDecision)) return true;
        _nextAdaptiveDecision = now + Plugin.Instance.DecisionInterval;

        float pressureLiveOffsetX = _hasLiveAimOffset ? _liveAimOffset.X : float.NaN;
        float pressureLiveOffsetY = _hasLiveAimOffset ? _liveAimOffset.Y : float.NaN;
        float pressure = DodgePolicy.CalculateTrackingPressure(_aimMotion.OffsetX, _aimMotion.OffsetY,
            _aimMotion.VelocityX, _aimMotion.VelocityY, Plugin.Instance.FastAimThreshold,
            pressureLiveOffsetX, pressureLiveOffsetY);
        float pressureDelta = _previousTrackingPressure.HasValue ? pressure - _previousTrackingPressure.Value : 0f;
        _previousTrackingPressure = pressure;
        _trackingPressure = pressure;

        int previousDirection = _tiltDirection != 0 ? _tiltDirection : _leanDirection != 0 ? _leanDirection : 1;
        int fallback = DodgePolicy.SelectFallbackDirection(previousDirection);
        float liveOffsetX = _hasLiveAimOffset && DodgePolicy.ShouldUseLiveDirection(_aimMotion.OffsetX,
            _directionReferenceOffsetX, _cameraYawSpeed, firePressure) ? _liveAimOffset.X : float.NaN;
        _hasConfirmedLiveDirection = !float.IsNaN(liveOffsetX)
            && Math.Abs(liveOffsetX) >= DodgePolicy.LiveDirectionThreshold;
        var decision = DodgePolicy.ChooseAdaptiveState(_aimRegion, _aimMotion.OffsetX, _aimMotion.OffsetY,
            _aimMotion.VelocityX, _aimMotion.VelocityY, Plugin.Instance.FastAimThreshold,
            _kind, CanTilt, CanLean, fallback, pressureDelta, liveOffsetX,
            pressureLiveOffsetX, pressureLiveOffsetY);
        if (forceManeuver)
        {
            var currentOutput = CaptureManeuverOutput();
            decision = DodgePolicy.ChooseFireManeuver(decision, _kind, currentOutput,
                CanTilt, CanLean, CanDrivePhysicalPose(), _poseRestore.RestorePose,
                _player?.MovementContext != null ? _player.Physical.MaxPoseLevel : 1f,
                _fireManeuverRequest, now, Plugin.Instance.EnableQuickCrouch,
                quickCrouchReady);
        }
        decision = DodgePolicy.HoldStandingFireDecision(decision, _kind,
            firePressure, CanDrivePhysicalPose(), forceManeuver);
        bool applied = ApplyAdaptiveDecision(decision, now, forceManeuver, fireSwitchLimited);
        if (forceManeuver)
        {
            if (!applied) _fireManeuverRequest.Reject(decision, now);
            _fireManeuverRequest.Complete(now, Math.Max(Plugin.Instance.DecisionInterval,
                Plugin.Instance.HeadCorrectionInterval), applied);
        }
        return true;
    }

    private bool ApplyAdaptiveDecision(ManeuverDecision decision, float now, bool forceManeuver = false,
        bool fireSwitchLimited = false)
    {
        float closingMotion = DodgePolicy.CalculateClosingMotion(_aimMotion.OffsetX, _aimMotion.OffsetY,
            _aimMotion.VelocityX, _aimMotion.VelocityY, Plugin.Instance.FastAimThreshold);
        var previousKind = _kind;
        int previousLeanDirection = _leanDirection;
        int previousTiltDirection = _tiltDirection;
        bool previousHeadActive = _headActive;
        var previousOutput = CaptureManeuverOutput();
        float previousManeuverHold = _maneuverHold;
        float previousNextManeuverChange = _nextManeuverChange;
        float previousNextDirectionChange = _nextDirectionChange;
        float previousNextQuickCrouchAt = _nextQuickCrouchAt;
        float previousDirectionReferenceOffsetX = _directionReferenceOffsetX;
        bool previousHasDirectionReference = _hasDirectionReference;
        int currentDirection = _tiltDirection != 0 ? _tiltDirection : _leanDirection != 0 ? _leanDirection : 1;
        bool confirmedLiveReversal = !fireSwitchLimited && (forceManeuver
            || DodgePolicy.ShouldBypassDirectionCooldown(
                _hasConfirmedLiveDirection, _liveAimOffset.X, currentDirection));
        bool changed = false;
        if (!forceManeuver && decision.Kind != _kind
            && (fireSwitchLimited || now < _nextManeuverChange)
            && (_kind != DodgeKind.Crouch || !CanTilt && !CanLean))
        {
            decision = DodgePolicy.HoldCurrentManeuver(_kind, decision.TiltDirection,
                decision.LeanDirection, CanTilt, CanLean);
        }
        if (decision.Kind != _kind)
        {
            if (decision.Kind == DodgeKind.HeadTilt && IsPhysicalKind(_kind))
            {
                int previousLean = _leanDirection;
                _leanDirection = 0;
                if (!RestorePose(false, decision.LeanDirection))
                {
                    _leanDirection = previousLean;
                    return false;
                }
            }

            if (decision.Kind == DodgeKind.QuickCrouch && _kind != DodgeKind.QuickCrouch)
                StartQuickCrouch(now);
            else
                _kind = decision.Kind;
            _maneuverHold = _kind == DodgeKind.QuickCrouch
                ? Math.Max(0f, _quickCrouchRestoreDeadline - now)
                : NextManeuverHold();
            _tiltDirection = decision.TiltDirection;
            _leanDirection = decision.LeanDirection;
            _nextManeuverChange = now + _maneuverHold;
            _nextDirectionChange = now + Plugin.Instance.HeadCorrectionInterval;
            BeginSelfMotionSettle(now, Math.Max(_maneuverHold, 0.2f));
            changed = true;
        }
        else if (!fireSwitchLimited && (now >= _nextDirectionChange || confirmedLiveReversal))
        {
            if (decision.TiltDirection != 0 && decision.TiltDirection != _tiltDirection)
            {
                _tiltDirection = decision.TiltDirection;
                changed = true;
            }
            else if (decision.TiltDirection == 0 && _tiltDirection != 0)
            {
                _tiltDirection = 0;
                changed = true;
            }
            if (decision.LeanDirection != 0 && decision.LeanDirection != _leanDirection)
            {
                _leanDirection = decision.LeanDirection;
                changed = true;
            }
            else if (decision.LeanDirection == 0 && _leanDirection != 0)
            {
                _leanDirection = 0;
                changed = true;
            }
            if (changed)
            {
                BeginSelfMotionSettle(now, Plugin.Instance.DecisionInterval, false);
                _nextDirectionChange = now + Plugin.Instance.HeadCorrectionInterval;
            }
        }

        if (_tiltDirection != previousTiltDirection || _leanDirection != previousLeanDirection)
        {
            _directionReferenceOffsetX = _aimMotion.OffsetX;
            _hasDirectionReference = true;
        }

        _headActive = decision.TiltDirection != 0 && CanTilt;
        if (!_headActive) RestoreHead();
        bool headOnlyDuringPhysicalBlock = forceManeuver && CanTilt && !CanDrivePhysicalPose();
        if (IsPhysicalKind(_kind) && !headOnlyDuringPhysicalBlock && !ApplyPose(now))
        {
            if (_kind == DodgeKind.QuickCrouch && previousKind != DodgeKind.QuickCrouch
                && !_hasForcedPose)
            {
                _kind = previousKind;
                _tiltDirection = previousTiltDirection;
                _leanDirection = previousLeanDirection;
                _headActive = previousHeadActive;
                _maneuverHold = previousManeuverHold;
                _nextManeuverChange = previousNextManeuverChange;
                _nextDirectionChange = previousNextDirectionChange;
                _nextQuickCrouchAt = previousNextQuickCrouchAt;
                _directionReferenceOffsetX = previousDirectionReferenceOffsetX;
                _hasDirectionReference = previousHasDirectionReference;
                return false;
            }
            if (!SwitchToHeadTilt())
            {
                if (_kind == DodgeKind.QuickCrouch && previousKind != DodgeKind.QuickCrouch) return false;
                _kind = previousKind;
                _tiltDirection = previousTiltDirection;
                _leanDirection = previousLeanDirection;
                _headActive = previousHeadActive;
                _maneuverHold = previousManeuverHold;
                _nextManeuverChange = previousNextManeuverChange;
                _nextDirectionChange = previousNextDirectionChange;
                _directionReferenceOffsetX = previousDirectionReferenceOffsetX;
                _hasDirectionReference = previousHasDirectionReference;
                return false;
            }
            return !forceManeuver || DodgePolicy.ManeuverOutputChanged(previousOutput,
                CaptureManeuverOutput());
        }
        if (_kind == DodgeKind.HeadTilt && !ApplyPose(now))
        {
            _leanDirection = _appliedLeanDirection;
            return false;
        }

        if (Plugin.Instance.DebugLog && (changed || previousHeadActive != _headActive))
        {
            Plugin.Log.LogInfo($"[AimDodge] {_profileId} maneuver {previousKind}->{_kind}; region={_aimRegion}, observedRegion={_observedAimRegion}, offset={_aimMotion.OffsetX:0.00},{_aimMotion.OffsetY:0.00}, live={_liveAimOffset.X:0.00},{_liveAimOffset.Y:0.00}, liveValid={_hasLiveAimOffset}, directionRef={_directionReferenceOffsetX:0.00}, velocity={_aimMotion.VelocityX:0.00},{_aimMotion.VelocityY:0.00}, closing={closingMotion:0.00}, pressure={_trackingPressure:0.00}, restorePose={_poseRestore.RestorePose:0.00}, reference=root-local, settling={now < _selfMotionSettleUntil}, fire={forceManeuver}, t={now:0.000}, head={_tiltDirection}, lean={_leanDirection}, quick={_kind == DodgeKind.QuickCrouch}, sainControls={_sain?.ControlsPose ?? false}.");
        }
        return !forceManeuver || DodgePolicy.ManeuverOutputChanged(previousOutput,
            CaptureManeuverOutput());
    }

    private ManeuverOutput CaptureManeuverOutput()
    {
        float pose = DodgePolicy.SelectPhysicalPose(_kind, _poseRestore.RestorePose);
        float maxPose = _player?.MovementContext != null ? _player.Physical.MaxPoseLevel : 1f;
        return new ManeuverOutput(Math.Min(pose, maxPose), _headActive ? _tiltDirection : 0,
            _appliedLeanDirection);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private float NextManeuverHold()
    {
        return Plugin.Instance.ManeuverHold * UnityEngine.Random.Range(0.85f, 1.2f);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SyncPhysicsTransforms() => Physics.SyncTransforms();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float CurrentTime() => Time.time;

    private void StartQuickCrouch(float now)
    {
        _kindBeforeQuickCrouch = _kind;
        _tiltDirectionBeforeQuickCrouch = _tiltDirection;
        _leanDirectionBeforeQuickCrouch = _leanDirection;
        _headActiveBeforeQuickCrouch = _headActive;
        _quickCrouchFromFire = now < _firePressureUntil;
        _kind = DodgeKind.QuickCrouch;
        _quickCrouchUntil = now + Plugin.Instance.QuickCrouchDuration;
        _quickCrouchRestoreDeadline = _quickCrouchUntil + Plugin.Instance.QuickCrouchDuration;
        _nextQuickCrouchAt = _quickCrouchUntil + Plugin.Instance.QuickCrouchCooldown;
        _quickCrouchRestoring = false;
        _nextManeuverChange = _quickCrouchRestoreDeadline;
        BeginSelfMotionSettle(now, Math.Min(Plugin.Instance.HeadCorrectionInterval,
            Plugin.Instance.QuickCrouchDuration));
        if (Plugin.Instance.DebugLog)
            Plugin.Log.LogInfo($"[AimDodge] {_profileId} quick crouch start; pressure={_trackingPressure:0.00}, restore={_poseRestore.RestorePose:0.00}, maxPose={_player.Physical.MaxPoseLevel:0.00}, pose={_player.PoseLevel:0.00}, smoothed={_player.MovementContext.SmoothedPoseLevel:0.00}.");
    }

    private bool UpdateQuickCrouch(float now)
    {
        if (!_quickCrouchRestoring)
        {
            if (DodgePolicy.ShouldKeepQuickCrouchPose(now, _quickCrouchUntil,
                _quickCrouchRestoreDeadline, _player.PoseLevel,
                _player.MovementContext.SmoothedPoseLevel, _player.Physical.MaxPoseLevel)) return true;
            _quickCrouchRestoring = true;
        }
        bool restored = _quickCrouchFromFire ? RestoreFireQuickCrouchPose() : RestorePose(false);
        if (!restored) return true;
        RestoreQuickCrouchOutput(now);
        _quickCrouchRestoring = false;
        _nextManeuverChange = now;
        BeginSelfMotionSettle(now, Plugin.Instance.DecisionInterval);
        if (Plugin.Instance.DebugLog)
            Plugin.Log.LogInfo($"[AimDodge] {_profileId} quick crouch restored {_kind}.");
        return true;
    }

    private bool RestoreFireQuickCrouchPose()
    {
        if (!CanDrivePhysicalPose())
        {
            AbandonPhysicalOutput();
            return false;
        }
        CaptureExternalTargets();
        bool ownedPose = _hasForcedPose;
        if (!ApplyPhysicalPose(1f, true))
        {
            _hasForcedPose = ownedPose;
            return false;
        }
        _hasForcedPose = true;
        bool restored = true;
        Exception failure = null;
        try
        {
            WriteNativePose(1f);
        }
        catch (Exception ex)
        {
            restored = false;
            failure = ex;
        }
        if (_sain?.HasOriginalTarget == true)
        {
            try
            {
                _hasForcedSainPose = true;
                bool targetReached = false;
                using (PoseWriteGuard.Enter()) targetReached = SainApi.SetTargetPose(_sain, 1f);
                float? current = _sain.CurrentTarget;
                bool sainRestored = targetReached && current.HasValue && Math.Abs(current.Value - 1f) < 0.001f;
                _lastObservedSainPose = current;
                _lastWrittenSainPose = sainRestored ? 1f : (float?)null;
                restored &= sainRestored;
            }
            catch (Exception ex)
            {
                restored = false;
                if (failure == null) failure = ex;
            }
        }
        if (_leanDirection == 0) RestoreSprint(1f);
        if (failure != null) throw new AggregateException("Fire quick-crouch restoration failed.", failure);
        return restored;
    }

    private void RestoreQuickCrouchOutput(float now)
    {
        _nextQuickCrouchAt = now + Plugin.Instance.QuickCrouchCooldown;
        if (_quickCrouchFromFire)
        {
            _kind = DodgeKind.Stand;
            _headActive = _tiltDirection != 0;
            _quickCrouchFromFire = false;
            return;
        }
        _kind = _kindBeforeQuickCrouch;
        _tiltDirection = _tiltDirectionBeforeQuickCrouch;
        _leanDirection = _leanDirectionBeforeQuickCrouch;
        _headActive = _headActiveBeforeQuickCrouch;
        if (!_headActive) RestoreHead();
    }

    private static bool IsPhysicalKind(DodgeKind kind)
    {
        return kind == DodgeKind.Crouch || kind == DodgeKind.QuickCrouch
            || kind == DodgeKind.Stand || kind == DodgeKind.BodyLean;
    }

    internal bool ApplyPose(float now)
    {
        if (!CanDrivePhysicalPose())
        {
            AbandonPhysicalOutput();
            return IsPhysicalKind(_kind) ? false : ApplyLean(_leanDirection);
        }
        if (_quickCrouchRestoring) return true;
        if (_kind == DodgeKind.HeadTilt)
        {
            if ((_hasForcedPose || _hasForcedSainPose || HasDeferredPhysicalRestore)
                && !RestorePose(false, _leanDirection)) return false;
            if (DodgePolicy.ShouldRestoreSprintBeforeLean(_kind, _leanDirection, CanLean))
                RestoreSprint();
            return ApplyLean(_leanDirection);
        }
        if (!IsPhysicalKind(_kind)) return true;
        if (HasDeferredPhysicalRestore && !RestoreDeferredPhysicalOutput()) return false;

        if (_sain == null && now >= _nextSainAttach)
        {
            _nextSainAttach = now + 1f;
            _sain = SainApi.TryAttach(_bot);
            if (_sain?.HasOriginalTarget == true)
            {
                _poseRestore.NoteExternalIntent(_sain.OriginalTarget);
                _lastObservedSainPose = _sain.CurrentTarget;
            }
        }

        CaptureExternalTargets();
        float pose = DodgePolicy.SelectPhysicalPose(_kind, _poseRestore.RestorePose);
        if (!ApplyPhysicalPose(pose))
        {
            ReportPoseFailure(now);
            return false;
        }
        _hasForcedPose = true;
        WriteNativePose(pose);

        if (_sain?.HasOriginalTarget == true)
        {
            _hasForcedSainPose = true;
            bool targetReached = false;
            using (PoseWriteGuard.Enter()) targetReached = SainApi.SetTargetPose(_sain, pose);
            float? current = _sain.CurrentTarget;
            _lastObservedSainPose = current;
            _lastWrittenSainPose = targetReached && current.HasValue && Math.Abs(current.Value - pose) < 0.001f
                ? pose : (float?)null;
        }
        if (DodgePolicy.ShouldRestoreSprintAfterStand(_kind, _leanDirection)) RestoreSprint(1f);
        return ApplyLean(_leanDirection);
    }

    private void WriteNativePose(float pose)
    {
        if (_bot?.Mover is BotMoverBTR)
        {
            _unconfirmedNativePose = null;
            return;
        }
        _unconfirmedNativePose = pose;
        try
        {
            using (PoseWriteGuard.Enter()) _bot.SetPose(pose);
        }
        catch
        {
            if (NativePoseMatches(pose))
            {
                _poseRestore.SyncObservedTarget(pose);
                _unconfirmedNativePose = null;
            }
            throw;
        }
        if (!NativePoseMatches(pose))
            throw new InvalidOperationException($"Native pose write did not reach target {pose:0.00}.");
        _poseRestore.SyncObservedTarget(pose);
        _unconfirmedNativePose = null;
    }

    private bool NativePoseMatches(float pose)
    {
        if (_bot?.Mover is BotMoverBTR) return true;
        return _bot?.Mover != null && Math.Abs(_bot.Mover.TargetPose - pose) < 0.001f;
    }

    internal bool EnforcePhysicalPose()
    {
        if (!CanDrivePhysicalPose())
        {
            AbandonPhysicalOutput();
            return true;
        }
        if (_quickCrouchRestoring) return true;
        if (!_active || !IsPhysicalKind(_kind)) return true;
        if (HasDeferredPhysicalRestore && !RestoreDeferredPhysicalOutput()) return true;
        return ApplyPhysicalPose(DodgePolicy.SelectPhysicalPose(_kind, _poseRestore.RestorePose));
    }

    private void ReportPoseFailure(float now)
    {
        if (!Plugin.Instance.DebugLog || now < _nextPoseFailureLog) return;
        _nextPoseFailureLog = now + 1f;
        Plugin.Log.LogWarning($"[AimDodge] {_profileId} pose failed: {_lastPoseFailure}; pose={_player.PoseLevel:0.00}, target={_bot.Mover?.TargetPose:0.00}, sprint={_player.IsSprintEnabled}, moverSprint={_bot.Mover?.Sprinting}, state={_player.MovementContext?.CurrentState?.Name}, sain={_sain != null}");
    }

    internal bool SwitchToHeadTilt()
    {
        if (_kind == DodgeKind.HeadTilt)
        {
            if ((_hasForcedPose || _hasForcedSainPose || HasDeferredPhysicalRestore)
                && !RestorePose(false, _leanDirection)) return false;
            return CanTilt;
        }
        if (!CanTilt) return false;
        var previousKind = _kind;
        int previousLean = _leanDirection;
        _kind = DodgeKind.HeadTilt;
        _leanDirection = 0;
        if (!RestorePose(false) && (_hasForcedPose || _hasForcedSainPose))
        {
            _kind = previousKind;
            _leanDirection = previousLean;
            return false;
        }
        if (_tiltDirection == 0) _tiltDirection = 1;
        _headActive = true;
        _maneuverHold = NextManeuverHold();
        _nextManeuverChange = CurrentTime() + _maneuverHold;
        _directionReferenceOffsetX = _aimMotion.OffsetX;
        _hasDirectionReference = true;
        BeginSelfMotionSettle(CurrentTime(), Math.Max(_maneuverHold, 0.2f));
        return true;
    }

    private void BeginSelfMotionSettle(float now, float duration, bool clearRegionCandidate = true)
    {
        _selfMotionSettleUntil = Math.Max(_selfMotionSettleUntil, now + duration);
        _wasSelfMotionSettling = true;
        _resetAimVelocityOnNextSample = true;
        _hasLiveAimOffset = false;
        _hasConfirmedLiveDirection = false;
        if (clearRegionCandidate) _aimRegions.ClearCandidate();
        _previousTrackingPressure = null;
    }

    internal void NoteExternalBotSprint()
    {
        if (!_active && !HasPendingRestore) return;
        _unconfirmedNativePose = null;
        _pendingVanillaPose = 1f;
        _hasPendingVanillaPose = true;
        _lastVanillaIntentSequence = ++_intentSequence;
        _poseRestore.NoteExternalIntent(1f);
    }

    internal void NoteExternalVanillaPose(float pose, bool sainEcho)
    {
        if (sainEcho) return;
        _unconfirmedNativePose = null;
        bool controls = _sain?.ControlsPose ?? false;
        if (controls || _sainControlsPose)
        {
            _pendingVanillaPose = pose;
            _hasPendingVanillaPose = true;
            _lastVanillaIntentSequence = ++_intentSequence;
            return;
        }
        _poseRestore.NoteExternalIntent(pose);
        _hasPendingVanillaPose = false;
    }

    internal void NoteExternalSainPose(float pose)
    {
        if (_sain == null) return;
        _unconfirmedNativePose = null;
        _sain.OriginalTarget = pose;
        _sain.HasOriginalTarget = true;
        _lastWrittenSainPose = null;
        _lastSainIntentSequence = ++_intentSequence;
        _poseRestore.NoteExternalIntent(pose);
    }

    internal void SuppressExternalMoverSprint(ref bool enable)
    {
        if (!_active && !HasPendingRestore) return;
        if (_hasDeferredSprintRestore)
        {
            _restoreMoverSprinting = enable;
            _deferredRestoreMoverSprint = true;
            return;
        }
        if (!ControlsPhysicalPose && !ControlsLeanOutput && !HasSuppressedSprint) return;
        if (!CanDrivePhysicalPose() && !CanLean)
        {
            AbandonPhysicalOutput();
            return;
        }
        if (enable) NoteExternalBotSprint();
        bool moverSprinting = _bot.Mover.Sprinting;
        bool physicalSprinting = _player.IsSprintEnabled;
        if (!HasSuppressedSprint) _restorePhysicalSprinting = physicalSprinting;
        _restoreMoverSprinting = enable;
        _hasSuppressedMoverSprint |= moverSprinting || enable;
        _hasSuppressedPhysicalSprint |= physicalSprinting;
        if (enable || moverSprinting || physicalSprinting)
        {
            enable = false;
            CancelSprint();
        }
    }

    internal void SuppressExternalPhysicalSprint(ref bool enable, bool preserveIntent = false)
    {
        if (!_active && !HasPendingRestore) return;
        if (_hasDeferredSprintRestore)
        {
            _restorePhysicalSprinting = DodgePolicy.UpdatePhysicalSprintIntent(
                _restorePhysicalSprinting, enable, preserveIntent);
            _deferredRestorePhysicalSprint = true;
            return;
        }
        if (!ControlsPhysicalPose && !ControlsLeanOutput && !HasSuppressedSprint) return;
        if (!CanDrivePhysicalPose() && !CanLean)
        {
            AbandonPhysicalOutput();
            return;
        }
        if (enable) NoteExternalBotSprint();
        bool moverSprinting = _bot.Mover.Sprinting;
        bool physicalSprinting = _player.IsSprintEnabled;
        if (!HasSuppressedSprint) _restoreMoverSprinting = moverSprinting;
        _restorePhysicalSprinting = DodgePolicy.UpdatePhysicalSprintIntent(
            _restorePhysicalSprinting, enable, preserveIntent);
        _hasSuppressedMoverSprint |= moverSprinting;
        _hasSuppressedPhysicalSprint |= physicalSprinting || enable;
        if (enable || moverSprinting || physicalSprinting)
        {
            enable = false;
            CancelSprint();
        }
    }

    private bool HasSuppressedSprint => _hasSuppressedMoverSprint || _hasSuppressedPhysicalSprint;

    private bool SuppressSprint()
    {
        bool moverSprinting = _bot.Mover.Sprinting;
        bool physicalSprinting = _player.IsSprintEnabled;
        if (!HasSuppressedSprint)
        {
            _restoreMoverSprinting = moverSprinting;
            _restorePhysicalSprinting = physicalSprinting;
        }
        _hasSuppressedMoverSprint |= moverSprinting;
        _hasSuppressedPhysicalSprint |= physicalSprinting;
        CancelSprint();
        return !_bot.Mover.Sprinting && !_player.IsSprintEnabled;
    }

    private void CancelSprint()
    {
        using (PoseWriteGuard.Enter())
        {
            if (_bot.Mover.Sprinting) _bot.Mover.Sprinting = false;
            if (_player.IsSprintEnabled) _player.EnableSprint(false);
        }
    }

    private void RestoreSprint(float? targetPose = null)
    {
        if (!HasSuppressedSprint) return;
        if (_player?.MovementContext == null)
        {
            _hasSuppressedMoverSprint = false;
            _hasSuppressedPhysicalSprint = false;
            _restoreMoverSprinting = false;
            _restorePhysicalSprinting = false;
            return;
        }
        float target = Mathf.Min(targetPose ?? _poseRestore.RestorePose, _player.Physical.MaxPoseLevel);
        if (!DodgePolicy.CanFinishSprintRestore(_player.PoseLevel,
            _player.MovementContext.SmoothedPoseLevel, target)) return;
        bool targetStand = target >= 0.999f;
        bool restoreMover = DodgePolicy.ShouldRestoreMoverSprint(targetStand, _restoreMoverSprinting);
        bool restorePhysical = DodgePolicy.ShouldRestorePhysicalSprint(targetStand, _restorePhysicalSprinting,
            _restoreMoverSprinting, _hasSuppressedMoverSprint);
        using (PoseWriteGuard.Enter())
        {
            if (_hasSuppressedMoverSprint)
                _bot.Mover.Sprinting = restoreMover;
            if (_hasSuppressedPhysicalSprint)
                _player.EnableSprint(restorePhysical && !_bot.Mover.NoSprint);
        }
        _hasSuppressedMoverSprint = false;
        _hasSuppressedPhysicalSprint = false;
    }

    internal void SmoothExternalPose(ref bool force)
    {
        if (force && ControlsPhysicalPose) force = false;
    }

    private bool ApplyLean(int direction)
    {
        if (direction == 0)
        {
            RestoreTilt();
            return true;
        }
        if (!CanLean)
        {
            RestoreTilt();
            return false;
        }
        if (!SuppressSprint()) return false;
        if (!_hasForcedTilt)
        {
            _restoreTilt = MovementOutput.GetTilt(_player.MovementContext);
            _lastObservedTilt = _restoreTilt;
            _hasForcedTilt = true;
        }
        _leanTarget = direction * Plugin.Instance.BodyLeanAngle;
        using (PoseWriteGuard.Enter()) MovementOutput.SetTilt(_player.MovementContext, _leanTarget);
        _appliedLeanDirection = direction;
        return true;
    }

    private void RestoreTilt()
    {
        if (!_hasForcedTilt) return;
        var context = _player?.MovementContext;
        if (context == null)
        {
            _hasForcedTilt = false;
            _leanTarget = 0f;
            _appliedLeanDirection = 0;
            return;
        }
        using (PoseWriteGuard.Enter()) MovementOutput.SetTilt(context, _restoreTilt);
        _hasForcedTilt = false;
        _leanTarget = 0f;
        _appliedLeanDirection = 0;
    }

    internal void NoteExternalTilt(ref float tilt, ref bool force)
    {
        if (Math.Abs(tilt - _lastObservedTilt) >= 0.001f)
            _restoreTilt = tilt;
        _lastObservedTilt = tilt;
        if (_hasForcedTilt && !CanLean)
        {
            RestoreTilt();
            return;
        }
        if (_hasForcedTilt && CanLean && (_active || HasPendingRestore))
        {
            tilt = _leanTarget;
            force = false;
        }
    }

    private void UpdateSainControl()
    {
        bool controls = _sain?.ControlsPose ?? false;
        if (controls && !_sainControlsPose && _sain.HasOriginalTarget)
        {
            _poseRestore.NoteExternalIntent(_sain.OriginalTarget);
            _hasPendingVanillaPose = false;
        }
        else if (!controls && _sainControlsPose && _sain.HasOriginalTarget)
        {
            _poseRestore.NoteExternalIntent(DodgePolicy.SelectSainRestoreTarget(_sain.OriginalTarget,
                _hasPendingVanillaPose, _pendingVanillaPose, _lastSainIntentSequence, _lastVanillaIntentSequence));
            _poseRestore.SyncObservedTarget(_bot?.Mover != null && !(_bot.Mover is BotMoverBTR)
                ? _bot.Mover.TargetPose
                : _poseRestore.RestorePose);
            _lastObservedSainPose = _sain.CurrentTarget;
            _lastWrittenSainPose = null;
            _hasPendingVanillaPose = false;
        }
        _sainControlsPose = controls;
    }

    internal void BeforeHeadRotation()
    {
        _headRotationCaptured = false;
        if (!_active) return;
        if (!_headActive || _player.CustomAnimationsAreProcessing)
        {
            RestoreHead();
            return;
        }

        var neck = _hasAppliedNeckRotation ? _ownedNeck : Neck;
        var head = _hasAppliedHeadRotation ? _ownedHead : Head;
        if (_hasAppliedNeckRotation && neck == null) _hasAppliedNeckRotation = false;
        if (_hasAppliedHeadRotation && head?.Original == null) _hasAppliedHeadRotation = false;
        if (neck == null && head?.Original == null) return;
        if (neck != null)
        {
            if (_hasAppliedNeckRotation && HeadRotationMath.SameRotation(neck.localRotation, _appliedNeckRotation))
            {
                neck.localRotation = _restoreNeckRotation;
                _pendingPhysicsSync = true;
            }
            else
            {
                _hasAppliedNeckRotation = false;
            }
        }
        if (head?.Original != null)
        {
            if (_hasAppliedHeadRotation && HeadRotationMath.SameRotation(head.localRotation, _appliedHeadRotation))
            {
                head.localRotation = _restoreHeadRotation;
                _pendingPhysicsSync = true;
            }
            else
            {
                _hasAppliedHeadRotation = false;
            }
        }
        _hasHeadRotation = true;
        _headRotationCaptured = true;
    }

    internal bool ApplyHeadTilt()
    {
        if (!_headActive) return true;
        if (!_headRotationCaptured) return true;
        _headRotationCaptured = false;

        var neck = Neck;
        var head = Head;
        if (neck == null && head?.Original == null) return false;

        float delta = Mathf.Clamp(Time.deltaTime, 1f / 240f, 0.1f);
        delta *= AimDodgeRuntime.GetHeadAnimationMultiplier(_player);
        float blend = 1f - Mathf.Exp(-delta * 14f);
        _headYawAngle = Mathf.Lerp(_headYawAngle, Plugin.Instance.HeadTurnAngle * _tiltDirection, blend);
        _headRollAngle = Mathf.Lerp(_headRollAngle,
            Plugin.Instance.HeadTiltAngle * DodgePolicy.HeadRollDirection(_tiltDirection), blend);
        bool hasNeck = neck != null;
        bool hasHead = head?.Original != null;
        float neckShare = hasNeck ? (hasHead ? 0.4f : 1f) : 0f;
        float headShare = hasHead ? (hasNeck ? 0.6f : 1f) : 0f;
        float neckYawShare = hasNeck ? (hasHead ? 0.35f : 1f) : 0f;
        float headYawShare = hasHead ? (hasNeck ? 0.65f : 1f) : 0f;
        var neckOffset = Quaternion.Euler(0f, _headYawAngle * neckYawShare, _headRollAngle * neckShare);
        var headOffset = Quaternion.Euler(0f, _headYawAngle * headYawShare, _headRollAngle * headShare);
        if (hasNeck)
        {
            _ownedNeck = neck;
            _restoreNeckRotation = neck.localRotation;
            _appliedNeckRotation = HeadRotationMath.ApplyOffset(_restoreNeckRotation, neckOffset);
            neck.localRotation = _appliedNeckRotation;
            _hasAppliedNeckRotation = true;
        }
        if (hasHead)
        {
            _ownedHead = head;
            _restoreHeadRotation = head.localRotation;
            _appliedHeadRotation = HeadRotationMath.ApplyOffset(_restoreHeadRotation, headOffset);
            head.localRotation = _appliedHeadRotation;
            _hasAppliedHeadRotation = true;
        }
        Physics.SyncTransforms();
        _pendingPhysicsSync = false;
        return true;
    }

    internal bool Release()
    {
        _active = false;
        _headActive = false;
        _releaseAttempted = true;
        bool restored = true;
        try
        {
            if (_bot != null) restored = RestorePose();
        }
        finally
        {
            try { RestoreTilt(); }
            finally { RestoreHead(); }
        }
        _kind = DodgeKind.None;
        return restored && !(_hasAppliedNeckRotation || _hasAppliedHeadRotation || _pendingPhysicsSync);
    }

    internal bool RetryHeadRestore()
    {
        return RestoreHead();
    }

    internal bool RetryRestore()
    {
        bool canDrivePhysical = CanDrivePhysicalPose();
        if (!canDrivePhysical && (_hasForcedPose || _hasForcedSainPose || HasSuppressedSprint
                || HasDeferredPhysicalRestore))
            AbandonPhysicalOutput();
        CaptureExternalTargets();
        bool channelsRestored = true;
        Exception failure = null;
        if (canDrivePhysical && HasDeferredPhysicalRestore)
            AttemptRestoreStep(() => channelsRestored &= RestoreDeferredPhysicalOutput(), ref channelsRestored, ref failure);
        if (_hasForcedPose)
        {
            AttemptRestoreStep(() =>
            {
                WriteNativePose(_poseRestore.RestorePose);
            }, ref channelsRestored, ref failure);
            AttemptRestoreStep(() =>
            {
                if (ApplyPhysicalPose(_poseRestore.RestorePose, true) && NativePoseMatches(_poseRestore.RestorePose))
                {
                    _poseRestore.SyncObservedTarget(_poseRestore.RestorePose);
                    _hasForcedPose = false;
                }
                else channelsRestored = false;
            }, ref channelsRestored, ref failure);
        }
        if (_hasForcedSainPose && _sain != null)
        {
            AttemptRestoreStep(() =>
            {
                float? current = _sain.CurrentTarget;
                bool alreadyRestored = current.HasValue && Math.Abs(current.Value - _sain.OriginalTarget) < 0.001f;
                if (!alreadyRestored)
                {
                    using (PoseWriteGuard.Enter()) _sain.Restore();
                    current = _sain.CurrentTarget;
                }
                if (current.HasValue && Math.Abs(current.Value - _sain.OriginalTarget) < 0.001f)
                {
                    _lastObservedSainPose = current;
                    _lastWrittenSainPose = null;
                    _hasForcedSainPose = false;
                }
                else channelsRestored = false;
            }, ref channelsRestored, ref failure);
        }
        try { RestoreTilt(); }
        finally
        {
            try { RestoreHead(); }
            finally { RestoreSprint(); }
        }
        if (failure != null) throw new AggregateException("Pose restoration failed.", failure);
        bool restored = channelsRestored && !(_hasForcedPose || _hasForcedSainPose || HasDeferredPhysicalRestore || _hasForcedTilt
            || _hasAppliedNeckRotation || _hasAppliedHeadRotation || _pendingPhysicsSync);
        restored = !(_hasForcedPose || _hasForcedSainPose || HasDeferredPhysicalRestore || _hasAppliedNeckRotation
            || _hasAppliedHeadRotation || _pendingPhysicsSync || HasSuppressedSprint);
        if (restored) _releaseAttempted = false;
        return restored;
    }

    private void CaptureExternalTargets()
    {
        UpdateSainControl();
        if (_bot?.Mover != null && !(_bot.Mover is BotMoverBTR) && _sain?.ControlsPose != true)
        {
            float externalPose = _bot.Mover.TargetPose;
            if (_unconfirmedNativePose.HasValue) _poseRestore.SyncObservedTarget(externalPose);
            else _poseRestore.ObserveTarget(externalPose);
        }

        if (_sain == null) return;
        float? externalSainPose = _sain.CurrentTarget;
        if (!externalSainPose.HasValue) return;
        if (DodgePolicy.ShouldAdoptSainTarget(externalSainPose, _lastObservedSainPose, _lastWrittenSainPose))
        {
            _sain.OriginalTarget = externalSainPose.Value;
            _sain.HasOriginalTarget = true;
            _poseRestore.NoteExternalIntent(externalSainPose.Value);
            _lastWrittenSainPose = null;
        }
        _lastObservedSainPose = externalSainPose;
    }

    private bool RestorePose(bool waitForSprint = true, int nextLeanDirection = 0)
    {
        bool canDrivePhysical = _bot?.IsDead != true && CanDrivePhysicalPose();
        if (!canDrivePhysical && (_hasForcedPose || _hasForcedSainPose || HasSuppressedSprint
                || HasDeferredPhysicalRestore))
            AbandonPhysicalOutput();
        CaptureExternalTargets();
        bool restored = true;
        Exception failure = null;
        if (canDrivePhysical && HasDeferredPhysicalRestore)
            AttemptRestoreStep(() => restored &= RestoreDeferredPhysicalOutput(), ref restored, ref failure);
        if (_hasForcedPose)
        {
            AttemptRestoreStep(() =>
            {
                WriteNativePose(_poseRestore.RestorePose);
            }, ref restored, ref failure);
            AttemptRestoreStep(() =>
            {
                if (ApplyPhysicalPose(_poseRestore.RestorePose, true) && NativePoseMatches(_poseRestore.RestorePose))
                {
                    _poseRestore.SyncObservedTarget(_poseRestore.RestorePose);
                    _hasForcedPose = false;
                }
                else restored = false;
            }, ref restored, ref failure);
        }
        if (_hasForcedSainPose && _sain != null)
        {
            AttemptRestoreStep(() =>
            {
                using (PoseWriteGuard.Enter()) _sain.Restore();
                float? current = _sain.CurrentTarget;
                if (current.HasValue && Math.Abs(current.Value - _sain.OriginalTarget) < 0.001f)
                {
                    _lastObservedSainPose = current;
                    _lastWrittenSainPose = null;
                    _hasForcedSainPose = false;
                }
                else restored = false;
            }, ref restored, ref failure);
        }
        try { RestoreTilt(); }
        finally
        {
            try { RestoreHead(); }
            finally { if (nextLeanDirection == 0) RestoreSprint(); }
        }
        if (failure != null) throw new AggregateException("Pose restoration failed.", failure);
        return restored && (!waitForSprint || !HasSuppressedSprint);
    }

    private bool HasDeferredPhysicalRestore => _hasDeferredPoseRestore
        || _hasDeferredSainRestore || _hasDeferredSprintRestore;

    private void AbandonPhysicalOutput()
    {
        _hasDeferredPoseRestore |= _hasForcedPose;
        _hasDeferredSainRestore |= _hasForcedSainPose;
        _hasDeferredSprintRestore |= HasSuppressedSprint;
        _deferredRestoreMoverSprint |= _hasSuppressedMoverSprint;
        _deferredRestorePhysicalSprint |= _hasSuppressedPhysicalSprint;
        _hasForcedPose = false;
        _hasForcedSainPose = false;
        _hasSuppressedMoverSprint = false;
        _hasSuppressedPhysicalSprint = false;
        _quickCrouchRestoring = false;
    }

    private bool RestoreDeferredPhysicalOutput()
    {
        if (!CanDrivePhysicalPose()) return false;
        CaptureExternalTargets();
        bool restored = true;
        Exception failure = null;
        if (_hasDeferredPoseRestore)
        {
            AttemptRestoreStep(() =>
            {
                WriteNativePose(_poseRestore.RestorePose);
            }, ref restored, ref failure);
            AttemptRestoreStep(() =>
            {
                if (ApplyPhysicalPose(_poseRestore.RestorePose, true) && NativePoseMatches(_poseRestore.RestorePose))
                {
                    _poseRestore.SyncObservedTarget(_poseRestore.RestorePose);
                    _hasDeferredPoseRestore = false;
                }
                else restored = false;
            }, ref restored, ref failure);
        }
        if (_hasDeferredSainRestore && _sain != null)
        {
            AttemptRestoreStep(() =>
            {
                using (PoseWriteGuard.Enter()) _sain.Restore();
                float? current = _sain.CurrentTarget;
                if (current.HasValue && Math.Abs(current.Value - _sain.OriginalTarget) < 0.001f)
                {
                    _lastObservedSainPose = current;
                    _lastWrittenSainPose = null;
                    _hasDeferredSainRestore = false;
                }
                else restored = false;
            }, ref restored, ref failure);
        }
        if (_hasDeferredSprintRestore)
        {
            _hasSuppressedMoverSprint = _deferredRestoreMoverSprint;
            _hasSuppressedPhysicalSprint = _deferredRestorePhysicalSprint;
            _hasDeferredSprintRestore = false;
            _deferredRestoreMoverSprint = false;
            _deferredRestorePhysicalSprint = false;
            RestoreSprint();
        }
        if (failure != null) throw new AggregateException("Deferred pose restoration failed.", failure);
        return !HasDeferredPhysicalRestore;
    }

    private static void AttemptRestoreStep(Action action, ref bool restored, ref Exception failure)
    {
        try { action(); }
        catch (Exception ex)
        {
            restored = false;
            if (failure == null) failure = ex;
        }
    }

    private bool CanDrivePhysicalPose()
    {
        if (_bot?.Mover == null || _bot.IsDead || _player?.MovementContext == null
            || _player.MovementContext.CurrentState == null
            || _player.MovementContext.InMountState || _player.CurrentManagedState == null
            || _player.IsInPronePose)
        {
            _lastPoseFailure = "movement state unavailable, mounted or prone";
            return false;
        }
        var state = _player.MovementContext.CurrentState.Name;
        if (state == EPlayerState.ClimbOver || state == EPlayerState.ClimbUp)
        {
            _lastPoseFailure = "climbing";
            return false;
        }
        return true;
    }

    private bool ApplyPhysicalPose(float pose, bool restoring = false)
    {
        if (!CanDrivePhysicalPose()) return false;
        float target = Mathf.Min(pose, _player.Physical.MaxPoseLevel);
        _lastPoseFailure = null;
        if ((target < 0.999f || (!restoring && _leanDirection != 0)) && !SuppressSprint())
        {
            _lastPoseFailure = "sprint cancellation rejected";
            return false;
        }

        var context = _player.MovementContext;
        var controller = context.CharacterController;
        CalculatePhysicalPose(target, out float expectedHeight, out Vector3 expectedCenter);
        float previousPose = _player.PoseLevel;
        float previousHeight = controller.height;
        Vector3 previousCenter = controller.center;
        bool previousOwnership = _hasForcedPose;
        bool SnapshotUnchanged() => Math.Abs(_player.PoseLevel - previousPose) < 0.001f
            && Math.Abs(controller.height - previousHeight) < 0.001f
            && (controller.center - previousCenter).sqrMagnitude < 0.000001f;

        if (Math.Abs(previousPose - target) < 0.001f && PhysicalPoseMatches(target))
        {
            _player.PoseMemo = target;
            return true;
        }

        // SetPoseLevel returns early when a partial callback failure already changed the pose value.
        if (!restoring) _hasForcedPose = true;
        bool matches;
        try
        {
            using (PoseWriteGuard.Enter())
            {
                if (Math.Abs(previousPose - target) < 0.001f)
                {
                    controller.height = expectedHeight;
                    controller.center = expectedCenter;
                }
                else context.SetPoseLevel(target, false);
                matches = PhysicalPoseMatches(target);
                if (matches) _player.PoseMemo = target;
            }
        }
        catch
        {
            if (!restoring && SnapshotUnchanged()) _hasForcedPose = previousOwnership;
            throw;
        }

        if (!matches)
        {
            if (!restoring && SnapshotUnchanged()) _hasForcedPose = previousOwnership;
            bool standBlocked = target > _player.PoseLevel && !context.CanStandAt(target);
            _lastPoseFailure = standBlocked
                ? $"stand blocked at target {target:0.00}"
                : $"SetPoseLevel did not apply target {target:0.00}";
            return false;
        }
        return true;
    }

    private void CalculatePhysicalPose(float target, out float height, out Vector3 center)
    {
        var context = _player.MovementContext;
        var state = context.CurrentState.Name;
        bool prone = state == EPlayerState.ProneIdle || state == EPlayerState.ProneMove
            || state == EPlayerState.Transit2Prone;
        MovementContext.CalculatePoseLevelValues(target, _player.Physical.MaxPoseLevel,
            context.CharacterController.center, context.CharacterController.skinWidth, prone,
            out _, out height, out center);
    }

    private bool PhysicalPoseMatches(float target)
    {
        CalculatePhysicalPose(target, out float height, out Vector3 center);
        var controller = _player.MovementContext.CharacterController;
        return Math.Abs(_player.PoseLevel - target) < 0.001f
            && Math.Abs(controller.height - height) < 0.001f
            && (controller.center - center).sqrMagnitude < 0.000001f;
    }

    private bool RestoreHead()
    {
        bool hadRotation = _hasHeadRotation || _hasAppliedNeckRotation || _hasAppliedHeadRotation || _pendingPhysicsSync;
        _headYawAngle = 0f;
        _headRollAngle = 0f;
        _hasHeadRotation = false;
        _headRotationCaptured = false;
        if (!hadRotation) return true;

        var neck = _ownedNeck;
        var head = _ownedHead;
        if (neck == null) _hasAppliedNeckRotation = false;
        if (head?.Original == null)
        {
            _hasAppliedHeadRotation = false;
            head = null;
        }
        bool changed = false;
        bool restored = true;
        try
        {
            if (_hasAppliedNeckRotation)
            {
                if (HeadRotationMath.SameRotation(neck.localRotation, _appliedNeckRotation))
                {
                    neck.localRotation = _restoreNeckRotation;
                    changed = true;
                }
                _hasAppliedNeckRotation = false;
            }
            if (_hasAppliedHeadRotation)
            {
                if (HeadRotationMath.SameRotation(head.localRotation, _appliedHeadRotation))
                {
                    head.localRotation = _restoreHeadRotation;
                    changed = true;
                }
                _hasAppliedHeadRotation = false;
            }
            if (!_hasAppliedNeckRotation && !_hasAppliedHeadRotation && neck == null && head == null)
                _pendingPhysicsSync = false;
            if (changed) _pendingPhysicsSync = true;
            if (_pendingPhysicsSync)
            {
                SyncPhysicsTransforms();
                _pendingPhysicsSync = false;
            }
        }
        catch (Exception ex)
        {
            _pendingPhysicsSync |= changed;
            restored = false;
            _lastPoseFailure = $"head restore failed: {ex.GetType().Name}";
            if (Plugin.Instance != null && Plugin.Instance.DebugLog && CurrentTime() >= _nextPoseFailureLog)
            {
                _nextPoseFailureLog = CurrentTime() + 1f;
                Plugin.Log.LogWarning($"[AimDodge] {_profileId} head restore failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
        return restored && !(_hasAppliedNeckRotation || _hasAppliedHeadRotation || _pendingPhysicsSync);
    }
}
