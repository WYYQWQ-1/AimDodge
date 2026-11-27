using EFT;

namespace AimDodge;

internal static class BotCompatibility
{
    internal static bool IsCompatible(BotOwner bot)
    {
        if (bot == null) return false;
        // Test mode is the explicit all-BotOwner override; normal runs use the identity policy.
        if (Plugin.Instance.TestMode) return true;
        return Plugin.Instance.CompatibilityOptions.IsEnabled(Classify(bot));
    }

    internal static BotCompatibilityFamily Classify(BotOwner bot)
    {
        if (bot == null) return BotCompatibilityFamily.Unknown;
        int role = GetRole(bot);
#if AIMDODGE_INTEGRATED
        string roleName = bot.Profile?.Info?.Settings?.Role.ToString();
        return BotCompatibilityPolicy.ClassifyIntegrated(role, bot.Mover is BotMoverBTR, roleName);
#else
        if (BotCompatibilityPolicy.IsCustomRole(role))
            return BotCompatibilityPolicy.Classify(role, false);
        return BotCompatibilityPolicy.Classify(role, bot.Mover is BotMoverBTR);
#endif
    }

    private static int GetRole(BotOwner bot)
    {
        try
        {
            var settings = bot.Profile?.Info?.Settings;
            return settings == null ? -1 : (int)settings.Role;
        }
        catch
        {
            return -1;
        }
    }
}
