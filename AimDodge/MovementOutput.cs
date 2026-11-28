using EFT;
using HarmonyLib;

namespace AimDodge;

internal static class MovementOutput
{
    private static readonly AccessTools.FieldRef<MovementContext, float> Tilt =
        AccessTools.FieldRefAccess<MovementContext, float>("_tilt");

    internal static float GetTilt(MovementContext context)
    {
        return context == null ? 0f : Tilt(context);
    }

    internal static void SetTilt(MovementContext context, float tilt)
    {
        context.SetTilt(tilt, false);
    }
}
