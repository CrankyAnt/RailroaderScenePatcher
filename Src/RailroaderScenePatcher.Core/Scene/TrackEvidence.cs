// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // One track segment as sampled points, with its extent, so a box far from the segment skips its points.
    public sealed class TrackEvidence {
        public TrackEvidence(IReadOnlyList<double[]> points) {
            Points = points;
            Extent = GroundExtent.Of(points);
        }

        public IReadOnlyList<double[]> Points { get; }
        internal GroundExtent Extent { get; }
        internal bool Empty => Points.Count == 0;

        internal bool Within(SceneBox box, double reach) => Points.Count != 0 && box.Distance(Extent) <= reach;
    }
}
