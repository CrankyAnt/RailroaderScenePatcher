// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // Homogeneous clip-space tests, clipping and the mapping to screen pixels.
    // Planes 0 to 5 are the view frustum's left, right, bottom, top, near and far planes.
    internal static class ClipSpace {
        // Whether the world box lies wholly outside one clip plane; false when a corner has no finite clip position.
        internal static bool OutsideBox(double minX, double minY, double minZ, double maxX, double maxY, double maxZ,
            Func<WorldPoint, ClipPoint> project) {
            var corners = new ClipPoint[8];
            for (int i = 0; i < 8; i++) {
                var x = (i & 1) == 0 ? minX : maxX;
                var y = (i & 2) == 0 ? minY : maxY;
                var z = (i & 4) == 0 ? minZ : maxZ;
                var p = project(new WorldPoint(x, y, z));
                if (!p.IsFinite) return false;
                corners[i] = p;
            }
            for (int plane = 0; plane < 6; plane++) {
                if (AllOutside(corners, plane)) return true;
            }
            return false;
        }

        // The part of the polygon on the inner side of one clip plane.
        internal static List<ClipPoint> ClipPolygon(List<ClipPoint> polygon, int plane) {
            var output = new List<ClipPoint>();
            if (polygon.Count == 0) return output;
            var previous = polygon[polygon.Count - 1];
            var pd = Distance(previous, plane);
            foreach (var current in polygon) {
                var cd = Distance(current, plane);
                if ((pd >= 0) != (cd >= 0)) output.Add(Lerp(previous, current, pd / (pd - cd)));
                if (cd >= 0) output.Add(current);
                previous = current;
                pd = cd;
            }
            return output;
        }

        // The screen ends of the line's part inside the view; false when no part with finite ends lies in front of the camera.
        internal static bool TryProjectLine(ClipPoint from, ClipPoint to, ScreenRect viewport, out ScreenPoint start, out ScreenPoint end) {
            start = default;
            end = default;
            var line = new List<ClipPoint> { from, to };
            if (!from.IsFinite || !to.IsFinite || !ClipLine(line)) return false;
            if (line[0].W <= 0 || line[1].W <= 0) return false;
            start = Screen(line[0], viewport);
            end = Screen(line[1], viewport);
            return true;
        }

        internal static ScreenPoint Screen(ClipPoint p, ScreenRect v) {
            var x = v.X + (p.X / p.W + 1) * v.Width / 2;
            var y = v.Y + (1 - p.Y / p.W) * v.Height / 2;
            return new ScreenPoint(x, y);
        }

        static bool AllOutside(ClipPoint[] corners, int plane) {
            foreach (var corner in corners) {
                if (Distance(corner, plane) >= 0) return false;
            }
            return true;
        }

        // Clips both ends of the line to every plane in place; false when the line lies wholly outside one.
        static bool ClipLine(List<ClipPoint> line) {
            for (int plane = 0; plane < 6; plane++) {
                double a = Distance(line[0], plane), b = Distance(line[1], plane);
                if (a < 0 && b < 0) return false;
                if (a < 0) line[0] = Lerp(line[0], line[1], a / (a - b));
                else if (b < 0) line[1] = Lerp(line[0], line[1], a / (a - b));
            }
            return true;
        }

        // Signed distance to one clip plane, negative outside it.
        static double Distance(ClipPoint p, int plane) => plane switch {
            0 => p.W + p.X,
            1 => p.W - p.X,
            2 => p.W + p.Y,
            3 => p.W - p.Y,
            4 => p.W + p.Z,
            _ => p.W - p.Z,
        };

        static ClipPoint Lerp(ClipPoint a, ClipPoint b, double t) =>
            new ClipPoint(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t, a.W + (b.W - a.W) * t);
    }
}
