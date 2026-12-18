// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Map.Runtime.MaskComponents;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track.Crossings;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings;

internal static class CircuitRouteWorld {
    const double Step = 2;

    internal static IslandSpan? Propose(CircuitRoute route, GameObject? controller, NativeTrackPoses? poses, TrackLocation? click = null) {
        if (route == null || controller == null || poses == null) return IslandProposal.Propose(route, null, null, click);
        var crossing = SceneCoordinates.ToMap(controller.transform.position);
        var atPad = IslandProposal.Propose(route, Read("crossing pads", () => Pads(route, poses, crossing)), null, null);
        if (atPad != null) return atPad;
        var roads = Read("roads", () => IslandProposal.Roads(Line(route, poses), Roads(), crossing.x, crossing.z));
        return IslandProposal.Propose(route, null, roads, click);
    }
    internal static IReadOnlyList<string> Warnings(CircuitRoute? route, IReadOnlyList<SpanRange> ranges, GameObject? controller, NativeTrackPoses? poses) {
        if (route == null || ranges == null || controller == null) return Array.Empty<string>();
        var gate = controller.GetComponent<GradeCrossingController>();
        var lights = gate != null ? gate.lightsEtaThreshold : (float?)null;
        IReadOnlyList<CircuitWarning> warnings;
        IReadOnlyList<ApproachCheck> approaches;
        if (poses == null) warnings = CircuitWarnings.Check(route, ranges, null, null, lights, out approaches);
        else {
            var crossing = SceneCoordinates.ToMap(controller.transform.position);
            warnings = CircuitWarnings.Check(route, ranges, Read("crossing pads", () => Pads(route, poses, crossing)),
                Read("roads", () => IslandProposal.Roads(Line(route, poses), Roads(), crossing.x, crossing.z)), lights, out approaches);
        }
        if (PatcherLog.DebugEnabled) LogApproaches(approaches, lights);
        return Texts(warnings);
    }
    static string[] Texts(IReadOnlyList<CircuitWarning> warnings) => warnings.Select(warning => warning.Text).ToArray();

    static void LogApproaches(IReadOnlyList<ApproachCheck> checks, double? lights) {
        if (checks.Count == 0) PatcherLog.Debug("Detection route preview approach checks: none (lights warning time " +
            (lights is double time ? Number(time) + " s" : "unknown") + ", or no approach span lies on the route)");
        foreach (var check in checks) PatcherLog.Debug("Detection route preview " + Describe(check));
    }

    static string Describe(ApproachCheck check) =>
        CircuitCoverage.RoleCaption(CircuitCoverage.Roles[check.Role]) + " check: " + Number(check.Length) + " m long, needs " +
        Number(check.Needed) + " m at " + check.LineSpeed + " mph for " + Number(check.WarningTime) + " s (" +
        (check.OwnLimit ? "lowest own speed limit" : "default " + CircuitWarnings.DefaultLineSpeed + " mph for a segment without one") +
        "), " + (check.Warns ? "warns" : "no warning") + ". Segments: " + String.Join(", ", check.SpeedLimits.Select(limit =>
            limit.Segment + " " + (limit.SpeedLimit > 0 ? limit.SpeedLimit + " mph" : "no own limit")));

    static string Number(double value) => ShownNumber.Text(Math.Round(value, 3));
    static IReadOnlyList<T> Read<T>(string what, Func<IReadOnlyList<T>> read) {
        try { return read(); }
        catch (Exception e) {
            PatcherLog.Debug("The circuit editor skipped the " + what + ": " + PatcherLog.Reason(e, useBaseException: true));
            return Array.Empty<T>();
        }
    }
    static List<RoutePad> Pads(CircuitRoute route, NativeTrackPoses poses, Vector3 crossing) {
        var found = new List<RoutePad>();
        foreach (var builder in Resources.FindObjectsOfTypeAll<TrackCurveMeshBuilder>().Where(b => b != null && SceneHierarchy.Loaded(b.gameObject))) {
            var marker = builder.GetComponent<TrackMarker>();
            var location = marker == null || marker.type != TrackMarkerType.Crossing ? null : marker.Location;
            if (location?.segment == null) continue;
            var at = new TrackLocation(location.Value.segment.id, location.Value.end == TrackSegment.End.A ? "a" : "b", location.Value.distance);
            if (route.Coordinate(at) == null) continue;
            var position = poses.TrackPose(FollowAnchor.At(at)).Position;
            found.Add(new RoutePad(at, CrossingAccess.Width(builder), Away(position[0], position[2], crossing)));
        }
        return found;
    }
    static double Away(double x, double z, Vector3 crossing) => Math.Sqrt((x - crossing.x) * (x - crossing.x) + (z - crossing.z) * (z - crossing.z));
    static List<IReadOnlyList<RoadPoint>> Roads() {
        var found = new List<IReadOnlyList<RoadPoint>>();
        foreach (var path in Resources.FindObjectsOfTypeAll<RiverPath>().Where(p => p != null && p.style == RiverPath.RiverPathStyle.Road && SceneHierarchy.Loaded(p.gameObject))) {
            var points = path.TransformedPoints.Select(point => { var map = SceneCoordinates.ToMap(point.position); return new RoadPoint(map.x, map.z, point.width); }).ToArray();
            if (points.Length >= 2) found.Add(points);
        }
        return found;
    }
    static List<RoutePoint> Line(CircuitRoute route, NativeTrackPoses poses) {
        var line = new List<RoutePoint>();
        var steps = Math.Max(1, (int)Math.Ceiling(route.Length / Step));
        for (var i = 0; i <= steps; i++) {
            var along = route.Length * i / steps;
            var position = poses.TrackPose(FollowAnchor.At(route.At(along))).Position;
            line.Add(new RoutePoint(along, position[0], position[2]));
        }
        return line;
    }
}
