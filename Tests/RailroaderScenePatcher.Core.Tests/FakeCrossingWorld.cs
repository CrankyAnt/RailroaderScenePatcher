// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

sealed class FakeSpan
{
    public required string Id;
    public required SpanRange Range;
    public bool Owned,
        Destroyed;
    public string[]? Route;
}

sealed class FakeCircuit
{
    public required FakeSpan[] Spans;
    public CircuitKey? Addition;
}

sealed class FakeCrossing
{
    public List<FakeCircuit> Circuits = new List<FakeCircuit>();
    public double[] Position =  { 5, 0, 7 },
        Rotation =  { 0, 0, 0, 1 };
    public string? Pattern;
    public bool SceneLoaded = true;
}

class FakeCrossingWorld : ICrossingCoverageWorld
{
    public string[] Maps = { "map" };
    public virtual IEnumerable<string> MapIds => Maps;
    public Dictionary<string, List<object>> Objects = new Dictionary<string, List<object>>();
    public Dictionary<string, List<double>> Segments = new Dictionary<string, List<double>>
    {
        ["Sold"] = new List<double> { 600 },
        ["Snew"] = new List<double> { 600 },
        ["Sother"] = new List<double> { 400 },
        ["Sspur"] = new List<double> { 600 },
        ["Sother2"] = new List<double> { 600 },
        ["Stwin"] = new List<double> { 100, 100 },
    };
    public readonly Dictionary<string, FakeSpan> Graph = new Dictionary<string, FakeSpan>();
    public int Mutations,
        Created,
        FailCreateAfter = -1;
    public bool FailSetCircuits,
        StickyDestroy,
        FailSetSpansOnce,
        SkipRegisterOnCreate,
        FailCreateCircuit;

    public FakeSpan Span(string id, string segment, double from, double to)
    {
        var span = new FakeSpan
        {
            Id = id,
            Range = new SpanRange(new TrackLocation(segment, "a", from), new TrackLocation(segment, "a", to)),
        };
        Graph[id] = span;
        return span;
    }

    protected virtual FakeCrossing CrossingOf(object controller) => (FakeCrossing)controller;

    public virtual IReadOnlyList<object> Resolve(TargetIdentity identity)
    {
        if (
            identity.Component != CrossingCoverageScene.ComponentType
            || (identity.Structure != null && identity.Structure != CrossingCoverageScene.Structure)
        )
            return Array.Empty<object>();
        return Objects.TryGetValue(identity.Path, out var found)
            ? found.Where(o => !(o is FakeCrossing c) || c.SceneLoaded).ToList()
            : new List<object>();
    }

    public string? PatternProblem(object controller) => CrossingOf(controller).Pattern;

    public bool Unsettled(object controller) => !CrossingOf(controller).SceneLoaded;

    public IReadOnlyList<object> Circuits(object controller) => CrossingOf(controller).Circuits.ToArray();

    public IReadOnlyList<object> Spans(object circuit) => ((FakeCircuit)circuit).Spans;

    public string SpanId(object span) => ((FakeSpan)span).Id;

    public SpanRange Range(object span) => ((FakeSpan)span).Range;

    public IReadOnlyList<string> SegmentIds(object span)
    {
        var s = (FakeSpan)span;
        return s.Route ?? new[] { s.Range.From.Segment, s.Range.To.Segment };
    }

    public bool Registered(object span) =>
        Graph.TryGetValue(((FakeSpan)span).Id, out var found) && ReferenceEquals(found, span);

    public bool IdRegistered(string id) => Graph.ContainsKey(id);

    public bool Covers(object span)
    {
        var s = (FakeSpan)span;
        return !s.Destroyed && Valid(s.Range.From) && Valid(s.Range.To) && Connected(s.Range);
    }

    public readonly HashSet<string> Disconnected = new HashSet<string>();

    public bool Connected(SpanRange range) =>
        !Disconnected.Contains(range.From.Segment) && !Disconnected.Contains(range.To.Segment);

    bool Valid(TrackLocation l) =>
        Segments.TryGetValue(l.Segment, out var lengths)
        && lengths.Count == 1
        && l.Distance >= 0
        && l.Distance <= lengths[0];

    public IReadOnlyList<double> SegmentLengths(string segment) =>
        Segments.TryGetValue(segment, out var lengths) ? lengths : new List<double>();

    public object CreateSpan(object controller, string id, SpanRange range)
    {
        Mutations++;
        if (FailCreateAfter == 0)
            throw new InjectedFailureException("span creation injected");
        if (FailCreateAfter > 0)
            FailCreateAfter--;
        var span = new FakeSpan
        {
            Id = id,
            Range = range,
            Owned = true,
        };
        if (SkipRegisterOnCreate)
        {
            SkipRegisterOnCreate = false;
            Created++;
            return span;
        }
        if (Graph.ContainsKey(id))
            throw new InjectedFailureException("duplicate span id " + id);
        Graph[id] = span;
        Created++;
        return span;
    }

    public object CreateCircuit(object controller, CircuitKey key)
    {
        if (FailCreateCircuit)
        {
            FailCreateCircuit = false;
            throw new InjectedFailureException("circuit creation injected");
        }
        return new FakeCircuit { Spans = new FakeSpan[3], Addition = key };
    }

    public CircuitKey? AdditionKey(object circuit) => ((FakeCircuit)circuit).Addition;

    public void DestroySpan(object span)
    {
        Mutations++;
        var s = (FakeSpan)span;
        if (StickyDestroy)
            return;
        if (Graph.TryGetValue(s.Id, out var found) && ReferenceEquals(found, s))
            Graph.Remove(s.Id);
        s.Destroyed = true;
    }

    public void SceneUnloaded()
    {
        foreach (var span in Graph.Values.Where(s => s.Owned).ToList())
        {
            Graph.Remove(span.Id);
            span.Destroyed = true;
        }
    }

    public void SetSpans(object circuit, object approachA, object island, object approachB)
    {
        Mutations++;
        ((FakeCircuit)circuit).Spans = new[] { (FakeSpan)approachA, (FakeSpan)island, (FakeSpan)approachB };
        if (FailSetSpansOnce)
        {
            FailSetSpansOnce = false;
            throw new InjectedFailureException("span reference injected");
        }
    }

    public void SetCircuits(object controller, IReadOnlyList<object> circuits)
    {
        Mutations++;
        if (FailSetCircuits)
        {
            FailSetCircuits = false;
            CrossingOf(controller).Circuits.Clear();
            throw new InjectedFailureException("circuit list injected");
        }
        CrossingOf(controller).Circuits = circuits.Cast<FakeCircuit>().ToList();
    }

    public readonly HashSet<object> Made = new HashSet<object>();

    public bool IsModObject(object controller) => Made.Contains(controller);

    public virtual double[] Position(object controller) => (double[])CrossingOf(controller).Position.Clone();

    public virtual double[] Rotation(object controller) => (double[])CrossingOf(controller).Rotation.Clone();

    public bool Active(object controller) => true;

    public bool Detects(FakeCrossing crossing, string segment, double distance) =>
        crossing.Circuits.Any(c => c.Spans.Any(s => Registered(s) && Covers(s) && Inside(s.Range, segment, distance)));

    public bool Occupies(string segment, double distance) =>
        Graph.Values.Any(s => Covers(s) && Inside(s.Range, segment, distance));

    static bool Inside(SpanRange r, string segment, double distance) =>
        r.From.Segment == segment
        && r.To.Segment == segment
        && distance >= Math.Min(r.From.Distance, r.To.Distance)
        && distance <= Math.Max(r.From.Distance, r.To.Distance);
}

sealed class FakeCrossingInspection : FakeInspectionScene
{
    readonly FakeCrossingWorld world;

    public FakeCrossingInspection(FakeCrossingWorld world)
    {
        this.world = world;
    }

    public override IEnumerable<string> MapIds => world.MapIds;

    public override IEnumerable<SceneObservation> Discover() =>
        world.Objects.SelectMany(o =>
            o.Value.Select(target =>
            {
                var c = (FakeCrossing)target;
                var bindings = c
                    .Circuits.Select(
                        (circuit, i) => "Circuit " + i + " " + String.Join(",", circuit.Spans.Select(s => s.Id))
                    )
                    .ToArray();
                return new SceneObservation(
                    c,
                    new TargetIdentity(
                        "BushnellWhittier",
                        o.Key,
                        CrossingCoverageScene.ComponentType,
                        CrossingCoverageScene.Structure
                    ),
                    FamilyId.CrossingController,
                    true,
                    world.Position(c),
                    world.Rotation(c),
                    BindingLines.Of(bindings),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    "coverage"
                );
            })
        );
}
