// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

namespace RailroaderScenePatcher.Core.Scene {
    public readonly struct WorldPoint {
        public WorldPoint(double x, double y, double z) {
            X = x;
            Y = y;
            Z = z;
        }

        public double X { get; }
        public double Y { get; }
        public double Z { get; }

        internal bool IsFinite => PlacementMath.IsFinite(X) && PlacementMath.IsFinite(Y) && PlacementMath.IsFinite(Z);
    }
}
