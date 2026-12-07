// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // An axis-aligned box in map coordinates.
    public sealed class SceneBox {
        public SceneBox(double[] min, double[] max) {
            Min = min;
            Max = max;
        }

        public double[] Min { get; }
        public double[] Max { get; }
        public double Foot => Math.Max(Max[0] - Min[0], Max[2] - Min[2]);
        public double Height => Max[1] - Min[1];

        // Whether the point lies over or under the box.
        internal bool Holds(double[] p) => p[0] >= Min[0] && p[0] <= Max[0] && p[2] >= Min[2] && p[2] <= Max[2];

        internal double Distance(double[] p) => Distance(new GroundExtent(p[0], p[0], p[2], p[2]));

        // Ground distance from the box to the extent; zero where they overlap.
        internal double Distance(GroundExtent extent) {
            var dx = Math.Max(Math.Max(Min[0] - extent.X1, 0), extent.X0 - Max[0]);
            var dz = Math.Max(Math.Max(Min[2] - extent.Z1, 0), extent.Z0 - Max[2]);
            return Math.Sqrt(Square(dx) + Square(dz));
        }

        internal static SceneBox Union(SceneBox a, SceneBox b) {
            if (a == null) return b;
            if (b == null) return a;
            var min = new[] { Math.Min(a.Min[0], b.Min[0]), Math.Min(a.Min[1], b.Min[1]), Math.Min(a.Min[2], b.Min[2]) };
            var max = new[] { Math.Max(a.Max[0], b.Max[0]), Math.Max(a.Max[1], b.Max[1]), Math.Max(a.Max[2], b.Max[2]) };
            return new SceneBox(min, max);
        }

        static double Square(double v) => v * v;
    }
}
