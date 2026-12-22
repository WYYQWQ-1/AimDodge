using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using System.Runtime.CompilerServices;

internal static class Program
{
    private const string Game = @"D:\PureEFTv4.1\EFTv4.1";
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static int _failed;
    private static int _skipped;
    private static bool _sainAvailable = true;
    private static readonly Dictionary<short, OpCode> IlOpcodes = CreateIlOpcodes();

    private static int Main(string[] args)
    {
        _sainAvailable = !Array.Exists(args, argument => argument == "--no-sain");
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        try
        {
            return Run();
        }
        catch (Exception ex)
        {
            PrintException(ex);
            return 127;
        }
    }

#if SOURCE_HOSTED
    private static bool ProbeTimePrefix(ref float __result)
    {
        __result = 10f;
        return false;
    }

    private static object _sprintFailurePlayer;
    private static bool _skipSprintOriginal;

    private static bool ProbeSprintFailurePrefix(EFT.Player __instance, bool enable)
    {
        if (!ReferenceEquals(__instance, _sprintFailurePlayer)) return true;
        if (_skipSprintOriginal) return false;
        if (!enable) throw new InvalidOperationException("physical sprint cancellation failed");
        return true;
    }
#endif

    private static void PrintException(Exception error)
    {
        for (int depth = 0; error != null && depth < 8; depth++)
        {
            Console.WriteLine($"[EXCEPTION] {error.GetType().FullName}: {error.Message}");
            Console.WriteLine(error.StackTrace);
            error = error.InnerException;
        }
    }

    private static int Run()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            var name = new AssemblyName(e.Name).Name + ".dll";
            foreach (var dir in new[]
            {
                Path.Combine(Game, "EscapeFromTarkov_Data", "Managed"),
                Path.Combine(Game, "BepInEx", "core"),
                _sainAvailable ? Path.Combine(Game, "BepInEx", "plugins", "SAIN") : null,
                Path.Combine(Game, "BepInEx", "plugins"),
            })
            {
                if (dir == null) continue;
                var path = Path.Combine(dir, name);
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };

        var spt = Assembly.LoadFrom(Path.Combine(Game, "EscapeFromTarkov_Data", "Managed", "Assembly-CSharp.dll"));
        Assembly sain = null;
        if (_sainAvailable)
            sain = Assembly.LoadFrom(Path.Combine(Game, "BepInEx", "plugins", "SAIN", "SAIN.dll"));
#if SOURCE_HOSTED
        // Embedded Mono has no native Time.time implementation.
        var timeGetter = typeof(UnityEngine.Time).GetProperty("time", Instance | Static).GetGetMethod();
        new HarmonyLib.Harmony("AimDodge.PatchProbe.Time").Patch(timeGetter,
            prefix: new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod("ProbeTimePrefix", Static)));
        var realtimeGetter = typeof(UnityEngine.Time).GetProperty("realtimeSinceStartup", Instance | Static).GetGetMethod();
        new HarmonyLib.Harmony("AimDodge.PatchProbe.RealTime").Patch(realtimeGetter,
            prefix: new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod("ProbeTimePrefix", Static)));
        new HarmonyLib.Harmony("AimDodge.PatchProbe.SprintFailure").Patch(
            spt.GetType("EFT.Player", true).GetMethod("EnableSprint", new[] { typeof(bool) }),
            prefix: new HarmonyLib.HarmonyMethod(typeof(Program).GetMethod("ProbeSprintFailurePrefix", Static)));
#endif
        if (_sainAvailable)
        {
            var sainComponent = sain.GetType("SAIN.Components.BotComponent", true);
            Check("SAIN BotComponent.SAINLayersActive exists", sainComponent.GetProperty("SAINLayersActive", Instance)?.PropertyType == typeof(bool));
            Check("SAIN BotComponent.HasEnemy exists for effective pose control", sainComponent.GetProperty("HasEnemy", Instance)?.PropertyType == typeof(bool));
        }
#if SOURCE_HOSTED
        var mod = Assembly.GetExecutingAssembly();
#else
        var mod = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "AimDodge.dll"));
#endif

        if (!_sainAvailable)
        {
            var sainApi = mod.GetType("AimDodge.SainApi", true);
            bool missingSainSafe = true;
            try { sainApi.GetMethod("EnsureType", Static).Invoke(null, null); }
            catch { missingSainSafe = false; }
            Check("Missing SAIN leaves the optional adapter disabled without throwing",
                missingSainSafe
                && sainApi.GetField("_componentType", Static)?.GetValue(null) == null
                && !AppDomain.CurrentDomain.GetAssemblies().Any(assembly => assembly.GetName().Name == "SAIN"));
        }

        var pluginType = mod.GetType("AimDodge.Plugin", true);
        var pluginAttribute = Array.Find(pluginType.GetCustomAttributes(false),
            attribute => attribute.GetType().FullName == "BepInEx.BepInPlugin");
        var pluginVersion = pluginAttribute?.GetType().GetField("Version")?.GetValue(pluginAttribute)
            ?? pluginAttribute?.GetType().GetProperty("Version")?.GetValue(pluginAttribute);
#if AIMDODGE_STANDALONE
        Check("Plugin package version is 1.0.3", pluginVersion?.ToString() == "1.0.3");
        var fikaDependency = Array.Find(pluginType.GetCustomAttributes(false),
            attribute => attribute.GetType().FullName == "BepInEx.BepInDependency"
                && attribute.GetType().GetProperty("DependencyGUID")?.GetValue(attribute) as string == "com.fika.core");
        Check("Plugin declares Fika as an optional soft dependency",
            fikaDependency != null
            && Convert.ToInt32(fikaDependency.GetType().GetProperty("Flags")?.GetValue(fikaDependency)) == 2);
        Check("Plugin author metadata remains Kirisame dish",
            mod.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company == "Kirisame dish");
#else
        Check("Integrated build has no standalone BepInPlugin metadata", pluginAttribute == null);
        Check("Integrated build exposes host-neutral lifecycle methods",
            pluginType.GetMethod("Initialize", Instance) != null
            && pluginType.GetMethod("Tick", Instance) != null
            && pluginType.GetMethod("Shutdown", Instance) != null
            && mod.GetCustomAttribute<AssemblyCompanyAttribute>() == null);
#endif
        Check("Quick crouch exposes bounded duration and cooldown settings",
            pluginType.GetProperty("EnableQuickCrouch", Instance)?.PropertyType == typeof(bool)
            && pluginType.GetProperty("QuickCrouchDuration", Instance)?.PropertyType == typeof(float)
            && pluginType.GetProperty("QuickCrouchCooldown", Instance)?.PropertyType == typeof(float));
        Check("Fire dodge exposes enable, duration, cooldown and speed settings",
            pluginType.GetProperty("EnableFireDodgeBoost", Instance)?.PropertyType == typeof(bool)
            && pluginType.GetProperty("FireDodgeDuration", Instance)?.PropertyType == typeof(float)
            && pluginType.GetProperty("FireDodgeCooldown", Instance)?.PropertyType == typeof(float)
            && pluginType.GetProperty("FireDodgeSpeed", Instance)?.PropertyType == typeof(float)
            && pluginType.GetProperty("FireDodgeAvailable", Instance)?.PropertyType == typeof(bool));
        var quickCrouchState = mod.GetType("AimDodge.DodgeState", true);
        Check("Quick crouch has explicit start and timed restore paths",
            quickCrouchState.GetMethod("StartQuickCrouch", Instance) != null
            && quickCrouchState.GetMethod("UpdateQuickCrouch", Instance)?.ReturnType == typeof(bool));
        var runtimeType = mod.GetType("AimDodge.AimDodgeRuntime", true);
        var immediateReaction = quickCrouchState.GetMethod("ApplyImmediateFireReaction", Instance);
        var shotHandler = runtimeType.GetMethod("OnPlayerShot", Static);
        var observeOrStart = runtimeType.GetMethod("ObserveOrStart", Static);
        var refreshPressure = quickCrouchState.GetMethod("RefreshFirePressure", Instance);
        var initialPose = quickCrouchState.GetMethod("ApplyInitialPose", Instance);
        var compatibilityType = mod.GetType("AimDodge.BotCompatibility", true);
        var compatibilityGate = compatibilityType.GetMethod("IsCompatible", Static);
        var compatibilityOptionsType = pluginType.GetProperty("CompatibilityOptions", Instance)?.PropertyType;
        Check("Compatibility switches expose every supported AI family",
            compatibilityOptionsType?.FullName == "AimDodge.BotCompatibilityOptions"
            && compatibilityOptionsType.GetField("BlackDiv", Instance)?.FieldType == typeof(bool)
            && compatibilityOptionsType.GetField("IsbSpecialForces", Instance)?.FieldType == typeof(bool)
            && compatibilityOptionsType.GetField("EventRotator", Instance)?.FieldType == typeof(bool)
            && compatibilityOptionsType.GetField("Gus", Instance)?.FieldType == typeof(bool)
            && compatibilityOptionsType.GetField("Scourge", Instance)?.FieldType == typeof(bool)
            && compatibilityOptionsType.GetField("Pmc", Instance)?.FieldType == typeof(bool)
            && compatibilityOptionsType.GetField("Scav", Instance)?.FieldType == typeof(bool)
            && compatibilityOptionsType.GetField("Boss", Instance)?.FieldType == typeof(bool)
            && compatibilityOptionsType.GetField("BossFollower", Instance)?.FieldType == typeof(bool)
            && compatibilityOptionsType.GetField("Btr", Instance)?.FieldType == typeof(bool));
        var compatibilityPolicy = mod.GetType("AimDodge.BotCompatibilityPolicy", true);
        var compatibilityClassify = compatibilityPolicy.GetMethod("Classify", Static);
        Check("Compatibility policy is identity-only and has no SAIN backend input",
            compatibilityClassify?.GetParameters().Length == 3
            && compatibilityClassify.GetParameters()[0].ParameterType == typeof(int)
            && compatibilityClassify.GetParameters()[1].ParameterType == typeof(bool)
            && compatibilityClassify.GetParameters()[2].ParameterType == typeof(bool));
        Check("BTR compatibility requires native role 46",
            compatibilityClassify.Invoke(null, new object[] { 46, true, false })?.ToString() == "Btr"
            && compatibilityClassify.Invoke(null, new object[] { 13790, true, false })?.ToString() == "Other"
            && compatibilityClassify.Invoke(null, new object[] { -1, true, false })?.ToString() == "Other");
        var runtimeClassificationIl = DecodeIl(compatibilityType.GetMethod("Classify", Static));
        var integratedClassify = compatibilityPolicy.GetMethod("ClassifyIntegrated", Static);
        Check("Runtime classification accepts role ID, BTR marker and runtime role name in every build",
            integratedClassify?.GetParameters().Length == 3
            && integratedClassify.GetParameters()[0].ParameterType == typeof(int)
            && integratedClassify.GetParameters()[1].ParameterType == typeof(bool)
            && integratedClassify.GetParameters()[2].ParameterType == typeof(string));
        Check("Runtime classification delegates every role to the shared identity policy",
            runtimeClassificationIl.Count(instruction => instruction.Method == integratedClassify) == 1
            && runtimeClassificationIl.All(instruction => instruction.Code != OpCodes.Ldsfld));
        Check("Runtime role names and numeric fallbacks cover all seven custom roles",
            integratedClassify.Invoke(null, new object[] { 9, true, "bossScourge" })?.ToString() == "Scourge"
            && integratedClassify.Invoke(null, new object[] { 9, true, "followerScourge" })?.ToString() == "Scourge"
            && integratedClassify.Invoke(null, new object[] { 9, true, "gus" })?.ToString() == "Gus"
            && integratedClassify.Invoke(null, new object[] { 9, true, "cleanupcrew" })?.ToString() == "EventRotator"
            && integratedClassify.Invoke(null, new object[] { 9, true, "pillager" })?.ToString() == "EventRotator"
            && integratedClassify.Invoke(null, new object[] { 9, true, "bloodhound" })?.ToString() == "EventRotator"
            && integratedClassify.Invoke(null, new object[] { 9, true, "basmach" })?.ToString() == "EventRotator"
            && integratedClassify.Invoke(null, new object[] { 13790, true, "13790" })?.ToString() == "Scourge"
            && integratedClassify.Invoke(null, new object[] { 13795, true, "13795" })?.ToString() == "Gus"
            && integratedClassify.Invoke(null, new object[] { 13796, true, "13796" })?.ToString() == "EventRotator"
            && integratedClassify.Invoke(null, new object[] { 13790, false, "collidingModRole" })?.ToString() == "Other");
        var dodgeStart = quickCrouchState.GetMethods(Static).First(method => method.Name == "Start");
        int compatibilityStartGate = FindCallIndex(observeOrStart, compatibilityGate);
        Check("Every dodge start passes through the compatibility gate",
            compatibilityGate != null && compatibilityStartGate >= 0
            && FindCallIndex(observeOrStart, dodgeStart) > compatibilityStartGate);
        var maintainActive = runtimeType.GetMethod("MaintainActive", Static);
        Check("Active leases revalidate compatibility before continuing",
            compatibilityGate != null && FindCallIndex(maintainActive, compatibilityGate) >= 0);
        int compatibilityShotGate = FindCallIndex(shotHandler, compatibilityGate);
        Check("Fire reactions reject incompatible bots before consuming timing",
            compatibilityShotGate >= 0 && compatibilityShotGate < FindCallIndex(shotHandler, observeOrStart));
        var scannerType = mod.GetType("AimDodge.AimScanner", true);
        Check("Near-shot candidate scoring excludes incompatible bots",
            FindCallIndex(scannerType.GetMethod("FindNearShotTarget", Static), compatibilityGate) >= 0);
        var referencedAssemblies = mod.GetReferencedAssemblies().Select(assembly => assembly.Name).ToArray();
        Check("Build has no hard BlackDiv, ISB or SAIN assembly dependency",
            !referencedAssemblies.Any(name => name.IndexOf("BlackDiv", StringComparison.OrdinalIgnoreCase) >= 0)
            && !referencedAssemblies.Any(name => name.IndexOf("ISB", StringComparison.OrdinalIgnoreCase) >= 0)
            && !referencedAssemblies.Any(name => name.Equals("SAIN", StringComparison.OrdinalIgnoreCase)
                || name.IndexOf("SAIN.", StringComparison.OrdinalIgnoreCase) == 0));
        var fikaAdapter = mod.GetType("AimDodge.FikaAdapter", true);
        var fikaSessionPolicy = fikaAdapter?.GetMethod("IsSessionClientType", Static);
        Check("Fika None remains singleplayer without CoopHandler but fails closed during coop transitions",
            fikaSessionPolicy?.ReturnType == typeof(bool)
            && !(bool)fikaSessionPolicy.Invoke(null, new object[] { 0, false })
            && (bool)fikaSessionPolicy.Invoke(null, new object[] { 0, true })
            && (bool)fikaSessionPolicy.Invoke(null, new object[] { 1, false })
            && (bool)fikaSessionPolicy.Invoke(null, new object[] { 2, false }));
        Check("Fika core stays reflection-only; the camera link is an optional soft dependency",
            fikaAdapter != null
            && fikaAdapter.GetMethod("TryInitializeCameraLink", Static) != null
            && !fikaAdapter.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Any(field => field.FieldType.FullName != null && field.FieldType.FullName.StartsWith("Fika.", StringComparison.Ordinal)));
        Check("Fika camera link ships only alongside the Fika.Core reference",
            mod.GetType("AimDodge.FikaCameraLink", false) == null
            || referencedAssemblies.Any(name => name.Equals("Fika.Core", StringComparison.OrdinalIgnoreCase)));
        Check("Fika adapter exposes session, authority, headless and human-player contracts",
            fikaAdapter.GetProperty("IsFikaSession", Static)?.PropertyType == typeof(bool)
            && fikaAdapter.GetProperty("IsAuthority", Static)?.PropertyType == typeof(bool)
            && fikaAdapter.GetProperty("IsHeadless", Static)?.PropertyType == typeof(bool)
            && fikaAdapter.GetMethod("GetHumanPlayers", Static) != null
            && fikaAdapter.GetMethod("TryGetAimRay", Static) != null
            && fikaAdapter.GetMethod("StoreRemoteView", Static) != null
            && fikaAdapter.GetMethod("TryGetRemoteView", Static) != null
            && fikaAdapter.GetMethod("TryInitializeCameraLink", Static) != null);
        var canDriveBots = runtimeType.GetMethod("CanDriveBots", Static);
        Check("Every bot-writing entry point passes through the Fika authority gate",
            canDriveBots != null
            && FindCallIndex(shotHandler, canDriveBots) >= 0
            && FindCallIndex(observeOrStart, canDriveBots) >= 0);
        Check("Remote Fika shots use the exact synchronized shot ray",
            runtimeType.GetMethod("OnRemotePlayerShot", Static) != null
            && FindCallIndex(shotHandler, mod.GetType("AimDodge.AimScanner", true)
                .GetMethod("FindHumanFireTarget", Static)) >= 0);
        var rayOffset = mod.GetType("AimDodge.AimScanner", true)
            .GetMethod("TryCalculateRayOffset", Static);
        Check("Camera-less remote aim uses a ray-space viewport projection",
            rayOffset?.GetParameters().Length == 4
            && rayOffset.GetParameters()[3].IsOut);
        int activeObserve = FindCallIndex(shotHandler, quickCrouchState.GetMethod("Observe", Instance));
        int activeRefresh = FindCallIndex(shotHandler, refreshPressure);
        int activeImmediate = FindCallIndex(shotHandler, immediateReaction);
        int coldRefresh = FindCallIndex(observeOrStart, refreshPressure);
        int coldInitial = FindCallIndex(observeOrStart, initialPose);
        int coldImmediate = FindCallIndex(observeOrStart, immediateReaction);
        Check("Active fire paths apply pressure and the maneuver synchronously in order",
            activeObserve >= 0 && activeRefresh > activeObserve && activeImmediate > activeRefresh);
        Check("Cold fire paths apply pressure before initial pose and immediate fire output",
            coldRefresh >= 0 && coldInitial > coldRefresh && coldImmediate > coldInitial);
        int immediateUpdate = FindCallIndex(immediateReaction,
            quickCrouchState.GetMethod("UpdateAdaptiveDecision", Instance));
        int immediateApply = FindCallIndex(immediateReaction, quickCrouchState.GetMethod("ApplyPose", Instance));
        Check("Immediate fire reaction evaluates and applies output before returning",
            immediateUpdate >= 0 && immediateApply > immediateUpdate);
        var applyPoseMethod = quickCrouchState.GetMethod("ApplyPose", Instance);
        var nativeWriteMethod = quickCrouchState.GetMethod("WriteNativePose", Instance);
        int physicalWrite = FindCallIndex(applyPoseMethod, quickCrouchState.GetMethod("ApplyPhysicalPose", Instance));
        int nativeWrite = FindCallIndex(applyPoseMethod, nativeWriteMethod);
        Check("Physical pose validation precedes native target ownership during maneuvers",
            physicalWrite >= 0 && nativeWrite > physicalWrite);
        var sainTargetWrite = mod.GetType("AimDodge.SainApi", true).GetMethod("SetTargetPose", Static);
        Check("IL control flow proves the physical-success branch exclusively reaches native and SAIN writes",
            SuccessGateDominatesCalls(applyPoseMethod,
                quickCrouchState.GetMethod("ApplyPhysicalPose", Instance),
                nativeWriteMethod, sainTargetWrite));
        Check("Physical ownership is recorded before native pose writing can throw",
            FieldStorePrecedesCall(applyPoseMethod,
                quickCrouchState.GetMethod("ApplyPhysicalPose", Instance),
                quickCrouchState.GetField("_hasForcedPose", Instance),
                nativeWriteMethod));
        Check("SAIN ownership is recorded before a rejected write can mutate its target",
            FieldStorePrecedesCall(applyPoseMethod,
                quickCrouchState.GetMethod("ApplyPhysicalPose", Instance),
                quickCrouchState.GetField("_hasForcedSainPose", Instance),
                sainTargetWrite));
        var restoreTrackerType = quickCrouchState.GetField("_poseRestore", Instance).FieldType;
        int nativeVerification = FindCallIndex(nativeWriteMethod,
            quickCrouchState.GetMethod("NativePoseMatches", Instance));
        int nativeObservation = FindCallIndex(nativeWriteMethod,
            restoreTrackerType.GetMethod("SyncObservedTarget", Instance));
        Check("Native write verifies its target before recording an observation",
            nativeVerification >= 0 && nativeObservation > nativeVerification);
        bool physicalOwnershipOrder = NonRestoringTrueStorePrecedesEveryCall(
            quickCrouchState.GetMethod("ApplyPhysicalPose", Instance),
            quickCrouchState.GetField("_hasForcedPose", Instance),
            spt.GetType("EFT.MovementContext", true).GetMethod("SetPoseLevel", new[] { typeof(float), typeof(bool) }), 2);
        Check("IL control flow proves ownership is recorded before every physical mutation when not restoring",
            physicalOwnershipOrder);
        Check("Head-only output restores any outstanding physical ownership",
            FindCallIndex(applyPoseMethod, quickCrouchState.GetMethod("RestorePose", Instance)) >= 0);
        var switchToHead = quickCrouchState.GetMethod("SwitchToHeadTilt", Instance);
        Check("A same-kind head fallback cannot bypass failed physical hand-back",
            FindCallIndex(switchToHead, quickCrouchState.GetMethod("RestorePose", Instance)) >= 0);
        var quickRestore = quickCrouchState.GetMethod("RestoreFireQuickCrouchPose", Instance);
        int quickPhysicalWrite = FindCallIndex(quickRestore, quickCrouchState.GetMethod("ApplyPhysicalPose", Instance));
        int quickNativeWrite = FindCallIndex(quickRestore, nativeWriteMethod);
        int quickSainWrite = FindCallIndex(quickRestore,
            mod.GetType("AimDodge.SainApi", true).GetMethod("SetTargetPose", Static));
        Check("Quick-crouch recovery commits native and SAIN targets only after physical standing",
            quickPhysicalWrite >= 0 && quickNativeWrite > quickPhysicalWrite && quickSainWrite > quickPhysicalWrite);
        Check("IL control flow proves quick-crouch recovery gates both target writers on physical success",
            SuccessGateDominatesCalls(quickRestore, quickCrouchState.GetMethod("ApplyPhysicalPose", Instance),
                nativeWriteMethod, sainTargetWrite));
        Check("Quick-crouch SAIN ownership is recorded before a rejected write can mutate its target",
            FieldStorePrecedesCall(quickRestore,
                quickCrouchState.GetMethod("ApplyPhysicalPose", Instance),
                quickCrouchState.GetField("_hasForcedSainPose", Instance),
                sainTargetWrite));
        var rollbackType = mod.GetType("AimDodge.FireReactionRollback", true);
        var timingRollback = rollbackType.GetMethod("Rollback", Instance);
        int coldStartCall = FindCallIndex(shotHandler, observeOrStart);
        int rollbackCall = FindCallIndex(shotHandler, timingRollback);
        Check("A rejected cold fire start rolls back its committed timing",
            coldStartCall >= 0 && rollbackCall > coldStartCall);
        Check("IL control flow routes a rejected cold fire start to timing rollback",
            FalseResultReachesCall(shotHandler, observeOrStart, timingRollback));
        Check("IL control flow routes a rejected hot fire reaction to timing rollback",
            FalseResultReachesCall(shotHandler, immediateReaction, timingRollback));
        Check("IL control flow routes fire-trigger exceptions to timing rollback",
            CatchHandlerReachesCall(shotHandler, timingRollback, observeOrStart, immediateReaction));
        Check("Fire rollback transaction restores timing, membership and output ownership together",
            timingRollback?.ReturnType == typeof(void)
            && timingRollback.GetParameters().Length == 4
            && timingRollback.GetParameters()[0].ParameterType == typeof(Action<>).MakeGenericType(
                mod.GetType("AimDodge.FireReactionTiming", true))
            && rollbackType.GetMethod("Commit", Instance)?.ReturnType == typeof(void));
        Check("Cold fire initialization delegates to the standing-start policy",
            FindCallIndex(observeOrStart, mod.GetType("AimDodge.DodgePolicy", true)
                .GetMethod("SelectFireStartKind", Static)) >= 0);
        Check("Quick crouch posture gate supports standing and crouched baselines",
            mod.GetType("AimDodge.DodgePolicy", true).GetMethod("CanPulseQuickCrouch",
                BindingFlags.Static | BindingFlags.NonPublic)?.ReturnType == typeof(bool));
        Check("Quick crouch is reserved for forced fire rather than ordinary aim pressure",
            mod.GetType("AimDodge.DodgePolicy", true).GetMethod("ShouldPulseQuickCrouch",
                BindingFlags.Static | BindingFlags.NonPublic) == null
            && mod.GetType("AimDodge.DodgePolicy", true).GetMethod("ShouldStartQuickCrouch",
                BindingFlags.Static | BindingFlags.NonPublic) == null);
        Check("Quick crouch visual hold is testable",
            mod.GetType("AimDodge.DodgePolicy", true).GetMethod("ShouldKeepQuickCrouchPose",
                BindingFlags.Static | BindingFlags.NonPublic)?.ReturnType == typeof(bool));
        Check("Adaptive updates signal when runtime must release the state",
            quickCrouchState.GetMethod("UpdateAdaptiveDecision", Instance)?.ReturnType == typeof(bool));

        Check("Player.ChangePose exists", spt.GetType("EFT.Player", true).GetMethod("ChangePose", new[] { typeof(float) }) != null);
        Check("MovementContext.CanStandAt exists", spt.GetType("EFT.MovementContext", true).GetMethod("CanStandAt", new[] { typeof(float) }) != null);
        Check("MovementContext.SetPoseLevel exists", spt.GetType("EFT.MovementContext", true).GetMethod("SetPoseLevel", new[] { typeof(float), typeof(bool) }) != null);
        Check("MovementContext.SmoothedPoseLevel exposes transition progress", spt.GetType("EFT.MovementContext", true).GetProperty("SmoothedPoseLevel", Instance)?.PropertyType == typeof(float));
        Check("MovementContext.SmoothPoseLevel advances visual pose", spt.GetType("EFT.MovementContext", true).GetMethod("SmoothPoseLevel", new[] { typeof(float) }) != null);
        Check("MovementContext.SmoothTilt advances visual lean", spt.GetType("EFT.MovementContext", true).GetMethod("SmoothTilt", new[] { typeof(float) }) != null);

        var patch = mod.GetType("AimDodge.PoseWritePatch", true);
        var playerType = spt.GetType("EFT.Player", true);
        var firearmController = spt.GetType("EFT.Player+FirearmController", true);
        var initiateShot = firearmController.GetMethod("InitiateShot", Instance);
        var shotPrefix = patch.GetMethod("BeforeFirearmControllerInitiateShot", BindingFlags.Static | BindingFlags.NonPublic);
        var shotPrefixParameters = shotPrefix?.GetParameters();
        var initiateParameters = initiateShot?.GetParameters();
        bool shotParametersMatch = initiateParameters?.Length == 7 && shotPrefixParameters?.Length == 8;
        if (shotParametersMatch)
        {
            for (int i = 0; i < initiateParameters.Length; i++)
            {
                if (shotPrefixParameters[i + 1].ParameterType != initiateParameters[i].ParameterType)
                {
                    shotParametersMatch = false;
                    break;
                }
            }
        }
        Check("FirearmController.InitiateShot observes actual projectile creation with exact shot geometry",
            initiateShot != null && shotPrefix != null && shotPrefix.ReturnType == typeof(void)
            && shotParametersMatch
            && shotPrefixParameters[0].ParameterType == firearmController
            && shotPrefixParameters[3].Name == "shotPosition"
            && shotPrefixParameters[4].Name == "shotDirection"
            && Array.Exists(shotPrefix.GetCustomAttributes(false),
                attribute => attribute.GetType().FullName == "HarmonyLib.HarmonyPrefix"));
        Check("Fire trigger no longer depends on damage or accepted-hit callbacks",
            patch.GetMethod("BeforePlayerApplyShot", BindingFlags.Static | BindingFlags.NonPublic) == null
            && patch.GetMethod("AfterPlayerApplyShot", BindingFlags.Static | BindingFlags.NonPublic) == null
            && patch.GetMethod("AfterPlayerApplyDamageInfo", BindingFlags.Static | BindingFlags.NonPublic) == null);
        var smoothPosePrefix = patch.GetMethod("BeforeMovementContextSmoothPoseLevel", BindingFlags.Static | BindingFlags.NonPublic);
        var smoothPoseParameters = smoothPosePrefix?.GetParameters();
        Check("Fire dodge scales only native pose transition delta",
            smoothPosePrefix != null && smoothPosePrefix.ReturnType == typeof(void)
            && smoothPoseParameters?.Length == 2
            && smoothPoseParameters[0].ParameterType.FullName == "EFT.MovementContext"
            && smoothPoseParameters[1].ParameterType == typeof(float).MakeByRefType()
            && smoothPoseParameters[1].Name == "deltaTime");
        var smoothTiltPrefix = patch.GetMethod("BeforeMovementContextSmoothTilt", BindingFlags.Static | BindingFlags.NonPublic);
        var smoothTiltParameters = smoothTiltPrefix?.GetParameters();
        Check("Fire dodge scales only native lean transition delta",
            smoothTiltPrefix != null && smoothTiltPrefix.ReturnType == typeof(void)
            && smoothTiltParameters?.Length == 2
            && smoothTiltParameters[0].ParameterType.FullName == "EFT.MovementContext"
            && smoothTiltParameters[1].ParameterType == typeof(float).MakeByRefType()
            && smoothTiltParameters[1].Name == "deltaTime");
        var fireTiming = mod.GetType("AimDodge.FireReactionTiming", true);
        Check("Fire timing has independent refresh, expiry and cooldown policy",
            fireTiming.GetMethod("TryRefresh", Instance) != null
            && fireTiming.GetMethod("IsActiveAt", Instance) != null
            && fireTiming.GetMethod("SpeedMultiplier", Instance) != null
            && fireTiming.GetMethod("Expire", Instance) != null
            && fireTiming.GetMethod("Stop", Instance) != null);
        var fireStateType = mod.GetType("AimDodge.FireReactionState", true);
        var fireStateConstructor = fireStateType?.GetConstructors(Instance)[0];
        var fireState = fireStateConstructor?.Invoke(new object[] { null });
        var fireStateRefresh = fireStateType?.GetMethod("TryRefresh", Instance);
        var fireStateExpire = fireStateType?.GetMethod("Expire", Instance);
        var fireStateStop = fireStateType?.GetMethod("Stop", Instance);
        var fireStateSpeed = fireStateType?.GetMethod("SpeedMultiplier", Instance);
        Check("Per-bot fire state persists refreshes and starts cooldown after the window",
            fireState != null && fireStateRefresh != null && fireStateExpire != null && fireStateSpeed != null
            && (bool)fireStateRefresh.Invoke(fireState, new object[] { 10f, 1f, 30f })
            && (bool)fireStateRefresh.Invoke(fireState, new object[] { 10.75f, 1f, 30f })
            && (float)fireStateSpeed.Invoke(fireState, new object[] { 11.5f, 1.5f }) == 1.5f
            && (bool)fireStateExpire.Invoke(fireState, new object[] { 11.75f })
            && !(bool)fireStateRefresh.Invoke(fireState, new object[] { 30f, 1f, 30f })
            && (bool)fireStateRefresh.Invoke(fireState, new object[] { 41.75f, 1f, 30f })
            && (float)fireStateSpeed.Invoke(fireState, new object[] { 41.75f, 1.5f }) == 1.5f);
        Check("Stopping fire pressure cancels speed immediately without clearing cooldown",
            fireStateStop != null
            && (bool)fireStateStop.Invoke(fireState, new object[] { })
            && (float)fireStateSpeed.Invoke(fireState, new object[] { 41.8f, 1.5f }) == 1f
            && !(bool)fireStateRefresh.Invoke(fireState, new object[] { 70f, 1f, 30f })
            && (bool)fireStateRefresh.Invoke(fireState, new object[] { 72.75f, 1f, 30f }));
        Compatible(spt.GetType("BotMover", true).GetMethod("SetPose", new[] { typeof(float) }),
            patch.GetMethod("BeforeBotMoverSetPose", BindingFlags.Static | BindingFlags.NonPublic), "vanilla BotMover.SetPose");
        Check("BTR empty SetPose is not misclassified as external pose intent",
            patch.GetMethod("BeforeBtrMoverSetPose", BindingFlags.Static | BindingFlags.NonPublic) == null);

        var sprint = spt.GetType("BotMover", true).GetMethod("Sprint", new[] { typeof(bool), typeof(bool) });
        var sprintPrefix = patch.GetMethod("BeforeBotMoverSprint", BindingFlags.Static | BindingFlags.NonPublic);
        Check("BotMover.Sprint suppression prefix contract",
            sprint != null && sprintPrefix != null && sprintPrefix.ReturnType == typeof(void)
            && sprintPrefix.GetParameters().Length == 2
            && sprintPrefix.GetParameters()[0].ParameterType.FullName == "BotMover"
            && sprintPrefix.GetParameters()[1].ParameterType == typeof(bool).MakeByRefType()
            && sprintPrefix.GetParameters()[1].Name == "val");
        var playerEnableSprint = spt.GetType("EFT.Player", true).GetMethod("EnableSprint", new[] { typeof(bool) });
        Check("Player.EnableSprint target exists", playerEnableSprint?.ReturnType == typeof(void));
        var playerSprintPrefix = patch.GetMethod("BeforePlayerEnableSprint", BindingFlags.Static | BindingFlags.NonPublic);
        var playerSprintPrefixParameters = playerSprintPrefix?.GetParameters();
        Check("Player.EnableSprint suppression prefix contract",
            playerSprintPrefix != null && playerSprintPrefix.ReturnType == typeof(void)
            && playerSprintPrefixParameters?.Length == 3
            && playerSprintPrefixParameters[0].ParameterType.FullName == "EFT.Player"
            && playerSprintPrefixParameters[1].ParameterType == typeof(bool).MakeByRefType()
            && playerSprintPrefixParameters[2].ParameterType == typeof(int).MakeByRefType());
        var playerSprintFinalizer = patch.GetMethod("FinalizePlayerEnableSprint", BindingFlags.Static | BindingFlags.NonPublic);
        Check("Player.EnableSprint per-call cleanup finalizer contract",
            playerSprintFinalizer != null && playerSprintFinalizer.ReturnType == typeof(void)
            && playerSprintFinalizer.GetParameters().Length == 1
            && playerSprintFinalizer.GetParameters()[0].ParameterType == typeof(int)
            && Array.Exists(playerSprintFinalizer.GetCustomAttributes(false),
                attribute => attribute.GetType().FullName == "HarmonyLib.HarmonyFinalizer"));
        var botOwnerSprint = spt.GetType("EFT.BotOwner", true).GetMethod("Sprint", new[] { typeof(bool), typeof(bool) });
        var botOwnerSprintPrefix = patch.GetMethod("BeforeBotOwnerSprint", BindingFlags.Static | BindingFlags.NonPublic);
        var botOwnerSprintParameters = botOwnerSprintPrefix?.GetParameters();
        Check("BotOwner.Sprint stand intent prefix contract",
            botOwnerSprint != null && botOwnerSprintPrefix != null && botOwnerSprintPrefix.ReturnType == typeof(void)
            && botOwnerSprintParameters?.Length == 3
            && botOwnerSprintParameters[0].ParameterType.FullName == "EFT.BotOwner"
            && botOwnerSprintParameters[1].ParameterType == typeof(bool)
            && botOwnerSprintParameters[2].ParameterType == typeof(bool));
        Check("nested physical sprint guard is available",
            mod.GetType("AimDodge.PhysicalSprintCallGuard", true)?.GetMethod("IsNested", BindingFlags.Static | BindingFlags.NonPublic) != null);
        RefCompatible(spt.GetType("EFT.MovementContext", true).GetMethod("EnableSprint", new[] { typeof(bool) }),
            patch.GetMethod("BeforeMovementContextEnableSprint", BindingFlags.Static | BindingFlags.NonPublic), "MovementContext.EnableSprint");

        var movement = spt.GetType("EFT.MovementContext", true);
        var setPoseLevel = movement.GetMethod("SetPoseLevel", new[] { typeof(float), typeof(bool) });
        RefCompatible(setPoseLevel, patch.GetMethod("BeforeMovementContextSetPoseLevel", BindingFlags.Static | BindingFlags.NonPublic),
            "MovementContext.SetPoseLevel force smoothing", 1);
        var enforcePose = patch.GetMethod("AfterMovementContextSetPoseLevel", BindingFlags.Static | BindingFlags.NonPublic);
        Check("MovementContext.SetPoseLevel enforcement postfix contract",
            setPoseLevel != null && enforcePose != null && enforcePose.ReturnType == typeof(void)
            && enforcePose.GetParameters().Length == 3
            && enforcePose.GetParameters()[0].ParameterType.FullName == "EFT.MovementContext"
            && enforcePose.GetParameters()[1].ParameterType == typeof(float)
            && enforcePose.GetParameters()[2].ParameterType == typeof(bool));
        Check("MovementContext._player field exists for pose enforcement",
            movement.GetField("_player", Instance)?.FieldType.FullName == "EFT.Player");

        var setTilt = movement.GetMethod("SetTilt", new[] { typeof(float), typeof(bool) });
        Check("MovementContext.SetTilt shared output exists", setTilt?.ReturnType == typeof(void));
        Check("MovementContext._tilt field exists for shared lean output", movement.GetField("_tilt", Instance)?.FieldType == typeof(float));
        Check("MovementContext.SmoothedTilt exposes lean transition progress", movement.GetProperty("SmoothedTilt", Instance)?.PropertyType == typeof(float));
        var tiltPrefix = patch.GetMethod("BeforeMovementContextSetTilt", BindingFlags.Static | BindingFlags.NonPublic);
        var tiltParameters = tiltPrefix?.GetParameters();
        Check("MovementContext.SetTilt value and force smoothing prefix contract",
            setTilt != null && tiltPrefix != null && tiltPrefix.IsStatic && tiltPrefix.ReturnType == typeof(void)
            && tiltParameters?.Length == 3
            && tiltParameters[0].ParameterType.FullName == "EFT.MovementContext"
            && tiltParameters[1].ParameterType == typeof(float).MakeByRefType()
            && tiltParameters[2].ParameterType == typeof(bool).MakeByRefType());

        var bodyPartCollider = spt.GetType("BodyPartCollider", true);
        var bodyPart = spt.GetType("EBodyPart", true);
        Check("BodyPartCollider.BodyPartType exposes hit region", bodyPartCollider.GetField("BodyPartType", Instance)?.FieldType == bodyPart);
        Check("EBodyPart contains all adaptive aim regions",
            bodyPart != null && Enum.GetNames(bodyPart).Length >= 8
            && Enum.IsDefined(bodyPart, "Head") && Enum.IsDefined(bodyPart, "Chest")
            && Enum.IsDefined(bodyPart, "Stomach") && Enum.IsDefined(bodyPart, "LeftArm"));
        var playerBones = spt.GetType("PlayerBones", true);
        Check("PlayerBones.Ribcage supports chest fallback classification", playerBones.GetField("Ribcage", Instance)?.FieldType.FullName == "EFT.BifacialTransform");
        Check("PlayerBones.Pelvis supports stomach fallback classification", playerBones.GetField("Pelvis", Instance)?.FieldType.FullName == "EFT.BifacialTransform");
        Check("Player.UsedSimplifiedSkeleton gates unsupported lean", spt.GetType("EFT.Player", true).GetProperty("UsedSimplifiedSkeleton", Instance)?.PropertyType == typeof(bool));
        var scanner = mod.GetType("AimDodge.AimScanner", true);
        var findTarget = scanner?.GetMethod("FindLocalPlayerTarget", BindingFlags.Static | BindingFlags.NonPublic);
        var findTargetParameters = findTarget?.GetParameters();
        Check("AimScanner returns adaptive observation with a scan-local camera",
            findTargetParameters?.Length == 2
            && findTargetParameters[0].ParameterType.FullName == "EFT.Player"
            && findTargetParameters[1].ParameterType.FullName == "UnityEngine.Camera");
        Check("AimScanner resolves the local player camera once per scan",
            scanner?.GetMethod("GetCamera", BindingFlags.Static | BindingFlags.NonPublic) != null);
        var fireTarget = scanner?.GetMethod("FindFireTarget", BindingFlags.Static | BindingFlags.NonPublic);
        var fireTargetParameters = fireTarget?.GetParameters();
        Check("Fire attribution accepts exact shot origin and direction with a camera fallback",
            fireTargetParameters?.Length == 4
            && fireTargetParameters[0].ParameterType.FullName == "EFT.Player"
            && fireTargetParameters[1].ParameterType.FullName == "UnityEngine.Camera"
            && fireTargetParameters[2].ParameterType.FullName == "UnityEngine.Vector3"
            && fireTargetParameters[3].ParameterType.FullName == "UnityEngine.Vector3");
        var directFireTargetParameters = scanner?.GetMethod("TryFindDirectFireTarget",
            BindingFlags.Static | BindingFlags.NonPublic)?.GetParameters();
        Check("Direct fire attribution distinguishes a hit from a definitive obstruction",
            directFireTargetParameters?.Length == 10
            && directFireTargetParameters[4].IsOut
            && directFireTargetParameters[5].IsOut
            && directFireTargetParameters[5].ParameterType == typeof(bool).MakeByRefType()
            && directFireTargetParameters[9].IsOptional
            && directFireTargetParameters[9].ParameterType.IsGenericType
            && directFireTargetParameters[9].ParameterType.GetGenericTypeDefinition() == typeof(Nullable<>)
            && directFireTargetParameters[9].ParameterType.GetGenericArguments()[0].FullName == "AimDodge.RemoteAimView");
        var nearFireTargetParameters = scanner?.GetMethod("FindNearShotTarget",
            BindingFlags.Static | BindingFlags.NonPublic)?.GetParameters();
        Check("Near-miss attribution distinguishes no candidate from blocked candidates",
            nearFireTargetParameters?.Length == 9
            && nearFireTargetParameters[4].IsOut
            && nearFireTargetParameters[5].IsOut
            && nearFireTargetParameters[5].ParameterType == typeof(bool).MakeByRefType()
            && nearFireTargetParameters[8].IsOptional
            && nearFireTargetParameters[8].ParameterType.IsGenericType
            && nearFireTargetParameters[8].ParameterType.GetGenericTypeDefinition() == typeof(Nullable<>)
            && nearFireTargetParameters[8].ParameterType.GetGenericArguments()[0].FullName == "AimDodge.RemoteAimView");
        Check("Fire attribution exposes its obstruction-aware crosshair fallback policy",
            mod.GetType("AimDodge.FireTargetGeometry", true)?.GetMethod("AllowsCrosshairFallback",
                BindingFlags.Static | BindingFlags.NonPublic)?.ReturnType == typeof(bool));
        Check("Near-miss attribution has a pure bounded-cone geometry policy",
            mod.GetType("AimDodge.FireTargetGeometry", true)?.GetMethod("TryScore",
                BindingFlags.Static | BindingFlags.NonPublic)?.ReturnType == typeof(bool));
        Check("Fire pressure has an independent dodge lease",
            quickCrouchState.GetMethod("RefreshFirePressure", Instance) != null
            && quickCrouchState.GetField("_firePressureUntil", Instance)?.FieldType == typeof(float));
        Check("AimScanner uses a ballistic layer mask",
            scanner?.GetField("AimMask", BindingFlags.Static | BindingFlags.NonPublic)?.FieldType == typeof(int));
        var getAnchor = scanner?.GetMethod("GetAnchor", BindingFlags.Static | BindingFlags.NonPublic);
        Check("AimScanner projects a body anchor instead of the center-ray hit point",
            getAnchor != null && getAnchor.GetParameters().Length == 3
            && getAnchor.GetParameters()[1].ParameterType.FullName == "BodyPartCollider"
            && getAnchor.GetParameters()[2].ParameterType.FullName == "EFT.Player");
        Check("AimObservation carries screen-space offset",
            mod.GetType("AimDodge.AimObservation", true).GetProperty("ViewportOffset", Instance)?.PropertyType.FullName == "AimDodge.ScreenOffset");
        Check("AimObservation carries the live hit-region direction anchor",
            mod.GetType("AimDodge.AimObservation", true).GetProperty("LiveAnchorOffset", Instance)?.PropertyType.FullName == "AimDodge.ScreenOffset");
        Check("AimObservation carries camera yaw speed for self-motion-safe live reversal",
            mod.GetType("AimDodge.AimObservation", true).GetProperty("CameraYawSpeed", Instance)?.PropertyType == typeof(float));
        Check("AimObservation preserves exact body-part anchor identity",
            mod.GetType("AimDodge.AimObservation", true).GetProperty("Anchor", Instance)?.PropertyType == bodyPart);
        Check("AimObservation marks grace-tracked observations",
            mod.GetType("AimDodge.AimObservation", true).GetProperty("Tracked", Instance)?.PropertyType == typeof(bool));
        var observationType = mod.GetType("AimDodge.AimObservation", true);
        Check("AimObservation carries a root-local stable reference",
            observationType.GetProperty("ReferenceAnchor", Instance)?.PropertyType.FullName == "UnityEngine.Vector3"
            && observationType.GetProperty("ReferenceRootPosition", Instance)?.PropertyType.FullName == "UnityEngine.Vector3"
            && observationType.GetProperty("ReferenceRootRotation", Instance)?.PropertyType.FullName == "UnityEngine.Quaternion"
            && observationType.GetProperty("ReferenceRootId", Instance)?.PropertyType == typeof(int)
            && observationType.GetProperty("ReferenceRootOriginalId", Instance)?.PropertyType == typeof(int)
            && observationType.GetProperty("ReferenceUsesImitation", Instance)?.PropertyType == typeof(bool)
            && observationType.GetProperty("ReferenceUsesAccumulation", Instance)?.PropertyType == typeof(bool)
            && observationType.GetProperty("ReferenceRootUsesImitation", Instance)?.PropertyType == typeof(bool)
            && observationType.GetProperty("ReferenceRootUsesAccumulation", Instance)?.PropertyType == typeof(bool));
        Check("AimScanner rejects invalid compensated projections",
            scanner?.GetMethod("TryCalculateOffset", BindingFlags.Static | BindingFlags.NonPublic)?.ReturnType == typeof(bool));
        var policy = mod.GetType("AimDodge.DodgePolicy", true);
        var chooseFireManeuver = Array.Find(policy?.GetMethods(BindingFlags.Static | BindingFlags.NonPublic),
            method => method.Name == "ChooseFireManeuver" && method.GetParameters().Length == 8);
        Check("Fire pressure can force a rate-limited alternative maneuver",
            quickCrouchState.GetField("_fireManeuverRequest", Instance)?.FieldType.FullName
                == "AimDodge.FireManeuverRequest"
            && quickCrouchState.GetMethod("ApplyAdaptiveDecision", Instance)?.ReturnType == typeof(bool)
            && quickCrouchState.GetMethod("ApplyAdaptiveDecision", Instance)?.GetParameters().Length == 4
            && chooseFireManeuver?.ReturnType.FullName == "AimDodge.ManeuverDecision"
            && chooseFireManeuver.GetParameters().Length == 8
            && Array.Exists(policy.GetMethods(BindingFlags.Static | BindingFlags.NonPublic),
                method => method.Name == "ChooseFireManeuver" && method.GetParameters().Length == 10)
            && Array.Exists(policy.GetMethods(BindingFlags.Static | BindingFlags.NonPublic),
                method => method.Name == "ChooseFireManeuver" && method.GetParameters().Length == 12)
            && quickCrouchState.GetField("_fireManeuverRequest", Instance).FieldType
                .GetMethod("Reject", BindingFlags.Instance | BindingFlags.NonPublic) != null
            && quickCrouchState.GetField("_fireManeuverRequest", Instance).FieldType
                .GetMethod("ResetRejections", BindingFlags.Instance | BindingFlags.NonPublic) != null
            && policy.GetMethod("CanForceFireManeuver", BindingFlags.Static | BindingFlags.NonPublic)
                ?.GetParameters().Length == 2
            && policy.GetMethod("CanEvaluateAdaptiveDecision", BindingFlags.Static | BindingFlags.NonPublic)
                ?.GetParameters().Length == 6
            && policy.GetMethod("ManeuverOutputChanged", BindingFlags.Static | BindingFlags.NonPublic)
                ?.GetParameters().Length == 2);
        Check("Fire pressure preserves confirmed live hit direction while settling",
            policy?.GetMethod("ShouldUseLiveAnchor", BindingFlags.Static | BindingFlags.NonPublic)
                ?.GetParameters().Length == 4);
        CheckFireManeuverRequest(mod.GetType("AimDodge.FireManeuverRequest", true));
        Check("Live direction policy accepts stable-reference, camera movement or fire pressure",
            policy?.GetMethod("ShouldUseLiveDirection", BindingFlags.Static | BindingFlags.NonPublic)
                ?.GetParameters().Length == 4
            && policy.GetMethod("CalculateCameraYawSpeed", BindingFlags.Static | BindingFlags.NonPublic)?.ReturnType == typeof(float));
        var closingMotion = policy?.GetMethod("CalculateClosingMotion", BindingFlags.Static | BindingFlags.NonPublic);
        var closingParameters = closingMotion?.GetParameters();
        Check("Radial closing-motion policy keeps its five-float contract",
            closingMotion?.ReturnType == typeof(float) && closingParameters?.Length == 5
            && Array.TrueForAll(closingParameters, parameter => parameter.ParameterType == typeof(float)));
        var trackedScanner = scanner?.GetMethod("FindTrackedTarget", BindingFlags.Static | BindingFlags.NonPublic);
        var trackedParameters = trackedScanner?.GetParameters();
        Check("AimScanner can retain a visible active target near the crosshair",
            trackedParameters?.Length == 3
            && trackedParameters[0].ParameterType.FullName == "EFT.BotOwner"
            && trackedParameters[1].ParameterType.FullName == "EFT.Player"
            && trackedParameters[2].ParameterType.FullName == "UnityEngine.Camera");
        Check("Plugin exposes safe tilt-patch availability",
            mod.GetType("AimDodge.Plugin", true).GetProperty("TiltPatchAvailable", Instance)?.PropertyType == typeof(bool));
        Check("Plugin exposes horizontal head-turn output",
            mod.GetType("AimDodge.Plugin", true).GetProperty("HeadTurnAngle", Instance)?.PropertyType == typeof(float));

        Check("Plugin exposes safe head-patch availability",
            mod.GetType("AimDodge.Plugin", true).GetProperty("HeadPatchAvailable", Instance)?.PropertyType == typeof(bool));
        var animatorMask = spt.GetType("EFT.Player+EAnimatorMask", true);
        Check("Spirit head output is gated by the IK animator path",
            animatorMask != null && Enum.IsDefined(animatorMask, "IK")
            && playerType.GetField("EnabledAnimators", Instance)?.FieldType == animatorMask
            && mod.GetType("AimDodge.DodgeState", true).GetMethod("CanUseHeadTilt",
                BindingFlags.Static | BindingFlags.NonPublic) != null);
        Check("Mounted state disables ineffective body-lean output",
            spt.GetType("EFT.MovementContext", true).GetProperty("InMountState", Instance)?.PropertyType == typeof(bool)
            && mod.GetType("AimDodge.DodgeState", true).GetMethod("CanUseBodyLean",
                BindingFlags.Static | BindingFlags.NonPublic) != null);

        var headPatch = mod.GetType("AimDodge.PlayerHeadRotationPatch", true);
        var rotateHead = playerBones.GetMethod("RotateHead", Instance);
        Check("PlayerBones.RotateHead target exists", rotateHead?.ReturnType == typeof(void));
        Check("PlayerBones exposes its owning Player", playerBones.GetField("Player", Instance)?.FieldType.FullName == "EFT.Player");
        var headPrefix = headPatch.GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
        var headPrefixParameters = headPrefix?.GetParameters();
        Check("PlayerBones.RotateHead baseline prefix contract",
            rotateHead != null
            && headPrefix != null && headPrefix.ReturnType == typeof(void)
            && headPrefixParameters?.Length == 1
            && headPrefixParameters[0].ParameterType.FullName == "PlayerBones");
        var headPostfix = headPatch.GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
        var headPostfixParameters = headPostfix?.GetParameters();
        Check("PlayerBones.RotateHead head-tilt postfix avoids VisualPass and finalizer conflicts",
            headPostfix != null && headPostfix.ReturnType == typeof(void)
            && headPostfixParameters?.Length == 1
            && headPostfixParameters[0].ParameterType.FullName == "PlayerBones"
            && Array.Exists(headPostfix.GetCustomAttributes(false),
                attribute => attribute.GetType().FullName == "HarmonyLib.HarmonyPostfix"));
        Check("PlayerBones.RotateHead hook installs no finalizer",
            headPatch.GetMethod("Finalize", BindingFlags.Static | BindingFlags.NonPublic) == null);
        Check("AimDodge no longer carries a VisualPass patch class",
            mod.GetType("AimDodge.PlayerVisualPassPatch", false) == null);
        var plugin = mod.GetType("AimDodge.Plugin", true);
        Check("Movement and head patches use separate Harmony fields",
            plugin.GetField("_harmony", Instance)?.FieldType.FullName == "HarmonyLib.Harmony"
            && plugin.GetField("_headHarmony", Instance)?.FieldType.FullName == "HarmonyLib.Harmony");
        var restoreHost = mod.GetType("AimDodge.AimDodgeRestoreHost", true);
        Check("Unfinished restores have a persistent Unity host",
            restoreHost?.BaseType?.FullName == "UnityEngine.MonoBehaviour");
#if AIMDODGE_STANDALONE
        Check("Replacement plugins wait for restoration instead of being destroyed",
            restoreHost?.GetMethod("Defer", BindingFlags.Static | BindingFlags.NonPublic)?.GetParameters().Length == 1
            && plugin.GetMethod("StartWhenRestored", Instance) != null
            && plugin.GetField("_initialized", Instance)?.FieldType == typeof(bool));
        Check("Deferred startup can be cancelled when its plugin is destroyed",
            restoreHost?.GetMethod("Cancel", BindingFlags.Static | BindingFlags.NonPublic)?.GetParameters().Length == 1);
#else
        Check("Integrated host exposes retain and idempotent cleanup lifecycle",
            restoreHost?.GetMethod("Retain", BindingFlags.Static | BindingFlags.NonPublic) != null
            && restoreHost.GetMethod("TryUnpatch", BindingFlags.Static | BindingFlags.NonPublic)?.ReturnType == typeof(bool)
            && plugin.GetMethod("Shutdown", Instance) != null
            && plugin.GetMethod("StartWhenRestored", Instance) == null);
#endif
        Check("Failed Harmony cleanup blocks replacement startup",
            restoreHost?.GetMethod("TryUnpatch", BindingFlags.Static | BindingFlags.NonPublic)?.ReturnType == typeof(bool));
        var dodgeState = mod.GetType("AimDodge.DodgeState", true);
        Check("Head restoration retains the exact owned bones",
            dodgeState.GetField("_ownedNeck", Instance)?.FieldType.FullName == "UnityEngine.Transform"
            && dodgeState.GetField("_ownedHead", Instance)?.FieldType.FullName == "EFT.BifacialTransform");
        Check("Head cleanup can continue after the bot is no longer retryable",
            dodgeState.GetProperty("HasPendingHeadRestore", Instance)?.PropertyType == typeof(bool)
            && dodgeState.GetMethod("RetryHeadRestore", Instance)?.ReturnType == typeof(bool));
        Check("Destroyed-context cleanup paths remain available",
            dodgeState.GetMethod("RestoreTilt", Instance)?.ReturnType == typeof(void)
            && dodgeState.GetMethod("RestoreSprint", Instance)?.ReturnType == typeof(void));
        CheckDestroyedContextCleanup(dodgeState);
        CheckAdaptiveStateSafety(dodgeState, pluginType);
        CheckFireStatePaths(dodgeState, observationType, pluginType, bodyPart);
        var runtime = mod.GetType("AimDodge.AimDodgeRuntime", true);
        Check("Fire runtime starts or refreshes pressure from local shot geometry",
            runtime.GetMethod("OnLocalPlayerShot", BindingFlags.Static | BindingFlags.NonPublic) != null
            && runtime.GetMethod("IsBoostEligibleHit", BindingFlags.Static | BindingFlags.NonPublic) == null
            && runtime.GetMethod("OnPlayerHit", BindingFlags.Static | BindingFlags.NonPublic) == null);
        Check("Restore host can retry pending restores after plugin shutdown",
            runtime.GetMethod("MaintainPendingRestores", BindingFlags.Static | BindingFlags.NonPublic) != null
            && runtime.GetProperty("HasPendingRestores", BindingFlags.Static | BindingFlags.NonPublic)?.PropertyType == typeof(bool));
        Check("Temporary mover loss retains pending restores while destroyed owners release their slot",
            policy.GetMethod("CanReleasePendingRestoreSlot", BindingFlags.Static | BindingFlags.NonPublic) != null);
        Check("Live reversal cooldown bypass has an independently testable policy",
            policy.GetMethod("ShouldBypassDirectionCooldown", BindingFlags.Static | BindingFlags.NonPublic) != null
            && policy.GetMethod("ShouldResetAimVelocity", BindingFlags.Static | BindingFlags.NonPublic)?.GetParameters().Length == 4);
        Check("Head rotation cleanup algebra is independently testable",
            mod.GetType("AimDodge.HeadRotationMath", true)?.GetMethod("RemoveOwnedRotation", BindingFlags.Static | BindingFlags.NonPublic) != null);

        if (_sainAvailable)
        {
            var mover = sain.GetType("SAIN.SAINComponent.Classes.Mover.SAINMoverClass", true);
            var pose = mover.GetProperty("Pose", Instance).PropertyType;
            var poseValue = pose.GetProperty("PoseValue", Instance).PropertyType;
            Check("SAIN PoseValue.LastSmoothedValue remains available",
                poseValue.GetProperty("LastSmoothedValue", Instance)?.PropertyType == typeof(float));
            var sainPatch = mod.GetType("AimDodge.SainPoseWritePatch", true);
            Compatible(mover.GetMethod("SetTargetPose", new[] { typeof(float) }),
                sainPatch.GetMethod("BeforeMoverSetTargetPose", BindingFlags.Static | BindingFlags.NonPublic),
                "SAIN mover SetTargetPose intent capture");
            var sainEchoPrefix = sainPatch.GetMethod("BeforeSetPlayerPoseLevel", BindingFlags.Static | BindingFlags.NonPublic);
            var sainEchoParameters = sainEchoPrefix?.GetParameters();
            Check("SAIN internal pose echo guard per-call prefix contract",
                pose.GetMethod("SetPlayerPoseLevel", Instance) != null
                && sainEchoPrefix != null && sainEchoPrefix.ReturnType == typeof(void)
                && sainEchoParameters?.Length == 3
                && sainEchoParameters[0].ParameterType == typeof(object)
                && sainEchoParameters[1].ParameterType == typeof(float)
                && sainEchoParameters[1].Name == "value"
                && sainEchoParameters[2].ParameterType == typeof(bool).MakeByRefType());
            var sainEchoFinalizer = sainPatch.GetMethod("FinalizeSetPlayerPoseLevel", BindingFlags.Static | BindingFlags.NonPublic);
            Check("SAIN internal pose echo guard has per-call exception-safe finalizer",
                sainEchoFinalizer != null && sainEchoFinalizer.ReturnType == typeof(void)
                && sainEchoFinalizer.GetParameters().Length == 1
                && sainEchoFinalizer.GetParameters()[0].ParameterType == typeof(bool)
                && Array.Exists(sainEchoFinalizer.GetCustomAttributes(false),
                    attribute => attribute.GetType().FullName == "HarmonyLib.HarmonyFinalizer"));
            Check("SAIN pose echo guard is available",
                mod.GetType("AimDodge.SainPoseEchoGuard", true)?.GetProperty("Active", BindingFlags.Static | BindingFlags.NonPublic) != null);
        }

#if SOURCE_HOSTED && AIMDODGE_INTEGRATED
        CheckIntegratedStartup(pluginType);
#endif

#if SOURCE_HOSTED
        if (_skipped > 0) _failed++;
#endif
        Console.WriteLine(_failed == 0
            ? $"AimDodge patch contract probes PASS ({_skipped} skipped)"
            : $"AimDodge patch contract probes FAIL {_failed} ({_skipped} skipped)");
        return _failed == 0 ? 0 : 1;
    }

#if SOURCE_HOSTED && AIMDODGE_INTEGRATED
    private static void CheckIntegratedStartup(Type pluginType)
    {
        pluginType.GetProperty("Instance", Static).SetValue(null, null);
        string configPath = Path.Combine(Path.GetTempPath(), "AimDodge.PatchProbe." + Guid.NewGuid().ToString("N") + ".cfg");
        var plugin = new AimDodge.Plugin();
        BepInEx.Configuration.ConfigFile config = null;
        var log = new BepInEx.Logging.ManualLogSource("AimDodge.PatchProbe.Integrated");
        bool initialized = false;
        bool initializeSucceeded = false;
        bool duplicateRejected = false;
        bool defaultsCorrect = false;
        bool harmonyIdsCorrect = false;
        bool tickSafe = false;
        try
        {
            string probeRoot = Path.GetDirectoryName(configPath);
            typeof(BepInEx.Paths).GetProperty("BepInExRootPath", Static)?.SetValue(null, probeRoot);
            typeof(BepInEx.Paths).GetProperty("ConfigPath", Static)?.SetValue(null, probeRoot);
            typeof(BepInEx.Paths).GetProperty("BepInExConfigPath", Static)?.SetValue(null, configPath);
            typeof(BepInEx.Paths).GetProperty("CachePath", Static)?.SetValue(null, probeRoot);
            typeof(BepInEx.Paths).GetProperty("PluginPath", Static)?.SetValue(null, probeRoot);
            typeof(BepInEx.Paths).GetProperty("PatcherPluginPath", Static)?.SetValue(null, probeRoot);
            config = new BepInEx.Configuration.ConfigFile(configPath, true);
            initializeSucceeded = plugin.Initialize(config, log);
            initialized = (bool)GetField(plugin, "_initialized");
            var options = plugin.CompatibilityOptions;
            defaultsCorrect = options.BlackDiv && options.IsbSpecialForces && options.EventRotator
                && options.Gus && options.Scourge && !options.Pmc && !options.Scav
                && !options.Boss && !options.BossFollower && !options.Btr;
            harmonyIdsCorrect = plugin.Harmony?.Id == "com.kirisame.eventrotator.aimdodge.movement"
                && ((HarmonyLib.Harmony)GetField(plugin, "_headHarmony"))?.Id == "com.kirisame.eventrotator.aimdodge.head";
            var duplicate = new AimDodge.Plugin();
            duplicateRejected = !duplicate.Initialize(config, log)
                && !(bool)GetField(duplicate, "_initialized");
            plugin.Tick();
            tickSafe = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine("[INTEGRATED STARTUP EXCEPTION] " + ex);
        }
        finally
        {
            plugin.Shutdown();
            try { if (File.Exists(configPath)) File.Delete(configPath); } catch { }
        }
        Check("Integrated Initialize binds custom defaults and Tick/Shutdown are safe",
            initializeSucceeded && initialized && duplicateRejected && defaultsCorrect && harmonyIdsCorrect && tickSafe
            && !(bool)GetField(plugin, "_initialized"));
    }
#endif

    private static void CheckDestroyedContextCleanup(Type stateType)
    {
        object state = CreateUninitialized(stateType);
        SetField(state, "_player", null);
        SetField(state, "_hasForcedTilt", true);
        SetField(state, "_leanTarget", 0.25f);
        stateType.GetMethod("RestoreTilt", Instance).Invoke(state, null);
        Check("Missing movement context clears owned tilt",
            !(bool)GetField(state, "_hasForcedTilt") && (float)GetField(state, "_leanTarget") == 0f);

        SetField(state, "_hasSuppressedMoverSprint", true);
        SetField(state, "_hasSuppressedPhysicalSprint", true);
        SetField(state, "_restoreMoverSprinting", true);
        SetField(state, "_restorePhysicalSprinting", true);
        stateType.GetMethod("RestoreSprint", Instance).Invoke(state, new object[] { null });
        Check("Missing movement context clears owned sprint suppression",
            !(bool)GetField(state, "_hasSuppressedMoverSprint")
            && !(bool)GetField(state, "_hasSuppressedPhysicalSprint")
            && !(bool)GetField(state, "_restoreMoverSprinting")
            && !(bool)GetField(state, "_restorePhysicalSprinting"));
    }

    private static void CheckAdaptiveStateSafety(Type stateType, Type pluginType)
    {
        object state = CreateUninitialized(stateType);
        SetField(state, "_active", true);
        SetField(state, "_releaseAttempted", false);
        SetField(state, "_leanDirection", 1);
        SetField(state, "_hasForcedTilt", false);
        var controlsLean = stateType.GetProperty("ControlsLeanOutput", Instance);
        Check("Stale lean intent cannot accelerate an output AimDodge does not own",
            controlsLean != null && !(bool)controlsLean.GetValue(state));
        SetField(state, "_hasForcedTilt", true);
        Check("Owned lean output is not accelerated when lean capability is unavailable",
            !(bool)controlsLean.GetValue(state));

        object plugin = CreateUninitialized(pluginType);
#if AIMDODGE_STANDALONE
        var unityObjectType = pluginType;
        while (unityObjectType.BaseType != null && unityObjectType.FullName != "UnityEngine.Object")
            unityObjectType = unityObjectType.BaseType;
        unityObjectType.GetField("m_CachedPtr", Instance).SetValue(plugin, new IntPtr(1));
#endif
        SetField(plugin, "_tiltPatchAvailable", true);
        pluginType.GetProperty("Instance", Static).SetValue(null, plugin);
        var playerType = stateType.GetField("_player", Instance).FieldType;
        object player = CreateUninitialized(playerType);
        var contextType = playerType.GetProperty("MovementContext", Instance).PropertyType;
        object context = CreateUninitialized(contextType);
        playerType.GetProperty("MovementContext", Instance).SetValue(player, context);
        SetField(state, "_player", player);
        contextType.GetField("_inMountedState", Instance).SetValue(context, false);
        Check("Owned lean output remains eligible for fire acceleration when capability is available",
            (bool)controlsLean.GetValue(state));
        contextType.GetField("_inMountedState", Instance).SetValue(context, true);
        Check("Mounted bots immediately lose lean output ownership",
            !(bool)controlsLean.GetValue(state));

        SetField(state, "_hasForcedTilt", false);
        SetField(state, "_kind", Enum.Parse(stateType.GetField("_kind", Instance).FieldType, "Crouch"));
        SetField(state, "_hasForcedPose", true);
        SetField(state, "_hasForcedSainPose", true);
        SetField(state, "_hasPendingVanillaPose", true);
        SetField(state, "_hasSuppressedMoverSprint", true);
        SetField(state, "_hasSuppressedPhysicalSprint", true);
        SetField(state, "_restoreMoverSprinting", true);
        SetField(state, "_restorePhysicalSprinting", true);
        var restoreTrackerType = stateType.GetField("_poseRestore", Instance).FieldType;
        SetField(state, "_poseRestore", restoreTrackerType.GetConstructor(Instance, null,
            new[] { typeof(float) }, null).Invoke(new object[] { 0.75f }));
        stateType.GetMethod("AbandonPhysicalOutput", Instance).Invoke(state, null);
        Check("Mounted bots relinquish active ownership while preserving deferred handback",
            !(bool)stateType.GetProperty("ControlsPhysicalPose", Instance).GetValue(state)
            && !(bool)GetField(state, "_hasForcedPose")
            && !(bool)GetField(state, "_hasForcedSainPose")
            && !(bool)GetField(state, "_hasSuppressedMoverSprint")
            && !(bool)GetField(state, "_hasSuppressedPhysicalSprint")
            && (bool)GetField(state, "_hasDeferredPoseRestore")
            && (bool)GetField(state, "_hasDeferredSainRestore")
            && (bool)GetField(state, "_hasDeferredSprintRestore")
            && Math.Abs((float)restoreTrackerType.GetProperty("RestorePose", Instance)
                .GetValue(GetField(state, "_poseRestore")) - 0.75f) < 0.0001f);
        object[] smoothArguments = { true };
        stateType.GetMethod("SmoothExternalPose", Instance).Invoke(state, smoothArguments);
        Check("Mounted bots no longer convert external pose writes into owned output",
            (bool)smoothArguments[0]);
        object[] sprintArguments = { true };
        stateType.GetMethod("SuppressExternalMoverSprint", Instance).Invoke(state, sprintArguments);
        Check("Mounted bots no longer suppress external sprint intent",
            (bool)sprintArguments[0]);
        object[] deferredMoverStop = { false };
        stateType.GetMethod("SuppressExternalMoverSprint", Instance).Invoke(state, deferredMoverStop);
        bool deferredMoverStopped = !(bool)deferredMoverStop[0]
            && !(bool)GetField(state, "_restoreMoverSprinting");
        object[] deferredMoverStart = { true };
        stateType.GetMethod("SuppressExternalMoverSprint", Instance).Invoke(state, deferredMoverStart);
        object[] deferredPhysicalStop = { false, false };
        stateType.GetMethod("SuppressExternalPhysicalSprint", Instance).Invoke(state, deferredPhysicalStop);
        bool deferredPhysicalStopped = !(bool)deferredPhysicalStop[0]
            && !(bool)GetField(state, "_restorePhysicalSprinting");
        object[] deferredPhysicalStart = { true, false };
        stateType.GetMethod("SuppressExternalPhysicalSprint", Instance).Invoke(state, deferredPhysicalStart);
        object[] deferredPhysicalPreserved = { false, true };
        stateType.GetMethod("SuppressExternalPhysicalSprint", Instance).Invoke(state, deferredPhysicalPreserved);
        Check("Deferred sprint restoration observes later stop and start intent on both channels",
            deferredMoverStopped && (bool)deferredMoverStart[0]
            && (bool)GetField(state, "_restoreMoverSprinting")
            && deferredPhysicalStopped && (bool)deferredPhysicalStart[0]
            && (bool)GetField(state, "_restorePhysicalSprinting")
            && !(bool)deferredPhysicalPreserved[0]
            && (bool)GetField(state, "_restorePhysicalSprinting")
            && (bool)GetField(state, "_deferredRestoreMoverSprint")
            && (bool)GetField(state, "_deferredRestorePhysicalSprint"));

        SetField(state, "_resetAimVelocityOnNextSample", false);
        stateType.GetMethod("BeginSelfMotionSettle", Instance).Invoke(state, new object[] { 1f, 0.08f, false });
        Check("A maneuver transition schedules exactly one next-sample velocity reset",
            (bool)GetField(state, "_resetAimVelocityOnNextSample"));

        SetField(state, "_bot", null);
        SetField(state, "_player", null);
        Check("Destroyed bot or player owners release pending restore slots",
            (bool)stateType.GetProperty("IsDestroyed", Instance).GetValue(state));
    }

    private static void CheckFireManeuverRequest(Type requestType)
    {
        object request = Activator.CreateInstance(requestType);
        var requestMethod = requestType.GetMethod("Request", Instance);
        var ready = requestType.GetMethod("Ready", Instance);
        var complete = requestType.GetMethod("Complete", Instance);
        requestMethod?.Invoke(request, null);
        bool firstReady = ready != null && (bool)ready.Invoke(request, new object[] { 10f });
        complete?.Invoke(request, new object[] { 10f, 0.18f, false });
        bool retryReady = ready != null && (bool)ready.Invoke(request, new object[] { 10.01f });
        complete?.Invoke(request, new object[] { 10f, 0.18f, true });
        bool completed = ready != null && !(bool)ready.Invoke(request, new object[] { 10.1f });
        requestMethod?.Invoke(request, null);
        bool limited = ready != null && !(bool)ready.Invoke(request, new object[] { 10.17f })
            && (bool)ready.Invoke(request, new object[] { 10.18f });
        Check("Failed fire transitions retain the request and successful transitions start the rate limit",
            firstReady && retryReady && completed && limited);
    }

    private static void CheckFireStatePaths(Type stateType, Type observationType, Type pluginType,
        Type bodyPartType)
    {
        try
        {
            object plugin = CreateUninitialized(pluginType);
            SetField(plugin, "_fastAimThreshold", CreateConfigEntry(0.65f));
            SetField(plugin, "_maneuverHold", CreateConfigEntry(0.32f));
            SetField(plugin, "_debugLog", CreateConfigEntry(false));
            pluginType.GetProperty("Instance", Static).SetValue(null, plugin);

            object coldState = CreateUninitialized(stateType);
            SetField(coldState, "_nextTestSwitch", 999f);
            SetField(coldState, "_selfMotionSettleUntil", 2f);
            SetField(coldState, "_firePressureUntil", 1.5f);
            var observationConstructor = observationType.GetConstructors(Instance)[0];
            var observationParameters = observationConstructor.GetParameters();
            var viewportType = observationParameters[3].ParameterType;
            var viewport = viewportType.GetConstructors(Instance)[0].Invoke(new object[] { 0f, 0f });
            var liveOffset = viewportType.GetConstructors(Instance)[0].Invoke(new object[] { 0.2f, 0f });
            var observationArguments = new object[observationParameters.Length];
            observationArguments[1] = Enum.Parse(observationParameters[1].ParameterType, "Head");
            observationArguments[2] = Enum.Parse(bodyPartType, "Head");
            observationArguments[3] = viewport;
            observationArguments[4] = Activator.CreateInstance(observationParameters[4].ParameterType);
            observationArguments[6] = Activator.CreateInstance(observationParameters[6].ParameterType);
            observationArguments[7] = Activator.CreateInstance(observationParameters[7].ParameterType);
            observationArguments[14] = liveOffset;
            var observation = observationConstructor.Invoke(observationArguments);
            stateType.GetMethod("Observe", Instance).Invoke(coldState,
                new object[] { 1f, observation, null, 0.033f, false });
            var liveOffsetField = GetField(coldState, "_liveAimOffset");
            float liveX = (float)liveOffsetField.GetType().GetProperty("X", Instance).GetValue(liveOffsetField);
            Check("A fire re-observation after cold-start settling restores live hit direction",
                (bool)GetField(coldState, "_hasLiveAimOffset")
                && !(bool)GetField(coldState, "_wasSelfMotionSettling")
                && System.Math.Abs(liveX - 0.2f) < 0.0001f);

            var leaseType = stateType.GetField("_sain", Instance).FieldType;
            float mutatingLeaseTarget = 0f;
            object mutatingLease = CreateUninitialized(leaseType);
            SetField(mutatingLease, "_mover", new object());
            SetField(mutatingLease, "_setTargetPose", new Func<object, float, bool>((_, pose) =>
            {
                mutatingLeaseTarget = pose;
                return false;
            }));
            SetField(mutatingLease, "_getTargetPose", new Func<object, float?>(_ => mutatingLeaseTarget));
            leaseType.GetProperty("OriginalTarget", Instance).SetValue(mutatingLease, 1f);
            leaseType.GetProperty("HasOriginalTarget", Instance).SetValue(mutatingLease, true);
            bool rejectedWriteReachedTarget = (bool)leaseType.GetMethod("SetTargetPose", Instance)
                .Invoke(mutatingLease, new object[] { 1f });
            Check("A rejected SAIN write reports success when its target was actually mutated",
                rejectedWriteReachedTarget && System.Math.Abs(mutatingLeaseTarget - 1f) < 0.001f);
            object lease = CreateUninitialized(leaseType);
            leaseType.GetField("_getTargetPose", Instance).SetValue(lease,
                new Func<object, float?>(_ => 1f));
            object restoreFailureState = CreateUninitialized(stateType);
            var restorePlayerType = stateType.GetField("_player", Instance).FieldType;
            object restorePlayer = CreateUninitialized(restorePlayerType);
            var restoreContextType = restorePlayerType.GetProperty("MovementContext", Instance).PropertyType;
            object restoreContext = CreateUninitialized(restoreContextType);
            SetProbeProperty(restoreContext, "CurrentState",
                CreateConcreteProbeObject(restorePlayerType.GetProperty("CurrentManagedState", Instance).PropertyType));
            restorePlayerType.GetProperty("MovementContext", Instance).SetValue(restorePlayer, restoreContext);
            var restoreBotType = stateType.GetField("_bot", Instance).FieldType;
            object restoreBot = CreateUninitialized(restoreBotType);
            var restoreMoverType = restoreBotType.GetProperty("Mover", Instance).PropertyType;
            SetProbeProperty(restoreBot, "Mover", CreateConcreteProbeObject(restoreMoverType));
            SetField(restoreFailureState, "_bot", restoreBot);
            SetField(restoreFailureState, "_player", restorePlayer);
            SetField(restoreFailureState, "_lastObservedSainPose", 1f);
            SetField(restoreFailureState, "_kind", Enum.Parse(stateType.GetField("_kind", Instance).FieldType, "Crouch"));
            SetField(restoreFailureState, "_sain", lease);
            SetField(restoreFailureState, "_hasForcedSainPose", true);
            var applyDecision = stateType.GetMethod("ApplyAdaptiveDecision", Instance);
            var decisionType = applyDecision.GetParameters()[0].ParameterType;
            var decisionConstructor = decisionType.GetConstructors(Instance)[0];
            bool restoreRejected = !(bool)stateType.GetMethod("RestorePose", Instance).Invoke(restoreFailureState,
                new object[] { false, 0 });
            Check("The state probe's mismatched SAIN target makes posture restoration fail without changing maneuver",
                restoreRejected && ((Enum)GetField(restoreFailureState, "_kind")).ToString() == "Crouch");
            var policyType = stateType.Assembly.GetType("AimDodge.DodgePolicy", true);
            float probeClosing = (float)policyType.GetMethod("CalculateClosingMotion", Static).Invoke(null,
                new object[] { 0f, 0f, 0f, 0f, (float)pluginType.GetProperty("FastAimThreshold", Instance).GetValue(plugin) });
            Check("State transition closing-motion calculation is executable", probeClosing == 0f);
            object fallbackFailureState = CreateUninitialized(stateType);
            var playerType = stateType.GetField("_player", Instance).FieldType;
            SetField(fallbackFailureState, "_player", null);
            SetField(fallbackFailureState, "_kind", Enum.Parse(stateType.GetField("_kind", Instance).FieldType, "Crouch"));
            SetField(fallbackFailureState, "_tiltDirection", 1);
            SetField(fallbackFailureState, "_headActive", true);
            object crouchDecision = decisionConstructor.Invoke(new object[]
            {
                Enum.Parse(decisionConstructor.GetParameters()[0].ParameterType, "Crouch"), 0, 0
            });
            bool fallbackApplied = (bool)applyDecision.Invoke(fallbackFailureState,
                new object[] { crouchDecision, 1f, true, true });
            Check("A failed forced physical fallback does not latch an unapplied posture",
                !fallbackApplied
                && ((Enum)GetField(fallbackFailureState, "_kind")).ToString() == "Crouch"
                && (int)GetField(fallbackFailureState, "_tiltDirection") == 1);

            object equivalentState = CreateUninitialized(stateType);
            SetField(equivalentState, "_kind", Enum.Parse(stateType.GetField("_kind", Instance).FieldType, "Crouch"));
            SetField(equivalentState, "_tiltDirection", 1);
            SetField(equivalentState, "_headActive", true);
            var captureOutput = stateType.GetMethod("CaptureManeuverOutput", Instance);
            object crouchOutput = captureOutput.Invoke(equivalentState, null);
            SetField(equivalentState, "_kind", Enum.Parse(stateType.GetField("_kind", Instance).FieldType, "HeadTilt"));
            object headOutput = captureOutput.Invoke(equivalentState, null);
            bool equivalentOutputChanged = (bool)policyType.GetMethod("ManeuverOutputChanged", Static)
                .Invoke(null, new[] { crouchOutput, headOutput });
            Check("Crouch and head tilt with the same baseline, head and lean are output-equivalent",
                !equivalentOutputChanged);

            object leanFailureState = CreateUninitialized(stateType);
            SetField(leanFailureState, "_player", CreateUninitialized(playerType));
            SetField(leanFailureState, "_kind", Enum.Parse(stateType.GetField("_kind", Instance).FieldType, "HeadTilt"));
            SetField(leanFailureState, "_tiltDirection", 1);
            SetField(leanFailureState, "_headActive", false);
            object rejectedLeanDecision = decisionConstructor.Invoke(new object[]
            {
                Enum.Parse(decisionConstructor.GetParameters()[0].ParameterType, "HeadTilt"), 1, -1
            });
            bool rejectedLeanApplied = (bool)applyDecision.Invoke(leanFailureState,
                new object[] { rejectedLeanDecision, 1f, true, false });
            bool rejectedLeanRolledBack = !rejectedLeanApplied
                && (int)GetField(leanFailureState, "_leanDirection") == 0
                && (int)GetField(leanFailureState, "_appliedLeanDirection") == 0;
            if (!rejectedLeanRolledBack)
                Console.WriteLine($"    rejected lean: applied={rejectedLeanApplied}, kind={GetField(leanFailureState, "_kind")}, lean={GetField(leanFailureState, "_leanDirection")}, appliedLean={GetField(leanFailureState, "_appliedLeanDirection")}, head={GetField(leanFailureState, "_headActive")}");
            Check("A rejected forced lean change is rolled back and does not consume the maneuver request",
                rejectedLeanRolledBack);

            object quickState = CreateUninitialized(stateType);
            SetField(quickState, "_kind", Enum.Parse(stateType.GetField("_kind", Instance).FieldType, "HeadTilt"));
            SetField(quickState, "_tiltDirection", 1);
            SetField(quickState, "_leanDirection", -1);
            SetField(quickState, "_headActive", true);
            stateType.GetMethod("StartQuickCrouch", Instance).Invoke(quickState, new object[] { 10f });
            bool quickInitialized = ((Enum)GetField(quickState, "_kind")).ToString() == "QuickCrouch"
                && ((Enum)GetField(quickState, "_kindBeforeQuickCrouch")).ToString() == "HeadTilt"
                && (int)GetField(quickState, "_tiltDirectionBeforeQuickCrouch") == 1
                && (int)GetField(quickState, "_leanDirectionBeforeQuickCrouch") == -1
                && (bool)GetField(quickState, "_headActiveBeforeQuickCrouch")
                && System.Math.Abs((float)GetField(quickState, "_quickCrouchRestoreDeadline") - 10.36f) < 0.001f
                && System.Math.Abs((float)GetField(quickState, "_nextQuickCrouchAt") - 10.63f) < 0.001f;
            Check("Quick crouch initializes its timer and captures the complete prior output", quickInitialized);
            SetField(quickState, "_tiltDirection", 0);
            SetField(quickState, "_leanDirection", 0);
            SetField(quickState, "_headActive", false);
            stateType.GetMethod("RestoreQuickCrouchOutput", Instance).Invoke(quickState, new object[] { 10f });
            Check("Quick crouch restoration recovers prior head and lean ownership",
                ((Enum)GetField(quickState, "_kind")).ToString() == "HeadTilt"
                && (int)GetField(quickState, "_tiltDirection") == 1
                && (int)GetField(quickState, "_leanDirection") == -1
                && (bool)GetField(quickState, "_headActive")
                && System.Math.Abs((float)GetField(quickState, "_nextQuickCrouchAt") - 10.45f) < 0.001f);

            SetField(quickState, "_kind", Enum.Parse(stateType.GetField("_kind", Instance).FieldType, "HeadTilt"));
            SetField(quickState, "_tiltDirection", 1);
            SetField(quickState, "_leanDirection", -1);
            SetField(quickState, "_headActive", true);
            SetField(quickState, "_firePressureUntil", 20f);
            stateType.GetMethod("StartQuickCrouch", Instance).Invoke(quickState, new object[] { 10f });
            SetField(quickState, "_tiltDirection", 1);
            SetField(quickState, "_leanDirection", -1);
            SetField(quickState, "_headActive", true);
            stateType.GetMethod("RestoreQuickCrouchOutput", Instance).Invoke(quickState, new object[] { 10.72f });
            Check("Fire quick crouch restores standing while preserving head and lean evasion",
                ((Enum)GetField(quickState, "_kind")).ToString() == "Stand"
                && (int)GetField(quickState, "_tiltDirection") == 1
                && (int)GetField(quickState, "_leanDirection") == -1
                && (bool)GetField(quickState, "_headActive")
                && System.Math.Abs((float)GetField(quickState, "_nextQuickCrouchAt") - 11.17f) < 0.001f);

#if SOURCE_HOSTED
            bool coldRegionsPulse = true;
            foreach (string region in new[] { "Head", "Chest", "Stomach" })
            {
                var fixture = CreatePhysicalProbe(stateType, true);
                var botType = stateType.GetField("_bot", Instance).FieldType;
                if (!ReferenceEquals(botType.GetProperty("GetPlayer", Instance).GetValue(fixture.Bot), fixture.Player))
                    throw new InvalidOperationException("Physical probe BotOwner.GetPlayer is not linked");
                var standKind = Enum.Parse(stateType.GetField("_kind", Instance).FieldType, "Stand");
                object fireStartState = stateType.GetMethod("Start", Static).Invoke(null,
                    new object[] { fixture.Bot, standKind, 0, 0 });
                if (fireStartState == null) throw new InvalidOperationException("Cold fire state did not start");
                SetField(fireStartState, "_nextSainAttach", 999f);
                observationArguments[1] = Enum.Parse(observationParameters[1].ParameterType, region);
                observationArguments[2] = Enum.Parse(bodyPartType, region);
                var fireObservation = observationConstructor.Invoke(observationArguments);
                stateType.GetMethod("Observe", Instance).Invoke(fireStartState,
                    new object[] { 10f, fireObservation, null, 0.033f, false });
                stateType.GetMethod("RefreshFirePressure", Instance).Invoke(fireStartState, new object[] { 10f, 1f });
                bool initialStanding = (bool)stateType.GetMethod("ApplyInitialPose", Instance)
                    .Invoke(fireStartState, new object[] { 10f })
                    && ((Enum)GetField(fireStartState, "_kind")).ToString() == "Stand"
                    && System.Math.Abs((float)GetField(fixture.Context, "_poseLevel") - 1f) < 0.001f;
                bool immediatePulse = (bool)stateType.GetMethod("ApplyImmediateFireReaction", Instance)
                    .Invoke(fireStartState, new object[] { 10f });
                float pulseDeadline = (float)GetField(fireStartState, "_quickCrouchRestoreDeadline");
                coldRegionsPulse &= initialStanding && immediatePulse
                    && ((Enum)GetField(fireStartState, "_kind")).ToString() == "QuickCrouch"
                    && System.Math.Abs((float)GetField(fixture.Context, "_poseLevel")) < 0.001f
                    && (bool)GetField(fireStartState, "_hasForcedPose")
                    && System.Math.Abs((float)GetField(fireStartState, "_maneuverHold")
                        - (pulseDeadline - 10f)) < 0.001f
                    && System.Math.Abs((float)GetField(fireStartState, "_nextManeuverChange")
                        - pulseDeadline) < 0.001f;
            }
            Check("Started head, chest and stomach cold fires transition from standing into a timed physical-only pulse",
                coldRegionsPulse);

            bool partialNativeSafe = false;
            bool mismatchedPartialNativeSafe = false;
            bool failedNativeTransitionSafe = false;
            bool partialPhysicalSafe = false;
            bool independentRestoreSafe = false;
            bool deferredRestoreSafe = false;
            bool btrPhysicalOnlySafe = false;
            bool sprintCancellationOwnershipSafe = false;
            try
            {
                var standKind = Enum.Parse(stateType.GetField("_kind", Instance).FieldType, "Stand");
                var quickKind = Enum.Parse(stateType.GetField("_kind", Instance).FieldType, "QuickCrouch");
                var nativeFixture = CreatePhysicalProbe(stateType, true);
                object nativeState = stateType.GetMethod("Start", Static).Invoke(null,
                    new object[] { nativeFixture.Bot, standKind, 0, 0 });
                SetField(nativeState, "_nextSainAttach", 999f);
                SetField(nativeState, "_kind", quickKind);
                var nativeMover = InstallThrowingMover(nativeFixture.Bot, false);
                Exception nativeWriteFailure = CaptureProbeFailure(() =>
                    stateType.GetMethod("ApplyPose", Instance).Invoke(nativeState, new object[] { 10f }));
                bool partialNativeObserved = nativeWriteFailure != null
                    && nativeMover.WriteAttempts == 1 && nativeMover.AppliedWrites == 1
                    && nativeMover.FailedWrites == 1
                    && System.Math.Abs(nativeMover.TargetPose) < 0.001f
                    && (bool)GetField(nativeState, "_hasForcedPose")
                    && System.Math.Abs((float)GetField(nativeFixture.Context, "_poseLevel")) < 0.001f;
                nativeMover.FailWrites = false;
                nativeMover.ThrowAfterWrite = false;
                bool nativeReleased = (bool)stateType.GetMethod("Release", Instance).Invoke(nativeState, null);
                partialNativeSafe = partialNativeObserved && nativeReleased
                    && System.Math.Abs((float)GetField(nativeFixture.Context, "_poseLevel") - 1f) < 0.001f
                    && System.Math.Abs(nativeMover.TargetPose - 1f) < 0.001f;

                var mismatchedFixture = CreatePhysicalProbe(stateType, true);
                object mismatchedState = stateType.GetMethod("Start", Static).Invoke(null,
                    new object[] { mismatchedFixture.Bot, standKind, 0, 0 });
                SetField(mismatchedState, "_nextSainAttach", 999f);
                SetField(mismatchedState, "_kind", quickKind);
                var mismatchedMover = InstallThrowingMover(mismatchedFixture.Bot, false, 0.75f);
                Exception mismatchedWriteFailure = CaptureProbeFailure(() =>
                    stateType.GetMethod("ApplyPose", Instance).Invoke(mismatchedState, new object[] { 10f }));
                bool mismatchedPartialObserved = mismatchedWriteFailure != null
                    && mismatchedMover.WriteAttempts == 1 && mismatchedMover.AppliedWrites == 1
                    && mismatchedMover.FailedWrites == 1
                    && System.Math.Abs(mismatchedMover.TargetPose - 0.75f) < 0.001f
                    && (bool)GetField(mismatchedState, "_hasForcedPose")
                    && GetField(mismatchedState, "_unconfirmedNativePose") is float pendingPose
                    && System.Math.Abs(pendingPose) < 0.001f;
                mismatchedMover.FailWrites = false;
                mismatchedMover.ThrowAfterWrite = false;
                mismatchedMover.AppliedTargetPose = null;
                bool mismatchedReleased = (bool)stateType.GetMethod("Release", Instance).Invoke(mismatchedState, null);
                mismatchedPartialNativeSafe = mismatchedPartialObserved && mismatchedReleased
                    && System.Math.Abs((float)GetField(mismatchedFixture.Context, "_poseLevel") - 1f) < 0.001f
                    && System.Math.Abs(mismatchedMover.TargetPose - 1f) < 0.001f;

                var transitionFixture = CreatePhysicalProbe(stateType, true);
                object transitionState = stateType.GetMethod("Start", Static).Invoke(null,
                    new object[] { transitionFixture.Bot, standKind, 0, 0 });
                SetField(transitionState, "_nextSainAttach", 999f);
                SetField(transitionState, "_kind", quickKind);
                stateType.GetMethod("ApplyPose", Instance).Invoke(transitionState, new object[] { 10f });
                var transitionMover = InstallThrowingMover(transitionFixture.Bot, true);
                SetField(transitionState, "_kind", standKind);
                Exception transitionFailure = CaptureProbeFailure(() =>
                    stateType.GetMethod("ApplyPose", Instance).Invoke(transitionState, new object[] { 10f }));
                bool failedTransitionObserved = transitionFailure != null
                    && System.Math.Abs(transitionMover.TargetPose) < 0.001f
                    && (bool)GetField(transitionState, "_hasForcedPose");
                transitionMover.FailWrites = false;
                transitionMover.ThrowAfterWrite = false;
                bool transitionReleased = (bool)stateType.GetMethod("Release", Instance).Invoke(transitionState, null);
                failedNativeTransitionSafe = failedTransitionObserved && transitionReleased
                    && System.Math.Abs((float)GetField(transitionFixture.Context, "_poseLevel") - 1f) < 0.001f
                    && System.Math.Abs(transitionMover.TargetPose - 1f) < 0.001f;

                var physicalFixture = CreatePhysicalProbe(stateType, true);
                object physicalState = stateType.GetMethod("Start", Static).Invoke(null,
                    new object[] { physicalFixture.Bot, standKind, 0, 0 });
                SetField(physicalState, "_nextSainAttach", 999f);
                SetField(physicalState, "_kind", quickKind);
                SetControllerCenterFailure(physicalFixture.Context, true);
                Exception physicalWriteFailure = CaptureProbeFailure(() =>
                    stateType.GetMethod("ApplyPose", Instance).Invoke(physicalState, new object[] { 10f }));
                bool partialPhysicalObserved = physicalWriteFailure != null
                    && (bool)GetField(physicalState, "_hasForcedPose")
                    && System.Math.Abs((float)GetField(physicalFixture.Context, "_poseLevel")) < 0.001f;
                SetControllerCenterFailure(physicalFixture.Context, false);
                bool physicalReleased = (bool)stateType.GetMethod("Release", Instance).Invoke(physicalState, null);
                var physicalController = ProbeControllers[physicalFixture.Context];
                partialPhysicalSafe = partialPhysicalObserved && physicalReleased
                    && System.Math.Abs((float)GetField(physicalFixture.Context, "_poseLevel") - 1f) < 0.001f
                    && System.Math.Abs(physicalController.Height - 1.6f) < 0.001f
                    && System.Math.Abs(physicalController.Center.y - 0.88f) < 0.001f;

                var restoreFixture = CreatePhysicalProbe(stateType, true);
                object restoreState = stateType.GetMethod("Start", Static).Invoke(null,
                    new object[] { restoreFixture.Bot, standKind, 0, 0 });
                SetField(restoreState, "_nextSainAttach", 999f);
                SetField(restoreState, "_kind", quickKind);
                stateType.GetMethod("ApplyPose", Instance).Invoke(restoreState, new object[] { 10f });
                float sainTarget = 0f;
                int sainRestores = 0;
                object restoreLease = CreateUninitialized(leaseType);
                SetField(restoreLease, "_mover", new object());
                leaseType.GetProperty("OriginalTarget", Instance).SetValue(restoreLease, 1f);
                leaseType.GetProperty("HasOriginalTarget", Instance).SetValue(restoreLease, true);
                SetField(restoreLease, "_getTargetPose", new Func<object, float?>(_ => sainTarget));
                SetField(restoreLease, "_setTargetPose", new Func<object, float, bool>((_, pose) =>
                {
                    sainRestores++;
                    sainTarget = pose;
                    return true;
                }));
                SetField(restoreState, "_sain", restoreLease);
                SetField(restoreState, "_hasForcedSainPose", true);
                SetField(restoreState, "_lastObservedSainPose", 0f);
                SetField(restoreState, "_lastWrittenSainPose", 0f);
                var restoreMover = InstallThrowingMover(restoreFixture.Bot, true);
                Exception restoreFailure = CaptureProbeFailure(() =>
                    stateType.GetMethod("Release", Instance).Invoke(restoreState, null));
                bool nativeRestorePending = restoreFailure is AggregateException
                    && (bool)GetField(restoreState, "_hasForcedPose")
                    && (bool)stateType.GetProperty("HasPendingRestore", Instance).GetValue(restoreState);
                restoreMover.FailWrites = false;
                restoreMover.ThrowAfterWrite = false;
                bool restoreRetried = (bool)stateType.GetMethod("RetryRestore", Instance).Invoke(restoreState, null);
                independentRestoreSafe = nativeRestorePending && restoreRetried
                    && System.Math.Abs((float)GetField(restoreFixture.Context, "_poseLevel") - 1f) < 0.001f
                    && System.Math.Abs(sainTarget - 1f) < 0.001f && sainRestores == 1
                    && System.Math.Abs(restoreMover.TargetPose - 1f) < 0.001f
                    && !(bool)GetField(restoreState, "_hasForcedPose")
                    && !(bool)GetField(restoreState, "_hasForcedSainPose");

                var deferredFixture = CreatePhysicalProbe(stateType, true);
                object deferredState = stateType.GetMethod("Start", Static).Invoke(null,
                    new object[] { deferredFixture.Bot, standKind, 0, 0 });
                SetField(deferredState, "_nextSainAttach", 999f);
                SetField(deferredState, "_kind", quickKind);
                stateType.GetMethod("ApplyPose", Instance).Invoke(deferredState, new object[] { 10f });
                sainTarget = 0f;
                sainRestores = 0;
                SetField(deferredState, "_sain", restoreLease);
                SetField(deferredState, "_hasForcedSainPose", true);
                SetField(deferredState, "_lastObservedSainPose", 0f);
                SetField(deferredState, "_lastWrittenSainPose", 0f);
                stateType.GetMethod("AbandonPhysicalOutput", Instance).Invoke(deferredState, null);
                var deferredMover = InstallThrowingMover(deferredFixture.Bot, true);
                Exception deferredFailure = CaptureProbeFailure(() =>
                    stateType.GetMethod("Release", Instance).Invoke(deferredState, null));
                bool deferredNativePending = deferredFailure is AggregateException
                    && (bool)GetField(deferredState, "_hasDeferredPoseRestore")
                    && (bool)stateType.GetProperty("HasPendingRestore", Instance).GetValue(deferredState);
                deferredMover.FailWrites = false;
                deferredMover.ThrowAfterWrite = false;
                bool deferredRetried = (bool)stateType.GetMethod("RetryRestore", Instance).Invoke(deferredState, null);
                deferredRestoreSafe = deferredNativePending && deferredRetried
                    && System.Math.Abs((float)GetField(deferredFixture.Context, "_poseLevel") - 1f) < 0.001f
                    && System.Math.Abs(sainTarget - 1f) < 0.001f && sainRestores == 1
                    && System.Math.Abs(deferredMover.TargetPose - 1f) < 0.001f
                    && !(bool)GetField(deferredState, "_hasDeferredPoseRestore")
                    && !(bool)GetField(deferredState, "_hasDeferredSainRestore");

                var btrFixture = CreatePhysicalProbe(stateType, true);
                var btrMover = (BotMoverBTR)CreateUninitialized(typeof(BotMoverBTR));
                SetProbeProperty(btrMover, "TargetPose", 1f);
                SetField(btrFixture.Context, "_poseLevel", 0.5f);
                SetField(btrFixture.Context, "_smoothedPoseLevel", 0.5f);
                btrMover.SetPose(1f);
                SetProbeProperty(btrFixture.Bot, "Mover", btrMover);
                object btrState = stateType.GetMethod("Start", Static).Invoke(null,
                    new object[] { btrFixture.Bot, quickKind, 0, 0 });
                SetField(btrState, "_nextSainAttach", 999f);
                bool btrPulseApplied = (bool)stateType.GetMethod("ApplyPose", Instance)
                    .Invoke(btrState, new object[] { 10f });
                bool btrPulsePhysical = System.Math.Abs((float)GetField(btrFixture.Context, "_poseLevel")) < 0.001f;
                bool btrReleased = (bool)stateType.GetMethod("Release", Instance).Invoke(btrState, null);
                btrPhysicalOnlySafe = btrPulseApplied && btrPulsePhysical && btrReleased
                    && System.Math.Abs((float)GetField(btrFixture.Context, "_poseLevel") - 0.5f) < 0.001f
                    && System.Math.Abs((float)btrMover.TargetPose - 1f) < 0.001f
                    && !(bool)GetField(btrState, "_hasForcedPose")
                    && !(bool)stateType.GetProperty("HasPendingRestore", Instance).GetValue(btrState);

                var sprintFixture = CreatePhysicalProbe(stateType, true);
                object sprintState = stateType.GetMethod("Start", Static).Invoke(null,
                    new object[] { sprintFixture.Bot, standKind, 0, 0 });
                SetField(sprintState, "_nextSainAttach", 999f);
                SetProbeProperty(sprintFixture.Mover, "Sprinting", true);
                SetProbeProperty(sprintFixture.Physical, "Sprinting", true);
                _sprintFailurePlayer = sprintFixture.Player;
                _skipSprintOriginal = false;
                Exception sprintCancellationFailure = CaptureProbeFailure(() =>
                    stateType.GetMethod("SuppressSprint", Instance).Invoke(sprintState, null));
                bool sprintOwnershipLatched = sprintCancellationFailure != null
                    && !(bool)sprintFixture.Mover.GetType().GetProperty("Sprinting", Instance).GetValue(sprintFixture.Mover)
                    && (bool)GetField(sprintState, "_hasSuppressedMoverSprint")
                    && (bool)GetField(sprintState, "_hasSuppressedPhysicalSprint")
                    && (bool)GetField(sprintState, "_restoreMoverSprinting")
                    && (bool)GetField(sprintState, "_restorePhysicalSprinting");
                _skipSprintOriginal = true;
                bool sprintReleased = (bool)stateType.GetMethod("Release", Instance).Invoke(sprintState, null);
                _sprintFailurePlayer = null;
                _skipSprintOriginal = false;
                sprintCancellationOwnershipSafe = sprintOwnershipLatched && sprintReleased
                    && !(bool)GetField(sprintState, "_hasSuppressedMoverSprint")
                    && !(bool)GetField(sprintState, "_hasSuppressedPhysicalSprint");

            }
            catch (Exception ex)
            {
                Console.WriteLine("    " + ex);
            }
            Check("A partial native pose write cannot replace the standing restore baseline", partialNativeSafe);
            Check("A mismatched partial native target remains unconfirmed until the standing baseline is restored",
                mismatchedPartialNativeSafe);
            Check("A write-before native transition failure cannot replace the standing restore baseline",
                failedNativeTransitionSafe);
            Check("A physical pose mutation retained before a callback throw repairs the controller on release",
                partialPhysicalSafe);
            Check("Native restore failure preserves retry while physical and SAIN hand-back continue",
                independentRestoreSafe);
            Check("Deferred native restore failure preserves retry while physical and SAIN hand-back continue",
                deferredRestoreSafe);
            Check("BTR empty SetPose preserves a non-standing physical restore baseline without pending work",
                btrPhysicalOnlySafe);
            Check("A throwing physical sprint cancellation retains and releases suppression ownership",
                sprintCancellationOwnershipSafe);
#else
            Skip("Real Start/Observe/ApplyInitialPose requires the .NET Framework 4.8 source-hosted probe; " +
                "the .NET 8 artifact probe cannot initialize Harmony field references.");
#endif

            var visibleCases = new[]
            {
                (0.3f, 0.4f, 1f, "QuickCrouch"),
                (0.3f, 0.35f, 1f, "HeadTilt"),
                (0.36f, 1f, 1f, "HeadTilt"),
                (0.3f, 0.18f, 0.5f, "QuickCrouch"),
                (0.3f, 0.17f, 0.5f, "HeadTilt")
            };
            bool visibleRecovery = true;
            foreach (var visibleCase in visibleCases)
            {
                var fixture = CreatePhysicalProbe(stateType);
                object visibleState = CreateUninitialized(stateType);
                SetField(visibleState, "_player", fixture.Player);
                SetField(visibleState, "_kind",
                    Enum.Parse(stateType.GetField("_kind", Instance).FieldType, "QuickCrouch"));
                SetField(visibleState, "_kindBeforeQuickCrouch",
                    Enum.Parse(stateType.GetField("_kind", Instance).FieldType, "HeadTilt"));
                SetField(visibleState, "_quickCrouchUntil", 0.18f);
                SetField(visibleState, "_quickCrouchRestoreDeadline", 0.36f);
                SetField(fixture.Context, "_poseLevel", 0f);
                SetField(fixture.Context, "_smoothedPoseLevel", visibleCase.Item2);
                SetProbeProperty(fixture.Physical, "MaxPoseLevel", visibleCase.Item3);
                stateType.GetMethod("UpdateQuickCrouch", Instance).Invoke(visibleState,
                    new object[] { visibleCase.Item1 });
                visibleRecovery &= ((Enum)GetField(visibleState, "_kind")).ToString() == visibleCase.Item4;
            }
            Check("The runtime quick-crouch path honors visible and scaled recovery boundaries", visibleRecovery);

#if SOURCE_HOSTED
            bool rejectedMutatingQuickRestore = false;
            try
            {
                var rejectedFixture = CreatePhysicalProbe(stateType);
                object rejectedQuickState = CreateUninitialized(stateType);
                SetField(rejectedQuickState, "_bot", rejectedFixture.Bot);
                SetField(rejectedQuickState, "_player", rejectedFixture.Player);
                SetField(rejectedQuickState, "_kind",
                    Enum.Parse(stateType.GetField("_kind", Instance).FieldType, "QuickCrouch"));
                SetField(rejectedQuickState, "_quickCrouchFromFire", true);
                SetField(rejectedQuickState, "_quickCrouchRestoring", true);
                SetField(rejectedQuickState, "_hasForcedPose", true);
                SetField(rejectedQuickState, "_hasForcedSainPose", true);
                SetField(rejectedQuickState, "_lastObservedSainPose", 0f);
                SetField(rejectedQuickState, "_lastWrittenSainPose", 0f);
                SetField(rejectedFixture.Context, "_poseLevel", 0f);
                SetField(rejectedFixture.Context, "_smoothedPoseLevel", 0f);
                SetProbeProperty(rejectedFixture.Mover, "TargetPose", 0f);
                float rejectedTarget = 0f;
                object rejectedLease = CreateUninitialized(leaseType);
                SetField(rejectedLease, "_mover", new object());
                SetField(rejectedLease, "_setTargetPose", new Func<object, float, bool>((_, pose) =>
                {
                    rejectedTarget = pose;
                    return false;
                }));
                SetField(rejectedLease, "_getTargetPose", new Func<object, float?>(_ => rejectedTarget));
                leaseType.GetProperty("OriginalTarget", Instance).SetValue(rejectedLease, 1f);
                leaseType.GetProperty("HasOriginalTarget", Instance).SetValue(rejectedLease, true);
                SetField(rejectedQuickState, "_sain", rejectedLease);
                stateType.GetMethod("UpdateQuickCrouch", Instance).Invoke(rejectedQuickState, new object[] { 1f });
                rejectedMutatingQuickRestore = !(bool)GetField(rejectedQuickState, "_quickCrouchRestoring")
                    && System.Math.Abs(rejectedTarget - 1f) < 0.001f
                    && (bool)GetField(rejectedQuickState, "_hasForcedSainPose");
            }
            catch (Exception ex)
            {
                Console.WriteLine("    " + ex);
            }
            Check("A rejected-but-mutating SAIN write still completes fire quick-crouch restoration",
                rejectedMutatingQuickRestore);
#else
            Skip("Rejected-but-mutating SAIN quick-crouch runtime recovery requires the source-hosted probe.");
#endif

            var failedFixture = CreatePhysicalProbe(stateType);
            object failedQuickState = CreateUninitialized(stateType);
            SetField(failedQuickState, "_bot", failedFixture.Bot);
            SetField(failedQuickState, "_player", failedFixture.Player);
            SetField(failedQuickState, "_kind",
                Enum.Parse(stateType.GetField("_kind", Instance).FieldType, "QuickCrouch"));
            SetField(failedQuickState, "_quickCrouchRestoring", true);
            SetField(failedQuickState, "_quickCrouchFromFire", true);
            SetField(failedQuickState, "_hasForcedPose", true);
            SetField(failedQuickState, "_hasForcedSainPose", true);
            SetField(failedQuickState, "_sain", lease);
            SetField(failedFixture.Context, "_inMountedState", true);
            SetProbeProperty(failedFixture.Mover, "TargetPose", 0f);
            bool failedQuickRestore = (bool)stateType.GetMethod("RestoreFireQuickCrouchPose", Instance)
                .Invoke(failedQuickState, null);
            Check("A blocked quick-crouch recovery keeps ownership pending without committing a standing target",
                !failedQuickRestore
                && (bool)GetField(failedQuickState, "_hasDeferredPoseRestore")
                && (bool)GetField(failedQuickState, "_hasDeferredSainRestore")
                && !(bool)GetField(failedQuickState, "_hasForcedPose")
                && System.Math.Abs((float)failedFixture.Mover.GetType().GetProperty("TargetPose", Instance)
                    .GetValue(failedFixture.Mover)) < 0.001f);
        }
        catch (Exception ex)
        {
            Check("Fire state runtime probes execute without errors", false);
            Console.WriteLine("    " + ex);
        }
    }

    private static (object Bot, object Player, object Context, object Mover, object Physical) CreatePhysicalProbe(Type stateType,
        bool markPlayerAlive = false)
    {
        var botType = stateType.GetField("_bot", Instance).FieldType;
        var playerType = stateType.GetField("_player", Instance).FieldType;
        object bot = CreateUninitialized(botType);
        object player = CreateUninitialized(playerType);
        if (markPlayerAlive)
        {
            SetInstanceFieldRaw(player, "m_CachedPtr", new IntPtr(1));
            SetInstanceFieldRaw(bot, "m_CachedPtr", new IntPtr(1));
        }
        var moverType = botType.GetProperty("Mover", Instance).PropertyType;
#if SOURCE_HOSTED
        object mover = CreateUninitialized(typeof(ProbeBotMover));
        if (typeof(UnityEngine.Object).IsAssignableFrom(typeof(BotMover)))
            SetInstanceFieldRaw(mover, "m_CachedPtr", new IntPtr(1));
        ((ProbeBotMover)mover).FailWrites = false;
        ((ProbeBotMover)mover).ThrowAfterWrite = false;
#else
        object mover = CreateConcreteProbeObject(moverType);
#endif
        SetProbeProperty(bot, "Mover", mover);
        SetProbeProperty(mover, "TargetPose", 1f);
        SetProbeProperty(bot, "GetPlayer", player);
        SetProbeProperty(bot, "ProfileId", "AimDodge.PhysicalProbe");
        var botPlayerField = botType.GetField("_player", Instance);
        if (botPlayerField != null) SetInstanceFieldRaw(bot, "_player", player);
        var contextType = playerType.GetProperty("MovementContext", Instance).PropertyType;
        object context = CreateUninitialized(contextType);
#if SOURCE_HOSTED
        context = CreateUninitialized(typeof(ProbeMovementContext));
#endif
        SetProbeProperty(context, "CurrentState",
            CreateConcreteProbeObject(playerType.GetProperty("CurrentManagedState", Instance).PropertyType));
        SetField(context, "_poseLevel", 1f);
        SetField(context, "_smoothedPoseLevel", 1f);
        SetField(context, "_straightenTimer", float.MinValue);
        SetInstanceFieldRaw(context, "_player", player);
#if SOURCE_HOSTED
        var playerTransformType = contextType.GetField("_playerTransform", Instance).FieldType;
        object playerTransform = CreateUninitialized(playerTransformType);
        SetField(playerTransform, "_useImitation", true);
        SetField(playerTransform, "_positionImitator", new Func<UnityEngine.Vector3>(() => UnityEngine.Vector3.zero));
        SetField(playerTransform, "_rotationImitator", new Func<UnityEngine.Quaternion>(() => UnityEngine.Quaternion.identity));
        SetInstanceFieldRaw(context, "_playerTransform", playerTransform);
        SetInstanceFieldRaw(context, "_collidersAllocated", new UnityEngine.Collider[16]);
        var controllerType = contextType.GetProperty("CharacterController", Instance).PropertyType;
        var controller = new ProbeCharacterController(controllerType);
        object controllerProxy = controller.GetTransparentProxy();
        ProbeControllers[context] = controller;
        SetInstanceFieldRaw(context, "_characterControllerGetter", typeof(Program)
            .GetMethod("CreateProbeGetter", Static).MakeGenericMethod(controllerType)
            .Invoke(null, new[] { controllerProxy }));
#endif
        playerType.GetProperty("MovementContext", Instance).SetValue(player, context);
        SetProbeProperty(player, "UsedSimplifiedSkeleton", true);
        object physical = CreateConcreteProbeObject(playerType.GetField("Physical", Instance).FieldType);
        SetInstanceFieldRaw(player, "Physical", physical);
        SetProbeProperty(physical, "MaxPoseLevel", 1f);
        return (bot, player, context, mover, physical);
    }

    private static Exception CaptureProbeFailure(Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            return ex;
        }
        return null;
    }

#if SOURCE_HOSTED
    private static ProbeBotMover InstallThrowingMover(object bot, bool throwAfterWrite, float? appliedTarget = null)
    {
        object current = bot.GetType().GetProperty("Mover", Instance).GetValue(bot);
        float target = (float)current.GetType().GetProperty("TargetPose", Instance).GetValue(current);
        var proxy = (ProbeBotMover)CreateUninitialized(typeof(ProbeBotMover));
        if (typeof(UnityEngine.Object).IsAssignableFrom(typeof(BotMover)))
            SetInstanceFieldRaw(proxy, "m_CachedPtr", new IntPtr(1));
        proxy.TargetPose = target;
        proxy.AppliedTargetPose = appliedTarget;
        proxy.FailWrites = true;
        proxy.ThrowAfterWrite = throwAfterWrite;
        proxy.WriteAttempts = 0;
        proxy.AppliedWrites = 0;
        proxy.FailedWrites = 0;
        SetProbeProperty(bot, "Mover", proxy);
        return proxy;
    }

    private static void SetControllerCenterFailure(object context, bool enabled)
    {
        ProbeControllers[context].ThrowOnCenter = enabled;
    }
#endif

#if SOURCE_HOSTED
    private static readonly Dictionary<object, ProbeCharacterController> ProbeControllers = new();
#endif

    private static void SetInstanceFieldRaw(object target, string name, object value)
    {
        Type type = target.GetType();
        FieldInfo field = null;
        while (type != null && field == null)
        {
            field = type.GetField(name, Instance);
            type = type.BaseType;
        }
        if (field == null) throw new MissingFieldException(target.GetType().FullName, name);
        var method = new DynamicMethod("SetProbeField", typeof(void),
            new[] { target.GetType(), field.FieldType }, true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld, field);
        il.Emit(OpCodes.Ret);
        var actionType = typeof(Action<,>).MakeGenericType(target.GetType(), field.FieldType);
        var action = (Delegate)method.CreateDelegate(actionType);
        action.DynamicInvoke(target, value);
    }

    private static object CreateConfigEntry<T>(T value)
    {
        var bep = Assembly.LoadFrom(Path.Combine(Game, "BepInEx", "core", "BepInEx.dll"));
        var definition = bep.GetType("BepInEx.Configuration.ConfigEntry`1", true);
        var entryType = definition.MakeGenericType(typeof(T));
        object entry = CreateUninitialized(entryType);
        bool assigned = false;
        foreach (var field in entryType.GetFields(Instance))
        {
            if (field.FieldType != typeof(T)
                || (field.Name != "Value" && field.Name != "_value" && field.Name != "_typedValue"
                    && field.Name != "<Value>k__BackingField")) continue;
            field.SetValue(entry, value);
            assigned = true;
        }
        if (!assigned) throw new InvalidOperationException("Unable to initialize probe ConfigEntry<" + typeof(T) + ">.Value: "
            + string.Join(",", Array.ConvertAll(entryType.GetFields(Instance), field => field.Name + ":" + field.FieldType)));
        return entry;
    }

    private static void SetField(object target, string name, object value)
    {
        target.GetType().GetField(name, Instance).SetValue(target, value);
    }

    private static object GetField(object target, string name)
    {
        return target.GetType().GetField(name, Instance).GetValue(target);
    }

    private static void RefCompatible(MethodBase target, MethodInfo prefix, string name, int boolParameterIndex = 0)
    {
        if (target == null || prefix == null)
        {
            Check(name + " target/prefix exists", false);
            return;
        }
        var parameters = target.GetParameters();
        var patchParameters = prefix.GetParameters();
        bool ok = !target.IsStatic && prefix.IsStatic && prefix.ReturnType == typeof(void)
            && parameters.Length > boolParameterIndex
            && parameters[boolParameterIndex].ParameterType == typeof(bool)
            && patchParameters.Length > boolParameterIndex + 1
            && target.DeclaringType.IsAssignableFrom(patchParameters[0].ParameterType)
            && patchParameters[boolParameterIndex + 1].ParameterType == typeof(bool).MakeByRefType();
        Check(name + " ref suppression prefix contract", ok);
        if (!ok)
        {
            Console.WriteLine("    target=" + target + " static=" + target.IsStatic + " params=" + string.Join(",", Array.ConvertAll(parameters, p => p.ParameterType.FullName)));
            Console.WriteLine("    prefix=" + prefix + " params=" + string.Join(",", Array.ConvertAll(patchParameters, p => p.ParameterType.FullName)));
        }
    }

    private static void Compatible(MethodBase target, MethodInfo prefix, string name)
    {
        if (target == null || prefix == null)
        {
            Check(name + " target/prefix exists", false);
            return;
        }
        var parameters = target.GetParameters();
        var patchParameters = prefix.GetParameters();
        bool ok = !target.IsStatic && prefix.IsStatic && prefix.ReturnType == typeof(void)
            && parameters.Length == 1 && patchParameters.Length == 2
            && patchParameters[1].ParameterType == parameters[0].ParameterType
            && patchParameters[1].Name == parameters[0].Name
            && (patchParameters[0].ParameterType == typeof(object)
                || target.DeclaringType.IsAssignableFrom(patchParameters[0].ParameterType));
        Check(name + " prefix contract", ok);
        if (!ok)
        {
            Console.WriteLine("    target=" + target + " static=" + target.IsStatic + " params=" + string.Join(",", Array.ConvertAll(parameters, p => p.ParameterType.FullName)));
            Console.WriteLine("    prefix=" + prefix + " static=" + prefix.IsStatic + " return=" + prefix.ReturnType.FullName + " params=" + string.Join(",", Array.ConvertAll(patchParameters, p => p.ParameterType.FullName)));
        }
    }

    private static int FindCallIndex(MethodInfo caller, MethodInfo callee)
    {
        if (caller == null || callee == null) return -1;
        var instructions = DecodeIl(caller);
        return instructions.FindIndex(instruction => instruction.Method == callee);
    }

    private static bool SuccessGateDominatesCalls(MethodInfo caller, MethodInfo gate, params MethodInfo[] targets)
    {
        var instructions = DecodeIl(caller);
        var gateIndices = instructions.Select((instruction, index) => new { instruction, index })
            .Where(item => item.instruction.Method == gate).Select(item => item.index).ToList();
        if (gateIndices.Count != 1) return false;
        int gateIndex = gateIndices[0];
        if (gateIndex + 1 >= instructions.Count) return false;
        var branch = instructions[gateIndex + 1];
        if (!IsConditionalBranch(branch.Code)) return false;
        int success;
        int failure;
        if (branch.Code == OpCodes.Brfalse || branch.Code == OpCodes.Brfalse_S)
        {
            success = branch.NextOffset;
            failure = branch.Targets[0];
        }
        else if (branch.Code == OpCodes.Brtrue || branch.Code == OpCodes.Brtrue_S)
        {
            success = branch.Targets[0];
            failure = branch.NextOffset;
        }
        else return false;

        foreach (var target in targets)
        {
            var calls = instructions.Select((instruction, index) => new { instruction, index })
                .Where(item => item.instruction.Method == target).Select(item => item.index).ToList();
            if (calls.Count == 0) return false;
            foreach (int call in calls)
            {
                if (call < gateIndex
                    || !IsDominatedBy(caller, instructions[gateIndex].Offset, instructions[call].Offset)
                    || !IsReachable(caller, success, offset => offset == instructions[call].Offset, true)
                    || IsReachable(caller, failure, offset => offset == instructions[call].Offset, true)) return false;
            }
        }
        return true;
    }

    private static bool FieldStorePrecedesCall(MethodInfo caller, MethodInfo gate, FieldInfo field,
        MethodInfo target)
    {
        var instructions = DecodeIl(caller);
        var gates = instructions.Where(instruction => instruction.Method == gate).ToList();
        var stores = instructions.Where(instruction => instruction.Code == OpCodes.Stfld
            && instruction.Method == null && ReferenceEquals(ResolveField(caller, instruction), field)).ToList();
        var calls = instructions.Where(instruction => instruction.Method == target).ToList();
        if (gates.Count != 1 || stores.Count == 0 || calls.Count != 1) return false;
        int gateOffset = gates[0].Offset;
        int callOffset = calls[0].Offset;
        for (int i = 1; i < instructions.Count; i++)
        {
            var store = instructions[i];
            if (store.Code != OpCodes.Stfld || store.Method != null
                || !ReferenceEquals(ResolveField(caller, store), field)
                || instructions[i - 1].Code != OpCodes.Ldc_I4_1) continue;
            int storeOffset = store.Offset;
            if (gateOffset < storeOffset && storeOffset < callOffset
                && IsDominatedBy(caller, gateOffset, storeOffset)
                && IsDominatedBy(caller, storeOffset, callOffset)) return true;
        }
        return false;
    }

    private static bool NonRestoringTrueStorePrecedesEveryCall(MethodInfo caller, FieldInfo field,
        MethodInfo target, int restoringParameter)
    {
        var instructions = DecodeIl(caller);
        if (instructions.Count == 0) return false;
        var targetIndices = instructions.Select((instruction, index) => (instruction, index))
            .Where(item => item.instruction.Method == target).Select(item => item.index).ToList();
        if (targetIndices.Count == 0) return false;

        var byOffset = instructions.ToDictionary(instruction => instruction.Offset);
        var states = new byte[instructions.Count];
        var queue = new Queue<int>();
        states[0] = 3;
        queue.Enqueue(0);
        while (queue.Count > 0)
        {
            int index = queue.Dequeue();
            byte outgoing = states[index];
            var instruction = instructions[index];
            if (instruction.Code == OpCodes.Stfld && instruction.Method == null
                && ReferenceEquals(ResolveField(caller, instruction), field))
            {
                outgoing = index > 0 && instructions[index - 1].Code == OpCodes.Ldc_I4_1 ? (byte)1
                    : index > 0 && instructions[index - 1].Code == OpCodes.Ldc_I4_0 ? (byte)2 : (byte)3;
            }
            foreach (int successor in NonRestoringSuccessors(instructions, index, restoringParameter))
            {
                if (!byOffset.ContainsKey(instructions[successor].Offset)) continue;
                byte merged = states[successor] == 0 ? outgoing
                    : states[successor] == outgoing ? states[successor] : (byte)3;
                if (states[successor] == merged) continue;
                states[successor] = merged;
                queue.Enqueue(successor);
            }
        }
        return targetIndices.All(index => states[index] == 1);
    }

    private static IEnumerable<int> NonRestoringSuccessors(List<IlInstruction> instructions, int index,
        int restoringParameter)
    {
        var instruction = instructions[index];
        if (instruction.Code == OpCodes.Ret || instruction.Code == OpCodes.Throw
            || instruction.Code == OpCodes.Rethrow) yield break;
        if (IsConditionalBranch(instruction.Code))
        {
            bool restoringGate = index > 0 && LoadsParameter(instructions[index - 1], restoringParameter);
            bool falseTarget = instruction.Code == OpCodes.Brfalse || instruction.Code == OpCodes.Brfalse_S;
            bool trueTarget = instruction.Code == OpCodes.Brtrue || instruction.Code == OpCodes.Brtrue_S;
            if (restoringGate && (falseTarget || trueTarget))
            {
                int successor = falseTarget ? instructions.FindIndex(
                    candidate => candidate.Offset == instruction.Targets[0]) : index + 1;
                if (successor >= 0 && successor < instructions.Count) yield return successor;
                yield break;
            }
            foreach (int target in instruction.Targets)
            {
                int successor = instructions.FindIndex(candidate => candidate.Offset == target);
                if (successor >= 0) yield return successor;
            }
            if (index + 1 < instructions.Count) yield return index + 1;
            yield break;
        }
        if (IsUnconditionalBranch(instruction.Code))
        {
            foreach (int target in instruction.Targets)
            {
                int successor = instructions.FindIndex(candidate => candidate.Offset == target);
                if (successor >= 0) yield return successor;
            }
            yield break;
        }
        if (index + 1 < instructions.Count) yield return index + 1;
    }

    private static bool LoadsParameter(IlInstruction instruction, int parameter)
    {
        if (instruction.Code == OpCodes.Ldarg_0) return parameter == 0;
        if (instruction.Code == OpCodes.Ldarg_1) return parameter == 1;
        if (instruction.Code == OpCodes.Ldarg_2) return parameter == 2;
        if (instruction.Code == OpCodes.Ldarg_3) return parameter == 3;
        if (instruction.Code == OpCodes.Ldarg_S) return instruction.Operand[0] == parameter;
        return instruction.Code == OpCodes.Ldarg && BitConverter.ToUInt16(instruction.Operand, 0) == parameter;
    }

    private static FieldInfo ResolveField(MethodInfo caller, IlInstruction instruction)
    {
        return caller.Module.ResolveField(BitConverter.ToInt32(instruction.Operand, 0));
    }

    private static bool FalseResultReachesCall(MethodInfo caller, MethodInfo resultCall, MethodInfo targetCall)
    {
        var instructions = DecodeIl(caller);
        int resultIndex = instructions.FindIndex(instruction => instruction.Method == resultCall);
        if (resultIndex < 0 || resultIndex + 1 >= instructions.Count) return false;
        int? resultLocal = GetStoredLocal(instructions[resultIndex + 1].Code,
            instructions[resultIndex + 1].Operand);
        if (!resultLocal.HasValue) return false;
        var targetOffsets = instructions.Where(instruction => instruction.Method == targetCall)
            .Select(instruction => instruction.Offset).ToHashSet();
        if (targetOffsets.Count == 0) return false;
        var byOffset = instructions.ToDictionary(instruction => instruction.Offset);
        var visited = new HashSet<(int Offset, bool Preserved)>();
        var queue = new Queue<(int Offset, bool Preserved)>();
        queue.Enqueue((instructions[resultIndex + 1].NextOffset, true));
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!visited.Add(current) || !byOffset.TryGetValue(current.Offset, out var instruction)) continue;
            bool preserved = current.Preserved;
            if (IsConditionalBranch(instruction.Code))
            {
                if (!preserved) continue;
                int index = instructions.IndexOf(instruction);
                if (index == 0 || GetLoadedLocal(instructions[index - 1].Code,
                    instructions[index - 1].Operand) != resultLocal) return false;
                if (instruction.Code != OpCodes.Brtrue && instruction.Code != OpCodes.Brtrue_S
                    && instruction.Code != OpCodes.Brfalse && instruction.Code != OpCodes.Brfalse_S) return false;
                int failure = instruction.Code == OpCodes.Brtrue || instruction.Code == OpCodes.Brtrue_S
                    ? instruction.NextOffset : instruction.Targets[0];
                return IsReachable(caller, failure, targetOffsets.Contains, true);
            }
            if (IsUnconditionalBranch(instruction.Code))
            {
                foreach (int target in instruction.Targets) queue.Enqueue((target, preserved));
                continue;
            }
            if (instruction.Code == OpCodes.Ret || instruction.Code == OpCodes.Throw
                || instruction.Code == OpCodes.Rethrow) continue;
            if (GetStoredLocal(instruction.Code, instruction.Operand) == resultLocal) preserved = false;
            queue.Enqueue((instruction.NextOffset, preserved));
        }
        return false;
    }

    private static bool CatchHandlerReachesCall(MethodInfo caller, MethodInfo targetCall,
        params MethodInfo[] protectedCalls)
    {
        var body = caller?.GetMethodBody();
        if (body == null || protectedCalls.Length == 0) return false;
        var instructions = DecodeIl(caller);
        var targetOffsets = instructions.Where(instruction => instruction.Method == targetCall)
            .Select(instruction => instruction.Offset).ToList();
        if (targetOffsets.Count == 0) return false;
        var protectedOffsets = new List<int>();
        foreach (var protectedCall in protectedCalls)
        {
            var offsets = instructions.Where(instruction => instruction.Method == protectedCall)
                .Select(instruction => instruction.Offset).ToList();
            if (offsets.Count == 0) return false;
            protectedOffsets.AddRange(offsets);
        }
        foreach (var clause in body.ExceptionHandlingClauses)
        {
            if (clause.Flags != ExceptionHandlingClauseOptions.Clause
                || protectedOffsets.Any(offset => offset < clause.TryOffset
                    || offset >= clause.TryOffset + clause.TryLength)) continue;
            if (!targetOffsets.Any(offset => offset >= clause.HandlerOffset
                    && offset < clause.HandlerOffset + clause.HandlerLength)) continue;
            if (IsReachable(caller, clause.HandlerOffset, targetOffsets.Contains, true)) return true;
        }
        return false;
    }

    private static bool IsDominatedBy(MethodInfo caller, int dominatorOffset, int targetOffset)
    {
        return IsReachable(caller, 0, offset => offset == targetOffset, true)
            && !IsReachable(caller, 0, offset => offset == targetOffset, true, dominatorOffset);
    }

    private static bool IsReachable(MethodInfo caller, int start, Predicate<int> target, bool includeExceptionEdges,
        int? excludedOffset = null)
    {
        var instructions = DecodeIl(caller);
        var byOffset = instructions.ToDictionary(instruction => instruction.Offset);
        int methodEnd = instructions[instructions.Count - 1].NextOffset;
        var clauses = includeExceptionEdges ? caller.GetMethodBody()?.ExceptionHandlingClauses : null;
        var visited = new HashSet<int>();
        var queue = new Queue<int>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            int offset = queue.Dequeue();
            if (offset == excludedOffset) continue;
            if (!visited.Add(offset) || !byOffset.TryGetValue(offset, out var instruction)) continue;
            if (target(offset)) return true;
            if (instruction.Targets.Length > 0)
            {
                foreach (int branchTarget in instruction.Targets) queue.Enqueue(branchTarget);
                if (!IsUnconditionalBranch(instruction.Code)) queue.Enqueue(instruction.NextOffset);
            }
            else if (instruction.Code != OpCodes.Ret && instruction.Code != OpCodes.Throw
                && instruction.Code != OpCodes.Rethrow && instruction.NextOffset < methodEnd)
            {
                queue.Enqueue(instruction.NextOffset);
            }
            if (clauses != null)
            {
                foreach (var clause in clauses)
                {
                    if (offset >= clause.TryOffset && offset < clause.TryOffset + clause.TryLength)
                        queue.Enqueue(clause.HandlerOffset);
                }
            }
        }
        return false;
    }

    private static bool IsConditionalBranch(OpCode code)
    {
        return code == OpCodes.Brfalse || code == OpCodes.Brfalse_S || code == OpCodes.Brtrue || code == OpCodes.Brtrue_S
            || code == OpCodes.Beq || code == OpCodes.Beq_S || code == OpCodes.Bne_Un || code == OpCodes.Bne_Un_S
            || code == OpCodes.Bge || code == OpCodes.Bge_S || code == OpCodes.Bge_Un || code == OpCodes.Bge_Un_S
            || code == OpCodes.Bgt || code == OpCodes.Bgt_S || code == OpCodes.Bgt_Un || code == OpCodes.Bgt_Un_S
            || code == OpCodes.Ble || code == OpCodes.Ble_S || code == OpCodes.Ble_Un || code == OpCodes.Ble_Un_S
            || code == OpCodes.Blt || code == OpCodes.Blt_S || code == OpCodes.Blt_Un || code == OpCodes.Blt_Un_S;
    }

    private static bool IsUnconditionalBranch(OpCode code)
    {
        return code == OpCodes.Br || code == OpCodes.Br_S || code == OpCodes.Switch
            || code == OpCodes.Leave || code == OpCodes.Leave_S;
    }

    private static int? GetStoredLocal(OpCode code, byte[] operand)
    {
        if (code == OpCodes.Stloc_S) return operand[0];
        if (code == OpCodes.Stloc) return BitConverter.ToUInt16(operand, 0);
        if (code == OpCodes.Stloc_0) return 0;
        if (code == OpCodes.Stloc_1) return 1;
        if (code == OpCodes.Stloc_2) return 2;
        if (code == OpCodes.Stloc_3) return 3;
        return null;
    }

    private static int? GetLoadedLocal(OpCode code, byte[] operand)
    {
        if (code == OpCodes.Ldloc_S) return operand[0];
        if (code == OpCodes.Ldloc) return BitConverter.ToUInt16(operand, 0);
        if (code == OpCodes.Ldloc_0) return 0;
        if (code == OpCodes.Ldloc_1) return 1;
        if (code == OpCodes.Ldloc_2) return 2;
        if (code == OpCodes.Ldloc_3) return 3;
        return null;
    }

    private sealed class IlInstruction
    {
        internal int Offset;
        internal int NextOffset;
        internal OpCode Code;
        internal byte[] Operand = Array.Empty<byte>();
        internal int[] Targets = Array.Empty<int>();
        internal MethodBase Method;
    }

    private static List<IlInstruction> DecodeIl(MethodInfo caller)
    {
        var result = new List<IlInstruction>();
        if (caller == null) return result;
        byte[] il = caller.GetMethodBody()?.GetILAsByteArray();
        if (il == null) return result;
        int index = 0;
        while (index < il.Length)
        {
            var instruction = new IlInstruction { Offset = index };
            ushort value = il[index++];
            if (value == 0xfe) value = (ushort)(0xfe00 | il[index++]);
            if (!IlOpcodes.TryGetValue(unchecked((short)value), out var code))
                throw new InvalidOperationException($"Unknown IL opcode 0x{value:X} in {caller.Name}");
            instruction.Code = code;
            int operandIndex = index;
            switch (code.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineBrTarget:
                    instruction.Targets = new[] { index + 1 + (sbyte)il[index] };
                    index++;
                    break;
                case OperandType.InlineBrTarget:
                    instruction.Targets = new[] { index + 4 + BitConverter.ToInt32(il, index) };
                    index += 4;
                    break;
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    index++;
                    break;
                case OperandType.InlineVar:
                    index += 2;
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    index += 8;
                    break;
                case OperandType.ShortInlineR:
                    index += 4;
                    break;
                case OperandType.InlineSwitch:
                    int count = BitConverter.ToInt32(il, index);
                    int baseOffset = index + 4 + count * 4;
                    instruction.Targets = new int[count];
                    for (int i = 0; i < count; i++)
                        instruction.Targets[i] = baseOffset + BitConverter.ToInt32(il, index + 4 + i * 4);
                    index = baseOffset;
                    break;
                default:
                    if (code == OpCodes.Call || code == OpCodes.Callvirt || code == OpCodes.Newobj)
                        instruction.Method = caller.Module.ResolveMethod(BitConverter.ToInt32(il, index));
                    index += 4;
                    break;
            }
            instruction.Operand = il.Skip(operandIndex).Take(index - operandIndex).ToArray();
            instruction.NextOffset = index;
            result.Add(instruction);
        }
        return result;
    }

    private static Dictionary<short, OpCode> CreateIlOpcodes()
    {
        var result = new Dictionary<short, OpCode>();
        foreach (var field in typeof(OpCodes).GetFields(Static))
        {
            if (field.FieldType == typeof(OpCode))
            {
                var code = (OpCode)field.GetValue(null);
                result[unchecked((short)code.Value)] = code;
            }
        }
        return result;
    }

    private static void SetProbeProperty(object target, string name, object value)
    {
        var property = target.GetType().GetProperty(name, Instance);
        if (property?.SetMethod != null) property.SetValue(target, value);
        else
        {
            var directField = target.GetType().GetField(name, Instance);
            if (directField != null)
            {
                directField.SetValue(target, value);
                return;
            }
            string backingName = $"<{name}>k__BackingField";
            var field = target.GetType().GetField(backingName, Instance)
                ?? target.GetType().GetField("_" + char.ToLowerInvariant(name[0]) + name.Substring(1), Instance);
            if (field == null) throw new MissingFieldException(target.GetType().FullName, backingName);
            field.SetValue(target, value);
        }
    }

    private static Func<T> CreateProbeGetter<T>(object value) => () => (T)value;

#if SOURCE_HOSTED
    private sealed class ProbeCharacterController : System.Runtime.Remoting.Proxies.RealProxy
    {
        private UnityEngine.Vector3 _center = new UnityEngine.Vector3(0f, 0.8f, 0f);
        private float _height = 1.6f;
        private float _skinWidth = 0.08f;
        internal bool ThrowOnCenter;
        internal float Height => _height;
        internal UnityEngine.Vector3 Center => _center;

        internal ProbeCharacterController(Type controllerType) : base(controllerType) { }

        public override System.Runtime.Remoting.Messaging.IMessage Invoke(
            System.Runtime.Remoting.Messaging.IMessage message)
        {
            var call = (System.Runtime.Remoting.Messaging.IMethodCallMessage)message;
            object result = null;
            switch (call.MethodName)
            {
                case "get_center": result = _center; break;
                case "set_center":
                    _center = (UnityEngine.Vector3)call.Args[0];
                    if (ThrowOnCenter) throw new InvalidOperationException("controller center write failed");
                    break;
                case "get_height": result = _height; break;
                case "set_height": _height = (float)call.Args[0]; break;
                case "get_skinWidth": result = _skinWidth; break;
                case "set_skinWidth": _skinWidth = (float)call.Args[0]; break;
            }
            return new System.Runtime.Remoting.Messaging.ReturnMessage(
                result, Array.Empty<object>(), 0, null, call);
        }
    }
#endif

#if SOURCE_HOSTED
    private sealed class ProbeMovementContext : EFT.MovementContext
    {
        public override bool CanStandAt(float height) => true;
    }

    private sealed class ProbeBotMover : BotMover
    {
        internal bool FailWrites = true;
        internal bool ThrowAfterWrite;
        internal float? AppliedTargetPose;
        internal int WriteAttempts;
        internal int AppliedWrites;
        internal int FailedWrites;

        internal ProbeBotMover() : base(null, null, null) { }

        public override void SetPose(float targetPose)
        {
            WriteAttempts++;
            if (!ThrowAfterWrite)
            {
                TargetPose = AppliedTargetPose ?? targetPose;
                AppliedWrites++;
            }
            if (FailWrites)
            {
                FailedWrites++;
                throw new InvalidOperationException("native pose write failed");
            }
        }

        public override bool CheckCornerIndexByReachDist(float distCur, UnityEngine.Vector3 position) => false;
        public override void SetLastContex(float remainDist, UnityEngine.Vector3 directionMove, UnityEngine.Vector3 targetPos) { }
        public override bool CheckIsOnPoint(UnityEngine.Vector3 position) => false;
    }
#endif

    private static object CreateConcreteProbeObject(Type type)
    {
        if (!type.IsAbstract) return CreateUninitialized(type);
        Type[] candidates;
        try { candidates = type.Assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { candidates = ex.Types; }
        foreach (var candidate in candidates)
        {
            if (candidate != null && !candidate.IsAbstract && type.IsAssignableFrom(candidate))
                return CreateUninitialized(candidate);
        }
        throw new InvalidOperationException($"No concrete probe type for {type.FullName}");
    }

    private static object CreateUninitialized(Type type)
    {
#if SOURCE_HOSTED
        return FormatterServices.GetUninitializedObject(type);
#else
        return RuntimeHelpers.GetUninitializedObject(type);
#endif
    }

    private static void Skip(string name)
    {
        _skipped++;
        Console.WriteLine($"[SKIP] {name}");
    }

    private static void Check(string name, bool ok)
    {
        Console.WriteLine($"[{(ok ? "OK" : "FAIL")}] {name}");
        if (!ok) _failed++;
    }
}
