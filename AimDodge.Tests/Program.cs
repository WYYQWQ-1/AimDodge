using System;
using AimDodge;
using UnityEngine;

internal static class Program
{
    private static int _failed;

    private static int Main()
    {
        Check("forced crouch", DodgePolicy.Choose(DodgeMode.Crouch, 99, true, false, 0) == DodgeKind.Crouch);
        Check("forced head tilt", DodgePolicy.Choose(DodgeMode.HeadTilt, 0, true, false, 100) == DodgeKind.HeadTilt);
        Check("head tilt falls back to crouch", DodgePolicy.Choose(DodgeMode.HeadTilt, 0, false, true, 100) == DodgeKind.Crouch);
        Check("head tilt without bones can be skipped", DodgePolicy.Choose(DodgeMode.HeadTilt, 0, false, false, 100) == DodgeKind.None);
        Check("random below threshold crouches", DodgePolicy.Choose(DodgeMode.Random, 49, true, false, 50) == DodgeKind.Crouch);
        Check("random above threshold tilts", DodgePolicy.Choose(DodgeMode.Random, 50, true, false, 50) == DodgeKind.HeadTilt);
        Check("random tilt falls back to crouch", DodgePolicy.Choose(DodgeMode.Random, 50, false, true, 50) == DodgeKind.Crouch);
        Check("random tilt can be skipped", DodgePolicy.Choose(DodgeMode.Random, 50, false, false, 50) == DodgeKind.None);
        Check("zero crouch chance never forces crouch", DodgePolicy.Choose(DodgeMode.Random, 0, true, false, 0) == DodgeKind.HeadTilt);
        Check("full crouch chance always crouches", DodgePolicy.Choose(DodgeMode.Random, 99, true, false, 100) == DodgeKind.Crouch);
        Check("not expired before duration", !DodgePolicy.Expired(10f, 10f, 0.8f));
        Check("expired at exact duration", DodgePolicy.Expired(10.8f, 10f, 0.8f));
        Check("expired after duration", DodgePolicy.Expired(11f, 10f, 0.8f));
        Check("refreshed aim extends lease", !DodgePolicy.Expired(10.7f, 10.2f, 0.8f));
        Check("fire pressure protects the aim lease only until its exact boundary",
            !DodgePolicy.Expired(10.9f, 10f, 0.8f, 0f, 11f)
            && DodgePolicy.Expired(11f, 10f, 0.8f, 0f, 11f));
        Check("test cycle starts crouched", DodgePolicy.NextTestKind(0, true) == DodgeKind.Crouch);
        Check("test cycle tilts left", DodgePolicy.NextTestKind(1, true) == DodgeKind.HeadTilt && DodgePolicy.TestTiltDirection(1) == -1);
        Check("test cycle tilts right", DodgePolicy.NextTestKind(2, true) == DodgeKind.HeadTilt && DodgePolicy.TestTiltDirection(2) == 1);
        Check("test cycle stands", DodgePolicy.NextTestKind(3, true) == DodgeKind.Stand);
        Check("test cycle repeats", DodgePolicy.NextTestKind(4, true) == DodgeKind.Crouch);
        Check("test cycle without head alternates crouch and stand",
            DodgePolicy.NextTestKind(0, false) == DodgeKind.Crouch && DodgePolicy.NextTestKind(1, false) == DodgeKind.Stand);
        Check("active forced pose is not a pending restore", !DodgePolicy.IsRestorePending(true, false, true));
        Check("failed release remains a pending restore", DodgePolicy.IsRestorePending(false, true, true));
        Check("release without ownership needs no restore", !DodgePolicy.IsRestorePending(false, true, false));
        Check("pending restore survives temporary mover loss but destroyed owners release their slot",
            !DodgePolicy.CanReleasePendingRestoreSlot(false, true)
            && DodgePolicy.CanReleasePendingRestoreSlot(false, false)
            && DodgePolicy.CanReleasePendingRestoreSlot(true, true));
        Check("unreleased owned pose is not pending", !DodgePolicy.IsRestorePending(true, true, true));
        Check("SAIN hand-back ignores stale vanilla echo", DodgePolicy.SelectSainRestoreTarget(0.5f, false, 0.2f, 4, 3) == 0.5f);
        Check("SAIN hand-back keeps newer vanilla intent", DodgePolicy.SelectSainRestoreTarget(0.5f, true, 1f, 4, 5) == 1f);
        Check("SAIN hand-back keeps newer SAIN intent", DodgePolicy.SelectSainRestoreTarget(0.5f, true, 1f, 5, 4) == 0.5f);
        Check("SAIN hand-back reference is not immediately re-adopted",
            !DodgePolicy.ShouldAdoptSainTarget(1f, 1f, null));
        Check("later SAIN target changes override the hand-back reference",
            DodgePolicy.ShouldAdoptSainTarget(0.75f, 1f, null));
        Check("unchanged AimDodge SAIN write is not external intent",
            !DodgePolicy.ShouldAdoptSainTarget(0f, 0f, 0f));
        Check("changed SAIN target replaces the last AimDodge write",
            DodgePolicy.ShouldAdoptSainTarget(0.5f, 0f, 0f));
        Check("crouch suppresses sprint even at target pose", DodgePolicy.ShouldSuppressSprint(DodgeKind.Crouch, 0f));
        Check("forced stand does not suppress sprint", !DodgePolicy.ShouldSuppressSprint(DodgeKind.Stand, 1f));
        Check("sprint waits for physical stand", !DodgePolicy.CanFinishSprintRestore(0.5f, 1f, 1f));
        Check("sprint waits for smooth stand", !DodgePolicy.CanFinishSprintRestore(1f, 0.5f, 1f));
        Check("sprint restores after smooth stand", DodgePolicy.CanFinishSprintRestore(1f, 1f, 1f));
        Check("sprint does not restore before smooth stand threshold", !DodgePolicy.CanFinishSprintRestore(1f, 0.998f, 1f));
        Check("crouch restore clears sprint suppression at target", DodgePolicy.CanFinishSprintRestore(0f, 0f, 0f));
        Check("crouch restore waits for physical target", !DodgePolicy.CanFinishSprintRestore(0.2f, 0f, 0f));
        Check("crouch restore waits for smooth target", !DodgePolicy.CanFinishSprintRestore(0f, 0.2f, 0f));
        Check("partial crouch restore clears sprint suppression at target", DodgePolicy.CanFinishSprintRestore(0.5f, 0.5f, 0.5f));
        Check("overweight stand target uses effective pose ceiling", DodgePolicy.CanFinishSprintRestore(0.9f, 0.9f, 0.9f));
        Check("overweight stand does not wait for unreachable full stand", !DodgePolicy.CanFinishSprintRestore(0.9f, 0.9f, 1f));

        var headFast = DodgePolicy.ChooseAdaptive(AimRegion.Head, -0.2f, 1.4f, true, true, true, -1);
        Check("fast head tracking combines tilt and lean", headFast.Kind == DodgeKind.HeadTilt && headFast.TiltDirection == 1 && headFast.LeanDirection == 1);
        var headSlow = DodgePolicy.ChooseAdaptive(AimRegion.Head, -0.2f, 0.02f, false, true, true, 1);
        Check("steady head tracking combines tilt and lean", headSlow.Kind == DodgeKind.HeadTilt && headSlow.TiltDirection == -1 && headSlow.LeanDirection == -1);
        var headNoTilt = DodgePolicy.ChooseAdaptive(AimRegion.Head, 0.1f, 0f, false, false, true, 1);
        Check("head tracking without bones falls back to lean", headNoTilt.Kind == DodgeKind.BodyLean && headNoTilt.LeanDirection == 1);
        var headNoOutput = DodgePolicy.ChooseAdaptive(AimRegion.Head, 0.1f, 1f, true, false, false, 1);
        Check("head tracking without tilt or lean falls back to crouch", headNoOutput.Kind == DodgeKind.Crouch && headNoOutput.TiltDirection == 0 && headNoOutput.LeanDirection == 0);
        var chestFast = DodgePolicy.ChooseAdaptive(AimRegion.Chest, -0.05f, -1.5f, true, true, true, 1);
        Check("fast chest tracking leans without a sustained full crouch", chestFast.Kind == DodgeKind.BodyLean && chestFast.LeanDirection == -1);
        var chestSteady = DodgePolicy.ChooseAdaptive(AimRegion.Chest, 0.2f, 0f, false, true, true, -1);
        Check("steady chest tracking leans", chestSteady.Kind == DodgeKind.BodyLean && chestSteady.LeanDirection == 1);
        Check("body lean preserves crouched restore pose", DodgePolicy.SelectPhysicalPose(DodgeKind.BodyLean, 0f) == 0f);
        Check("body lean preserves standing restore pose", DodgePolicy.SelectPhysicalPose(DodgeKind.BodyLean, 1f) == 1f);
        Check("forced crouch overrides restore pose", DodgePolicy.SelectPhysicalPose(DodgeKind.Crouch, 1f) == 0f);
        Check("quick crouch uses a full-crouch dip", DodgePolicy.SelectPhysicalPose(DodgeKind.QuickCrouch, 1f) == 0f);
        Check("quick crouch suppresses sprint only during the dip", DodgePolicy.ShouldSuppressSprint(DodgeKind.QuickCrouch, 0f));
        Check("quick crouch can pulse from standing but not an already crouched baseline",
            DodgePolicy.CanPulseQuickCrouch(1f, 1f)
            && DodgePolicy.CanPulseQuickCrouch(0.29f, 0.5f)
            && !DodgePolicy.CanPulseQuickCrouch(0f, 1f)
            && !DodgePolicy.CanPulseQuickCrouch(0.19f, 1f)
            && !DodgePolicy.CanPulseQuickCrouch(1f, 0f));
        Check("quick crouch waits for a visible dip and honors its bounded recovery window",
            DodgePolicy.ShouldKeepQuickCrouchPose(0.1f, 0.18f, 0.36f, 1f, 1f, 1f)
            && DodgePolicy.ShouldKeepQuickCrouchPose(0.3f, 0.18f, 0.36f, 0f, 0.4f, 1f)
            && !DodgePolicy.ShouldKeepQuickCrouchPose(0.3f, 0.18f, 0.36f, 0f, 0.35f, 1f)
            && !DodgePolicy.ShouldKeepQuickCrouchPose(0.36f, 0.18f, 0.36f, 0f, 0.8f, 1f)
            && !DodgePolicy.ShouldKeepQuickCrouchPose(0.3f, 0.18f, 0.36f, 0f, 0.17f, 0.5f));
        Check("quick crouch stops holding the dip at its exact hard deadline",
            !DodgePolicy.ShouldKeepQuickCrouchPose(0.36f, 0.18f, 0.36f, 0f, 1f, 1f));
        Check("ordinary adaptive policy never substitutes a quick-crouch pulse",
            DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0f, 0f, 0f, 0f, 0.65f,
                DodgeKind.HeadTilt, true, true, 1).Kind == DodgeKind.HeadTilt
            && DodgePolicy.ChooseAdaptiveState(AimRegion.Chest, 0f, 0f, 0f, 0f, 0.65f,
                DodgeKind.BodyLean, true, true, 1).Kind == DodgeKind.BodyLean);
        Check("forced stand overrides restore pose", DodgePolicy.SelectPhysicalPose(DodgeKind.Stand, 0f) == 1f);
        Check("head roll opposes yaw for same-direction lateral evasion",
            DodgePolicy.HeadRollDirection(1) == -1 && DodgePolicy.HeadRollDirection(-1) == 1);
        var rotationBaseline = TestRotation(12f, -7f, 3f);
        var firstOffset = TestRotation(0f, 9f, -5f);
        var secondOffset = TestRotation(0f, -11f, 6f);
        var nativeRotation = TestRotation(4f, 2f, -3f);
        var firstApplied = HeadRotationMath.ApplyOffset(rotationBaseline, firstOffset);
        var cleanedFirst = HeadRotationMath.RemoveOwnedRotation(firstApplied, firstApplied, rotationBaseline);
        var nativeComposed = HeadRotationMath.ApplyOffset(cleanedFirst, nativeRotation);
        var secondApplied = HeadRotationMath.ApplyOffset(nativeComposed, secondOffset);
        var cleanedSecond = HeadRotationMath.RemoveOwnedRotation(secondApplied, secondApplied, nativeComposed);
        Check("native head rotation never retains the previous AimDodge offset",
            Quaternion.Angle(cleanedSecond, nativeComposed) < 0.001f
            && Quaternion.Angle(cleanedFirst, rotationBaseline) < 0.001f);
        var foreignRotation = TestRotation(-25f, 18f, 9f);
        Check("foreign absolute head rotation is preserved during cleanup",
            Quaternion.Angle(HeadRotationMath.RemoveOwnedRotation(foreignRotation, secondApplied, nativeComposed),
                foreignRotation) < 0.001f);
        var chestNoLean = DodgePolicy.ChooseAdaptive(AimRegion.Chest, 0f, 0f, false, true, false, 1);
        Check("chest tracking without lean uses head tilt", chestNoLean.Kind == DodgeKind.HeadTilt && chestNoLean.LeanDirection == 0);
        var stomach = DodgePolicy.ChooseAdaptive(AimRegion.Stomach, -0.1f, 0f, true, true, true, 1);
        Check("fast stomach tracking leans away from crosshair", stomach.Kind == DodgeKind.BodyLean && stomach.LeanDirection == -1);
        var limb = DodgePolicy.ChooseAdaptive(AimRegion.Limb, 0.1f, 0f, false, true, true, -1);
        Check("limb tracking prefers body lean", limb.Kind == DodgeKind.BodyLean && limb.LeanDirection == 1);
        var limbNoLean = DodgePolicy.ChooseAdaptive(AimRegion.Limb, -0.1f, 0f, false, true, false, 1);
        Check("limb tracking without lean uses head tilt", limbNoLean.Kind == DodgeKind.HeadTilt && limbNoLean.TiltDirection == -1);
        var limbNoOutput = DodgePolicy.ChooseAdaptive(AimRegion.Limb, 0.1f, 0f, false, false, false, 1);
        Check("limb tracking without outputs stands", limbNoOutput.Kind == DodgeKind.Stand);
        var singleHead = new[] { new AimPressure(-0.2f, 0f, float.NaN, AimRegion.Head, false) };
        var singleDecision = MultiAimPolicy.Choose(singleHead, 1, true, true, true, true, 1f, 1f);
        Check("multi-aim single head aimer uses head tilt away from crosshair",
            singleDecision.Kind == DodgeKind.HeadTilt && singleDecision.TiltDirection == -1 && singleDecision.LeanDirection == -1);
        var fireBeatsHead = new[]
        {
            new AimPressure(0.1f, 0f, float.NaN, AimRegion.Head, false),
            new AimPressure(0.4f, 0f, float.NaN, AimRegion.Chest, true)
        };
        var firePrimary = MultiAimPolicy.Choose(fireBeatsHead, 2, true, true, true, true, 1f, 1f);
        Check("multi-aim fire pressure takes priority over a centered head aimer",
            MultiAimPolicy.SelectPrimary(fireBeatsHead, 2) == 1
            && firePrimary.Kind == DodgeKind.BodyLean && firePrimary.LeanDirection == 1);
        var opposed = new[]
        {
            new AimPressure(-0.2f, 0f, float.NaN, AimRegion.Head, false),
            new AimPressure(0.2f, 0f, float.NaN, AimRegion.Head, false)
        };
        var opposedQuick = MultiAimPolicy.Choose(opposed, 2, true, true, true, true, 1f, 1f);
        Check("multi-aim opposite sides prefer a quick crouch pulse",
            opposedQuick.Kind == DodgeKind.QuickCrouch && opposedQuick.TiltDirection == 0 && opposedQuick.LeanDirection == 0);
        var opposedCrouch = MultiAimPolicy.Choose(opposed, 2, true, true, true, false, 1f, 1f);
        Check("multi-aim opposite sides fall back to crouch without quick crouch",
            opposedCrouch.Kind == DodgeKind.Crouch);
        var opposedNoPhysical = MultiAimPolicy.Choose(opposed, 2, true, true, false, true, 1f, 1f);
        Check("multi-aim without physical output merges to the primary aimer's tilt",
            opposedNoPhysical.Kind == DodgeKind.HeadTilt && opposedNoPhysical.TiltDirection == -1);
        var opposedHeadNoTilt = MultiAimPolicy.Choose(singleHead, 1, false, true, true, true, 1f, 1f);
        Check("multi-aim head region without head tilt falls back to body lean",
            opposedHeadNoTilt.Kind == DodgeKind.BodyLean && opposedHeadNoTilt.TiltDirection == 0 && opposedHeadNoTilt.LeanDirection == -1);
        var centeredAimers = new[]
        {
            new AimPressure(0.4f, 0f, float.NaN, AimRegion.Chest, false),
            new AimPressure(-0.05f, 0f, float.NaN, AimRegion.Chest, false)
        };
        Check("multi-aim primary selection prefers the more centered aimer",
            MultiAimPolicy.SelectPrimary(centeredAimers, 2) == 1);
        var liveDirection = MultiAimPolicy.DirectionOf(new AimPressure(-0.2f, 0f, 0.3f, AimRegion.Head, false));
        Check("multi-aim direction uses the live anchor offset when available", liveDirection == 1);
        var unknown = DodgePolicy.ChooseAdaptive(AimRegion.Unknown, 0f, 0f, false, false, true, -1);
        Check("unknown region uses body lean when available", unknown.Kind == DodgeKind.BodyLean && unknown.LeanDirection == -1);
        Check("crosshair velocity overrides stale offset", DodgePolicy.ChooseAdaptive(AimRegion.Head, -0.2f, 0.5f, false, true, false, -1).TiltDirection == 1);
        Check("crosshair offset guides slow corrections", DodgePolicy.ChooseAdaptive(AimRegion.Head, -0.2f, 0.05f, false, true, false, 1).TiltDirection == -1);
        Check("centered crosshair keeps prior direction", DodgePolicy.ChooseAdaptive(AimRegion.Head, 0f, 0f, false, true, false, -1).TiltDirection == -1);
        Check("small centered offset ignores residual velocity when choosing direction",
            DodgePolicy.SelectDirection(0.02f, -0.8f, float.NaN, 1) == 1
            && DodgePolicy.SelectDirection(-0.02f, 0.8f, float.NaN, -1) == -1);

        Check("final test cycle covers every maneuver",
            DodgePolicy.NextFinalTestKind(0, true, true) == DodgeKind.Crouch
            && DodgePolicy.NextFinalTestKind(1, true, true) == DodgeKind.HeadTilt
            && DodgePolicy.NextFinalTestKind(2, true, true) == DodgeKind.HeadTilt
            && DodgePolicy.NextFinalTestKind(3, true, true) == DodgeKind.BodyLean
            && DodgePolicy.NextFinalTestKind(4, true, true) == DodgeKind.BodyLean
            && DodgePolicy.NextFinalTestKind(5, true, true) == DodgeKind.Crouch
            && DodgePolicy.NextFinalTestKind(6, true, true) == DodgeKind.HeadTilt
            && DodgePolicy.NextFinalTestKind(7, true, true) == DodgeKind.Stand);
        bool noTiltRequested = true;
        bool noLeanRequested = true;
        for (int step = 0; step < 16; step++)
        {
            noTiltRequested &= DodgePolicy.NextFinalTestKind(step, false, true) != DodgeKind.HeadTilt;
            noLeanRequested &= DodgePolicy.NextFinalTestKind(step, true, false) != DodgeKind.BodyLean;
        }
        Check("final test cycle never requests unavailable head tilt", noTiltRequested);
        Check("final test cycle never requests unavailable body lean", noLeanRequested);
        Check("final test cycle covers both lean directions", DodgePolicy.TestLeanDirection(3) == -1 && DodgePolicy.TestLeanDirection(4) == 1);
        Check("final test cycle combines crouch with left lean", DodgePolicy.NextFinalTestKind(5, true, true) == DodgeKind.Crouch && DodgePolicy.TestLeanDirection(5) == -1);
        Check("centered aim preserves prior evasion direction", DodgePolicy.SelectFallbackDirection(-1) == -1);
        Check("live hit anchor overrides stale torso offset and velocity for direction",
            DodgePolicy.SelectDirection(0.2f, 0.5f, -0.12f, 1) == -1
            && DodgePolicy.SelectDirection(-0.2f, -0.5f, 0.12f, -1) == 1);
        Check("live hit anchor holds direction inside its deadband",
            DodgePolicy.SelectDirection(0.2f, 0.5f, 0.02f, -1) == -1
            && DodgePolicy.SelectDirection(-0.2f, -0.5f, -0.02f, 1) == 1);
        Check("live hit anchor switches exactly at its direction threshold",
            DodgePolicy.SelectDirection(0f, 0f, 0.035f, -1) == 1
            && DodgePolicy.SelectDirection(0f, 0f, -0.035f, 1) == -1);
        Check("live direction requires genuine stable-reference or camera movement",
            !DodgePolicy.ShouldUseLiveDirection(0.02f, 0f, 0f)
            && DodgePolicy.ShouldUseLiveDirection(0.035f, 0f, 0f)
            && DodgePolicy.ShouldUseLiveDirection(-0.035f, 0f, 0f)
            && DodgePolicy.ShouldUseLiveDirection(0.02f, 0f, 0.3f)
            && DodgePolicy.ShouldUseLiveDirection(0.02f, 0f, -0.3f)
            && !DodgePolicy.ShouldUseLiveDirection(0.02f, 0f, 0.299f)
            && !DodgePolicy.ShouldUseLiveDirection(float.NaN, 0f, 1f)
            && !DodgePolicy.ShouldUseLiveDirection(0.02f, 0f, float.NaN));
        var cameraYaw = TestRotation(0f, 18f, 0f);
        var cameraPitch = TestRotation(18f, 0f, 0f);
        Check("camera yaw speed measures horizontal aim motion only",
            System.Math.Abs(DodgePolicy.CalculateCameraYawSpeed(Quaternion.identity, cameraYaw, 0.1f)
                - (float)(18 * System.Math.PI / 180 / 0.1)) < 0.001f
            && System.Math.Abs(DodgePolicy.CalculateCameraYawSpeed(Quaternion.identity, cameraPitch, 0.1f)) < 0.001f
            && DodgePolicy.CalculateCameraYawSpeed(Quaternion.identity, cameraYaw, 0.5f) == 0f);
        var cameraNearZenith = TestRotation(89f, 0f, 0f);
        var cameraPastZenith = TestRotation(-89f, 0f, 0f);
        var cameraRoll = TestRotation(0f, 0f, 25f);
        var pitchedBeforeYaw = TestRotation(35f, 10f, 0f);
        var pitchedAfterYaw = TestRotation(35f, 28f, 0f);
        Check("camera yaw rejects zenith-crossing pitch and roll while preserving mixed yaw",
            System.Math.Abs(DodgePolicy.CalculateCameraYawSpeed(cameraNearZenith, cameraPastZenith, 0.1f)) < 0.001f
            && System.Math.Abs(DodgePolicy.CalculateCameraYawSpeed(Quaternion.identity, cameraRoll, 0.1f)) < 0.001f
            && System.Math.Abs(DodgePolicy.CalculateCameraYawSpeed(pitchedBeforeYaw, pitchedAfterYaw, 0.1f)
                - (float)(18 * System.Math.PI / 180 / 0.1)) < 0.001f);
        Check("confirmed live reversal bypasses only the direction cooldown",
            DodgePolicy.ShouldBypassDirectionCooldown(true, -0.12f, 1)
            && DodgePolicy.ShouldBypassDirectionCooldown(true, 0.12f, -1)
            && !DodgePolicy.ShouldBypassDirectionCooldown(true, 0.12f, 1)
            && !DodgePolicy.ShouldBypassDirectionCooldown(false, -0.12f, 1)
            && !DodgePolicy.ShouldBypassDirectionCooldown(true, float.NaN, 1));
        var fire = new FireReactionTiming();
        Check("local fire starts one bounded dodge window",
            fire.TryRefresh(10f, 1f, 30f)
            && fire.IsActiveAt(10f)
            && fire.IsActiveAt(10.999f)
            && !fire.IsActiveAt(11f)
            && fire.NextAllowedAt == 41f);
        Check("continuous fire refreshes duration and starts cooldown after the final window",
            fire.TryRefresh(10.75f, 1f, 30f)
            && fire.Until == 11.75f
            && fire.NextAllowedAt == 41.75f
            && fire.IsActiveAt(11.5f));
        var hotFire = fire;
        var timingBeforeFailedHotReaction = hotFire;
        var hotRollback = new FireReactionRollback(timingBeforeFailedHotReaction, false, true);
        hotFire.TryRefresh(11.5f, 1f, 30f);
        int hotActiveRemovals = 0;
        int hotReactionRemovals = 0;
        int hotStateReleases = 0;
        hotRollback.Rollback(timing => hotFire = timing, () => hotActiveRemovals++,
            () => hotReactionRemovals++, () => hotStateReleases++);
        Check("a failed hot reaction restores the prior window without consuming cooldown",
            hotFire.Until == 11.75f && hotFire.NextAllowedAt == 41.75f
            && hotActiveRemovals == 0 && hotReactionRemovals == 0 && hotStateReleases == 1
            && hotFire.TryRefresh(11.6f, 1f, 30f) && hotFire.Until == 12.6f);
        var coldFire = new FireReactionTiming();
        coldFire.TryRefresh(20f, 1f, 30f);
        var coldRollback = new FireReactionRollback(default, true, false);
        coldFire.TryRefresh(20.1f, 1f, 30f);
        int coldActiveRemovals = 0;
        int coldReactionRemovals = 0;
        int coldStateReleases = 0;
        coldRollback.Rollback(timing => coldFire = timing, () => coldActiveRemovals++,
            () => coldReactionRemovals++, () => coldStateReleases++);
        Check("a rejected cold reaction removes its new lease and restores retry timing",
            !coldFire.IsActive && coldFire.Until == 0f && coldFire.NextAllowedAt == 0f
            && coldActiveRemovals == 1 && coldReactionRemovals == 1 && coldStateReleases == 1
            && coldFire.TryRefresh(20.2f, 1f, 30f));
        var failingFire = new FireReactionTiming();
        failingFire.TryRefresh(25f, 1f, 30f);
        var failingRollback = new FireReactionRollback(default, true, false);
        int failedActiveRemovals = 0;
        int failedReactionRemovals = 0;
        int failedStateReleases = 0;
        bool rollbackThrew = false;
        try
        {
            failingRollback.Rollback(timing => failingFire = timing,
                () => { failedActiveRemovals++; throw new InvalidOperationException("remove failed"); },
                () => failedReactionRemovals++, () => failedStateReleases++);
        }
        catch (AggregateException) { rollbackThrew = true; }
        failingRollback.Rollback(timing => failingFire = timing,
            () => failedActiveRemovals++, () => failedReactionRemovals++,
            () => failedStateReleases++);
        Check("rollback completes remaining cleanup when one callback throws",
            rollbackThrew && !failingFire.IsActive && failingFire.NextAllowedAt == 0f
            && failedActiveRemovals == 1 && failedReactionRemovals == 1
            && failedStateReleases == 1);
        var committedFire = new FireReactionTiming();
        var committedRollback = new FireReactionRollback(default, true, false);
        committedFire.TryRefresh(30f, 1f, 30f);
        committedRollback.Commit();
        committedRollback.Rollback(timing => committedFire = timing, () => { },
            () => throw new InvalidOperationException("Committed reaction was removed"),
            () => throw new InvalidOperationException("Committed state was released"));
        Check("a committed fire reaction cannot be rolled back after success",
            committedFire.IsActive && committedFire.Until == 31f && committedFire.NextAllowedAt == 61f);
        fire.Expire(11.75f);
        Check("fire dodge cannot retrigger during cooldown even after an earlier window would have ended",
            !fire.TryRefresh(30f, 1f, 30f)
            && !fire.TryRefresh(41.749f, 1f, 30f)
            && fire.TryRefresh(41.75f, 1f, 30f));
        Check("fire speed affects only the active window and defaults to one-and-a-half times",
            fire.SpeedMultiplier(41.75f, 1.5f) == 1.5f
            && fire.SpeedMultiplier(42.75f, 1.5f) == 1f);
        Check("fire timing rejects an expired active window before maintenance runs",
            fire.Expire(42.75f)
            && !fire.TryRefresh(72.749f, 1f, 30f));
        var staleActiveFire = new FireReactionTiming();
        Check("a shot after window expiry enters cooldown instead of refreshing stale state",
            staleActiveFire.TryRefresh(10f, 1f, 30f)
            && !staleActiveFire.TryRefresh(11.5f, 1f, 30f));
        var stoppedFire = new FireReactionTiming();
        Check("fire pressure can be explicitly stopped before its deadline",
            stoppedFire.TryRefresh(10f, 1f, 30f) && stoppedFire.Stop());
        Check("stopped fire pressure cannot resurrect speed",
            stoppedFire.SpeedMultiplier(10.6f, 1.5f) == 1f);
        Check("stopped fire pressure retains cooldown",
            !stoppedFire.TryRefresh(30f, 1f, 30f));
        Check("stopped fire pressure can start a new window after cooldown",
            stoppedFire.TryRefresh(41.5f, 1f, 30f));
        Check("fire attribution suppresses crosshair fallback after any geometric resolution",
            FireTargetGeometry.AllowsCrosshairFallback(false, false)
            && !FireTargetGeometry.AllowsCrosshairFallback(true, false)
            && !FireTargetGeometry.AllowsCrosshairFallback(false, true)
            && !FireTargetGeometry.AllowsCrosshairFallback(true, true));
        Check("fire target cone accepts a near miss and rejects targets behind or beyond range",
            FireTargetGeometry.TryScore(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 1f),
                new Vector3(0.2f, 0f, 10f), 0.5f, 150f, out var along, out var perpendicular, out var score)
            && along == 10f && System.Math.Abs(perpendicular - 0.2f) < 0.0001f
            && System.Math.Abs(score - 0.4f) < 0.0001f
            && !FireTargetGeometry.TryScore(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 1f),
                new Vector3(0.51f, 0f, 10f), 0.5f, 150f, out _, out _, out _)
            && !FireTargetGeometry.TryScore(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 1f),
                new Vector3(0f, 0f, -1f), 0.5f, 150f, out _, out _, out _)
            && !FireTargetGeometry.TryScore(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 1f),
                new Vector3(0f, 0f, 151f), 0.5f, 150f, out _, out _, out _));
        Check("fire target cone normalizes direction and rejects invalid rays",
            FireTargetGeometry.TryScore(Vector3.zero, new Vector3(0f, 0f, 2f),
                new Vector3(0.2f, 0f, 10f), 0.5f, 150f, out var normalizedAlong, out _, out _)
            && normalizedAlong == 10f
            && !FireTargetGeometry.TryScore(Vector3.zero, Vector3.zero, Vector3.forward,
                0.5f, 150f, out _, out _, out _)
            && !FireTargetGeometry.TryScore(Vector3.zero, new Vector3(float.NaN, 0f, 1f), Vector3.forward,
                0.5f, 150f, out _, out _, out _));
        Check("live anchor cannot bypass region confirmation or self-motion settling",
            DodgePolicy.ShouldUseLiveAnchor(AimRegion.Head, AimRegion.Head, false)
            && !DodgePolicy.ShouldUseLiveAnchor(AimRegion.Chest, AimRegion.Head, false)
            && !DodgePolicy.ShouldUseLiveAnchor(AimRegion.Head, AimRegion.Head, true));
        Check("missing prior direction starts right", DodgePolicy.SelectFallbackDirection(0) == 1);
        Check("off-center aim preserves prior evasion direction", DodgePolicy.SelectFallbackDirection(1) == 1);
        Check("centered horizontal aim is detected", DodgePolicy.IsCenteredAim(0.01f, 0.02f));
        Check("horizontal drift is not centered", !DodgePolicy.IsCenteredAim(0.05f, 0f));
        Check("horizontal velocity is not centered", !DodgePolicy.IsCenteredAim(0f, 0.2f));

        Check("centered tracking creates posture pressure",
            Math.Abs(DodgePolicy.CalculateTrackingPressure(0f, 0f, 0f, 0f, 0.65f) - 0.75f) < 0.001f);
        Check("successful head displacement reduces posture pressure",
            DodgePolicy.CalculateTrackingPressure(0.2f, 0f, 0f, 0f, 0.65f) < 0.3f);
        Check("live hit anchor measures head tracking pressure instead of torso offset",
            Math.Abs(DodgePolicy.CalculateTrackingPressure(0f, 0.25f, 0f, 0f, 0.65f, 0f, 0f) - 0.75f) < 0.001f
            && DodgePolicy.CalculateTrackingPressure(0f, 0f, 0f, 0f, 0.65f, 0.2f, 0f) < 0.3f);
        Check("invalid live pressure samples fall back to the stable reference",
            DodgePolicy.CalculateTrackingPressure(0.2f, 0f, 0f, 0f, 0.65f, float.NaN, float.PositiveInfinity)
            == DodgePolicy.CalculateTrackingPressure(0.2f, 0f, 0f, 0f, 0.65f));
        Check("live head pressure never retains full crouch when optional outputs exist",
            DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0f, 0.25f, 0f, -0.325f, 0.65f,
                DodgeKind.Crouch, true, true, 1).Kind == DodgeKind.HeadTilt
            && DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0f, 0.25f, 0f, -0.325f, 0.65f,
                DodgeKind.Crouch, true, true, 1, 0f, float.NaN, 0f, 0f).Kind == DodgeKind.HeadTilt);
        Check("fast approaching crosshair increases posture pressure",
            DodgePolicy.CalculateTrackingPressure(0.1f, 0f, -1.2f, 0f, 0.65f)
            > DodgePolicy.CalculateTrackingPressure(0.1f, 0f, 0f, 0f, 0.65f));
        Check("outbound crosshair speed does not increase posture pressure",
            DodgePolicy.CalculateTrackingPressure(0.1f, 0f, 1.2f, 0f, 0.65f)
            == DodgePolicy.CalculateTrackingPressure(0.1f, 0f, 0f, 0f, 0.65f));
        Check("radial closing motion detects approach",
            Math.Abs(DodgePolicy.CalculateClosingMotion(0.1f, 0f, -0.9f, 0f, 0.65f) - 1f) < 0.001f);
        Check("radial closing motion rejects outbound drift",
            DodgePolicy.CalculateClosingMotion(0.1f, 0f, 0.9f, 0f, 0.65f) == 0f);
        Check("radial closing motion rejects tangent sweep",
            DodgePolicy.CalculateClosingMotion(0.1f, 0f, 0f, 0.9f, 0.65f) == 0f);
        Check("near-center motion keeps total-speed fallback",
            Math.Abs(DodgePolicy.CalculateClosingMotion(0.01f, 0f, 0.9f, 0f, 0.65f) - 1f) < 0.001f);
        Check("fast motion never forces full crouch when head and lean are available",
            DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0.1f, 0f, -0.68f, 0f, 1f,
                DodgeKind.HeadTilt, true, true, 1).Kind == DodgeKind.HeadTilt
            && DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0.1f, 0f, -0.45f, 0f, 1f,
                DodgeKind.Crouch, true, true, 1).Kind == DodgeKind.HeadTilt);
        Check("radial motion starts exactly at the near-center boundary",
            DodgePolicy.CalculateClosingMotion(0.03f, 0f, 0.9f, 0f, 0.65f) == 0f
            && DodgePolicy.CalculateClosingMotion(0.0299f, 0f, 0.9f, 0f, 0.65f) == 1f);
        var initialHead = DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0f, 0f, 0f, 0f, 0.65f,
            DodgeKind.None, true, true, -1);
        Check("first head acquisition begins with head movement", initialHead.Kind == DodgeKind.HeadTilt && initialHead.TiltDirection == -1);
        var steadyHead = DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0f, 0f, 0f, 0f, 0.65f,
            DodgeKind.HeadTilt, true, true, -1);
        Check("steady centered head tracking combines head movement and lean", steadyHead.Kind == DodgeKind.HeadTilt && steadyHead.TiltDirection == -1 && steadyHead.LeanDirection == -1);
        var repeatedSteadyHead = DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0f, 0f, 0f, 0f, 0.65f,
            steadyHead.Kind, true, true, steadyHead.LeanDirection);
        Check("stationary head tracking retains one lean direction",
            repeatedSteadyHead.TiltDirection == -1 && repeatedSteadyHead.LeanDirection == -1);
        var steadyHeadWithoutLean = DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0f, 0f, 0f, 0f, 0.65f,
            DodgeKind.HeadTilt, true, false, -1);
        Check("head tracking without lean support remains head-only",
            steadyHeadWithoutLean.Kind == DodgeKind.HeadTilt && steadyHeadWithoutLean.LeanDirection == 0);
        var fastHead = DodgePolicy.ChooseAdaptiveState(AimRegion.Head, -0.05f, 0f, 0.9f, 0f, 0.65f,
            DodgeKind.HeadTilt, true, true, -1);
        Check("fast crosshair motion keeps combined standing evasion", fastHead.Kind == DodgeKind.HeadTilt && fastHead.TiltDirection == 1 && fastHead.LeanDirection == 1);
        var displacedHead = DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0.2f, 0f, 0f, 0f, 0.65f,
            DodgeKind.HeadTilt, true, true, 1);
        Check("successful evasion keeps combined head and body movement", displacedHead.Kind == DodgeKind.HeadTilt && displacedHead.TiltDirection == 1 && displacedHead.LeanDirection == 1);
        var crouchRelease = DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0.2f, 0f, 0f, 0f, 0.65f,
            DodgeKind.Crouch, true, true, 1);
        Check("aim drifting away releases crouch into combined head and body movement", crouchRelease.Kind == DodgeKind.HeadTilt && crouchRelease.TiltDirection == 1 && crouchRelease.LeanDirection == 1);
        var crouchHold = DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0f, 0f, 0.9f, 0f, 0.65f,
            DodgeKind.Crouch, true, true, 1);
        Check("fast centered tracking releases full crouch into head movement and lean", crouchHold.Kind == DodgeKind.HeadTilt && crouchHold.TiltDirection == 1 && crouchHold.LeanDirection == 1);
        var settledCrouch = DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0f, 0f, 0f, 0f, 0.65f,
            DodgeKind.Crouch, true, true, 1);
        Check("crouch releases into combined head movement and lean when crosshair motion settles", settledCrouch.Kind == DodgeKind.HeadTilt && settledCrouch.LeanDirection == 1);
        var trendRelease = DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0.08f, 0f, 0f, 0f, 0.65f,
            DodgeKind.Crouch, true, true, 1, -0.2f);
        Check("falling tracking pressure releases crouch through hysteresis", trendRelease.Kind == DodgeKind.HeadTilt);
        var pressuredChest = DodgePolicy.ChooseAdaptiveState(AimRegion.Chest, 0f, 0f, 0.9f, 0f, 0.65f,
            DodgeKind.BodyLean, true, true, 1);
        Check("fast centered chest tracking keeps body lean while head moves", pressuredChest.Kind == DodgeKind.BodyLean && pressuredChest.TiltDirection == 1);
        var steadyChest = DodgePolicy.ChooseAdaptiveState(AimRegion.Chest, 0f, 0f, 0f, 0f, 0.65f,
            DodgeKind.BodyLean, true, true, 1);
        Check("steady centered chest tracking uses body lean", steadyChest.Kind == DodgeKind.BodyLean && steadyChest.LeanDirection == 1);
        var moderateChest = DodgePolicy.ChooseAdaptiveState(AimRegion.Chest, 0.12f, 0f, 0f, 0f, 0.65f,
            DodgeKind.Crouch, true, true, 1);
        Check("reduced chest pressure returns to side-body movement", moderateChest.Kind == DodgeKind.BodyLean);
        var pressuredStomach = DodgePolicy.ChooseAdaptiveState(AimRegion.Stomach, 0f, 0f, 0.9f, 0f, 0.65f,
            DodgeKind.HeadTilt, true, true, 1);
        Check("fast stomach tracking combines body lean and head movement", pressuredStomach.Kind == DodgeKind.BodyLean && pressuredStomach.TiltDirection == 1);
        var stomachHoverCrouch = DodgePolicy.ChooseAdaptiveState(AimRegion.Stomach, 0.08f, 0f, -0.35f, 0f, 0.65f,
            DodgeKind.Crouch, true, true, 1);
        var stomachHoverLean = DodgePolicy.ChooseAdaptiveState(AimRegion.Stomach, 0.08f, 0f, -0.35f, 0f, 0.65f,
            DodgeKind.BodyLean, true, true, 1);
        var limbHoverCrouch = DodgePolicy.ChooseAdaptiveState(AimRegion.Limb, 0.08f, 0f, -0.35f, 0f, 0.65f,
            DodgeKind.Crouch, true, true, 1);
        var limbHoverLean = DodgePolicy.ChooseAdaptiveState(AimRegion.Limb, 0.08f, 0f, -0.35f, 0f, 0.65f,
            DodgeKind.BodyLean, true, true, 1);
        Check("stomach and limb tracking ignore prior full crouch when lean is available",
            stomachHoverCrouch.Kind == DodgeKind.BodyLean && stomachHoverLean.Kind == DodgeKind.BodyLean
            && limbHoverCrouch.Kind == DodgeKind.BodyLean && limbHoverLean.Kind == DodgeKind.BodyLean);
        var steadyStomach = DodgePolicy.ChooseAdaptiveState(AimRegion.Stomach, 0f, 0f, 0f, 0f, 0.65f,
            DodgeKind.Crouch, true, true, 1);
        var steadyLimb = DodgePolicy.ChooseAdaptiveState(AimRegion.Limb, 0f, 0f, 0f, 0f, 0.65f,
            DodgeKind.Crouch, true, true, 1);
        Check("stationary centered stomach and limb tracking releases crouch",
            steadyStomach.Kind == DodgeKind.BodyLean && steadyLimb.Kind == DodgeKind.BodyLean);
        var headWithoutOutput = DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0f, 0f, 0.9f, 0f, 0.65f,
            DodgeKind.BodyLean, false, false, 1);
        Check("fast head pressure without optional outputs still crouches", headWithoutOutput.Kind == DodgeKind.Crouch && headWithoutOutput.TiltDirection == 0);
        var steadyHeadWithoutOutput = DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0f, 0f, 0f, 0f, 0.65f,
            DodgeKind.Crouch, false, false, 1);
        var steadyChestWithoutLean = DodgePolicy.ChooseAdaptiveState(AimRegion.Chest, 0f, 0f, 0f, 0f, 0.65f,
            DodgeKind.Crouch, true, false, 1);
        var steadyChestWithoutOutput = DodgePolicy.ChooseAdaptiveState(AimRegion.Chest, 0f, 0f, 0f, 0f, 0.65f,
            DodgeKind.Crouch, false, false, 1);
        var steadyStomachWithoutOutput = DodgePolicy.ChooseAdaptiveState(AimRegion.Stomach, 0f, 0f, 0f, 0f, 0.65f,
            DodgeKind.Crouch, false, false, 1);
        var steadyUnknown = DodgePolicy.ChooseAdaptiveState(AimRegion.Unknown, 0f, 0f, 0f, 0f, 0.65f,
            DodgeKind.Crouch, true, true, 1);
        var fastUnknown = DodgePolicy.ChooseAdaptiveState(AimRegion.Unknown, 0f, 0f, 0.9f, 0f, 0.65f,
            DodgeKind.Stand, true, true, 1);
        Check("no-output vital-region fallback stays physical while optional outputs take priority",
            steadyHeadWithoutOutput.Kind == DodgeKind.Crouch
            && steadyChestWithoutLean.Kind == DodgeKind.HeadTilt
            && steadyChestWithoutOutput.Kind == DodgeKind.Crouch
            && steadyStomachWithoutOutput.Kind == DodgeKind.Crouch
            && steadyUnknown.Kind == DodgeKind.BodyLean);
        Check("fast unknown tracking prefers optional outputs over full crouch", fastUnknown.Kind == DodgeKind.BodyLean);
        CheckAdaptiveFixedPoint();
        CheckFireManeuverPolicy();
        CheckCompatibilityPolicy();
        CheckIntegratedCompatibilityPolicy();

        var centered = DodgePolicy.CalculateScreenOffset(0.5f, 0.5f);
        Check("projected target anchor centers at screen center", centered.X == 0f && centered.Y == 0f);
        var displaced = DodgePolicy.CalculateScreenOffset(0.75f, 0.25f);
        Check("projected target anchor produces nonzero crosshair offset", displaced.X == 0.5f && displaced.Y == -0.5f);
        var clamped = DodgePolicy.CalculateScreenOffset(1.5f, -0.5f);
        Check("projected target offset stays within half-screen bounds", clamped.X == 1f && clamped.Y == -1f);
        var firstMotion = DodgePolicy.ObserveAim(default, new ScreenOffset(0.2f, -0.1f), 0f);
        Check("first aim sample records offset without invented velocity", firstMotion.HasPrevious && firstMotion.OffsetX == 0.2f && firstMotion.Speed == 0f);
        var movingMotion = DodgePolicy.ObserveAim(firstMotion, new ScreenOffset(0.5f, -0.1f), 0.1f);
        Check("aim motion computes nonzero smoothed velocity", movingMotion.VelocityX > 0f && movingMotion.Speed > 0f);
        var reverseMotion = DodgePolicy.ObserveAim(firstMotion, new ScreenOffset(-0.1f, -0.1f), 0.1f);
        Check("aim motion follows reverse crosshair direction", reverseMotion.VelocityX < 0f);
        var settledMotion = DodgePolicy.ObserveAim(movingMotion, new ScreenOffset(0.5f, -0.1f), 0.1f);
        Check("aim motion decays velocity after crosshair settles", settledMotion.Speed < movingMotion.Speed);
        var lowFpsMotion = DodgePolicy.ObserveAim(firstMotion, new ScreenOffset(0.8f, -0.1f), 0.2f);
        Check("low-FPS aim velocity uses the actual sample interval",
            Math.Abs(lowFpsMotion.VelocityX - 3f * (1f - (float)Math.Exp(-2.4f))) < 0.0001f);
        var switchedRegionMotion = DodgePolicy.ObserveAim(movingMotion, new ScreenOffset(-0.8f, 0.5f), 0.1f, true);
        Check("body-part anchor switch resets invented aim velocity", switchedRegionMotion.Speed == 0f && switchedRegionMotion.OffsetX == -0.8f);
        var settleEntryMotion = DodgePolicy.ObserveAim(firstMotion, new ScreenOffset(0.2f, -0.1f), 0.04f, true);
        var settleFollowupMotion = DodgePolicy.ObserveAim(settleEntryMotion, new ScreenOffset(0.5f, -0.1f), 0.04f);
        var settleLaterMotion = DodgePolicy.ObserveAim(settleFollowupMotion, new ScreenOffset(0.65f, -0.1f), 0.04f);
        Check("self-motion settling resets velocity once instead of erasing every resumed sample",
            settleEntryMotion.Speed == 0f && settleFollowupMotion.VelocityX > 0f
            && settleLaterMotion.VelocityX > 0f);

        var rootPosition = Vector3.zero;
        var rootRotation = Quaternion.identity;
        var neutralReference = new Vector3(0.1f, 1f, 0f);
        var localReference = AimReferenceMath.CaptureLocal(rootPosition, rootRotation, neutralReference);
        var crouchedReference = neutralReference + new Vector3(-0.08f, -0.5f, 0f);
        var stableReference = AimReferenceMath.Resolve(rootPosition, rootRotation, localReference);
        Check("root-local reference ignores delayed crouch animation",
            Vector3.Distance(stableReference, neutralReference) < 0.0001f
            && Vector3.Distance(crouchedReference, stableReference) > 0.4f);
        Check("opposite pose animation does not accumulate reference drift",
            Vector3.Distance(AimReferenceMath.Resolve(rootPosition, rootRotation, localReference), neutralReference) < 0.0001f);
        var movedRootReference = AimReferenceMath.Resolve(new Vector3(1f, 0f, 0f), rootRotation, localReference);
        Check("genuine root locomotion remains part of the aim reference",
            Vector3.Distance(movedRootReference, neutralReference + Vector3.right) < 0.0001f);
        var yawQuarterTurn = new Quaternion(0f, (float)Math.Sin(Math.PI / 4f), 0f, (float)Math.Cos(Math.PI / 4f));
        var turnedRootReference = AimReferenceMath.Resolve(Vector3.zero, yawQuarterTurn,
            new Vector3(1f, 0f, 0f));
        Check("reference follows genuine bot root rotation",
            Vector3.Distance(turnedRootReference, new Vector3(0f, 0f, -1f)) < 0.0001f);
        var beforeSelfMotion = DodgePolicy.ObserveAim(default,
            new ScreenOffset(stableReference.x, stableReference.y), 0f);
        var afterSelfMotion = DodgePolicy.ObserveAim(beforeSelfMotion,
            new ScreenOffset(stableReference.x, stableReference.y), 0.04f);
        Check("self-induced anchor movement does not invent crosshair velocity", afterSelfMotion.Speed == 0f);
        var approachBaseline = DodgePolicy.ObserveAim(default, new ScreenOffset(0.1f, 0f), 0f);
        var genuineApproach = DodgePolicy.ObserveAim(approachBaseline,
            new ScreenOffset(0.06f, 0f), 0.04f);
        genuineApproach = DodgePolicy.ObserveAim(genuineApproach,
            new ScreenOffset(0.02f, 0f), 0.04f);
        Check("genuine player-driven approach survives reference compensation",
            DodgePolicy.CalculateClosingMotion(genuineApproach.OffsetX, genuineApproach.OffsetY,
                genuineApproach.VelocityX, genuineApproach.VelocityY, 0.65f) >= 0.68f);

        var regionTracker = new AimRegionTracker();
        Check("first hit region initializes immediately",
            regionTracker.Observe(AimRegion.Head, 0f, 0.32f) && regionTracker.Current == AimRegion.Head);
        Check("single-frame chest flicker does not replace stable head region",
            !regionTracker.Observe(AimRegion.Chest, 0.04f, 0.32f)
            && !regionTracker.Observe(AimRegion.Head, 0.08f, 0.32f)
            && regionTracker.Current == AimRegion.Head);
        Check("sustained region change confirms at the exact boundary",
            !regionTracker.Observe(AimRegion.Chest, 0.12f, 0.32f)
            && !regionTracker.Observe(AimRegion.Chest, 0.439f, 0.32f)
            && regionTracker.Observe(AimRegion.Chest, 0.44f, 0.32f)
            && regionTracker.Current == AimRegion.Chest);
        regionTracker.Observe(AimRegion.Stomach, 0.48f, 0.32f);
        regionTracker.ClearCandidate();
        Check("aim reacquisition clears an incomplete region candidate",
            !regionTracker.Observe(AimRegion.Stomach, 2f, 0.32f)
            && regionTracker.Current == AimRegion.Chest);
        var flickerTracker = new AimRegionTracker();
        flickerTracker.Observe(AimRegion.Head, 0f, 0.32f);
        bool stableThroughFlicker = true;
        for (int i = 1; i <= 50; i++)
        {
            float now = i * 0.04f;
            var observed = i % 2 == 0 ? AimRegion.Chest : AimRegion.Head;
            flickerTracker.Observe(observed, now, 0.32f);
            stableThroughFlicker &= flickerTracker.Current == AimRegion.Head;
        }
        Check("rapid head-chest flicker cannot cause maneuver chatter", stableThroughFlicker);
        var shotRegionTracker = new AimRegionTracker();
        shotRegionTracker.Observe(AimRegion.Chest, 0f, 0.32f);
        Check("an accepted shot immediately adopts its exact hit region",
            shotRegionTracker.Observe(AimRegion.Head, 0.04f, 0.32f, true)
            && shotRegionTracker.Current == AimRegion.Head
            && !shotRegionTracker.Observe(AimRegion.Head, 0.12f, 0.32f, true)
            && !shotRegionTracker.Observe(AimRegion.Chest, 0.08f, 0.32f)
            && shotRegionTracker.Current == AimRegion.Head);
        var logLikeDecision = DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0f, -0.05f, 0f, 0f,
            0.65f, DodgeKind.HeadTilt, true, true, 1);
        Check("log-like settled head input keeps combined head tilt and lean",
            logLikeDecision.Kind == DodgeKind.HeadTilt && logLikeDecision.LeanDirection == 1);
        var heldHead = DodgePolicy.HoldCurrentManeuver(DodgeKind.HeadTilt, -1, 1, true, true);
        var heldCrouch = DodgePolicy.HoldCurrentManeuver(DodgeKind.Crouch, -1, 1, true, true);
        var heldLean = DodgePolicy.HoldCurrentManeuver(DodgeKind.BodyLean, -1, 1, true, true);
        Check("pending posture change still permits compatible head and lean correction",
            heldHead.Kind == DodgeKind.HeadTilt && heldHead.TiltDirection == -1 && heldHead.LeanDirection == 1);
        Check("pending posture change keeps combined crouch directions",
            heldCrouch.Kind == DodgeKind.Crouch && heldCrouch.TiltDirection == -1 && heldCrouch.LeanDirection == 1);
        Check("pending posture change keeps lean without incompatible head output",
            heldLean.Kind == DodgeKind.BodyLean && heldLean.TiltDirection == 0 && heldLean.LeanDirection == 1);
        Check("held maneuver never requests unavailable outputs",
            DodgePolicy.HoldCurrentManeuver(DodgeKind.Crouch, -1, 1, false, false).TiltDirection == 0
            && DodgePolicy.HoldCurrentManeuver(DodgeKind.Crouch, -1, 1, false, false).LeanDirection == 0
            && DodgePolicy.HoldCurrentManeuver(DodgeKind.HeadTilt, -1, 1, true, false).LeanDirection == 0);
        Check("transition entry resets the next aim sample without repeated settle resets",
            DodgePolicy.ShouldResetAimVelocity(true, false, false, false)
            == false
            && DodgePolicy.ShouldResetAimVelocity(true, true, false, false)
            && DodgePolicy.ShouldResetAimVelocity(true, false, true, false)
            && DodgePolicy.ShouldResetAimVelocity(true, false, false, true)
            && !DodgePolicy.ShouldResetAimVelocity(false, true, true, true));
        Check("head and body transitions freeze the complete aim sample",
            !DodgePolicy.IsAimSampleSettled(0.17f, 0.18f)
            && DodgePolicy.IsAimSampleSettled(0.18f, 0.18f));
        var scanCadence = new ScanCadence();
        scanCadence.Reset(0.033f);
        scanCadence.Observe(0.5f);
        scanCadence.Observe(0.5f);
        scanCadence.Observe(0.033f);
        float variableFpsPeriod = DodgePolicy.CalculateObservationPeriod(scanCadence.RecentMaximum, 9, 4);
        Check("variable-FPS polling retains the slow scans in its recent window",
            Math.Abs(variableFpsPeriod - 1.5f) < 0.0001f
            && DodgePolicy.CalculateObservationGap(variableFpsPeriod) > 1.033f
            && !DodgePolicy.Expired(1.033f, 0f, 0.8f + variableFpsPeriod));
        float singleTargetPeriod = DodgePolicy.CalculateObservationPeriod(0.1f, 1, 4);
        float manyTargetPeriod = DodgePolicy.CalculateObservationPeriod(0.1f, 36, 4);
        Check("10 Hz sampling leaves enough jitter tolerance for region confirmation",
            singleTargetPeriod == 0.1f && DodgePolicy.CalculateObservationGap(singleTargetPeriod) > 0.2f);
        Check("multi-bot leases survive their scheduled polling round",
            Math.Abs(manyTargetPeriod - 0.9f) < 0.0001f
            && !DodgePolicy.Expired(0.9f, 0f, 0.8f + manyTargetPeriod));
        Check("sprint restore follows latest mover stop intent", !DodgePolicy.ShouldRestoreMoverSprint(true, false));
        Check("stopped mover prevents stale physical sprint restore", !DodgePolicy.ShouldRestorePhysicalSprint(true, true, false, true));
        Check("physical sprint restores when no mover lease exists", DodgePolicy.ShouldRestorePhysicalSprint(true, true, false, false));
        Check("combined head tilt and lean keeps sprint suppressed",
            !DodgePolicy.ShouldRestoreSprintBeforeLean(DodgeKind.HeadTilt, 1, true)
            && !DodgePolicy.ShouldRestoreSprintBeforeLean(DodgeKind.HeadTilt, -1, true));
        Check("head-only or unavailable lean allows sprint restore",
            DodgePolicy.ShouldRestoreSprintBeforeLean(DodgeKind.HeadTilt, 0, true)
            && DodgePolicy.ShouldRestoreSprintBeforeLean(DodgeKind.HeadTilt, 1, false));
        Check("standing physical maneuver restores sprint before applying lean",
            DodgePolicy.ShouldRestoreSprintBeforeLean(DodgeKind.Stand, 1, true));
        Check("sprint never restores before standing transition", !DodgePolicy.ShouldRestorePhysicalSprint(false, true, true, true));
        bool nestedSprintIntent = DodgePolicy.UpdatePhysicalSprintIntent(false, true, false);
        nestedSprintIntent = DodgePolicy.UpdatePhysicalSprintIntent(nestedSprintIntent, false, true);
        Check("nested sprint cancellation preserves outer enable intent", nestedSprintIntent);
        Check("later genuine sprint stop still clears intent", !DodgePolicy.UpdatePhysicalSprintIntent(nestedSprintIntent, false, false));

        var sprintPoseRestore = new PoseRestoreTracker(1f);
        sprintPoseRestore.SyncObservedTarget(0f);
        sprintPoseRestore.NoteExternalIntent(1f);
        sprintPoseRestore.ObserveTarget(0f);
        sprintPoseRestore.SyncObservedTarget(0f);
        Check("crouched bot sprint request survives controlled pose writes", sprintPoseRestore.RestorePose == 1f);
        sprintPoseRestore.ObserveTarget(0f);
        Check("release after crouched bot sprint restores standing", sprintPoseRestore.RestorePose == 1f);
        var externalPoseRestore = new PoseRestoreTracker(1f);
        externalPoseRestore.SyncObservedTarget(0f);
        externalPoseRestore.ObserveTarget(0.5f);
        Check("unhooked external target change is still adopted", externalPoseRestore.RestorePose == 0.5f);

        var sainHandbackRestore = new PoseRestoreTracker(0.4f);
        sainHandbackRestore.NoteExternalIntent(0.6f);
        float sainHandbackTarget = DodgePolicy.SelectSainRestoreTarget(0.6f, true, 0.5f, 6, 7);
        sainHandbackRestore.NoteExternalIntent(sainHandbackTarget);
        sainHandbackRestore.SyncObservedTarget(0.6f);
        sainHandbackRestore.ObserveTarget(0.6f);
        Check("SAIN hand-back is not overwritten by same-pass target observation", sainHandbackRestore.RestorePose == 0.5f);

        var sainInternalPoseRestore = new PoseRestoreTracker(0.4f);
        sainInternalPoseRestore.NoteExternalIntent(DodgePolicy.SelectSainRestoreTarget(0.4f, false, 0.4f, 4, 4));
        sainInternalPoseRestore.SyncObservedTarget(1f);
        sainInternalPoseRestore.ObserveTarget(1f);
        Check("SAIN internal pose change does not replace hand-back baseline", sainInternalPoseRestore.RestorePose == 0.4f);

        Console.WriteLine(_failed == 0 ? "AimDodge policy probes PASS" : $"AimDodge policy probes FAIL {_failed}");
        return _failed == 0 ? 0 : 1;
    }

    private static void CheckCompatibilityPolicy()
    {
        var blackDivRoles = new[] { 848420, 848421, 848422, 848423, 848424, 848426 };
        var isbRoles = new[]
        {
            13701, 13702, 13703, 13704, 13705, 13706, 13707,
            13708, 13709, 13710, 13711, 13712, 13713, 13714, 13715, 13716
        };
        bool blackDivClassified = true;
        foreach (int role in blackDivRoles)
            blackDivClassified &= BotCompatibilityPolicy.Classify(role, false) == BotCompatibilityFamily.BlackDiv;
        bool isbClassified = true;
        foreach (int role in isbRoles)
            isbClassified &= BotCompatibilityPolicy.Classify(role, false) == BotCompatibilityFamily.IsbSpecialForces;
        Check("all BlackDiv roles are recognized before generic boss logic", blackDivClassified);
        Check("all ISB roles are recognized before generic boss and follower logic", isbClassified);
        Check("custom AI identity takes precedence over BTR and EventRotator markers",
            BotCompatibilityPolicy.Classify(848424, true, true) == BotCompatibilityFamily.BlackDiv
            && BotCompatibilityPolicy.Classify(13702, true, true) == BotCompatibilityFamily.IsbSpecialForces);
        Check("native PMC, Scav, boss and follower roles use separate categories",
            BotCompatibilityPolicy.Classify(9, false) == BotCompatibilityFamily.Pmc
            && BotCompatibilityPolicy.Classify(51, false) == BotCompatibilityFamily.Pmc
            && BotCompatibilityPolicy.Classify(1, false) == BotCompatibilityFamily.Scav
            && BotCompatibilityPolicy.Classify(22, false) == BotCompatibilityFamily.Boss
            && BotCompatibilityPolicy.Classify(40, false) == BotCompatibilityFamily.Boss
            && BotCompatibilityPolicy.Classify(23, false) == BotCompatibilityFamily.BossFollower);
        Check("BTR requires its native role and unknown custom roles stay disabled",
            BotCompatibilityPolicy.Classify(46, true) == BotCompatibilityFamily.Btr
            && BotCompatibilityPolicy.Classify(13790, true) == BotCompatibilityFamily.Other
            && BotCompatibilityPolicy.Classify(-1, true) == BotCompatibilityFamily.Other);
        Check("EventRotator identity is explicit",
            BotCompatibilityPolicy.Classify(13790, false, true) == BotCompatibilityFamily.EventRotator);
        var defaults = BotCompatibilityOptions.Defaults();
        Check("standalone defaults enable only BlackDiv and ISB",
            defaults.IsEnabled(BotCompatibilityFamily.BlackDiv)
            && defaults.IsEnabled(BotCompatibilityFamily.IsbSpecialForces)
            && !defaults.IsEnabled(BotCompatibilityFamily.Pmc)
            && !defaults.IsEnabled(BotCompatibilityFamily.Scav)
            && !defaults.IsEnabled(BotCompatibilityFamily.Boss)
            && !defaults.IsEnabled(BotCompatibilityFamily.BossFollower)
            && !defaults.IsEnabled(BotCompatibilityFamily.Btr)
            && !defaults.IsEnabled(BotCompatibilityFamily.EventRotator)
            && !defaults.IsEnabled(BotCompatibilityFamily.Gus)
            && !defaults.IsEnabled(BotCompatibilityFamily.Scourge));
        var toggled = defaults;
        toggled.Pmc = true;
        toggled.Scav = true;
        toggled.Boss = true;
        toggled.BossFollower = true;
        toggled.Btr = true;
        toggled.EventRotator = true;
        toggled.Gus = true;
        toggled.Scourge = true;
        Check("each optional compatibility switch enables only its own family",
            toggled.IsEnabled(BotCompatibilityFamily.Pmc)
            && toggled.IsEnabled(BotCompatibilityFamily.Scav)
            && toggled.IsEnabled(BotCompatibilityFamily.Boss)
            && toggled.IsEnabled(BotCompatibilityFamily.BossFollower)
            && toggled.IsEnabled(BotCompatibilityFamily.Btr)
            && toggled.IsEnabled(BotCompatibilityFamily.EventRotator)
            && toggled.IsEnabled(BotCompatibilityFamily.Gus)
            && toggled.IsEnabled(BotCompatibilityFamily.Scourge));
        Check("unknown and other families cannot be enabled accidentally",
            !toggled.IsEnabled(BotCompatibilityFamily.Unknown)
            && !toggled.IsEnabled(BotCompatibilityFamily.Other));
    }

    private static void CheckIntegratedCompatibilityPolicy()
    {
        var roleNames = new[]
        {
            ("bossScourge", BotCompatibilityFamily.Scourge),
            ("followerScourge", BotCompatibilityFamily.Scourge),
            ("gus", BotCompatibilityFamily.Gus),
            ("cleanupcrew", BotCompatibilityFamily.EventRotator),
            ("pillager", BotCompatibilityFamily.EventRotator),
            ("bloodhound", BotCompatibilityFamily.EventRotator),
            ("basmach", BotCompatibilityFamily.EventRotator)
        };
        bool namesClassified = true;
        foreach (var entry in roleNames)
            namesClassified &= BotCompatibilityPolicy.ClassifyIntegrated(9, true, entry.Item1) == entry.Item2;
        Check("all EventRotator custom role names win over native IDs and BTR markers", namesClassified);
        Check("custom role names are case-insensitive",
            BotCompatibilityPolicy.ClassifyIntegrated(9, false, " BOSSSCOURGE ") == BotCompatibilityFamily.Scourge
            && BotCompatibilityPolicy.ClassifyIntegrated(9, false, "GuS") == BotCompatibilityFamily.Gus
            && BotCompatibilityPolicy.ClassifyIntegrated(9, false, "CLEANUPCREW") == BotCompatibilityFamily.EventRotator);

        var roleIds = new[]
        {
            (13790, BotCompatibilityFamily.Scourge),
            (13791, BotCompatibilityFamily.Scourge),
            (13795, BotCompatibilityFamily.Gus),
            (13792, BotCompatibilityFamily.EventRotator),
            (13793, BotCompatibilityFamily.EventRotator),
            (13794, BotCompatibilityFamily.EventRotator),
            (13796, BotCompatibilityFamily.EventRotator)
        };
        bool idsClassified = true;
        foreach (var entry in roleIds)
            idsClassified &= BotCompatibilityPolicy.ClassifyIntegrated(entry.Item1, true, entry.Item1.ToString()) == entry.Item2
                && BotCompatibilityPolicy.ClassifyIntegrated(entry.Item1, true, null) == entry.Item2;
        Check("all EventRotator custom role IDs use the numeric fallback", idsClassified);
        Check("unknown nonnumeric names do not inherit colliding custom role IDs",
            BotCompatibilityPolicy.ClassifyIntegrated(13790, false, "anotherModBoss") == BotCompatibilityFamily.Other
            && BotCompatibilityPolicy.ClassifyIntegrated(13795, false, "anotherModGus") == BotCompatibilityFamily.Other);
        Check("native followerKolontaySecurity remains under the native follower switch",
            BotCompatibilityPolicy.ClassifyIntegrated(45, false, "followerKolontaySecurity") == BotCompatibilityFamily.BossFollower);

        var defaults = BotCompatibilityOptions.IntegratedDefaults();
        Check("integrated defaults enable BlackDiv, ISB, EventRotator, GUS and Scourge only",
            defaults.IsEnabled(BotCompatibilityFamily.BlackDiv)
            && defaults.IsEnabled(BotCompatibilityFamily.IsbSpecialForces)
            && defaults.IsEnabled(BotCompatibilityFamily.EventRotator)
            && defaults.IsEnabled(BotCompatibilityFamily.Gus)
            && defaults.IsEnabled(BotCompatibilityFamily.Scourge)
            && !defaults.IsEnabled(BotCompatibilityFamily.Pmc)
            && !defaults.IsEnabled(BotCompatibilityFamily.Scav)
            && !defaults.IsEnabled(BotCompatibilityFamily.Boss)
            && !defaults.IsEnabled(BotCompatibilityFamily.BossFollower)
            && !defaults.IsEnabled(BotCompatibilityFamily.Btr));
    }

    private static void CheckAdaptiveFixedPoint()
    {
        var regions = new[] { AimRegion.Head, AimRegion.Chest, AimRegion.Stomach, AimRegion.Limb, AimRegion.Unknown };
        var currentKinds = new[] { DodgeKind.None, DodgeKind.Crouch, DodgeKind.HeadTilt, DodgeKind.BodyLean, DodgeKind.Stand };
        var motions = new[]
        {
            (X: 0f, Y: 0f, VX: 0f, VY: 0f),
            (X: 0f, Y: 0f, VX: 0.9f, VY: 0f),
            (X: 0.01f, Y: 0f, VX: 0.9f, VY: 0f),
            (X: 0.08f, Y: -0.13f, VX: 1.61f, VY: -0.75f),
            (X: -0.17f, Y: -0.01f, VX: -0.17f, VY: 0.55f),
            (X: 0.08f, Y: 0f, VX: -0.35f, VY: 0f),
            (X: 0.08f, Y: 0f, VX: 0.35f, VY: 0f),
            (X: 0.1f, Y: 0f, VX: 0f, VY: 0.9f),
            (X: 0.2f, Y: 0f, VX: 0f, VY: 0f),
        };
        int stable = 0;
        int cases = 0;
        int unstable = 0;
        bool outputsAvailable = true;
        bool avoidsFullCrouch = true;
        foreach (var region in regions)
        foreach (bool canTilt in new[] { false, true })
        foreach (bool canLean in new[] { false, true })
        foreach (var current in currentKinds)
        foreach (var motion in motions)
        foreach (float pressureDelta in new[] { 0f, -0.2f })
        foreach (float liveOffsetX in new[] { float.NaN, -0.12f, 0f, 0.12f })
        {
            var first = DodgePolicy.ChooseAdaptiveState(region, motion.X, motion.Y, motion.VX, motion.VY,
                0.65f, current, canTilt, canLean, -1, pressureDelta, liveOffsetX);
            int nextFallback = first.TiltDirection != 0 ? first.TiltDirection
                : first.LeanDirection != 0 ? first.LeanDirection : -1;
            var second = DodgePolicy.ChooseAdaptiveState(region, motion.X, motion.Y, motion.VX, motion.VY,
                0.65f, first.Kind, canTilt, canLean, nextFallback, pressureDelta, liveOffsetX);
            cases++;
            if (first.Kind == second.Kind && first.TiltDirection == second.TiltDirection
                && first.LeanDirection == second.LeanDirection)
            {
                stable++;
            }
            else
            {
                unstable++;
                if (unstable <= 20)
                    Console.WriteLine($"[UNSTABLE] {region} {current} tilt={canTilt} lean={canLean} offset=({motion.X},{motion.Y}) velocity=({motion.VX},{motion.VY}) delta={pressureDelta}: {first.Kind}/{first.TiltDirection}/{first.LeanDirection} -> {second.Kind}/{second.TiltDirection}/{second.LeanDirection}");
            }
            outputsAvailable &= OutputsAvailable(first, canTilt, canLean);
            avoidsFullCrouch &= !(canTilt || canLean) || first.Kind != DodgeKind.Crouch;
        }
        Check($"identical adaptive input is a fixed point in all {cases} cases", stable == cases);
        Check("adaptive decisions never request unavailable outputs", outputsAvailable);
        Check("adaptive decisions avoid sustained full crouch in all cases with optional outputs", avoidsFullCrouch);
        Check("outbound fast motion never escalates to crouch",
            !Crouches(AimRegion.Head, 0.08f, -0.13f, 1.61f, -0.75f)
            && !Crouches(AimRegion.Chest, 0.08f, -0.13f, 1.61f, -0.75f)
            && !Crouches(AimRegion.Stomach, 0.08f, -0.13f, 1.61f, -0.75f)
            && !Crouches(AimRegion.Limb, 0.08f, -0.13f, 1.61f, -0.75f));
        Check("tangent fast motion never escalates to crouch",
            !Crouches(AimRegion.Head, 0.1f, 0f, 0f, 0.9f)
            && !Crouches(AimRegion.Chest, 0.1f, 0f, 0f, 0.9f)
            && !Crouches(AimRegion.Stomach, 0.1f, 0f, 0f, 0.9f)
            && !Crouches(AimRegion.Limb, 0.1f, 0f, 0f, 0.9f));
        Check("inbound fast motion keeps standing head and lean evasion",
            !Crouches(AimRegion.Head, 0.08f, 0f, -0.9f, 0f)
            && !Crouches(AimRegion.Chest, 0.08f, 0f, -0.9f, 0f)
            && !Crouches(AimRegion.Stomach, 0.08f, 0f, -0.9f, 0f)
            && !Crouches(AimRegion.Limb, 0.08f, 0f, -0.9f, 0f));
        Check("no-output vital-region fallback still uses full crouch",
            DodgePolicy.ChooseAdaptiveState(AimRegion.Head, 0.08f, 0f, -0.9f, 0f, 0.65f,
                DodgeKind.HeadTilt, false, false, 1, -0.2f).Kind == DodgeKind.Crouch);
    }

    private static void CheckFireManeuverPolicy()
    {
        var currentKinds = new[] { DodgeKind.Crouch, DodgeKind.HeadTilt, DodgeKind.BodyLean, DodgeKind.Stand };
        var adaptiveKinds = new[] { DodgeKind.Crouch, DodgeKind.HeadTilt, DodgeKind.BodyLean, DodgeKind.Stand };
        bool switchesWhenPossible = true;
        bool outputsAvailable = true;
        bool avoidsFullCrouch = true;
        bool standingFireStable = true;
        int cases = 0;
        foreach (var current in currentKinds)
        foreach (var adaptiveKind in adaptiveKinds)
        foreach (bool canTilt in new[] { false, true })
        foreach (bool canLean in new[] { false, true })
        foreach (bool canPhysical in new[] { false, true })
        {
            if (!canTilt && !canPhysical) continue;
            var adaptive = new ManeuverDecision(adaptiveKind, -1, -1);
            var currentOutput = DodgePolicy.ResolveManeuverOutput(current, 0, 0, false, 0f, 1f);
            var fire = DodgePolicy.ChooseFireManeuver(adaptive, current, currentOutput,
                canTilt, canLean, canPhysical, 0f, 1f);
            var fireOutput = DodgePolicy.ResolveManeuverOutput(fire.Kind, fire.TiltDirection,
                fire.LeanDirection, fire.TiltDirection != 0, 0f, 1f);
            bool alternative = (canTilt && current != DodgeKind.HeadTilt)
                || (canLean && canPhysical && current != DodgeKind.BodyLean)
                || (canPhysical && current != DodgeKind.Crouch && current != DodgeKind.Stand
                    && current != DodgeKind.BodyLean);
            bool didSwitch = DodgePolicy.ManeuverOutputChanged(currentOutput, fireOutput);
            if (alternative && !didSwitch)
                Console.WriteLine($"[FIRE MATRIX] no switch current={current} adaptive={adaptiveKind} tilt={canTilt} lean={canLean} physical={canPhysical} result={fire.Kind}/{fire.TiltDirection}/{fire.LeanDirection}");
            bool outputsUsable = FireOutputsAvailable(fire, canTilt, canLean, canPhysical)
                || (!canPhysical && fire.Kind == current
                    && Math.Abs(fireOutput.Pose - currentOutput.Pose) < 0.001f);
            if (!outputsUsable)
                Console.WriteLine($"[FIRE MATRIX] unavailable current={current} adaptive={adaptiveKind} tilt={canTilt} lean={canLean} physical={canPhysical} result={fire.Kind}/{fire.TiltDirection}/{fire.LeanDirection}");
            switchesWhenPossible &= !alternative || didSwitch;
            outputsAvailable &= outputsUsable;
            avoidsFullCrouch &= !canPhysical || fire.Kind != DodgeKind.Crouch;
            standingFireStable &= current != DodgeKind.Stand || !canPhysical
                || fire.Kind == DodgeKind.Stand || fire.Kind == DodgeKind.QuickCrouch;
            cases++;
        }
        Check($"forced fire maneuvers switch whenever another output is available in all {cases} cases",
            switchesWhenPossible);
        Check("forced fire maneuvers never select unavailable head, lean or posture outputs",
            outputsAvailable);
        Check("forced fire maneuvers prefer a brief full-crouch dip over sustained full crouch",
            avoidsFullCrouch);
        Check("standing fire recovery never leaves its standing posture in all capability combinations",
            standingFireStable);
        var physicalFallback = DodgePolicy.ChooseFireManeuver(new ManeuverDecision(DodgeKind.Crouch),
            DodgeKind.Stand, new ManeuverOutput(1f, 0, 0), false, false, true, 1f, 1f);
        Check("physical-only fire fallback uses a full-crouch dip", physicalFallback.Kind == DodgeKind.QuickCrouch);
        Check("cold fire initialization always starts from a neutral standing posture",
            DodgePolicy.SelectFireStartKind(DodgeKind.Crouch, 1f) == DodgeKind.Stand
            && DodgePolicy.SelectFireStartKind(DodgeKind.HeadTilt, 1f) == DodgeKind.Stand
            && DodgePolicy.SelectFireStartKind(DodgeKind.BodyLean, 1f) == DodgeKind.Stand
            && DodgePolicy.SelectFireStartKind(DodgeKind.Crouch, 0f) == DodgeKind.Crouch);
        var coldPhysicalFire = DodgePolicy.ChooseFireManeuver(new ManeuverDecision(DodgeKind.Crouch),
            DodgeKind.Stand, new ManeuverOutput(1f, 0, 0), false, false, true, 1f, 1f);
        Check("cold physical-only fire starts a dip instead of pre-committing to full crouch",
            coldPhysicalFire.Kind == DodgeKind.QuickCrouch);
        var gatedRequest = new FireManeuverRequest();
        var disabledQuick = DodgePolicy.ChooseFireManeuver(new ManeuverDecision(DodgeKind.Crouch),
            DodgeKind.Crouch, new ManeuverOutput(0f, 0, 0), false, false, true, 0f, 1f,
            gatedRequest, 1f, false, true);
        var coolingQuick = DodgePolicy.ChooseFireManeuver(new ManeuverDecision(DodgeKind.Crouch),
            DodgeKind.Crouch, new ManeuverOutput(0f, 0, 0), false, false, true, 0f, 1f,
            gatedRequest, 1f, true, false);
        Check("forced fire respects disabled quick crouch and its cooldown without full crouch",
            disabledQuick.Kind == DodgeKind.Stand && coolingQuick.Kind == DodgeKind.Stand);
        var preservingQuick = DodgePolicy.ChooseFireManeuver(new ManeuverDecision(DodgeKind.Crouch),
            DodgeKind.HeadTilt, new ManeuverOutput(1f, 1, -1), true, true, true, 1f, 1f,
            gatedRequest, 1f, true, true);
        Check("forced fire prioritizes a crouch dip while preserving head and lean output",
            preservingQuick.Kind == DodgeKind.QuickCrouch
            && preservingQuick.TiltDirection == 1 && preservingQuick.LeanDirection == -1);
        var standingRecovery = DodgePolicy.ChooseFireManeuver(new ManeuverDecision(DodgeKind.HeadTilt, -1, -1),
            DodgeKind.Stand, new ManeuverOutput(1f, 1, 1), true, true, true, 0f, 1f,
            gatedRequest, 1f, true, false);
        Check("fire recovery keeps standing head and lean evasion instead of releasing it",
            standingRecovery.Kind == DodgeKind.Stand
            && standingRecovery.TiltDirection == -1 && standingRecovery.LeanDirection == -1);
        Check("standing fire output preserves head and lean while held",
            DodgePolicy.HoldCurrentManeuver(DodgeKind.Stand, 1, -1, true, true).Kind == DodgeKind.Stand
            && DodgePolicy.HoldCurrentManeuver(DodgeKind.Stand, 1, -1, true, true).TiltDirection == 1
            && DodgePolicy.HoldCurrentManeuver(DodgeKind.Stand, 1, -1, true, true).LeanDirection == -1);
        Check("standing fire output never escalates into a different posture",
            DodgePolicy.ChooseFireManeuver(new ManeuverDecision(DodgeKind.BodyLean, -1, -1),
                DodgeKind.Stand, new ManeuverOutput(1f, 1, 1), true, true, true, 1f, 1f,
                gatedRequest, 1f, true, false).Kind == DodgeKind.Stand);
        Check("standing fire output keeps its posture even between forced requests",
            DodgePolicy.HoldStandingFireDecision(new ManeuverDecision(DodgeKind.HeadTilt, -1, 1),
                DodgeKind.Stand, true, true, false).Kind == DodgeKind.Stand
            && DodgePolicy.HoldStandingFireDecision(new ManeuverDecision(DodgeKind.HeadTilt, -1, 1),
                DodgeKind.Stand, true, true, false).TiltDirection == -1
            && DodgePolicy.HoldStandingFireDecision(new ManeuverDecision(DodgeKind.HeadTilt, -1, 1),
                DodgeKind.Stand, false, true, false).Kind == DodgeKind.HeadTilt);
        var forcedColdDecision = DodgePolicy.ChooseFireManeuver(new ManeuverDecision(DodgeKind.Crouch),
            DodgeKind.Stand, new ManeuverOutput(1f, 0, 0), false, false, true, 1f, 1f);
        Check("a forced cold fire is not overwritten by the between-request standing hold",
            DodgePolicy.HoldStandingFireDecision(forcedColdDecision, DodgeKind.Stand,
                true, true, true).Kind == DodgeKind.QuickCrouch
            && DodgePolicy.HoldStandingFireDecision(forcedColdDecision, DodgeKind.Stand,
                true, true, false).Kind == DodgeKind.Stand);
        Check("sprint restoration waits for standing without active lean",
            DodgePolicy.ShouldRestoreSprintAfterStand(DodgeKind.Stand, 0)
            && !DodgePolicy.ShouldRestoreSprintAfterStand(DodgeKind.Stand, -1)
            && !DodgePolicy.ShouldRestoreSprintAfterStand(DodgeKind.QuickCrouch, 0));
        Check("fire pressure keeps real-time head direction during self-motion settling",
            DodgePolicy.ShouldUseLiveAnchor(AimRegion.Head, AimRegion.Head, true, true)
            && !DodgePolicy.ShouldUseLiveAnchor(AimRegion.Chest, AimRegion.Head, true, true)
            && !DodgePolicy.ShouldUseLiveAnchor(AimRegion.Head, AimRegion.Head, true, false));
        Check("confirmed fire pressure uses live hit direction without stable-reference motion",
            DodgePolicy.ShouldUseLiveDirection(0f, 0f, 0f, true)
            && !DodgePolicy.ShouldUseLiveDirection(0f, 0f, 0f, false));
        Check("forced fire evaluation survives disabled adaptive evasion and settling",
            DodgePolicy.CanEvaluateAdaptiveDecision(false, false, true, true, true, false)
            && !DodgePolicy.CanEvaluateAdaptiveDecision(false, false, false, true, false, true)
            && !DodgePolicy.CanEvaluateAdaptiveDecision(true, true, true, true, false, true)
            && !DodgePolicy.CanEvaluateAdaptiveDecision(false, true, false, false, true, true));
        var sameHeadOutput = new ManeuverOutput(0f, 1, 0);
        var crouchedHeadOutput = new ManeuverOutput(0f, 1, 0);
        var oppositeHeadOutput = new ManeuverOutput(0f, -1, 0);
        Check("a failed fire fallback to the same output does not count as an applied maneuver",
            !DodgePolicy.ManeuverOutputChanged(sameHeadOutput, crouchedHeadOutput)
            && DodgePolicy.ManeuverOutputChanged(sameHeadOutput, new ManeuverOutput(1f, 1, 0))
            && DodgePolicy.ManeuverOutputChanged(sameHeadOutput, oppositeHeadOutput));
        var equivalentCrouch = DodgePolicy.ChooseFireManeuver(new ManeuverDecision(DodgeKind.HeadTilt, 1),
            DodgeKind.Crouch, crouchedHeadOutput, true, false, false, 0f, 1f);
        var equivalentOverweight = DodgePolicy.ChooseFireManeuver(new ManeuverDecision(DodgeKind.HeadTilt),
            DodgeKind.Crouch, new ManeuverOutput(0.5f, 0, 0), false, false, false, 1f, 0.5f);
        Check("fire selection replaces an equivalent posture candidate with a real head reversal",
            equivalentCrouch.Kind == DodgeKind.Crouch && equivalentCrouch.TiltDirection == -1
            && equivalentOverweight.Kind == DodgeKind.Crouch && equivalentOverweight.TiltDirection == 0);
        var leanAlternative = DodgePolicy.ChooseFireManeuver(new ManeuverDecision(DodgeKind.HeadTilt, 1),
            DodgeKind.Crouch, crouchedHeadOutput, true, true, true, 0f, 1f);
        Check("fire selection tries another real output after an equivalent posture candidate",
            leanAlternative.Kind != DodgeKind.Crouch
            && DodgePolicy.ManeuverOutputChanged(crouchedHeadOutput,
                DodgePolicy.ResolveManeuverOutput(leanAlternative.Kind, leanAlternative.TiltDirection,
                    leanAlternative.LeanDirection, leanAlternative.TiltDirection != 0, 0f, 1f)));
        var retryRequest = new FireManeuverRequest();
        retryRequest.Request();
        var climbAlternative = DodgePolicy.ChooseFireManeuver(new ManeuverDecision(DodgeKind.HeadTilt, 1),
            DodgeKind.Crouch, new ManeuverOutput(0f, 1, 0), true, false, false, 1f, 1f,
            retryRequest, 10f);
        Check("unavailable physical control still permits a same-kind head-only reversal",
            climbAlternative.Kind == DodgeKind.Crouch && climbAlternative.TiltDirection == -1);
        retryRequest.Reject(new ManeuverDecision(DodgeKind.HeadTilt, 1), 10f);
        var retryAlternative = DodgePolicy.ChooseFireManeuver(new ManeuverDecision(DodgeKind.HeadTilt, 1),
            DodgeKind.Crouch, new ManeuverOutput(0f, 1, 0), true, false, false, 1f, 1f,
            retryRequest, 10.01f);
        Check("a failed physical restore no longer starves an available head-only reversal",
            retryAlternative.Kind == DodgeKind.Crouch && retryAlternative.TiltDirection == -1);
        retryRequest.Request();
        Check("continuous fire preserves failed-candidate exclusions until a real switch",
            retryRequest.WasRejected(new ManeuverDecision(DodgeKind.HeadTilt, 1), 10.49f)
            && !retryRequest.WasRejected(new ManeuverDecision(DodgeKind.HeadTilt, 1), 10.5f));
        retryRequest.Complete(10f, 0.18f, true);
        Check("a successful retry clears failed-candidate exclusions",
            !retryRequest.WasRejected(new ManeuverDecision(DodgeKind.HeadTilt, 1), 10.5f));
        retryRequest.Request();
        retryRequest.Reject(new ManeuverDecision(DodgeKind.HeadTilt, 1), 10.5f);
        retryRequest.ResetRejections();
        Check("a new fire-pressure window clears stale failed-candidate exclusions",
            !retryRequest.WasRejected(new ManeuverDecision(DodgeKind.HeadTilt, 1), 10.5f));
        var fireRequest = new FireManeuverRequest();
        fireRequest.Request();
        fireRequest.Complete(10f, 0.18f, false);
        Check("a failed fire transition retains its accepted maneuver request",
            fireRequest.Requested && fireRequest.Ready(10.01f));
        fireRequest.Complete(10f, 0.18f, true);
        Check("a successful fire transition consumes the request and starts the exact rate limit",
            !fireRequest.Requested && !fireRequest.Ready(10.17f));
        fireRequest.Request();
        Check("continuous fire queues a request but cannot switch before the rate limit",
            fireRequest.Requested && !fireRequest.Ready(10.17f) && fireRequest.Ready(10.18f));
        var otherBotRequest = new FireManeuverRequest();
        otherBotRequest.Request();
        Check("fire maneuver requests remain isolated per bot",
            fireRequest.Requested && otherBotRequest.Requested && otherBotRequest.Ready(10.18f));
        Check("continuous fire obeys the exact minimum maneuver-switch boundary",
            !DodgePolicy.CanForceFireManeuver(10.17f, 10.18f)
            && DodgePolicy.CanForceFireManeuver(10.18f, 10.18f));
        var activeQuickCrouch = new ManeuverDecision(DodgeKind.QuickCrouch);
        Check("forced fire never interrupts the timed quick-crouch pulse",
            DodgePolicy.ChooseFireManeuver(new ManeuverDecision(DodgeKind.Crouch),
                DodgeKind.QuickCrouch, new ManeuverOutput(0f, 0, 0), true, true, true, 0f, 1f).Kind == DodgeKind.QuickCrouch
            && DodgePolicy.ChooseFireManeuver(activeQuickCrouch,
                DodgeKind.HeadTilt, new ManeuverOutput(0f, 1, 0), true, true, true, 0f, 1f).Kind == DodgeKind.QuickCrouch);
    }

    private static bool FireOutputsAvailable(ManeuverDecision decision, bool canTilt, bool canLean,
        bool canPhysical)
    {
        return (canTilt || decision.Kind != DodgeKind.HeadTilt)
            && (decision.TiltDirection == 0 || canTilt)
            && (canLean && canPhysical || decision.LeanDirection == 0)
            && (decision.Kind != DodgeKind.BodyLean || canLean && canPhysical)
            && (decision.Kind != DodgeKind.Crouch && decision.Kind != DodgeKind.Stand
                && decision.Kind != DodgeKind.QuickCrouch || canPhysical);
    }

    private static bool Crouches(AimRegion region, float x, float y, float vx, float vy)
    {
        var entry = DodgePolicy.ChooseAdaptiveState(region, x, y, vx, vy, 0.65f,
            DodgeKind.HeadTilt, true, true, 1, -0.2f);
        var retention = DodgePolicy.ChooseAdaptiveState(region, x, y, vx, vy, 0.65f,
            DodgeKind.Crouch, true, true, 1, -0.2f);
        return entry.Kind == DodgeKind.Crouch && retention.Kind == DodgeKind.Crouch;
    }

    private static bool OutputsAvailable(ManeuverDecision decision, bool canTilt, bool canLean)
    {
        return (canTilt || decision.Kind != DodgeKind.HeadTilt)
            && (canLean || decision.LeanDirection == 0);
    }

    private static Quaternion TestRotation(float pitch, float yaw, float roll)
    {
        const float radiansPerDegree = (float)Math.PI / 180f;
        float halfPitch = pitch * radiansPerDegree * 0.5f;
        float halfYaw = yaw * radiansPerDegree * 0.5f;
        float halfRoll = roll * radiansPerDegree * 0.5f;
        var x = new Quaternion((float)Math.Sin(halfPitch), 0f, 0f, (float)Math.Cos(halfPitch));
        var y = new Quaternion(0f, (float)Math.Sin(halfYaw), 0f, (float)Math.Cos(halfYaw));
        var z = new Quaternion(0f, 0f, (float)Math.Sin(halfRoll), (float)Math.Cos(halfRoll));
        return z * y * x;
    }

    private static void Check(string name, bool ok)
    {
        Console.WriteLine($"[{(ok ? "OK" : "FAIL")}] {name}");
        if (!ok) _failed++;
    }
}
