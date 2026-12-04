// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

class FakeSpan { public string Id; public SpanRange Range; public bool Owned, Destroyed; public string[] Route; }
class FakeCircuit { public FakeSpan[] Spans; public string Addition; }
class FakeCrossing {
    public List<FakeCircuit> Circuits = new List<FakeCircuit>();
    public double[] Position = { 5, 0, 7 }, Rotation = { 0, 0, 0, 1 };
    public string Pattern;
    public bool SceneLoaded = true;
}
class FakeCrossingWorld : ICrossingCoverageWorld {
    public string[] Maps = { "map" };
    public virtual IEnumerable<string> MapIds => Maps;
    public Dictionary<string, List<object>> Objects = new Dictionary<string, List<object>>();
    public Dictionary<string, List<double>> Segments = new Dictionary<string, List<double>> {
        ["Sold"] = new List<double> { 600 }, ["Snew"] = new List<double> { 600 }, ["Sother"] = new List<double> { 400 }, ["Sspur"] = new List<double> { 600 }, ["Stwin"] = new List<double> { 100, 100 }
    };
    public readonly Dictionary<string, FakeSpan> Graph = new Dictionary<string, FakeSpan>();
    public int Mutations, Created, FailCreateAfter = -1;
    public bool FailSetCircuits, StickyDestroy, FailSetSpansOnce, SkipRegisterOnCreate, FailCreateCircuit;
    public FakeSpan Span(string id, string segment, double from, double to) {
        var span = new FakeSpan { Id = id, Range = new SpanRange(new TrackLocation(segment, "a", from), new TrackLocation(segment, "a", to)) };
        Graph[id] = span; return span;
    }
    protected virtual FakeCrossing CrossingOf(object controller) => (FakeCrossing)controller;
    public virtual IReadOnlyList<object> Resolve(TargetIdentity identity) {
        if (identity.Component != CrossingCoverageScene.ComponentType || (identity.Structure != null && identity.Structure != CrossingCoverageScene.Structure)) return Array.Empty<object>();
        return Objects.TryGetValue(identity.Path, out var found) ? found.Where(o => !(o is FakeCrossing c) || c.SceneLoaded).ToList() : new List<object>();
    }
    public string PatternProblem(object controller) => CrossingOf(controller).Pattern;
    public bool Unsettled(object controller) => !CrossingOf(controller).SceneLoaded;
    public IReadOnlyList<object> Circuits(object controller) => CrossingOf(controller).Circuits.ToArray();
    public IReadOnlyList<object> Spans(object circuit) => ((FakeCircuit)circuit).Spans;
    public string SpanId(object span) => ((FakeSpan)span).Id;
    public SpanRange Range(object span) => ((FakeSpan)span).Range;
    public IReadOnlyList<string> SegmentIds(object span) { var s = (FakeSpan)span; return s.Route ?? new[] { s.Range.From.Segment, s.Range.To.Segment }; }
    public bool Registered(object span) => Graph.TryGetValue(((FakeSpan)span).Id, out var found) && ReferenceEquals(found, span);
    public bool IdRegistered(string id) => Graph.ContainsKey(id);
    public bool Covers(object span) { var s = (FakeSpan)span; return !s.Destroyed && Valid(s.Range.From) && Valid(s.Range.To); }
    bool Valid(TrackLocation l) => Segments.TryGetValue(l.Segment, out var lengths) && lengths.Count == 1 && l.Distance >= 0 && l.Distance <= lengths[0];
    public IReadOnlyList<double> SegmentLengths(string segment) => Segments.TryGetValue(segment, out var lengths) ? lengths : new List<double>();
    public object CreateSpan(object controller, string id, SpanRange range) {
        Mutations++;
        if (FailCreateAfter == 0) throw new Exception("span creation injected");
        if (FailCreateAfter > 0) FailCreateAfter--;
        var span = new FakeSpan { Id = id, Range = range, Owned = true };
        if (SkipRegisterOnCreate) { SkipRegisterOnCreate = false; Created++; return span; }
        if (Graph.ContainsKey(id)) throw new Exception("duplicate span id " + id);
        Graph[id] = span; Created++; return span;
    }
    public object CreateCircuit(object controller, string key) {
        if (FailCreateCircuit) { FailCreateCircuit = false; throw new Exception("circuit creation injected"); }
        return new FakeCircuit { Spans = new FakeSpan[3], Addition = key };
    }
    public string AdditionKey(object circuit) => ((FakeCircuit)circuit).Addition;
    public void DestroySpan(object span) {
        Mutations++; var s = (FakeSpan)span;
        if (StickyDestroy) return;
        if (Graph.TryGetValue(s.Id, out var found) && ReferenceEquals(found, s)) Graph.Remove(s.Id);
        s.Destroyed = true;
    }
    public void SceneUnloaded() { foreach (var span in Graph.Values.Where(s => s.Owned).ToList()) { Graph.Remove(span.Id); span.Destroyed = true; } }
    public void SetSpans(object circuit, object approachA, object island, object approachB) {
        Mutations++; ((FakeCircuit)circuit).Spans = new[] { (FakeSpan)approachA, (FakeSpan)island, (FakeSpan)approachB };
        if (FailSetSpansOnce) { FailSetSpansOnce = false; throw new Exception("span reference injected"); }
    }
    public void SetCircuits(object controller, IReadOnlyList<object> circuits) {
        Mutations++;
        if (FailSetCircuits) { FailSetCircuits = false; CrossingOf(controller).Circuits.Clear(); throw new Exception("circuit list injected"); }
        CrossingOf(controller).Circuits = circuits.Cast<FakeCircuit>().ToList();
    }
    public readonly HashSet<object> Made = new HashSet<object>();
    public bool IsModObject(object controller) => Made.Contains(controller);
    public virtual double[] Position(object controller) => (double[])CrossingOf(controller).Position.Clone();
    public virtual double[] Rotation(object controller) => (double[])CrossingOf(controller).Rotation.Clone();
    public bool Active(object controller) => true;
    public bool Detects(FakeCrossing crossing, string segment, double distance) =>
        crossing.Circuits.Any(c => c.Spans.Any(s => Registered(s) && Covers(s) && Inside(s.Range, segment, distance)));
    public bool Occupies(string segment, double distance) => Graph.Values.Any(s => Covers(s) && Inside(s.Range, segment, distance));
    static bool Inside(SpanRange r, string segment, double distance) =>
        r.From.Segment == segment && r.To.Segment == segment && distance >= Math.Min(r.From.Distance, r.To.Distance) && distance <= Math.Max(r.From.Distance, r.To.Distance);
}
class FakeCrossingInspection : FakeInspectionScene {
    readonly FakeCrossingWorld world;
    public FakeCrossingInspection(FakeCrossingWorld world) { this.world = world; }
    public override IEnumerable<string> MapIds => world.MapIds;
    public override IEnumerable<SceneObservation> Discover() => world.Objects.SelectMany(o => o.Value.Select(target => {
        var c = (FakeCrossing)target;
        var bindings = c.Circuits.Select((circuit, i) => "Circuit " + i + " " + String.Join(",", circuit.Spans.Select(s => s.Id))).ToArray();
        return new SceneObservation(c, new TargetIdentity("BushnellWhittier", o.Key, CrossingCoverageScene.ComponentType, CrossingCoverageScene.Structure), "Grade crossing controller", true,
            world.Position(c), world.Rotation(c), bindings, Array.Empty<string>(), Array.Empty<string>(), "coverage");
    }));
}
static partial class CoverageTests {
    const string CrossingPath = "World/Crossings/Bryson Everett", OtherPath = "World/Crossings/Whittier";
    static readonly TargetIdentity Crossing = new TargetIdentity("BushnellWhittier", CrossingPath, CrossingCoverageScene.ComponentType, CrossingCoverageScene.Structure);
    static readonly TargetIdentity Other = new TargetIdentity("BushnellWhittier", OtherPath, CrossingCoverageScene.ComponentType, CrossingCoverageScene.Structure);
    static string Target(string path = CrossingPath) => "\"target\":{\"scene\":\"BushnellWhittier\",\"path\":\"" + path + "\",\"component\":\"" + CrossingCoverageScene.ComponentType + "\",\"structure\":\"" + CrossingCoverageScene.Structure + "\"}";
    static string N(double value) => value.ToString(CultureInfo.InvariantCulture);
    static string Loc(string segment, double distance) => "{\"segment\":\"" + segment + "\",\"end\":\"a\",\"distance\":" + N(distance) + "}";
    static string Range(string segment, double from, double to) => "{\"from\":" + Loc(segment, from) + ",\"to\":" + Loc(segment, to) + "}";
    static string Tracks(string circuit, string segment = "Snew") => "\"" + circuit + "\":{\"approachA\":" + Range(segment, 308, 550) + ",\"island\":" + Range(segment, 292, 308) + ",\"approachB\":" + Range(segment, 292, 50) + "}";
    static string Detached(string circuit) => "\"" + circuit + "\":{\"detach\":true}";
    static string Cover(string id, string circuits, string path = CrossingPath, string deps = "[]", string extra = "", string additions = null) =>
        $"\"{id}\":{{{Target(path)},\"relationships\":{{\"crossingCoverage\":{{{(circuits == null ? "" : "\"circuits\":{" + circuits + "}")}{(circuits != null && additions != null ? "," : "")}{(additions == null ? "" : "\"additions\":{" + additions + "}")}}}}}{extra},\"dependsOn\":{deps}}}";
    static string Add(string id, string additions, string path = CrossingPath, string deps = "[]", string extra = "", string circuits = null) => Cover(id, circuits, path, deps, extra, additions);
    static ScenePatchFileResult Apply(Fixture f, string items) => new PatchEngine(f.Scene).Apply(Doc(items));
    static Outcome ApplyOne(Fixture f, string items, string id) => Apply(f, items).Outcomes[id];
    static CircuitCoverage Selected(string segment = "Snew") => CircuitCoverage.Tracks(R(segment, 308, 550), R(segment, 292, 308), R(segment, 292, 50));
    static SpanRange R(string segment, double from, double to) => new SpanRange(new TrackLocation(segment, "a", from), new TrackLocation(segment, "a", to));
    sealed class Fixture {
        public FakeCrossingWorld World = new FakeCrossingWorld();
        public FakeCrossing Crossing = new FakeCrossing(), Other = new FakeCrossing();
        public FakeCircuit Rerouted, Retained;
        public FakeSpan[] OldSpans;
        public CrossingCoverageScene Scene;
        public Fixture() {
            OldSpans = new[] { World.Span("Pcyi", "Sold", 308, 550), World.Span("Pipr", "Sold", 292, 308), World.Span("Pws9", "Sold", 292, 50) };
            Rerouted = new FakeCircuit { Spans = OldSpans };
            Retained = new FakeCircuit { Spans = new[] { World.Span("Pdlh", "Sother", 200, 390), World.Span("P6id", "Sother", 190, 200), World.Span("P1db", "Sother", 190, 10) } };
            Crossing.Circuits.Add(Rerouted); Crossing.Circuits.Add(Retained);
            Other.Circuits.Add(new FakeCircuit { Spans = new[] { World.Span("Qa", "Sother", 1, 5), World.Span("Qi", "Sother", 5, 6), World.Span("Qb", "Sother", 6, 9) } });
            World.Objects[CrossingPath] = new List<object> { Crossing }; World.Objects[OtherPath] = new List<object> { Other };
            Scene = new CrossingCoverageScene(World, Capability.Unchecked);
        }
        public string Spans(FakeCircuit circuit) => String.Join(",", circuit.Spans.Select(s => s.Id));
        public bool Native => Crossing.Circuits.Count == 2 && ReferenceEquals(Crossing.Circuits[0], Rerouted) && ReferenceEquals(Crossing.Circuits[1], Retained)
            && Spans(Rerouted) == "Pcyi,Pipr,Pws9" && Spans(Retained) == "Pdlh,P6id,P1db" && OwnedRegistered == 0;
        public int OwnedRegistered => World.Graph.Values.Count(s => s.Owned && !s.Id.StartsWith("CrankyAnt.ScenePatcher.Qi.", StringComparison.Ordinal));
        public bool OldRouteDetects => new[] { 500.0, 300, 100 }.Any(d => World.Detects(Crossing, "Sold", d));
        public bool NewRouteDetectsBothWays => new[] { 500.0, 300, 100 }.All(d => World.Detects(Crossing, "Snew", d));
        public bool RetainedDetectsBothWays => new[] { 300.0, 195, 100 }.All(d => World.Detects(Crossing, "Sother", d));
        public bool OldRouteStillOccupied => new[] { 500.0, 300, 100 }.All(d => World.Occupies("Sold", d));
    }
    public static void Run() {
        RolePickerOffersTheOtherRoles();
        RolePickerExcludesTheSharedStartOfIslandAndApproachB();
        MarkingsIncludeTheWholeRouteOfEvaluatedSpans();
        ScenePatchFileDistinguishesOmittedSelectedAndDetached();
        ExplicitAlternativeTransfersDetectionAndRetainsCoverage();
        DetachStopsDetectionAndKeepsOthers();
        RepetitionAndReplacementKeepOneOwnedSet();
        UnresolvedAndObsoleteReferencesChangeNothing();
        MapMismatchRejectsWholeScenePatchFile();
        PrerequisitesResolveRegardlessOfOrder();
        UnsupportedSettingsAreRefusedBeforeMutation();
        PreflightRefusalLeavesCoverageUnchanged();
        FailureAfterMutationRestoresCoverage();
        IncompleteCleanupGuardsRetry();
        EditingPreviewSelectUndoRedoAndRemoval();
        EditingRefusalAndFailureRestore();
        RefusedFileCoverageKeepsHistoryComplete();
        SaveAndReloadReproduceCoverageOnce();
        DependedCoverageKeepsItsLastEntry();
        UnresolvedDetectionSpanIsAControllerProblem();
        NonEditableControllerHasNoCoverageAndListsDetectionAsInformation();
        InspectionChangesNoObjectPatchDataOrHistory();
        CoverageDistancesReadToThreeDecimals();
        RunForm();
        RunAdditions();
        RunRetained();
        Console.WriteLine("PASS: crossing coverage omission, explicit selection, detachment, retention, refusal, restoration and scene patch editing");
    }
    static void RolePickerOffersTheOtherRoles() {
        var f = new Fixture(); f.OldSpans[0].Range = R("Snew", 10, 30); f.OldSpans[2].Range = R("Sspur", 10, 30);
        var candidates = new[] { "Snew", "Sold", "Sspur", "Sother" }.Select(id => new SelectionCandidate(new object(), SelectionIdentity.Graph(SelectionKind.TrackSegment, id), id)).ToArray();
        var offered = SelectionOffers.For(candidates, false, f.Scene.RoleSegment(f.Crossing, "Pipr", 1)).Select(c => c.Identity.Identifier);
        Assert(offered.SequenceEqual(new[] { "Snew", "Sspur", "Sother" }) && SelectionOffers.For(candidates, false).Contains(candidates[1]), "Role picker excludes only current segment");
    }
    static void RolePickerExcludesTheSharedStartOfIslandAndApproachB() {
        var f = new Fixture();
        f.Retained.Spans[0].Range = new SpanRange(new TrackLocation("S63c", "b", 1.703918), new TrackLocation("S3ddf", "a", 8.987599));
        f.Retained.Spans[1].Range = new SpanRange(new TrackLocation("Sccw", "a", 0.1168472), new TrackLocation("Sccw", "b", 50.79974));
        f.Retained.Spans[2].Range = new SpanRange(new TrackLocation("Sccw", "a", 9.714756), new TrackLocation("Snp1", "b", 43.59196));
        var candidates = new[] { "S63c", "Sccw", "Sz8t", "S3ddf", "Snp1" }.Select(id => new SelectionCandidate(new object(), SelectionIdentity.Graph(SelectionKind.TrackSegment, id), id)).ToArray();
        IEnumerable<string> OfferedFor(int role) => SelectionOffers.For(candidates, false, f.Scene.RoleSegment(f.Crossing, "P6id", role)).Select(c => c.Identity.Identifier);
        Assert(OfferedFor(0).SequenceEqual(new[] { "Sccw", "Sz8t", "S3ddf", "Snp1" }) && OfferedFor(1).SequenceEqual(new[] { "S63c", "Sz8t", "S3ddf", "Snp1" })
            && OfferedFor(2).SequenceEqual(new[] { "S63c", "Sz8t", "S3ddf", "Snp1" }), "Shared start segment excluded per role");
    }
    static void CoverageDistancesReadToThreeDecimals() {
        var across = new SpanRange(new TrackLocation("S63c", "b", 1.70391845703125), new TrackLocation("S3ddf", "a", 8.987599));
        var along = new SpanRange(new TrackLocation("Sccw", "a", 0.11684718728065491), new TrackLocation("Sccw", "a", 50.79974));
        Assert(across.ToString() == "S63c end b 1.704 m to S3ddf end a 8.988 m" && along.ToString() == "Sccw end a 0.117 to 50.8 m" && across.From.Distance == 1.70391845703125, "Formatted to 3 decimals; stored value retains precision");
        var f = new Fixture();
        var far = "\"Pipr\":{\"approachA\":" + Range("Snew", 308, 600.12345678) + ",\"island\":" + Range("Snew", 292, 308) + ",\"approachB\":" + Range("Snew", 292, 50) + "}";
        var outcome = ApplyOne(f, Cover("far", far), "far");
        Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && outcome.Error.Contains("600.123"), "Refused distance reads to three decimals");
    }
    static void MarkingsIncludeTheWholeRouteOfEvaluatedSpans() {
        var f = new Fixture();
        f.OldSpans[0].Range = new SpanRange(new TrackLocation("Sold", "a", 10), new TrackLocation("Sspur", "a", 30));
        f.OldSpans[0].Route = new[] { "Sold", "Smiddle", "Sspur" };
        Assert(f.Scene.CoveredSegments(f.Crossing).SequenceEqual(new[] { "Sold", "Smiddle", "Sspur", "Sother" }), "Markings include route once per segment");
        Assert(ApplyOne(f, Cover("detach", Detached("Pipr")), "detach").Applied && f.World.IdRegistered("Pcyi") && f.Scene.CoveredSegments(f.Crossing).SequenceEqual(new[] { "Sother" }), "Detached span stays registered and unmarked");
    }
    static void UnresolvedDetectionSpanIsAControllerProblem() {
        var f = new Fixture(); var result = Apply(f, Cover("reroute", Tracks("Pipr"), additions: Addition("siding")));
        Assert(result.Error == null && result.Outcomes["reroute"].Applied, "Fixture applies");
        var selectedIsland = f.Rerouted.Spans[1].Id; var added = f.Crossing.Circuits[2];
        Assert(selectedIsland.StartsWith("CrankyAnt.ScenePatcher.", StringComparison.Ordinal) && added.Addition != null, "Fixture holds owned spans");
        Assert(CircuitSpanProblems.CircuitKey("Pipr", null) == "Pipr" && CircuitSpanProblems.CircuitKey(selectedIsland, null) == "Pipr"
            && CircuitSpanProblems.CircuitKey(selectedIsland + ".2", null) == "Pipr" && CircuitSpanProblems.CircuitKey(added.Spans[1].Id, added.Addition) == added.Addition, "CircuitKey maps native, owned, and added circuits");
        var segments = new HashSet<string>(new[] { "S1", "S2" }, StringComparer.Ordinal);
        Assert(CircuitSpanProblems.Unresolved("Pipr", "island", "Pipr", "S1", "S2", segments) == null, "Resolving span gives no problem");
        var missing = CircuitSpanProblems.Unresolved(CircuitSpanProblems.CircuitKey(selectedIsland, null), "approachA", f.Rerouted.Spans[0].Id, "S1", "Sgone", segments);
        Assert(missing != null && !BindingRules.IsNote(missing) && missing.Contains("Pipr") && missing.Contains(f.Rerouted.Spans[0].Id) && missing.Contains("Sgone") && missing.Contains("Edit circuit Pipr"), "Missing segment names circuit, span, segment, and Edit circuit");
        var empty = CircuitSpanProblems.Unresolved("Pipr", "approachB", "P1db", "", "S2", segments);
        Assert(empty != null && !BindingRules.IsNote(empty) && empty.Contains("P1db"), "Empty end segment is a problem");
        var addition = CircuitSpanProblems.Unresolved(CircuitSpanProblems.CircuitKey(added.Spans[1].Id, added.Addition), "island", added.Spans[1].Id, "Sgone", "S2", segments);
        Assert(addition.Contains("siding") && addition.Contains("Edit detection addition siding") && addition.IndexOf("detach", StringComparison.OrdinalIgnoreCase) < 0, "Addition recovery avoids detach");
        Assert(CircuitSpanProblems.Unresolved("Pipr", "island", "Pipr", "S1", "S2", null) == null && CircuitSpanProblems.Unresolved("Pipr", "island", "Pipr", "", "S2", null) != null, "Missing graph checks only empty ends");
        Assert(BindingRules.IsNote(CircuitSpanProblems.Unknown("graph unreadable")), "Missing graph yields inspection note");
    }
    static void ScenePatchFileDistinguishesOmittedSelectedAndDetached() {
        var f = new Fixture();
        Assert(ApplyOne(f, Cover("reroute", Tracks("Pipr") + "," + Detached("P6id")), "reroute").Applied, "Selected and detached apply");
        var observed = f.Scene.Read(f.Crossing).Coverage;
        Assert(observed["Pipr"].Kind == CircuitKind.Tracks && observed["P6id"].Kind == CircuitKind.Detached, "File distinguishes selected and detached");
        f = new Fixture();
        Assert(ApplyOne(f, Cover("reroute", Tracks("Pipr")), "reroute").Applied && f.Scene.Read(f.Crossing).Coverage["P6id"].Kind == CircuitKind.Native
            && f.Spans(f.Retained) == "Pdlh,P6id,P1db" && f.Scene.Read(f.Other).Coverage["Qi"].Kind == CircuitKind.Native, "Omitted circuits and crossings keep native coverage");
        foreach (var invalid in new[] { "", Detached("Pipr").Replace("true", "false"), Detached("Pipr").Replace("}", ",\"island\":" + Range("Snew", 1, 2) + "}"),
                Tracks("Pipr").Replace(",\"approachB\":" + Range("Snew", 292, 50), ""), "\"Pipr\":null", "\"Pipr\":{}" }) {
            f = new Fixture(); var refused = ApplyOne(f, Cover("bad", invalid), "bad");
            Assert(!refused.Applied && refused.Failure == FailureKind.Refused && f.World.Mutations == 0 && f.Native, "Invalid coverage refused: " + invalid);
        }
        f = new Fixture();
        var future = ApplyOne(f, Cover("future", Tracks("Pipr").Replace("\"Pipr\":{", "\"Pipr\":{\"bell\":true,")), "future");
        Assert(!future.Applied && future.MapEditorOnly && f.Native, "Unknown circuit content preserved as unsupported");
    }
    static void ExplicitAlternativeTransfersDetectionAndRetainsCoverage() {
        var f = new Fixture(); Assert(f.OldRouteDetects && f.RetainedDetectsBothWays && !f.NewRouteDetectsBothWays, "Initial detection state");
        Assert(ApplyOne(f, Cover("reroute", Tracks("Pipr")), "reroute").Applied, "Reroute applies");
        Assert(f.NewRouteDetectsBothWays && !f.OldRouteDetects && f.OldRouteStillOccupied && f.OldSpans.All(s => f.World.Registered(s) && f.World.Covers(s)), "Selected tracks trigger; old spans remain registered");
        Assert(f.RetainedDetectsBothWays && f.Spans(f.Retained) == "Pdlh,P6id,P1db" && ReferenceEquals(f.Crossing.Circuits[0], f.Rerouted) && f.Crossing.Circuits.Count == 2, "Retained circuit and order preserved");
        Assert(f.OwnedRegistered == 3 && f.Rerouted.Spans.All(s => s.Owned && s.Id.StartsWith("CrankyAnt.ScenePatcher.Pipr.", StringComparison.Ordinal))
            && f.Crossing.Position.SequenceEqual(new double[] { 5, 0, 7 }) && f.Scene.Read(f.Crossing).Coverage["Pipr"].Ranges[2].To.Distance == 50, "Owned spans created without moving crossing");
    }
    static void DetachStopsDetectionAndKeepsOthers() {
        var f = new Fixture();
        Assert(ApplyOne(f, Cover("detach", Detached("Pipr")), "detach").Applied && f.Crossing.Circuits.Count == 1 && ReferenceEquals(f.Crossing.Circuits[0], f.Retained)
            && !f.OldRouteDetects && f.OldRouteStillOccupied && f.RetainedDetectsBothWays && f.Spans(f.Rerouted) == "Pcyi,Pipr,Pws9" && f.OwnedRegistered == 0, "Detach stops detection while retaining others");
        f = new Fixture(); var all = ApplyOne(f, Cover("all", Detached("Pipr") + "," + Detached("P6id")), "all");
        Assert(!all.Applied && all.Failure == FailureKind.Refused && f.World.Mutations == 0 && f.Native, "Detaching every circuit refused");
        f = new Fixture(); var split = Apply(f, Cover("first", Detached("P6id")) + "," + Cover("second", Detached("Pipr"), deps: "[\"first\"]"));
        Assert(split.Outcomes["first"].Applied && !split.Outcomes["second"].Applied && split.Outcomes["second"].Failure == FailureKind.Refused
            && f.Crossing.Circuits.Count == 1 && ReferenceEquals(f.Crossing.Circuits[0], f.Rerouted) && f.OldRouteDetects, "Detaching remaining circuit in dependent edit refused");
        f = new Fixture();
        Assert(ApplyOne(f, Cover("mixed", Tracks("Pipr") + "," + Detached("P6id")), "mixed").Applied && f.Crossing.Circuits.Count == 1 && f.NewRouteDetectsBothWays, "Selected plus detach applies together");
    }
    static void RepetitionAndReplacementKeepOneOwnedSet() {
        var f = new Fixture(); Apply(f, Cover("reroute", Tracks("Pipr"))); var spans = f.Rerouted.Spans.ToArray();
        Assert(ApplyOne(f, Cover("reroute", Tracks("Pipr")), "reroute").Applied && f.Rerouted.Spans.SequenceEqual(spans) && f.OwnedRegistered == 3 && f.World.Created == 3, "Repeat reuses owned spans");
        var moved = ApplyOne(f, Cover("reroute", "\"Pipr\":{\"approachA\":" + Range("Sother", 350, 395) + ",\"island\":" + Range("Sother", 340, 350) + ",\"approachB\":" + Range("Sother", 340, 220) + "}"), "reroute");
        Assert(moved.Applied && f.OwnedRegistered == 3 && spans.All(s => s.Destroyed && !f.World.Registered(s))
            && new[] { 380.0, 345, 250 }.All(d => f.World.Detects(f.Crossing, "Sother", d)) && !f.NewRouteDetectsBothWays, "Replacement swaps owned spans cleanly");
    }
    static void UnresolvedAndObsoleteReferencesChangeNothing() {
        foreach (var circuits in new[] { Tracks("Pipr", "Smissing"), Tracks("Pipr", "Stwin"), Tracks("Pipr").Replace("550", "650"), Tracks("Pzzz"), Tracks("Pipr").Replace(Range("Snew", 292, 308), Range("Snew", 300, 300)) }) {
            var f = new Fixture();
            var result = Apply(f, Cover("bad", circuits) + "," + Cover("other", Detached("Qi").Replace("\"detach\":true", "\"approachA\":" + Range("Sother", 1, 5) + ",\"island\":" + Range("Sother", 5, 6) + ",\"approachB\":" + Range("Sother", 6, 9)), OtherPath));
            Assert(!result.Outcomes["bad"].Applied && result.Outcomes["bad"].Failure == FailureKind.Refused && f.Native && f.OldRouteDetects && result.Outcomes["other"].Applied, "Unresolved reference refused without blocking other crossing");
        }
    }
    static void MapMismatchRejectsWholeScenePatchFile() {
        var f = new Fixture(); var result = new PatchEngine(f.Scene).Apply(DocFor("other-map", Cover("reroute", Tracks("Pipr"))));
        Assert(result.Error != null && result.Outcomes.Count == 0 && f.World.Mutations == 0 && f.Native, "Map mismatch rejects file");
    }
    static void PrerequisitesResolveRegardlessOfOrder() {
        var f = new Fixture(); var result = Apply(f, Cover("dependent", Detached("P6id"), deps: "[\"base\"]") + "," + Cover("base", Tracks("Pipr")));
        Assert(result.Outcomes["dependent"].Applied && result.Outcomes["base"].Applied && f.NewRouteDetectsBothWays && f.Crossing.Circuits.Count == 1, "Dependencies resolve regardless of order");
        f = new Fixture(); result = Apply(f, Cover("dependent", Tracks("Pipr"), deps: "[\"base\"]") + "," + Cover("base", Tracks("Pzzz"), OtherPath));
        Assert(!result.Outcomes["dependent"].Applied && result.Outcomes["dependent"].Failure == FailureKind.DependencyFailed && f.Native, "Failed prerequisite blocks dependent");
    }
    static void UnsupportedSettingsAreRefusedBeforeMutation() {
        var f = new Fixture();
        Assert(ApplyOne(f, Cover("moved", Tracks("Pipr"), extra: "," + FixedPlacement(new[] { 1.0, 2, 3 })), "moved").Failure == FailureKind.Refused && f.World.Mutations == 0 && f.Native, "Placement on crossing refused");
        Assert(ApplyOne(f, Cover("marker", Tracks("Pipr")).Replace("\"crossingCoverage\"", "\"trackMarker\":{\"detach\":true},\"crossingCoverage\""), "marker").Failure == FailureKind.Refused && f.World.Mutations == 0 && f.Native, "Track marker on crossing refused");
        var markers = new FakeMarkerWorld(); var sign = new FakeMarker { Id = "Mi4f", Segment = "S9sc", Distance = 5 };
        markers.Objects["sign"] = new List<object> { sign }; markers.Load(sign);
        var capabilities = new SceneCapabilities(() => new[] { "map" }); capabilities.Add(new TrackMarkerScene(markers, Capability.Unchecked)); capabilities.Add(f.Scene);
        Assert(new PatchEngine(capabilities).Apply(Doc("\"m\":{\"target\":{\"scene\":\"s\",\"path\":\"sign\",\"component\":\"Track.TrackMarker\"},\"relationships\":{\"crossingCoverage\":{\"circuits\":{" + Detached("Pipr") + "}}},\"dependsOn\":[]}")).Outcomes["m"].Failure == FailureKind.Refused && markers.Mutations == 0, "Track marker refuses crossing coverage");
        Assert(new PatchEngine(new Scene { Objects = { ["p"] = new List<object> { new Box() } } }).Apply(Doc("\"b\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},\"relationships\":{\"crossingCoverage\":{\"circuits\":{" + Detached("Pipr") + "}}},\"dependsOn\":[]}")).Outcomes["b"].Failure == FailureKind.Refused && f.Scene.MinimumPatcherVersion(Crossing) == "0.5.0", "Plain object refuses coverage; version is 0.5.0");
    }
    static void PreflightRefusalLeavesCoverageUnchanged() {
        foreach (var setup in new Action<Fixture>[] {
            f => f.Crossing.Pattern = "The crossing controller has no circuit list",
            f => { f.Scene.Preflight(f.Crossing); f.Retained.Spans = new[] { f.Retained.Spans[0], f.World.Span("Pforeign", "Sother", 190, 200), f.Retained.Spans[2] }; f.World.Mutations = 0; },
            f => f.World.Graph.Remove("Pws9")
        }) {
            var f = new Fixture(); setup(f); var outcome = ApplyOne(f, Cover("reroute", Tracks("Pipr")), "reroute");
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && f.World.Mutations == 0 && f.Spans(f.Rerouted) == "Pcyi,Pipr,Pws9", "Preflight refusal leaves coverage unchanged");
        }
    }
    static void FailureAfterMutationRestoresCoverage() {
        foreach (var inject in new Action<FakeCrossingWorld>[] { w => w.FailSetCircuits = true, w => w.FailSetSpansOnce = true, w => w.FailCreateAfter = 2, w => w.SkipRegisterOnCreate = true }) {
            var f = new Fixture(); inject(f.World);
            var outcome = ApplyOne(f, Cover("reroute", Tracks("Pipr") + "," + Detached("P6id")), "reroute");
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Restored && f.Native && f.OldRouteDetects && f.RetainedDetectsBothWays, "Failure restores coverage");
        }
        var g = new Fixture(); Apply(g, Cover("reroute", Tracks("Pipr"))); var owned = g.Rerouted.Spans.ToArray(); g.World.FailSetCircuits = true;
        var failed = ApplyOne(g, Cover("more", Detached("P6id")), "more");
        Assert(!failed.Applied && failed.Failure == FailureKind.Restored && g.Rerouted.Spans.SequenceEqual(owned) && g.Crossing.Circuits.Count == 2 && g.NewRouteDetectsBothWays && g.RetainedDetectsBothWays, "Failure restores captured patched coverage");
    }
    static void IncompleteCleanupGuardsRetry() {
        var f = new Fixture(); var engine = new PatchEngine(f.Scene);
        f.World.FailSetSpansOnce = true; f.World.StickyDestroy = true;
        var outcome = engine.Apply(Doc(Cover("reroute", Tracks("Pipr")))).Outcomes["reroute"];
        Assert(!outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup && outcome.Remaining.Count > 0, "Stuck owned spans report incomplete cleanup");
        f.World.StickyDestroy = false; f.World.Mutations = 0;
        var retry = engine.Apply(Doc(Cover("retry", Tracks("Pipr")))).Outcomes["retry"];
        Assert(!retry.Applied && retry.Failure == FailureKind.Blocked && f.World.Mutations == 0, "Retry guarded");
        Assert(engine.Apply(Doc(Cover("other", Detached("Qi").Replace("\"detach\":true", "\"approachA\":" + Range("Sother", 1, 5) + ",\"island\":" + Range("Sother", 5, 6) + ",\"approachB\":" + Range("Sother", 6, 9)), OtherPath))).Outcomes["other"].Applied, "Other crossing editable");
    }
    static (Fixture f, PatchEditingSession session, NativeMapEditor mapEditor, Store store) Session(string patch = null, Fixture fixture = null) {
        var f = fixture ?? new Fixture(); var store = new Store { Patch = patch }; var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(f.Scene), mapEditor, store); mapEditor.Session = session;
        return (f, session, mapEditor, store);
    }
    static void RefusedFileCoverageKeepsHistoryComplete() {
        var (f, session, mapEditor, store) = Session();
        store.Patch = Doc(Cover("bad", Tracks("Pipr", "Sgone"))); session.CheckFileVersion();
        Assert(session.UseFileVersion().Applied, "File version used");
        var outcome = session.LastVersionApplication.Outcomes["bad"];
        Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && f.World.Mutations == 0 && f.Native && session.Changes(Crossing).Count == 1, "Missing track refused without mutation");
        Assert(session.Remove(Crossing).Applied, "Remove refused coverage applies");
        mapEditor.Undo(); Assert(session.IncompleteOperation == null && f.World.Mutations == 0 && f.Native, "Undo keeps history complete");
        mapEditor.Redo(); mapEditor.Undo(); Assert(session.IncompleteOperation == null, "Redo/Undo stay complete");
    }
    static JObject Only(PatchEditingSession session) => (JObject)JObject.Parse(session.ScenePatchFileText)["modifications"].Single().First;
    static void EditingPreviewSelectUndoRedoAndRemoval() {
        var (f, session, mapEditor, _) = Session();
        var preview = session.PreviewCoverage(Crossing, "Pipr", Selected());
        Assert(preview.Error == null && preview.Lines.Count == 2 && !preview.Unchanged && preview.Ranges?.Count == 3 && preview.Ranges[0].To.Segment == "Snew" && preview.Ranges[0].To.Distance == 550
            && f.World.Mutations == 0 && f.Native && session.ScenePatchFileText.Contains("\"modifications\": {}") && mapEditor.UndoGroups.Count == 0, "Preview supplies routes without mutating");
        var refused = session.PreviewCoverage(Crossing, "Pzzz", Selected()); Assert(refused.Error != null && refused.Ranges == null, "Preview refuses obsolete circuit");
        Assert(session.Cover(Crossing, "Pipr", Selected()).Applied && f.NewRouteDetectsBothWays && !f.OldRouteDetects && f.RetainedDetectsBothWays, "Selection transfers detection");
        var item = Only(session); var covered = (JObject)item["relationships"]["crossingCoverage"];
        Assert((double)covered["circuits"]["Pipr"]["approachB"]["to"]["distance"] == 50 && covered.Count == 1 && ((JObject)covered["circuits"]).Count == 1
            && item["placement"] == null && item["active"] == null && item["id"] == null && session.MinimumPatcherVersion == "0.5.0", "File stores coverage and version");
        Assert(session.Cover(Crossing, "P6id", CircuitCoverage.Detached).Applied && f.Crossing.Circuits.Count == 1 && f.NewRouteDetectsBothWays
            && ((JObject)Only(session)["relationships"]["crossingCoverage"]["circuits"]).Count == 2, "Second circuit detached in same modification");
        var lastPreview = session.PreviewCoverage(Crossing, "Pipr", CircuitCoverage.Detached);
        Assert(lastPreview.Error != null && lastPreview.Lines.Count == 0 && CrossingCoverage.LastCovered(session.Coverage(Crossing), "Pipr") && !CrossingCoverage.LastCovered(session.Coverage(Crossing), "P6id"), "Preview refuses detaching last covered circuit");
        var groups = mapEditor.UndoGroups.Count; var last = session.Cover(Crossing, "Pipr", CircuitCoverage.Detached);
        Assert(!last.Applied && last.Failure == FailureKind.Refused && f.NewRouteDetectsBothWays && mapEditor.UndoGroups.Count == groups, "Detach of last circuit refused without history");
        var owned = f.Rerouted.Spans.ToArray();
        mapEditor.Undo(); Assert(f.Crossing.Circuits.Count == 2 && f.Rerouted.Spans.SequenceEqual(owned) && f.RetainedDetectsBothWays, "Undo restores detached circuit");
        mapEditor.Undo(); Assert(f.Native && f.OldRouteDetects && session.ScenePatchFileText.Contains("\"modifications\": {}"), "Undo restores native coverage");
        mapEditor.Redo(); Assert(f.NewRouteDetectsBothWays && !f.OldRouteDetects && f.OwnedRegistered == 3, "Redo reapplies selection");
        mapEditor.Redo(); Assert(f.Crossing.Circuits.Count == 1 && f.OwnedRegistered == 3, "Redo reapplies detach");
        Assert(session.Cover(Crossing, "P6id", null).Applied && f.Crossing.Circuits.Count == 2 && f.RetainedDetectsBothWays && f.NewRouteDetectsBothWays, "Clear returns underlying coverage");
        Assert(!session.Cover(Crossing, "P6id", null).Applied, "Clear of absent circuit refused");
        Assert(session.Remove(Crossing).Applied && f.Native && f.OldRouteDetects && f.OwnedRegistered == 0, "Remove returns native coverage");
        mapEditor.Undo(); Assert(f.NewRouteDetectsBothWays && f.OwnedRegistered == 3 && f.Scene.Read(f.Other).Coverage["Qi"].Kind == CircuitKind.Native, "Undo of removal restores coverage and keeps other crossing native");
    }
    static void EditingRefusalAndFailureRestore() {
        var (f, session, mapEditor, _) = Session();
        Assert(session.Edit(Crossing, new Placement(new[] { 1.0, 2, 3 }, new[] { 0.0, 0, 0, 1 }), null).Failure == FailureKind.Refused && f.World.Mutations == 0 && f.Native, "Placement edit refused");
        Assert(session.Cover(Crossing, "Pipr", Selected("Smissing")).Failure == FailureKind.Refused && f.World.Mutations == 0 && f.Native && mapEditor.UndoGroups.Count == 0, "Missing track refused");
        f.World.FailSetSpansOnce = true; var failed = session.Cover(Crossing, "Pipr", Selected());
        Assert(!failed.Applied && failed.Failure == FailureKind.Restored && f.Native && session.ScenePatchFileText.Contains("\"modifications\": {}"), "Failed edit restores coverage and file");
        f.World.FailSetSpansOnce = true; f.World.StickyDestroy = true; failed = session.Cover(Crossing, "Pipr", Selected());
        Assert(!failed.Applied && failed.Failure == FailureKind.IncompleteCleanup && failed.Remaining.Count > 0, "Incomplete cleanup reported");
        f.World.StickyDestroy = false; Assert(session.Cover(Crossing, "Pipr", Selected()).Failure == FailureKind.Blocked, "Further edit blocked until recheck");
        Assert(session.Recheck(Crossing).Applied && f.Native && f.OwnedRegistered == 0 && f.World.Graph.Values.Count(s => s.Owned) == 0, "Recheck clears guard");
        Assert(session.Cover(Crossing, "Pipr", Selected()).Applied && f.OwnedRegistered == 3, "Edit applies after recheck");
    }
    static void DependedCoverageKeepsItsLastEntry() {
        var other = Cover("other", Detached("Qi").Replace("\"detach\":true", "\"approachA\":" + Range("Sother", 1, 5) + ",\"island\":" + Range("Sother", 5, 6) + ",\"approachB\":" + Range("Sother", 6, 9)), OtherPath, "[\"reroute\"]");
        var text = Doc(Cover("reroute", Tracks("Pipr")) + "," + other); var f = new Fixture();
        new PatchEngine(f.Scene).Apply(text, ""); var (_, session, mapEditor, _) = Session(text, f);
        var groups = mapEditor.UndoGroups.Count; var mutations = f.World.Mutations; var cleared = session.Cover(Crossing, "Pipr", null);
        Assert(!cleared.Applied && cleared.Failure == FailureKind.Refused && cleared.Error.Contains("other") && f.NewRouteDetectsBothWays && f.World.Mutations == mutations
            && mapEditor.UndoGroups.Count == groups && JObject.Parse(session.ScenePatchFileText)["modifications"]["reroute"]["relationships"]["crossingCoverage"]["circuits"]["Pipr"] != null, "Depended modification refuses clearing last entry");
        Assert(!session.Remove(Crossing).Applied && f.NewRouteDetectsBothWays, "Removing depended modification refused");
    }
    static void SaveAndReloadReproduceCoverageOnce() {
        var (f, session, mapEditor, store) = Session();
        session.Cover(Crossing, "Pipr", Selected()); session.Cover(Crossing, "P6id", CircuitCoverage.Detached);
        Assert(mapEditor.Save() == null && store.Info.Contains("crankyant/scene-patcher >=0.5.0"), "Save records version dependency");
        var fresh = new Fixture(); var engine = new PatchEngine(fresh.Scene);
        Assert(engine.Apply(store.Patch).Outcomes.Values.All(o => o.Applied) && fresh.NewRouteDetectsBothWays && !fresh.OldRouteDetects && fresh.Crossing.Circuits.Count == 1, "Reload reproduces coverage");
        engine.Apply(store.Patch); Assert(fresh.OwnedRegistered == 3 && fresh.World.Created == 3, "Repeat load keeps one owned set");
        var (f2, reopened, _, _) = Session(store.Patch);
        Assert(reopened.Blocked == null && reopened.Cover(Crossing, "P6id", null).Applied && f2.Crossing.Circuits.Count == 2, "Reopened session edits saved file");
    }
}
