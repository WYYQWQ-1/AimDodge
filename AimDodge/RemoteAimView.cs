using UnityEngine;

namespace AimDodge;

internal readonly struct RemoteAimView
{
    internal Vector3 Origin { get; }
    internal Quaternion Rotation { get; }
    internal float Proj00 { get; }
    internal float Proj11 { get; }
    internal float YawSpeed { get; }

    internal Vector3 Forward => Rotation * Vector3.forward;

    internal RemoteAimView(Vector3 origin, Quaternion rotation, float proj00, float proj11, float yawSpeed)
    {
        Origin = origin;
        Rotation = rotation;
        Proj00 = proj00;
        Proj11 = proj11;
        YawSpeed = yawSpeed;
    }

    internal static bool TryCreate(Vector3 origin, Quaternion rotation, float proj00, float proj11,
        float yawSpeed, out RemoteAimView view)
    {
        view = default;
        if (!IsFinite(origin.x) || !IsFinite(origin.y) || !IsFinite(origin.z)) return false;
        if (!IsFinite(rotation.x) || !IsFinite(rotation.y) || !IsFinite(rotation.z) || !IsFinite(rotation.w))
            return false;
        float rotationLengthSquared = rotation.x * rotation.x + rotation.y * rotation.y
            + rotation.z * rotation.z + rotation.w * rotation.w;
        if (rotationLengthSquared < 0.5f || rotationLengthSquared > 2f) return false;
        if (!IsFinite(proj00) || !IsFinite(proj11) || proj00 < 0.005f || proj00 > 400f
            || proj11 < 0.005f || proj11 > 400f) return false;
        if (!IsFinite(yawSpeed)) yawSpeed = 0f;
        yawSpeed = Mathf.Clamp(yawSpeed, -3600f, 3600f);
        view = new RemoteAimView(origin, Quaternion.Normalize(rotation), proj00, proj11, yawSpeed);
        return true;
    }

    internal bool TryWorldToViewport(Vector3 world, out Vector3 viewport)
    {
        var local = Quaternion.Inverse(Rotation) * (world - Origin);
        if (!(local.z > 0.001f) || !IsFinite(local.x) || !IsFinite(local.y) || !IsFinite(local.z))
        {
            viewport = default;
            return false;
        }
        float x = 0.5f + local.x / local.z * Proj00 * 0.5f;
        float y = 0.5f + local.y / local.z * Proj11 * 0.5f;
        if (!IsFinite(x) || !IsFinite(y))
        {
            viewport = default;
            return false;
        }
        viewport = new Vector3(x, y, local.z);
        return true;
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
