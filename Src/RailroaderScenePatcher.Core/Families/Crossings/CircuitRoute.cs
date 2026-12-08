// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    // The live track the route between two picked ends is found on and checked against.
    public interface ICircuitTrack : ICircuitRoutes {
        // The segment that leads into the switch at this node (the game's DecodeSwitchAt "enter"); null where the node is no switch.
        string SwitchStem(string node);
    }
    // A circuit route: one continuous run of track segments between two points. Route coordinates count metres from its start.
    public sealed class CircuitRoute {
        // A segment of the route, whether the route runs along it from its end A, and the route distance where it starts.
        sealed class Leg {
            internal RouteSegment Segment;
            internal bool RunsFromA;
            internal double Start;
        }
        const double Tolerance = 0.01;
        readonly Leg[] legs;
        readonly double origin;
        CircuitRoute(Leg[] legs, double origin, double length) {
            this.legs = legs;
            this.origin = origin;
            Length = length;
        }
        public double Length { get; }
        public IReadOnlyList<string> Segments => legs.Select(leg => leg.Segment.Segment).ToArray();

        public const string Incomplete = "Pick the start and the end of the circuit route first.";
        const string Again = " Click Pick start or Pick end, then click the track again.";
        public const string NoRoute = "The game finds no route between the start and the end. Both ends must be on one line of track "
            + "that a train can run along without reversing: not on the two branches of one switch, not on separate tracks, and not too "
            + "far apart." + Again;
        public const string NotAlongOneRoute = "This circuit's spans don't share a circuit route. Pick a start and an end to rebuild them.";
        const string PickTrunk = " Click Pick start or Pick end, then click the track that leads into that switch instead of one of its "
            + "branches.";
        const string Rebuild = " Pick a start and an end to rebuild them.";

        // The route between the two picked ends, as the game's route search finds it for a track span. It runs from start to end.
        // A route that turns back at a switch counts as no route: no train can run it.
        internal static CircuitRoute Between(TrackLocation start, TrackLocation end, ICircuitTrack routes, out CircuitFault fault) {
            fault = null;
            var found = (routes.Route(start, end) ?? Array.Empty<RouteSegment>()).ToList();
            if (found.Count == 0 || found.Any(segment => segment == null)) {
                fault = new CircuitFault(CircuitFaultKind.NoRoute, NoRoute);
                return null;
            }
            if (found[0].Segment != start.Segment) found.Reverse();
            var route = Chain(found, start, end);
            var turn = route?.TurnBack(routes);
            if (turn != null) {
                fault = TurnsBack(turn.Value, "The route between the start and the end", PickTrunk);
                return null;
            }
            if (route != null) return route;
            // The search found the track between the two ends, but they leave no length.
            var joinsEnds = found[0].Segment == start.Segment && found[found.Count - 1].Segment == end.Segment;
            fault = joinsEnds
                ? new CircuitFault(CircuitFaultKind.SamePoint, "The circuit route starts and ends at the same point." + Again)
                : new CircuitFault(CircuitFaultKind.NoRoute, NoRoute);
            return null;
        }
        // The route an existing circuit lies along: approach A back to front, the island span, then approach B. Null with a fault
        // when its spans don't lie along one route, or only along one that turns back at a switch.
        internal static CircuitRoute Current(IReadOnlyList<SpanRange> stored, ICircuitTrack routes, out IslandSpan island,
            out CircuitFault fault) {
            island = null;
            fault = new CircuitFault(CircuitFaultKind.NotAlongOneRoute, NotAlongOneRoute);
            if (stored == null || stored.Count != 3 || stored.Any(range => range == null) || routes == null) return null;
            var found = stored.Select(range => routes.Route(range.From, range.To)).ToArray();
            if (found.Any(route => route == null || route.Count == 0 || route.Any(segment => segment == null))) return null;
            foreach (var middle in new[] { found[1], found[1].Reverse().ToArray() }) {
                var chain = found[0].Reverse().ToList();
                Join(chain, middle);
                Join(chain, found[2]);
                if (chain.Select(s => s.Segment).Distinct(StringComparer.Ordinal).Count() != chain.Count) continue;
                var route = Chain(chain, stored[0].To, stored[2].To);
                var from = route?.Coordinate(stored[1].From);
                var to = route?.Coordinate(stored[1].To);
                if (from == null || to == null) continue;
                var turn = route.TurnBack(routes);
                if (turn != null) {
                    fault = TurnsBack(turn.Value, "This circuit's spans run along a route that", Rebuild);
                    continue;
                }
                island = new IslandSpan(Math.Min(from.Value, to.Value), Math.Max(from.Value, to.Value), IslandBasis.Current);
                fault = null;
                return route;
            }
            return null;
        }
        // Appends next, dropping the longest run at its start that already ends the chain.
        static void Join(List<RouteSegment> chain, IReadOnlyList<RouteSegment> next) {
            var shared = Math.Min(chain.Count, next.Count);
            while (shared > 0 && !Ids(chain.Skip(chain.Count - shared)).SequenceEqual(Ids(next.Take(shared)))) shared--;
            chain.AddRange(next.Skip(shared));
        }
        static IEnumerable<string> Ids(IEnumerable<RouteSegment> segments) => segments.Select(segment => segment.Segment);
        // A train enters a switch's branches only from its stem and leaves a branch only onto it; a route that runs from one branch
        // to the other turns back at the switch. The two branch segments where it first does; null where it never does.
        (string Before, string Next)? TurnBack(ICircuitTrack track) {
            for (var i = 1; i < legs.Length; i++) {
                var before = legs[i - 1].Segment;
                var next = legs[i].Segment;
                var stem = track.SwitchStem(legs[i - 1].RunsFromA ? before.NodeB : before.NodeA);
                var throughStem = stem == null || stem == before.Segment || stem == next.Segment;
                if (!throughStem) return (before.Segment, next.Segment);
            }
            return null;
        }
        static CircuitFault TurnsBack((string Before, string Next) turn, string subject, string action) {
            var text = $"{subject} turns back at the switch where segment {turn.Before} meets segment {turn.Next}. No train can run "
                + $"from one branch of a switch onto the other.{action}";
            return new CircuitFault(CircuitFaultKind.TurnsBack, text, turn.Before, turn.Next);
        }
        // Null when the segments don't join end to end or the two points leave no length.
        static CircuitRoute Chain(IReadOnlyList<RouteSegment> chain, TrackLocation start, TrackLocation end) {
            if (chain.Count == 0 || chain[0].Segment != start.Segment || chain[chain.Count - 1].Segment != end.Segment) return null;
            var legs = chain.Count == 1
                ? new[] { new Leg { Segment = chain[0], RunsFromA = chain[0].FromA(end) >= chain[0].FromA(start) } }
                : Legs(chain);
            if (legs == null) return null;
            var origin = Along(legs[0], start);
            var length = Along(legs[legs.Length - 1], end) - origin;
            return length > Tolerance ? new CircuitRoute(legs, origin, length) : null;
        }
        // The legs of two or more segments; null when they don't join end to end.
        static Leg[] Legs(IReadOnlyList<RouteSegment> chain) {
            var open = new[] { chain[0].NodeB, chain[0].NodeA }.FirstOrDefault(chain[1].Contains);
            if (open == null) return null;
            var legs = new Leg[chain.Count];
            legs[0] = new Leg { Segment = chain[0], RunsFromA = open == chain[0].NodeB };
            for (var i = 1; i < chain.Count; i++) {
                var segment = chain[i];
                if (!segment.Contains(open)) return null;
                legs[i] = new Leg { Segment = segment, RunsFromA = open == segment.NodeA, Start = legs[i - 1].Start + chain[i - 1].Length };
                open = segment.NodeA == open ? segment.NodeB : segment.NodeA;
            }
            return legs;
        }
        static double Along(Leg leg, TrackLocation at) =>
            leg.Start + (leg.RunsFromA ? leg.Segment.FromA(at) : leg.Segment.Length - leg.Segment.FromA(at));
        // The track location at a route coordinate; where two segments meet, towardStart picks the one nearer the start of the route.
        public TrackLocation At(double along, bool towardStart = false) {
            var at = origin + Math.Max(0, Math.Min(Length, along));
            var leg = towardStart ? legs.LastOrDefault(l => l.Start < at - 1e-9) ?? legs[0]
                : legs.FirstOrDefault(l => l.Start + l.Segment.Length > at + 1e-9) ?? legs[legs.Length - 1];
            var inside = Math.Max(0, Math.Min(leg.Segment.Length, at - leg.Start));
            return new TrackLocation(leg.Segment.Segment, "a", Math.Round(leg.RunsFromA ? inside : leg.Segment.Length - inside, 3));
        }
        // The route coordinate of a track location; null when it lies off the route.
        public double? Coordinate(TrackLocation at) {
            var leg = at == null ? null : legs.FirstOrDefault(l => l.Segment.Segment == at.Segment);
            if (leg == null || (at.End != "a" && at.End != "b")) return null;
            var along = Along(leg, at) - origin;
            return along < -Tolerance || along > Length + Tolerance ? (double?)null : Math.Max(0, Math.Min(Length, along));
        }
        // The stretch of each segment on the route, as ranges on one segment each, for drawing.
        public IReadOnlyList<SpanRange> Stretches(double from, double to) {
            var found = new List<SpanRange>();
            foreach (var leg in legs) {
                var low = Math.Max(from, leg.Start - origin);
                var high = Math.Min(to, leg.Start - origin + leg.Segment.Length);
                if (high - low > Tolerance) found.Add(new SpanRange(At(low), At(high, towardStart: true)));
            }
            return found;
        }
        // The segments between two route coordinates in travel order from the first, and those that only touch an end of the stretch.
        internal IReadOnlyList<string> Between(double from, double to, out ISet<string> touching) {
            var low = Math.Min(from, to);
            var high = Math.Max(from, to);
            var inside = new List<string>();
            touching = new HashSet<string>(StringComparer.Ordinal);
            foreach (var leg in legs) {
                var start = leg.Start - origin;
                var end = start + leg.Segment.Length;
                if (Math.Min(high, end) - Math.Max(low, start) > Tolerance) inside.Add(leg.Segment.Segment);
                else if (end >= low - Tolerance && start <= high + Tolerance) touching.Add(leg.Segment.Segment);
            }
            if (from > to) inside.Reverse();
            return inside;
        }
        // The lowest speed limit along two route coordinates, a segment without a limit counting as the default line speed;
        // ownLimit tells whether that lowest limit is one a segment sets itself.
        internal int LowestSpeedLimit(double from, double to, int defaultLimit, out bool ownLimit) {
            var inside = new HashSet<string>(Between(from, to, out _), StringComparer.Ordinal);
            var limits = legs
                .Where(leg => inside.Contains(leg.Segment.Segment))
                .Select(leg => leg.Segment.SpeedLimit)
                .ToArray();
            var lowest = limits.Length == 0 ? defaultLimit : limits.Select(limit => limit > 0 ? limit : defaultLimit).Min();
            ownLimit = limits.Any(limit => limit > 0 && limit == lowest);
            return lowest;
        }
    }
    internal enum CircuitFaultKind { Incomplete, NoRoute, TurnsBack, SamePoint, NotAlongOneRoute, IslandOffRoute, NoSearchRoute,
        SearchDetour }
    // A fault that blocks a circuit: what it is, the segments it names and the sentence the window shows.
    internal sealed class CircuitFault {
        internal CircuitFault(CircuitFaultKind kind, string text, params string[] segments) {
            Kind = kind;
            Text = text;
            Segments = segments ?? Array.Empty<string>();
        }
        public CircuitFaultKind Kind { get; }
        public string Text { get; }
        // The segments the fault names; for SearchDetour the segments the route search runs over.
        public IReadOnlyList<string> Segments { get; }
        // For SearchDetour: the segments of the circuit route it should run over.
        public IReadOnlyList<string> Expected { get; internal set; } = Array.Empty<string>();
        // For NoSearchRoute and SearchDetour: the span's role, as CircuitCoverage.Roles names it; otherwise null.
        public string Role { get; internal set; }
        public override string ToString() => Text;
    }
}
