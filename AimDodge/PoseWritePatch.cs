using System;
using System.Collections.Generic;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace AimDodge;

internal static class PoseWriteGuard
{
    [ThreadStatic]
    internal static bool Active;

    internal static Scope Enter() => new(Active);

    internal readonly struct Scope : IDisposable
    {
        private readonly bool _previous;

        internal Scope(bool previous)
        {
            _previous = previous;
            Active = true;
        }

        public void Dispose() => Active = _previous;
    }
}

internal static class PhysicalSprintCallGuard
{
    [ThreadStatic] private static List<Player> _players;
    [ThreadStatic] private static List<bool> _preserveIntent;

    internal static int Before(Player player, bool preserveIntent)
    {
        _players ??= new List<Player>();
        _preserveIntent ??= new List<bool>();
        int token = _players.Count + 1;
        _players.Add(player);
        _preserveIntent.Add(preserveIntent);
        return token;
    }

    internal static void After(int token)
    {
        if (token <= 0 || _players == null || token > _players.Count) return;
        int index = token - 1;
        _players.RemoveAt(index);
        _preserveIntent.RemoveAt(index);
    }

    internal static bool IsNested(Player player)
    {
        if (_players == null) return false;
        for (int i = 0; i < _players.Count; i++)
        {
            if (_preserveIntent[i] && ReferenceEquals(_players[i], player)) return true;
        }
        return false;
    }
}

internal static class SainPoseEchoGuard
{
    [ThreadStatic] private static int _depth;

    internal static void Enter()
    {
        _depth++;
    }

    internal static void Exit()
    {
        if (_depth > 0) _depth--;
    }

    internal static bool Active => _depth > 0;
}

[HarmonyPatch]
internal static class PoseWritePatch
{
    private static readonly AccessTools.FieldRef<MovementContext, Player> MovementContextPlayer =
        AccessTools.FieldRefAccess<MovementContext, Player>("_player");

    [HarmonyPrefix]
    internal static void BeforeBotMoverSetPose(BotMover __instance, float targetPose)
    {
        if (!PoseWriteGuard.Active)
            AimDodgeRuntime.NoteExternalVanillaPose(__instance._owner, targetPose, SainPoseEchoGuard.Active);
    }

    [HarmonyPrefix]
    internal static void BeforeBotOwnerSprint(BotOwner __instance, bool val, bool withDebugCallback)
    {
        if (!PoseWriteGuard.Active && val)
            AimDodgeRuntime.NoteExternalBotSprint(__instance);
    }

    [HarmonyPrefix]
    internal static void BeforeBotMoverSprint(BotMover __instance, ref bool val)
    {
        if (!PoseWriteGuard.Active)
            AimDodgeRuntime.SuppressExternalMoverSprint(__instance._player, ref val);
    }

    [HarmonyPrefix]
    internal static void BeforePlayerEnableSprint(Player __instance, ref bool enable, ref int __state)
    {
        bool requested = enable;
        bool preserved = false;
        if (!PoseWriteGuard.Active && __instance?.AIData?.BotOwner != null)
        {
            AimDodgeRuntime.SuppressExternalPhysicalSprint(__instance, ref enable);
            preserved = requested && !enable;
        }
        __state = PhysicalSprintCallGuard.Before(__instance, preserved);
    }

    [HarmonyFinalizer]
    internal static void FinalizePlayerEnableSprint(int __state)
    {
        PhysicalSprintCallGuard.After(__state);
    }

    [HarmonyPrefix]
    internal static void BeforeMovementContextEnableSprint(MovementContext __instance, ref bool enable)
    {
        if (!PoseWriteGuard.Active)
        {
            var player = GetPlayer(__instance);
            AimDodgeRuntime.SuppressExternalPhysicalSprint(player, ref enable,
                PhysicalSprintCallGuard.IsNested(player));
        }
    }

    [HarmonyPrefix]
    internal static void BeforeMovementContextSetPoseLevel(MovementContext __instance, float poseLevel, ref bool force)
    {
        if (!PoseWriteGuard.Active)
            AimDodgeRuntime.SmoothExternalPhysicalPose(GetPlayer(__instance), ref force);
    }

    [HarmonyPrefix]
    internal static void BeforeMovementContextSetTilt(MovementContext __instance, ref float tilt, ref bool force)
    {
        if (!PoseWriteGuard.Active)
        {
            var player = GetPlayer(__instance);
            AimDodgeRuntime.SmoothExternalTilt(player, ref tilt, ref force);
            FikaAdapter.OverrideClientSnapshotTilt(player, ref tilt);
        }
    }

    [HarmonyPostfix]
    internal static void AfterMovementContextSetPoseLevel(MovementContext __instance, float poseLevel, bool force)
    {
        if (PoseWriteGuard.Active) return;
        var player = MovementContextPlayer(__instance);
        AimDodgeRuntime.EnforceActivePhysicalPose(player);
        FikaAdapter.ObserveClientSnapshotPose(player, poseLevel);
        FikaAdapter.EnforceClientPredictedPose(player);
    }

    [HarmonyPrefix]
    internal static void BeforeFirearmControllerInitiateShot(Player.FirearmController __instance, IWeapon weapon,
        Ammo ammo, Vector3 shotPosition, Vector3 shotDirection, Vector3 fireportPosition,
        int chamberIndex, float overheat)
    {
        var player = __instance?._player;
        if (player == null || player.IsAI || ammo == null || ammo.InitialSpeed <= 0f)
            return;
        if (player.IsYourPlayer)
        {
            AimDodgeRuntime.OnLocalPlayerShot(player, ammo, shotPosition, shotDirection);
            FikaAdapter.NotifyClientLocalShot(player, ammo, shotPosition, shotDirection);
        }
        else if (FikaAdapter.IsAuthority)
            AimDodgeRuntime.OnRemotePlayerShot(player, ammo, shotPosition, shotDirection);
    }

    [HarmonyPrefix]
    internal static void BeforeMovementContextSmoothPoseLevel(MovementContext __instance, ref float deltaTime)
    {
        deltaTime *= AimDodgeRuntime.GetPoseAnimationMultiplier(MovementContextPlayer(__instance));
    }

    [HarmonyPrefix]
    internal static void BeforeMovementContextSmoothTilt(MovementContext __instance, ref float deltaTime)
    {
        deltaTime *= AimDodgeRuntime.GetLeanAnimationMultiplier(MovementContextPlayer(__instance));
    }

    internal static Player GetPlayer(MovementContext context) => MovementContextPlayer(context);
}

[HarmonyPatch]
internal static class SainPoseWritePatch
{
    [HarmonyPrefix]
    internal static void BeforeMoverSetTargetPose(object __instance, float pose)
    {
        if (!PoseWriteGuard.Active)
            SainApi.NoteExternalTargetPose(__instance, pose);
    }

    [HarmonyPrefix]
    internal static void BeforeSetPlayerPoseLevel(object __instance, float value, ref bool __state)
    {
        __state = true;
        SainPoseEchoGuard.Enter();
    }

    [HarmonyFinalizer]
    internal static void FinalizeSetPlayerPoseLevel(bool __state)
    {
        if (__state) SainPoseEchoGuard.Exit();
    }
}
