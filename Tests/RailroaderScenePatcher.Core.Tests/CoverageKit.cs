// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class CoverageKit
{
    internal const string CrossingPath = "World/Crossings/Bryson Everett",
        OtherPath = "World/Crossings/Whittier";
    internal static readonly TargetIdentity Crossing = new TargetIdentity(
        "BushnellWhittier",
        CrossingPath,
        CrossingCoverageScene.ComponentType,
        CrossingCoverageScene.Structure
    );
    internal static readonly TargetIdentity Other = new TargetIdentity(
        "BushnellWhittier",
        OtherPath,
        CrossingCoverageScene.ComponentType,
        CrossingCoverageScene.Structure
    );

    internal static string Target(string path = CrossingPath) =>
        "\"target\":{\"scene\":\"BushnellWhittier\",\"path\":\""
        + path
        + "\",\"component\":\""
        + CrossingCoverageScene.ComponentType
        + "\",\"structure\":\""
        + CrossingCoverageScene.Structure
        + "\"}";

    internal static string N(double value) => value.ToString(CultureInfo.InvariantCulture);

    internal static string Loc(string segment, double distance) =>
        "{\"segment\":\"" + segment + "\",\"end\":\"a\",\"distance\":" + N(distance) + "}";

    internal static string Range(string segment, double from, double to) =>
        "{\"from\":" + Loc(segment, from) + ",\"to\":" + Loc(segment, to) + "}";

    internal static string Tracks(string circuit, string segment = "Snew") =>
        "\""
        + circuit
        + "\":{\"approachA\":"
        + Range(segment, 308, 550)
        + ",\"island\":"
        + Range(segment, 292, 308)
        + ",\"approachB\":"
        + Range(segment, 292, 50)
        + "}";

    internal static string Detached(string circuit) => "\"" + circuit + "\":{\"detach\":true}";

    internal static string Cover(
        string id,
        string? circuits,
        string path = CrossingPath,
        string deps = "[]",
        string extra = "",
        string? additions = null
    ) =>
        $"\"{id}\":{{{Target(path)},\"relationships\":{{\"crossingCoverage\":{{{(circuits == null ? "" : "\"circuits\":{" + circuits + "}")}{(circuits != null && additions != null ? "," : "")}{(additions == null ? "" : "\"additions\":{" + additions + "}")}}}}}{extra},\"dependsOn\":{deps}}}";

    internal static string Add(
        string id,
        string additions,
        string path = CrossingPath,
        string deps = "[]",
        string extra = "",
        string? circuits = null
    ) => Cover(id, circuits, path, deps, extra, additions);

    internal static ScenePatchFileResult Apply(Fixture f, string items) => new PatchEngine(f.Scene).Apply(Doc(items));

    internal static Outcome ApplyOne(Fixture f, string items, string id) => Apply(f, items).Outcomes[id];

    internal static CircuitCoverage Selected(string segment = "Snew") =>
        CircuitCoverage.Tracks(R(segment, 308, 550), R(segment, 292, 308), R(segment, 292, 50));

    internal static SpanRange R(string segment, double from, double to) =>
        new SpanRange(new TrackLocation(segment, "a", from), new TrackLocation(segment, "a", to));

    internal sealed class Fixture : IDisposable
    {
        public FakeCrossingWorld World = new FakeCrossingWorld();
        public FakeCrossing Crossing = new FakeCrossing(),
            Other = new FakeCrossing();
        public FakeCircuit Rerouted,
            Retained;
        public FakeSpan[] OldSpans;
        public CrossingCoverageScene Scene;

        public Fixture()
        {
            OldSpans = new[]
            {
                World.Span("Pcyi", "Sold", 308, 550),
                World.Span("Pipr", "Sold", 292, 308),
                World.Span("Pws9", "Sold", 292, 50),
            };
            Rerouted = new FakeCircuit { Spans = OldSpans };
            Retained = new FakeCircuit
            {
                Spans = new[]
                {
                    World.Span("Pdlh", "Sother", 200, 390),
                    World.Span("P6id", "Sother", 190, 200),
                    World.Span("P1db", "Sother", 190, 10),
                },
            };
            Crossing.Circuits.Add(Rerouted);
            Crossing.Circuits.Add(Retained);
            Other.Circuits.Add(
                new FakeCircuit
                {
                    Spans = new[]
                    {
                        World.Span("Qa", "Sother", 1, 5),
                        World.Span("Qi", "Sother", 5, 6),
                        World.Span("Qb", "Sother", 6, 9),
                    },
                }
            );
            World.Objects[CrossingPath] = new List<object> { Crossing };
            World.Objects[OtherPath] = new List<object> { Other };
            Scene = new CrossingCoverageScene(World, Capability.Unchecked);
        }

        public void Dispose() => Scene.Dispose();

        public static string Spans(FakeCircuit circuit) => String.Join(",", circuit.Spans.Select(s => s.Id));

        public bool Native =>
            Crossing.Circuits.Count == 2
            && ReferenceEquals(Crossing.Circuits[0], Rerouted)
            && ReferenceEquals(Crossing.Circuits[1], Retained)
            && Spans(Rerouted) == "Pcyi,Pipr,Pws9"
            && Spans(Retained) == "Pdlh,P6id,P1db"
            && OwnedRegistered == 0;
        public int OwnedRegistered =>
            World.Graph.Values.Count(s =>
                s.Owned && !s.Id.StartsWith("CrankyAnt.ScenePatcher.Qi.", StringComparison.Ordinal)
            );
        public bool OldRouteDetects => new[] { 500.0, 300, 100 }.Any(d => World.Detects(Crossing, "Sold", d));
        public bool NewRouteDetectsBothWays => new[] { 500.0, 300, 100 }.All(d => World.Detects(Crossing, "Snew", d));
        public bool RetainedDetectsBothWays => new[] { 300.0, 195, 100 }.All(d => World.Detects(Crossing, "Sother", d));
        public bool OldRouteStillOccupied => new[] { 500.0, 300, 100 }.All(d => World.Occupies("Sold", d));
    }

    internal static (Fixture f, PatchEditingSession session, NativeMapEditor mapEditor, Store store) Session(
        string? patch = null,
        Fixture? fixture = null
    )
    {
        var f = fixture ?? new Fixture();
        var store = new Store { Patch = patch };
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(f.Scene), mapEditor, store);
        mapEditor.Session = session;
        return (f, session, mapEditor, store);
    }

    internal static JObject Only(PatchEditingSession session) =>
        NotNull((JObject?)NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]).Single().First);

    internal static string Addition(string id, string segment = "Snew") =>
        "\""
        + id
        + "\":{\"approachA\":"
        + Range(segment, 308, 550)
        + ",\"island\":"
        + Range(segment, 292, 308)
        + ",\"approachB\":"
        + Range(segment, 292, 50)
        + "}";

    internal static CircuitCoverage Extra(string segment = "Snew") =>
        CircuitCoverage.Added(R(segment, 308, 550), R(segment, 292, 308), R(segment, 292, 50));

    internal static bool DetectsBothWays(Fixture f, FakeCrossing crossing, string segment) =>
        new[] { 500.0, 300, 100 }.All(d => f.World.Detects(crossing, segment, d));

    internal static bool DetectsNowhere(Fixture f, FakeCrossing crossing, string segment) =>
        !new[] { 500.0, 300, 100 }.Any(d => f.World.Detects(crossing, segment, d));

    internal static int OwnedAnywhere(Fixture f) => f.World.Graph.Values.Count(s => s.Owned);

    internal static bool Untouched(Fixture f) =>
        f.Crossing.Circuits.Count == 2
        && ReferenceEquals(f.Crossing.Circuits[0], f.Rerouted)
        && ReferenceEquals(f.Crossing.Circuits[1], f.Retained)
        && Fixture.Spans(f.Rerouted) == "Pcyi,Pipr,Pws9"
        && Fixture.Spans(f.Retained) == "Pdlh,P6id,P1db";
}
