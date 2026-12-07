// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // Geometry of one box given as eight corners; corner index bits 0/1/2 map to the box's X/Y/Z axes
    // (order expected by GroundCut.Pieces and BoxProjection.Project).
    public static class MarkingBoxes {
        static readonly int[] AxisBits = { 1, 2, 4 };

        public static WorldPoint[] Enclose(IEnumerable<WorldPoint> points, WorldBasis basis) {
            var bounds = new AxisBounds(Unit(basis));
            foreach (var p in points) {
                if (p.IsFinite) bounds.Take(p);
            }
            return bounds.Corners();
        }

        public static string Yaw(WorldPoint first, WorldPoint second) {
            var horizontal = Math.Abs(first.X) + Math.Abs(first.Z) > 1e-6 * (Length(first) + 1e-12);
            var d = horizontal ? first : second;
            var yaw = Math.Atan2(-d.Z, d.X) * 180 / Math.PI;
            yaw = ((yaw % 180) + 180) % 180;
            return $"{ShownNumber.Text(yaw)} degrees";
        }

        public static string Yaw(IReadOnlyList<WorldPoint> box) {
            if (box == null || box.Count != 8) return "none";
            return Yaw(EdgeOf(box, 1), EdgeOf(box, 4));
        }

        internal static WorldPoint? CenterOf(IReadOnlyList<WorldPoint> corners) {
            if (corners == null || corners.Count == 0) return null;
            var center = new WorldPoint(corners.Average(c => c.X), corners.Average(c => c.Y), corners.Average(c => c.Z));
            return center.IsFinite ? center : (WorldPoint?)null;
        }

        // A box's oriented corners when it has eight finite ones, else its world-aligned corners.
        internal static IReadOnlyList<WorldPoint> CornersOf(ObjectMarkingBox box) =>
            HasOrientedCorners(box) ? box.Oriented : BoxCorners(box);

        // World-aligned corners around a box's center and extents.
        internal static WorldPoint[] BoxCorners(ObjectMarkingBox box) {
            var center = box.Center;
            var extents = box.Extents;
            var corners = new WorldPoint[8];
            for (int i = 0; i < 8; i++) {
                var x = center.X + Side(i, 1) * extents.X;
                var y = center.Y + Side(i, 2) * extents.Y;
                var z = center.Z + Side(i, 4) * extents.Z;
                corners[i] = new WorldPoint(x, y, z);
            }
            return corners;
        }

        // The axes of a box's oriented corners, or the world axes when it has none or one of them has no length.
        internal static WorldBasis BasisOf(ObjectMarkingBox box) {
            if (!HasOrientedCorners(box)) return WorldBasis.World;
            var x = EdgeOf(box.Oriented, 1);
            var y = EdgeOf(box.Oriented, 2);
            var z = EdgeOf(box.Oriented, 4);
            var turned = Length(x) > 0 && Length(y) > 0 && Length(z) > 0;
            return turned ? new WorldBasis(x, y, z) : WorldBasis.World;
        }

        internal static double Length(WorldPoint v) => Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);

        // The edge from corner 0 to the corner with the given axis bit.
        internal static WorldPoint EdgeOf(IReadOnlyList<WorldPoint> box, int bit) {
            var from = box[0];
            var to = box[bit];
            return new WorldPoint(to.X - from.X, to.Y - from.Y, to.Z - from.Z);
        }

        // The box's three edges from corner 0, along its X, Y and Z axes.
        internal static WorldPoint[] EdgesOf(IReadOnlyList<WorldPoint> box) => new[] { EdgeOf(box, 1), EdgeOf(box, 2), EdgeOf(box, 4) };

        // Unit axes of the basis, with WorldBasis.World as fallback when any basis vector is zero or non-finite.
        internal static WorldPoint[] Unit(WorldBasis basis) {
            var axes = new[] { basis.X, basis.Y, basis.Z };
            if (axes.Any(a => !a.IsFinite || !(Length(a) > 0))) axes = new[] { WorldBasis.World.X, WorldBasis.World.Y, WorldBasis.World.Z };
            return axes.Select(Normalized).ToArray();
        }

        // Corners of the box spanning min to max along each of the axes.
        internal static WorldPoint[] Corners(WorldPoint[] axes, double[] min, double[] max) => Corners(default, axes, min, max);

        internal static WorldPoint[] Corners(WorldPoint origin, WorldPoint[] axes, double[] min, double[] max) {
            var corners = new WorldPoint[8];
            for (int c = 0; c < 8; c++) {
                var a = (c & 1) == 0 ? min[0] : max[0];
                var b = (c & 2) == 0 ? min[1] : max[1];
                var d = (c & 4) == 0 ? min[2] : max[2];
                corners[c] = Along(origin, axes, a, b, d);
            }
            return corners;
        }

        // The point a, b and d along the three axes from the origin.
        internal static WorldPoint Along(WorldPoint origin, WorldPoint[] axes, double a, double b, double d) {
            var x = origin.X + axes[0].X * a + axes[1].X * b + axes[2].X * d;
            var y = origin.Y + axes[0].Y * a + axes[1].Y * b + axes[2].Y * d;
            var z = origin.Z + axes[0].Z * a + axes[1].Z * b + axes[2].Z * d;
            return new WorldPoint(x, y, z);
        }

        // Distance from p to the box, 0 inside: p's offset loses its part along each edge, clamped to the edge, in turn.
        internal static double DistanceTo(IReadOnlyList<WorldPoint> box, WorldPoint p) {
            double rx = p.X - box[0].X, ry = p.Y - box[0].Y, rz = p.Z - box[0].Z;
            foreach (var bit in AxisBits) {
                var edge = EdgeOf(box, bit);
                var length = Length(edge);
                if (!(length > 0)) continue;
                double ux = edge.X / length, uy = edge.Y / length, uz = edge.Z / length;
                var along = Math.Max(0, Math.Min(length, rx * ux + ry * uy + rz * uz));
                rx -= ux * along;
                ry -= uy * along;
                rz -= uz * along;
            }
            return Math.Sqrt(rx * rx + ry * ry + rz * rz);
        }

        static bool HasOrientedCorners(ObjectMarkingBox box) =>
            box.Oriented != null && box.Oriented.Count == 8 && box.Oriented.All(p => p.IsFinite);

        static int Side(int corner, int bit) => (corner & bit) == 0 ? -1 : 1;

        static WorldPoint Normalized(WorldPoint a) {
            var length = Length(a);
            return new WorldPoint(a.X / length, a.Y / length, a.Z / length);
        }
    }
}
