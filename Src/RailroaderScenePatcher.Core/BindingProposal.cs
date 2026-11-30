// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core {
    public sealed class BindingProposal {
        // Use the native Map Editor's track lookup radius. Keep near ties visible so a split
        // endpoint or overlapping track doesn't silently choose one segment.
        public const float LookupRadius = 25f;
        const double TieDistance = 0.1;
        public IReadOnlyList<TrackLocation> Candidates { get; }

        BindingProposal(IReadOnlyList<TrackLocation> candidates) { Candidates = candidates; }

        public static BindingProposal Find(IEnumerable<(TrackLocation Location, double Offset)> projections) {
            var nearby = projections.Where(item => item.Offset >= 0 && item.Offset <= LookupRadius).ToArray();
            if (nearby.Length == 0) return new BindingProposal(Array.Empty<TrackLocation>());
            var limit = nearby.Min(item => item.Offset) + TieDistance;
            return new BindingProposal(Array.AsReadOnly(nearby.Where(item => item.Offset <= limit)
                .Select(item => item.Location).OrderBy(at => at.Segment, StringComparer.Ordinal).ToArray()));
        }
    }
}
