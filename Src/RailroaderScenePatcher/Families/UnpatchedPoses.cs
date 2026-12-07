// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Runtime.CompilerServices;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // The map-space pose of each transform before its first Scene Patcher write (SceneHierarchy.WritePlacement),
    // for the shape and relation rules.
    internal static class UnpatchedPoses {
        static readonly ConditionalWeakTable<Transform, StrongBox<Matrix4x4>> poses =
            new ConditionalWeakTable<Transform, StrongBox<Matrix4x4>>();

        // Remembers the current pose of root and every transform below it that has none yet.
        internal static void Remember(Transform root) {
            if (root == null) return;
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) {
                if (!poses.TryGetValue(t, out _)) poses.Add(t, new StrongBox<Matrix4x4>(MapMatrix(t)));
            }
        }

        // The remembered pose of t, or its current one when no write changed it.
        internal static Matrix4x4 Matrix(Transform t) => poses.TryGetValue(t, out var known) ? known.Value : MapMatrix(t);

        static Matrix4x4 MapMatrix(Transform t) {
            var m = t.localToWorldMatrix;
            m.SetColumn(3, (Vector4)NativeInventory.MapPosition(t) + new Vector4(0, 0, 0, 1));
            return m;
        }
    }
}
