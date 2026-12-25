// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;

sealed class LineRoutes : ICircuitRoutes
{
    readonly (string Id, double Length, bool AWest)[] line =
    {
        ("S1", 80, false),
        ("S2", 100, true),
        ("S3", 60, false),
        ("S4", 120, true),
    };
    public readonly List<string> Asked = new List<string>();

    RouteSegment Segment(int i) =>
        new RouteSegment(
            line[i].Id,
            line[i].Length,
            line[i].AWest ? "N" + i : "N" + (i + 1),
            line[i].AWest ? "N" + (i + 1) : "N" + i
        );

    int Index(string id) => Array.FindIndex(line, s => s.Id == id);

    public IReadOnlyList<RouteSegment> Route(TrackLocation from, TrackLocation to)
    {
        Asked.Add(from + ">" + to);
        int i = Index(from.Segment),
            j = Index(to.Segment);
        if (i < 0 || j < 0)
            return Array.Empty<RouteSegment>();
        var step = i <= j ? 1 : -1;
        var route = new List<RouteSegment>();
        for (var k = i; k != j + step; k += step)
            route.Add(Segment(k));
        return route;
    }

    public string Walk(SpanRange span)
    {
        var route = Route(span.From, span.To);
        if (route.Count == 1)
            return route[0].Segment;
        var walked = new List<string> { span.From.Segment };
        var node = span.From.End == "a" ? route[0].NodeB : route[0].NodeA;
        for (var k = 1; k < route.Count && (route[k].NodeA == node || route[k].NodeB == node); k++)
        {
            walked.Add(route[k].Segment);
            node = route[k].NodeA == node ? route[k].NodeB : route[k].NodeA;
        }
        return String.Join(",", walked);
    }
}

static class InwardSpanTests
{
    public static void Run()
    {
        DetectionSpansAreWrittenInTheGamesInwardForm();
        StoredRangesKeepTheirStoredForm();
        Console.WriteLine("PASS: picked detection spans are written in the game's inward form");
    }

    static TrackLocation At(string segment, string end, double distance) => new TrackLocation(segment, end, distance);

    static SpanRange Span(TrackLocation from, TrackLocation to) => new SpanRange(from, to);

    static readonly SpanRange Island = Span(At("S2", "a", 45), At("S2", "a", 55));

    static bool Same(SpanRange a, SpanRange b) => Same(a.From, b.From) && Same(a.To, b.To);

    static bool Same(TrackLocation a, TrackLocation b) =>
        a.Segment == b.Segment && a.End == b.End && Math.Abs(a.Distance - b.Distance) < 1e-6;

    static string Text(SpanRange r) =>
        r.From.Segment
        + " "
        + r.From.End
        + " "
        + r.From.Distance
        + " / "
        + r.To.Segment
        + " "
        + r.To.End
        + " "
        + r.To.Distance;

    static void DetectionSpansAreWrittenInTheGamesInwardForm()
    {
        var cases = new (string Name, SpanRange Picked, SpanRange Expected)[]
        {
            (
                "west, multi-segment, leaves its first segment at end A",
                Span(At("S2", "a", 45), At("S1", "a", 70)),
                Span(At("S2", "b", 55), At("S1", "b", 10))
            ),
            (
                "west, picked from the far end",
                Span(At("S1", "a", 70), At("S2", "a", 45)),
                Span(At("S2", "b", 55), At("S1", "b", 10))
            ),
            (
                "west, first end picked as B",
                Span(At("S2", "b", 55), At("S1", "b", 10)),
                Span(At("S2", "b", 55), At("S1", "b", 10))
            ),
            (
                "east, multi-segment, leaves its first segment at end B",
                Span(At("S2", "a", 55), At("S4", "a", 120)),
                Span(At("S2", "a", 55), At("S4", "b", 0))
            ),
            (
                "east, picked from the far end",
                Span(At("S4", "a", 100), At("S2", "a", 55)),
                Span(At("S2", "a", 55), At("S4", "b", 20))
            ),
            (
                "east, ending on a reversed segment",
                Span(At("S2", "a", 55), At("S3", "b", 60)),
                Span(At("S2", "a", 55), At("S3", "a", 0))
            ),
            ("west, one segment", Span(At("S2", "a", 45), At("S2", "a", 5)), Span(At("S2", "b", 55), At("S2", "a", 5))),
            (
                "west, one segment, picked from the far end",
                Span(At("S2", "a", 5), At("S2", "a", 45)),
                Span(At("S2", "b", 55), At("S2", "a", 5))
            ),
            (
                "east, one segment",
                Span(At("S2", "a", 90), At("S2", "a", 55)),
                Span(At("S2", "a", 55), At("S2", "b", 10))
            ),
        };
        var island = Span(At("S2", "a", 45), At("S2", "b", 45));
        foreach (var c in cases)
        {
            foreach (var role in new[] { 0, 2 })
            {
                var other = Span(At("S2", "a", 55), At("S4", "b", 0));
                var picked =
                    role == 0
                        ? CircuitCoverage.Tracks(c.Picked, Island, other)
                        : CircuitCoverage.Added(other, Island, c.Picked);
                var routes = new LineRoutes();
                var oriented = InwardSpans.Orient(picked, null, routes);
                var span = oriented.TrackRanges()[role];
                Assert(
                    oriented.Kind == picked.Kind && Same(span, c.Expected),
                    c.Name + " (" + CircuitCoverage.Roles[role] + "): " + Text(span) + ", expected " + Text(c.Expected)
                );
                Assert(
                    Same(oriented.TrackRanges()[1], island)
                        && oriented.TrackRanges()[1].From.End != oriented.TrackRanges()[1].To.End,
                    c.Name + ": the one-segment island has two different ends: " + Text(oriented.TrackRanges()[1])
                );
                var whole = routes.Route(span.From, span.To).Select(s => s.Segment);
                Assert(
                    routes.Walk(span) == String.Join(",", whole),
                    c.Name + ": the game's walk from lower covers the whole route: " + routes.Walk(span)
                );
                Assert(span.From.Segment == "S2", c.Name + ": the approach span starts at the island span");
            }
        }
    }

    static void StoredRangesKeepTheirStoredForm()
    {
        var stored = new[]
        {
            Span(At("S2", "a", 45), At("S1", "a", 0)),
            Island,
            Span(At("S2", "a", 55), At("S4", "a", 120)),
        };
        var routes = new LineRoutes();
        var kept = InwardSpans.Orient(CircuitCoverage.Tracks(stored[0], stored[1], stored[2]), stored, routes);
        Assert(
            kept.TrackRanges().Zip(stored, (a, b) => a == b).All(x => x) && routes.Asked.Count == 0,
            "Ranges read from the circuit and left unchanged are written back as stored"
        );
        var changed = InwardSpans.Orient(
            CircuitCoverage.Tracks(stored[0], stored[1], Span(At("S2", "a", 55), At("S3", "b", 60))),
            stored,
            routes
        );
        Assert(
            changed.TrackRanges()[0] == stored[0]
                && changed.TrackRanges()[1] == stored[1]
                && Same(changed.TrackRanges()[2], Span(At("S2", "a", 55), At("S3", "a", 0))),
            "Only the changed range is oriented"
        );
        var noRoute = Span(At("S2", "a", 55), At("Sgone", "a", 3));
        Assert(
            InwardSpans.Orient(CircuitCoverage.Tracks(stored[0], stored[1], noRoute), null, routes).TrackRanges()[2]
                == noRoute,
            "A range without a route is left for Preview to name"
        );
    }
}
