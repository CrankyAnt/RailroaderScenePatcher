// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Map.Runtime.MaskComponents;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings;

internal static class CircuitRouteWorld
{
    const double Step = 2;

    internal static ProposedIsland Propose(CircuitRoute route, GameObject? controller, NativeTrackPoses? poses)
    {
        var pads = ReadPads(route, controller, poses);
        var atPad = IslandProposal.Propose(route, pads, null, null);
        if (atPad != null)
            return new ProposedIsland(atPad);
        var roads = ReadRoads(route, controller, poses);
        return new ProposedIsland(
            IslandProposal.Propose(route, null, roads, null),
            (pads == null ? CrossingSurfaces.Pads : CrossingSurfaces.None)
                | (roads == null ? CrossingSurfaces.Roads : CrossingSurfaces.None)
        );
    }

    internal static IReadOnlyList<CircuitWarning> Warnings(
        CircuitRoute route,
        IReadOnlyList<SpanRange> ranges,
        GameObject? controller,
        NativeTrackPoses? poses
    )
    {
        var gate = controller == null ? null : controller.GetComponent<GradeCrossingController>();
        var lights = gate != null ? gate.lightsEtaThreshold : (float?)null;
        return CircuitWarnings.Check(
            route,
            ranges,
            ReadPads(route, controller, poses),
            ReadRoads(route, controller, poses),
            lights
        );
    }

    static IReadOnlyList<RoutePad>? ReadPads(CircuitRoute route, GameObject? controller, NativeTrackPoses? poses) =>
        Read("crossing pads", controller, poses, (track, crossing) => Pads(route, track, crossing));

    static IReadOnlyList<RoadCrossing>? ReadRoads(
        CircuitRoute route,
        GameObject? controller,
        NativeTrackPoses? poses
    ) =>
        Read("roads", controller, poses, (track, crossing) =>
            IslandProposal.Roads(Line(route, track), Roads(), crossing.x, crossing.z)
        );

    static IReadOnlyList<T>? Read<T>(
        string what,
        GameObject? controller,
        NativeTrackPoses? poses,
        Func<NativeTrackPoses, Vector3, IReadOnlyList<T>> read
    )
    {
        try
        {
            if (controller == null)
                throw new InvalidOperationException("the crossing controller no longer exists");
            if (poses == null)
                throw new InvalidOperationException("the patcher can't access the track graph in this game build");
            return read(poses, SceneCoordinates.ToMap(controller.transform.position));
        }
        catch (Exception e)
        {
            PatcherLog.Debug(
                "The circuit editor couldn't read the " + what + ": " + PatcherLog.Reason(e, useBaseException: true)
            );
            return null;
        }
    }

    static List<RoutePad> Pads(CircuitRoute route, NativeTrackPoses poses, Vector3 crossing)
    {
        var found = new List<RoutePad>();
        foreach (
            var builder in Resources
                .FindObjectsOfTypeAll<TrackCurveMeshBuilder>()
                .Where(b => b != null && SceneHierarchy.Loaded(b.gameObject))
        )
        {
            var marker = builder.GetComponent<TrackMarker>();
            var location = marker == null || !CrossingPadWorld.IsPadType(marker.type) ? null : marker.Location;
            if (location?.segment == null)
                continue;
            var at = new TrackLocation(
                location.Value.segment.id,
                location.Value.end == TrackSegment.End.A ? "a" : "b",
                location.Value.distance
            );
            if (route.Coordinate(at) == null)
                continue;
            var position = poses.TrackPose(FollowAnchor.At(at)).Position;
            found.Add(new RoutePad(at, CrossingAccess.Width(builder), Away(position[0], position[2], crossing)));
        }
        return found;
    }

    static double Away(double x, double z, Vector3 crossing) =>
        Math.Sqrt((x - crossing.x) * (x - crossing.x) + (z - crossing.z) * (z - crossing.z));

    static List<IReadOnlyList<RoadPoint>> Roads()
    {
        var found = new List<IReadOnlyList<RoadPoint>>();
        foreach (
            var path in Resources
                .FindObjectsOfTypeAll<RiverPath>()
                .Where(p =>
                    p != null && p.style == RiverPath.RiverPathStyle.Road && SceneHierarchy.Loaded(p.gameObject)
                )
        )
        {
            var points = path
                .TransformedPoints.Select(point =>
                {
                    var map = SceneCoordinates.ToMap(point.position);
                    return new RoadPoint(map.x, map.z, point.width);
                })
                .ToArray();
            if (points.Length >= 2)
                found.Add(points);
        }
        return found;
    }

    static List<RoutePoint> Line(CircuitRoute route, NativeTrackPoses poses)
    {
        var line = new List<RoutePoint>();
        var steps = Math.Max(1, (int)Math.Ceiling(route.Length / Step));
        for (var i = 0; i <= steps; i++)
        {
            var along = route.Length * i / steps;
            var position = poses.TrackPose(FollowAnchor.At(route.At(along))).Position;
            line.Add(new RoutePoint(along, position[0], position[2]));
        }
        return line;
    }
}
