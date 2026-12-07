// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // Fits one box around a set of boxes or points, and tells when the set is too spread out for one box.
    public static class BoxFitting {
        public const double SpreadGap = 100;
        public const double ScatterShare = .8, CoherentShare = .25;
        public const double StandsAngle = 1;
        // 0.95 lets a 1.4-deg off-axis pad rotate while keeping 1-deg or ~round tanks axis-aligned; 0.1 m slack handles thin boxes.
        public const double FitShare = .95, FitSlack = .1;

        // Keeps object axes for tilted objects (Stands == false); upright objects rotate to minimize ground area.
        public static WorldPoint[] BoxAlong(IEnumerable<WorldPoint> points, WorldBasis axes) {
            var builder = new BoxAlongBuilder(axes);
            if (points != null) builder.Add(points);
            return builder.Box;
        }

        // Reject rotated box for scattered parts (e.g., clocks/signs on an unmeshed building)
        // unless <= ScatterShare or footprint >= CoherentShare.
        public static WorldPoint[] BoxAlongPieces(IEnumerable<IReadOnlyList<WorldPoint>> pieces, WorldBasis axes) {
            var list = pieces?.Where(p => p != null).ToList() ?? new List<IReadOnlyList<WorldPoint>>();
            var builder = new BoxAlongBuilder(axes);
            foreach (var piece in list) builder.Add(piece);
            var alongBox = builder.Box;
            var axisBox = builder.AxisBox;
            if (alongBox == null || axisBox == null || Same(alongBox, axisBox)) return axisBox;
            if (Measure(alongBox) <= ScatterShare * Measure(axisBox)) return alongBox;
            var ground = Footprint(alongBox);
            var covered = list.Sum(piece => piece.Count == 8 ? Footprint(piece) : 0);
            return ground > 0 && covered >= CoherentShare * ground ? alongBox : axisBox;
        }

        // Connected-components check across >100 m (SpreadGap) gaps; disjoint clusters (e.g., scattered signs) get no single frame.
        public static bool Spread(IEnumerable<IReadOnlyList<WorldPoint>> pieces) {
            var spans = (pieces ?? Enumerable.Empty<IReadOnlyList<WorldPoint>>())
                .Select(PointSpan.Of)
                .Where(span => span.HasValue)
                .Select(span => span.Value)
                .ToList();
            if (spans.Count < 2) return false;
            return JoinedCount(spans) < spans.Count;
        }

        // Whether the basis's up axis leans at most StandsAngle from vertical.
        public static bool Stands(WorldBasis axes) {
            var up = MarkingBoxes.Unit(axes)[1];
            return up.Y >= Math.Cos(StandsAngle * Math.PI / 180);
        }

        // The box's volume with FitSlack added to each edge, so thin boxes still compare.
        internal static double Measure(IReadOnlyList<WorldPoint> box) {
            var x = MarkingBoxes.Length(MarkingBoxes.EdgeOf(box, 1)) + FitSlack;
            var y = MarkingBoxes.Length(MarkingBoxes.EdgeOf(box, 2)) + FitSlack;
            var z = MarkingBoxes.Length(MarkingBoxes.EdgeOf(box, 4)) + FitSlack;
            return x * y * z;
        }

        // How many spans join the first one through gaps of at most SpreadGap.
        static int JoinedCount(List<PointSpan> spans) {
            var joined = new bool[spans.Count];
            joined[0] = true;
            var reach = new Queue<int>();
            reach.Enqueue(0);
            var count = 1;
            while (reach.Count != 0) {
                var span = spans[reach.Dequeue()];
                for (int k = 0; k < spans.Count; k++) {
                    if (joined[k] || span.GapTo(spans[k]) > SpreadGap) continue;
                    joined[k] = true;
                    count++;
                    reach.Enqueue(k);
                }
            }
            return count;
        }

        // Ground area of the box's finite corners, from the hull of their XZ positions.
        static double Footprint(IReadOnlyList<WorldPoint> box) {
            var flat = box
                .Where(p => p.IsFinite)
                .Select(p => new ScreenPoint(p.X, p.Z))
                .ToList();
            var outline = ConvexHull.Hull(flat);
            double sum = 0;
            for (int i = 0; i < outline.Count; i++) {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Count];
                sum += a.X * b.Y - b.X * a.Y;
            }
            return Math.Abs(sum) / 2;
        }

        static bool Same(IReadOnlyList<WorldPoint> a, IReadOnlyList<WorldPoint> b) {
            for (int i = 0; i < 8; i++) {
                if (a[i].X != b[i].X || a[i].Y != b[i].Y || a[i].Z != b[i].Z) return false;
            }
            return true;
        }

        // The world-aligned span of one piece's finite points.
        readonly struct PointSpan {
            readonly double minX, maxX, minY, maxY, minZ, maxZ;

            PointSpan(List<WorldPoint> points) {
                minX = points.Min(p => p.X);
                maxX = points.Max(p => p.X);
                minY = points.Min(p => p.Y);
                maxY = points.Max(p => p.Y);
                minZ = points.Min(p => p.Z);
                maxZ = points.Max(p => p.Z);
            }

            // The span of the piece's finite points, or null when it has none.
            internal static PointSpan? Of(IReadOnlyList<WorldPoint> piece) {
                var finite = piece?.Where(p => p.IsFinite).ToList();
                if (finite == null || finite.Count == 0) return null;
                return new PointSpan(finite);
            }

            internal double GapTo(PointSpan other) {
                var gx = Math.Max(0, Math.Max(minX - other.maxX, other.minX - maxX));
                var gy = Math.Max(0, Math.Max(minY - other.maxY, other.minY - maxY));
                var gz = Math.Max(0, Math.Max(minZ - other.maxZ, other.minZ - maxZ));
                return Math.Sqrt(gx * gx + gy * gy + gz * gz);
            }
        }
    }
}
