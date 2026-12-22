using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using UnityEngine;

namespace AimDodge;

internal readonly struct RemoteIntentResult
{
    internal RemoteIntentResult(bool valid, bool appliedExact, bool hostActive, DodgeKind kind,
        int tiltDirection, int leanDirection, bool contested)
    {
        Valid = valid;
        AppliedExact = appliedExact;
        HostActive = hostActive;
        Kind = kind;
        TiltDirection = tiltDirection;
        LeanDirection = leanDirection;
        Contested = contested;
    }

    internal bool Valid { get; }
    internal bool AppliedExact { get; }
    internal bool HostActive { get; }
    internal DodgeKind Kind { get; }
    internal int TiltDirection { get; }
    internal int LeanDirection { get; }
    internal bool Contested { get; }
}

internal static class AimDodgeRuntime
{
    private const int MaxTrackedChecksPerScan = 4;
    private const float AimerWindow = 0.5f;
    private const float AuthorityHeartbeatInterval = 0.4f;
    private static ConditionalWeakTable<BotOwner, DodgeState> _states;
    private static ConditionalWeakTable<BotOwner, FireReactionState> _fireReactions;
    private static readonly List<FireReactionState> ActiveFireReactions = new();
    private static readonly List<DodgeState> Active = new();
    private static readonly List<DodgeState> PendingRestores = new();
    private static readonly Dictionary<Player, DodgeState> ActiveByPlayer = new();
    private static readonly Dictionary<BotOwner, DodgeState> ActiveByBot = new();
    private static readonly Dictionary<BotOwner, List<AimerEntry>> Aimers = new();
    private static readonly List<BotOwner> AimerPruneBuffer = new();
    private static readonly List<BotOwner> NotifiedKeyBuffer = new();
    private static readonly Dictionary<BotOwner, AuthorityStateKey> NotifiedStates = new();
    private static readonly Dictionary<BotOwner, float> NotifiedAt = new();
    private static readonly AimPressure[] PressureBuffer = new AimPressure[8];
    private static readonly System.Random Random = new();
    private static GameWorld _world;
    private static float _nextScan;
    private static float? _lastScanAt;
    private static readonly ScanCadence ScanTiming = new();
    private static int _trackedCursor;
    private static int _humanCursor;
    private static int _humanTrackedCursor;
    private static float _nextFikaDiag;
    private static float _nextWarning;
    private static bool _initialized;

    private sealed class AimerEntry
    {
        internal Player Observer;
        internal AimObservation Observation;
        internal float At;
        internal float FireAt;
    }

    private readonly struct AuthorityStateKey : IEquatable<AuthorityStateKey>
    {
        internal AuthorityStateKey(DodgeKind kind, int tiltDirection, int leanDirection, bool contested)
        {
            Kind = kind;
            TiltDirection = tiltDirection;
            LeanDirection = leanDirection;
            Contested = contested;
        }

        internal DodgeKind Kind { get; }
        internal int TiltDirection { get; }
        internal int LeanDirection { get; }
        internal bool Contested { get; }

        public bool Equals(AuthorityStateKey other)
        {
            return Kind == other.Kind && TiltDirection == other.TiltDirection
                && LeanDirection == other.LeanDirection && Contested == other.Contested;
        }

        public override bool Equals(object obj) => obj is AuthorityStateKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Kind;
                hash = hash * 397 ^ TiltDirection;
                hash = hash * 397 ^ LeanDirection;
                hash = hash * 397 ^ (Contested ? 1 : 0);
                return hash;
            }
        }
    }

    private sealed class SourceLogState
    {
        internal string Source;
        internal float LastAt;
        internal float FikaLoggedAt;
    }

    private static readonly ConditionalWeakTable<BotOwner, SourceLogState> DebugSourceStates = new();

    internal static void Initialize(Plugin plugin)
    {
        _states = new ConditionalWeakTable<BotOwner, DodgeState>();
        _fireReactions = new ConditionalWeakTable<BotOwner, FireReactionState>();
        ActiveFireReactions.Clear();
        Active.Clear();
        ActiveByPlayer.Clear();
        ActiveByBot.Clear();
        _world = null;
        _nextScan = 0f;
        _lastScanAt = null;
        ScanTiming.Reset(plugin.ScanInterval);
        _trackedCursor = 0;
        _humanCursor = 0;
        _humanTrackedCursor = 0;
        _nextFikaDiag = 0f;
        FikaAdapter.Reset();
        ResetMultiAimTracking();
        _initialized = true;
        Plugin.Log.LogInfo($"[AimDodge] Ready. Mode={plugin.Mode}, duration={plugin.Duration:0.00}s, cooldown={plugin.Cooldown:0.00}s.");
    }

    internal static void ConfigurationChanged()
    {
        FikaAdapter.ResetClientPrediction();
        if (Plugin.Instance != null) ReleaseAll();
    }

    internal static void Tick()
    {
        if (!_initialized || Plugin.Instance == null) return;
        MaintainPendingRestores();
        MaintainFireReactions(Time.time);
        try
        {
            if (!Plugin.Instance.Enabled)
            {
                FikaAdapter.ResetClientPrediction();
                ReleaseAll();
                return;
            }

            bool fikaSession = FikaAdapter.IsFikaSession;
            bool fikaAuthority = fikaSession && FikaAdapter.IsAuthority;
            if (fikaSession && !fikaAuthority)
            {
                DiscardLocalControl();
                _world = null;
                FikaAdapter.ClientCameraTick?.Invoke();
                return;
            }

            var world = Singleton<GameWorld>.Instance;
            var localPlayer = world?.MainPlayer;
            bool headless = fikaAuthority && FikaAdapter.IsHeadless;
            bool canScanLocal = !headless && localPlayer != null
                && localPlayer.ActiveHealthController?.IsAlive == true;
            if (world == null || (!fikaAuthority && !canScanLocal))
            {
                ReleaseAll();
                _world = null;
                FikaAdapter.Reset();
                return;
            }

            if (!ReferenceEquals(_world, world))
            {
                ReleaseAll();
                ActiveByPlayer.Clear();
                ActiveByBot.Clear();
                _states = new ConditionalWeakTable<BotOwner, DodgeState>();
                ResetFireReactions();
                FikaAdapter.Reset();
                ResetMultiAimTracking();
                _world = world;
                _nextScan = 0f;
            }

            float now = Time.time;
            if (now >= _nextScan)
            {
                float scanInterval = _lastScanAt.HasValue ? now - _lastScanAt.Value : Plugin.Instance.ScanInterval;
                ScanTiming.Observe(scanInterval);
                _lastScanAt = now;
                _nextScan = now + Plugin.Instance.ScanInterval;
                BotOwner directTarget = null;
                if (canScanLocal)
                {
                    var camera = AimScanner.GetCamera(localPlayer);
                    var target = AimScanner.FindLocalPlayerTarget(localPlayer, camera);
                    if (target.HasValue)
                    {
                        ObserveOrStart(target.Value, camera, now, false, 0f, "local-aim", localPlayer);
                        directTarget = target.Value.Bot;
                    }
                    RefreshTrackedTargets(localPlayer, camera, directTarget, now);
                }
                if (fikaAuthority) ScanFikaHumans(now);
            }

            MaintainActive(now);
            for (int i = Active.Count - 1; i >= 0; i--)
            {
                var state = Active[i];
                try
                {
                    if (!state.IsActive && state.HasPendingRestore)
                    {
                        if (!state.RetryRestore()) continue;
                        if (state.CanTilt) state.SwitchToHeadTilt();
                        continue;
                    }
                    state.AdvanceTestMode(now);
                    if (!state.UpdateAdaptiveDecision(now))
                    {
                        ReleaseState(state, now);
                        continue;
                    }
                    if (!state.ApplyPose(now)) state.SwitchToHeadTilt();                }
                catch (Exception ex)
                {
                    WarnOnce(ex);
                    ReleaseState(state, now);
                }
            }
            if (fikaAuthority) MaintainAuthorityNotifications(now);
        }
        catch (Exception ex)
        {
            WarnOnce(ex);
        }
    }

    internal static void BeforeHeadRotation(Player player)
    {
        if (!_initialized || Plugin.Instance == null || !Plugin.Instance.Enabled || player == null) return;
        if (!CanDriveBots(out _))
        {
            FikaAdapter.NotifyClientHeadBefore(player);
            return;
        }
        if (!ActiveByPlayer.TryGetValue(player, out var state)) return;
        try { state.BeforeHeadRotation(); }
        catch (Exception ex) { WarnOnce(ex); }
    }

    internal static void AfterHeadRotation(Player player)
    {
        if (!_initialized || Plugin.Instance == null || !Plugin.Instance.Enabled || player == null) return;
        if (!CanDriveBots(out _))
        {
            FikaAdapter.NotifyClientHeadAfter(player);
            return;
        }
        if (!ActiveByPlayer.TryGetValue(player, out var state)) return;
        try
        {
            if (!state.ApplyHeadTilt()) ReleaseState(state, Time.time);
        }
        catch (Exception ex)
        {
            WarnOnce(ex);
            ReleaseState(state, Time.time);
        }
    }

    internal static void Shutdown()
    {
        ReleaseAll();
        ResetFireReactions();
        _initialized = false;
        _world = null;
        FikaAdapter.Reset();
    }

    internal static bool HasPendingRestores => PendingRestores.Count > 0;

    private static bool ObserveOrStart(AimObservation observation, Camera camera, float now,
        bool ignoreReadyAt = false, float firePressureDuration = 0f, string source = null, Player observer = null)
    {
        if (!CanDriveBots(out _)) return false;
        var bot = observation.Bot;
        if (!BotCompatibility.IsCompatible(bot)) return false;
        RecordAimer(bot, observer, observation, now, firePressureDuration > 0f);
        var active = FindActive(bot);
        if (active != null)
        {
            active.Observe(now, observation, camera, GetExpectedObservationGap());
            LogSourceObservation(bot, active.Kind, source, now);
            return true;
        }

        _states.TryGetValue(bot, out var previous);
        if (previous != null && (previous.HasPendingRestore || (!ignoreReadyAt && now < previous.ReadyAt))) return false;

        var kind = Plugin.Instance.TestMode ? DodgeKind.Crouch : ChooseKind(bot);
        int tiltDirection = Random.Next(2) == 0 ? -1 : 1;
        int leanDirection = 0;
        if (!Plugin.Instance.TestMode && Plugin.Instance.AdaptiveEvasion)
        {
            var player = bot.GetPlayer;
            bool canTilt = DodgeState.CanUseHeadTilt(player);
            bool canLean = DodgeState.CanUseBodyLean(player);
            var decision = DodgePolicy.ChooseAdaptive(observation.Region, observation.ViewportOffset.X, 0f,
                false, canTilt, canLean, tiltDirection, observation.LiveAnchorOffset.X);
            kind = decision.Kind;
            tiltDirection = decision.TiltDirection;
            leanDirection = decision.LeanDirection;
        }
        if (kind == DodgeKind.None) return false;
        kind = DodgePolicy.SelectFireStartKind(kind, firePressureDuration);
        if (!Plugin.Instance.TestMode && TryGetMergedDecision(bot, now, out var merged))
        {
            kind = merged.Kind;
            tiltDirection = merged.TiltDirection;
            leanDirection = merged.LeanDirection;
            if (kind == DodgeKind.None) return false;
            if (Plugin.Instance.DebugLog)
                Plugin.Log.LogInfo($"[AimDodge] multi-aim merged bot={bot.ProfileId} aimers={CountFreshAimers(bot, now)} kind={kind} tilt={tiltDirection} lean={leanDirection}.");
        }

        var state = DodgeState.Start(bot, kind, tiltDirection, leanDirection);
        if (state == null) return false;

        state.Observe(now, observation, camera, 0f);
        if (firePressureDuration > 0f)
            state.RefreshFirePressure(now, firePressureDuration);
        Active.Add(state);
        ActiveByPlayer[state.Player] = state;
        ActiveByBot[bot] = state;
        _states.Remove(bot);
        _states.Add(bot, state);
        bool initialApplied = state.ApplyInitialPose(now);
        if (firePressureDuration > 0f && initialApplied)
            initialApplied = state.ApplyImmediateFireReaction(now);
        if (!initialApplied && !state.SwitchToHeadTilt())
        {
            ReleaseState(state, now);
            return false;
        }

        if (Plugin.Instance.DebugLog)
            Plugin.Log.LogInfo($"[AimDodge] {bot.ProfileId} started {state.Kind}; family={BotCompatibility.Classify(bot)}, region={observation.Region}, offset={observation.ViewportOffset.X:0.00},{observation.ViewportOffset.Y:0.00}, tracked={observation.Tracked}, mover={bot.Mover.GetType().Name}, pose={state.Player.PoseLevel:0.00}, target={bot.Mover.TargetPose:0.00}, sprint={state.Player.IsSprintEnabled}, moverSprint={bot.Mover.Sprinting}, sain={state.HasSain}, failure={state.LastPoseFailure ?? "none"}, source={source ?? "unknown"}.");
        RecordDebugSource(bot, source, now);
        NotifyAuthorityState(bot, state, now, 0);
        return true;
    }

    private static void RecordDebugSource(BotOwner bot, string source, float now)
    {
        if (!Plugin.Instance.DebugLog || source == null || bot == null) return;
        if (!DebugSourceStates.TryGetValue(bot, out var value))
        {
            value = new SourceLogState();
            DebugSourceStates.Add(bot, value);
        }
        value.Source = source;
        value.LastAt = now;
        if (source.StartsWith("fika-", StringComparison.Ordinal)) value.FikaLoggedAt = now;
    }

    private static void LogSourceObservation(BotOwner bot, DodgeKind kind, string source, float now)
    {
        if (!Plugin.Instance.DebugLog || source == null || bot == null) return;
        bool isFika = source.StartsWith("fika-", StringComparison.Ordinal);
        DebugSourceStates.TryGetValue(bot, out var value);
        if (isFika)
        {
            if (value != null && now - value.FikaLoggedAt < 1f) return;
        }
        else if (value != null && (string.Equals(value.Source, source, StringComparison.Ordinal) || now - value.LastAt < 1f))
        {
            return;
        }
        RecordDebugSource(bot, source, now);
        Plugin.Log.LogInfo($"[AimDodge] {bot.ProfileId} observed via {source}; active={kind}, t={now:0.000}.");
    }

    private static void ResetMultiAimTracking()
    {
        Aimers.Clear();
        NotifiedStates.Clear();
        NotifiedAt.Clear();
        AimerPruneBuffer.Clear();
        NotifiedKeyBuffer.Clear();
    }

    private static void RecordAimer(BotOwner bot, Player observer, AimObservation observation, float now, bool fire)
    {
        if (bot == null || observer == null) return;
        if (!Aimers.TryGetValue(bot, out var entries))
        {
            entries = new List<AimerEntry>(4);
            Aimers[bot] = entries;
        }
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var entry = entries[i];
            if (entry.Observer == null || now - entry.At > AimerWindow)
            {
                entries.RemoveAt(i);
                continue;
            }
            if (!SameObserver(entry.Observer, observer)) continue;
            entry.Observation = observation;
            entry.At = now;
            if (fire) entry.FireAt = now;
            return;
        }
        entries.Add(new AimerEntry { Observer = observer, Observation = observation, At = now,
            FireAt = fire ? now : -1f });
    }

    private static bool SameObserver(Player left, Player right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return false;
        string leftId = left.ProfileId;
        return !string.IsNullOrEmpty(leftId) && leftId == right.ProfileId;
    }

    private static void PruneAimers(float now)
    {
        if (Aimers.Count == 0) return;
        AimerPruneBuffer.Clear();
        foreach (var pair in Aimers)
        {
            var bot = pair.Key;
            var entries = pair.Value;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                if (entries[i].Observer == null || now - entries[i].At > AimerWindow)
                    entries.RemoveAt(i);
            }
            if (entries.Count == 0 || bot == null || bot.IsDead) AimerPruneBuffer.Add(bot);
        }
        for (int i = 0; i < AimerPruneBuffer.Count; i++) Aimers.Remove(AimerPruneBuffer[i]);
        AimerPruneBuffer.Clear();
    }

    private static int CountFreshAimers(BotOwner bot, float now)
    {
        if (bot == null || !Aimers.TryGetValue(bot, out var entries)) return 0;
        int count = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i].Observer != null && now - entries[i].At <= AimerWindow) count++;
        }
        return count;
    }

    internal static bool IsContested(BotOwner bot, float now)
    {
        return CountFreshAimers(bot, now) >= 2;
    }

    private static bool TryGetMergedDecision(BotOwner bot, float now, out ManeuverDecision decision)
    {
        decision = default;
        if (bot == null || !Aimers.TryGetValue(bot, out var entries)) return false;
        int count = 0;
        for (int i = 0; i < entries.Count && count < PressureBuffer.Length; i++)
        {
            var entry = entries[i];
            if (entry.Observer == null || now - entry.At > AimerWindow) continue;
            bool fire = entry.FireAt >= 0f && now - entry.FireAt <= AimerWindow;
            PressureBuffer[count++] = new AimPressure(entry.Observation.ViewportOffset.X, 0f,
                entry.Observation.LiveAnchorOffset.X, entry.Observation.Region, fire);
        }
        if (count < 2) return false;
        var player = bot.GetPlayer;
        if (player == null) return false;
        bool canTilt = DodgeState.CanUseHeadTilt(player);
        bool canLean = DodgeState.CanUseBodyLean(player);
        bool canPhysical = bot.Mover != null && !(bot.Mover is BotMoverBTR);
        float restorePose = bot.Mover is BotMoverBTR || bot.Mover == null ? player.PoseLevel : bot.Mover.TargetPose;
        float maxPose = player.Physical?.MaxPoseLevel ?? 1f;
        decision = MultiAimPolicy.Choose(PressureBuffer, count, canTilt, canLean, canPhysical,
            Plugin.Instance.EnableQuickCrouch, restorePose, maxPose);
        return decision.Kind != DodgeKind.None;
    }

    private static void NotifyAuthorityState(BotOwner bot, DodgeState state, float now, int seq)
    {
        if (bot == null || state == null) return;
        bool contested = IsContested(bot, now);
        NotifiedStates[bot] = new AuthorityStateKey(state.Kind, state.TiltDirection, state.LeanDirection, contested);
        NotifiedAt[bot] = now;
        FikaAdapter.NotifyAuthorityState(state.Player, state.Kind, state.TiltDirection, state.LeanDirection,
            contested, seq);
    }

    private static void MaintainAuthorityNotifications(float now)
    {
        PruneAimers(now);
        for (int i = 0; i < Active.Count; i++)
        {
            var state = Active[i];
            if (state == null || !state.IsActive) continue;
            var bot = state.Bot;
            if (bot == null) continue;
            var key = new AuthorityStateKey(state.Kind, state.TiltDirection, state.LeanDirection,
                IsContested(bot, now));
            if (NotifiedStates.TryGetValue(bot, out var previous) && previous.Equals(key)
                && now - GetNotifiedAt(bot) < AuthorityHeartbeatInterval) continue;
            NotifiedStates[bot] = key;
            NotifiedAt[bot] = now;
            FikaAdapter.NotifyAuthorityState(state.Player, state.Kind, state.TiltDirection,
                state.LeanDirection, key.Contested, 0);
        }

        foreach (var pair in Aimers)
        {
            var bot = pair.Key;
            if (bot == null || bot.IsDead) continue;
            if (ActiveByBot.TryGetValue(bot, out var active) && active != null && active.IsActive) continue;
            bool contested = IsContested(bot, now);
            var key = new AuthorityStateKey(DodgeKind.None, 0, 0, contested);
            bool hadPrevious = NotifiedStates.TryGetValue(bot, out var previous);
            if (hadPrevious && previous.Equals(key))
            {
                if (!contested || now - GetNotifiedAt(bot) < AuthorityHeartbeatInterval) continue;
            }
            else if (!hadPrevious && !contested) continue;
            NotifiedStates[bot] = key;
            NotifiedAt[bot] = now;
            FikaAdapter.NotifyAuthorityState(bot.GetPlayer, DodgeKind.None, 0, 0, contested, 0);
        }

        NotifiedKeyBuffer.Clear();
        foreach (var pair in NotifiedStates) NotifiedKeyBuffer.Add(pair.Key);
        for (int i = 0; i < NotifiedKeyBuffer.Count; i++)
        {
            var bot = NotifiedKeyBuffer[i];
            if (ActiveByBot.TryGetValue(bot, out var active) && active != null && active.IsActive) continue;
            if (bot != null && Aimers.ContainsKey(bot)) continue;
            if (NotifiedStates.TryGetValue(bot, out var previous)
                && (previous.Kind != DodgeKind.None || previous.Contested))
            {
                FikaAdapter.NotifyAuthorityState(bot?.GetPlayer, DodgeKind.None, 0, 0, false, 0);
            }
            NotifiedStates.Remove(bot);
            NotifiedAt.Remove(bot);
        }
    }

    private static float GetNotifiedAt(BotOwner bot)
    {
        return NotifiedAt.TryGetValue(bot, out var at) ? at : float.NegativeInfinity;
    }

    internal static void OnRemoteViewArrived(Player sender, RemoteAimView view, bool allowColdStart)
    {
        try
        {
            if (!_initialized || Plugin.Instance == null || !Plugin.Instance.Enabled) return;
            if (!CanDriveBots(out bool fikaSession) || !fikaSession) return;
            if (sender == null || sender.IsAI || sender.IsYourPlayer) return;
            var health = sender.HealthController;
            if (health == null || !health.IsAlive) return;
            var aim = AimScanner.FindViewAimTarget(sender, view);
            if (!aim.HasValue) return;
            var bot = aim.Value.Bot;
            if (bot == null || bot.IsDead) return;
            float now = Time.time;
            if (FindActive(bot) != null)
            {
                ObserveOrStart(aim.Value, null, now, false, 0f, "fika-aim-now", sender);
                return;
            }
            if (!allowColdStart || FikaAdapter.ShouldDeferRemoteColdStart(sender))
            {
                RecordAimer(bot, sender, aim.Value, now, false);
                return;
            }
            ObserveOrStart(aim.Value, null, now, false, 0f, "fika-aim-now", sender);
        }
        catch (Exception ex)
        {
            WarnOnce(ex, "Immediate remote aim failed");
        }
    }

    internal static RemoteIntentResult HandleRemoteIntent(Player sender, BotOwner bot, RemoteAimView view,
        DodgeKind kind, int tiltDirection, int leanDirection, float fireSeconds, int seq,
        Vector3 shotPosition, Vector3 shotDirection, bool hasShot)
    {
        try
        {
            if (!_initialized || Plugin.Instance == null || !Plugin.Instance.Enabled) return default;
            if (!CanDriveBots(out bool fikaSession) || !fikaSession) return default;
            if (sender == null || sender.IsAI || sender.IsYourPlayer) return default;
            var senderHealth = sender.HealthController;
            if (senderHealth == null || !senderHealth.IsAlive) return default;
            if (bot == null || bot.IsDead) return default;
            var player = bot.GetPlayer;
            if (player == null || player.ActiveHealthController?.IsAlive != true) return default;
            if (!BotCompatibility.IsCompatible(bot)) return default;

            bool fire = fireSeconds > 0f;
            AimObservation? observation;
            if (fire && hasShot)
            {
                observation = AimScanner.FindViewFireTarget(sender, view, shotPosition, shotDirection);
                if (!observation.HasValue || observation.Value.Bot != bot)
                    observation = AimScanner.FindViewAimTarget(sender, view);
            }
            else
            {
                observation = AimScanner.FindViewAimTarget(sender, view);
            }
            if (!observation.HasValue || observation.Value.Bot != bot) return default;

            float now = Time.time;
            RecordAimer(bot, sender, observation.Value, now, fire);
            bool contested = IsContested(bot, now);
            var active = FindActive(bot);
            int tilt = Math.Max(-1, Math.Min(1, tiltDirection));
            int lean = Math.Max(-1, Math.Min(1, leanDirection));
            if (active != null)
            {
                if (fire)
                {
                    active.Observe(now, observation.Value, null, GetExpectedObservationGap(), false);
                    active.RefreshFirePressure(now, fireSeconds);
                    active.ApplyImmediateFireReaction(now);
                    NotifyAuthorityState(bot, active, now, seq);
                }
                else
                {
                    active.Observe(now, observation.Value, null, GetExpectedObservationGap());
                }
                bool exact = active.Kind == kind && active.TiltDirection == tilt && active.LeanDirection == lean;
                return new RemoteIntentResult(true, exact, true, active.Kind, active.TiltDirection,
                    active.LeanDirection, contested);
            }

            if (kind == DodgeKind.None
                || kind == DodgeKind.HeadTilt && !DodgeState.CanUseHeadTilt(player)
                || kind == DodgeKind.BodyLean && !DodgeState.CanUseBodyLean(player))
                return new RemoteIntentResult(false, false, false, DodgeKind.None, 0, 0, contested);

            var chosen = new ManeuverDecision(kind, tilt, lean);
            bool merged = false;
            if (!Plugin.Instance.TestMode && TryGetMergedDecision(bot, now, out var mergedDecision))
            {
                chosen = mergedDecision;
                merged = true;
                if (Plugin.Instance.DebugLog)
                    Plugin.Log.LogInfo($"[AimDodge] multi-aim merged bot={bot.ProfileId} aimers={CountFreshAimers(bot, now)} intentKind={kind} -> kind={chosen.Kind} tilt={chosen.TiltDirection} lean={chosen.LeanDirection}.");
            }
            var state = StartWithDecision(bot, observation.Value, now, chosen.Kind, chosen.TiltDirection,
                chosen.LeanDirection, fire ? fireSeconds : 0f,
                fire ? "fika-intent-fire" : "fika-intent", sender, seq);
            if (state == null)
            {
                var raced = FindActive(bot);
                if (raced != null)
                {
                    bool exactRaced = raced.Kind == kind && raced.TiltDirection == tilt
                        && raced.LeanDirection == lean;
                    return new RemoteIntentResult(true, exactRaced, true, raced.Kind, raced.TiltDirection,
                        raced.LeanDirection, contested);
                }
                return new RemoteIntentResult(false, false, false, DodgeKind.None, 0, 0, contested);
            }
            contested = IsContested(bot, now);
            bool appliedExact = !merged && state.Kind == kind && state.TiltDirection == tilt
                && state.LeanDirection == lean;
            return new RemoteIntentResult(true, appliedExact, true, state.Kind, state.TiltDirection,
                state.LeanDirection, contested);
        }
        catch (Exception ex)
        {
            WarnOnce(ex, "Remote intent failed");
            return default;
        }
    }

    private static DodgeState StartWithDecision(BotOwner bot, AimObservation observation, float now,
        DodgeKind kind, int tiltDirection, int leanDirection, float firePressureDuration, string source,
        Player observer, int seq)
    {
        if (!CanDriveBots(out _)) return null;
        if (bot == null || observation.Bot != bot || !BotCompatibility.IsCompatible(bot)) return null;
        _states.TryGetValue(bot, out var previous);
        if (previous != null && (previous.HasPendingRestore || now < previous.ReadyAt)) return null;
        var state = DodgeState.Start(bot, kind, tiltDirection, leanDirection);
        if (state == null) return null;

        state.Observe(now, observation, null, 0f);
        if (firePressureDuration > 0f)
            state.RefreshFirePressure(now, firePressureDuration);
        Active.Add(state);
        ActiveByPlayer[state.Player] = state;
        ActiveByBot[bot] = state;
        _states.Remove(bot);
        _states.Add(bot, state);
        bool initialApplied = state.ApplyInitialPose(now);
        if (firePressureDuration > 0f && initialApplied)
            initialApplied = state.ApplyImmediateFireReaction(now);
        if (!initialApplied && !state.SwitchToHeadTilt())
        {
            ReleaseState(state, now);
            return null;
        }
        if (Plugin.Instance.DebugLog)
            Plugin.Log.LogInfo($"[AimDodge] {bot.ProfileId} started {state.Kind}; family={BotCompatibility.Classify(bot)}, region={observation.Region}, offset={observation.ViewportOffset.X:0.00},{observation.ViewportOffset.Y:0.00}, tracked={observation.Tracked}, mover={bot.Mover.GetType().Name}, pose={state.Player.PoseLevel:0.00}, target={bot.Mover.TargetPose:0.00}, sprint={state.Player.IsSprintEnabled}, moverSprint={bot.Mover.Sprinting}, sain={state.HasSain}, failure={state.LastPoseFailure ?? "none"}, source={source ?? "unknown"}.");
        RecordDebugSource(bot, source, now);
        NotifyAuthorityState(bot, state, now, seq);
        return state;
    }

    private static float GetObservationPeriod()
    {
        return DodgePolicy.CalculateObservationPeriod(ScanTiming.RecentMaximum, Active.Count, MaxTrackedChecksPerScan);
    }

    private static float GetExpectedObservationGap()
    {
        return DodgePolicy.CalculateObservationGap(GetObservationPeriod());
    }

    private static void RefreshTrackedTargets(Player localPlayer, Camera camera, BotOwner directTarget, float now)
    {
        int count = Active.Count;
        if (count == 0 || camera == null) return;
        int checks = Math.Min(count, MaxTrackedChecksPerScan);
        if (_trackedCursor >= count) _trackedCursor = 0;
        for (int i = 0; i < checks; i++)
        {
            int index = (_trackedCursor + i) % count;
            var state = Active[index];
            if (ReferenceEquals(state.Bot, directTarget)) continue;
            var candidate = AimScanner.FindTrackedTarget(state.Bot, localPlayer, camera);
            if (candidate.HasValue) ObserveOrStart(candidate.Value, camera, now, false, 0f, "local-tracked", localPlayer);
        }
        _trackedCursor = (_trackedCursor + checks) % count;
    }

    private static void RefreshTrackedTargetsForView(Player human, RemoteAimView view, BotOwner directTarget, float now)
    {
        int count = Active.Count;
        if (count == 0) return;
        int checks = Math.Min(count, MaxTrackedChecksPerScan);
        if (_humanTrackedCursor >= count) _humanTrackedCursor = 0;
        for (int i = 0; i < checks; i++)
        {
            int index = (_humanTrackedCursor + i) % count;
            var state = Active[index];
            if (ReferenceEquals(state.Bot, directTarget)) continue;
            var candidate = AimScanner.FindViewTrackedTarget(state.Bot, human, view);
            if (candidate.HasValue) ObserveOrStart(candidate.Value, null, now, false, 0f, "fika-tracked", human);
        }
        _humanTrackedCursor = (_humanTrackedCursor + checks) % count;
    }

    private static void ScanFikaHumans(float now)
    {
        var humans = FikaAdapter.GetHumanPlayers();
        bool diag = Plugin.Instance.DebugLog && now >= _nextFikaDiag;
        if (diag) _nextFikaDiag = now + 2f;
        if (humans == null)
        {
            if (diag) Plugin.Log.LogInfo($"[AimDodge] fika-scan humans=0 scanned=0 eligible=0 rays=0 views=0 targets=0 (unavailable); t={now:0.000}.");
            return;
        }
        FikaAdapter.PruneAimSamples(humans, now);
        if (humans.Count == 0)
        {
            if (diag) Plugin.Log.LogInfo($"[AimDodge] fika-scan humans=0 scanned=0 eligible=0 rays=0 views=0 targets=0; t={now:0.000}.");
            return;
        }
        int checks = Math.Min(humans.Count, MaxTrackedChecksPerScan);
        if (_humanCursor >= humans.Count) _humanCursor = 0;
        int eligibleCount = 0;
        int rayCount = 0;
        int viewCount = 0;
        int targetCount = 0;
        for (int i = 0; i < checks; i++)
        {
            int index = (_humanCursor + i) % humans.Count;
            if (humans[index] is not Player player || player.IsAI || player.IsYourPlayer) continue;
            var health = player.HealthController;
            if (health == null || !health.IsAlive) continue;
            eligibleCount++;
            if (FikaAdapter.TryGetRemoteView(player, out var view))
            {
                viewCount++;
                var viewAim = AimScanner.FindViewAimTarget(player, view);
                BotOwner directTarget = null;
                if (viewAim.HasValue)
                {
                    targetCount++;
                    directTarget = viewAim.Value.Bot;
                    if (FindActive(directTarget) == null && FikaAdapter.ShouldDeferRemoteColdStart(player))
                        RecordAimer(directTarget, player, viewAim.Value, now, false);
                    else
                        ObserveOrStart(viewAim.Value, null, now, false, 0f, "fika-aim", player);
                }
                RefreshTrackedTargetsForView(player, view, directTarget, now);
            }
            else if (FikaAdapter.TryGetAimRay(player, out var origin, out var rotation, out var yawSpeed))
            {
                rayCount++;
                var target = AimScanner.FindHumanAimTarget(player, origin, rotation, yawSpeed);
                if (target.HasValue)
                {
                    targetCount++;
                    ObserveOrStart(target.Value, null, now, false, 0f, "fika-aim", player);
                }
            }
        }
        _humanCursor = (_humanCursor + checks) % humans.Count;
        if (diag)
            Plugin.Log.LogInfo($"[AimDodge] fika-scan humans={humans.Count} scanned={checks} eligible={eligibleCount} rays={rayCount} views={viewCount} targets={targetCount}; t={now:0.000}.");
    }

    private static DodgeKind ChooseKind(BotOwner bot)
    {
        var player = bot?.GetPlayer;
        bool canTilt = DodgeState.CanUseHeadTilt(player);
        return DodgePolicy.Choose(Plugin.Instance.Mode, Random.Next(100), canTilt,
            Plugin.Instance.FallbackToCrouch, Plugin.Instance.CrouchChance);
    }

    private static bool CanDriveBots(out bool fikaSession)
    {
        fikaSession = FikaAdapter.IsFikaSession;
        return !fikaSession || FikaAdapter.IsAuthority;
    }

    internal static void OnLocalPlayerShot(Player localPlayer, Ammo ammo,
        Vector3 shotPosition, Vector3 shotDirection)
    {
        OnPlayerShot(localPlayer, ammo, shotPosition, shotDirection, false);
    }

    internal static void OnRemotePlayerShot(Player remotePlayer, Ammo ammo,
        Vector3 shotPosition, Vector3 shotDirection)
    {
        OnPlayerShot(remotePlayer, ammo, shotPosition, shotDirection, true);
    }

    private static void OnPlayerShot(Player shooter, Ammo ammo,
        Vector3 shotPosition, Vector3 shotDirection, bool remote)
    {
        FireReactionState reaction = null;
        FireReactionTiming previousTiming = default;
        BotOwner reactionBot = null;
        DodgeState transactionState = null;
        FireReactionRollback rollback = null;
        bool createdReaction = false;
        bool timingCommitted = false;
        float now = 0f;
        try
        {
            if (!_initialized || Plugin.Instance == null || !Plugin.Instance.Enabled
                || !Plugin.Instance.FireDodgeAvailable || !Plugin.Instance.EnableFireDodgeBoost
                || shooter == null || shooter.IsAI) return;
            var shooterHealth = shooter.HealthController;
            if (shooterHealth == null || !shooterHealth.IsAlive
                || ammo == null || ammo.InitialSpeed <= 0f
                || !IsFinite(shotPosition) || !IsFinite(shotDirection)
                || shotDirection.sqrMagnitude <= 0.000001f) return;
            if (!CanDriveBots(out bool fikaSession)) return;
            if (remote)
            {
                if (!fikaSession || shooter.IsYourPlayer) return;
            }
            else
            {
                if (!shooter.IsYourPlayer || (fikaSession && FikaAdapter.IsHeadless)) return;
            }
            Camera camera = null;
            AimObservation? observation;
            if (remote)
            {
                observation = FikaAdapter.TryGetRemoteView(shooter, out var view)
                    ? AimScanner.FindViewFireTarget(shooter, view, shotPosition, shotDirection)
                    : AimScanner.FindHumanFireTarget(shooter, shotPosition, shotDirection);
            }
            else
            {
                camera = AimScanner.GetCamera(shooter);
                observation = AimScanner.FindFireTarget(shooter, camera, shotPosition, shotDirection);
            }
            if (!observation.HasValue) return;
            var target = observation.Value;
            var bot = target.Bot;
            if (bot == null || bot.IsDead || bot.GetPlayer?.ActiveHealthController?.IsAlive != true) return;
            if (!BotCompatibility.IsCompatible(bot)) return;
            if (remote && FikaAdapter.ShouldDeferRemoteColdStart(shooter) && FindActive(bot) == null) return;
            RecordAimer(bot, shooter, target, Time.time, true);
            if (!_fireReactions.TryGetValue(bot, out reaction))
            {
                reaction = new FireReactionState(bot);
                _fireReactions.Add(bot, reaction);
                createdReaction = true;
            }

            now = Time.time;
            reactionBot = bot;
            previousTiming = reaction.Timing;
            rollback = new FireReactionRollback(previousTiming, createdReaction,
                ActiveFireReactions.Contains(reaction));
            bool refreshed = reaction.IsActive;
            if (!reaction.TryRefresh(now, Plugin.Instance.FireDodgeDuration,
                Plugin.Instance.FireDodgeCooldown)) return;
            var state = FindActive(bot);
            transactionState = state;
            bool applied;
            string fireSource = remote ? "fika-fire" : "local-fire";
            if (state != null)
            {
                state.Observe(now, target, camera, GetExpectedObservationGap(), false);
                state.RefreshFirePressure(now, Plugin.Instance.FireDodgeDuration);
                applied = state.ApplyImmediateFireReaction(now);
            }
            else
            {
                applied = ObserveOrStart(target, camera, now, true, Plugin.Instance.FireDodgeDuration, fireSource, shooter);
                state = FindActive(bot);
                transactionState = state;
            }
            if (!applied)
            {
                rollback.Rollback(reaction.RestoreTiming, () => ActiveFireReactions.Remove(reaction),
                    () => _fireReactions.Remove(bot), () =>
                    {
                        if (state == null) return;
                        ReleaseState(state, now);
                        transactionState = null;
                    });
                state = null;
            }
            if (state != null && !ActiveFireReactions.Contains(reaction)) ActiveFireReactions.Add(reaction);
            rollback.Commit();
            timingCommitted = true;

            if (Plugin.Instance.DebugLog)
                Plugin.Log.LogInfo($"[AimDodge] {bot.ProfileId} fire pressure {(refreshed ? "refreshed" : "started")}; region={target.Region}, duration={Plugin.Instance.FireDodgeDuration:0.00}s, speed={Plugin.Instance.FireDodgeSpeed:0.00}, cooldown={Plugin.Instance.FireDodgeCooldown:0.00}s, active={state != null}, t={now:0.000}, source={fireSource}.");
            if (state != null) RecordDebugSource(bot, fireSource, now);
        }
        catch (Exception ex)
        {
            if (!timingCommitted && rollback != null)
            {
                try
                {
                    if (transactionState == null && reactionBot != null)
                        transactionState = FindActive(reactionBot);
                    rollback.Rollback(reaction.RestoreTiming, () => ActiveFireReactions.Remove(reaction),
                        () => _fireReactions.Remove(reactionBot), () =>
                        {
                            if (transactionState != null) ReleaseState(transactionState, now);
                        });
                }
                catch { }
            }
            WarnOnce(ex, "Fire trigger failed");
        }
    }

    private static bool IsFinite(Vector3 value)
    {
        return !float.IsNaN(value.x) && !float.IsNaN(value.y) && !float.IsNaN(value.z)
            && !float.IsInfinity(value.x) && !float.IsInfinity(value.y) && !float.IsInfinity(value.z);
    }

    internal static float GetPoseAnimationMultiplier(Player player)
    {
        return GetAnimationMultiplier(player, state => state.ControlsPhysicalPose);
    }

    internal static float GetLeanAnimationMultiplier(Player player)
    {
        return GetAnimationMultiplier(player, state => state.ControlsLeanOutput);
    }

    internal static float GetHeadAnimationMultiplier(Player player)
    {
        return GetAnimationMultiplier(player, state => state.ControlsHeadOutput);
    }

    private static float GetAnimationMultiplier(Player player, System.Func<DodgeState, bool> controlsOutput)
    {
        if (!_initialized || !Plugin.Instance.Enabled || !Plugin.Instance.EnableFireDodgeBoost
            || !CanDriveBots(out _)
            || player?.AIData?.BotOwner == null || !_fireReactions.TryGetValue(player.AIData.BotOwner, out var reaction)
            || !_states.TryGetValue(player.AIData.BotOwner, out var state) || !state.IsActive
            || !controlsOutput(state)) return 1f;
        return reaction.SpeedMultiplier(Time.time, Plugin.Instance.FireDodgeSpeed);
    }

    private static void MaintainFireReactions(float now)
    {
        for (int i = ActiveFireReactions.Count - 1; i >= 0; i--)
        {
            var reaction = ActiveFireReactions[i];
            if (reaction.Bot == null || reaction.Bot.IsDead)
            {
                _fireReactions.Remove(reaction.Bot);
                ActiveFireReactions.RemoveAt(i);
                continue;
            }
            reaction.Expire(now);
            if (!reaction.IsActive) ActiveFireReactions.RemoveAt(i);
        }
    }

    private static void StopFireReactions()
    {
        for (int i = 0; i < ActiveFireReactions.Count; i++)
            ActiveFireReactions[i].Stop();
        ActiveFireReactions.Clear();
    }

    private static void ResetFireReactions()
    {
        StopFireReactions();
        _fireReactions = new ConditionalWeakTable<BotOwner, FireReactionState>();
    }

    internal static void EnforceActivePhysicalPose(Player player)
    {
        if (!_initialized || !CanDriveBots(out _) || player?.AIData?.BotOwner == null) return;
        var bot = player.AIData.BotOwner;
        if (_states?.TryGetValue(bot, out var state) != true || !state.IsActive) return;
        try { state.EnforcePhysicalPose(); }
        catch (Exception ex) { WarnOnce(ex); }
    }

    internal static void SmoothExternalTilt(Player player, ref float tilt, ref bool force)
    {
        if (!CanDriveBots(out _) || player?.AIData?.BotOwner == null) return;
        var bot = player.AIData.BotOwner;
        if (_states?.TryGetValue(bot, out var state) == true)
            state.NoteExternalTilt(ref tilt, ref force);
    }

    internal static void SmoothExternalPhysicalPose(Player player, ref bool force)
    {
        if (!force || !CanDriveBots(out _) || player?.AIData?.BotOwner == null) return;
        var bot = player.AIData.BotOwner;
        if (_states?.TryGetValue(bot, out var state) == true)
            state.SmoothExternalPose(ref force);
    }

    internal static void NoteExternalBotSprint(BotOwner bot)
    {
        if (CanDriveBots(out _) && bot != null && _states?.TryGetValue(bot, out var state) == true)
            state.NoteExternalBotSprint();
    }

    internal static void NoteExternalVanillaPose(BotOwner bot, float pose, bool sainEcho)
    {
        if (CanDriveBots(out _) && bot != null && _states?.TryGetValue(bot, out var state) == true)
            state.NoteExternalVanillaPose(pose, sainEcho);
    }

    internal static void NoteExternalSainPose(BotOwner bot, float pose)
    {
        if (CanDriveBots(out _) && bot != null && _states?.TryGetValue(bot, out var state) == true)
            state.NoteExternalSainPose(pose);
    }

    internal static void SuppressExternalMoverSprint(Player player, ref bool enable)
    {
        if (!CanDriveBots(out _)) return;
        var bot = player?.AIData?.BotOwner;
        if (CanDriveBots(out _) && bot != null && _states?.TryGetValue(bot, out var state) == true)
            state.SuppressExternalMoverSprint(ref enable);
    }

    internal static void SuppressExternalPhysicalSprint(Player player, ref bool enable, bool preserveIntent = false)
    {
        if (!CanDriveBots(out _)) return;
        var bot = player?.AIData?.BotOwner;
        if (CanDriveBots(out _) && bot != null && _states?.TryGetValue(bot, out var state) == true)
            state.SuppressExternalPhysicalSprint(ref enable, preserveIntent);
    }

    private static DodgeState FindActive(BotOwner bot)
    {
        return ActiveByBot.TryGetValue(bot, out var state) ? state : null;
    }

    private static void MaintainActive(float now)
    {
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            var state = Active[i];
            try
            {
                if (!state.IsValid() || !BotCompatibility.IsCompatible(state.Bot)
                    || state.Expired(now, GetObservationPeriod())
                    || (state.HeadOutputRequired && !state.CanTilt))
                    ReleaseState(state, now);
            }
            catch (Exception ex)
            {
                WarnOnce(ex);
                ReleaseState(state, now);
            }
        }
    }

    private static void ReleaseState(DodgeState state, float now)
    {
        int index = Active.IndexOf(state);
        if (index < 0) return;
        Active.RemoveAt(index);
        ActiveByPlayer.Remove(state.Player);
        ActiveByBot.Remove(state.Bot);
        var kind = state.Kind;
        try { state.Release(); }
        catch (Exception ex)
        {
            if (Plugin.Instance.DebugLog) Plugin.Log.LogWarning($"[AimDodge] restore failed for {state.ProfileId}: {ex}");
        }
        state.MarkReleased(now);
        try
        {
            if (state.HasPendingRestore) PendingRestores.Add(state);
        }
        catch { }
        if (Plugin.Instance.DebugLog)
            Plugin.Log.LogInfo($"[AimDodge] {state.ProfileId} released {kind}.");
    }

    private static void ReleaseAll()
    {
        if (!CanDriveBots(out _))
        {
            DiscardLocalControl();
            return;
        }
        StopFireReactions();
        _lastScanAt = null;
        ScanTiming.Reset(Plugin.Instance?.ScanInterval ?? 0.1f);
        for (int i = Active.Count - 1; i >= 0; i--)
            ReleaseState(Active[i], Time.time);
        MaintainPendingRestores();
    }

    private static void DiscardLocalControl()
    {
        Active.Clear();
        PendingRestores.Clear();
        ActiveByPlayer.Clear();
        ActiveByBot.Clear();
        StopFireReactions();
        _fireReactions = new ConditionalWeakTable<BotOwner, FireReactionState>();
        _states = new ConditionalWeakTable<BotOwner, DodgeState>();
        _lastScanAt = null;
        FikaAdapter.Reset();
        ResetMultiAimTracking();
    }

    internal static bool MaintainPendingRestores()
    {
        if (!CanDriveBots(out _)) return false;
        for (int i = PendingRestores.Count - 1; i >= 0; i--)
        {
            var state = PendingRestores[i];
            try
            {
                if (!state.CanRetryRestore)
                {
                    if (!state.IsDestroyed && state.HasPendingHeadRestore) state.RetryHeadRestore();
                    if (DodgePolicy.CanReleasePendingRestoreSlot(state.IsDestroyed, state.HasPendingRestore))
                        PendingRestores.RemoveAt(i);
                }
                else if (state.RetryRestore())
                {
                    PendingRestores.RemoveAt(i);
                }
            }
            catch (Exception ex)
            {
                WarnOnce(ex, $"restore retry failed for {state.ProfileId}");
                bool retryable;
                try { retryable = (state.CanRetryRestore || state.HasPendingHeadRestore) && state.HasPendingRestore; }
                catch { retryable = false; }
                if (!retryable) PendingRestores.RemoveAt(i);
            }
        }
        return PendingRestores.Count == 0;
    }

    private static void WarnOnce(Exception ex, string context = "Tick failed")
    {
        float now = Time.realtimeSinceStartup;
        if (now < _nextWarning) return;
        _nextWarning = now + 5f;
        string details = Plugin.Instance?.DebugLog == true ? ex.ToString() : $"{ex.GetType().Name}: {ex.Message}";
        try { Plugin.Log?.LogWarning($"[AimDodge] {context}: {details}"); } catch { }
    }
}
