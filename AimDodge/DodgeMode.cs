namespace AimDodge;

internal enum DodgeMode
{
    Random,
    Crouch,
    HeadTilt,
}

internal enum DodgeKind
{
    None,
    Crouch,
    QuickCrouch,
    HeadTilt,
    Stand,
    BodyLean,
}

internal enum AimRegion
{
    Unknown,
    Head,
    Chest,
    Stomach,
    Limb,
}

internal readonly struct ManeuverDecision
{
    internal ManeuverDecision(DodgeKind kind, int tiltDirection = 0, int leanDirection = 0)
    {
        Kind = kind;
        TiltDirection = tiltDirection;
        LeanDirection = leanDirection;
    }

    internal DodgeKind Kind { get; }
    internal int TiltDirection { get; }
    internal int LeanDirection { get; }
}

internal readonly struct ManeuverOutput
{
    internal ManeuverOutput(float pose, int headDirection, int leanDirection)
    {
        Pose = pose;
        HeadDirection = headDirection;
        LeanDirection = leanDirection;
    }

    internal float Pose { get; }
    internal int HeadDirection { get; }
    internal int LeanDirection { get; }
}

internal readonly struct ScreenOffset
{
    internal ScreenOffset(float x, float y)
    {
        X = x;
        Y = y;
    }

    internal float X { get; }
    internal float Y { get; }
}

internal readonly struct AimMotion
{
    internal AimMotion(bool hasPrevious, float offsetX, float offsetY, float velocityX, float velocityY)
    {
        HasPrevious = hasPrevious;
        OffsetX = offsetX;
        OffsetY = offsetY;
        VelocityX = velocityX;
        VelocityY = velocityY;
    }

    internal bool HasPrevious { get; }
    internal float OffsetX { get; }
    internal float OffsetY { get; }
    internal float VelocityX { get; }
    internal float VelocityY { get; }
    internal float Speed => (float)System.Math.Sqrt(VelocityX * VelocityX + VelocityY * VelocityY);
}
