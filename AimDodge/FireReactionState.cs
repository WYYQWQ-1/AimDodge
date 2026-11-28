using EFT;

namespace AimDodge;

internal sealed class FireReactionState
{
    internal FireReactionState(BotOwner bot)
    {
        Bot = bot;
    }

    internal BotOwner Bot { get; }
    internal FireReactionTiming Timing { get; private set; }

    internal bool TryRefresh(float now, float duration, float cooldown)
    {
        var timing = Timing;
        if (!timing.TryRefresh(now, duration, cooldown)) return false;
        Timing = timing;
        return true;
    }

    internal bool Expire(float now)
    {
        var timing = Timing;
        if (!timing.Expire(now)) return false;
        Timing = timing;
        return true;
    }

    internal bool Stop()
    {
        var timing = Timing;
        if (!timing.Stop()) return false;
        Timing = timing;
        return true;
    }

    internal void RestoreTiming(FireReactionTiming timing)
    {
        Timing = timing;
    }

    internal bool IsActive => Timing.IsActive;
    internal float SpeedMultiplier(float now, float boostedSpeed) => Timing.SpeedMultiplier(now, boostedSpeed);
}
