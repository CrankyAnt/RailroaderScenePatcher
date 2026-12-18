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

namespace RailroaderScenePatcher.World;

internal sealed class CoverageRoutes {
    readonly Graph graph = Graph.Shared;
    readonly int revision = CrossingDetectionTrack.Revision;
    internal readonly IReadOnlyList<Vector3>[] Paths;
    internal readonly Color Color;
    internal readonly IReadOnlyList<Vector3>[] IslandPaths;
    internal static readonly Color IslandColor = new Color(1f, .8f, 0f);
    internal IReadOnlyList<(IReadOnlyList<Vector3> Path, Color Color)> EndMarks = Array.Empty<(IReadOnlyList<Vector3>, Color)>();
    internal static readonly Color StartColor = Color.white, EndColor = new Color(1f, .45f, .8f);
    const float EndMarkHalfWidth = 3f;
    readonly string stage;
    bool? hadVisibleTriangles;
    internal bool Current => graph == Graph.Shared && revision == CrossingDetectionTrack.Revision;

    internal CoverageRoutes(IReadOnlyList<Vector3>[] paths, WorldSelectionOverlay.WorldMark mark, IReadOnlyList<Vector3>[]? island = null) {
        Paths = paths;
        IslandPaths = island ?? Array.Empty<IReadOnlyList<Vector3>>();
        stage = mark == WorldSelectionOverlay.WorldMark.CandidateSelected ? "preview" : "applied";
        Color = WorldSelectionOverlay.Tone(mark);
        PatcherLog.Debug("Detection route " + stage + " sampled points per span: " + String.Join(", ", paths.Select(path => path.Count)));
        if (PatcherLog.DebugEnabled)
            PatcherLog.Debug("Detection route " + stage + " span shapes: " + String.Join("; ", paths.Select(Shape)));
    }

    static string Shape(IReadOnlyList<Vector3> path) {
        if (path.Count < 2) return "none";
        var along = 0f;
        for (var i = 1; i < path.Count; i++) along += Vector3.Distance(path[i - 1], path[i]);
        Vector3 first = path[0], last = path[path.Count - 1], chord = last - first;
        var off = 0f;
        foreach (var point in path) {
            var t = chord.sqrMagnitude == 0 ? 0 : Mathf.Clamp01(Vector3.Dot(point - first, chord) / chord.sqrMagnitude);
            off = Mathf.Max(off, Vector3.Distance(point, first + chord * t));
        }
        return ShownNumber.Text(along) + " m along, " + ShownNumber.Text(chord.magnitude) + " m chord, " + ShownNumber.Text(off) +
            " m off the chord, from " + Map(first) + " to " + Map(last);
    }

    static string Map(Vector3 point) => ShownNumber.Text(point.x) + "/" + ShownNumber.Text(point.y) + "/" + ShownNumber.Text(point.z);

    internal void LogDraw(int triangles) {
        var visible = triangles != 0;
        if (hadVisibleTriangles == visible) return;
        hadVisibleTriangles = visible;
        PatcherLog.Debug("Detection route " + stage + " submitted triangles after clipping: " + triangles);
    }

    internal static CoverageRoutes Preview(IReadOnlyList<SpanRange> ranges) {
        var paths = ranges.Select(range => range == null ? Array.Empty<Vector3>() : CrossingDetectionTrack.PreviewRoute(range)).ToArray();
        if (paths.Any(path => path.Count < 2))
            throw new InvalidOperationException("The patcher couldn't draw a route for every detection span. Check the span ends.");
        return new CoverageRoutes(paths, WorldSelectionOverlay.WorldMark.CandidateSelected, paths.Length == 3 ? new[] { paths[1] } : null);
    }

    internal static IReadOnlyList<Vector3>? EndMark(NativeTrackPoses? poses, TrackLocation at) {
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

    internal static CoverageRoutes? Draft(IReadOnlyList<SpanRange>? route, IReadOnlyList<SpanRange>? island,
        IReadOnlyList<(IReadOnlyList<Vector3> Path, Color Color)> ends) {
        try {
            IReadOnlyList<Vector3>[] Drawn(IReadOnlyList<SpanRange>? ranges) => (ranges ?? Array.Empty<SpanRange>())
                .Select(range => CrossingDetectionTrack.PreviewRoute(range)).Where(path => path.Count >= 2).ToArray();
            var paths = Drawn(route);
            return paths.Length == 0 && ends.Count == 0 ? null : new CoverageRoutes(paths, WorldSelectionOverlay.WorldMark.CandidateSelected,
                Drawn(island)) { EndMarks = ends };
        } catch (Exception e) {
            PatcherLog.Debug("Couldn't draw the selected circuit route: " + PatcherLog.Reason(e, useBaseException: true));
            return null;
        }
    }

    internal static CoverageRoutes? Read(CrossingCoverageScene coverageScene, object target, CircuitKey circuit, WorldSelectionOverlay.WorldMark mark) {
        try {
            var paths = coverageScene.CircuitSpans(target, circuit).OfType<TrackSpan>()
                .Select(span => (IReadOnlyList<Vector3>)span.GetPoints().ToArray()).ToArray();
            return paths.Any(path => path.Count >= 2) ? new CoverageRoutes(paths, mark, paths.Length == 3 && paths[1].Count >= 2 ? new[] { paths[1] } : null) : null;
        } catch (Exception e) {
            PatcherLog.Debug("Couldn't draw the current detection routes: " + PatcherLog.Reason(e, useBaseException: true));
            return null;
        }
    }
}
