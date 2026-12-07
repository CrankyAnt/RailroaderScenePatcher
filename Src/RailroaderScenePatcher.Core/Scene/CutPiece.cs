// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

namespace RailroaderScenePatcher.Core.Scene {
    // One box, or one ground-sampled slice of it, as the frame cutter sees it.
    internal sealed class CutPiece {
        internal WorldPoint[] Corners;
        // Ground height under the slice, or null where unknown.
        internal double? Height;
        // Whether the slice reaches above the ground.
        internal bool Above;
        // Whether this is the undivided box rather than a slice.
        internal bool Whole;
        // The slice's fractions along the box axes: low and high per axis.
        internal double[] Range;
    }
}
