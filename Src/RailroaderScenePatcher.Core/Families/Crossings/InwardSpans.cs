// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Families.Crossings;

public sealed class RouteSegment
{
    public RouteSegment(string segment, double length, string? nodeA, string? nodeB, int speedLimit = 0)
    {
        Segment = segment;
        Length = length;
        NodeA = nodeA;
        NodeB = nodeB;
        SpeedLimit = speedLimit;
    }

    public string Segment { get; }
    public int SpeedLimit { get; }
    public double Length { get; }
    public string? NodeA { get; }
    public string? NodeB { get; }

    internal string? Node(string end) => end == "a" ? NodeA : NodeB;

    internal bool Contains(string? node) => node != null && (node == NodeA || node == NodeB);
}

public interface ICircuitRoutes
{
    IReadOnlyList<RouteSegment> Route(TrackLocation origin, TrackLocation destination);
}

public static class InwardSpans
{
    public static CircuitCoverage Orient(
        CircuitCoverage picked,
        IReadOnlyList<SpanRange>? stored,
        ICircuitRoutes routes
    )
    {
        if (
            picked.Ranges is not { } pickedRanges
            || routes == null
            || (picked.Kind != CircuitKind.Tracks && picked.Kind != CircuitKind.Added)
        )
            return picked;
        var ranges = pickedRanges.ToArray();
        bool Kept(int role) => stored != null && stored.Count == 3 && SpanRange.Same(ranges[role], stored[role]);
        var result = new SpanRange[3];
        result[1] = Kept(1) ? ranges[1] : Orient(ranges[1], routes);
        foreach (var role in new[] { 0, 2 })
            result[role] = Kept(role) ? ranges[role] : Orient(FromIsland(ranges[role], result[1], routes), routes);
        return picked.Kind == CircuitKind.Added
            ? CircuitCoverage.Added(result[0], result[1], result[2])
            : CircuitCoverage.Tracks(result[0], result[1], result[2]);
    }

    static SpanRange Orient(SpanRange range, ICircuitRoutes routes) =>
        Orient(range, routes.Route(range.From, range.To));

    internal static SpanRange Orient(SpanRange range, IReadOnlyList<RouteSegment> route)
    {
        if (!Follows(route, range.From, range.To))
            return range;
        if (route.Count == 1)
        {
            var segment = route[0];
            var lower = FromA(range.From, segment);
            var upper = FromA(range.To, segment);
            return upper > lower
                ? new SpanRange(At(segment, "a", lower), At(segment, "b", segment.Length - upper))
                : new SpanRange(At(segment, "b", segment.Length - lower), At(segment, "a", upper));
        }
        return new SpanRange(
            Outward(range.From, route[0], route[1]),
            Outward(range.To, route[route.Count - 1], route[route.Count - 2])
        );
    }

    static SpanRange FromIsland(SpanRange approach, SpanRange island, ICircuitRoutes routes)
    {
        var from = Distance(approach.From, island, routes);
        var to = Distance(approach.To, island, routes);
        return to < from ? new SpanRange(approach.To, approach.From) : approach;
    }

    static double Distance(TrackLocation at, SpanRange island, ICircuitRoutes routes) =>
        Math.Min(Length(at, island.From, routes), Length(at, island.To, routes));

    static double Length(TrackLocation from, TrackLocation to, ICircuitRoutes routes)
    {
        var route = routes.Route(from, to);
        if (!Follows(route, from, to))
            return Double.PositiveInfinity;
        if (route.Count == 1)
            return Math.Abs(FromA(from, route[0]) - FromA(to, route[0]));
        var first = route[0];
        var last = route[route.Count - 1];
        var middle = route.Skip(1).Take(route.Count - 2).Sum(segment => segment.Length);
        return ToNode(from, first, Shared(first, route[1]))
            + middle
            + ToNode(to, last, Shared(last, route[route.Count - 2]));
    }

    static bool Follows(IReadOnlyList<RouteSegment> route, TrackLocation from, TrackLocation to) =>
        route != null
        && route.Count > 0
        && route.All(segment => segment != null)
        && route[0].Segment == from.Segment
        && route[route.Count - 1].Segment == to.Segment;

    static TrackLocation Outward(TrackLocation at, RouteSegment segment, RouteSegment neighbour) =>
        neighbour.Contains(segment.Node(at.End))
            ? At(segment, at.End == "a" ? "b" : "a", segment.Length - at.Distance)
            : at;

    static string? Shared(RouteSegment segment, RouteSegment neighbour) =>
        neighbour.Contains(segment.NodeA) ? segment.NodeA : segment.NodeB;

    static double ToNode(TrackLocation at, RouteSegment segment, string? node) =>
        node == segment.NodeA ? FromA(at, segment) : segment.Length - FromA(at, segment);

    static double FromA(TrackLocation at, RouteSegment segment) =>
        at.End == "a" ? at.Distance : segment.Length - at.Distance;

    static TrackLocation At(RouteSegment segment, string end, double distance) =>
        new TrackLocation(segment.Segment, end, Math.Round(distance, 3));
}
