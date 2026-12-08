// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using static CoverageKit;

// Main line N0 -S1- N1 -S2- N2 -S3- N3 -S4- N4, west to east; S1 and S3 run east to west. The siding S6 joins N1 and N2
// the long way round, the branch S5 leaves the switch at N3 and runs on as S7, and T1 is a second track that joins nothing.
// No segment sets a speed limit unless a test gives one.
sealed class TrackNet : ICircuitTrack {
    readonly RouteSegment[] segments;
    public TrackNet(IReadOnlyDictionary<string, int> speedLimits = null) {
        int Limit(string id) => speedLimits != null && speedLimits.TryGetValue(id, out var limit) ? limit : 0;
        segments = new[] {
            new RouteSegment("S1", 80, "N1", "N0", Limit("S1")), new RouteSegment("S2", 100, "N1", "N2", Limit("S2")), new RouteSegment("S3", 60, "N3", "N2", Limit("S3")),
            new RouteSegment("S4", 120, "N3", "N4", Limit("S4")), new RouteSegment("S5", 90, "N3", "N5", Limit("S5")), new RouteSegment("S6", 300, "N1", "N2", Limit("S6")),
            new RouteSegment("S7", 70, "N5", "N6", Limit("S7")), new RouteSegment("T1", 200, "M0", "M1", Limit("T1")),
        };
    }
    readonly Dictionary<string, string> stems = new Dictionary<string, string> { ["N1"] = "S1", ["N2"] = "S3", ["N3"] = "S3" };
    RouteSegment Segment(string id) => segments.FirstOrDefault(s => s.Segment == id);
    public string SwitchStem(string node) => stems.TryGetValue(node, out var stem) ? stem : null;
    static double FromA(TrackLocation at, RouteSegment s) => at.End == "a" ? at.Distance : s.Length - at.Distance;
    static string Other(RouteSegment s, string node) => s.NodeA == node ? s.NodeB : s.NodeA;
    // The game's search for a span has no train length, so it passes a switch between any two of its segments (Searcher's
    // _mustClearSwitches). This double keeps to the shortest route a train can run where there is one; where there is none it
    // returns the shortest route that turns back at a switch from one branch onto the other, as the live search did at Allen.
    public IReadOnlyList<RouteSegment> Route(TrackLocation from, TrackLocation to) {
        RouteSegment first = Segment(from.Segment), last = Segment(to.Segment);
        if (first == null || last == null) return Array.Empty<RouteSegment>();
        if (first == last) return new[] { first };
        return Shortest(from, to, throughStemOnly: true) ?? Shortest(from, to, throughStemOnly: false)
            ?? (IReadOnlyList<RouteSegment>)Array.Empty<RouteSegment>();
    }
    List<RouteSegment> Shortest(TrackLocation from, TrackLocation to, bool throughStemOnly) {
        RouteSegment first = Segment(from.Segment), last = Segment(to.Segment);
        List<RouteSegment> best = null; var shortest = Double.PositiveInfinity;
        void Walk(List<RouteSegment> path, string node, double length) {
            var here = path[path.Count - 1];
            foreach (var next in segments.Where(s => s != here && (s.NodeA == node || s.NodeB == node) && !path.Contains(s))) {
                var stem = SwitchStem(node);
                var branchToBranch = stem != null && stem != here.Segment && stem != next.Segment;
                if (throughStemOnly && branchToBranch) continue;
                if (next == last) {
                    var total = length + (next.NodeA == node ? FromA(to, next) : next.Length - FromA(to, next));
                    if (total < shortest) { shortest = total; best = path.Concat(new[] { next }).ToList(); }
                    continue;
                }
                path.Add(next); Walk(path, Other(next, node), length + next.Length); path.RemoveAt(path.Count - 1);
            }
        }
        Walk(new List<RouteSegment> { first }, first.NodeA, FromA(from, first));
        Walk(new List<RouteSegment> { first }, first.NodeB, first.Length - FromA(from, first));
        return best;
    }
    // Mirrors GetCarsOnSpan: from lower away from lower.end, onward through the far node while the next segment is on the route.
    public string Walked(SpanRange span) {
        var route = Route(span.From, span.To);
        if (route.Count == 1) return route[0].Segment;
        var walked = new List<string> { span.From.Segment };
        var node = span.From.End == "a" ? route[0].NodeB : route[0].NodeA;
        for (var k = 1; k < route.Count && (route[k].NodeA == node || route[k].NodeB == node); k++) {
            walked.Add(route[k].Segment);
            node = Other(route[k], node);
        }
        return String.Join(",", walked);
    }
}
// Every segment on its own: the route search only finds a route inside one segment.
sealed class LooseSegments : ICircuitTrack {
    readonly Dictionary<string, double> lengths;
    public LooseSegments(Dictionary<string, double> lengths) { this.lengths = lengths; }
    public string SwitchStem(string node) => null;
    public IReadOnlyList<RouteSegment> Route(TrackLocation from, TrackLocation to) =>
        from.Segment == to.Segment && lengths.TryGetValue(from.Segment, out var length) ? new[] { new RouteSegment(from.Segment, length, from.Segment + "-a", from.Segment + "-b") } : Array.Empty<RouteSegment>();
}
static class CircuitRouteTests {
    public static void Run() {
        RouteBetweenTwoEndsIsTheGamesRouteOrNamesItsFault();
        IslandSpanIsProposedAtThePadElseTheRoadElseAClick();
        RoadsCrossTheRouteWithTheirFootprint();
        ApproachSpansStartAtTheIslandSpanAndEndAtTheFarEndsOfTheRoute();
        DerivationNamesWhatTheRouteSearchDoesNotFollow();
        ExistingCircuitOpensWithItsRouteAndChangesNothingUntilEdited();
        AddDetectionStartsEmptyAndBuildsFromTwoPickedEnds();
        IslandSpanThatMissesThePadOrTheRoadWarns();
        ShortApproachSpanWarnsWithItsShortfallAtLineSpeed();
        SpanLengthIsMeasuredAlongTheRouteSearch();
        Console.WriteLine("PASS: a circuit is built from the circuit route between two picked ends");
    }
    static TrackLocation At(string segment, double distance, string end = "a") => new TrackLocation(segment, end, distance);
    static SpanRange Span(TrackLocation from, TrackLocation to) => new SpanRange(from, to);
    static string Text(SpanRange r) => r.From.Segment + " " + r.From.End + " " + N(r.From.Distance) + " / " + r.To.Segment + " " + r.To.End + " " + N(r.To.Distance);
    // The main line from 10 m inside S1 to 100 m into S4: 330 m, with S2 from 70 to 170.
    static readonly TrackLocation LineStart = At("S1", 70), LineEnd = At("S4", 100);
    static CircuitRoute Between(TrackLocation start, TrackLocation end, ICircuitTrack routes) => CircuitRoute.Between(start, end,
        routes, out _);
    static CircuitRoute WholeLine(TrackNet net) => Between(LineStart, LineEnd, net);

    static void RouteBetweenTwoEndsIsTheGamesRouteOrNamesItsFault() {
        // Searched: the segments the route search returns where a case expects a fault, empty where it finds none. The search
        // returns a route that turns back at a switch, as the live search did at Allen; the circuit route refuses it.
        var cases = new (string Name, TrackLocation Start, TrackLocation End, string Segments, double Length, CircuitFaultKind? Fault,
            string Searched)[] {
            ("along the main line", LineStart, LineEnd, "S1,S2,S3,S4", 330, null, null),
            ("picked from the other end", LineEnd, LineStart, "S4,S3,S2,S1", 330, null, null),
            ("both ends on one segment", At("S2", 20), At("S2", 90), "S2", 70, null, null),
            ("both ends on one segment, measured from either end", At("S2", 10, "b"), At("S2", 20), "S2", 70, null, null),
            ("through a switch from its stem onto the branch", At("S3", 30), At("S5", 40), "S3,S5", 70, null, null),
            ("from the track beyond a branch back through the switch", At("S7", 40), At("S2", 50), "S7,S5,S3,S2", 240, null, null),
            ("past a siding the search takes the shorter track", LineStart, At("S3", 30), "S1,S2,S3", 200, null, null),
            ("an end on the siding goes over the siding", LineStart, At("S6", 100), "S1,S6", 170, null, null),
            ("the two branches of one switch", At("S4", 100), At("S5", 40), null, 0, CircuitFaultKind.TurnsBack, "S4,S5"),
            ("one branch and the track beyond the other", At("S4", 100), At("S7", 40), null, 0, CircuitFaultKind.TurnsBack, "S4,S5,S7"),
            ("the main line and its siding between the same switches", At("S2", 20), At("S6", 100), null, 0, CircuitFaultKind.TurnsBack,
                "S2,S6"),
            ("the second track of the crossing", At("S2", 20), At("T1", 30), null, 0, CircuitFaultKind.NoRoute, ""),
            ("an end on a segment that is gone", At("S2", 20), At("Sgone", 5), null, 0, CircuitFaultKind.NoRoute, ""),
            ("the same point twice", At("S2", 20), At("S2", 20), null, 0, CircuitFaultKind.SamePoint, "S2"),
            ("the same point named from the other end", At("S2", 20), At("S2", 80, "b"), null, 0, CircuitFaultKind.SamePoint, "S2"),
        };
        foreach (var c in cases) {
            var net = new TrackNet();
            var route = CircuitRoute.Between(c.Start, c.End, net, out var fault);
            if (c.Fault != null) {
                var searched = String.Join(",", net.Route(c.Start, c.End).Select(s => s.Segment));
                Assert(searched == c.Searched, c.Name + ": the route search returns " + searched);
                Assert(route == null && fault != null && fault.Kind == c.Fault, c.Name + " is the fault " + c.Fault + ": " + fault?.Kind);
                var named = fault.Kind != CircuitFaultKind.TurnsBack || fault.Segments.Count == 2;
                Assert(named, c.Name + ": the fault names the two branches where the route turns back");
                continue;
            }
            Assert(route != null && fault == null && String.Join(",", route.Segments) == c.Segments && Math.Abs(route.Length - c.Length) < 1e-9, c.Name + ": " + (fault?.Text ?? String.Join(",", route.Segments) + " " + route.Length));
        }
        var main = WholeLine(new TrackNet());
        Assert(Text(Span(main.At(0), main.At(330, towardStart: true))) == "S1 a 70 / S4 a 100" && main.Coordinate(At("S2", 45)) == 115 && main.Coordinate(At("S3", 15, "b")) == 185
            && main.Coordinate(At("S1", 75)) == null && main.Coordinate(At("S5", 10)) == null,
                "Route coordinates count from the start; track outside the two ends is off the route");
        Assert(Text(Span(main.At(70, towardStart: true), main.At(70))) == "S1 a 0 / S2 a 0", "Where two segments meet, either side can be named");
    }

    static void IslandSpanIsProposedAtThePadElseTheRoadElseAClick() {
        var route = WholeLine(new TrackNet());
        var onRoute = new RoutePad(At("S2", 50), 7, 30); var nearer = new RoutePad(At("S3", 20), 9, 4); var offRoute = new RoutePad(At("T1", 50), 7, 1);
        var road = new RoadCrossing(200, 7.5, 12); var nearerRoad = new RoadCrossing(90, 6.7, 3); var beyond = new RoadCrossing(400, 6.7, 1);
        var cases = new (string Name, RoutePad[] Pads, RoadCrossing[] Roads, TrackLocation Click, IslandBasis? Basis, double Center, double Length)[] {
            ("the crossing pad on the route", new[] { onRoute, offRoute }, new[] { road }, At("S4", 10), IslandBasis.Pad, 120, 10),
            ("of two pads on the route, the one nearest the controller", new[] { onRoute, nearer }, null, null, IslandBasis.Pad, 210, 12),
            ("no pad on the route: the road", new[] { offRoute }, new[] { road, beyond }, At("S4", 10), IslandBasis.Road, 200, 11.5),
            ("of two roads, the one nearest the controller", null, new[] { road, nearerRoad }, null, IslandBasis.Road, 90, 10.7),
            ("no pad and no road: the click", new[] { offRoute }, new[] { beyond }, At("S4", 10), IslandBasis.Click, 240, 11),
            ("a click off the route proposes nothing", null, null, At("S5", 10), null, 0, 0),
            ("nothing to go by", null, null, null, null, 0, 0),
            ("a pad at the end of the route leaves room for the approach span", new[] { new RoutePad(At("S1", 68), 7, 1) }, null, null, IslandBasis.Pad, 6, 10),
        };
        foreach (var c in cases) {
            var island = IslandProposal.Propose(route, c.Pads, c.Roads, c.Click);
            if (c.Basis == null) { Assert(island == null, c.Name); continue; }
            Assert(island != null && island.Basis == c.Basis && Math.Abs(island.Center - c.Center) < 1e-9 && Math.Abs(island.Length - c.Length) < 1e-9,
                c.Name + ": " + (island == null ? "none" : island.Basis + " " + island.Center + " " + island.Length));
        }
        var tight = Between(At("S2", 20), At("S2", 26), new TrackNet());
        var fitted = IslandProposal.Fit(tight, 3, 11, IslandBasis.Click);
        Assert(fitted.From == 1 && fitted.To == 5, "On a short route the island span shrinks to leave both approach spans their room");
        Assert(IslandProposal.Fit(Between(At("S2", 20), At("S2", 22.5), new TrackNet()), 1, 11, IslandBasis.Click) == null,
            "A route too short for an island span and two approach spans gets no proposal");
    }

    static void RoadsCrossTheRouteWithTheirFootprint() {
        // The route runs east along z = 0 from x = 100; route coordinate = x - 100.
        var line = new[] { new RoutePoint(0, 100, 0), new RoutePoint(50, 150, 0), new RoutePoint(120, 220, 0) };
        IReadOnlyList<RoadPoint> Road(double x0, double z0, double x1, double z1, double w0, double w1) => new[] { new RoadPoint(x0, z0, w0), new RoadPoint(x1, z1, w1) };
        var cases = new (string Name, IReadOnlyList<RoadPoint> Road, double? Along, double Footprint)[] {
            ("square across the route", Road(130, -20, 130, 20, 6.7, 6.7), 30, 6.7),
            ("at 30 degrees covers twice its width", Road(180 - 20 * Math.Sqrt(3), -20, 180 + 20 * Math.Sqrt(3), 20, 7, 7), 80, 14),
            ("width between two road points", Road(160, -10, 160, 30, 6, 10), 60, 7),
            ("nearly along the track is capped", Road(100, -1, 220, 1, 8, 8), 60, 8 / 0.17),
            ("ends before the track", Road(130, 5, 130, 20, 6.7, 6.7), null, 0),
            ("beside the route", Road(90, -20, 90, 20, 6.7, 6.7), null, 0),
            ("parallel to the route", Road(100, 5, 220, 5, 6.7, 6.7), null, 0),
        };
        foreach (var c in cases) {
            var found = IslandProposal.Roads(line, new[] { c.Road }, 130, 4);
            if (c.Along == null) { Assert(found.Count == 0, "A road " + c.Name + " does not cross"); continue; }
            Assert(found.Count == 1 && Math.Abs(found[0].Along - c.Along.Value) < 1e-6 && Math.Abs(found[0].Footprint - c.Footprint) < 1e-6, "A road " + c.Name + ": "
                + (found.Count == 0 ? "none" : found[0].Along + " " + found[0].Footprint));
        }
        var away = IslandProposal.Roads(line, new[] { Road(130, -20, 130, 20, 6.7, 6.7) }, 130, 4).Single().Away;
        Assert(Math.Abs(away - 4) < 1e-9, "The distance from the crossing controller picks between roads: " + away);
    }

    static void ApproachSpansStartAtTheIslandSpanAndEndAtTheFarEndsOfTheRoute() {
        // (start, end, island from, island to, approach A, island, approach B); approach A runs to the start.
        var cases = new (string Name, TrackLocation Start, TrackLocation End, double From, double To, string A, string Island, string B)[] {
            ("island inside one segment", LineStart, LineEnd, 115, 125, "S2 b 55 / S1 b 10", "S2 a 45 / S2 b 45", "S2 a 55 / S4 b 20"),
            ("the same ends picked the other way round swap approach A and approach B", LineEnd, LineStart, 205, 215,
                "S2 a 55 / S4 b 20", "S2 b 45 / S2 a 45", "S2 b 55 / S1 b 10"),
            ("island from the start of a segment", LineStart, LineEnd, 70, 82, "S1 a 0 / S1 b 10", "S2 a 0 / S2 b 88", "S2 a 12 / S4 b 20"),
            ("island over two segments", LineStart, LineEnd, 160, 180, "S2 b 10 / S1 b 10", "S2 a 90 / S3 a 50", "S3 b 10 / S4 b 20"),
            ("the whole circuit on one segment", At("S2", 5), At("S2", 95), 40, 50, "S2 b 55 / S2 a 5", "S2 a 45 / S2 b 45",
                "S2 a 55 / S2 b 5"),
            ("approach through a switch onto the branch", At("S2", 50), At("S5", 60), 20, 30, "S2 b 30 / S2 a 50", "S2 a 70 / S2 b 20",
                "S2 a 80 / S5 b 30"),
        };
        foreach (var c in cases) {
            var net = new TrackNet();
            var route = CircuitRoute.Between(c.Start, c.End, net, out var routeFault);
            foreach (var addition in new[] { false, true }) {
                var value = CircuitSpans.Derive(route, new IslandSpan(c.From, c.To, IslandBasis.Entered), addition, null, net, out var fault);
                Assert(value != null && fault == null && value.Kind == (addition ? CircuitKind.Added : CircuitKind.Tracks), c.Name + " derives: " + (routeFault ?? fault)?.Text);
                var spans = value.Ranges.Select(Text).ToArray();
                Assert(spans.SequenceEqual(new[] { c.A, c.Island, c.B }), c.Name + ": " + String.Join("; ", spans));
                foreach (var role in new[] { 0, 2 }) {
                    var span = value.Ranges[role];
                    Assert(route.Coordinate(span.From) == (role == 0 ? c.From : c.To), c.Name + ": " + CircuitCoverage.Roles[role] + " starts at the island span");
                    Assert(Math.Abs(route.Coordinate(span.To).Value - (role == 0 ? 0 : route.Length)) < 1e-9, c.Name + ": " + CircuitCoverage.Roles[role] + " ends at the far end of the route");
                    Assert(net.Walked(span) == String.Join(",", net.Route(span.From, span.To).Select(s => s.Segment)), c.Name + ": the game's walk from lower covers the whole " + CircuitCoverage.Roles[role] + ": " + net.Walked(span));
                }
            }
        }
    }

    static void DerivationNamesWhatTheRouteSearchDoesNotFollow() {
        var net = new TrackNet();
        // A circuit over the siding opens with its route; with the island span moved off the siding, the search between the ends
        // of approach B runs over the shorter S2.
        var siding = new[] { Span(At("S6", 20), At("S1", 10, "b")), Span(At("S6", 20), At("S6", 30)), Span(At("S6", 30), At("S3", 30)) };
        var route = CircuitRoute.Current(siding, net, out _, out _);
        Assert(route != null && String.Join(",", route.Segments) == "S1,S6,S3" && route.Length == 400,
            "The circuit over the siding lies along one route");
        Assert(CircuitSpans.Derive(route, new IslandSpan(30, 40, IslandBasis.Entered), false, null, net, out var fault) == null
            && fault.Kind == CircuitFaultKind.SearchDetour && fault.Role == CircuitCoverage.Roles[2] && String.Join(",", fault.Segments) == "S1,S2,S3" && String.Join(",", fault.Expected) == "S1,S6,S3", "The shorter track is named: " + fault);
        var cases = new (string Name, double From, double To)[] {
            ("island before the route starts", 0, 10), ("island past the end of the route", 325, 330), ("island with no length", 100, 100), ("island turned round", 120, 110), ("no number", Double.NaN, 5),
        };
        foreach (var c in cases)
            Assert(CircuitSpans.Derive(WholeLine(net), new IslandSpan(c.From, c.To, IslandBasis.Entered), false, null, net, out fault) == null && fault.Kind == CircuitFaultKind.IslandOffRoute, c.Name + ": " + fault);
        Assert(CircuitSpans.Derive(WholeLine(net), null, false, null, net, out fault) == null && fault.Kind == CircuitFaultKind.IslandOffRoute, "No island span yet");
        var cut = new LooseSegments(new Dictionary<string, double> { ["S1"] = 80, ["S2"] = 100, ["S3"] = 60, ["S4"] = 120 });
        Assert(CircuitSpans.Derive(WholeLine(net), new IslandSpan(115, 125, IslandBasis.Entered), false, null, cut, out fault) == null && fault.Kind == CircuitFaultKind.NoSearchRoute && fault.Role == CircuitCoverage.Roles[0], "A route the search cannot find: " + fault);
    }
    static readonly SpanRange[] Existing = { Span(At("S2", 55.2, "b"), At("S1", 10, "b")), Span(At("S2", 45), At("S2", 45, "b")), Span(At("S2", 56.5), At("S4", 20, "b")) };

    static void ExistingCircuitOpensWithItsRouteAndChangesNothingUntilEdited() {
        var net = new TrackNet();
        var kinds = new (string Name, CircuitCoverage Value, bool Addition)[] {
            ("the map's own circuit", CircuitCoverage.Native(new[] { "Pa", "Pi", "Pb" }, Existing), false),
            ("a circuit with selected tracks", CircuitCoverage.Tracks(Existing[0], Existing[1], Existing[2]), false),
            ("a detection addition", CircuitCoverage.Added(Existing[0], Existing[1], Existing[2]), true),
        };
        foreach (var kind in kinds) {
            var draft = new CircuitDraft(); draft.Open(kind.Value, net);
            Assert(draft.Route != null && String.Join(",", draft.Route.Segments) == "S1,S2,S3,S4" && draft.Route.Length == 330 && draft.Island.From == 115 && draft.Island.To == 125
                && draft.Island.Basis == IslandBasis.Current && draft.IslandFields.SequenceEqual(new[] { "120", "10" }), kind.Name + " opens with its current circuit route and island span");
            var value = draft.Value(kind.Addition, net, out var problem);
            Assert(!draft.Changed && problem == null && value.Kind == (kind.Addition ? CircuitKind.Added : CircuitKind.Tracks) && value.Ranges.Zip(Existing, ReferenceEquals).All(x => x),
                kind.Name + " keeps its spans as stored, gap and overlap at the island span included: " + problem);
            var stamp = draft.Stamp;
            draft.IslandFields[1] = "14";
            var resized = draft.Value(kind.Addition, net, out problem);
            Assert(draft.Changed && draft.Stamp != stamp && problem == null && resized.Ranges.Select(Text).SequenceEqual(new[] { "S2 b 57 / S1 b 10", "S2 a 43 / S2 b 43", "S2 a 57 / S4 b 20" }),
                kind.Name + ": a resized island span moves both approach spans: " + (problem?.Text ?? String.Join("; ", resized.Ranges.Select(Text))));
            draft.IslandFields[0] = "130"; draft.IslandFields[1] = "10";
            var moved = draft.Value(kind.Addition, net, out problem);
            Assert(problem == null && moved.Ranges.Select(Text).SequenceEqual(new[] { "S2 b 45 / S1 b 10", "S2 a 55 / S2 b 35", "S2 a 65 / S4 b 20" }), kind.Name + ": a moved island span moves both approach spans: " + problem);
            draft.IslandFields[0] = "120";
            Assert(!draft.Changed && draft.Value(kind.Addition, net, out _).Ranges[0] == Existing[0], kind.Name + ": the island span back where it was is no change");
            draft.IslandFields[0] = "here";
            Assert(draft.Value(kind.Addition, net, out problem) == null && problem?.Kind == CircuitFaultKind.IslandNotNumbers, kind.Name + ": a center that is no number is named: " + problem);
        }
        // Each end changes on its own: the other end and the island span stay where they are.
        var relaid = new CircuitDraft(); relaid.Open(kinds[1].Value, net);
        Assert(Text(Span(relaid.Start, relaid.End)) == "S1 b 10 / S4 b 20", "An opened circuit starts with the far ends of its approach "
            + "spans as start and end");
        relaid.Pick(false, At("S5", 60), net, _ => throw new InvalidOperationException("the island span stays where it was"));
        var rerouted = relaid.Value(false, net, out var reroutedProblem);
        Assert(relaid.Changed && reroutedProblem == null && String.Join(",", relaid.Route.Segments) == "S1,S2,S3,S5"
            && rerouted.Ranges.Select(Text).SequenceEqual(new[] { "S2 b 55 / S1 b 10", "S2 a 45 / S2 b 45", "S2 a 55 / S5 b 30" }),
            "A new end keeps the start and an island span that lies on the new route, and rebuilds both approach spans: "
                + reroutedProblem);
        relaid.Pick(true, At("S2", 10), net, _ => throw new InvalidOperationException("the island span stays where it was"));
        rerouted = relaid.Value(false, net, out reroutedProblem);
        Assert(reroutedProblem == null && rerouted.Ranges.Select(Text).SequenceEqual(new[] { "S2 b 55 / S2 a 10", "S2 a 45 / S2 b 45",
            "S2 a 55 / S5 b 30" }), "A new start keeps the end: " + reroutedProblem);
        relaid.Pick(true, At("T1", 30), net, _ => throw new InvalidOperationException("no proposal without a route"));
        Assert(relaid.Route == null && relaid.RouteFault.Kind == CircuitFaultKind.NoRoute && relaid.Value(false, net,
            out reroutedProblem) == null && reroutedProblem?.Kind == CircuitFaultKind.NoRoute,
            "A start with no route to the end blocks Preview with what to do: " + reroutedProblem);
        relaid.Pick(true, At("S2", 10), net, _ => throw new InvalidOperationException("the island span comes back where it was"));
        Assert(relaid.Value(false, net, out _).Ranges.Select(Text).SequenceEqual(new[] { "S2 b 55 / S2 a 10", "S2 a 45 / S2 b 45",
            "S2 a 55 / S5 b 30" }), "A start picked again after the fault restores the route and the island span");
        var untouched = new CircuitDraft(); untouched.Open(kinds[1].Value, net);
        untouched.Pick(true, null, net, null);
        Assert(!untouched.Changed && untouched.Value(false, net, out _).Ranges[2] == Existing[2],
            "A pick without a track location changes nothing");

        // Approach B runs from S4 through the switch at N3 onto the branch S5: the route search returns it, but no train can run it.
        // The circuit opens unchanged and names the switch, like one whose spans share no route.
        var turning = new[] { Span(At("S4", 20), At("S4", 100)), Span(At("S4", 20), At("S4", 10)), Span(At("S4", 10), At("S5", 40)) };
        var turned = new CircuitDraft(); turned.Open(CircuitCoverage.Tracks(turning[0], turning[1], turning[2]), net);
        var turnedValue = turned.Value(false, net, out var turnedProblem);
        Assert(turned.Route == null && turned.RouteFault?.Kind == CircuitFaultKind.TurnsBack
            && String.Join(",", turned.RouteFault.Segments) == "S4,S5" && !turned.Changed && turnedProblem == null
            && turnedValue.Ranges.Zip(turning, ReferenceEquals).All(x => x),
            "A circuit whose stored span turns back at a switch opens unchanged and names the switch: " + turned.RouteFault);

        // Both approach spans on the same side of the island span: no single route, yet the circuit still opens and stays as stored.
        var folded = new[] { Existing[0], Existing[1], Span(At("S2", 40, "b"), At("S1", 30, "b")) };
        var odd = new CircuitDraft(); odd.Open(CircuitCoverage.Tracks(folded[0], folded[1], folded[2]), net);
        Assert(odd.Route == null && odd.RouteFault?.Kind == CircuitFaultKind.NotAlongOneRoute && !odd.Changed && odd.Value(false, net, out var oddProblem).Ranges.Zip(folded, ReferenceEquals).All(x => x) && oddProblem == null,
            "A circuit whose spans don't lie along one route opens unchanged and asks for a route");
        odd.Pick(true, LineStart, net, null);
        Assert(odd.Value(false, net, out oddProblem) == null && oddProblem?.Kind == CircuitFaultKind.PickEnd,
            "With its start picked it asks for the end: " + oddProblem);
        odd.Pick(false, LineEnd, net, route => IslandProposal.Fit(route, 120, 10, IslandBasis.Click));
        Assert(odd.Value(false, net, out oddProblem).Ranges.Select(Text).SequenceEqual(new[] { "S2 b 55 / S1 b 10", "S2 a 45 / S2 b 45",
            "S2 a 55 / S4 b 20" }), "Two picked ends rebuild it: " + oddProblem);

        // Against the editing session: an untouched circuit previews as unchanged, a detached one opens with the map's own spans.
        var routes = new LooseSegments(new Dictionary<string, double> { ["Sother"] = 400, ["Sold"] = 600, ["Snew"] = 600 });
        var (f, session, mapEditor, _) = Session();
        var native = new CircuitDraft(); native.Open(session.Coverage(Crossing)["P6id"], routes);
        Assert(native.Route != null && native.Route.Length == 380 && native.Island.From == 190 && native.Island.To == 200, "The fixture circuit opens with its route on one segment");
        var same = native.Value(false, routes, out _);
        var preview = session.PreviewCoverage(Crossing, "P6id", same);
        Assert(preview.Error == null && preview.Unchanged, "An untouched circuit previews as unchanged, so Apply stays inactive");
        var outcome = session.Cover(Crossing, "P6id", same);
        Assert(outcome.Applied && outcome.Unchanged && f.World.Mutations == 0 && f.Native && mapEditor.UndoGroups.Count == 0 && session.ScenePatchFileText.Contains("\"modifications\": {}"), "Apply without change mutates nothing");
        Assert(session.Cover(Crossing, "P6id", CircuitCoverage.Detached).Applied, "P6id detached");
        var detached = new CircuitDraft(); detached.Open(session.Coverage(Crossing)["P6id"], routes);
        var reattach = detached.Value(false, routes, out _);
        Assert(detached.Route != null && !detached.Changed && reattach.Kind == CircuitKind.Tracks && Text(reattach.Ranges[1]) == "Sother a 190 / Sother a 200", "A detached circuit opens with the map's own spans");
        var back = session.PreviewCoverage(Crossing, "P6id", reattach);
        Assert(back.Error == null && !back.Unchanged && session.Cover(Crossing, "P6id", reattach).Applied && f.World.Detects(f.Crossing, "Sother", 195), "Preview and Apply use the map's own spans as selected tracks");
        Assert(session.Cover(Crossing, "P6id", null).Applied && f.Native && session.Coverage(Crossing)["P6id"].Kind == CircuitKind.Native, "Clear circuit restores native detection");
        var fileOnly = new CircuitDraft(); fileOnly.Open(CircuitCoverage.Detached, routes);
        Assert(fileOnly.Stored == null && fileOnly.Route == null && fileOnly.Value(false, routes, out var none) == null
            && none?.Kind == CircuitFaultKind.PickStart, "A detach without the map's spans starts empty");
    }

    static void AddDetectionStartsEmptyAndBuildsFromTwoPickedEnds() {
        var net = new TrackNet();
        var draft = new CircuitDraft(); draft.Open(null, net);
        Assert(draft.Stored == null && draft.Start == null && draft.End == null && draft.Route == null && draft.Island == null
            && draft.RouteFault == null && !draft.Changed
            && draft.IslandFields.All(v => v == ""), "Add detection starts with no circuit route");
        Assert(draft.Value(true, net, out var problem) == null && problem?.Kind == CircuitFaultKind.PickStart, "Preview asks for the start: "
            + problem);
        Assert(draft.Place(At("S2", 50))?.Kind == CircuitFaultKind.PickStart, "The island span needs a route first");

        // The ends can be picked in either order; one end alone gives no route yet.
        draft.Pick(false, LineEnd, net, _ => throw new InvalidOperationException("no proposal without a route"));
        Assert(draft.Changed && draft.Route == null && draft.RouteFault == null && draft.Value(true, net, out problem) == null
            && problem?.Kind == CircuitFaultKind.PickStart, "With only its end the circuit asks for the start: " + problem);
        draft.Pick(true, At("T1", 30), net, _ => throw new InvalidOperationException("no proposal without a route"));
        Assert(draft.Route == null && draft.RouteFault.Kind == CircuitFaultKind.NoRoute && draft.Value(true, net, out problem) == null
            && problem?.Kind == CircuitFaultKind.NoRoute,
            "Two ends with no route between them block Preview with what to do: " + problem);

        CircuitRoute proposedFor = null;
        draft.Pick(true, LineStart, net, route => { proposedFor = route; return null; });
        Assert(draft.Route != null && ReferenceEquals(proposedFor, draft.Route) && draft.RouteFault == null && draft.Island == null
            && String.Join(",", draft.Route.Segments) == "S1,S2,S3,S4",
            "The second end gives the route and asks for an island span proposal");
        Assert(draft.Value(true, net, out problem) == null && problem?.Kind == CircuitFaultKind.PlaceIsland, "Without pad or road the island span waits for a click: " + problem);
        Assert(draft.Place(At("T1", 5))?.Kind == CircuitFaultKind.OffRoute && draft.Island == null, "A click off the route places nothing");
        Assert(draft.Place(At("S2", 50)) == null && draft.Island.Basis == IslandBasis.Click && draft.Island.Center == 120 && draft.Island.Length == 11 && draft.IslandFields.SequenceEqual(new[] { "120", "11" }), "A click places the island span");
        var value = draft.Value(true, net, out problem);
        Assert(problem == null && value.Kind == CircuitKind.Added
            && value.Ranges.Select(Text).SequenceEqual(new[] { "S2 b 55.5 / S1 b 10", "S2 a 44.5 / S2 b 44.5", "S2 a 55.5 / S4 b 20" }),
            "Two ends and one island span give the whole circuit: "
            + (problem?.Text ?? String.Join("; ", value.Ranges.Select(Text))));
        draft.IslandFields[1] = "9";
        Assert(draft.Place(At("S3", 30)) == null && draft.Island.Center == 200 && draft.Island.Length == 9, "A new click moves the island span and keeps the entered length");
        draft.Pick(true, At("S2", 90), net, _ => throw new InvalidOperationException("the island span stays where it was"));
        Assert(draft.Island.Center == 40 && draft.Island.Length == 9, "A start picked closer in keeps the island span at its place on "
            + "the track");
        draft.Pick(false, At("S2", 95), net, route => IslandProposal.Fit(route, 2, 3, IslandBasis.Click));
        Assert(draft.Route.Length == 5 && draft.Island.Center == 2.5 && draft.Island.Basis == IslandBasis.Click,
            "An end picked before the island span proposes the island span again");

        var proposed = new CircuitDraft(); proposed.Open(null, net);
        proposed.Pick(true, LineStart, net, null);
        proposed.Pick(false, LineEnd, net, route => IslandProposal.Propose(route, new[] { new RoutePad(At("S2", 50), 7, 2) }, null, null));
        Assert(proposed.Island.Basis == IslandBasis.Pad && proposed.Value(true, net, out problem).Ranges.Select(Text).SequenceEqual(new[] { "S2 b 55 / S1 b 10", "S2 a 45 / S2 b 45", "S2 a 55 / S4 b 20" }),
            "With a crossing pad on the route the proposal needs no further click: " + problem);
    }

    // The circuit of the main line with its island span from 115 to 125 m, in the game's form.
    static IReadOnlyList<SpanRange> Circuit(TrackNet net, double from = 115, double to = 125) =>
        CircuitSpans.Derive(WholeLine(net), new IslandSpan(from, to, IslandBasis.Entered), false, null, net, out _).Ranges;

    static void IslandSpanThatMissesThePadOrTheRoadWarns() {
        var net = new TrackNet();
        var route = WholeLine(net);
        // Route coordinate 120 is S2 at 50 m from end A.
        RoutePad Pad(double along, double width, double away = 10) => new RoutePad(route.At(along), width, away);
        var cases = new (string Name, RoutePad[] Pads, RoadCrossing[] Roads, double From, double To, string Warning)[] {
            ("covers the pad and the road", new[] { Pad(120, 7) }, new[] { new RoadCrossing(120, 7.3, 10) }, 115, 125, null),
            ("no pad and no road on the route", new[] { new RoutePad(At("T1", 50), 7, 1) }, new[] { new RoadCrossing(400, 7, 1) }, 115, 125, null),
            ("a pad wider than the island span", new[] { Pad(120, 12) }, null, 115, 125, "pad 114-126"),
            ("beside the road", null, new[] { new RoadCrossing(140, 7, 10) }, 115, 125, "road 136.5-143.5"),
            ("beside both, as at Andrews", new[] { Pad(110, 7) }, new[] { new RoadCrossing(110, 6.8, 10) }, 115, 125, "pad 106.5-113.5 road 106.6-113.4"),
            ("the pad nearest the controller counts", new[] { Pad(120, 7, 30), Pad(200, 7, 4) }, null, 115, 125, "pad 196.5-203.5"),
            ("the road nearest the controller counts", null, new[] { new RoadCrossing(200, 7, 30), new RoadCrossing(120, 7, 4) }, 115, 125, null),
            ("short of the pad by less than rounding", new[] { Pad(120, 10.1) }, null, 115, 125, null),
        };
        foreach (var c in cases) {
            var warnings = CircuitWarnings.Check(route, Circuit(net, c.From, c.To), c.Pads, c.Roads, null);
            if (c.Warning == null) { Assert(warnings.Count == 0, c.Name + " gives no warning: " + String.Join(" | ", warnings)); continue; }
            Assert(warnings.Count == 1 && warnings[0].Kind == CircuitWarningKind.IslandMisses && Missed(warnings[0]) == c.Warning, c.Name + " names what the island span misses: " + (warnings.Count == 1 ? Missed(warnings[0]) : String.Join(" | ", warnings)));
        }
    }

    static string Missed(CircuitWarning warning) {
        string Stretch(string what, (double From, double To)? at) => at == null ? null : what + " " + Math.Round(at.Value.From, 1).ToString(CultureInfo.InvariantCulture) + "-" + Math.Round(at.Value.To, 1).ToString(CultureInfo.InvariantCulture);
        return String.Join(" ", new[] { Stretch("pad", warning.MissedPad), Stretch("road", warning.MissedRoad) }.Where(part => part != null));
    }

    static void SpanLengthIsMeasuredAlongTheRouteSearch() {
        var cases = new (string Name, SpanRange Span, double? Length)[] {
            ("inside one segment, both ends from end A", Span(At("S2", 45), At("S2", 55)), 10),
            ("inside one segment, measured from both ends", Span(At("S2", 0.117), At("S2", 50.8, "b")), 49.083),
            ("over two segments", Span(At("S2", 90), At("S3", 50)), 20),
            ("from the island end back to the start of the route", Span(At("S2", 55, "b"), At("S1", 10, "b")), 115),
            ("through a switch onto the branch", Span(At("S2", 80), At("S5", 30, "b")), 140),
            ("no route between the ends", Span(At("S2", 20), At("T1", 30)), null),
        };
        foreach (var c in cases) {
            var length = CircuitSpans.Length(c.Span, new TrackNet());
            Assert(c.Length == null ? length == null : length != null && Math.Abs(length.Value - c.Length.Value) < 1e-9, c.Name + ": " + length);
        }
    }

    static void ShortApproachSpanWarnsWithItsShortfallAtLineSpeed() {
        // Approach A runs 115 m from the island span to the start of the route over S1 and S2; approach B runs 205 m over S2, S3 and S4.
        // Each expected warning: approach role key, its length, its shortfall and the line speed used, rounded to 0.1 m.
        var cases = new (string Name, Dictionary<string, int> Limits, double? Time, string[] Warnings)[] {
            ("both long enough at 45 mph", null, 5, new string[0]),
            ("approach A short at 45 mph where no track sets a limit", null, 6, new[] { "approachA 115 5.7 45" }),
            ("both short", null, 25, new[] { "approachA 115 387.9 45", "approachB 205 297.9 45" }),
            ("the lowest track speed limit along it", new Dictionary<string, int> { ["S1"] = 15, ["S2"] = 30 }, 20, new[] { "approachA 115 19.1 15", "approachB 205 63.2 30" }),
            ("a limit off the approach span doesn't count", new Dictionary<string, int> { ["S5"] = 5, ["T1"] = 5 }, 6, new[] { "approachA 115 5.7 45" }),
            // Approach B runs over S2 and S3 at 60 mph and S4 without a limit, which counts as 45 mph: 181 m needed, so no warning.
            ("a track without a limit counts as 45 mph beside a faster one", new Dictionary<string, int> { ["S1"] = 60, ["S2"] = 60, ["S3"] = 60 }, 9, new[] { "approachA 115 126.4 60" }),
            ("no lights warning time to go by", null, null, new string[0]),
        };
        foreach (var c in cases) {
            var net = new TrackNet(c.Limits);
            var warnings = CircuitWarnings.Check(WholeLine(net), Circuit(net), null, null, c.Time).Select(Short).ToArray();
            Assert(warnings.SequenceEqual(c.Warnings), c.Name + ": " + String.Join(" | ", warnings));
        }
        // The map's own circuit keeps its stored spans: approach B starts 1.5 m beyond the island span and is measured as stored.
        var draft = new CircuitDraft(); draft.Open(CircuitCoverage.Native(new[] { "Pa", "Pi", "Pb" }, Existing), new TrackNet());
        var stored = CircuitWarnings.Check(draft.Route, draft.Value(false, new TrackNet(), out _).Ranges, null, null, 11).Select(Short).ToArray();
        Assert(stored.SequenceEqual(new[] { "approachA 114.8 106.5 45", "approachB 203.5 17.8 45" }), "An existing circuit that falls short warns on its stored spans: " + String.Join(" | ", stored));
    }
    static string Short(CircuitWarning warning) => warning.Kind != CircuitWarningKind.ApproachShort ? warning.Kind.ToString()
        : String.Join(" ", warning.Role, Number(warning.Length), Number(warning.Shortfall), warning.LineSpeed);
    static string Number(double value) => Math.Round(value, 1).ToString(CultureInfo.InvariantCulture);
}
