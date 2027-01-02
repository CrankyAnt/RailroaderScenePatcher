// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Game.Mow;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal sealed class NativeTrackPoses : ITrackPoseScene, ISegmentGeometry, IContinuousTrack
{
    internal static ReferenceStatus FollowAnchorStatus(FollowAnchor anchor)
    {
        if (anchor == null)
            return ReferenceStatus.Unverified;
        try
        {
            var graph = Graph.Shared;
            if (graph == null)
                return ReferenceStatus.Unverified;
            object? member =
                anchor.Node is string node ? graph.GetNode(node)
                : anchor.Location is { } location ? graph.GetSegment(location.Segment)
                : null;
            return member == null ? ReferenceStatus.Missing : ReferenceStatus.Observed;
        }
        catch (Exception)
        {
            return ReferenceStatus.Unverified;
        }
    }

    public bool HasTrackGraph => Graph.Shared != null;

    internal NativeTrackPoses()
    {
        if (!TrackMarkerAccess.HasMarkerLocation)
            throw new MissingFieldException(typeof(TrackMarker).FullName, "_location");
    }

    internal static double[]? MarkerPoint(GameObject? go) => MarkerPose(go)?.Position;

    internal static TrackPose? MarkerPose(GameObject? go)
    {
        if (!TrackMarkerAccess.HasMarkerLocation)
            return null;
        var marker = go == null ? null : go.GetComponent<TrackMarker>();
        if (marker == null)
            return null;
        try
        {
            var at = TrackMarkerAccess.SerializedLocation(marker);
            if (!(at.segmentId is { Length: > 0 } segment))
                return null;
            var end = at.end == TrackSegment.End.A ? "a" : "b";
            return PoseOf(FollowAnchor.At(new TrackLocation(segment, end, at.distance)));
        }
        catch (Exception)
        {
            return null;
        }
    }

    public TrackPose TrackPose(FollowAnchor anchor) => PoseOf(anchor);

    public bool HasNode(string node) =>
        (Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable")).GetNode(node) != null;

    static readonly bool hasNodeSegments =
        MemberCheck.Method<Graph>("GetNode", typeof(TrackNode), typeof(string))
        && MemberCheck.Method<Graph>("SegmentsConnectedTo", typeof(IReadOnlyList<TrackSegment>), typeof(TrackNode))
        && MemberCheck.Field<TrackSegment>("id", typeof(string));

    internal static IReadOnlyList<string> SegmentsAt(string node) =>
        hasNodeSegments ? ReadSegmentsAt(node) : Array.Empty<string>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string[] ReadSegmentsAt(string node)
    {
        var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        var found = shared.GetNode(node);
        return found == null
            ? Array.Empty<string>()
            : shared.SegmentsConnectedTo(found).Select(segment => segment.id).ToArray();
    }

    static readonly bool hasSegmentState =
        MemberCheck.Property<TrackSegment>("GroupEnabled", typeof(bool))
        && MemberCheck.Property<TrackSegment>("ConstructionState", typeof(TrackConstructionState))
        && MemberCheck.Method<TrackConditionController>(
            "GetUnconstructedState",
            typeof(TrackConstructionState),
            typeof(TrackSegment)
        )
        && MemberCheck.Field<TrackConditionController>("profile", typeof(TrackMaintenanceProfile))
        && MemberCheck.Field<TrackMaintenanceProfile>(
            "constructionRequirements",
            typeof(TrackMaintenanceProfile.ConstructionRequirement[])
        );
    static readonly Dictionary<TrackConstructionState, string[]> phases = new();
    static TrackMaintenanceProfile? phaseOrder;

    public SegmentBuild? BuildOf(string segment)
    {
        MemberCheck.Require(hasSegmentState, "The construction state of track segments is unavailable");
        return ReadBuild(segment);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static SegmentBuild? ReadBuild(string segment)
    {
        var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        var track = shared.GetSegment(segment);
        return track == null
            ? null
            : new SegmentBuild(
                track.GroupEnabled,
                Phases(TrackConditionController.GetUnconstructedState(track)),
                Phases(track.ConstructionState)
            );
    }

    static string[] Phases(TrackConstructionState state)
    {
        var profile = Profile;
        if (phaseOrder != profile)
        {
            phaseOrder = profile;
            phases.Clear();
        }
        return phases.TryGetValue(state, out var names)
            ? names
            : phases[state] = InBuildOrder(state).Select(NameOf).ToArray();
    }

    static TrackMaintenanceProfile? Profile
    {
        get
        {
            var controller = TrackConditionController.Shared;
            return controller == null ? null : controller.profile;
        }
    }

    internal static IEnumerable<TrackConstructionState> InBuildOrder(TrackConstructionState state)
    {
        var profile = Profile;
        var buildOrder =
            profile == null
                ? Enumerable.Empty<TrackConstructionState>()
                : profile.constructionRequirements.Select(requirement => requirement.constructionState);
        return buildOrder
            .Concat(Enum.GetValues(typeof(TrackConstructionState)).Cast<TrackConstructionState>())
            .Distinct()
            .Where(phase => phase != 0 && (phase & (phase - 1)) == 0 && (state & phase) != 0);
    }

    internal static string NameOf(TrackConstructionState phase)
    {
        var name = phase.ToString().Substring("Needs".Length);
        return Char.ToLowerInvariant(name[0]) + name.Substring(1);
    }

    static TrackPose PoseOf(FollowAnchor anchor)
    {
        var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        if (anchor.Node != null)
        {
            var node = shared.GetNode(anchor.Node)
                ?? throw new InvalidPatchDefinitionException(
                    "Track " + anchor.Display + " refers to a missing track node"
                );
            return Pose(node.Position, node.Rotation, anchor);
        }
        var at = anchor.Location
            ?? throw new InvalidOperationException("Track " + anchor.Display + " has no track location");
        var lengths = LengthsIn(shared, at.Segment);
        if (TrackLocationRule.Problem(at, lengths) is { } problem)
            throw new InvalidPatchDefinitionException(problem);
        at = TrackLocationRule.InGame(at, lengths);
        var native = new Location(
            shared.GetSegment(at.Segment),
            (float)at.Distance,
            at.End == "a" ? TrackSegment.End.A : TrackSegment.End.B
        );
        var result = shared.GetPositionRotation(native);
        return Pose(result.Position, result.Rotation, anchor);
    }

    internal const float LookupRadius = BindingProposal.LookupRadius;

    public TrackLocation? TrackAt(double[] position)
    {
        var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        if (
            !shared.TryGetLocationFromGamePoint(
                new Vector3((float)position[0], (float)position[1], (float)position[2]),
                LookupRadius,
                out var found
            )
        )
            return null;
        if (!(found.segment?.id is { Length: > 0 } segment))
            return null;
        var end = found.end == TrackSegment.End.A ? "a" : "b";
        return new TrackLocation(segment, end, Math.Round(found.distance, 3));
    }

    public bool Continues(string fromSegment, string toSegment, double within)
    {
        var shared = Graph.Shared;
        if (shared == null)
            throw new InvalidOperationException("The track graph is unavailable");
        var from = shared.GetSegment(fromSegment);
        if (from == null || shared.GetSegment(toSegment) == null)
            return false;
        var visited = new HashSet<TrackSegment> { from };
        var reach = new Queue<(TrackSegment Segment, TrackNode? Node, float Walked)>();
        reach.Enqueue((from, from.a, 0));
        reach.Enqueue((from, from.b, 0));
        while (reach.Count != 0)
        {
            var (segment, node, walked) = reach.Dequeue();
            if (node == null || walked > within || shared.IsSwitch(node))
                continue;
            var joined = shared.SegmentsConnectedTo(node);
            if (joined.Count != 2)
                continue;
            foreach (var next in joined)
            {
                if (next == null || ReferenceEquals(next, segment) || !visited.Add(next))
                    continue;
                if (next.id == toSegment)
                    return true;
                reach.Enqueue((next, next.GetOtherNode(node), walked + next.GetLength()));
            }
        }
        return false;
    }

    public IReadOnlyList<double> SegmentLengths(string segmentId)
    {
        var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        return LengthsIn(shared, segmentId);
    }

    internal static IReadOnlyList<double> LengthsIn(Graph graph, string segmentId)
    {
        var segment = String.IsNullOrWhiteSpace(segmentId) ? null : graph.GetSegment(segmentId);
        return segment == null ? Array.Empty<double>() : new double[] { segment.GetLength() };
    }

    const float AnyPoint = 100000f;

    public double DistanceFromA(string segmentId, double[] position)
    {
        var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        var segment = shared.GetSegment(segmentId) ?? throw MissingSegment(segmentId);
        if (
            !shared.TryGetLocationFromPoint(
                segment,
                new Vector3((float)position[0], (float)position[1], (float)position[2]),
                AnyPoint,
                out var found
            )
        )
            throw new InvalidOperationException("The game found no point on segment " + segmentId + " near the gizmo");
        double distance = found.distance;
        return found.end == TrackSegment.End.A ? distance : segment.GetLength() - distance;
    }

    internal TrackLocation Nearest(string segmentId, Vector3 world)
    {
        var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        var segment = shared.GetSegment(segmentId) ?? throw MissingSegment(segmentId);
        var length = segment.GetLength();
        var target = SceneCoordinates.ToMap(world);
        double best = 0,
            distance = Double.PositiveInfinity;
        var steps = Math.Max(1, Math.Min(4000, (int)Math.Ceiling(length / 0.5f)));
        for (var i = 0; i <= steps; i++)
        {
            var d = length * i / steps;
            var p = TrackPose(FollowAnchor.At(new TrackLocation(segmentId, "a", d))).Position;
            var squared =
                (p[0] - target.x) * (p[0] - target.x)
                + (p[1] - target.y) * (p[1] - target.y)
                + (p[2] - target.z) * (p[2] - target.z);
            if (squared < distance)
            {
                distance = squared;
                best = d;
            }
        }
        return new TrackLocation(segmentId, "a", Math.Round(best, 3));
    }

    static InvalidOperationException MissingSegment(string segmentId) =>
        new InvalidOperationException("Segment " + segmentId + " is missing");

    static TrackPose Pose(Vector3 p, Quaternion q, FollowAnchor anchor)
    {
        if (Single.IsNaN(p.x + p.y + p.z + q.x + q.y + q.z + q.w) || Single.IsInfinity(p.x + p.y + p.z))
            throw new InvalidOperationException(
                "Track " + anchor.Display + " has no valid position and rotation in the game"
            );
        return new TrackPose(new double[] { p.x, p.y, p.z }, new double[] { q.x, q.y, q.z, q.w });
    }
}
