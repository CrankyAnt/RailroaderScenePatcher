// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    // The live track the route between two picked ends is found on and checked against.
    public interface ICircuitTrack : ICircuitRoutes {
        // The segment that leads into the switch at this node (the game's DecodeSwitchAt "enter"); null where the node is no switch.
        string SwitchStem(string node);
    }
    // A circuit route: one continuous run of track segments between two points. Route coordinates count metres from its start.
    public sealed class CircuitRoute {
        sealed class Leg { internal RouteSegment Segment; internal bool FromA; internal double Start; }
        const double Tolerance = 0.01;
        readonly Leg[] legs;
        readonly double origin;
        CircuitRoute(Leg[] legs, double origin, double length) { this.legs = legs; this.origin = origin; Length = length; }
        public double Length { get; }
        public IReadOnlyList<string> Segments => legs.Select(leg => leg.Segment.Segment).ToArray();

        public const string Incomplete = "Pick the start and the end of the circuit route first.";
        const string Again = " Click Pick start or Pick end, then click the track again.";
        public const string NoRoute = "The game finds no route between the start and the end. Both ends must be on one line of track "
            + "that a train can run along without reversing: not on the two branches of one switch, not on separate tracks, and not too "
            + "far apart." + Again;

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
            if (route != null && turn == null) return route;
            if (turn != null) {
                fault = TurnsBack(turn.Value, "The route between the start and the end", PickTrunk);
                return null;
            }
            // The search found the track between the two ends, but they leave no length.
            var joinsEnds = found[0].Segment == start.Segment && found[found.Count - 1].Segment == end.Segment;
            fault = joinsEnds
                ? new CircuitFault(CircuitFaultKind.SamePoint, "The circuit route starts and ends at the same point." + Again)
                : new CircuitFault(CircuitFaultKind.NoRoute, NoRoute);
            return null;
        }
        public const string NotAlongOneRoute = "This circuit's spans don't share a circuit route. Pick a start and an end to rebuild them.";
        const string PickTrunk = " Click Pick start or Pick end, then click the track that leads into that switch instead of one of its "
            + "branches.";
        const string Rebuild = " Pick a start and an end to rebuild them.";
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
                Join(chain, middle); Join(chain, found[2]);
                if (chain.Select(s => s.Segment).Distinct(StringComparer.Ordinal).Count() != chain.Count) continue;
                var route = Chain(chain, stored[0].To, stored[2].To);
                var from = route?.Coordinate(stored[1].From); var to = route?.Coordinate(stored[1].To);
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
        static void Join(List<RouteSegment> chain, IReadOnlyList<RouteSegment> next) {
            var shared = Math.Min(chain.Count, next.Count);
            while (shared > 0 && !chain.Skip(chain.Count - shared).Select(s => s.Segment).SequenceEqual(next.Take(shared).Select(s => s.Segment))) shared--;
            chain.AddRange(next.Skip(shared));
        }
        // A train enters a switch's branches only from its stem and leaves a branch only onto it; a route that runs from one branch
        // to the other turns back at the switch. The two branch segments where it first does; null where it never does.
        (string Before, string Next)? TurnBack(ICircuitTrack track) {
            for (var i = 1; i < legs.Length; i++) {
                Leg before = legs[i - 1], next = legs[i];
                var joint = before.FromA ? before.Segment.NodeB : before.Segment.NodeA;
                var stem = track.SwitchStem(joint);
                var throughStem = stem == null || stem == before.Segment.Segment || stem == next.Segment.Segment;
                if (!throughStem) return (before.Segment.Segment, next.Segment.Segment);
            }
            return null;
        }
        static CircuitFault TurnsBack((string Before, string Next) turn, string subject, string action) {
            var text = $"{subject} turns back at the switch where segment {turn.Before} meets segment {turn.Next}. No train can run "
                + $"from one branch of a switch onto the other.{action}";
            return new CircuitFault(CircuitFaultKind.TurnsBack, text, turn.Before, turn.Next);
        }
        static string Other(RouteSegment segment, string node) => segment.NodeA == node ? segment.NodeB : segment.NodeA;
        static double FromA(TrackLocation at, RouteSegment segment) => at.End == "b" ? segment.Length - at.Distance : at.Distance;
        // Null when the segments don't join end to end or the two points leave no length.
        static CircuitRoute Chain(IReadOnlyList<RouteSegment> chain, TrackLocation start, TrackLocation end) {
            if (chain.Count == 0 || chain[0].Segment != start.Segment || chain[chain.Count - 1].Segment != end.Segment) return null;
            var legs = new Leg[chain.Count];
            if (chain.Count == 1) legs[0] = new Leg { Segment = chain[0], FromA = FromA(end, chain[0]) >= FromA(start, chain[0]) };
            else {
                var open = chain[1].Contains(chain[0].NodeB) ? chain[0].NodeB : chain[1].Contains(chain[0].NodeA) ? chain[0].NodeA : null;
                if (open == null) return null;
                legs[0] = new Leg { Segment = chain[0], FromA = open == chain[0].NodeB };
                for (var i = 1; i < chain.Count; i++) {
                    if (!chain[i].Contains(open)) return null;
                    legs[i] = new Leg { Segment = chain[i], FromA = open == chain[i].NodeA, Start = legs[i - 1].Start + chain[i - 1].Length };
                    open = Other(chain[i], open);
                }
            }
            double Along(Leg leg, TrackLocation at) => leg.Start + (leg.FromA ? FromA(at, leg.Segment) : leg.Segment.Length - FromA(at, leg.Segment));
            var origin = Along(legs[0], start);
            var length = Along(legs[legs.Length - 1], end) - origin;
            return length > Tolerance ? new CircuitRoute(legs, origin, length) : null;
        }
        // The track location at a route coordinate; where two segments meet, towardStart picks the one nearer the start of the route.
        public TrackLocation At(double along, bool towardStart = false) {
            var at = origin + Math.Max(0, Math.Min(Length, along));
            var leg = towardStart ? legs.LastOrDefault(l => l.Start < at - 1e-9) ?? legs[0]
                : legs.FirstOrDefault(l => l.Start + l.Segment.Length > at + 1e-9) ?? legs[legs.Length - 1];
            var inside = Math.Max(0, Math.Min(leg.Segment.Length, at - leg.Start));
            return new TrackLocation(leg.Segment.Segment, "a", Math.Round(leg.FromA ? inside : leg.Segment.Length - inside, 3));
        }
        // The route coordinate of a track location; null when it lies off the route.
        public double? Coordinate(TrackLocation at) {
            var leg = at == null ? null : legs.FirstOrDefault(l => l.Segment.Segment == at.Segment);
            if (leg == null || (at.End != "a" && at.End != "b")) return null;
            var fromA = FromA(at, leg.Segment);
            var along = leg.Start + (leg.FromA ? fromA : leg.Segment.Length - fromA) - origin;
            return along < -Tolerance || along > Length + Tolerance ? (double?)null : Math.Max(0, Math.Min(Length, along));
        }
        // The stretch of each segment on the route, as ranges on one segment each, for drawing.
        public IReadOnlyList<SpanRange> Stretches(double from, double to) {
            var found = new List<SpanRange>();
            foreach (var leg in legs) {
                double low = Math.Max(from, leg.Start - origin), high = Math.Min(to, leg.Start - origin + leg.Segment.Length);
                if (high - low > Tolerance) found.Add(new SpanRange(At(low), At(high, towardStart: true)));
            }
            return found;
        }
        // The segments between two route coordinates in travel order from the first, and those that only touch an end of the stretch.
        internal IReadOnlyList<string> Between(double from, double to, out ISet<string> touching) {
            double low = Math.Min(from, to), high = Math.Max(from, to);
            var inside = new List<string>(); touching = new HashSet<string>(StringComparer.Ordinal);
            foreach (var leg in legs) {
                double start = leg.Start - origin, end = start + leg.Segment.Length;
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
            var segments = legs.Where(leg => inside.Contains(leg.Segment.Segment)).Select(leg => leg.Segment.SpeedLimit).ToArray();
            var lowest = segments.Length == 0 ? defaultLimit : segments.Select(limit => limit > 0 ? limit : defaultLimit).Min();
            ownLimit = segments.Any(limit => limit > 0 && limit == lowest);
            return lowest;
        }
    }
    internal enum CircuitFaultKind {
        Incomplete, NoRoute, TurnsBack, SamePoint, NotAlongOneRoute, IslandOffRoute, NoSearchRoute, SearchDetour,
        PickStart, PickEnd, PlaceIsland, IslandNotNumbers, OffRoute
    }
    // A fault that blocks a circuit: what it is, the segments it names and the sentence the window shows.
    internal sealed class CircuitFault {
        internal CircuitFault(CircuitFaultKind kind, string text, params string[] segments) { Kind = kind; Text = text; Segments = segments ?? Array.Empty<string>(); }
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
    public enum IslandBasis { Current, Pad, Road, Click, Entered }
    // An island span in route coordinates.
    public sealed class IslandSpan {
        public IslandSpan(double from, double to, IslandBasis basis) { From = from; To = to; Basis = basis; }
        public double From { get; }
        public double To { get; }
        public double Center => (From + To) / 2;
        public double Length => To - From;
        public IslandBasis Basis { get; }
    }
    // A crossing pad: its marker location, its width along the track and its distance from the crossing controller.
    public sealed class RoutePad {
        public RoutePad(TrackLocation at, double width, double away) { At = at; Width = width; Away = away; }
        public TrackLocation At { get; }
        public double Width { get; }
        public double Away { get; }
    }
    public sealed class RoadPoint {
        public RoadPoint(double x, double z, double width) { X = x; Z = z; Width = width; }
        public double X { get; }
        public double Z { get; }
        public double Width { get; }
    }
    // A point of the circuit route on the map: its route coordinate and its horizontal position.
    public sealed class RoutePoint {
        public RoutePoint(double along, double x, double z) { Along = along; X = x; Z = z; }
        public double Along { get; }
        public double X { get; }
        public double Z { get; }
    }
    // Where a road crosses the circuit route: its route coordinate, the length of track the road covers, and its distance from the crossing controller.
    public sealed class RoadCrossing {
        public RoadCrossing(double along, double footprint, double away) { Along = along; Footprint = footprint; Away = away; }
        public double Along { get; }
        public double Footprint { get; }
        public double Away { get; }
    }
    // Proposes an island span that covers the road with a margin. The base-game islands are centred on their crossing pad within
    // 0.3 m and are 1.3 to 5.1 m longer than it, so the margins below are a convention, not a game rule.
    public static class IslandProposal {
        public const double PadMargin = 3, RoadMargin = 4, ClickLength = 11, ApproachRoom = 1, MinimumLength = 1;
        // A road crossed at less than this angle gets the footprint of this angle.
        const double SmallestSine = 0.17;

        // Centred on the crossing pad on the route, else on the road, else on a click; the candidate nearest the crossing controller wins.
        public static IslandSpan Propose(CircuitRoute route, IEnumerable<RoutePad> pads, IEnumerable<RoadCrossing> roads, TrackLocation click) {
            if (route == null) return null;
            var pad = (pads ?? Enumerable.Empty<RoutePad>()).Select(p => new { Pad = p, Along = route.Coordinate(p.At) }).Where(p => p.Along != null).OrderBy(p => p.Pad.Away).FirstOrDefault();
            if (pad != null) return Fit(route, pad.Along.Value, pad.Pad.Width + PadMargin, IslandBasis.Pad);
            var road = (roads ?? Enumerable.Empty<RoadCrossing>()).Where(r => r.Along >= 0 && r.Along <= route.Length).OrderBy(r => r.Away).FirstOrDefault();
            if (road != null) return Fit(route, road.Along, road.Footprint + RoadMargin, IslandBasis.Road);
            var clicked = click == null ? null : route.Coordinate(click);
            return clicked == null ? null : Fit(route, clicked.Value, ClickLength, IslandBasis.Click);
        }
        // Keeps the island span on the route with room for both approach spans; null when the route is too short for one.
        public static IslandSpan Fit(CircuitRoute route, double center, double length, IslandBasis basis) {
            var room = route.Length - 2 * ApproachRoom;
            if (room < MinimumLength) return null;
            length = Math.Max(MinimumLength, Math.Min(room, length));
            var from = Math.Max(ApproachRoom, Math.Min(route.Length - ApproachRoom - length, center - length / 2));
            return new IslandSpan(from, from + length, basis);
        }
        // Road centre lines cross the route's line on the map; a skew road covers more track than its width.
        public static IReadOnlyList<RoadCrossing> Roads(IReadOnlyList<RoutePoint> line, IEnumerable<IReadOnlyList<RoadPoint>> roads, double crossingX, double crossingZ) {
            var found = new List<RoadCrossing>();
            if (line == null) return found;
            foreach (var road in roads ?? Enumerable.Empty<IReadOnlyList<RoadPoint>>()) {
                for (var j = 0; road != null && j + 1 < road.Count; j++) {
                    RoadPoint q = road[j], r = road[j + 1];
                    double ex = r.X - q.X, ez = r.Z - q.Z;
                    for (var i = 0; i + 1 < line.Count; i++) {
                        RoutePoint a = line[i], b = line[i + 1];
                        double dx = b.X - a.X, dz = b.Z - a.Z;
                        var cross = dx * ez - dz * ex;
                        var lengths = Math.Sqrt(dx * dx + dz * dz) * Math.Sqrt(ex * ex + ez * ez);
                        if (lengths <= 0 || Math.Abs(cross) < 1e-9 * lengths) continue;
                        var t = ((q.X - a.X) * ez - (q.Z - a.Z) * ex) / cross;
                        var u = ((q.X - a.X) * dz - (q.Z - a.Z) * dx) / cross;
                        if (t < 0 || t > 1 || u < 0 || u > 1) continue;
                        double x = a.X + t * dx, z = a.Z + t * dz;
                        var width = q.Width + u * (r.Width - q.Width);
                        var sine = Math.Max(SmallestSine, Math.Abs(cross) / lengths);
                        found.Add(new RoadCrossing(a.Along + t * (b.Along - a.Along), width / sine, Math.Sqrt((x - crossingX) * (x - crossingX) + (z - crossingZ) * (z - crossingZ))));
                    }
                }
            }
            return found;
        }
    }
    // Derives the three detection spans of a circuit from its circuit route and island span.
    public static class CircuitSpans {
        // The length of track a span covers along the game's route search between its ends; null where the search finds no route.
        public static double? Length(SpanRange span, ICircuitRoutes routes) {
            if (span?.From == null || span.To == null || routes == null) return null;
            var found = routes.Route(span.From, span.To);
            if (found == null || found.Count == 0 || found.Any(s => s == null)) return null;
            double FromA(TrackLocation at, RouteSegment s) => at.End == "b" ? s.Length - at.Distance : at.Distance;
            if (found.Count == 1) return Math.Abs(FromA(span.To, found[0]) - FromA(span.From, found[0]));
            RouteSegment first = found[0], second = found[1], last = found[found.Count - 1], beforeLast = found[found.Count - 2];
            var leave = second.Contains(first.NodeB) ? first.NodeB : first.NodeA;
            var enter = beforeLast.Contains(last.NodeA) ? last.NodeA : last.NodeB;
            var length = (leave == first.NodeB ? first.Length - FromA(span.From, first) : FromA(span.From, first))
                + (enter == last.NodeA ? FromA(span.To, last) : last.Length - FromA(span.To, last));
            for (var i = 1; i < found.Count - 1; i++) length += found[i].Length;
            return length;
        }
        public const string IslandOffRoute = "The island span must lie on the circuit route, with track left for both approach spans. "
            + "Move or shorten the island span, or pick the start or the end farther from the crossing.";
        // Both approach spans start at the island span and end at the far ends of the route; InwardSpans writes them in the game's form.
        // The fault is set when the game's route search doesn't follow the circuit route.
        internal static CircuitCoverage Derive(CircuitRoute route, IslandSpan island, bool addition, IReadOnlyList<SpanRange> stored, ICircuitRoutes routes, out CircuitFault fault) {
            fault = null;
            if (route == null) { fault = new CircuitFault(CircuitFaultKind.Incomplete, CircuitRoute.Incomplete); return null; }
            if (island == null || !(island.From > 0.001) || !(island.To < route.Length - 0.001) || !(island.Length > 0.001)) { fault = new CircuitFault(CircuitFaultKind.IslandOffRoute, IslandOffRoute); return null; }
            var ends = new[] { new[] { island.From, 0 }, new[] { island.From, island.To }, new[] { island.To, route.Length } };
            var picked = new[] {
                new SpanRange(route.At(island.From, towardStart: true), route.At(0)),
                new SpanRange(route.At(island.From), route.At(island.To, towardStart: true)),
                new SpanRange(route.At(island.To), route.At(route.Length, towardStart: true)),
            };
            var value = addition ? CircuitCoverage.Added(picked[0], picked[1], picked[2]) : CircuitCoverage.Tracks(picked[0], picked[1], picked[2]);
            value = InwardSpans.Orient(value, stored, routes);
            for (var role = 0; role < 3 && fault == null; role++) {
                var range = value.Ranges[role];
                var searched = (routes.Route(range.From, range.To) ?? Array.Empty<RouteSegment>()).Where(s => s != null).Select(s => s.Segment).ToList();
                var name = CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]);
                if (searched.Count == 0) {
                    fault = new CircuitFault(CircuitFaultKind.NoSearchRoute, "The game couldn't find connected track for " + name
                        + ". Check that the track is connected, then pick the start and the end again.") {
                        Role = CircuitCoverage.Roles[role],
                    };
                    break;
                }
                // The search runs from the span's From end, which is the island end for both approach spans.
                var expected = route.Between(ends[role][0], ends[role][1], out var touching);
                if (role == 1 && searched[0] != expected.FirstOrDefault()) searched.Reverse();
                while (searched.Count > expected.Count && touching.Contains(searched[0])) searched.RemoveAt(0);
                while (searched.Count > expected.Count && touching.Contains(searched[searched.Count - 1])) searched.RemoveAt(searched.Count - 1);
                if (!searched.SequenceEqual(expected, StringComparer.Ordinal))
                    fault = new CircuitFault(CircuitFaultKind.SearchDetour, "The game takes a different path for " + name + ": it uses " + String.Join(", ", searched) + " instead of "
                        + String.Join(", ", expected) + ". The game takes the shortest track between the two ends of a span. Pick the "
                            + "start or the end again, on that track or before the other track joins.", searched.ToArray()) {
                        Role = CircuitCoverage.Roles[role], Expected = expected.ToArray(),
                    };
            }
            return fault == null ? value : null;
        }
    }
    // The editor's state for one circuit: what it opened with, the two picked ends of its circuit route and the island span.
    internal sealed class CircuitDraft {
        internal static readonly string[] IslandLabels = { "Center", "Length" };
        internal const string PickStart = "Click Pick start, then click the track where the circuit starts: the far end of one approach, "
            + "away from the crossing.";
        internal const string PickEnd = "Click Pick end, then click the track where the circuit ends: past the crossing, at the far end "
            + "of the other approach.";
        internal const string PlaceIsland = "There's no crossing pad or road on this circuit route to center the island span on. Click Place island, then click where the road crosses the route.";
        internal const string IslandNotNumbers = "Preview needs the island span's center and length in meters. Enter numbers, such as 45 or 45.5.";
        internal const string OffRoute = "Select a track segment on the circuit route.";
        static readonly CircuitFault StartMissing = new(CircuitFaultKind.PickStart, PickStart), EndMissing = new(CircuitFaultKind.PickEnd, PickEnd),
            RouteMissing = new(CircuitFaultKind.Incomplete, CircuitRoute.Incomplete), IslandMissing = new(CircuitFaultKind.PlaceIsland, PlaceIsland),
            IslandNotEntered = new(CircuitFaultKind.IslandNotNumbers, IslandNotNumbers), ClickOffRoute = new(CircuitFaultKind.OffRoute, OffRoute),
            IslandOutside = new(CircuitFaultKind.IslandOffRoute, CircuitSpans.IslandOffRoute);
        string[] shown = { "", "" };
        bool moved;
        // The island span of the last circuit route, with the track location of its center.
        (TrackLocation At, IslandSpan Span)? kept;
        internal IReadOnlyList<SpanRange> Stored { get; private set; }
        // The two ends the modder picks. An opened circuit starts with the ends of its current circuit route: the far ends of
        // approach A and approach B.
        internal TrackLocation Start { get; private set; }
        internal TrackLocation End { get; private set; }
        internal CircuitRoute Route { get; private set; }
        internal CircuitFault RouteFault { get; private set; }
        internal IslandSpan Island { get; private set; }
        internal readonly string[] IslandFields = { "", "" };
        int revision;
        // Counts picks and placements, not typing in the island fields.
        internal int Revision => revision;
        // Changes whenever Preview would give another result.
        internal string Stamp => revision + "|" + IslandFields[0] + "|" + IslandFields[1];
        // The island span as the fields give it now; null while they give none.
        internal IslandSpan EnteredIsland => Entered(out var island) == null ? island : null;
        // An opened circuit changes no span until the modder picks a new end or moves or resizes the island span.
        internal bool Changed => moved || IslandFields[0] != shown[0] || IslandFields[1] != shown[1];
        // Why there is no circuit route yet, with what to do; null when there is one.
        internal CircuitFault RouteProblem {
            get {
                if (Route != null) return null;
                if (RouteFault != null) return RouteFault;
                if (Start == null) return StartMissing;
                return End == null ? EndMissing : RouteMissing;
            }
        }

        internal void Open(CircuitCoverage value, ICircuitTrack routes) {
            moved = false;
            revision++;
            RouteFault = null;
            kept = null;
            var ranges = value?.CurrentRanges ?? (value?.Kind == CircuitKind.Detached ? value.SpanRanges : null);
            Stored = ranges?.ToArray();
            Route = CircuitRoute.Current(Stored, routes, out var island, out var fault);
            Start = Route == null ? null : Stored[0].To;
            End = Route == null ? null : Stored[2].To;
            if (Stored != null && Route == null) RouteFault = fault;
            Show(island);
        }
        void Show(IslandSpan island) {
            Island = island;
            shown = island == null ? new[] { "", "" } : new[] { ShownNumber.Text(Math.Round(island.Center, 2)), ShownNumber.Text(Math.Round(island.Length, 2)) };
            IslandFields[0] = shown[0]; IslandFields[1] = shown[1];
        }
        // Sets one end and leaves the other as it is. With both ends the game's route search gives the circuit route between them;
        // the island span stays where it was when it lies on the new route, else it is proposed again.
        internal void Pick(bool start, TrackLocation at, ICircuitTrack routes, Func<CircuitRoute, IslandSpan> propose) {
            if (at == null) return;
            if (Route != null && Island != null) kept = (Route.At(Island.Center), Island);
            if (start) Start = at;
            else End = at;
            moved = true;
            revision++;
            Route = null;
            RouteFault = null;
            Show(null);
            if (Start == null || End == null) return;
            Route = CircuitRoute.Between(Start, End, routes, out var fault);
            RouteFault = fault;
            if (Route == null) return;
            var along = kept == null ? null : Route.Coordinate(kept.Value.At);
            var span = kept?.Span;
            Show(along == null ? propose?.Invoke(Route) : IslandProposal.Fit(Route, along.Value, span.Length, span.Basis));
        }
        internal CircuitFault Place(TrackLocation click) {
            if (Route == null) return RouteProblem;
            var along = Route.Coordinate(click);
            if (along == null) return ClickOffRoute;
            var length = Entered(out var entered) == null && entered != null ? entered.Length : IslandProposal.ClickLength;
            var placed = IslandProposal.Fit(Route, along.Value, length, IslandBasis.Click);
            if (placed == null) return IslandOutside;
            Show(placed); moved = true; revision++;
            return null;
        }
        internal static (string Text, StatusTone Tone) PreviewMessage(string name, bool unchanged, string? addition, CircuitKind? kind,
            bool hasRoutes, bool retainsOtherCircuits = false, int warnings = 0) {
            if (unchanged) return (addition == null && kind == null ? "Nothing to clear for " + name + "." : "No coverage change.", StatusTone.Plain);
            var (message, tone) = kind == null
                ? (addition == null ? "Clear circuit preview ready. Click Apply." : "Delete preview ready. Click Apply.", StatusTone.Good)
                : kind == CircuitKind.Detached ? ("Detach preview ready for " + name + ". Click Apply.", StatusTone.Plain)
                : warnings > 0 ? ("Preview ready with " + (warnings == 1 ? "1 warning" : warnings + " warnings") + ". Read "
                    + (warnings == 1 ? "it" : "them") + " under Detection spans. You can still click Apply.", StatusTone.Warning)
                : (hasRoutes ? "Preview ready. Check the blue approach spans and the gold island span, then click Apply." : "Preview ready. Click Apply.",
                    StatusTone.Good);
            return (retainsOtherCircuits ? message + "\nOther circuits keep their coverage." : message, tone);
        }
        // The island span as the fields give it.
        CircuitFault Entered(out IslandSpan island) {
            island = Island;
            if (Island == null) return IslandMissing;
            if (IslandFields[0] == shown[0] && IslandFields[1] == shown[1]) return null;
            if (!EnteredEditValues.Entered(IslandFields[0], Island.Center, out var center, Math.Round(Island.Center, 2)) || !EnteredEditValues.Entered(IslandFields[1], Island.Length, out var length, Math.Round(Island.Length, 2))
                || Double.IsNaN(center + length) || Double.IsInfinity(center + length)) {
                island = null;
                return IslandNotEntered;
            }
            island = new IslandSpan(center - length / 2, center + length / 2, IslandBasis.Entered);
            return null;
        }
        // What Preview checks and Apply writes; the problem says what to do when there is nothing to preview yet.
        internal CircuitCoverage Value(bool addition, ICircuitRoutes routes, out CircuitFault problem) {
            problem = null;
            if (!Changed && Stored != null) return addition ? CircuitCoverage.Added(Stored[0], Stored[1], Stored[2]) : CircuitCoverage.Tracks(Stored[0], Stored[1], Stored[2]);
            IslandSpan island = null;
            problem = RouteProblem ?? Entered(out island);
            if (problem != null) return null;
            var value = CircuitSpans.Derive(Route, island, addition, Stored, routes, out problem);
            return value;
        }
    }
}
