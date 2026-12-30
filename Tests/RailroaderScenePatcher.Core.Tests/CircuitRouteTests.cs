// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using static CoverageKit;

sealed class TrackNet : ICircuitTrack
{
    readonly RouteSegment[] segments;

    public TrackNet(IReadOnlyDictionary<string, int>? speedLimits = null)
    {
        int Limit(string id) => speedLimits != null && speedLimits.TryGetValue(id, out var limit) ? limit : 0;
        segments = new[]
        {
            new RouteSegment("S1", 80, "N1", "N0", Limit("S1")),
            new RouteSegment("S2", 100, "N1", "N2", Limit("S2")),
            new RouteSegment("S3", 60, "N3", "N2", Limit("S3")),
            new RouteSegment("S4", 120, "N3", "N4", Limit("S4")),
            new RouteSegment("S5", 90, "N3", "N5", Limit("S5")),
            new RouteSegment("S6", 300, "N1", "N2", Limit("S6")),
            new RouteSegment("S7", 70, "N5", "N6", Limit("S7")),
            new RouteSegment("T1", 200, "M0", "M1", Limit("T1")),
        };
    }

    readonly Dictionary<string, string> stems = new Dictionary<string, string>
    {
        ["N1"] = "S1",
        ["N2"] = "S3",
        ["N3"] = "S3",
    };

    RouteSegment? Segment(string id) => segments.FirstOrDefault(s => s.Segment == id);

    public string? SwitchStem(string? node) => node != null && stems.TryGetValue(node, out var stem) ? stem : null;

    static double FromA(TrackLocation at, RouteSegment s) => at.End == "a" ? at.Distance : s.Length - at.Distance;

    static string? Other(RouteSegment s, string? node) => s.NodeA == node ? s.NodeB : s.NodeA;

    public IReadOnlyList<RouteSegment> Route(TrackLocation from, TrackLocation to)
    {
        RouteSegment? first = Segment(from.Segment),
            last = Segment(to.Segment);
        if (first == null || last == null)
            return Array.Empty<RouteSegment>();
        if (first == last)
            return new[] { first };
        return Shortest(first, last, from, to, throughStemOnly: true)
            ?? Shortest(first, last, from, to, throughStemOnly: false)
            ?? (IReadOnlyList<RouteSegment>)Array.Empty<RouteSegment>();
    }

    List<RouteSegment>? Shortest(
        RouteSegment first,
        RouteSegment last,
        TrackLocation from,
        TrackLocation to,
        bool throughStemOnly
    )
    {
        List<RouteSegment>? best = null;
        var shortest = Double.PositiveInfinity;
        void Walk(List<RouteSegment> path, string? node, double length)
        {
            var here = path[path.Count - 1];
            foreach (
                var next in segments.Where(s => s != here && (s.NodeA == node || s.NodeB == node) && !path.Contains(s))
            )
            {
                var stem = SwitchStem(node);
                var branchToBranch = stem != null && stem != here.Segment && stem != next.Segment;
                if (throughStemOnly && branchToBranch)
                    continue;
                if (next == last)
                {
                    var total = length + (next.NodeA == node ? FromA(to, next) : next.Length - FromA(to, next));
                    if (total < shortest)
                    {
                        shortest = total;
                        best = path.Concat(new[] { next }).ToList();
                    }
                    continue;
                }
                path.Add(next);
                Walk(path, Other(next, node), length + next.Length);
                path.RemoveAt(path.Count - 1);
            }
        }
        Walk(new List<RouteSegment> { first }, first.NodeA, FromA(from, first));
        Walk(new List<RouteSegment> { first }, first.NodeB, first.Length - FromA(from, first));
        return best;
    }

    public string Walked(SpanRange span)
    {
        var route = Route(span.From, span.To);
        if (route.Count == 1)
            return route[0].Segment;
        var walked = new List<string> { span.From.Segment };
        var node = span.From.End == "a" ? route[0].NodeB : route[0].NodeA;
        for (var k = 1; k < route.Count && (route[k].NodeA == node || route[k].NodeB == node); k++)
        {
            walked.Add(route[k].Segment);
            node = Other(route[k], node);
        }
        return String.Join(",", walked);
    }
}

sealed class LooseSegments : ICircuitTrack
{
    readonly Dictionary<string, double> lengths;

    public LooseSegments(Dictionary<string, double> lengths)
    {
        this.lengths = lengths;
    }

    public string? SwitchStem(string? node) => null;

    public IReadOnlyList<RouteSegment> Route(TrackLocation from, TrackLocation to) =>
        from.Segment == to.Segment && lengths.TryGetValue(from.Segment, out var length)
            ? new[] { new RouteSegment(from.Segment, length, from.Segment + "-a", from.Segment + "-b") }
            : Array.Empty<RouteSegment>();
}

static class CircuitRouteTests
{
    public static void Run()
    {
        RouteBetweenTwoEndsIsTheGamesRouteOrNamesItsFault();
        IslandSpanIsProposedAtThePadElseTheRoad();
        RoadsCrossTheRouteWithTheirFootprint();
        ApproachSpansStartAtTheIslandSpanAndEndAtTheFarEndsOfTheRoute();
        DerivationNamesWhatTheRouteSearchDoesNotFollow();
        ExistingCircuitOpensWithItsRouteAndChangesNothingUntilEdited();
        AddDetectionStartsEmptyAndBuildsFromTwoPickedEnds();
        IslandSpanThatMissesThePadOrTheRoadWarns();
        ShortApproachSpanWarnsWithItsShortfallAtLineSpeed();
        ANewEndKeepsWhatWasTypedForTheIslandSpan();
        ChecksThatCouldNotBeMadeAreNamed();
        ApplySavesOnlyTheCircuitThatIsPreviewed();
        Console.WriteLine("PASS: a circuit is built from the circuit route between two picked ends");
    }

    static TrackLocation At(string segment, double distance, string end = "a") =>
        new TrackLocation(segment, end, distance);

    static SpanRange Span(TrackLocation from, TrackLocation to) => new SpanRange(from, to);

    static string Text(SpanRange r) =>
        r.From.Segment
        + " "
        + r.From.End
        + " "
        + N(r.From.Distance)
        + " / "
        + r.To.Segment
        + " "
        + r.To.End
        + " "
        + N(r.To.Distance);

    static readonly TrackLocation LineStart = At("S1", 70),
        LineEnd = At("S4", 100);

    static CircuitDraft Picked(TrackLocation start, TrackLocation end, ICircuitTrack routes, IslandSpan? island = null)
    {
        var draft = new CircuitDraft();
        draft.Open(null, routes);
        draft.Pick(true, start, routes, null);
        draft.Pick(false, end, routes, _ => new ProposedIsland(island));
        return draft;
    }

    static CircuitRoute? WholeLine(TrackNet net) => Picked(LineStart, LineEnd, net).Route;

    static void RouteBetweenTwoEndsIsTheGamesRouteOrNamesItsFault()
    {
        var cases = new (
            string Name,
            TrackLocation Start,
            TrackLocation End,
            string? Segments,
            double Length,
            CircuitFaultKind? Fault
        )[]
        {
            ("along the main line", LineStart, LineEnd, "S1,S2,S3,S4", 330, null),
            ("picked from the other end", LineEnd, LineStart, "S4,S3,S2,S1", 330, null),
            ("both ends on one segment", At("S2", 20), At("S2", 90), "S2", 70, null),
            ("both ends on one segment, measured from either end", At("S2", 10, "b"), At("S2", 20), "S2", 70, null),
            ("through a switch from its stem onto the branch", At("S3", 30), At("S5", 40), "S3,S5", 70, null),
            (
                "from the track beyond a branch back through the switch",
                At("S7", 40),
                At("S2", 50),
                "S7,S5,S3,S2",
                240,
                null
            ),
            ("past a siding the search takes the shorter track", LineStart, At("S3", 30), "S1,S2,S3", 200, null),
            ("an end on the siding goes over the siding", LineStart, At("S6", 100), "S1,S6", 170, null),
            ("the two branches of one switch", At("S4", 100), At("S5", 40), null, 0, CircuitFaultKind.TurnsBack),
            (
                "one branch and the track beyond the other",
                At("S4", 100),
                At("S7", 40),
                null,
                0,
                CircuitFaultKind.TurnsBack
            ),
            (
                "the main line and its siding between the same switches",
                At("S2", 20),
                At("S6", 100),
                null,
                0,
                CircuitFaultKind.TurnsBack
            ),
            ("the second track of the crossing", At("S2", 20), At("T1", 30), null, 0, CircuitFaultKind.NoRoute),
            ("an end on a segment that is gone", At("S2", 20), At("Sgone", 5), null, 0, CircuitFaultKind.NoRoute),
            ("the same point twice", At("S2", 20), At("S2", 20), null, 0, CircuitFaultKind.SamePoint),
            (
                "the same point named from the other end",
                At("S2", 20),
                At("S2", 80, "b"),
                null,
                0,
                CircuitFaultKind.SamePoint
            ),
        };
        foreach (var c in cases)
        {
            var draft = Picked(c.Start, c.End, new TrackNet());
            var route = draft.Route;
            var fault = draft.RouteFault;
            if (c.Fault != null)
            {
                Assert(
                    route == null && fault != null && fault.Kind == c.Fault,
                    c.Name + " is the fault " + c.Fault + ": " + fault?.Kind
                );
                continue;
            }
            Assert(
                route != null
                    && fault == null
                    && String.Join(",", route.Segments) == c.Segments
                    && Math.Abs(route.Length - c.Length) < 1e-9,
                c.Name
                    + ": "
                    + (
                        fault?.Kind.ToString()
                        ?? String.Join(",", NotNull(route).Segments) + " " + NotNull(route).Length
                    )
            );
        }
        var main = NotNull(WholeLine(new TrackNet()));
        Assert(
            Text(Span(main.At(0), main.At(330, towardStart: true))) == "S1 a 70 / S4 a 100"
                && main.Coordinate(At("S2", 45)) == 115
                && main.Coordinate(At("S3", 15, "b")) == 185
                && main.Coordinate(At("S1", 75)) == null
                && main.Coordinate(At("S5", 10)) == null,
            "Route coordinates count from the start; track outside the two ends is off the route"
        );
        Assert(
            Text(Span(main.At(70, towardStart: true), main.At(70))) == "S1 a 0 / S2 a 0",
            "Where two segments meet, either side can be named"
        );
    }

    static void IslandSpanIsProposedAtThePadElseTheRoad()
    {
        var route = WholeLine(new TrackNet());
        var onRoute = new RoutePad(At("S2", 50), 7, 30);
        var nearer = new RoutePad(At("S3", 20), 9, 4);
        var offRoute = new RoutePad(At("T1", 50), 7, 1);
        var road = new RoadCrossing(200, 7.5, 12);
        var nearerRoad = new RoadCrossing(90, 6.7, 3);
        var beyond = new RoadCrossing(400, 6.7, 1);
        var cases = new (
            string Name,
            RoutePad[]? Pads,
            RoadCrossing[]? Roads,
            IslandBasis? Basis,
            double Center,
            double Length
        )[]
        {
            ("the crossing pad on the route", new[] { onRoute, offRoute }, new[] { road }, IslandBasis.Pad, 120, 10),
            (
                "of two pads on the route, the one nearest the controller",
                new[] { onRoute, nearer },
                null,
                IslandBasis.Pad,
                210,
                12
            ),
            ("no pad on the route: the road", new[] { offRoute }, new[] { road, beyond }, IslandBasis.Road, 200, 11.5),
            (
                "of two roads, the one nearest the controller",
                null,
                new[] { road, nearerRoad },
                IslandBasis.Road,
                90,
                10.7
            ),
            ("nothing to go by", null, null, null, 0, 0),
            (
                "a pad at the end of the route leaves room for the approach span",
                new[] { new RoutePad(At("S1", 68), 7, 1) },
                null,
                IslandBasis.Pad,
                6,
                10
            ),
        };
        foreach (var c in cases)
        {
            var island = IslandProposal.Propose(route, c.Pads, c.Roads);
            if (c.Basis == null)
            {
                Assert(island == null, c.Name);
                continue;
            }
            Assert(
                island != null
                    && island.Basis == c.Basis
                    && Math.Abs(island.Center - c.Center) < 1e-9
                    && Math.Abs(island.Length - c.Length) < 1e-9,
                c.Name + ": " + (island == null ? "none" : island.Basis + " " + island.Center + " " + island.Length)
            );
        }
        var tight = Picked(At("S2", 20), At("S2", 26), new TrackNet()).Route;
        var fitted = IslandProposal.Fit(NotNull(tight), 3, 11, IslandBasis.Click);
        Assert(
            fitted?.From == 1 && fitted.To == 5,
            "On a short route the island span shrinks to leave both approach spans their room"
        );
        Assert(
            IslandProposal.Fit(
                NotNull(Picked(At("S2", 20), At("S2", 22.5), new TrackNet()).Route),
                1,
                11,
                IslandBasis.Click
            ) == null,
            "A route too short for an island span and two approach spans gets no proposal"
        );
    }

    static void RoadsCrossTheRouteWithTheirFootprint()
    {
        var line = new[] { new RoutePoint(0, 100, 0), new RoutePoint(50, 150, 0), new RoutePoint(120, 220, 0) };
        IReadOnlyList<RoadPoint> Road(double x0, double z0, double x1, double z1, double w0, double w1) =>
            new[] { new RoadPoint(x0, z0, w0), new RoadPoint(x1, z1, w1) };
        var cases = new (string Name, IReadOnlyList<RoadPoint> Road, double? Along, double Footprint)[]
        {
            ("square across the route", Road(130, -20, 130, 20, 6.7, 6.7), 30, 6.7),
            (
                "at 30 degrees covers twice its width",
                Road(180 - 20 * Math.Sqrt(3), -20, 180 + 20 * Math.Sqrt(3), 20, 7, 7),
                80,
                14
            ),
            ("width between two road points", Road(160, -10, 160, 30, 6, 10), 60, 7),
            ("nearly along the track is capped", Road(100, -1, 220, 1, 8, 8), 60, 8 / 0.17),
            ("ends before the track", Road(130, 5, 130, 20, 6.7, 6.7), null, 0),
            ("beside the route", Road(90, -20, 90, 20, 6.7, 6.7), null, 0),
            ("parallel to the route", Road(100, 5, 220, 5, 6.7, 6.7), null, 0),
        };
        foreach (var c in cases)
        {
            var found = IslandProposal.Roads(line, new[] { c.Road }, 130, 4);
            if (c.Along == null)
            {
                Assert(found.Count == 0, "A road " + c.Name + " does not cross");
                continue;
            }
            Assert(
                found.Count == 1
                    && Math.Abs(found[0].Along - c.Along.Value) < 1e-6
                    && Math.Abs(found[0].Footprint - c.Footprint) < 1e-6,
                "A road " + c.Name + ": " + (found.Count == 0 ? "none" : found[0].Along + " " + found[0].Footprint)
            );
        }
        var away = IslandProposal.Roads(line, new[] { Road(130, -20, 130, 20, 6.7, 6.7) }, 130, 4).Single().Away;
        Assert(Math.Abs(away - 4) < 1e-9, "The distance from the crossing controller picks between roads: " + away);
    }

    static void ApproachSpansStartAtTheIslandSpanAndEndAtTheFarEndsOfTheRoute()
    {
        var cases = new (
            string Name,
            TrackLocation Start,
            TrackLocation End,
            double From,
            double To,
            string A,
            string Island,
            string B
        )[]
        {
            (
                "island inside one segment",
                LineStart,
                LineEnd,
                115,
                125,
                "S2 b 55 / S1 b 10",
                "S2 a 45 / S2 b 45",
                "S2 a 55 / S4 b 20"
            ),
            (
                "the same ends picked the other way round swap approach A and approach B",
                LineEnd,
                LineStart,
                205,
                215,
                "S2 a 55 / S4 b 20",
                "S2 b 45 / S2 a 45",
                "S2 b 55 / S1 b 10"
            ),
            (
                "island from the start of a segment",
                LineStart,
                LineEnd,
                70,
                82,
                "S1 a 0 / S1 b 10",
                "S2 a 0 / S2 b 88",
                "S2 a 12 / S4 b 20"
            ),
            (
                "island over two segments",
                LineStart,
                LineEnd,
                160,
                180,
                "S2 b 10 / S1 b 10",
                "S2 a 90 / S3 a 50",
                "S3 b 10 / S4 b 20"
            ),
            (
                "the whole circuit on one segment",
                At("S2", 5),
                At("S2", 95),
                40,
                50,
                "S2 b 55 / S2 a 5",
                "S2 a 45 / S2 b 45",
                "S2 a 55 / S2 b 5"
            ),
            (
                "approach through a switch onto the branch",
                At("S2", 50),
                At("S5", 60),
                20,
                30,
                "S2 b 30 / S2 a 50",
                "S2 a 70 / S2 b 20",
                "S2 a 80 / S5 b 30"
            ),
        };
        foreach (var c in cases)
        {
            var net = new TrackNet();
            var draft = Picked(c.Start, c.End, net, new IslandSpan(c.From, c.To, IslandBasis.Entered));
            var route = draft.Route;
            foreach (var addition in new[] { false, true })
            {
                var value = draft.Coverage(addition, net, out var fault);
                Assert(
                    value != null && fault == null && value.Kind == (addition ? CircuitKind.Added : CircuitKind.Tracks),
                    c.Name + " derives: " + (draft.RouteFault ?? fault)?.Kind
                );
                var spans = NotNull(value).TrackRanges().Select(Text).ToArray();
                Assert(spans.SequenceEqual(new[] { c.A, c.Island, c.B }), c.Name + ": " + String.Join("; ", spans));
                if (route is null)
                    throw new MissingValueException();
                foreach (var role in new[] { 0, 2 })
                {
                    var span = NotNull(value).TrackRanges()[role];
                    Assert(
                        route.Coordinate(span.From) == (role == 0 ? c.From : c.To),
                        c.Name + ": " + CircuitCoverage.Roles[role] + " starts at the island span"
                    );
                    Assert(
                        Math.Abs(NotNull(route.Coordinate(span.To)) - (role == 0 ? 0 : route.Length)) < 1e-9,
                        c.Name + ": " + CircuitCoverage.Roles[role] + " ends at the far end of the route"
                    );
                    Assert(
                        net.Walked(span) == String.Join(",", net.Route(span.From, span.To).Select(s => s.Segment)),
                        c.Name
                            + ": the game's walk from lower covers the whole "
                            + CircuitCoverage.Roles[role]
                            + ": "
                            + net.Walked(span)
                    );
                }
            }
        }
    }

    static void DerivationNamesWhatTheRouteSearchDoesNotFollow()
    {
        var net = new TrackNet();
        var siding = new[]
        {
            Span(At("S6", 20), At("S1", 10, "b")),
            Span(At("S6", 20), At("S6", 30)),
            Span(At("S6", 30), At("S3", 30)),
        };
        var opened = new CircuitDraft();
        opened.Open(CircuitCoverage.Tracks(siding[0], siding[1], siding[2]), net);
        var route = opened.Route;
        Assert(
            route != null && String.Join(",", route.Segments) == "S1,S6,S3" && route.Length == 400,
            "The circuit over the siding lies along one route"
        );
        opened.IslandFields[0] = "35";
        opened.IslandFields[1] = "10";
        Assert(
            opened.Coverage(false, net, out var fault) == null && fault?.Kind == CircuitFaultKind.SearchDetour,
            "The shorter track is named: " + fault?.Kind
        );
        var cases = new (string Name, double From, double To)[]
        {
            ("island before the route starts", 0, 10),
            ("island past the end of the route", 325, 330),
            ("no number", Double.NaN, 5),
        };
        foreach (var (from, to) in new[] { (100.0, 100.0), (120, 110), (0, -5) })
            Assert(
                Picked(LineStart, LineEnd, net, new IslandSpan(from, to, IslandBasis.Entered))
                    .Coverage(false, net, out fault) == null
                    && fault?.Kind == CircuitFaultKind.IslandNoLength,
                "An island span from " + from + " to " + to + " needs a length: " + fault?.Kind
            );
        var tight = Picked(At("S2", 20), At("S2", 22.5), net);
        Assert(
            tight.Coverage(false, net, out fault) == null
                && fault?.Kind == CircuitFaultKind.RouteTooShort
                && tight.Place(At("S2", 21))?.Kind == CircuitFaultKind.RouteTooShort,
            "A route too short for an island span is named, also after a click on it: " + fault?.Kind
        );
        foreach (var c in cases)
            Assert(
                Picked(LineStart, LineEnd, net, new IslandSpan(c.From, c.To, IslandBasis.Entered))
                    .Coverage(false, net, out fault) == null
                    && fault?.Kind == CircuitFaultKind.IslandOffRoute,
                c.Name + ": " + fault?.Kind
            );
        var cut = new LooseSegments(
            new Dictionary<string, double>
            {
                ["S1"] = 80,
                ["S2"] = 100,
                ["S3"] = 60,
                ["S4"] = 120,
            }
        );
        Assert(
            Picked(LineStart, LineEnd, net, new IslandSpan(115, 125, IslandBasis.Entered))
                .Coverage(false, cut, out fault) == null
                && fault?.Kind == CircuitFaultKind.NoSearchRoute,
            "A route the search cannot find: " + fault?.Kind
        );
    }

    static readonly SpanRange[] Existing =
    {
        Span(At("S2", 55.2, "b"), At("S1", 10, "b")),
        Span(At("S2", 45), At("S2", 45, "b")),
        Span(At("S2", 56.5), At("S4", 20, "b")),
    };
    static readonly string[] NativeSpanIds = { "Pa", "Pi", "Pb" };
    static readonly string[] ResizedIslandSpans = { "S2 b 57 / S1 b 10", "S2 a 43 / S2 b 43", "S2 a 57 / S4 b 20" };
    static readonly string[] MovedIslandSpans = { "S2 b 45 / S1 b 10", "S2 a 55 / S2 b 35", "S2 a 65 / S4 b 20" };
    static readonly string[] NewEndSpans = { "S2 b 55 / S1 b 10", "S2 a 45 / S2 b 45", "S2 a 55 / S5 b 30" };
    static readonly string[] NewStartSpans = { "S2 b 55 / S2 a 10", "S2 a 45 / S2 b 45", "S2 a 55 / S5 b 30" };
    static readonly string[] WholeLineSpans = { "S2 b 55 / S1 b 10", "S2 a 45 / S2 b 45", "S2 a 55 / S4 b 20" };
    static readonly string[] ClickedIslandSpans =
    {
        "S2 b 55.5 / S1 b 10",
        "S2 a 44.5 / S2 b 44.5",
        "S2 a 55.5 / S4 b 20",
    };
    static readonly string[] StoredShortApproaches = { "approachA 114.8 106.5 45", "approachB 203.5 17.8 45" };

    static void ExistingCircuitOpensWithItsRouteAndChangesNothingUntilEdited()
    {
        var net = new TrackNet();
        var kinds = new (string Name, CircuitCoverage Value, bool Addition)[]
        {
            ("the map's own circuit", CircuitCoverage.Native(NativeSpanIds, Existing), false),
            ("a circuit with selected tracks", CircuitCoverage.Tracks(Existing[0], Existing[1], Existing[2]), false),
            ("a detection addition", CircuitCoverage.Added(Existing[0], Existing[1], Existing[2]), true),
        };
        foreach (var kind in kinds)
        {
            var draft = new CircuitDraft();
            draft.Open(kind.Value, net);
            Assert(
                draft.Route != null
                    && String.Join(",", draft.Route.Segments) == "S1,S2,S3,S4"
                    && draft.Route.Length == 330
                    && draft.Island?.From == 115
                    && draft.Island.To == 125
                    && draft.Island.Basis == IslandBasis.Current
                    && draft.IslandFields.SequenceEqual(new[] { "120", "10" }),
                kind.Name + " opens with its current circuit route and island span"
            );
            var value = draft.Coverage(kind.Addition, net, out var problem);
            Assert(
                !draft.Changed
                    && problem == null
                    && value?.Kind == (kind.Addition ? CircuitKind.Added : CircuitKind.Tracks)
                    && value.TrackRanges().Select(Text).SequenceEqual(Existing.Select(Text)),
                kind.Name + " keeps its spans as stored, gap and overlap at the island span included: " + problem?.Kind
            );
            draft.IslandFields[1] = "14";
            var resized = draft.Coverage(kind.Addition, net, out problem);
            Assert(
                draft.Changed
                    && problem == null
                    && NotNull(resized).TrackRanges().Select(Text).SequenceEqual(ResizedIslandSpans),
                kind.Name
                    + ": a resized island span moves both approach spans: "
                    + (problem?.Kind.ToString() ?? String.Join("; ", NotNull(resized).TrackRanges().Select(Text)))
            );
            draft.IslandFields[0] = "130";
            draft.IslandFields[1] = "10";
            var moved = draft.Coverage(kind.Addition, net, out problem);
            Assert(
                problem == null && NotNull(moved).TrackRanges().Select(Text).SequenceEqual(MovedIslandSpans),
                kind.Name + ": a moved island span moves both approach spans: " + problem?.Kind
            );
            draft.IslandFields[0] = "120";
            Assert(
                !draft.Changed
                    && Text(NotNull(draft.Coverage(kind.Addition, net, out _)).TrackRanges()[0]) == Text(Existing[0]),
                kind.Name + ": the island span back where it was is no change"
            );
            draft.IslandFields[0] = "here";
            Assert(
                draft.Coverage(kind.Addition, net, out problem) == null
                    && problem?.Kind == CircuitFaultKind.IslandNotNumbers,
                kind.Name + ": a center that is no number is named: " + problem?.Kind
            );
        }
        var relaid = new CircuitDraft();
        relaid.Open(kinds[1].Value, net);
        Assert(
            Text(Span(NotNull(relaid.Start), NotNull(relaid.End))) == "S1 b 10 / S4 b 20",
            "An opened circuit starts with the far ends of its approach " + "spans as start and end"
        );
        relaid.Pick(false, At("S5", 60), net, _ =>
            throw new InvalidOperationException("the island span stays where it was")
        );
        var rerouted = relaid.Coverage(false, net, out var reroutedProblem);
        Assert(
            relaid.Changed
                && reroutedProblem == null
                && String.Join(",", NotNull(relaid.Route).Segments) == "S1,S2,S3,S5"
                && NotNull(rerouted).TrackRanges().Select(Text).SequenceEqual(NewEndSpans),
            "A new end keeps the start and an island span that lies on the new route, and rebuilds both approach spans: "
                + reroutedProblem?.Kind
        );
        relaid.Pick(true, At("S2", 10), net, _ =>
            throw new InvalidOperationException("the island span stays where it was")
        );
        rerouted = relaid.Coverage(false, net, out reroutedProblem);
        Assert(
            reroutedProblem == null && NotNull(rerouted).TrackRanges().Select(Text).SequenceEqual(NewStartSpans),
            "A new start keeps the end: " + reroutedProblem?.Kind
        );
        relaid.Pick(true, At("T1", 30), net, _ => throw new InvalidOperationException("no proposal without a route"));
        Assert(
            relaid.Route == null
                && NotNull(relaid.RouteFault).Kind == CircuitFaultKind.NoRoute
                && relaid.Coverage(false, net, out reroutedProblem) == null
                && reroutedProblem?.Kind == CircuitFaultKind.NoRoute,
            "A start with no route to the end blocks Preview with what to do: " + reroutedProblem?.Kind
        );
        relaid.Pick(true, At("S2", 10), net, _ =>
            throw new InvalidOperationException("the island span comes back where it was")
        );
        Assert(
            NotNull(relaid.Coverage(false, net, out _)).TrackRanges().Select(Text).SequenceEqual(NewStartSpans),
            "A start picked again after the fault restores the route and the island span"
        );
        var untouched = new CircuitDraft();
        untouched.Open(kinds[1].Value, net);
        untouched.Pick(true, null, net, null);
        Assert(
            !untouched.Changed
                && Text(NotNull(untouched.Coverage(false, net, out _)).TrackRanges()[2]) == Text(Existing[2]),
            "A pick without a track location changes nothing"
        );

        var turning = new[]
        {
            Span(At("S4", 20), At("S4", 100)),
            Span(At("S4", 20), At("S4", 10)),
            Span(At("S4", 10), At("S5", 40)),
        };
        var turned = new CircuitDraft();
        turned.Open(CircuitCoverage.Tracks(turning[0], turning[1], turning[2]), net);
        var turnedValue = turned.Coverage(false, net, out var turnedProblem);
        Assert(
            turned.Route == null
                && turned.RouteFault?.Kind == CircuitFaultKind.TurnsBack
                && !turned.Changed
                && turnedProblem == null
                && NotNull(turnedValue).TrackRanges().Select(Text).SequenceEqual(turning.Select(Text)),
            "A circuit whose stored span turns back at a switch opens unchanged and names the switch: "
                + turned.RouteFault?.Kind
        );

        var folded = new[] { Existing[0], Existing[1], Span(At("S2", 40, "b"), At("S1", 30, "b")) };
        var odd = new CircuitDraft();
        odd.Open(CircuitCoverage.Tracks(folded[0], folded[1], folded[2]), net);
        Assert(
            odd.Route == null
                && odd.RouteFault?.Kind == CircuitFaultKind.NotAlongOneRoute
                && !odd.Changed
                && NotNull(odd.Coverage(false, net, out var oddProblem))
                    .TrackRanges()
                    .Select(Text)
                    .SequenceEqual(folded.Select(Text))
                && oddProblem == null,
            "A circuit whose spans don't lie along one route opens unchanged and asks for a route"
        );
        foreach (
            var (routes1, kind) in new (ICircuitTrack?, CircuitFaultKind)[]
            {
                (null, CircuitFaultKind.TrackUnavailable),
                (new LooseSegments(new Dictionary<string, double> { ["S2"] = 100 }), CircuitFaultKind.NoSearchRoute),
            }
        )
        {
            var unread = new CircuitDraft();
            unread.Open(CircuitCoverage.Tracks(Existing[0], Existing[1], Existing[2]), routes1);
            Assert(
                unread.Route == null && unread.RouteFault?.Kind == kind && !unread.Changed,
                "Stored spans without a route to look up are not called spans off one route: " + unread.RouteFault?.Kind
            );
        }
        odd.Pick(true, LineStart, net, null);
        Assert(
            odd.Coverage(false, net, out oddProblem) == null && oddProblem?.Kind == CircuitFaultKind.PickEnd,
            "With its start picked it asks for the end: " + oddProblem?.Kind
        );
        odd.Pick(false, LineEnd, net, route => new ProposedIsland(
            IslandProposal.Fit(route, 120, 10, IslandBasis.Click)
        ));
        Assert(
            NotNull(odd.Coverage(false, net, out oddProblem)).TrackRanges().Select(Text).SequenceEqual(WholeLineSpans),
            "Two picked ends rebuild it: " + oddProblem?.Kind
        );

        var routes = new LooseSegments(
            new Dictionary<string, double>
            {
                ["Sother"] = 400,
                ["Sold"] = 600,
                ["Snew"] = 600,
            }
        );
        var (f, session, mapEditor, _) = Session();
        var native = new CircuitDraft();
        native.Open(session.Coverage(Crossing)[CircuitKey.Native("P6id")], routes);
        Assert(
            native.Route != null && native.Route.Length == 380 && native.Island?.From == 190 && native.Island.To == 200,
            "The fixture circuit opens with its route on one segment"
        );
        var same = native.Coverage(false, routes, out _);
        var preview = session.PreviewCoverage(Crossing, "P6id", same);
        Assert(
            preview.Error == null && preview.Unchanged,
            "An untouched circuit previews as unchanged, so Apply stays inactive"
        );
        var outcome = session.Cover(Crossing, "P6id", same);
        Assert(
            outcome.Applied
                && outcome.Unchanged
                && f.World.Mutations == 0
                && f.Native
                && mapEditor.UndoGroups.Count == 0
                && NotNull(session.ScenePatchFileText).Contains("\"modifications\": {}"),
            "Apply without change mutates nothing"
        );
        Assert(session.Cover(Crossing, "P6id", CircuitCoverage.Detached).Applied, "P6id detached");
        var detached = new CircuitDraft();
        detached.Open(session.Coverage(Crossing)[CircuitKey.Native("P6id")], routes);
        var reattach = detached.Coverage(false, routes, out _);
        Assert(
            detached.Route != null
                && !detached.Changed
                && reattach?.Kind == CircuitKind.Tracks
                && Text(reattach.TrackRanges()[1]) == "Sother a 190 / Sother a 200",
            "A detached circuit opens with the map's own spans"
        );
        var back = session.PreviewCoverage(Crossing, "P6id", reattach);
        Assert(
            back.Error == null
                && !back.Unchanged
                && session.Cover(Crossing, "P6id", reattach).Applied
                && f.World.Detects(f.Crossing, "Sother", 195),
            "Preview and Apply use the map's own spans as selected tracks"
        );
        Assert(
            session.Cover(Crossing, "P6id", null).Applied
                && f.Native
                && session.Coverage(Crossing)[CircuitKey.Native("P6id")]?.Kind == CircuitKind.Native,
            "Clear circuit restores native detection"
        );
        var fileOnly = new CircuitDraft();
        fileOnly.Open(CircuitCoverage.Detached, routes);
        Assert(
            fileOnly.Stored == null
                && fileOnly.Route == null
                && fileOnly.Coverage(false, routes, out var none) == null
                && none?.Kind == CircuitFaultKind.PickStart,
            "A detach without the map's spans starts empty"
        );
    }

    static void ApplySavesOnlyTheCircuitThatIsPreviewed()
    {
        const string history = "7";
        var routes = new LooseSegments(new Dictionary<string, double> { ["Sother"] = 400, ["Snew"] = 600 });
        var retained = CircuitKey.Native("P6id");
        void Open(CircuitForm form, PatchEditingSession session, CircuitKey circuit) =>
            form.Open(circuit, session.Coverage(Crossing)[circuit], routes);
        void Resize(CircuitForm form, PatchEditingSession session)
        {
            Open(form, session, retained);
            form.Draft.IslandFields[1] = "20";
        }
        void Add(CircuitForm form, string id)
        {
            form.Open(null, null, routes);
            form.AdditionId = id;
            form.Draft.Pick(true, At("Snew", 100), routes, null);
            form.Draft.Pick(false, At("Snew", 500), routes, null);
            form.Draft.Place(At("Snew", 300));
        }

        var applied = new (string Name, Action<CircuitForm, PatchEditingSession> Fill, string Detected)[]
        {
            ("a circuit with a new island span", Resize, "Sother b 195 / Sother a 185"),
            ("a new detection addition", (form, _) => Add(form, " siding "), "Snew a 294.5 / Snew b 294.5"),
            (
                "a detached circuit",
                (form, session) =>
                {
                    Open(form, session, retained);
                    form.Choose(CircuitIntent.Detach);
                },
                "Detached"
            ),
        };
        foreach (var c in applied)
        {
            var (f, session, mapEditor, _) = Session();
            var form = new CircuitForm();
            c.Fill(form, session);
            var preview = session.PreviewCircuit(Crossing, form, () => routes, history);
            var outcome = preview.Applies ? session.ApplyCircuit(preview, form, history) : null;
            var saved = session.Coverage(Crossing)[preview.Circuit];
            Assert(
                outcome?.Applied == true
                    && mapEditor.UndoGroups.Count == 1
                    && (saved?.Ranges is { } ranges ? Text(ranges[1]) : saved?.Kind.ToString()) == c.Detected,
                c.Name
                    + " is saved as previewed, as one Undo step: "
                    + preview.Fault?.Kind
                    + " "
                    + (saved?.Ranges is { } found ? Text(found[1]) : saved?.Kind.ToString())
            );
            mapEditor.Undo();
            Assert(f.Native, "Undo takes back " + c.Name);
        }

        var changes = new (string Name, Action<CircuitForm, PatchEditingSession> Change, string History)[]
        {
            ("an entered length", (form, _) => form.Draft.IslandFields[1] = "30", history),
            ("a picked end", (form, _) => form.Draft.Pick(false, At("Sother", 20), routes, null), history),
            ("a click for the island span", (form, _) => form.Draft.Place(At("Sother", 250)), history),
            ("Detach", (form, _) => form.Choose(CircuitIntent.Detach), history),
            ("Clear", (form, _) => form.Choose(CircuitIntent.Clear), history),
            ("another circuit", (form, session) => Open(form, session, CircuitKey.Native("Pipr")), history),
            ("the same circuit, opened again", Resize, history),
            ("an edit elsewhere", (_, _) => { }, "8"),
        };
        foreach (var c in changes)
        {
            var (f, session, mapEditor, _) = Session();
            var form = new CircuitForm();
            Resize(form, session);
            var preview = session.PreviewCircuit(Crossing, form, () => routes, history);
            c.Change(form, session);
            var refused = false;
            try
            {
                session.ApplyCircuit(preview, form, c.History);
            }
            catch (EditRefusalException)
            {
                refused = true;
            }
            Assert(
                preview.Applies && refused && f.Native && mapEditor.UndoGroups.Count == 0,
                "After " + c.Name + " the earlier preview isn't saved"
            );
        }

        var faults = new (string Name, Action<CircuitForm, PatchEditingSession> Fill, CircuitFaultKind Fault)[]
        {
            ("no ID", (form, _) => Add(form, " "), CircuitFaultKind.MissingAdditionId),
            (
                "the ID of an existing addition",
                (form, session) =>
                {
                    Assert(session.AddDetection(Crossing, "siding", Extra()).Applied, "The addition exists");
                    Add(form, "siding");
                },
                CircuitFaultKind.AdditionExists
            ),
            (
                "a length that is no number",
                (form, session) =>
                {
                    Resize(form, session);
                    form.Draft.IslandFields[1] = "wide";
                },
                CircuitFaultKind.IslandNotNumbers
            ),
            (
                "the detach of the last circuit",
                (form, session) =>
                {
                    Assert(session.Cover(Crossing, "Pipr", CircuitCoverage.Detached).Applied, "Pipr detached");
                    Open(form, session, retained);
                    form.Choose(CircuitIntent.Detach);
                },
                CircuitFaultKind.PreviewFailed
            ),
        };
        foreach (var c in faults)
        {
            var (_, session, _, _) = Session();
            var form = new CircuitForm();
            c.Fill(form, session);
            var preview = session.PreviewCircuit(Crossing, form, () => routes, history);
            Assert(
                !preview.Applies && preview.Fault?.Kind == c.Fault,
                c.Name + " can't be applied: " + preview.Fault?.Kind
            );
        }
    }

    static void AddDetectionStartsEmptyAndBuildsFromTwoPickedEnds()
    {
        var net = new TrackNet();
        var draft = new CircuitDraft();
        draft.Open(null, net);
        Assert(
            draft.Stored == null
                && draft.Start == null
                && draft.End == null
                && draft.Route == null
                && draft.Island == null
                && draft.RouteFault == null
                && !draft.Changed
                && draft.IslandFields.All(v => v == ""),
            "Add detection starts with no circuit route"
        );
        Assert(
            draft.Coverage(true, net, out var problem) == null && problem?.Kind == CircuitFaultKind.PickStart,
            "Preview asks for the start: " + problem?.Kind
        );
        Assert(draft.Place(At("S2", 50))?.Kind == CircuitFaultKind.PickStart, "The island span needs a route first");

        draft.Pick(false, LineEnd, net, _ => throw new InvalidOperationException("no proposal without a route"));
        Assert(
            draft.Changed
                && draft.Route == null
                && draft.RouteFault == null
                && draft.Coverage(true, net, out problem) == null
                && problem?.Kind == CircuitFaultKind.PickStart,
            "With only its end the circuit asks for the start: " + problem?.Kind
        );
        draft.Pick(true, At("T1", 30), net, _ => throw new InvalidOperationException("no proposal without a route"));
        Assert(
            draft.Route == null
                && NotNull(draft.RouteFault).Kind == CircuitFaultKind.NoRoute
                && draft.Coverage(true, net, out problem) == null
                && problem?.Kind == CircuitFaultKind.NoRoute,
            "Two ends with no route between them block Preview with what to do: " + problem?.Kind
        );

        CircuitRoute? proposedFor = null;
        draft.Pick(true, LineStart, net, route =>
        {
            proposedFor = route;
            return default;
        });
        Assert(
            draft.Route != null
                && ReferenceEquals(proposedFor, draft.Route)
                && draft.RouteFault == null
                && draft.Island == null
                && String.Join(",", draft.Route.Segments) == "S1,S2,S3,S4",
            "The second end gives the route and asks for an island span proposal"
        );
        Assert(
            draft.Coverage(true, net, out problem) == null && problem?.Kind == CircuitFaultKind.PlaceIsland,
            "Without pad or road the island span waits for a click: " + problem?.Kind
        );
        Assert(
            draft.Place(At("T1", 5))?.Kind == CircuitFaultKind.OffRoute && draft.Island == null,
            "A click off the route places nothing"
        );
        Assert(
            draft.Place(At("S2", 50)) == null
                && draft.Island?.Basis == IslandBasis.Click
                && draft.Island.Center == 120
                && draft.Island.Length == 11
                && draft.IslandFields.SequenceEqual(new[] { "120", "11" }),
            "A click places the island span"
        );
        var value = draft.Coverage(true, net, out problem);
        Assert(
            problem == null
                && value?.Kind == CircuitKind.Added
                && value.TrackRanges().Select(Text).SequenceEqual(ClickedIslandSpans),
            "Two ends and one island span give the whole circuit: "
                + (problem?.Kind.ToString() ?? String.Join("; ", NotNull(value).TrackRanges().Select(Text)))
        );
        draft.IslandFields[1] = "9";
        Assert(
            draft.Place(At("S3", 30)) == null && draft.Island?.Center == 200 && draft.Island.Length == 9,
            "A new click moves the island span and keeps the entered length"
        );
        draft.Pick(true, At("S2", 90), net, _ =>
            throw new InvalidOperationException("the island span stays where it was")
        );
        Assert(
            draft.Island?.Center == 40 && draft.Island.Length == 9,
            "A start picked closer in keeps the island span at its place on " + "the track"
        );
        draft.Pick(false, At("S2", 95), net, route => new ProposedIsland(
            IslandProposal.Fit(route, 2, 3, IslandBasis.Click)
        ));
        Assert(
            draft.Route?.Length == 5 && draft.Island?.Center == 2.5 && draft.Island.Basis == IslandBasis.Click,
            "An end picked before the island span proposes the island span again"
        );

        var proposed = new CircuitDraft();
        proposed.Open(null, net);
        proposed.Pick(true, LineStart, net, null);
        proposed.Pick(false, LineEnd, net, route => new ProposedIsland(
            IslandProposal.Propose(route, new[] { new RoutePad(At("S2", 50), 7, 2) }, null)
        ));
        Assert(
            proposed.Island?.Basis == IslandBasis.Pad
                && NotNull(proposed.Coverage(true, net, out problem))
                    .TrackRanges()
                    .Select(Text)
                    .SequenceEqual(WholeLineSpans),
            "With a crossing pad on the route the proposal needs no further click: " + problem?.Kind
        );
    }

    static void ANewEndKeepsWhatWasTypedForTheIslandSpan()
    {
        var net = new TrackNet();
        CircuitDraft Typed(string center, string length)
        {
            var draft = Picked(LineStart, LineEnd, net, new IslandSpan(115, 125, IslandBasis.Pad));
            if (center.Length != 0)
                draft.IslandFields[0] = center;
            if (length.Length != 0)
                draft.IslandFields[1] = length;
            return draft;
        }
        TrackLocation sameStart = LineStart,
            laterStart = At("S2", 10),
            otherEnd = At("S5", 60);
        var cases = new (
            string Name,
            string Center,
            string Length,
            TrackLocation Start,
            string[] Fields,
            IslandBasis Basis,
            CircuitFaultKind? Fault
        )[]
        {
            ("nothing typed", "", "", laterStart, new[] { "40", "10" }, IslandBasis.Pad, null),
            ("both typed, new end", "100", "20", sameStart, new[] { "100", "20" }, IslandBasis.Kept, null),
            ("both typed, new start", "100", "20", laterStart, new[] { "20", "20" }, IslandBasis.Kept, null),
            ("length typed", "", "20", laterStart, new[] { "40", "20" }, IslandBasis.Kept, null),
            (
                "length below the proposal's minimum",
                "",
                "0.5",
                laterStart,
                new[] { "40", "0.5" },
                IslandBasis.Kept,
                null
            ),
            ("length that no longer fits there", "85", "30", laterStart, new[] { "16", "30" }, IslandBasis.Kept, null),
            (
                "length that isn't a number",
                "100",
                "2o",
                laterStart,
                new[] { "20", "2o" },
                IslandBasis.Kept,
                CircuitFaultKind.IslandNotNumbers
            ),
            (
                "length of zero",
                "",
                "0",
                laterStart,
                new[] { "40", "0" },
                IslandBasis.Kept,
                CircuitFaultKind.IslandNoLength
            ),
            (
                "center off the route",
                "500",
                "",
                sameStart,
                new[] { "500", "10" },
                IslandBasis.Kept,
                CircuitFaultKind.IslandOffRoute
            ),
            (
                "empty center",
                " ",
                "20",
                laterStart,
                new[] { " ", "20" },
                IslandBasis.Kept,
                CircuitFaultKind.IslandNotNumbers
            ),
        };
        foreach (var c in cases)
        {
            var draft = Typed(c.Center, c.Length);
            if (ReferenceEquals(c.Start, sameStart))
                draft.Pick(false, otherEnd, net, _ =>
                    throw new InvalidOperationException("the island span stays where it was")
                );
            else
                draft.Pick(true, c.Start, net, _ =>
                    throw new InvalidOperationException("the island span stays where it was")
                );
            draft.Coverage(false, net, out var problem);
            Assert(
                draft.IslandFields.SequenceEqual(c.Fields)
                    && draft.Island?.Basis == c.Basis
                    && problem?.Kind == c.Fault,
                c.Name + ": " + String.Join(" / ", draft.IslandFields) + " " + draft.Island?.Basis + " " + problem?.Kind
            );
        }
        var faulted = Typed("100", "2o");
        faulted.Pick(true, At("T1", 30), net, _ => throw new InvalidOperationException("no proposal without a route"));
        faulted.Pick(true, laterStart, net, _ =>
            throw new InvalidOperationException("the island span comes back where it was")
        );
        faulted.Pick(false, otherEnd, net, _ =>
            throw new InvalidOperationException("the island span stays where it was")
        );
        Assert(
            faulted.IslandFields.SequenceEqual(new[] { "20", "2o" }),
            "Typed values come back after a pick without a route: " + String.Join(" / ", faulted.IslandFields)
        );
    }

    static IReadOnlyList<SpanRange> Circuit(TrackNet net, double from = 115, double to = 125) =>
        NotNull(
                Picked(LineStart, LineEnd, net, new IslandSpan(from, to, IslandBasis.Entered))
                    .Coverage(false, net, out _)
            )
            .TrackRanges();

    static void IslandSpanThatMissesThePadOrTheRoadWarns()
    {
        var net = new TrackNet();
        var route = NotNull(WholeLine(net));
        RoutePad Pad(double along, double width, double away = 10) => new RoutePad(route.At(along), width, away);
        var cases = new (
            string Name,
            RoutePad[]? Pads,
            RoadCrossing[]? Roads,
            double From,
            double To,
            string? Warning
        )[]
        {
            (
                "covers the pad and the road",
                new[] { Pad(120, 7) },
                new[] { new RoadCrossing(120, 7.3, 10) },
                115,
                125,
                null
            ),
            (
                "no pad and no road on the route",
                new[] { new RoutePad(At("T1", 50), 7, 1) },
                new[] { new RoadCrossing(400, 7, 1) },
                115,
                125,
                null
            ),
            ("a pad wider than the island span", new[] { Pad(120, 12) }, null, 115, 125, "pad 114-126"),
            ("beside the road", null, new[] { new RoadCrossing(140, 7, 10) }, 115, 125, "road 136.5-143.5"),
            (
                "beside both, as at Andrews",
                new[] { Pad(110, 7) },
                new[] { new RoadCrossing(110, 6.8, 10) },
                115,
                125,
                "pad 106.5-113.5 road 106.6-113.4"
            ),
            (
                "the pad nearest the controller counts",
                new[] { Pad(120, 7, 30), Pad(200, 7, 4) },
                null,
                115,
                125,
                "pad 196.5-203.5"
            ),
            (
                "the road nearest the controller counts",
                null,
                new[] { new RoadCrossing(200, 7, 30), new RoadCrossing(120, 7, 4) },
                115,
                125,
                null
            ),
            ("short of the pad by less than rounding", new[] { Pad(120, 10.1) }, null, 115, 125, null),
        };
        foreach (var c in cases)
        {
            var warnings = CircuitWarnings.Check(
                route,
                Circuit(net, c.From, c.To),
                c.Pads ?? Array.Empty<RoutePad>(),
                c.Roads ?? Array.Empty<RoadCrossing>(),
                0
            );
            if (c.Warning == null)
            {
                Assert(
                    warnings.Count == 0,
                    c.Name + " gives no warning: " + String.Join(" | ", warnings.Select(w => w.Kind))
                );
                continue;
            }
            Assert(
                warnings.Count == 1
                    && warnings[0].Kind == CircuitWarningKind.IslandMisses
                    && Missed(warnings[0]) == c.Warning,
                c.Name
                    + " names what the island span misses: "
                    + (warnings.Count == 1 ? Missed(warnings[0]) : String.Join(" | ", warnings.Select(w => w.Kind)))
            );
        }
    }

    static string Missed(CircuitWarning warning)
    {
        string? Stretch(string what, (double From, double To)? at) =>
            at == null
                ? null
                : what
                    + " "
                    + Math.Round(at.Value.From, 1).ToString(CultureInfo.InvariantCulture)
                    + "-"
                    + Math.Round(at.Value.To, 1).ToString(CultureInfo.InvariantCulture);
        return String.Join(
            " ",
            new[] { Stretch("pad", warning.MissedPad), Stretch("road", warning.MissedRoad) }.Where(part => part != null)
        );
    }

    static string Short(CircuitWarning warning) =>
        warning.Kind != CircuitWarningKind.ApproachShort
            ? warning.Kind.ToString()
            : String.Join(
                " ",
                CircuitCoverage.Key(warning.Role),
                Number(warning.Length),
                Number(warning.Needed - warning.Length),
                warning.LineSpeed
            );

    static string Number(double value) => Math.Round(value, 1).ToString(CultureInfo.InvariantCulture);

    static void ShortApproachSpanWarnsWithItsShortfallAtLineSpeed()
    {
        var cases = new (string Name, Dictionary<string, int>? Limits, double? Time, string[] Warnings)[]
        {
            ("both long enough at 45 mph", null, 5, Array.Empty<string>()),
            ("approach A short at 45 mph where no track sets a limit", null, 6, new[] { "approachA 115 5.7 45" }),
            ("both short", null, 25, new[] { "approachA 115 387.9 45", "approachB 205 297.9 45" }),
            (
                "the lowest track speed limit along it",
                new Dictionary<string, int> { ["S1"] = 15, ["S2"] = 30 },
                20,
                new[] { "approachA 115 19.1 15", "approachB 205 63.2 30" }
            ),
            (
                "a limit off the approach span doesn't count",
                new Dictionary<string, int> { ["S5"] = 5, ["T1"] = 5 },
                6,
                new[] { "approachA 115 5.7 45" }
            ),
            (
                "a track without a limit counts as 45 mph beside a faster one",
                new Dictionary<string, int>
                {
                    ["S1"] = 60,
                    ["S2"] = 60,
                    ["S3"] = 60,
                },
                9,
                new[] { "approachA 115 126.4 60" }
            ),
            ("a crossing that gives no warning time needs no length", null, 0, Array.Empty<string>()),
        };
        foreach (var c in cases)
        {
            var net = new TrackNet(c.Limits);
            var warnings = CircuitWarnings
                .Check(
                    NotNull(WholeLine(net)),
                    Circuit(net),
                    Array.Empty<RoutePad>(),
                    Array.Empty<RoadCrossing>(),
                    c.Time
                )
                .Select(Short)
                .ToArray();
            Assert(warnings.SequenceEqual(c.Warnings), c.Name + ": " + String.Join(" | ", warnings));
        }
        var draft = new CircuitDraft();
        draft.Open(CircuitCoverage.Native(NativeSpanIds, Existing), new TrackNet());
        var stored = CircuitWarnings
            .Check(
                NotNull(draft.Route),
                NotNull(draft.Coverage(false, new TrackNet(), out _)).TrackRanges(),
                Array.Empty<RoutePad>(),
                Array.Empty<RoadCrossing>(),
                11
            )
            .Select(Short)
            .ToArray();
        Assert(
            stored.SequenceEqual(StoredShortApproaches),
            "An existing circuit that falls short warns on its stored spans: " + String.Join(" | ", stored)
        );
    }

    static void ChecksThatCouldNotBeMadeAreNamed()
    {
        var net = new TrackNet();
        var route = NotNull(WholeLine(net));
        var noPads = Array.Empty<RoutePad>();
        var noRoads = Array.Empty<RoadCrossing>();
        var missedRoad = new[] { new RoadCrossing(140, 7, 10) };
        var offRoute = Circuit(net).ToArray();
        offRoute[1] = Span(At("T1", 5), At("T1", 15));
        var cases = new (
            string Name,
            IReadOnlyList<SpanRange> Ranges,
            RoutePad[]? Pads,
            RoadCrossing[]? Roads,
            double? Time,
            CircuitWarningKind[] Kinds
        )[]
        {
            ("everything read", Circuit(net), noPads, noRoads, 5, Array.Empty<CircuitWarningKind>()),
            ("pads unread", Circuit(net), null, noRoads, 5, new[] { CircuitWarningKind.NotChecked }),
            ("roads unread", Circuit(net), noPads, null, 5, new[] { CircuitWarningKind.NotChecked }),
            (
                "pads unread beside a road that the island span misses",
                Circuit(net),
                null,
                missedRoad,
                5,
                new[] { CircuitWarningKind.NotChecked, CircuitWarningKind.IslandMisses }
            ),
            (
                "lights warning time unread",
                Circuit(net),
                noPads,
                noRoads,
                null,
                new[] { CircuitWarningKind.NotChecked }
            ),
            ("island span off the route", offRoute, noPads, noRoads, 5, new[] { CircuitWarningKind.NotChecked }),
        };
        foreach (var c in cases)
        {
            var kinds = CircuitWarnings
                .Check(route, c.Ranges, c.Pads, c.Roads, c.Time)
                .Select(warning => warning.Kind)
                .ToArray();
            Assert(kinds.SequenceEqual(c.Kinds), c.Name + ": " + String.Join(", ", kinds));
        }
    }
}

static class CircuitDraftReading
{
    internal static CircuitCoverage? Coverage(
        this CircuitDraft draft,
        bool addition,
        ICircuitRoutes routes,
        out CircuitFault? problem
    ) => draft.TryValue(addition, routes, out var value, out problem) ? value : null;
}
