using System;

namespace AimDodge;

internal readonly struct AimPressure
{
    internal AimPressure(float offsetX, float velocityX, float liveOffsetX, AimRegion region, bool fire)
    {
        OffsetX = offsetX;
        VelocityX = velocityX;
        LiveOffsetX = liveOffsetX;
        Region = region;
        Fire = fire;
    }

    internal float OffsetX { get; }
    internal float VelocityX { get; }
    internal float LiveOffsetX { get; }
    internal AimRegion Region { get; }
    internal bool Fire { get; }
}

internal static class MultiAimPolicy
{
    internal static ManeuverDecision Choose(AimPressure[] aimers, int count, bool canTilt, bool canLean,
        bool canPhysical, bool quickCrouchEnabled, float restorePose, float maxPose)
    {
        if (aimers == null || count <= 0) return new ManeuverDecision(DodgeKind.None);
        if (count > aimers.Length) count = aimers.Length;
        int primary = SelectPrimary(aimers, count);
        int direction = DirectionOf(aimers[primary]);
        if (direction == 0) direction = 1;

        bool positive = false;
        bool negative = false;
        for (int i = 0; i < count; i++)
        {
            int side = DirectionOf(aimers[i]);
            if (side > 0) positive = true;
            else if (side < 0) negative = true;
        }
        bool contested = positive && negative;
        if (contested && canPhysical)
        {
            if (quickCrouchEnabled && DodgePolicy.CanPulseQuickCrouch(restorePose, maxPose))
                return new ManeuverDecision(DodgeKind.QuickCrouch);
            if (restorePose > 0.25f) return new ManeuverDecision(DodgeKind.Crouch);
        }

        int headDirection = canTilt ? direction : 0;
        int leanDirection = canLean ? direction : 0;
        switch (aimers[primary].Region)
        {
            case AimRegion.Head:
                if (canTilt) return new ManeuverDecision(DodgeKind.HeadTilt, headDirection, leanDirection);
                if (canLean) return new ManeuverDecision(DodgeKind.BodyLean, 0, leanDirection);
                return new ManeuverDecision(DodgeKind.Crouch);
            case AimRegion.Chest:
            case AimRegion.Stomach:
                if (canLean) return new ManeuverDecision(DodgeKind.BodyLean, headDirection, leanDirection);
                if (canTilt) return new ManeuverDecision(DodgeKind.HeadTilt, headDirection, 0);
                return new ManeuverDecision(DodgeKind.Crouch);
            case AimRegion.Limb:
                if (canLean) return new ManeuverDecision(DodgeKind.BodyLean, headDirection, leanDirection);
                if (canTilt) return new ManeuverDecision(DodgeKind.HeadTilt, headDirection, 0);
                return new ManeuverDecision(DodgeKind.Stand);
            default:
                if (canLean) return new ManeuverDecision(DodgeKind.BodyLean, headDirection, leanDirection);
                if (canTilt) return new ManeuverDecision(DodgeKind.HeadTilt, headDirection, 0);
                return new ManeuverDecision(DodgeKind.Stand);
        }
    }

    internal static int SelectPrimary(AimPressure[] aimers, int count)
    {
        int best = 0;
        int bestPriority = PrimaryPriority(aimers[0]);
        float bestCentered = Centeredness(aimers[0]);
        for (int i = 1; i < count; i++)
        {
            int priority = PrimaryPriority(aimers[i]);
            float centered = Centeredness(aimers[i]);
            if (priority < bestPriority || priority == bestPriority && centered < bestCentered)
            {
                best = i;
                bestPriority = priority;
                bestCentered = centered;
            }
        }
        return best;
    }

    internal static int DirectionOf(in AimPressure aimer)
    {
        float live = aimer.LiveOffsetX;
        bool liveFinite = !float.IsNaN(live) && !float.IsInfinity(live);
        int fallback = liveFinite && Math.Abs(live) > 0.001f
            ? Math.Sign(live)
            : aimer.OffsetX >= 0f ? 1 : -1;
        int direction = DodgePolicy.SelectDirection(aimer.OffsetX, aimer.VelocityX, live, fallback);
        return direction == 0 ? fallback : direction;
    }

    private static int PrimaryPriority(in AimPressure aimer)
    {
        if (aimer.Fire) return 0;
        return aimer.Region switch
        {
            AimRegion.Head => 1,
            AimRegion.Chest => 2,
            AimRegion.Stomach => 3,
            AimRegion.Limb => 4,
            _ => 5,
        };
    }

    private static float Centeredness(in AimPressure aimer)
    {
        float live = aimer.LiveOffsetX;
        if (!float.IsNaN(live) && !float.IsInfinity(live)) return Math.Abs(live);
        float offset = aimer.OffsetX;
        return float.IsNaN(offset) || float.IsInfinity(offset) ? float.MaxValue : Math.Abs(offset);
    }
}
