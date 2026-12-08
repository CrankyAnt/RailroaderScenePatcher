// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Railroader;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    internal sealed class CoverageRoutes {
        readonly Graph graph = Graph.Shared;
        readonly int revision = CrossingDetectionTrack.Revision;
        internal readonly IReadOnlyList<Vector3>[] Paths;
        internal readonly Color Color;
        // The island span is drawn over the approach spans in its own color, so its place on the circuit route shows.
        internal readonly IReadOnlyList<Vector3>[] IslandPaths;
        internal static readonly Color IslandColor = new Color(1f, .8f, 0f);
        // A bar across the track at each picked end of the circuit route, the start and the end in their own colors.
        internal IReadOnlyList<(IReadOnlyList<Vector3> Path, Color Color)> EndMarks = Array.Empty<(IReadOnlyList<Vector3>, Color)>();
        internal static readonly Color StartColor = Color.white, EndColor = new Color(1f, .45f, .8f);
        const float EndMarkHalfWidth = 3f;
        readonly string stage;
        bool? hadVisibleTriangles;
        internal bool Current => graph == Graph.Shared && revision == CrossingDetectionTrack.Revision;

        internal CoverageRoutes(IReadOnlyList<Vector3>[] paths, CommandBand.WorldMark mark, IReadOnlyList<Vector3>[] island = null) {
            Paths = paths;
            IslandPaths = island ?? Array.Empty<IReadOnlyList<Vector3>>();
            stage = mark == CommandBand.WorldMark.CandidateSelected ? "preview" : "applied";
            var color = CommandBand.WorldColor(mark);
            Color = new Color(color[0], color[1], color[2]);
            PatcherLog.Debug($"Detection route {stage} sampled points per span: {String.Join(", ", paths.Select(path => path.Count))}");
        }

        internal void LogDraw(int triangles) {
            var visible = triangles != 0;
            if (hadVisibleTriangles == visible) return;
            hadVisibleTriangles = visible;
            PatcherLog.Debug("Detection route " + stage + " submitted triangles after clipping: " + triangles);
        }

        internal static CoverageRoutes Preview(IReadOnlyList<SpanRange> ranges) {
            var paths = ranges
                .Select(range => range == null ? Array.Empty<Vector3>() : CrossingDetectionTrack.PreviewRoute(range))
                .ToArray();
            if (paths.Any(path => path.Count < 2))
                throw new InvalidOperationException("The patcher couldn't draw a route for every detection span. Check the span ends.");
            return new CoverageRoutes(paths, CommandBand.WorldMark.CandidateSelected, paths.Length == 3 ? new[] { paths[1] } : null);
        }

        // The bar for one picked end, in map coordinates; null where the track gives no place for it.
        internal static IReadOnlyList<Vector3> EndMark(NativeTrackPoses poses, TrackLocation at) {
            if (poses == null) return null;
            try {
                var pose = poses.TrackPose(FollowAnchor.At(at));
                var center = new Vector3((float)pose.Position[0], (float)pose.Position[1], (float)pose.Position[2]);
                var across = new Quaternion((float)pose.Rotation[0], (float)pose.Rotation[1], (float)pose.Rotation[2],
                    (float)pose.Rotation[3]) * Vector3.right * EndMarkHalfWidth;
                return new[] { center - across, center + across };
            } catch (Exception e) {
                PatcherLog.Debug("Couldn't mark a picked end of the circuit route: " + PatcherLog.Reason(e, useBaseException: true));
                return null;
            }
        }

        // The circuit editor's state before Preview: the circuit route once both ends give one, its island span once it has a place,
        // and a mark at each picked end.
        internal static CoverageRoutes Draft(IReadOnlyList<SpanRange> route, IReadOnlyList<SpanRange> island,
            IReadOnlyList<(IReadOnlyList<Vector3> Path, Color Color)> ends) {
            try {
                IReadOnlyList<Vector3>[] Drawn(IReadOnlyList<SpanRange> ranges) => (ranges ?? Array.Empty<SpanRange>())
                    .Select(range => CrossingDetectionTrack.PreviewRoute(range)).Where(path => path.Count >= 2).ToArray();
                var paths = Drawn(route);
                return paths.Length == 0 && ends.Count == 0 ? null : new CoverageRoutes(paths, CommandBand.WorldMark.CandidateSelected,
                    Drawn(island)) { EndMarks = ends };
            } catch (Exception e) {
                PatcherLog.Debug("Couldn't draw the selected circuit route: " + PatcherLog.Reason(e, useBaseException: true));
                return null;
            }
        }

        internal static CoverageRoutes Read(
            CrossingCoverageScene coverageScene, object target, string circuit, CommandBand.WorldMark mark) {
            try {
                var paths = coverageScene.CircuitSpans(target, circuit).OfType<TrackSpan>()
                    .Select(span => (IReadOnlyList<Vector3>)span.GetPoints().ToArray()).ToArray();
                if (!paths.Any(path => path.Count >= 2)) return null;
                // Of three circuit spans, the middle one is the island.
                var island = paths.Length == 3 && paths[1].Count >= 2 ? new[] { paths[1] } : null;
                return new CoverageRoutes(paths, mark, island);
            } catch (Exception e) {
                PatcherLog.Debug("Couldn't draw the current detection routes: " + PatcherLog.Reason(e, useBaseException: true));
                return null;
            }
        }
    }
}
