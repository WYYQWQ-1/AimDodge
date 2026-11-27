using EFT;
using HarmonyLib;

namespace AimDodge;

internal static class PlayerHeadRotationPatch
{
    [HarmonyPrefix]
    [HarmonyPriority(Priority.First)]
    internal static void Prefix(PlayerBones __instance)
    {
        AimDodgeRuntime.BeforeHeadRotation(__instance?.Player);
    }

    [HarmonyPostfix]
    [HarmonyPriority(Priority.Last)]
    internal static void Postfix(PlayerBones __instance)
    {
        AimDodgeRuntime.AfterHeadRotation(__instance?.Player);
    }
}
