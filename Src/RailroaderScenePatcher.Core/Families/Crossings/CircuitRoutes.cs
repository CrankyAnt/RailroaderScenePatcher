// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    // The live track a picked circuit route is checked against.
    public interface ICircuitTrack : ICircuitRoutes {
        // Null when the track graph has no such segment.
        RouteSegment Segment(string id);
        // The segment that leads into the switch at this node (the game's DecodeSwitchAt "enter"); null where the node is no switch.
        string SwitchStem(string node);
        // The segments that meet at this node; empty where the track graph has no such node.
        IReadOnlyList<string> SegmentsAt(string node);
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

        public const string Incomplete = "Pick the circuit route first. Click the track at one end of the route, then each track segment in order to the other end.";
        const string Again = " Pick the circuit route again";

        // The modder clicks every segment once, in order; the first click is the start of the route and the last click its end.
        // One click alone gives a route of that whole segment.
        internal static CircuitRoute Picked(IReadOnlyList<TrackLocation> clicks, ICircuitTrack track, out CircuitFault fault) {
            fault = null;
            if (clicks == null || clicks.Count == 0) { fault = new CircuitFault(CircuitFaultKind.Incomplete, Incomplete); return null; }
            if (clicks.Count == 1) {
                var only = track.Segment(clicks[0].Segment);
                if (only == null) { fault = Gone(clicks[0].Segment); return null; }
                return Chain(new[] { only }, new TrackLocation(only.Segment, "a", 0), new TrackLocation(only.Segment, "b", 0));
            }
            var chain = new List<RouteSegment>();
            foreach (var click in clicks) {
                if (chain.Count > 0 && chain[chain.Count - 1].Segment == click.Segment) continue;
                var segment = track.Segment(click.Segment);
                if (segment == null) { fault = Gone(click.Segment); return null; }
                chain.Add(segment);
            }
            string entry = null;
            for (var i = 1; i < chain.Count; i++) {
                RouteSegment before = chain[i - 1], next = chain[i];
                var pair = "segment " + before.Segment + " and segment " + next.Segment;
                if (chain.Take(i).Any(s => s.Segment == next.Segment)) {
                    fault = new CircuitFault(CircuitFaultKind.PassedTwice, "The circuit route passes segment " + next.Segment + " twice." + Again + ", with each track segment once.", next.Segment);
                    return null;
                }
                var open = i == 1 ? (next.Contains(before.NodeB) ? before.NodeB : next.Contains(before.NodeA) ? before.NodeA : null) : Other(before, entry);
                if (open == null || !next.Contains(open)) {
                    var touches = chain.Take(i).Any(s => next.Contains(s.NodeA) || next.Contains(s.NodeB));
                    // Two segments that don't join may still lie on the two branches of one switch, with track between them.
                    var starts = i == 1 ? new[] { before.NodeA, before.NodeB } : new[] { open };
                    fault = touches
                        ? new CircuitFault(CircuitFaultKind.Fork, "The circuit route forks: segment " + next.Segment + " leaves the route where the route has already passed. A circuit follows one track."
                            + Again + " along one track, and use Add detection for the other track.", next.Segment)
                        : !Reaches(track, before, starts, next, chain, legal: true) && Reaches(track, before, starts, next, chain, legal: false) ? BranchToBranch(before, next)
                        : new CircuitFault(CircuitFaultKind.Gap, "The circuit route has a gap: " + pair + " don't join." + Again + " and include every track segment between them.", before.Segment, next.Segment);
                    return null;
                }
                if (!Passable(track, open, before.Segment, next.Segment)) { fault = BranchToBranch(before, next); return null; }
                entry = open;
            }
            var route = Chain(chain, clicks[0], clicks[clicks.Count - 1]);
            if (route == null) fault = new CircuitFault(CircuitFaultKind.SamePoint, "The circuit route starts and ends at the same point." + Again + " and click its far end last.");
            return route;
        }
        static CircuitFault Gone(string segment) => new CircuitFault(CircuitFaultKind.SegmentGone, "Segment " + segment + " is missing from the loaded track." + Again + ".", segment);
        static CircuitFault BranchToBranch(RouteSegment before, RouteSegment next) => new CircuitFault(CircuitFaultKind.BranchToBranch,
            "The circuit route steps from one branch of a switch to the other, between segment " + before.Segment + " and segment " + next.Segment + ". No train can run that way."
            + Again + " through the track that leads into the switch.", before.Segment, next.Segment);
        // The route search enters a switch's branches only from its stem and leaves a branch only onto it.
        static bool Passable(ICircuitTrack track, string node, string from, string to) {
            var stem = track.SwitchStem(node);
            return stem == null || stem == from || stem == to;
        }
        // Whether a few segments off the route lead from the start nodes to the target segment; legal keeps to the moves a train can make.
        const int LinkSegments = 8;
        static bool Reaches(ICircuitTrack track, RouteSegment from, IEnumerable<string> starts, RouteSegment target, IReadOnlyList<RouteSegment> chain, bool legal) {
            var passed = new HashSet<string>(chain.Select(s => s.Segment), StringComparer.Ordinal);
            var front = starts.Where(node => node != null).Select(node => (Node: node, Segment: from.Segment)).ToList();
            var seen = new HashSet<string>(front.Select(f => f.Node + "|" + f.Segment), StringComparer.Ordinal);
            for (var depth = 0; depth <= LinkSegments && front.Count > 0; depth++) {
                var next = new List<(string Node, string Segment)>();
                foreach (var (node, segment) in front) {
                    foreach (var onward in track.SegmentsAt(node) ?? Array.Empty<string>()) {
                        if (onward == segment || (legal && !Passable(track, node, segment, onward))) continue;
                        if (onward == target.Segment) return true;
                        if (passed.Contains(onward)) continue;
                        var found = track.Segment(onward);
                        if (found == null) continue;
                        var far = Other(found, node);
                        if (seen.Add(far + "|" + onward)) next.Add((far, onward));
                    }
                }
                front = next;
            }
            return false;
        }
        public const string NotAlongOneRoute = "This circuit's spans don't share a circuit route. Select a circuit route to rebuild them.";
        // The route an existing circuit lies along: approach A back to front, the island span, then approach B. Null when its spans don't lie along one route.
        public static CircuitRoute Current(IReadOnlyList<SpanRange> stored, ICircuitRoutes routes, out IslandSpan island) {
            island = null;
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
                island = new IslandSpan(Math.Min(from.Value, to.Value), Math.Max(from.Value, to.Value), IslandBasis.Current);
                return route;
            }
            return null;
        }
        static void Join(List<RouteSegment> chain, IReadOnlyList<RouteSegment> next) {
            var shared = Math.Min(chain.Count, next.Count);
            while (shared > 0 && !chain.Skip(chain.Count - shared).Select(s => s.Segment).SequenceEqual(next.Take(shared).Select(s => s.Segment))) shared--;
            chain.AddRange(next.Skip(shared));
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
    internal enum CircuitFaultKind { Incomplete, SegmentGone, PassedTwice, Fork, Gap, BranchToBranch, SamePoint, NotAlongOneRoute, IslandOffRoute, NoSearchRoute, SearchDetour }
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
        public const string IslandOffRoute = "The island span must lie on the circuit route, with track left for both approach spans. Move or shorten the island span, or pick a longer circuit route.";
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
                    fault = new CircuitFault(CircuitFaultKind.NoSearchRoute, "The game couldn't find connected track for " + name + ". Check that the track is connected, then pick the circuit route again.") { Role = CircuitCoverage.Roles[role] };
                    break;
                }
                // The search runs from the span's From end, which is the island end for both approach spans.
                var expected = route.Between(ends[role][0], ends[role][1], out var touching);
                if (role == 1 && searched[0] != expected.FirstOrDefault()) searched.Reverse();
                while (searched.Count > expected.Count && touching.Contains(searched[0])) searched.RemoveAt(0);
                while (searched.Count > expected.Count && touching.Contains(searched[searched.Count - 1])) searched.RemoveAt(searched.Count - 1);
                if (!searched.SequenceEqual(expected, StringComparer.Ordinal))
                    fault = new CircuitFault(CircuitFaultKind.SearchDetour, "The game takes a different path for " + name + ": it uses " + String.Join(", ", searched) + " instead of "
                        + String.Join(", ", expected) + ". The game takes the shortest track between the two ends of a span. Pick a circuit route along that track, or end the route before the other track joins.", searched.ToArray()) {
                        Role = CircuitCoverage.Roles[role], Expected = expected.ToArray(),
                    };
            }
            return fault == null ? value : null;
        }
    }
    // The editor's state for one circuit: what it opened with, the picked circuit route and the island span.
    internal sealed class CircuitDraft {
        internal static readonly string[] IslandLabels = { "Center", "Length" };
        internal const string PlaceIsland = "There's no crossing pad or road on this circuit route to center the island span on. Click Place island, then click where the road crosses the route.";
        internal const string StillPicking = "Click Finish route to finish selecting the circuit route.";
        internal const string IslandNotNumbers = "Preview needs the island span's center and length in meters. Enter numbers, such as 45 or 45.5.";
        internal const string OffRoute = "Select a track segment on the circuit route.";
        List<TrackLocation> clicks;
        string[] shown = { "", "" };
        bool moved;
        internal IReadOnlyList<SpanRange> Stored { get; private set; }
        internal CircuitRoute Route { get; private set; }
        internal CircuitFault RouteFault { get; private set; }
        internal IslandSpan Island { get; private set; }
        // What the route's length measures: a picked route runs from the first click to the last, so its length depends on
        // where the modder clicked the end segments; one click takes the whole segment; an opened circuit's route covers its spans.
        internal string LengthMeasure { get; private set; } = CurrentMeasure;
        internal const string CurrentMeasure = "over its approach and island spans", ClickedMeasure = "between the points you clicked first and last",
            SegmentMeasure = "over the whole track segment";
        internal readonly string[] IslandFields = { "", "" };
        internal bool Picking => clicks != null;
        internal IReadOnlyList<TrackLocation> Clicks => clicks ?? (IReadOnlyList<TrackLocation>)Array.Empty<TrackLocation>();
        int revision;
        // Counts picks and placements, not typing in the island fields.
        internal int Revision => revision;
        // Changes whenever Preview would give another result.
        internal string Stamp => revision + "|" + IslandFields[0] + "|" + IslandFields[1];
        // Every picked segment as a whole, for drawing while the route is being picked.
        internal IReadOnlyList<SpanRange> PickedStretches => Clicks.Select(click => click.Segment).Distinct(StringComparer.Ordinal)
            .Select(segment => new SpanRange(new TrackLocation(segment, "a", 0), new TrackLocation(segment, "b", 0))).ToArray();
        // The island span as the fields give it now; null while they give none.
        internal IslandSpan EnteredIsland => Entered(out var island) == null ? island : null;
        // An opened circuit changes no span until the modder picks a new circuit route or moves or resizes the island span.
        internal bool Changed => moved || IslandFields[0] != shown[0] || IslandFields[1] != shown[1];

        internal void Open(CircuitCoverage value, ICircuitRoutes routes) {
            clicks = null; moved = false; revision++; RouteFault = null;
            var ranges = value?.CurrentRanges ?? (value?.Kind == CircuitKind.Detached ? value.SpanRanges : null);
            Stored = ranges?.ToArray();
            Route = CircuitRoute.Current(Stored, routes, out var island);
            LengthMeasure = CurrentMeasure;
            if (Stored != null && Route == null) RouteFault = new CircuitFault(CircuitFaultKind.NotAlongOneRoute, CircuitRoute.NotAlongOneRoute);
            Show(island);
        }
        void Show(IslandSpan island) {
            Island = island;
            shown = island == null ? new[] { "", "" } : new[] { CommandBand.Number(Math.Round(island.Center, 2)), CommandBand.Number(Math.Round(island.Length, 2)) };
            IslandFields[0] = shown[0]; IslandFields[1] = shown[1];
        }
        internal void BeginRoute() { clicks = new List<TrackLocation>(); revision++; }
        internal void Click(TrackLocation at) { if (clicks != null && at != null) { clicks.Add(at); revision++; } }
        internal void AbandonRoute() { if (clicks != null) { clicks = null; revision++; } }
        // Ends picking. Without a click nothing changes; otherwise the clicked route replaces the current one and the island span
        // stays where it was when it lies on the new route, else it is proposed again.
        internal void EndRoute(ICircuitTrack track, Func<CircuitRoute, IslandSpan> propose) {
            var picked = clicks; clicks = null; revision++;
            if (picked == null || picked.Count == 0) return;
            var previous = Island;
            var center = Route != null && previous != null ? Route.At(previous.Center) : null;
            Route = CircuitRoute.Picked(picked, track, out var fault);
            LengthMeasure = picked.Count == 1 ? SegmentMeasure : ClickedMeasure;
            RouteFault = fault; moved = true;
            if (Route == null) { Show(null); return; }
            var along = center == null ? null : Route.Coordinate(center);
            Show(along != null ? IslandProposal.Fit(Route, along.Value, previous.Length, previous.Basis) : propose?.Invoke(Route));
        }
        internal string Place(TrackLocation click) {
            if (Route == null) return CircuitRoute.Incomplete;
            var along = Route.Coordinate(click);
            if (along == null) return OffRoute;
            var length = Entered(out var entered) == null && entered != null ? entered.Length : IslandProposal.ClickLength;
            var placed = IslandProposal.Fit(Route, along.Value, length, IslandBasis.Click);
            if (placed == null) return CircuitSpans.IslandOffRoute;
            Show(placed); moved = true; revision++;
            return null;
        }
        // The island span as the fields give it.
        string Entered(out IslandSpan island) {
            island = Island;
            if (Island == null) return PlaceIsland;
            if (IslandFields[0] == shown[0] && IslandFields[1] == shown[1]) return null;
            if (!CommandBand.Entered(IslandFields[0], Island.Center, out var center, Math.Round(Island.Center, 2)) || !CommandBand.Entered(IslandFields[1], Island.Length, out var length, Math.Round(Island.Length, 2))
                || Double.IsNaN(center + length) || Double.IsInfinity(center + length)) {
                island = null;
                return IslandNotNumbers;
            }
            island = new IslandSpan(center - length / 2, center + length / 2, IslandBasis.Entered);
            return null;
        }
        // What Preview checks and Apply writes; the problem says what to do when there is nothing to preview yet.
        internal CircuitCoverage Value(bool addition, ICircuitRoutes routes, out string problem) {
            problem = null;
            if (Picking) { problem = StillPicking; return null; }
            if (!Changed && Stored != null) return addition ? CircuitCoverage.Added(Stored[0], Stored[1], Stored[2]) : CircuitCoverage.Tracks(Stored[0], Stored[1], Stored[2]);
            if (Route == null) { problem = RouteFault?.Text ?? CircuitRoute.Incomplete; return null; }
            problem = Entered(out var island);
            if (problem != null) return null;
            var value = CircuitSpans.Derive(Route, island, addition, Stored, routes, out var fault);
            problem = fault?.Text;
            return value;
        }
    }
}
