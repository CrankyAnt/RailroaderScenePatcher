// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    // One segment of the game's route between two span ends, with the IDs of the nodes at its ends A and B and its own
    // speed limit in mph (TrackSegment.speedLimit; 0 where the segment sets none).
    public sealed class RouteSegment {
        public RouteSegment(string segment, double length, string nodeA, string nodeB, int speedLimit = 0) {
            Segment = segment;
            Length = length;
            NodeA = nodeA;
            NodeB = nodeB;
            SpeedLimit = speedLimit;
        }
        public string Segment { get; }
        public int SpeedLimit { get; }
        public double Length { get; }
        public string NodeA { get; }
        public string NodeB { get; }
        internal string Node(string end) => end == "a" ? NodeA : NodeB;
        internal bool Contains(string node) => node != null && (node == NodeA || node == NodeB);
        // Counts from end A for every end but "b"; InwardSpans reads any end but "a" from end B instead.
        internal double FromA(TrackLocation at) => at.End == "b" ? Length - at.Distance : at.Distance;
    }
    // The segments of the game's route search between two span ends, in travel order (TrackSpan's FindPoints); empty when it finds none.
    public interface ICircuitRoutes {
        IReadOnlyList<RouteSegment> Route(TrackLocation from, TrackLocation to);
    }
    // Writes picked detection spans in the form TrackSpan.OrientInward gives them. GetCarsOnSpan walks the first segment
    // from lower away from lower.end and the controller measures an approach's ETA to lower, so each approach span
    // starts at the island span and its lower end is the end behind the span.
    public static class InwardSpans {
        // A range equal to the circuit's stored range keeps its stored form; a range without a route is left for Preview to name.
        public static CircuitCoverage Orient(CircuitCoverage picked, IReadOnlyList<SpanRange> stored, ICircuitRoutes routes) {
            if (picked?.Ranges == null || routes == null || !(picked.Kind is CircuitKind.Tracks or CircuitKind.Added)) return picked;
            var ranges = picked.Ranges.ToArray();
            bool Kept(int role) => stored != null && stored.Count == 3 && SpanRange.Same(ranges[role], stored[role]);
            var result = new SpanRange[3];
            result[1] = Kept(1) ? ranges[1] : Orient(ranges[1], routes);
            foreach (var role in new[] { 0, 2 })
                result[role] = Kept(role) ? ranges[role] : Orient(FromIsland(ranges[role], result[1], routes), routes);
            return picked.Kind == CircuitKind.Added
                ? CircuitCoverage.Added(result[0], result[1], result[2]) : CircuitCoverage.Tracks(result[0], result[1], result[2]);
        }
        // Mirrors TrackSpan.OrientInward on the route the game finds between the two ends.
        internal static SpanRange Orient(SpanRange range, ICircuitRoutes routes) {
            var route = routes.Route(range.From, range.To);
            if (!Follows(route, range.From, range.To)) return range;
            if (route.Count == 1) {
                var segment = route[0];
                var lower = FromA(range.From, segment);
                var upper = FromA(range.To, segment);
                return upper > lower
                    ? new SpanRange(At(segment, "a", lower), At(segment, "b", segment.Length - upper))
                    : new SpanRange(At(segment, "b", segment.Length - lower), At(segment, "a", upper));
            }
            var last = route.Count - 1;
            return new SpanRange(Outward(range.From, route[0], route[1]), Outward(range.To, route[last], route[last - 1]));
        }
        // An approach span starts at the island span: its end nearer the island along the track becomes From.
        static SpanRange FromIsland(SpanRange approach, SpanRange island, ICircuitRoutes routes) {
            var from = Distance(approach.From, island, routes);
            var to = Distance(approach.To, island, routes);
            return to < from ? new SpanRange(approach.To, approach.From) : approach;
        }
        static double Distance(TrackLocation at, SpanRange island, ICircuitRoutes routes) =>
            Math.Min(Length(at, island.From, routes), Length(at, island.To, routes));
        static double Length(TrackLocation from, TrackLocation to, ICircuitRoutes routes) {
            var route = routes.Route(from, to);
            if (!Follows(route, from, to)) return Double.PositiveInfinity;
            if (route.Count == 1) return Math.Abs(FromA(from, route[0]) - FromA(to, route[0]));
            var first = route[0];
            var last = route[route.Count - 1];
            var middle = route.Skip(1).Take(route.Count - 2).Sum(segment => segment.Length);
            return ToNode(from, first, Shared(first, route[1])) + middle + ToNode(to, last, Shared(last, route[route.Count - 2]));
        }
        static bool Follows(IReadOnlyList<RouteSegment> route, TrackLocation from, TrackLocation to) =>
            route != null && route.Count > 0 && route.All(segment => segment != null)
            && route[0].Segment == from.Segment && route[route.Count - 1].Segment == to.Segment;
        // Like the game, flip an end whose node the neighbouring route segment shares, so it points out of the span.
        static TrackLocation Outward(TrackLocation at, RouteSegment segment, RouteSegment neighbour) =>
            neighbour.Contains(segment.Node(at.End)) ? At(segment, at.End == "a" ? "b" : "a", segment.Length - at.Distance) : at;
        static string Shared(RouteSegment segment, RouteSegment neighbour) =>
            neighbour.Contains(segment.NodeA) ? segment.NodeA : segment.NodeB;
        static double ToNode(TrackLocation at, RouteSegment segment, string node) =>
            node == segment.NodeA ? FromA(at, segment) : segment.Length - FromA(at, segment);
        static double FromA(TrackLocation at, RouteSegment segment) => at.End == "a" ? at.Distance : segment.Length - at.Distance;
        // Picked distances carry three decimals; native locations store single precision.
        static TrackLocation At(RouteSegment segment, string end, double distance) =>
            new TrackLocation(segment.Segment, end, Math.Round(distance, 3));
    }
}
