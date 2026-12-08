// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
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

    // The indices of one evidence list, filed by the 64 m map cells their ground extent covers. An index whose extent is no
    // finite rectangle, or covers more than 4096 cells, is read for every box.
    sealed class MapCells {
        const double Cell = 64;
        const long MostCells = 4096;

        readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();
        readonly List<int> everywhere = new List<int>();

        internal MapCells(int count) {
            Count = count;
        }

        // The length of the list the indices point into.
        internal int Count { get; }

        internal void FileEverywhere(int index) => everywhere.Add(index);

        internal void File(int index, GroundExtent extent) {
            if (!CellRange.TryOf(extent, out var range)) {
                everywhere.Add(index);
                return;
            }
            for (var x = range.X0; x <= range.X1; x++) {
                for (var z = range.Z0; z <= range.Z1; z++) {
                    var key = Key(x, z);
                    if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<int>();
                    list.Add(index);
                }
            }
        }

        // Every index whose extent lies within reach of the box on both axes, and the indices read for every box, in list order.
        internal IReadOnlyList<int> Near(SceneBox box, double reach) {
            var reached = new GroundExtent(box.Min[0] - reach, box.Max[0] + reach, box.Min[2] - reach, box.Max[2] + reach);
            if (!CellRange.TryOf(reached, out var range)) return Enumerable.Range(0, Count).ToArray();
            var found = new HashSet<int>(everywhere);
            for (var x = range.X0; x <= range.X1; x++) {
                for (var z = range.Z0; z <= range.Z1; z++) {
                    if (cells.TryGetValue(Key(x, z), out var list)) found.UnionWith(list);
                }
            }
            var ordered = found.ToArray();
            Array.Sort(ordered);
            return ordered;
        }

        static long Key(long x, long z) => (x << 32) ^ (z & 0xFFFFFFFFL);

        // The cells an extent covers, from the cell of its lowest corner to the cell of its highest, both included.
        readonly struct CellRange {
            CellRange(long x0, long x1, long z0, long z1) {
                X0 = x0;
                X1 = x1;
                Z0 = z0;
                Z1 = z1;
            }

            internal long X0 { get; }
            internal long X1 { get; }
            internal long Z0 { get; }
            internal long Z1 { get; }

            // False when the extent is no finite rectangle, lies beyond the cell keys' reach, or covers too many cells.
            internal static bool TryOf(GroundExtent extent, out CellRange range) {
                range = default;
                if (!extent.Finite || extent.X1 < extent.X0 || extent.Z1 < extent.Z0) return false;
                var x0 = Math.Floor(extent.X0 / Cell);
                var x1 = Math.Floor(extent.X1 / Cell);
                var z0 = Math.Floor(extent.Z0 / Cell);
                var z1 = Math.Floor(extent.Z1 / Cell);
                if (BeyondKeys(x0) || BeyondKeys(x1) || BeyondKeys(z0) || BeyondKeys(z1)) return false;
                range = new CellRange((long)x0, (long)x1, (long)z0, (long)z1);
                return (range.X1 - range.X0 + 1) * (range.Z1 - range.Z0 + 1) <= MostCells;
            }

            static bool BeyondKeys(double cell) => Math.Abs(cell) > Int32.MaxValue;
        }
    }
}
