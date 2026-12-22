using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using EFT;
using HarmonyLib;

#if AIMDODGE_STANDALONE
[assembly: AssemblyCompany("Kirisame dish")]
[assembly: AssemblyProduct("AI Aim Dodge")]
[assembly: AssemblyDescription("AI Aim Dodge - Author: Kirisame dish")]
#endif

namespace AimDodge;

#if AIMDODGE_STANDALONE
[BepInPlugin("com.kirisame.aimdodge", "AI Aim Dodge", "1.0.3")]
[BepInDependency("com.fika.core", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BaseUnityPlugin
#else
public sealed class Plugin
#endif
{
    internal const string Section = "AI Aim Dodge";
#if AIMDODGE_INTEGRATED
    private const float DefaultCooldown = 0.5f;
    private const bool DefaultDebugLog = true;
    private const float DefaultFireDodgeSpeed = 2f;
    private const bool DefaultEventRotator = true;
    private const bool DefaultGus = true;
    private const bool DefaultScourge = true;
#else
    private const float DefaultCooldown = 2.5f;
#if AIMDODGE_DIAGNOSTIC
    private const bool DefaultDebugLog = true;
#else
    private const bool DefaultDebugLog = false;
#endif
    private const float DefaultFireDodgeSpeed = 1.5f;
    private const bool DefaultEventRotator = false;
    private const bool DefaultGus = false;
    private const bool DefaultScourge = false;
#endif
    internal static ManualLogSource Log;
    internal static Plugin Instance { get; private set; }

    private ConfigEntry<bool> _enabled;
    private ConfigEntry<float> _scanInterval;
    private ConfigEntry<float> _maxDistance;
    private ConfigEntry<float> _duration;
    private ConfigEntry<float> _cooldown;
    private ConfigEntry<string> _mode;
    private ConfigEntry<int> _crouchChance;
    private ConfigEntry<float> _headTurnAngle;
    private ConfigEntry<float> _headTiltAngle;
    private ConfigEntry<bool> _fallbackToCrouch;
    private ConfigEntry<bool> _debugLog;
    private ConfigEntry<bool> _testMode;
    private ConfigEntry<float> _testSwitchInterval;
    private ConfigEntry<float> _testCooldown;
    private ConfigEntry<float> _testAimLossHold;
    private ConfigEntry<bool> _adaptiveEvasion;
    private ConfigEntry<float> _decisionInterval;
    private ConfigEntry<float> _maneuverHold;
    private ConfigEntry<float> _headCorrectionInterval;
    private ConfigEntry<float> _bodyLeanAngle;
    private ConfigEntry<float> _fastAimThreshold;
    private ConfigEntry<bool> _enableBodyLean;
    private ConfigEntry<bool> _enableQuickCrouch;
    private ConfigEntry<float> _quickCrouchDuration;
    private ConfigEntry<float> _quickCrouchCooldown;
    private ConfigEntry<bool> _enableFireDodgeBoost;
    private ConfigEntry<float> _fireDodgeDuration;
    private ConfigEntry<float> _fireDodgeCooldown;
    private ConfigEntry<float> _fireDodgeSpeed;
    private ConfigEntry<bool> _compatibilityBlackDiv;
    private ConfigEntry<bool> _compatibilityIsb;
    private ConfigEntry<bool> _compatibilityEventRotator;
    private ConfigEntry<bool> _compatibilityGus;
    private ConfigEntry<bool> _compatibilityScourge;
    private ConfigEntry<bool> _compatibilityPmc;
    private ConfigEntry<bool> _compatibilityScav;
    private ConfigEntry<bool> _compatibilityBoss;
    private ConfigEntry<bool> _compatibilityBossFollower;
    private ConfigEntry<bool> _compatibilityBtr;
    private ConfigEntry<bool> _fikaClientPrediction;
    private Harmony _harmony;
    private Harmony _headHarmony;
    private bool _movementPatchAvailable = true;
    private bool _tiltPatchAvailable = true;
    private bool _headPatchAvailable;
    private bool _fireDodgePatchAvailable;
    private bool _initialized;

#if AIMDODGE_STANDALONE
    private void Awake()
    {
        if (AimDodgeRestoreHost.IsActive || (Instance != null && !ReferenceEquals(Instance, this)))
        {
            Logger.LogWarning("[AimDodge] Startup deferred until the previous instance is destroyed and restored.");
            AimDodgeRestoreHost.Defer(this);
            return;
        }

        Initialize(Config, Logger);
    }

    internal void StartWhenRestored()
    {
        if (_initialized) return;
        if (AimDodgeRestoreHost.IsActive)
        {
            AimDodgeRestoreHost.Defer(this);
            return;
        }
        if (Instance != null && !ReferenceEquals(Instance, this))
        {
            Logger.LogWarning("[AimDodge] Discarding a duplicate deferred plugin instance.");
            Destroy(this);
            return;
        }
        Initialize(Config, Logger);
    }
#endif

    internal bool Initialize(ConfigFile config, ManualLogSource logger)
    {
        if (_initialized) return true;
        if (AimDodgeRestoreHost.IsActive || (Instance != null && !ReferenceEquals(Instance, this)))
        {
            (logger ?? Log)?.LogWarning("[AimDodge] Startup deferred until the previous instance is destroyed and restored.");
            return false;
        }

        _initialized = true;
        Instance = this;
        Log = logger;
        _enabled = config.Bind(Section, "Enabled", true,
            new ConfigDescription("Enable the independent aim-dodge behavior. Disabling it restores every active pose immediately."));
        _scanInterval = config.Bind(Section, "Scan interval (seconds)", 0.033f,
            new ConfigDescription("Crosshair raycast frequency.", new AcceptableValueRange<float>(0.016f, 0.1f)));
        _maxDistance = config.Bind(Section, "Maximum aim distance (meters)", 150f,
            new ConfigDescription("Maximum distance for aim detection.", new AcceptableValueRange<float>(10f, 300f)));
        _duration = config.Bind(Section, "Dodge duration (seconds)", 0.8f,
            new ConfigDescription("Minimum time to hold the dodge after aim is lost.", new AcceptableValueRange<float>(0.2f, 3f)));
        _cooldown = config.Bind(Section, "Per-bot cooldown (seconds)", DefaultCooldown,
            new ConfigDescription("Delay before the same bot can dodge again.", new AcceptableValueRange<float>(0.5f, 10f)));
        _mode = config.Bind(Section, "Dodge mode", "Random",
            new ConfigDescription("Random chooses crouch or head tilt per activation.",
                new AcceptableValueList<string>("Random", "Crouch", "HeadTilt")));
        _crouchChance = config.Bind(Section, "Random mode crouch chance (percent)", 50,
            new ConfigDescription("Crouch probability when mode is Random.", new AcceptableValueRange<int>(0, 100)));
        _headTurnAngle = config.Bind(Section, "Head turn angle (degrees)", 14f,
            new ConfigDescription("Horizontal neck and head yaw used to move the head away from the crosshair.", new AcceptableValueRange<float>(0f, 25f)));
        _headTiltAngle = config.Bind(Section, "Head tilt angle (degrees)", 18f,
            new ConfigDescription("Neck rotation around its local Z axis.", new AcceptableValueRange<float>(5f, 30f)));
        _fallbackToCrouch = config.Bind(Section, "Fallback to crouch when head bones are unavailable", true);
        _debugLog = config.Bind(Section, "Debug log", DefaultDebugLog);
        _testMode = config.Bind(Section, "Test mode (all bots)", false,
            new ConfigDescription("Aggressive test behavior for every BotOwner: cycle crouch, head tilt, body lean and stand while aimed."));
        _testSwitchInterval = config.Bind(Section, "Test action switch interval (seconds)", 0.12f,
            new ConfigDescription("Delay between test-mode actions.", new AcceptableValueRange<float>(0.05f, 0.5f)));
        _testCooldown = config.Bind(Section, "Test reacquire cooldown (seconds)", 0.05f,
            new ConfigDescription("Delay before the same bot can be tested again.", new AcceptableValueRange<float>(0f, 1f)));
        _testAimLossHold = config.Bind(Section, "Test aim-loss hold (seconds)", 0.1f,
            new ConfigDescription("Time to keep the last test action after aim is lost.", new AcceptableValueRange<float>(0.05f, 0.5f)));
        _adaptiveEvasion = config.Bind(Section, "Adaptive evasion", true,
            new ConfigDescription("Choose head tilt, body lean, crouch or stand from hit region and crosshair motion."));
        _decisionInterval = config.Bind(Section, "Adaptive decision interval (seconds)", 0.08f,
            new ConfigDescription("Minimum time between adaptive maneuver evaluations.", new AcceptableValueRange<float>(0.05f, 0.3f)));
        _maneuverHold = config.Bind(Section, "Adaptive maneuver hold (seconds)", 0.32f,
            new ConfigDescription("Minimum time to hold a physical maneuver before changing posture; independent of head correction timing.", new AcceptableValueRange<float>(0.1f, 1f)));
        _headCorrectionInterval = config.Bind(Section, "Head correction interval (seconds)", 0.18f,
            new ConfigDescription("Minimum time between head or body-lean direction corrections without changing the physical maneuver.", new AcceptableValueRange<float>(0.1f, 1f)));
        _bodyLeanAngle = config.Bind(Section, "Body lean angle (degrees)", 5f,
            new ConfigDescription("Side-body tilt written through the shared movement output layer.", new AcceptableValueRange<float>(1f, 5f)));
        _fastAimThreshold = config.Bind(Section, "Fast crosshair threshold", 0.65f,
            new ConfigDescription("Crosshair speed in half-screen widths per second that triggers a stronger combined maneuver.", new AcceptableValueRange<float>(0.2f, 4f)));
        _enableBodyLean = config.Bind(Section, "Enable body lean", true,
            new ConfigDescription("Allow side-body tilt on vanilla, BTR and SAIN bots."));
        _enableQuickCrouch = config.Bind(Section, "Enable quick crouch", true,
            new ConfigDescription("Allow a brief full-crouch dip followed by an immediate stand when the local player fires at this bot."));
        _quickCrouchDuration = config.Bind(Section, "Quick crouch duration (seconds)", 0.18f,
            new ConfigDescription("Maximum time to hold the full-crouch dip before immediately standing back up.", new AcceptableValueRange<float>(0.08f, 0.35f)));
        _quickCrouchCooldown = config.Bind(Section, "Quick crouch cooldown (seconds)", 0.45f,
            new ConfigDescription("Minimum delay between quick-crouch pulses.", new AcceptableValueRange<float>(0.3f, 3f)));
        _enableFireDodgeBoost = config.Bind(Section, "Enable fire dodge boost", true,
            new ConfigDescription("Start adaptive evasion and accelerate its transitions when the local player fires at a bot, without requiring a hit."));
        _fireDodgeDuration = config.Bind(Section, "Fire dodge duration (seconds)", 1f,
            new ConfigDescription("How long each shot keeps fire pressure active. Continuous firing refreshes this window.", new AcceptableValueRange<float>(0.2f, 5f)));
        _fireDodgeCooldown = config.Bind(Section, "Fire dodge cooldown (seconds)", 30f,
            new ConfigDescription("Minimum delay after the fire window ends before the same bot can react again.", new AcceptableValueRange<float>(5f, 120f)));
        _fireDodgeSpeed = config.Bind(Section, "Fire dodge speed multiplier", DefaultFireDodgeSpeed,
            new ConfigDescription("Speed multiplier applied only to active AimDodge head, lean and posture transitions.", new AcceptableValueRange<float>(1.05f, 2f)));
        _compatibilityBlackDiv = config.Bind(Section, "Compatibility - BlackDiv", true,
            new ConfigDescription("Allow AimDodge to take over BlackDiv bots, including the Wedge boss."));
        _compatibilityIsb = config.Bind(Section, "Compatibility - ISB Special Forces", true,
            new ConfigDescription("Allow AimDodge to take over ISB Special Forces bots, including bosses and followers."));
        _compatibilityEventRotator = config.Bind(Section, "Compatibility - EventRotator custom AI", DefaultEventRotator,
            new ConfigDescription("Allow AimDodge to take over custom AI roles registered by EventRotator."));
        _compatibilityGus = config.Bind(Section, "Compatibility - GUS", DefaultGus,
            new ConfigDescription("Allow AimDodge to take over GUS bots."));
        _compatibilityScourge = config.Bind(Section, "Compatibility - Scourge", DefaultScourge,
            new ConfigDescription("Allow AimDodge to take over Scourge bosses and followers."));
        _compatibilityPmc = config.Bind(Section, "Compatibility - PMC", false,
            new ConfigDescription("Allow AimDodge to take over standard PMC bots."));
        _compatibilityScav = config.Bind(Section, "Compatibility - Scav", false,
            new ConfigDescription("Allow AimDodge to take over standard Scav and infected bots."));
        _compatibilityBoss = config.Bind(Section, "Compatibility - Boss", false,
            new ConfigDescription("Allow AimDodge to take over native bosses that are not BlackDiv or ISB."));
        _compatibilityBossFollower = config.Bind(Section, "Compatibility - Boss followers", false,
            new ConfigDescription("Allow AimDodge to take over native boss followers that are not BlackDiv or ISB."));
        _compatibilityBtr = config.Bind(Section, "Compatibility - BTR", false,
            new ConfigDescription("Allow AimDodge to take over BTR bots."));
        _fikaClientPrediction = config.Bind(Section, "Fika client prediction", true,
            new ConfigDescription("Let Fika clients start the dodge locally at zero input delay and let the host confirm or correct it. The host still owns the bot state."));

        _enabled.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _mode.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _fallbackToCrouch.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _testMode.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _adaptiveEvasion.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _enableBodyLean.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _enableQuickCrouch.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _quickCrouchDuration.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _quickCrouchCooldown.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _enableFireDodgeBoost.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _fireDodgeDuration.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _fireDodgeCooldown.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _fireDodgeSpeed.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _compatibilityBlackDiv.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _compatibilityIsb.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _compatibilityEventRotator.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _compatibilityGus.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _compatibilityScourge.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _compatibilityPmc.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _compatibilityScav.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _compatibilityBoss.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _compatibilityBossFollower.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _compatibilityBtr.SettingChanged += (_, __) => AimDodgeRuntime.ConfigurationChanged();
        _fikaClientPrediction.SettingChanged += (_, __) => FikaAdapter.NotifyClientCapabilityChanged();
        AimDodgeRuntime.Initialize(this);
        FikaAdapter.TryInitializeCameraLink();
        Log.LogInfo("[AimDodge] Author: Kirisame dish.");
#if AIMDODGE_DIAGNOSTIC
        Log.LogInfo("[AimDodge] Diagnostic test build: debug logging is forced on.");
#endif

#if AIMDODGE_INTEGRATED
        _harmony = new Harmony("com.kirisame.eventrotator.aimdodge.movement");
#else
        _harmony = new Harmony("com.kirisame.aimdodge.movement");
#endif
        try
        {
            _harmony.Patch(AccessTools.Method(typeof(BotMover), nameof(BotMover.SetPose)), prefix: new HarmonyMethod(
                AccessTools.Method(typeof(PoseWritePatch), nameof(PoseWritePatch.BeforeBotMoverSetPose))));
            _harmony.Patch(AccessTools.Method(typeof(BotOwner), nameof(BotOwner.Sprint), new[] { typeof(bool), typeof(bool) }),
                prefix: new HarmonyMethod(
                    AccessTools.Method(typeof(PoseWritePatch), nameof(PoseWritePatch.BeforeBotOwnerSprint))) { priority = Priority.First });
            _harmony.Patch(AccessTools.Method(typeof(BotMover), nameof(BotMover.Sprint)), prefix: new HarmonyMethod(
                AccessTools.Method(typeof(PoseWritePatch), nameof(PoseWritePatch.BeforeBotMoverSprint))) { priority = Priority.First });
            _harmony.Patch(AccessTools.Method(typeof(Player), nameof(Player.EnableSprint)), prefix: new HarmonyMethod(
                AccessTools.Method(typeof(PoseWritePatch), nameof(PoseWritePatch.BeforePlayerEnableSprint))) { priority = Priority.First },
                finalizer: new HarmonyMethod(
                    AccessTools.Method(typeof(PoseWritePatch), nameof(PoseWritePatch.FinalizePlayerEnableSprint))) { priority = Priority.Last });
            _harmony.Patch(AccessTools.Method(typeof(MovementContext), nameof(MovementContext.EnableSprint)), prefix: new HarmonyMethod(
                AccessTools.Method(typeof(PoseWritePatch), nameof(PoseWritePatch.BeforeMovementContextEnableSprint))) { priority = Priority.First });
            _harmony.Patch(AccessTools.Method(typeof(MovementContext), nameof(MovementContext.SetPoseLevel)),
                prefix: new HarmonyMethod(
                    AccessTools.Method(typeof(PoseWritePatch), nameof(PoseWritePatch.BeforeMovementContextSetPoseLevel))) { priority = Priority.First },
                postfix: new HarmonyMethod(
                    AccessTools.Method(typeof(PoseWritePatch), nameof(PoseWritePatch.AfterMovementContextSetPoseLevel))));
            SainApi.TryInstallPosePatch(_harmony);
        }
        catch (Exception ex)
        {
            _movementPatchAvailable = false;
            bool headUnpatched = AimDodgeRestoreHost.TryUnpatch(_headHarmony);
            bool movementUnpatched = AimDodgeRestoreHost.TryUnpatch(_harmony);
            if (!headUnpatched || !movementUnpatched)
                AimDodgeRestoreHost.Retain(_harmony, _headHarmony);
            else
                SainApi.ResetPatchState();

            _initialized = false;
            AimDodgeRuntime.Shutdown();
            if (ReferenceEquals(Instance, this)) Instance = null;
            Log.LogWarning($"[AimDodge] Required movement patch failed; aim dodge disabled and patches rolled back: {ex.GetType().Name}: {ex.Message}");
            return false;
        }

        try
        {
            _harmony.Patch(AccessTools.Method(typeof(MovementContext), nameof(MovementContext.SetTilt)),
                prefix: new HarmonyMethod(
                    AccessTools.Method(typeof(PoseWritePatch), nameof(PoseWritePatch.BeforeMovementContextSetTilt))) { priority = Priority.First });
        }
        catch (Exception ex)
        {
            _tiltPatchAvailable = false;
            Log.LogWarning($"[AimDodge] Tilt patch failed; body lean disabled: {ex.GetType().Name}: {ex.Message}");
        }

        try
        {
            var shotTarget = AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.InitiateShot));
            var smoothPoseTarget = AccessTools.Method(typeof(MovementContext), nameof(MovementContext.SmoothPoseLevel));
            var smoothTiltTarget = AccessTools.Method(typeof(MovementContext), nameof(MovementContext.SmoothTilt));
            if (shotTarget == null || smoothPoseTarget == null || smoothTiltTarget == null)
                throw new MissingMethodException(typeof(Player).Assembly.FullName, "Fire dodge boost targets");
            _harmony.Patch(shotTarget, prefix: new HarmonyMethod(
                AccessTools.Method(typeof(PoseWritePatch), nameof(PoseWritePatch.BeforeFirearmControllerInitiateShot))));
            _harmony.Patch(smoothPoseTarget, prefix: new HarmonyMethod(
                AccessTools.Method(typeof(PoseWritePatch), nameof(PoseWritePatch.BeforeMovementContextSmoothPoseLevel))) { priority = Priority.First });
            _harmony.Patch(smoothTiltTarget, prefix: new HarmonyMethod(
                AccessTools.Method(typeof(PoseWritePatch), nameof(PoseWritePatch.BeforeMovementContextSmoothTilt))) { priority = Priority.First });
            _fireDodgePatchAvailable = true;
        }
        catch (Exception ex)
        {
            _fireDodgePatchAvailable = false;
            Log.LogWarning($"[AimDodge] Fire dodge boost patch failed; boost disabled: {ex.GetType().Name}: {ex.Message}");
        }

#if AIMDODGE_INTEGRATED
        _headHarmony = new Harmony("com.kirisame.eventrotator.aimdodge.head");
#else
        _headHarmony = new Harmony("com.kirisame.aimdodge.head");
#endif
        try
        {
            var target = AccessTools.Method(typeof(PlayerBones), nameof(PlayerBones.RotateHead));
            if (target == null)
            {
                Log.LogWarning("[AimDodge] PlayerBones.RotateHead() was not found; head tilt is unavailable, crouching remains available.");
                return true;
            }

            _headHarmony.Patch(target, prefix: new HarmonyMethod(
                AccessTools.Method(typeof(PlayerHeadRotationPatch), nameof(PlayerHeadRotationPatch.Prefix))) { priority = Priority.First },
                postfix: new HarmonyMethod(
                    AccessTools.Method(typeof(PlayerHeadRotationPatch), nameof(PlayerHeadRotationPatch.Postfix))) { priority = Priority.Last });
            _headPatchAvailable = true;
            Log.LogInfo("[AimDodge] Installed PlayerBones.RotateHead baseline capture and head-tilt postfix.");
        }
        catch (Exception ex)
        {
            _headPatchAvailable = false;
            try { _headHarmony?.UnpatchSelf(); } catch { }
            Log.LogWarning($"[AimDodge] Head patch failed; head patches rolled back: {ex.GetType().Name}: {ex.Message}");
        }

        return true;
    }

    internal void SetEnabled(bool value)
    {
        if (_enabled == null || _enabled.Value == value) return;
        _enabled.Value = value;
    }

    internal void Tick()
    {
        if (_initialized) AimDodgeRuntime.Tick();
    }

    internal void Shutdown()
    {
        if (!_initialized)
        {
#if AIMDODGE_STANDALONE
            AimDodgeRestoreHost.Cancel(this);
#endif
            return;
        }

        _initialized = false;
        AimDodgeRuntime.Shutdown();
        if (ReferenceEquals(Instance, this)) Instance = null;
        bool headUnpatched = AimDodgeRestoreHost.TryUnpatch(_headHarmony);
        if (AimDodgeRuntime.HasPendingRestores)
        {
            AimDodgeRestoreHost.Retain(_harmony, _headHarmony);
            return;
        }
        bool movementUnpatched = AimDodgeRestoreHost.TryUnpatch(_harmony);
        if (!headUnpatched || !movementUnpatched)
        {
            AimDodgeRestoreHost.Retain(_harmony, _headHarmony);
            return;
        }

        SainApi.ResetPatchState();
    }

#if AIMDODGE_STANDALONE
    private void LateUpdate()
    {
        Tick();
    }

    private void OnDestroy()
    {
        Shutdown();
    }
#endif

    internal bool Enabled => _enabled != null && _enabled.Value && _movementPatchAvailable;
    internal float ScanInterval => Clamp(_scanInterval?.Value ?? 0.033f, 0.016f, 0.1f);
    internal float MaxDistance => Clamp(_maxDistance?.Value ?? 150f, 10f, 300f);
    internal float Duration => Clamp(_duration?.Value ?? 0.8f, 0.2f, 3f);
    internal float Cooldown => Clamp(_cooldown?.Value ?? DefaultCooldown, 0.5f, 10f);
    internal DodgeMode Mode => Enum.TryParse(_mode?.Value, true, out DodgeMode mode) ? mode : DodgeMode.Random;
    internal int CrouchChance => Clamp(_crouchChance?.Value ?? 50, 0, 100);
    internal float HeadTurnAngle => Clamp(_headTurnAngle?.Value ?? 14f, 0f, 25f);
    internal float HeadTiltAngle => Clamp(_headTiltAngle?.Value ?? 18f, 5f, 30f);
    internal bool FallbackToCrouch => _fallbackToCrouch?.Value ?? true;
#if AIMDODGE_DIAGNOSTIC
    internal bool DebugLog => true;
#else
    internal bool DebugLog => _debugLog?.Value ?? DefaultDebugLog;
#endif
    internal bool TestMode => _testMode?.Value ?? false;
    internal float TestSwitchInterval => Clamp(_testSwitchInterval?.Value ?? 0.12f, 0.05f, 0.5f);
    internal float TestCooldown => Clamp(_testCooldown?.Value ?? 0.05f, 0f, 1f);
    internal float TestAimLossHold => Clamp(_testAimLossHold?.Value ?? 0.1f, 0.05f, 0.5f);
    internal bool AdaptiveEvasion => _adaptiveEvasion?.Value ?? true;
    internal float DecisionInterval => Clamp(_decisionInterval?.Value ?? 0.08f, 0.05f, 0.3f);
    internal float ManeuverHold => Clamp(_maneuverHold?.Value ?? 0.32f, 0.1f, 1f);
    internal float HeadCorrectionInterval => Clamp(_headCorrectionInterval?.Value ?? 0.18f, 0.1f, 1f);
    internal float BodyLeanAngle => Clamp(_bodyLeanAngle?.Value ?? 5f, 1f, 5f);
    internal float FastAimThreshold => Clamp(_fastAimThreshold?.Value ?? 0.65f, 0.2f, 4f);
    internal bool EnableBodyLean => _enableBodyLean?.Value ?? true;
    internal bool EnableQuickCrouch => _enableQuickCrouch?.Value ?? true;
    internal float QuickCrouchDuration => Clamp(_quickCrouchDuration?.Value ?? 0.18f, 0.08f, 0.35f);
    internal float QuickCrouchCooldown => Clamp(_quickCrouchCooldown?.Value ?? 0.45f, 0.3f, 3f);
    internal bool EnableFireDodgeBoost => _enableFireDodgeBoost?.Value ?? true;
    internal float FireDodgeDuration => Clamp(_fireDodgeDuration?.Value ?? 1f, 0.2f, 5f);
    internal float FireDodgeCooldown => Clamp(_fireDodgeCooldown?.Value ?? 30f, 5f, 120f);
    internal float FireDodgeSpeed => Clamp(_fireDodgeSpeed?.Value ?? DefaultFireDodgeSpeed, 1.05f, 2f);
    internal bool FikaClientPredictionEnabled => _fikaClientPrediction?.Value ?? true;
    internal BotCompatibilityOptions CompatibilityOptions => new()
    {
        BlackDiv = _compatibilityBlackDiv?.Value ?? true,
        IsbSpecialForces = _compatibilityIsb?.Value ?? true,
        EventRotator = _compatibilityEventRotator?.Value ?? DefaultEventRotator,
        Gus = _compatibilityGus?.Value ?? DefaultGus,
        Scourge = _compatibilityScourge?.Value ?? DefaultScourge,
        Btr = _compatibilityBtr?.Value ?? false,
        Boss = _compatibilityBoss?.Value ?? false,
        BossFollower = _compatibilityBossFollower?.Value ?? false,
        Pmc = _compatibilityPmc?.Value ?? false,
        Scav = _compatibilityScav?.Value ?? false
    };
    internal bool FireDodgeAvailable => _fireDodgePatchAvailable;
    internal bool HeadPatchAvailable => _headPatchAvailable;
    internal bool TiltPatchAvailable => _tiltPatchAvailable;
    internal Harmony Harmony => _harmony;

    private static float Clamp(float value, float min, float max)
    {
        if (float.IsNaN(value)) return min;
        return value < min ? min : value > max ? max : value;
    }
    private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
}
