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

namespace RailroaderScenePatcher.Families.Crossings {
    // Reads what an island span proposal and the circuit warnings go by: the crossing pads and roads of the loaded map.
    // The game ties neither to a circuit, and the controller is only where the bell sounds, so the candidate nearest the
    // controller is taken.
    internal static class CircuitRouteWorld {
        // The route is sampled this often, so a road's center line crosses the route's line close to the true point.
        const double Step = 2;

        internal static IslandSpan Propose(CircuitRoute route, GameObject controller, NativeTrackPoses poses, TrackLocation click = null) {
            if (route == null || controller == null || poses == null) return IslandProposal.Propose(route, null, null, click);
            var crossing = SceneCoordinates.ToMap(controller.transform.position);
            var atPad = IslandProposal.Propose(route, ReadPads(route, poses, crossing), null, null);
            if (atPad != null) return atPad;
            var roads = ReadRoads(route, poses, crossing);
            return IslandProposal.Propose(route, null, roads, click);
        }

        // The warnings Preview gives for the previewed spans of a circuit on its circuit route; the warning time is the
        // controller's own.
        internal static IReadOnlyList<string> Warnings(
            CircuitRoute route, IReadOnlyList<SpanRange> ranges, GameObject controller, NativeTrackPoses poses) {
            if (route == null || ranges == null || controller == null) return Array.Empty<string>();
            var lights = controller.GetComponent<GradeCrossingController>()?.lightsEtaThreshold;
            if (poses == null) return Texts(CircuitWarnings.Check(route, ranges, null, null, lights));
            var crossing = SceneCoordinates.ToMap(controller.transform.position);
            var pads = ReadPads(route, poses, crossing);
            var roads = ReadRoads(route, poses, crossing);
            return Texts(CircuitWarnings.Check(route, ranges, pads, roads, lights));
        }

        static IReadOnlyList<string> Texts(IReadOnlyList<CircuitWarning> warnings) => warnings.Select(warning => warning.Text).ToArray();

        static IReadOnlyList<RoutePad> ReadPads(CircuitRoute route, NativeTrackPoses poses, Vector3 crossing) {
            return Read("crossing pads", () => Pads(route, poses, crossing));
        }

        static IReadOnlyList<RoadCrossing> ReadRoads(CircuitRoute route, NativeTrackPoses poses, Vector3 crossing) {
            return Read("roads", () => IslandProposal.Roads(Line(route, poses), Roads(), crossing.x, crossing.z));
        }

        static IReadOnlyList<T> Read<T>(string what, Func<IReadOnlyList<T>> read) {
            try {
                return read();
            } catch (Exception e) {
                PatcherLog.Debug($"The circuit editor skipped the {what}: {PatcherLog.Reason(e, useBaseException: true)}");
                return Array.Empty<T>();
            }
        }

        // A crossing pad is a Crossing track marker with the builder of the road surface; its marker location is the road's
        // place on the track.
        static IReadOnlyList<RoutePad> Pads(CircuitRoute route, NativeTrackPoses poses, Vector3 crossing) {
            var found = new List<RoutePad>();
            var builders = Resources.FindObjectsOfTypeAll<TrackCurveMeshBuilder>()
                .Where(b => b != null && SceneHierarchy.Loaded(b.gameObject));
            foreach (var builder in builders) {
                var marker = builder.GetComponent<TrackMarker>();
                var location = marker == null || marker.type != TrackMarkerType.Crossing ? null : marker.Location;
                if (location?.segment == null) continue;
                var at = TrackLocationOf(location.Value);
                if (route.Coordinate(at) == null) continue;
                var position = poses.TrackPose(FollowAnchor.At(at)).Position;
                found.Add(new RoutePad(at, CrossingAccess.Width(builder), Away(position[0], position[2], crossing)));
            }
            return found;
        }

        static TrackLocation TrackLocationOf(Location location) {
            var end = location.end == TrackSegment.End.A ? "a" : "b";
            return new TrackLocation(location.segment.id, end, location.distance);
        }

        static double Away(double x, double z, Vector3 crossing) {
            var dx = x - crossing.x;
            var dz = z - crossing.z;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        // Roads are the game's road paths; the line through their points stands in for the drawn spline.
        static IEnumerable<IReadOnlyList<RoadPoint>> Roads() {
            var found = new List<IReadOnlyList<RoadPoint>>();
            var paths = Resources.FindObjectsOfTypeAll<RiverPath>()
                .Where(IsLoadedRoad);
            foreach (var path in paths) {
                var points = path.TransformedPoints
                    .Select(point => MapPoint(point.position, point.width))
                    .ToArray();
                if (points.Length >= 2) found.Add(points);
            }
            return found;
        }

        static bool IsLoadedRoad(RiverPath path) {
            return path != null && path.style == RiverPath.RiverPathStyle.Road && SceneHierarchy.Loaded(path.gameObject);
        }

        static RoadPoint MapPoint(Vector3 position, double width) {
            var map = SceneCoordinates.ToMap(position);
            return new RoadPoint(map.x, map.z, width);
        }

        static IReadOnlyList<RoutePoint> Line(CircuitRoute route, NativeTrackPoses poses) {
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
}
