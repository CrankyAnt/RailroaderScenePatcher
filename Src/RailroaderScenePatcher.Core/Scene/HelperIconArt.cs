// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // One helper icon's line drawing, in units around the icon centre (y down), inside its cell with its halo;
    // no line crosses the square marker.
    internal sealed class HelperIconArt {
        // Half the empty middle each drawing keeps around the square marker (marker 24 px, margin 4 px).
        const double Clear = MarkerShapes.MarkerSize / 2 + MarkerShapes.MarkerMargin;

        // Spawn point: a standing figure whose body is the square marker, with its head, shoulders and arms around it and its legs below.
        static readonly HelperIconArt SpawnPoint = new HelperIconArt(40,
            Circle(0, -21, 3.8, 20),
            Path(P(-17, 2), P(-17, -11), P(-13, -15.5), P(13, -15.5), P(17, -11), P(17, 2)),
            Path(P(-6, 15), P(-10, 24.5)),
            Path(P(6, 15), P(10, 24.5)));

        // Crossing bell: a dome bell with its crown on top, its rim below the marker and its clapper under the rim.
        static readonly HelperIconArt CrossingBell = new HelperIconArt(52,
            Path(P(-3, -20.5), P(-3, -24), P(3, -24), P(3, -20.5)),
            Path(P(-21, 14.5), P(-19, 11), P(-18, 5), P(-17.5, -5), P(-15, -12.5), P(-9, -18.5), P(0, -20.5),
                P(9, -18.5), P(15, -12.5), P(17.5, -5), P(18, 5), P(19, 11), P(21, 14.5)),
            Path(P(-23, 14.5), P(23, 14.5)),
            Circle(0, 21, 3, 16));

        // Light-only object: eight rays around the square marker, as a lamp that shines.
        static readonly HelperIconArt LightOnly = new HelperIconArt(56, Rays(8, Clear + 3, 25.3));

        // Generic: four corner brackets, as a viewfinder around something you can't see.
        static readonly HelperIconArt Generic = new HelperIconArt(48, Corner(-1, -1), Corner(1, -1), Corner(1, 1), Corner(-1, 1));

        HelperIconArt(double width, params ScreenPoint[][] strokes) {
            Width = width;
            Strokes = strokes;
        }

        internal double Width { get; }
        internal IReadOnlyList<ScreenPoint[]> Strokes { get; }

        internal static HelperIconArt Of(HelperIcon icon) => icon switch {
            HelperIcon.SpawnPoint => SpawnPoint,
            HelperIcon.CrossingBell => CrossingBell,
            HelperIcon.LightOnly => LightOnly,
            _ => Generic,
        };

        // Distance from (x, y) to the nearest line of the drawing.
        internal double Distance(double x, double y) {
            var best = Double.PositiveInfinity;
            foreach (var stroke in Strokes) {
                for (var i = 1; i < stroke.Length; i++) best = Math.Min(best, SegmentDistance(stroke[i - 1], stroke[i], x, y));
            }
            return best;
        }

        static double SegmentDistance(ScreenPoint a, ScreenPoint b, double x, double y) {
            double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
            var t = length == 0 ? 0 : Math.Max(0, Math.Min(1, ((x - a.X) * dx + (y - a.Y) * dy) / length));
            double px = a.X + t * dx - x, py = a.Y + t * dy - y;
            return Math.Sqrt(px * px + py * py);
        }

        static ScreenPoint P(double x, double y) => new ScreenPoint(x, y);

        static ScreenPoint[] Path(params ScreenPoint[] points) => points;

        static ScreenPoint[] Circle(double x, double y, double radius, int segments) {
            var points = new ScreenPoint[segments + 1];
            for (var i = 0; i <= segments; i++) {
                var angle = 2 * Math.PI * i / segments;
                points[i] = new ScreenPoint(x + radius * Math.Cos(angle), y + radius * Math.Sin(angle));
            }
            return points;
        }

        static ScreenPoint[][] Rays(int count, double inner, double outer) {
            var strokes = new ScreenPoint[count][];
            for (var i = 0; i < count; i++) {
                var angle = 2 * Math.PI * i / count;
                double cos = Math.Cos(angle), sin = Math.Sin(angle);
                strokes[i] = new[] { new ScreenPoint(inner * cos, inner * sin), new ScreenPoint(outer * cos, outer * sin) };
            }
            return strokes;
        }

        static ScreenPoint[] Corner(int sx, int sy) {
            const double Edge = 21, Arm = 9;
            return new[] { P(sx * Edge, sy * (Edge - Arm)), P(sx * Edge, sy * Edge), P(sx * (Edge - Arm), sy * Edge) };
        }
    }
}
