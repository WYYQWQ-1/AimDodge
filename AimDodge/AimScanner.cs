using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace AimDodge;

internal static class AimScanner
{
    private const int MaxHits = 32;
    private const float TrackedTargetRadius = 0.18f;
    private static readonly int AimMask = LayerMask.GetMask(
        "HitCollider", "HighPolyCollider", "TransparentCollider", "Water", "Terrain");
    private static readonly RaycastHit[] Hits = new RaycastHit[MaxHits];
    private static readonly RaycastHitDistanceComparer HitComparer = new();
    private static int _cameraId;
    private static int _cameraFrame;
    private static Quaternion _previousCameraRotation;
    private static float _previousCameraAt;
    private static float _cameraYawSpeed;

    internal static Camera GetCamera(Player localPlayer)
    {
        var camera = Camera.main;
        if (camera == null && localPlayer != null) camera = localPlayer.GetComponentInChildren<Camera>(true);
        return camera;
    }

    internal static AimObservation? FindLocalPlayerTarget(Player localPlayer, Camera camera)
    {
        if (camera == null || localPlayer == null) return null;

        var ray = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        int count = Physics.RaycastNonAlloc(ray, Hits, Plugin.Instance.MaxDistance, AimMask, QueryTriggerInteraction.Ignore);
        if (count >= MaxHits) return null;
        Array.Sort(Hits, 0, count, HitComparer);

        for (int i = 0; i < count; i++)
        {
            var collider = Hits[i].collider;
            if (collider == null) continue;
            var player = collider.GetComponentInParent<Player>();
            if (ReferenceEquals(player, localPlayer) || collider.transform.IsChildOf(localPlayer.gameObject.transform)) continue;

            var bot = collider.GetComponentInParent<BotOwner>();
            if (bot == null && player != null) bot = player.GetComponent<BotOwner>();
            if (bot == null) return null;
            var botPlayer = bot.GetPlayer;
            var bodyPart = collider.GetComponentInParent<BodyPartCollider>();
            if (bot.IsDead || botPlayer == null) return null;
            if (bodyPart == null) continue;
            var region = Classify(bodyPart, botPlayer, Hits[i].point);
            var liveAnchor = GetAnchor(region, bodyPart, botPlayer);
            if (!TryCalculateOffset(camera, liveAnchor, out var liveOffset)) return null;
            var referenceAnchor = GetReferenceAnchor(botPlayer);
            var viewport = camera.WorldToViewportPoint(referenceAnchor);
            if (viewport.z <= 0f) return null;
            var offset = DodgePolicy.CalculateScreenOffset(viewport.x, viewport.y);
            return CreateObservation(camera, bot, region, bodyPart, offset, liveOffset, botPlayer);
        }

        return null;
    }

    internal static AimObservation? FindHumanAimTarget(Player shooter, Vector3 origin,
        Quaternion rotation, float yawSpeed)
    {
        if (shooter == null) return null;
        var direction = rotation * Vector3.forward;
        if (direction.sqrMagnitude <= 0.000001f) return null;
        int count = Physics.RaycastNonAlloc(origin, direction, Hits, Plugin.Instance.MaxDistance,
            AimMask, QueryTriggerInteraction.Ignore);
        if (count >= MaxHits) return null;
        Array.Sort(Hits, 0, count, HitComparer);
        for (int i = 0; i < count; i++)
        {
            var collider = Hits[i].collider;
            if (collider == null) continue;
            var player = collider.GetComponentInParent<Player>();
            if (ReferenceEquals(player, shooter) || collider.transform.IsChildOf(shooter.gameObject.transform))
                continue;
            var bot = collider.GetComponentInParent<BotOwner>();
            if (bot == null && player != null) bot = player.GetComponent<BotOwner>();
            if (bot == null) return null;
            var botPlayer = bot.GetPlayer;
            if (bot.IsDead || botPlayer == null) return null;
            var bodyPart = collider.GetComponentInParent<BodyPartCollider>();
            if (bodyPart == null) continue;
            var region = Classify(bodyPart, botPlayer, Hits[i].point);
            if (TryCreateHitObservation(null, shooter, origin, rotation, yawSpeed, bot, region,
                    bodyPart, botPlayer, out var observation)) return observation;
        }
        return null;
    }

    internal static AimObservation? FindHumanFireTarget(Player shooter, Vector3 shotPosition,
        Vector3 shotDirection)
    {
        if (shooter == null || shotDirection.sqrMagnitude <= 0.000001f) return null;
        var rotation = Quaternion.LookRotation(shotDirection);
        if (TryFindDirectFireTarget(shooter, null, shotPosition, shotDirection, out var direct,
                out bool resolved, shotPosition, rotation, 0f)) return direct;
        if (resolved) return null;
        if (FindNearShotTarget(shooter, null, shotPosition, shotDirection, out var nearTarget,
                out bool nearResolved, shotPosition, rotation)) return nearTarget;
        return null;
    }

    internal static bool TryFindClientAimTarget(Player localPlayer, Camera camera, Func<Player, bool> targetFilter,
        out Player targetPlayer, out AimObservation observation)
    {
        targetPlayer = null;
        observation = default;
        if (camera == null || localPlayer == null || targetFilter == null) return false;
        var ray = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        int count = Physics.RaycastNonAlloc(ray, Hits, Plugin.Instance.MaxDistance, AimMask, QueryTriggerInteraction.Ignore);
        if (count >= MaxHits) return false;
        Array.Sort(Hits, 0, count, HitComparer);
        for (int i = 0; i < count; i++)
        {
            var collider = Hits[i].collider;
            if (collider == null) continue;
            var player = collider.GetComponentInParent<Player>();
            if (player == null || ReferenceEquals(player, localPlayer)
                || collider.transform.IsChildOf(localPlayer.gameObject.transform)) continue;
            if (!targetFilter(player)) return false;
            var bodyPart = collider.GetComponentInParent<BodyPartCollider>();
            var region = bodyPart != null ? Classify(bodyPart, player, Hits[i].point)
                : ClassifyByBone(player, Hits[i].point);
            var liveAnchor = bodyPart != null ? GetAnchor(region, bodyPart, player) : GetReferenceAnchor(player);
            if (!TryCalculateOffset(camera, liveAnchor, out var liveOffset)) return false;
            var referenceAnchor = GetReferenceAnchor(player);
            var viewport = camera.WorldToViewportPoint(referenceAnchor);
            if (viewport.z <= 0f) return false;
            var offset = DodgePolicy.CalculateScreenOffset(viewport.x, viewport.y);
            var anchor = bodyPart?.BodyPartType ?? RegionBodyPart(region);
            targetPlayer = player;
            observation = CreateObservation(camera, null, region, anchor, liveAnchor,
                offset, liveOffset, player, false);
            return true;
        }
        return false;
    }

    internal static bool TryFindClientFireTarget(Player localPlayer, Camera camera, Vector3 shotPosition,
        Vector3 shotDirection, Func<Player, bool> targetFilter, out Player targetPlayer, out AimObservation observation)
    {
        targetPlayer = null;
        observation = default;
        if (localPlayer == null || targetFilter == null || shotDirection.sqrMagnitude <= 0.000001f) return false;
        int count = Physics.RaycastNonAlloc(shotPosition, shotDirection, Hits, Plugin.Instance.MaxDistance,
            AimMask, QueryTriggerInteraction.Ignore);
        if (count >= MaxHits) return false;
        Array.Sort(Hits, 0, count, HitComparer);
        for (int i = 0; i < count; i++)
        {
            var collider = Hits[i].collider;
            if (collider == null) continue;
            var player = collider.GetComponentInParent<Player>();
            if (player == null) return false;
            if (ReferenceEquals(player, localPlayer) || collider.transform.IsChildOf(localPlayer.gameObject.transform))
                continue;
            if (!targetFilter(player)) return false;
            var bodyPart = collider.GetComponentInParent<BodyPartCollider>();
            var region = bodyPart != null ? Classify(bodyPart, player, Hits[i].point)
                : ClassifyByBone(player, Hits[i].point);
            var liveAnchor = bodyPart != null ? GetAnchor(region, bodyPart, player) : GetReferenceAnchor(player);
            var referenceAnchor = GetReferenceAnchor(player);
            ScreenOffset offset;
            ScreenOffset liveOffset;
            if (camera != null)
            {
                if (!TryCalculateOffset(camera, liveAnchor, out liveOffset)) return false;
                var viewport = camera.WorldToViewportPoint(referenceAnchor);
                if (viewport.z <= 0f) return false;
                offset = DodgePolicy.CalculateScreenOffset(viewport.x, viewport.y);
            }
            else
            {
                var rotation = Quaternion.LookRotation(shotDirection);
                if (!TryCalculateRayOffset(shotPosition, rotation, referenceAnchor, out offset)
                    || !TryCalculateRayOffset(shotPosition, rotation, liveAnchor, out liveOffset)) return false;
            }
            var anchor = bodyPart?.BodyPartType ?? RegionBodyPart(region);
            targetPlayer = player;
            observation = CreateObservation(camera, null, region, anchor, liveAnchor, offset, liveOffset,
                player, false);
            return true;
        }
        return false;
    }

    internal static AimObservation? FindViewAimTarget(Player shooter, RemoteAimView view)
    {
        if (shooter == null) return null;
        var forward = view.Forward;
        if (forward.sqrMagnitude <= 0.000001f) return null;
        int count = Physics.RaycastNonAlloc(view.Origin, forward, Hits, Plugin.Instance.MaxDistance,
            AimMask, QueryTriggerInteraction.Ignore);
        if (count >= MaxHits) return null;
        Array.Sort(Hits, 0, count, HitComparer);
        for (int i = 0; i < count; i++)
        {
            var collider = Hits[i].collider;
            if (collider == null) continue;
            var player = collider.GetComponentInParent<Player>();
            if (ReferenceEquals(player, shooter) || collider.transform.IsChildOf(shooter.gameObject.transform))
                continue;
            var bot = collider.GetComponentInParent<BotOwner>();
            if (bot == null && player != null) bot = player.GetComponent<BotOwner>();
            if (bot == null) return null;
            var botPlayer = bot.GetPlayer;
            if (bot.IsDead || botPlayer == null) return null;
            var bodyPart = collider.GetComponentInParent<BodyPartCollider>();
            if (bodyPart == null) continue;
            var region = Classify(bodyPart, botPlayer, Hits[i].point);
            var liveAnchor = GetAnchor(region, bodyPart, botPlayer);
            if (!TryViewOffset(view, liveAnchor, out var liveOffset)) return null;
            var referenceAnchor = GetReferenceAnchor(botPlayer);
            if (!TryViewOffset(view, referenceAnchor, out var viewportOffset)) return null;
            return CreateObservation(null, bot, region, bodyPart, viewportOffset, liveOffset, botPlayer,
                false, view.YawSpeed);
        }
        return null;
    }

    internal static AimObservation? FindViewTrackedTarget(BotOwner bot, Player shooter, RemoteAimView view)
    {
        var player = bot?.GetPlayer;
        if (shooter == null || bot == null || bot.IsDead || player == null) return null;

        var bones = player.PlayerBones;
        AimObservation? best = null;
        float bestDistance = TrackedTargetRadius * TrackedTargetRadius;
        TryTrackViewAnchor(view, bot, player, bones?.Head, shooter, ref best, ref bestDistance);
        TryTrackViewAnchor(view, bot, player, bones?.Ribcage, shooter, ref best, ref bestDistance);
        TryTrackViewAnchor(view, bot, player, bones?.Pelvis, shooter, ref best, ref bestDistance);
        return best;
    }

    private static void TryTrackViewAnchor(RemoteAimView view, BotOwner bot, Player player, BifacialTransform anchor,
        Player shooter, ref AimObservation? best, ref float bestDistance)
    {
        if (anchor?.Original == null) return;
        var position = anchor.position;
        if (Vector3.Distance(view.Origin, position) > Plugin.Instance.MaxDistance) return;
        if (!view.TryWorldToViewport(position, out var viewport) || viewport.z <= 0f) return;
        var offset = DodgePolicy.CalculateScreenOffset(viewport.x, viewport.y);
        float screenDistance = offset.X * offset.X + offset.Y * offset.Y;
        if (screenDistance >= bestDistance
            || !TryFindBodyHit(view.Origin, position, bot, shooter, out var bodyPart, out var hitPoint)) return;
        var region = Classify(bodyPart, player, hitPoint);
        var regionAnchor = GetAnchor(region, bodyPart, player);
        if (!view.TryWorldToViewport(regionAnchor, out var regionViewport) || regionViewport.z <= 0f) return;
        var liveOffset = DodgePolicy.CalculateScreenOffset(regionViewport.x, regionViewport.y);
        float regionDistance = liveOffset.X * liveOffset.X + liveOffset.Y * liveOffset.Y;
        if (regionDistance >= TrackedTargetRadius * TrackedTargetRadius || regionDistance >= bestDistance) return;
        var referenceAnchor = GetReferenceAnchor(player);
        if (!TryViewOffset(view, referenceAnchor, out var referenceOffset)) return;
        best = CreateObservation(null, bot, region, bodyPart, referenceOffset, liveOffset, player, true,
            view.YawSpeed);
        bestDistance = regionDistance;
    }

    internal static AimObservation? FindViewFireTarget(Player shooter, RemoteAimView view,
        Vector3 shotPosition, Vector3 shotDirection)
    {
        if (shooter == null || shotDirection.sqrMagnitude <= 0.000001f) return null;
        var rotation = Quaternion.LookRotation(shotDirection);
        if (TryFindDirectFireTarget(shooter, null, shotPosition, shotDirection, out var direct,
                out bool resolved, shotPosition, rotation, view.YawSpeed, view)) return direct;
        if (resolved) return null;
        if (FindNearShotTarget(shooter, null, shotPosition, shotDirection, out var nearTarget,
                out bool nearResolved, shotPosition, rotation, view)) return nearTarget;
        if (!FireTargetGeometry.AllowsCrosshairFallback(resolved, nearResolved)) return null;
        return FindViewAimTarget(shooter, view);
    }

    internal static AimObservation? FindFireTarget(Player localPlayer, Camera camera,
        Vector3 shotPosition, Vector3 shotDirection)
    {
        if (localPlayer == null || camera == null) return null;
        if (TryFindDirectFireTarget(localPlayer, camera, shotPosition, shotDirection,
                out var direct, out bool resolved)) return direct;
        if (resolved) return null;
        if (FindNearShotTarget(localPlayer, camera, shotPosition, shotDirection,
                out AimObservation? nearTarget, out bool nearResolved)) return nearTarget;
        return FireTargetGeometry.AllowsCrosshairFallback(resolved, nearResolved)
            ? FindLocalPlayerTarget(localPlayer, camera) : null;
    }

    private static bool TryFindDirectFireTarget(Player localPlayer, Camera camera,
        Vector3 shotPosition, Vector3 shotDirection, out AimObservation? observation,
        out bool resolved, Vector3? rayOrigin = null, Quaternion? rayRotation = null,
        float yawSpeed = 0f, RemoteAimView? view = null)
    {
        observation = null;
        resolved = false;
        if (shotDirection.sqrMagnitude <= 0.000001f) return false;
        int count = Physics.RaycastNonAlloc(shotPosition, shotDirection, Hits,
            Plugin.Instance.MaxDistance, AimMask, QueryTriggerInteraction.Ignore);
        if (count >= MaxHits)
        {
            resolved = true;
            return false;
        }
        Array.Sort(Hits, 0, count, HitComparer);
        for (int i = 0; i < count; i++)
        {
            var collider = Hits[i].collider;
            if (collider == null) continue;
            var player = collider.GetComponentInParent<Player>();
            if (ReferenceEquals(player, localPlayer) || collider.transform.IsChildOf(localPlayer.gameObject.transform)) continue;
            var bot = collider.GetComponentInParent<BotOwner>();
            if (bot == null && player != null) bot = player.GetComponent<BotOwner>();
            resolved = true;
            if (bot == null) return false;
            var botPlayer = bot.GetPlayer;
            if (bot.IsDead || botPlayer == null) return false;
            var bodyPart = collider.GetComponentInParent<BodyPartCollider>();
            var region = bodyPart != null ? Classify(bodyPart, botPlayer, Hits[i].point) : ClassifyByBone(botPlayer, Hits[i].point);
            return TryCreateHitObservation(camera, localPlayer, rayOrigin, rayRotation, yawSpeed,
                bot, region, bodyPart, botPlayer, out observation, view);
        }
        return false;
    }

    private readonly struct FireTargetCandidate
    {
        internal FireTargetCandidate(BotOwner bot, Player player, Vector3 anchor,
            float distance, float score)
        {
            Bot = bot;
            Player = player;
            Anchor = anchor;
            Distance = distance;
            Score = score;
        }

        internal BotOwner Bot { get; }
        internal Player Player { get; }
        internal Vector3 Anchor { get; }
        internal float Distance { get; }
        internal float Score { get; }
    }

    private static bool FindNearShotTarget(Player localPlayer, Camera camera,
        Vector3 shotPosition, Vector3 shotDirection, out AimObservation? observation,
        out bool resolved, Vector3? rayOrigin = null, Quaternion? rayRotation = null,
        RemoteAimView? view = null)
    {
        observation = null;
        resolved = false;
        var world = Singleton<GameWorld>.Instance;
        if (world?.AllAlivePlayersList == null) return false;
        var candidates = new List<FireTargetCandidate>();
        foreach (var player in world.AllAlivePlayersList)
        {
            if (player == null || ReferenceEquals(player, localPlayer) || !player.IsAI
                || player.ActiveHealthController?.IsAlive != true) continue;
            var bot = player.AIData?.BotOwner;
            if (bot == null || bot.IsDead || !BotCompatibility.IsCompatible(bot)) continue;
            var bones = player.PlayerBones;
            if (bones == null) continue;
            TryScoreFireAnchor(shotPosition, shotDirection, bones.Head,
                0.24f, bot, player, candidates);
            TryScoreFireAnchor(shotPosition, shotDirection, bones.Ribcage,
                0.62f, bot, player, candidates);
            TryScoreFireAnchor(shotPosition, shotDirection, bones.Pelvis,
                0.52f, bot, player, candidates);
        }

        resolved = candidates.Count > 0;
        candidates.Sort((left, right) =>
        {
            int scoreOrder = left.Score.CompareTo(right.Score);
            return scoreOrder != 0 ? scoreOrder : left.Distance.CompareTo(right.Distance);
        });
        foreach (var candidate in candidates)
        {
            if (!TryFindBodyHit(shotPosition, candidate.Anchor, candidate.Bot, localPlayer,
                    out var bodyPart, out var hitPoint)) continue;
            var region = Classify(bodyPart, candidate.Player, hitPoint);
            if (TryCreateHitObservation(camera, localPlayer, rayOrigin, rayRotation, 0f,
                    candidate.Bot, region, bodyPart, candidate.Player, out var candidateObservation, view))
            {
                observation = candidateObservation;
                return true;
            }
        }
        return false;
    }

    private static void TryScoreFireAnchor(Vector3 shotPosition, Vector3 shotDirection,
        BifacialTransform anchor, float radius, BotOwner bot, Player player,
        List<FireTargetCandidate> candidates)
    {
        if (anchor?.Original == null) return;
        var position = anchor.position;
        if (!FireTargetGeometry.TryScore(shotPosition, shotDirection, position,
                radius, Plugin.Instance.MaxDistance, out var distance, out _, out var score)) return;
        candidates.Add(new FireTargetCandidate(bot, player, position, distance, score));
    }

    private static bool TryCreateHitObservation(Camera camera, Player shooter, Vector3? rayOrigin,
        Quaternion? rayRotation, float yawSpeed, BotOwner bot, AimRegion region,
        BodyPartCollider bodyPart, Player player, out AimObservation? observation,
        RemoteAimView? view = null)
    {
        observation = null;
        var liveAnchor = GetRegionAnchor(region, bodyPart, player);
        var referenceAnchor = GetReferenceAnchor(player);
        ScreenOffset offset;
        ScreenOffset liveOffset;
        if (view.HasValue)
        {
            if (!TryViewOffset(view.Value, referenceAnchor, out offset)
                || !TryViewOffset(view.Value, liveAnchor, out liveOffset)) return false;
        }
        else if (camera != null)
        {
            if (!TryCalculateOffset(camera, liveAnchor, out liveOffset)) return false;
            var viewport = camera.WorldToViewportPoint(referenceAnchor);
            if (viewport.z <= 0f) return false;
            offset = DodgePolicy.CalculateScreenOffset(viewport.x, viewport.y);
        }
        else
        {
            if (!rayOrigin.HasValue || !rayRotation.HasValue
                || !TryCalculateRayOffset(rayOrigin.Value, rayRotation.Value, referenceAnchor, out offset)
                || !TryCalculateRayOffset(rayOrigin.Value, rayRotation.Value, liveAnchor, out liveOffset))
                return false;
        }
        var anchor = bodyPart?.BodyPartType ?? RegionBodyPart(region);
        float? cameraYawSpeed = view.HasValue
            ? view.Value.YawSpeed
            : camera != null ? (float?)null : yawSpeed;
        observation = CreateObservation(camera, bot, region, anchor, liveAnchor, offset, liveOffset,
            player, false, cameraYawSpeed);
        return true;
    }

    private static EBodyPart RegionBodyPart(AimRegion region)
    {
        return region switch
        {
            AimRegion.Head => EBodyPart.Head,
            AimRegion.Chest => EBodyPart.Chest,
            AimRegion.Stomach => EBodyPart.Stomach,
            _ => EBodyPart.Common,
        };
    }

    internal static AimObservation? FindTrackedTarget(BotOwner bot, Player localPlayer, Camera camera)
    {
        var player = bot?.GetPlayer;
        if (camera == null || localPlayer == null || bot == null || bot.IsDead || player == null) return null;

        var bones = player.PlayerBones;
        AimObservation? best = null;
        float bestDistance = TrackedTargetRadius * TrackedTargetRadius;
        TryTrackAnchor(camera, bot, player, bones?.Head, localPlayer, ref best, ref bestDistance);
        TryTrackAnchor(camera, bot, player, bones?.Ribcage, localPlayer, ref best, ref bestDistance);
        TryTrackAnchor(camera, bot, player, bones?.Pelvis, localPlayer, ref best, ref bestDistance);
        return best;
    }

    private static void TryTrackAnchor(Camera camera, BotOwner bot, Player player, BifacialTransform anchor,
        Player localPlayer, ref AimObservation? best, ref float bestDistance)
    {
        if (anchor?.Original == null) return;
        var position = anchor.position;
        float distance = Vector3.Distance(camera.transform.position, position);
        if (distance > Plugin.Instance.MaxDistance) return;
        var viewport = camera.WorldToViewportPoint(position);
        if (viewport.z <= 0f) return;
        var offset = DodgePolicy.CalculateScreenOffset(viewport.x, viewport.y);
        float screenDistance = offset.X * offset.X + offset.Y * offset.Y;
        if (screenDistance >= bestDistance) return;
        if (!TryFindBodyHit(camera.transform.position, position, bot, localPlayer,
                out var bodyPart, out var hitPoint)) return;
        var region = Classify(bodyPart, player, hitPoint);
        var regionAnchor = GetAnchor(region, bodyPart, player);
        var regionViewport = camera.WorldToViewportPoint(regionAnchor);
        if (regionViewport.z <= 0f) return;
        var regionOffset = DodgePolicy.CalculateScreenOffset(regionViewport.x, regionViewport.y);
        float regionDistance = regionOffset.X * regionOffset.X + regionOffset.Y * regionOffset.Y;
        if (regionDistance >= TrackedTargetRadius * TrackedTargetRadius || regionDistance >= bestDistance) return;
        var referenceAnchor = GetReferenceAnchor(player);
        var referenceViewport = camera.WorldToViewportPoint(referenceAnchor);
        if (referenceViewport.z <= 0f) return;
        var referenceOffset = DodgePolicy.CalculateScreenOffset(referenceViewport.x, referenceViewport.y);
        best = CreateObservation(camera, bot, region, bodyPart, referenceOffset, regionOffset, player, true);
        bestDistance = regionDistance;
    }

    private static bool TryFindBodyHit(Vector3 origin, Vector3 target, BotOwner bot, Player localPlayer,
        out BodyPartCollider bodyPart, out Vector3 hitPoint)
    {
        bodyPart = null;
        hitPoint = default;
        var direction = target - origin;
        float distance = direction.magnitude;
        if (distance <= 0.001f) return false;
        int count = Physics.RaycastNonAlloc(origin, direction, Hits, distance, AimMask, QueryTriggerInteraction.Ignore);
        if (count >= MaxHits) return false;
        Array.Sort(Hits, 0, count, HitComparer);
        for (int i = 0; i < count; i++)
        {
            var collider = Hits[i].collider;
            if (collider == null) continue;
            var player = collider.GetComponentInParent<Player>();
            if (ReferenceEquals(player, localPlayer) || collider.transform.IsChildOf(localPlayer.gameObject.transform)) continue;
            var hitBot = collider.GetComponentInParent<BotOwner>();
            if (hitBot == null && player != null) hitBot = player.GetComponent<BotOwner>();
            if (!ReferenceEquals(hitBot, bot)) return false;
            var part = collider.GetComponentInParent<BodyPartCollider>();
            if (part == null) continue;
            bodyPart = part;
            hitPoint = Hits[i].point;
            return true;
        }
        return false;
    }

    private static AimRegion Classify(BodyPartCollider bodyPart, Player player, Vector3 hitPoint)
    {
        return bodyPart.BodyPartType switch
        {
            EBodyPart.Head => AimRegion.Head,
            EBodyPart.Chest => AimRegion.Chest,
            EBodyPart.Stomach => AimRegion.Stomach,
            EBodyPart.LeftArm or EBodyPart.RightArm or EBodyPart.LeftLeg or EBodyPart.RightLeg => AimRegion.Limb,
            _ => ClassifyByBone(player, hitPoint),
        };
    }

    internal static bool TryCalculateOffset(Camera camera, Vector3 anchor, out ScreenOffset offset)
    {
        offset = default;
        if (camera == null || !IsFinite(anchor.x) || !IsFinite(anchor.y) || !IsFinite(anchor.z)) return false;
        var viewport = camera.WorldToViewportPoint(anchor);
        if (viewport.z <= 0f || !IsFinite(viewport.x) || !IsFinite(viewport.y) || !IsFinite(viewport.z)) return false;
        offset = DodgePolicy.CalculateScreenOffset(viewport.x, viewport.y);
        return true;
    }

    internal static bool TryCalculateRayOffset(Vector3 origin, Quaternion rotation, Vector3 anchor,
        out ScreenOffset offset)
    {
        offset = default;
        if (!IsFinite(origin) || !IsFinite(anchor)) return false;
        var delta = anchor - origin;
        if (delta.sqrMagnitude <= 0.000001f) return false;
        var local = Quaternion.Inverse(rotation) * delta;
        if (local.z <= 0.001f || !IsFinite(local)) return false;
        offset = DodgePolicy.CalculateScreenOffset(0.5f + local.x / local.z * 0.5f,
            0.5f + local.y / local.z * 0.5f);
        return true;
    }

    private static bool TryViewOffset(RemoteAimView view, Vector3 anchor, out ScreenOffset offset)
    {
        offset = default;
        if (!IsFinite(anchor.x) || !IsFinite(anchor.y) || !IsFinite(anchor.z)) return false;
        if (!view.TryWorldToViewport(anchor, out var viewport) || viewport.z <= 0f) return false;
        offset = DodgePolicy.CalculateScreenOffset(viewport.x, viewport.y);
        return true;
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

    private static AimObservation CreateObservation(Camera camera, BotOwner bot, AimRegion region, BodyPartCollider bodyPart,
        ScreenOffset offset, ScreenOffset liveOffset, Player player, bool tracked = false,
        float? cameraYawSpeed = null)
    {
        return CreateObservation(camera, bot, region, bodyPart.BodyPartType, GetAnchor(region, bodyPart, player),
            offset, liveOffset, player, tracked, cameraYawSpeed);
    }

    private static AimObservation CreateObservation(Camera camera, BotOwner bot, AimRegion region, EBodyPart anchor,
        Vector3 liveAnchor, ScreenOffset offset, ScreenOffset liveOffset, Player player, bool tracked = false,
        float? cameraYawSpeed = null)
    {
        if (camera != null) ObserveCamera(camera);
        var reference = GetReferenceBone(player);
        var root = GetMovementRoot(player);
        var rootPosition = root != null ? root.position : player.gameObject.transform.position;
        var rootRotation = root != null ? root.rotation : player.gameObject.transform.rotation;
        int rootId = root != null
            ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(root)
            : player.gameObject.transform.GetInstanceID();
        return new AimObservation(bot, region, anchor, offset,
            reference?.position ?? rootPosition, reference?.Original?.GetInstanceID() ?? rootId,
            rootPosition, rootRotation, rootId, root?.Original?.GetInstanceID() ?? 0,
            reference != null && reference.UseImitation,
            reference != null && reference.AccumulatePositionAndRotation,
            root != null && root.UseImitation,
            root != null && root.AccumulatePositionAndRotation, liveOffset, tracked,
            cameraYawSpeed ?? (camera != null ? _cameraYawSpeed : 0f));
    }

    private static void ObserveCamera(Camera camera)
    {
        if (camera == null)
        {
            _cameraId = 0;
            _cameraFrame = Time.frameCount;
            _cameraYawSpeed = 0f;
            return;
        }
        int cameraId = camera.GetInstanceID();
        int frame = Time.frameCount;
        if (cameraId == _cameraId && frame == _cameraFrame) return;
        float now = Time.time;
        float elapsed = now - _previousCameraAt;
        if (cameraId != _cameraId || elapsed <= 0f || elapsed > 0.25f)
        {
            _cameraId = cameraId;
            _cameraFrame = frame;
            _previousCameraRotation = camera.transform.rotation;
            _previousCameraAt = now;
            _cameraYawSpeed = 0f;
            return;
        }
        _cameraFrame = frame;
        _cameraYawSpeed = DodgePolicy.CalculateCameraYawSpeed(
            _previousCameraRotation, camera.transform.rotation, elapsed);
        _previousCameraRotation = camera.transform.rotation;
        _previousCameraAt = now;
    }

    internal static Vector3 GetReferenceAnchor(Player player)
    {
        var reference = GetReferenceBone(player)?.position;
        if (reference.HasValue) return reference.Value;
        var root = GetMovementRoot(player);
        return root != null ? root.position : player?.gameObject.transform.position ?? Vector3.zero;
    }

    private static BifacialTransform GetMovementRoot(Player player)
    {
        return player?.MovementContext?.PlayerTransform ?? player?.PlayerBones?.BodyTransform;
    }

    private static BifacialTransform GetReferenceBone(Player player)
    {
        var bones = player?.PlayerBones;
        if (bones?.Ribcage?.Original != null) return bones.Ribcage;
        if (bones?.Pelvis?.Original != null) return bones.Pelvis;
        return bones?.BodyTransform?.Original != null ? bones.BodyTransform : null;
    }

    private static Vector3 GetRegionAnchor(AimRegion region, BodyPartCollider bodyPart, Player player)
    {
        var bones = player?.PlayerBones;
        return region switch
        {
            AimRegion.Head when bones?.Head?.Original != null => bones.Head.position,
            AimRegion.Chest when bones?.Ribcage?.Original != null => bones.Ribcage.position,
            AimRegion.Stomach when bodyPart?.Collider != null => bodyPart.Collider.bounds.center,
            AimRegion.Stomach when bones?.Pelvis?.Original != null => bones.Pelvis.position,
            AimRegion.Limb when bodyPart?.Collider != null => bodyPart.Collider.bounds.center,
            _ => GetReferenceAnchor(player),
        };
    }

    private static Vector3 GetAnchor(AimRegion region, BodyPartCollider bodyPart, Player player)
    {
        var bones = player?.PlayerBones;
        return region switch
        {
            AimRegion.Head when bones?.Head?.Original != null => bones.Head.position,
            AimRegion.Chest when bones?.Ribcage?.Original != null => bones.Ribcage.position,
            AimRegion.Stomach when bodyPart?.Collider != null => bodyPart.Collider.bounds.center,
            _ => bodyPart?.Collider != null ? bodyPart.Collider.bounds.center : bodyPart.transform.position,
        };
    }

    private static AimRegion ClassifyByBone(Player player, Vector3 hitPoint)
    {
        var bones = player?.PlayerBones;
        if (bones?.Head?.Original != null && DistanceSquared(hitPoint, bones.Head.position) < 0.16f)
            return AimRegion.Head;
        if (bones?.Ribcage?.Original != null && DistanceSquared(hitPoint, bones.Ribcage.position) < 0.45f)
            return AimRegion.Chest;
        if (bones?.Pelvis?.Original != null && DistanceSquared(hitPoint, bones.Pelvis.position) < 0.3f)
            return AimRegion.Stomach;
        return AimRegion.Unknown;
    }

    private static float DistanceSquared(Vector3 first, Vector3 second)
    {
        return (first - second).sqrMagnitude;
    }

    private sealed class RaycastHitDistanceComparer : IComparer<RaycastHit>
    {
        public int Compare(RaycastHit x, RaycastHit y) => x.distance.CompareTo(y.distance);
    }
}
