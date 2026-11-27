using EFT;
using UnityEngine;

namespace AimDodge;

internal readonly struct AimObservation
{
    internal AimObservation(BotOwner bot, AimRegion region, EBodyPart anchor, ScreenOffset viewportOffset,
        Vector3 referenceAnchor, int referenceAnchorId, Vector3 referenceRootPosition,
        Quaternion referenceRootRotation, int referenceRootId, int referenceRootOriginalId,
        bool referenceUsesImitation, bool referenceUsesAccumulation,
        bool referenceRootUsesImitation, bool referenceRootUsesAccumulation,
        ScreenOffset liveAnchorOffset, bool tracked = false, float cameraYawSpeed = 0f)
    {
        Bot = bot;
        Region = region;
        Anchor = anchor;
        ViewportOffset = viewportOffset;
        ReferenceAnchor = referenceAnchor;
        ReferenceAnchorId = referenceAnchorId;
        ReferenceRootPosition = referenceRootPosition;
        ReferenceRootRotation = referenceRootRotation;
        ReferenceRootId = referenceRootId;
        ReferenceRootOriginalId = referenceRootOriginalId;
        ReferenceUsesImitation = referenceUsesImitation;
        ReferenceUsesAccumulation = referenceUsesAccumulation;
        ReferenceRootUsesImitation = referenceRootUsesImitation;
        ReferenceRootUsesAccumulation = referenceRootUsesAccumulation;
        LiveAnchorOffset = liveAnchorOffset;
        Tracked = tracked;
        CameraYawSpeed = cameraYawSpeed;
    }

    internal BotOwner Bot { get; }
    internal AimRegion Region { get; }
    internal EBodyPart Anchor { get; }
    internal ScreenOffset ViewportOffset { get; }
    internal Vector3 ReferenceAnchor { get; }
    internal int ReferenceAnchorId { get; }
    internal Vector3 ReferenceRootPosition { get; }
    internal Quaternion ReferenceRootRotation { get; }
    internal int ReferenceRootId { get; }
    internal int ReferenceRootOriginalId { get; }
    internal bool ReferenceUsesImitation { get; }
    internal bool ReferenceUsesAccumulation { get; }
    internal bool ReferenceRootUsesImitation { get; }
    internal bool ReferenceRootUsesAccumulation { get; }
    internal ScreenOffset LiveAnchorOffset { get; }
    internal bool Tracked { get; }
    internal float CameraYawSpeed { get; }
}
