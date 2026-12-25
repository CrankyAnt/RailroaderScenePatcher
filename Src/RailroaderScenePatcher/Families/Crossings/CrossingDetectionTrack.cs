// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Scene;
using Track;
using Track.Search;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings;

internal sealed class CrossingDetectionTrack : IDetectionTrack, ICircuitTrack
{
    const int SpanIterations = 200;
    readonly Graph graph;

    CrossingDetectionTrack(Graph graph)
    {
        this.graph = graph;
    }

    static Graph? subscribed;
    static DetectionRouteCache? cache;

    internal static IDetectionTrack Current() => Subscribe().Cache;

    static (Graph Graph, DetectionRouteCache Cache) Subscribe()
    {
        var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        if (!ReferenceEquals(shared, subscribed) || cache == null)
        {
            if (subscribed != null)
                subscribed.NodeDidChange -= NodeChanged;
            shared.NodeDidChange += NodeChanged;
            subscribed = shared;
            Revision++;
            cache = new DetectionRouteCache(new CrossingDetectionTrack(shared));
        }
        return (shared, cache);
    }

    internal static int Revision { get; private set; }

    internal static void Invalidate() => cache?.Clear();

    internal static void WorldUnloaded()
    {
        if (subscribed != null)
            subscribed.NodeDidChange -= NodeChanged;
        subscribed = null;
        cache = null;
    }

    static void NodeChanged(TrackNode node)
    {
        Invalidate();
        Revision++;
    }

    internal static IReadOnlyList<Vector3> PreviewRoute(SpanRange range)
    {
        var shared = Subscribe().Graph;
        var track = new CrossingDetectionTrack(shared);
        if (!track.HasRoute(range.From, range.To))
            return Array.Empty<Vector3>();
        var points = new List<Vector3>();
        shared.FindPoints(track.Clamped(range.From), track.Clamped(range.To), 10f, "Scene Patcher", points);
        return points;
    }

    internal static ICircuitTrack Routes() => new CrossingDetectionTrack(Subscribe().Graph);

    public IReadOnlyList<RouteSegment> Route(TrackLocation from, TrackLocation to)
    {
        if (graph.GetSegment(from.Segment) == null || graph.GetSegment(to.Segment) == null || !HasRoute(from, to))
            return Array.Empty<RouteSegment>();
        var segments = new List<TrackSegment>();
        graph.FindPoints(Clamped(from), Clamped(to), 10f, "Scene Patcher", new List<Vector3>(), segments);
        return segments.Select(Of).ToArray();
    }

    public string? SwitchStem(string? node)
    {
        var found = String.IsNullOrWhiteSpace(node) ? null : graph.GetNode(node);
        return found != null && graph.DecodeSwitchAt(found, out var enter, out _, out _) ? enter?.id : null;
    }

    static RouteSegment Of(TrackSegment segment) =>
        new RouteSegment(segment.id, segment.GetLength(), segment.a?.id, segment.b?.id, segment.speedLimit);

    public double? SegmentLength(string segment)
    {
        var found = graph.GetSegment(segment);
        return found == null ? (double?)null : found.GetLength();
    }

    public bool HasRoute(TrackLocation lower, TrackLocation upper) =>
        graph.FindRoute(Clamped(lower), Clamped(upper), HeuristicCosts.TrackSpan, maxIterations: SpanIterations).Count
        > 1;

    Location Clamped(TrackLocation at)
    {
        var segment = graph.GetSegment(at.Segment)
            ?? throw new InvalidOperationException("Segment " + at.Segment + " is missing");
        return new Location(
            segment,
            (float)at.Distance,
            at.End == "a" ? TrackSegment.End.A : TrackSegment.End.B
        ).Clamped();
    }
}
