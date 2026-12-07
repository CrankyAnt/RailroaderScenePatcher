// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // The span of points along three unit axes, which grows to take in each point; empty until it takes the first.
    internal sealed class AxisBounds {
        readonly WorldPoint[] axes;
        readonly double[] min = { Double.PositiveInfinity, Double.PositiveInfinity, Double.PositiveInfinity };
        readonly double[] max = { Double.NegativeInfinity, Double.NegativeInfinity, Double.NegativeInfinity };

        internal AxisBounds(WorldPoint[] axes) {
            this.axes = axes;
        }

        internal void Take(WorldPoint p) {
            for (int i = 0; i < 3; i++) {
                var along = p.X * axes[i].X + p.Y * axes[i].Y + p.Z * axes[i].Z;
                min[i] = Math.Min(min[i], along);
                max[i] = Math.Max(max[i], along);
            }
        }

        // The box's corners, or null while it is empty.
        internal WorldPoint[] Corners() => min[0] > max[0] ? null : MarkingBoxes.Corners(axes, min, max);
    }
}
