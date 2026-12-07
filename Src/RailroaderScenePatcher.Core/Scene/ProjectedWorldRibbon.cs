// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // A world ribbon on screen: its fill triangles, its centerline triangles and a hit test.
    public sealed class ProjectedWorldRibbon {
        internal ProjectedWorldRibbon(List<ScreenTriangle> ribbon, List<ScreenTriangle> centerline) {
            Ribbon = ribbon;
            Centerline = centerline;
        }

        public IReadOnlyList<ScreenTriangle> Ribbon { get; }
        public IReadOnlyList<ScreenTriangle> Centerline { get; }

        public bool Contains(ScreenPoint point) {
            foreach (var t in Ribbon) {
                if (InTriangle(t, point)) return true;
            }
            return false;
        }

        // Inside or on the edge, whichever way the triangle winds.
        static bool InTriangle(ScreenTriangle t, ScreenPoint point) {
            var a = ConvexHull.Cross(t.A, t.B, point);
            var b = ConvexHull.Cross(t.B, t.C, point);
            var c = ConvexHull.Cross(t.C, t.A, point);
            return (a >= 0 && b >= 0 && c >= 0) || (a <= 0 && b <= 0 && c <= 0);
        }
    }
}
