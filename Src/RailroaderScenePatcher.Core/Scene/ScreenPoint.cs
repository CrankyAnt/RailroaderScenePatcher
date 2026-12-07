// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

namespace RailroaderScenePatcher.Core.Scene {
    // A point in screen pixels, y down.
    public readonly struct ScreenPoint {
        public ScreenPoint(double x, double y) {
            X = x;
            Y = y;
        }

        public double X { get; }
        public double Y { get; }
    }
}
