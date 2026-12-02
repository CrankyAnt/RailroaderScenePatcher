// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher {
    internal sealed class CoverageRoutes {
        readonly Graph graph = Graph.Shared;
        readonly int revision = CrossingDetectionTrack.Revision;
        internal readonly IReadOnlyList<Vector3>[] Paths;
        internal readonly Color Color;
        readonly string stage;
        bool? hadVisibleTriangles;
        internal bool Current => graph == Graph.Shared && revision == CrossingDetectionTrack.Revision;

        internal CoverageRoutes(IReadOnlyList<Vector3>[] paths, CommandBand.WorldMark mark) {
            Paths = paths;
            stage = mark == CommandBand.WorldMark.CandidateSelected ? "preview" : "applied";
            var color = CommandBand.WorldColor(mark);
            Color = new Color(color[0], color[1], color[2]);
            PatcherLog.Debug("Detection route " + stage + " sampled points per span: " + String.Join(", ", paths.Select(path => path.Count)));
        }

        internal void LogDraw(int triangles) {
            var visible = triangles != 0;
            if (hadVisibleTriangles == visible) return;
            hadVisibleTriangles = visible;
            PatcherLog.Debug("Detection route " + stage + " submitted triangles after clipping: " + triangles);
        }
    }

    public sealed partial class PatcherBehaviour {
        CoverageRoutes appliedCoverageRoutes;

        static CoverageRoutes PreviewCoverageRoutes(IReadOnlyList<SpanRange> ranges) {
            var paths = ranges.Select(range => range == null ? Array.Empty<Vector3>() : CrossingDetectionTrack.PreviewRoute(range)).ToArray();
            if (paths.Any(path => path.Count < 2))
                throw new InvalidOperationException("The patcher couldn't draw a route for every detection span. Check the span ends.");
            return new CoverageRoutes(paths, CommandBand.WorldMark.CandidateSelected);
        }

        CoverageRoutes ReadCoverageRoutes(object target, string circuit, CommandBand.WorldMark mark) {
            try {
                var paths = crossingCoverageScene.CircuitSpans(target, circuit).OfType<TrackSpan>()
                    .Select(span => (IReadOnlyList<Vector3>)span.GetPoints().ToArray()).ToArray();
                return paths.Any(path => path.Count >= 2) ? new CoverageRoutes(paths, mark) : null;
            } catch (Exception e) {
                PatcherLog.Debug("Couldn't draw the current detection routes: " + PatcherLog.Reason(e, useBaseException: true));
                return null;
            }
        }

        void ShowAppliedCoverageRoutes(object target, string circuit) =>
            appliedCoverageRoutes = ReadCoverageRoutes(target, circuit, CommandBand.WorldMark.Relation);

        CoverageRoutes ShownCoverageRoutes() {
            if (inspectorTab.Value != ConnectionsTab || presentation.Compact || FileLocked || guided.Enabled || inventory?.IsStale == true) return null;
            if (preparedCoverage?.Matches(coverageFields) == true) return preparedCoverage.Routes;
            return appliedCoverageRoutes?.Current == true ? appliedCoverageRoutes : null;
        }
    }
}
