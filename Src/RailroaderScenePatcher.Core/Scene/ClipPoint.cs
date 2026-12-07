// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

namespace RailroaderScenePatcher.Core.Scene {
    // A point in homogeneous clip space, as a camera projection returns it.
    public readonly struct ClipPoint {
        public ClipPoint(double x, double y, double z, double w) {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        public double X { get; }
        public double Y { get; }
        public double Z { get; }
        public double W { get; }

        internal bool IsFinite =>
            PlacementMath.IsFinite(X) && PlacementMath.IsFinite(Y) && PlacementMath.IsFinite(Z) && PlacementMath.IsFinite(W);
    }
}
