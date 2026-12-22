// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using UnityEngine;

namespace CameraHelper;

internal static class ThinThings
{
    const float WidestMeters = 2.5f,
        LongestMeters = 7f,
        FarthestMeters = 60f,
        SlackPerMeter = 0.004f;

    public static (Transform Thing, float Distance)? Find(Vector3 from, Vector3 toward, float limit, int skipped)
    {
        (Transform, float)? found = null;
        var nearest = Mathf.Min(limit, FarthestMeters);
        foreach (var renderer in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            if (
                !renderer.isVisible
                || renderer.isPartOfStaticBatch
                || (skipped & (1 << renderer.gameObject.layer)) != 0
            )
                continue;
            var around = renderer.bounds;
            var slack = SlackPerMeter * Vector3.Distance(from, around.center);
            around.Expand(2 * slack);
            if (!around.IntersectRay(new Ray(from, toward)))
                continue;
            var box = renderer.localBounds;
            var toWorld = renderer.localToWorldMatrix;
            var scale = new Vector3(
                toWorld.GetColumn(0).magnitude,
                toWorld.GetColumn(1).magnitude,
                toWorld.GetColumn(2).magnitude
            );
            var size = Vector3.Scale(box.size, scale);
            var length = Mathf.Max(size.x, size.y, size.z);
            var width = size.x + size.y + size.z - length - Mathf.Min(size.x, size.y, size.z);
            if (
                !(width > 0f)
                || width > WidestMeters
                || length > LongestMeters
                || Mathf.Min(scale.x, scale.y, scale.z) <= 0f
            )
                continue;
            var toLocal = renderer.worldToLocalMatrix;
            box.Expand(new Vector3(2 * slack / scale.x, 2 * slack / scale.y, 2 * slack / scale.z));
            if (
                !Crosses(
                    box,
                    toLocal.MultiplyPoint3x4(from),
                    toLocal.MultiplyVector(toward),
                    out var enter,
                    out var leave
                )
                || enter <= 0f
                || enter >= nearest
                || HasSolidParts(renderer.transform)
            )
                continue;
            nearest = enter;
            var beside = Vector3.Dot(toWorld.MultiplyPoint3x4(box.center) - from, toward);
            found = (renderer.transform, Mathf.Clamp(beside, enter, Mathf.Min(leave, limit)));
        }
        return found;
    }

    static bool HasSolidParts(Transform thing)
    {
        var whole = thing.parent == null ? thing : thing.parent;
        return whole.GetComponentInParent<Collider>() != null || whole.GetComponentInChildren<Collider>() != null;
    }

    static bool Crosses(Bounds box, Vector3 from, Vector3 toward, out float enter, out float leave)
    {
        enter = float.NegativeInfinity;
        leave = float.PositiveInfinity;
        for (int i = 0; i < 3; i++)
        {
            float low = box.min[i] - from[i],
                high = box.max[i] - from[i];
            if (toward[i] == 0f)
            {
                if (low > 0f || high < 0f)
                    return false;
                continue;
            }
            float a = low / toward[i],
                b = high / toward[i];
            enter = Math.Max(enter, Math.Min(a, b));
            leave = Math.Min(leave, Math.Max(a, b));
        }
        return enter <= leave;
    }
}
