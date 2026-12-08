// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // Incrementally builds an upright minimum-area bounding box across frame-budgeted point reads.
    // Keeps object axes unless the turned upright box is <= FitShare of its size, or when tilted.
    public sealed class BoxAlongBuilder {
        readonly AxisBounds bounds;
        readonly bool stands;
        // 2D XZ hull and vertical bounds are enough to fit an upright box without keeping all points.
        List<ScreenPoint> outline = new List<ScreenPoint>();
        double low = Double.PositiveInfinity, high = Double.NegativeInfinity;

        public BoxAlongBuilder(WorldBasis objectAxes) {
            bounds = new AxisBounds(MarkingBoxes.Unit(objectAxes));
            stands = BoxFitting.Stands(objectAxes);
        }

        // The box along the object axes, or null before any finite point.
        public WorldPoint[] AxisBox => bounds.Corners();

        public WorldPoint[] Box {
            get {
                var axisBox = bounds.Corners();
                if (axisBox == null) return null;
                if (!stands || outline.Count < 2) return axisBox;
                var alongBox = TurnedBox();
                if (alongBox == null) return axisBox;
                var fits = BoxFitting.Measure(alongBox) <= BoxFitting.FitShare * BoxFitting.Measure(axisBox);
                return fits ? alongBox : axisBox;
            }
        }

        public void Add(IEnumerable<WorldPoint> points) {
            if (points == null) return;
            var flat = stands ? new List<ScreenPoint>(outline) : null;
            foreach (var p in points) {
                if (!p.IsFinite) continue;
                bounds.Take(p);
                if (!stands) continue;
                flat.Add(new ScreenPoint(p.X, p.Z));
                low = Math.Min(low, p.Y);
                high = Math.Max(high, p.Y);
            }
            if (stands) outline = ConvexHull.Hull(flat);
        }

        // The upright box turned to the hull edge that needs the least ground area; null when no edge has length.
        WorldPoint[] TurnedBox() {
            var bestArea = Double.PositiveInfinity;
            Turn? best = null;
            for (int i = 0; i < outline.Count; i++) {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Count];
                double ex = b.X - a.X, ez = b.Y - a.Y, length = Math.Sqrt(ex * ex + ez * ez);
                if (!(length > 0)) continue;
                var turn = new Turn(ex / length, ez / length, outline);
                var area = turn.Area;
                if (area < bestArea * (1 - 1e-9)) {
                    bestArea = area;
                    best = turn;
                }
            }
            return best?.Box(low, high);
        }

        // The outline's span along one unit ground direction (u) and across it (v).
        readonly struct Turn {
            readonly double ex, ez;
            readonly double minU, maxU, minV, maxV;

            internal Turn(double ex, double ez, List<ScreenPoint> outline) {
                this.ex = ex;
                this.ez = ez;
                minU = Double.PositiveInfinity;
                maxU = Double.NegativeInfinity;
                minV = Double.PositiveInfinity;
                maxV = Double.NegativeInfinity;
                foreach (var q in outline) {
                    var u = q.X * ex + q.Y * ez;
                    var v = -q.X * ez + q.Y * ex;
                    minU = Math.Min(minU, u);
                    maxU = Math.Max(maxU, u);
                    minV = Math.Min(minV, v);
                    maxV = Math.Max(maxV, v);
                }
            }

            internal double Area => (maxU - minU + BoxFitting.FitSlack) * (maxV - minV + BoxFitting.FitSlack);

            internal WorldPoint[] Box(double low, double high) {
                var axes = new[] { new WorldPoint(ex, 0, ez), new WorldPoint(0, 1, 0), new WorldPoint(-ez, 0, ex) };
                var min = new[] { minU, low, minV };
                var max = new[] { maxU, high, maxV };
                return MarkingBoxes.Corners(axes, min, max);
            }
        }
    }
}
