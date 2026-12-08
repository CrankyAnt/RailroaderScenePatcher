// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // Converts between Unity's types and the world and screen types of the core library.
    internal static class WorldSpace {
        internal static WorldPoint Point(Vector3 v) => new WorldPoint(v.x, v.y, v.z);
        internal static Vector3 Vector(WorldPoint p) => new Vector3((float)p.X, (float)p.Y, (float)p.Z);
        internal static Vector3 Vector(IReadOnlyList<double> xyz) => new Vector3((float)xyz[0], (float)xyz[1], (float)xyz[2]);
        internal static Quaternion Rotation(IReadOnlyList<double> q) => new Quaternion((float)q[0], (float)q[1], (float)q[2], (float)q[3]);

        internal static WorldBasis Basis(Transform transform) =>
            new WorldBasis(Point(transform.right), Point(transform.up), Point(transform.forward));

        internal static ScreenRect ToScreenRect(Rect r) => ScreenRect.FromEdges(r.xMin, r.yMin, r.xMax, r.yMax);
        internal static Rect ToUnityRect(ScreenRect r) => Rect.MinMaxRect((float)r.X, (float)r.Y, (float)r.Right, (float)r.Bottom);
        internal static ScreenRect WholeScreen() => ScreenRect.FromEdges(0, 0, Screen.width, Screen.height);

        internal static WorldPoint[] BoxCorners(Bounds b) => TransformBoxCorners(Matrix4x4.identity, b.center, b.extents);

        internal static WorldPoint[] TransformBoxCorners(Matrix4x4 matrix, Vector3 centre, Vector3 half) {
            var corners = new WorldPoint[8];
            for (var i = 0; i < 8; i++) {
                var side = new Vector3(Side(i, 1), Side(i, 2), Side(i, 4));
                corners[i] = Point(matrix.MultiplyPoint3x4(centre + Vector3.Scale(half, side)));
            }
            return corners;
        }

        static float Side(int corner, int axisBit) => (corner & axisBit) == 0 ? -1 : 1;

        internal static Bounds BoundsOf(WorldPoint[] corners) {
            var bounds = new Bounds(Vector(corners[0]), Vector3.zero);
            foreach (var corner in corners) {
                bounds.Encapsulate(Vector(corner));
            }
            return bounds;
        }

        // The live transform position, so gizmo previews and Undo show without waiting for the object to be observed again.
        internal static Vector3 LivePosition(SpatialCandidate candidate, Vector3 origin) {
            if (candidate.Observation != null && candidate.Choice.Handle is GameObject live && live != null) return live.transform.position;
            return SceneCoordinates.ToScene(candidate.Position, origin);
        }
    }
}
