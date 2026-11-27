using System;
using System.Collections.Generic;

namespace AimDodge;

internal enum BotCompatibilityFamily
{
    Unknown,
    BlackDiv,
    IsbSpecialForces,
    EventRotator,
    Gus,
    Scourge,
    Btr,
    Boss,
    BossFollower,
    Pmc,
    Scav,
    Other
}

internal struct BotCompatibilityOptions
{
    internal bool BlackDiv;
    internal bool IsbSpecialForces;
    internal bool EventRotator;
    internal bool Gus;
    internal bool Scourge;
    internal bool Btr;
    internal bool Boss;
    internal bool BossFollower;
    internal bool Pmc;
    internal bool Scav;

    internal static BotCompatibilityOptions Defaults() => new()
    {
        BlackDiv = true,
        IsbSpecialForces = true
    };

    internal static BotCompatibilityOptions IntegratedDefaults() => new()
    {
        BlackDiv = true,
        IsbSpecialForces = true,
        EventRotator = true,
        Gus = true,
        Scourge = true
    };

    internal bool IsEnabled(BotCompatibilityFamily family)
    {
        return family switch
        {
            BotCompatibilityFamily.BlackDiv => BlackDiv,
            BotCompatibilityFamily.IsbSpecialForces => IsbSpecialForces,
            BotCompatibilityFamily.EventRotator => EventRotator,
            BotCompatibilityFamily.Gus => Gus,
            BotCompatibilityFamily.Scourge => Scourge,
            BotCompatibilityFamily.Btr => Btr,
            BotCompatibilityFamily.Boss => Boss,
            BotCompatibilityFamily.BossFollower => BossFollower,
            BotCompatibilityFamily.Pmc => Pmc,
            BotCompatibilityFamily.Scav => Scav,
            _ => false
        };
    }
}

internal static class BotCompatibilityPolicy
{
    private static readonly HashSet<int> BlackDivRoles = new()
    {
        848420, 848421, 848422, 848423, 848424, 848426
    };

    private static readonly HashSet<int> IsbRoles = new()
    {
        13701, 13702, 13703, 13704, 13705, 13706, 13707,
        13708, 13709, 13710, 13711, 13712, 13713, 13714, 13715, 13716
    };

    private static readonly HashSet<int> BtrRoles = new()
    {
        46
    };

    private static readonly HashSet<int> BossRoles = new()
    {
        2, 3, 6, 7, 11, 17, 22, 26, 29, 32, 36, 38, 40, 43, 47, 50, 64, 65, 66
    };

    private static readonly HashSet<int> BossFollowerRoles = new()
    {
        4, 5, 8, 12, 13, 14, 15, 16, 23, 27, 28, 30, 33, 41, 42, 44, 45, 67
    };

    private static readonly HashSet<int> PmcRoles = new()
    {
        9, 24, 51, 52
    };

    private static readonly HashSet<int> ScavRoles = new()
    {
        0, 1, 10, 19, 20, 21, 34, 35, 37, 39, 48, 49,
        57, 58, 59, 60, 61, 62, 63
    };

    internal static bool IsCustomRole(int role)
    {
        return BlackDivRoles.Contains(role) || IsbRoles.Contains(role);
    }

    internal static BotCompatibilityFamily Classify(int role, bool isBtr, bool isEventRotator = false)
    {
        if (BlackDivRoles.Contains(role)) return BotCompatibilityFamily.BlackDiv;
        if (IsbRoles.Contains(role)) return BotCompatibilityFamily.IsbSpecialForces;
        if (isEventRotator) return BotCompatibilityFamily.EventRotator;
        if (isBtr && BtrRoles.Contains(role)) return BotCompatibilityFamily.Btr;
        if (BossRoles.Contains(role)) return BotCompatibilityFamily.Boss;
        if (BossFollowerRoles.Contains(role)) return BotCompatibilityFamily.BossFollower;
        if (PmcRoles.Contains(role)) return BotCompatibilityFamily.Pmc;
        if (ScavRoles.Contains(role)) return BotCompatibilityFamily.Scav;
        return BotCompatibilityFamily.Other;
    }

    private static readonly HashSet<string> ScourgeRoleNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "bossScourge", "followerScourge"
    };

    private static readonly HashSet<string> GusRoleNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "gus"
    };

    private static readonly HashSet<string> EventRotatorRoleNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "cleanupcrew", "pillager", "bloodhound", "basmach"
    };

    private static readonly HashSet<int> ScourgeRoles = new() { 13790, 13791 };
    private static readonly HashSet<int> GusRoles = new() { 13795 };
    private static readonly HashSet<int> EventRotatorRoles = new() { 13792, 13793, 13794, 13796 };

    internal static BotCompatibilityFamily ClassifyIntegrated(int role, bool isBtr, string roleName)
    {
        var name = roleName?.Trim();
        if (!string.IsNullOrEmpty(name))
        {
            if (ScourgeRoleNames.Contains(name)) return BotCompatibilityFamily.Scourge;
            if (GusRoleNames.Contains(name)) return BotCompatibilityFamily.Gus;
            if (EventRotatorRoleNames.Contains(name)) return BotCompatibilityFamily.EventRotator;
        }

        if (BlackDivRoles.Contains(role)) return BotCompatibilityFamily.BlackDiv;
        if (IsbRoles.Contains(role)) return BotCompatibilityFamily.IsbSpecialForces;

        bool numericName = string.IsNullOrEmpty(name)
            || int.TryParse(name, out var namedRole) && namedRole == role;
        if (numericName)
        {
            if (ScourgeRoles.Contains(role)) return BotCompatibilityFamily.Scourge;
            if (GusRoles.Contains(role)) return BotCompatibilityFamily.Gus;
            if (EventRotatorRoles.Contains(role)) return BotCompatibilityFamily.EventRotator;
        }

        return Classify(role, isBtr);
    }
}
