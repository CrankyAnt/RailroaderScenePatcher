// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // The convex hull of screen points by the monotone chain, in counter-clockwise order for y up.
    internal static class ConvexHull {
        // Sorts the given list in place; returns it unchanged when it has fewer than three points.
        internal static List<ScreenPoint> Hull(List<ScreenPoint> points) {
            points.Sort((a, b) => a.X == b.X ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
            if (points.Count < 3) return points;
            var hull = new List<ScreenPoint>();
            foreach (var p in points) Push(hull, p, 1);
            var lower = hull.Count;
            for (int i = points.Count - 2; i >= 0; i--) Push(hull, points[i], lower);
            hull.RemoveAt(hull.Count - 1);
            return hull;
        }

        // Twice the signed area of the triangle a, b, c: positive when c lies left of a to b.
        internal static double Cross(ScreenPoint a, ScreenPoint b, ScreenPoint c) =>
            (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

        // Adds p after dropping the last points that p would not turn left from, keeping the first keep points.
        static void Push(List<ScreenPoint> hull, ScreenPoint p, int keep) {
            while (hull.Count > keep && Cross(hull[hull.Count - 2], hull[hull.Count - 1], p) <= 0) hull.RemoveAt(hull.Count - 1);
            hull.Add(p);
        }
    }
}
