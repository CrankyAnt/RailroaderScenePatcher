// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace RailroaderScenePatcher.Core.Scene {
    // Spans and track segments filed by map cell, so a box reads only those whose extent can come within reach of it.
    // A span or segment whose extent is no finite rectangle, or covers too many cells, is read for every box. The
    // candidates come back in list order, so the rules see what a walk over the whole list would let through.
    sealed class EvidenceGrid {
        static readonly ConditionalWeakTable<ISceneEvidence, EvidenceGrid> Grids = new ConditionalWeakTable<ISceneEvidence, EvidenceGrid>();

        readonly MapCells spans;
        readonly MapCells track;

        EvidenceGrid(ISceneEvidence evidence) {
            var spanList = evidence.Spans;
            var trackList = evidence.Track;
            spans = new MapCells(spanList.Count);
            track = new MapCells(trackList.Count);
            for (var i = 0; i < spans.Count; i++) {
                var span = spanList[i];
                if (span == null) spans.FileEverywhere(i);
                else if (!span.Empty) spans.File(i, span.Extent);
            }
            for (var i = 0; i < track.Count; i++) {
                var segment = trackList[i];
                if (segment == null) track.FileEverywhere(i);
                else if (!segment.Empty) track.File(i, segment.Extent);
            }
        }

        // The evidence's grid, built again when its lists have grown since.
        internal static EvidenceGrid Of(ISceneEvidence evidence) {
            if (Grids.TryGetValue(evidence, out var grid) && grid.Current(evidence)) return grid;
            if (grid != null) Grids.Remove(evidence);
            grid = new EvidenceGrid(evidence);
            Grids.Add(evidence, grid);
            return grid;
        }

        internal IReadOnlyList<int> SpansNear(SceneBox box, double reach) => spans.Near(box, reach);

        internal IReadOnlyList<int> TrackNear(SceneBox box, double reach) => track.Near(box, reach);

        bool Current(ISceneEvidence evidence) => spans.Count == evidence.Spans.Count && track.Count == evidence.Track.Count;
    }
}
