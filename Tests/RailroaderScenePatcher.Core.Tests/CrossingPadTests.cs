// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

class FakePadWorld : FakeMarkerWorld, ICrossingPadWorld {
    sealed class Mesh { public string Signature, Curves, Token; public TrackLocation Source; public double[] Origin; public bool CullingAligned = true; public double Length; }
    readonly Dictionary<FakeMarker, Mesh> meshes = new Dictionary<FakeMarker, Mesh>();
    readonly Dictionary<object, double> lengths = new Dictionary<object, double>();
    public double PadLength(object target) => lengths.TryGetValue(target, out var value) ? value : 20;
    public void SetPadLength(object target, double length) { Mutations++; lengths[target] = length; }
    public void CheckPadLength(TrackLocation location, double length) { }
    public int Generations, Resolutions, PatternChecks, CurveBuilds, CurveTokens, Confirmations, PlacementChecks, WarningReconciliations;
    public readonly Dictionary<FakeMarker, int> PadGenerations = new Dictionary<FakeMarker, int>();
    public readonly Dictionary<string, string> Shapes = new Dictionary<string, string>();
    public readonly Dictionary<FakeMarker, bool> Visible = new Dictionary<FakeMarker, bool>();
    public bool FailGenerate, EmptyGenerate, StaleCulling, TokenUnavailable;
    public override string PatternProblem(object target) { PatternChecks++; return base.PatternProblem(target); }
    public override string PlacementProblem(object target) { PlacementChecks++; return ((FakeMarker)target).Pattern; }
    public override void AfterVerifiedState(object target) => WarningReconciliations++;
    public override bool StillIdentifies(object target, TargetIdentity identity) {
        Confirmations++;
        return identity.Component == "Track.TrackMarker" && Objects.TryGetValue(identity.Path, out var found) && found.Contains(target);
    }
    public string CurveToken(object target) { CurveTokens++; return TokenUnavailable ? null : Curves((FakeMarker)target); }
    public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
        Resolutions++;
        if (identity.Component != "Track.TrackMarker" || (identity.Structure != null && identity.Structure != CrossingPadScene.Structure)) return Array.Empty<object>();
        return Objects.TryGetValue(identity.Path, out var found) ? found : new List<object>();
    }
    string Signature(FakeMarker m, TrackLocation preview = null) {
        var loc = preview ?? Location(m);
        if (loc == null || !SegmentLengths(loc.Segment).Any() || loc.Distance > SegmentLengths(loc.Segment)[0]) return null;
        var shape = Shapes.TryGetValue(loc.Segment, out var bent) ? "~" + bent : "";
        return loc + "@" + Position(m)[0].ToString(System.Globalization.CultureInfo.InvariantCulture) + shape + (PadLength(m) == 20 ? "" : "/" + CrossingPadScene.DisplayLength(PadLength(m)));
    }
    public string SourceCurves(object target) { CurveBuilds++; return Curves((FakeMarker)target); }
    string Curves(FakeMarker m) => Signature(m) == null ? null : m.Segment + ":" + (Shapes.TryGetValue(m.Segment, out var bent) ? bent : "original");
    public void Generated(FakeMarker m) => meshes[m] = new Mesh { Signature = Signature(m) };
    public PadGeometry Geometry(object target) {
        var m = (FakeMarker)target;
        return meshes.TryGetValue(m, out var mesh) ? new PadGeometry(mesh.Signature, mesh.Source, mesh.Origin, mesh.CullingAligned, mesh.Curves, mesh.Token, mesh.Length) : new PadGeometry(null, null, null, true);
    }
    public void Generate(object target) {
        Mutations++; Generations++; var m = (FakeMarker)target;
        PadGenerations[m] = PadGenerations.TryGetValue(m, out var n) ? n + 1 : 1;
        if (FailGenerate) { FailGenerate = false; throw new InvalidOperationException("generation injected"); }
        var signature = EmptyGenerate ? null : Signature(m); EmptyGenerate = false;
        meshes[m] = new Mesh { Signature = signature, Source = signature == null ? null : Location(m), Origin = signature == null ? null : Position(m), CullingAligned = !StaleCulling, Length = PadLength(m), Curves = signature == null ? null : Curves(m), Token = signature == null || TokenUnavailable ? null : Curves(m) };
    }
    internal IPadBindingPreview Preview(FakeMarker pad) => new DragPreview(this, pad);
    sealed class DragPreview : IPadBindingPreview {
        readonly FakePadWorld world; readonly FakeMarker pad; readonly Mesh original;
        internal DragPreview(FakePadWorld world, FakeMarker pad) { this.world = world; this.pad = pad; world.meshes.TryGetValue(pad, out original); }
        public void Rebuild(TrackLocation location) { world.Generations++; world.meshes[pad] = new Mesh { Signature = world.Signature(pad, location), Source = location, CullingAligned = true }; }
        public void Dispose() { if (original == null) world.meshes.Remove(pad); else world.meshes[pad] = original; }
    }
}
class FakePadInspection : FakeInspectionScene {
    readonly FakePadWorld world;
    public bool DescribeAsPad = true;
    public FakePadInspection(FakePadWorld world) { this.world = world; }
    public override IEnumerable<string> MapIds => world.MapIds;
    public override IEnumerable<SceneObservation> Discover() => world.Objects.SelectMany(o => o.Value.Select(target => {
        var m = (FakeMarker)target;
        var components = new List<HierarchyComponent> { new HierarchyComponent(o.Key + " [Track.TrackMarker]", true, false), new HierarchyComponent(o.Key + " [Track.TrackCurveMeshBuilder]", true, false) };
        if (world.Geometry(m).Generated) components.Add(new HierarchyComponent(o.Key + "/Mesh/Curve Mesh [UnityEngine.MeshRenderer]", !world.Visible.TryGetValue(m, out var visible) || visible, true));
        return new SceneObservation(m, new TargetIdentity("BushnellWhittier", o.Key, "Track.TrackMarker", CrossingPadScene.Structure), "Crossing pad marker", m.Active,
            world.Position(m), world.Rotation(m), new[] { $"Marker segment={m.Segment}; end={m.End}; distance={m.Distance}" },
            HierarchyDependencies.Describe(DescribeAsPad, components), Array.Empty<string>(), "pad binding");
    }));
}
static class CrossingPadTests {
    const string PadPath = "World/Roads Wilmot/Crossing Unprotected/Crossing Pad", RearPath = "World/Roads Wilmot/Crossing Unprotected/Crossing Pad (1)";
    const string Baseline = "Sj7c|a|185.9477@1020", Rebound = "Sj7c|a|186.9477@1020";
    static readonly TargetIdentity Pad = new TargetIdentity("BushnellWhittier", PadPath, "Track.TrackMarker", CrossingPadScene.Structure);
    static readonly TargetIdentity Rear = new TargetIdentity("BushnellWhittier", RearPath, "Track.TrackMarker", CrossingPadScene.Structure);
    static TrackLocation Loc(double distance, string segment = "Sj7c", string end = "a") => new TrackLocation(segment, end, distance);
    static MarkerBinding AtLoc(double distance, string segment = "Sj7c", string end = "a") => MarkerBinding.At(Loc(distance, segment, end));
    static Outcome ApplyOne(CrossingPadScene scene, string items, string key = "rebind") => new PatchEngine(scene).Apply(Doc(items)).Outcomes[key];
    static string Target(string path = PadPath) => $"\"target\":{{\"scene\":\"BushnellWhittier\",\"path\":\"{path}\",\"component\":\"Track.TrackMarker\",\"structure\":\"crossing-pad-v1\"}}";
    static string Binding(string id, string marker, string path = PadPath, string deps = "[]", string extra = "") =>
        $"\"{id}\":{{{Target(path)},\"relationships\":{{\"trackMarker\":{marker}}}{extra},\"dependsOn\":{deps}}}";
    static string At(string segment, string end, double distance) => $"{{\"segment\":\"{segment}\",\"end\":\"{end}\",\"distance\":{distance.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}";
    static string Placed(string id, string extra = "") => $"\"{id}\":{{{Target()},{FixedPlacement(new[] { 1025.0, 1, 2 })}{extra},\"dependsOn\":[]}}";
    static (FakePadWorld world, FakeMarker pad, FakeMarker rear, CrossingPadScene scene) Setup() {
        var world = new FakePadWorld(); world.Segments["Sj7c"] = new List<double> { 400 };
        var pad = new FakeMarker { Id = "Mg74", Segment = "Sj7c", End = "a", Distance = 185.9477 };
        var rear = new FakeMarker { Id = "Mrr1", Segment = "Sj7c", End = "a", Distance = 210, Position = new double[] { 45, 1, 2 } };
        world.Objects[PadPath] = new List<object> { pad }; world.Objects[RearPath] = new List<object> { rear };
        foreach (var m in new[] { pad, rear }) { world.Load(m); world.Relative(m); world.Generated(m); }
        world.Mutations = 0; return (world, pad, rear, new CrossingPadScene(world, Capability.Unchecked));
    }
    static (FakePadWorld world, FakeMarker pad, FakeMarker rear, PatchEditingSession session, NativeMapEditor mapEditor, Store store) Session(string patch = null) {
        var (world, pad, rear, scene) = Setup();
        var store = new Store { Patch = patch }; var mapEditor = new NativeMapEditor(); var engine = new PatchEngine(scene);
        if (patch != null) Assert(engine.Apply(patch).Outcomes.Values.All(o => o.Applied), "Saved patch applies");
        var session = new PatchEditingSession(engine, mapEditor, store); mapEditor.Session = session;
        return (world, pad, rear, session, mapEditor, store);
    }
    static Newtonsoft.Json.Linq.JObject Only(PatchEditingSession session) => (Newtonsoft.Json.Linq.JObject)Newtonsoft.Json.Linq.JObject.Parse(session.ScenePatchFileText)["modifications"].Single().First;
    static string Entry(FakeMarkerWorld world, FakeMarker marker) {
        var entries = world.Registrations(marker);
        if (entries.Count != 1) return entries.Count + " entries";
        var e = entries[0]; return $"{e.Bucket}|{e.Location.End}|{e.Location.Distance.ToString(System.Globalization.CultureInfo.InvariantCulture)}" + (e.HoldsMarker ? "" : "|foreign");
    }
    static string Mesh(FakePadWorld world, FakeMarker pad) => world.Geometry(pad).Signature ?? "none";

    public static void Run() {
        GroundMaskTests.HeldMaskFollowsItsHolder("Crossing pad", masks => { var (world, pad, _, _) = Setup(); return (pad, new CrossingPadScene(world, Capability.Unchecked, masks)); }, Doc(Placed("move-pad")));
        RebindRegeneratesGeometry();
        DragRebuildsOnlyForANewLocationOncePerFrame();
        CancelRestoresTheCapturedMeshAndReleaseBindsTheLatestPoint();
        AFileLengthRebuildsOnlyItsPad();
        AnEditedLengthSurvivesSaveAndClearsIndependently();
        RepetitionAndReplacementConverge();
        ASavedMeshUnderThePadContainerIsOutput();
        UnknownGeneratedSourceIsRegeneratedOnce();
        UnresolvedInputsChangeNothing();
        DetachIsRefusedBeforeMutation();
        AnEndBBindingIsStoredFromEndA();
        AFileBindingFromEndBBuildsThePadAtTheSameTrackPoint();
        PlacementAndActivityKeepTheBinding();
        PadsComposeWithGenericMarkers();
        PreflightRefusalChangesNothing();
        GenerationFailureRestoresCapturedState();
        IncompleteCleanupGuardsRetry();
        EditingRebindUndoRedoAndRemoval();
        SaveAndReloadReproduceThePadOnce();
        CullingTogglesKeepTheInspectedPadFresh();
        SavedPadBindingsRegenerateWithoutPlacement();
        EditedPadsRegenerateWhenTheirCurvesChange();
        InspectChooseAndFollowAPad();
        CurveChangesAndRemovalRegenerateFromTheCurrentTrack();
        PlacementUpdatesOfAHeldPadDoNoSceneWideWork();
        Console.WriteLine("PASS: crossing-pad rebinding with regenerated geometry and culling");
    }

    static void SavedPadBindingsRegenerateWithoutPlacement() {
        var binding = Binding("bind", At("Sj7c", "a", 186.9477));
        foreach (var modification in new[] { binding, binding.Replace(",\"structure\":\"crossing-pad-v1\"", "") }) {
            var (world, pad, rear, session, _, _) = Session(Doc(modification));
            Assert(session.HasTrackUpdates && !session.HasTrackFollowing, "Saved pad binding requests track reconciliation");
            Assert(!session.ReconcileTrackFollowing().Any() && Mesh(world, pad) == Rebound, "Pad ready for reconciliation");
            world.Shapes["Sj7c"] = "restored-curve"; Assert(!session.ReconcileTrackFollowing().Any(), "Curve change waits until next check");
            world.FailGenerate = true;
            var failure = session.ReconcileTrackFollowing().Single().Value;
            Assert(!failure.Applied && failure.Failure == FailureKind.Restored && Mesh(world, pad) == Rebound, "Failed rebuild preserves original mesh");
            Assert(session.ReconcileTrackFollowing().Single().Value.Applied && Mesh(world, pad) == Rebound + "~restored-curve", "Later check rebuilds after recovery");
            Assert(Mesh(world, rear) == "Sj7c|a|210@1045", "Unedited pad keeps its mesh");
        }
    }

    static void DragRebuildsOnlyForANewLocationOncePerFrame() {
        var (world, pad, rear, _) = Setup();
        var drag = new PadBindingGesture(Loc(185.9477), () => world.Preview(pad));
        drag.Move(Loc(185.948)); drag.PreviewFrame(1); Assert(world.Generations == 0, "Stationary drag skips rebuild");
        drag.Move(Loc(186.9477)); drag.PreviewFrame(2);
        Assert(Mesh(world, pad) == Rebound && world.Generations == 1 && Entry(world, pad) == "Sj7c|a|185.9477", "Preview rebuilds mesh without committing binding");
        drag.Move(Loc(188)); drag.PreviewFrame(2); Assert(Mesh(world, pad) == Rebound && world.Generations == 1, "Same-frame second move waits");
        drag.PreviewFrame(3); drag.PreviewFrame(4);
        Assert(Mesh(world, pad) == "Sj7c|a|188@1020" && world.Generations == 2 && Mesh(world, rear) == "Sj7c|a|210@1045", "Next frame rebuilds latest location; idle frame skips work");
    }

    static void CancelRestoresTheCapturedMeshAndReleaseBindsTheLatestPoint() {
        var (world, pad, _, session, editor, _) = Session();
        var start = Loc(185.9477); var before = session.ScenePatchFileText; world.Shapes["Sj7c"] = "curved";
        PadBindingGesture BeginWithPreview() {
            var drag = new PadBindingGesture(start, () => world.Preview(pad));
            drag.Move(Loc(188)); drag.PreviewFrame(1); Assert(Mesh(world, pad) == "Sj7c|a|188@1020~curved", "Drag previews with current curves"); return drag;
        }
        BeginWithPreview().Cancel();
        Assert(Mesh(world, pad) == Baseline && Entry(world, pad) == "Sj7c|a|185.9477" && session.ScenePatchFileText == before && !editor.CanUndo, "Cancel restores mesh, binding, file and history");
        var completed = BeginWithPreview(); completed.Move(Loc(190));
        var released = completed.Complete(); var fields = new[] { "Sj7c", "a", "188" };
        Outcome outcome = null;
        CommandBand.ReleasePad(fields, null, start, released, () => outcome = session.Bind(Pad, AtLoc(Double.Parse(fields[2], System.Globalization.CultureInfo.InvariantCulture), fields[0], fields[1])));
        Assert(outcome?.Applied == true && Entry(world, pad) == "Sj7c|a|190" && Mesh(world, pad) == "Sj7c|a|190@1020~curved" && editor.UndoGroups.Count == 1, "Release binds latest point");
        editor.Undo(); Assert(Entry(world, pad) == "Sj7c|a|185.9477" && session.ScenePatchFileText == before, "Undo restores binding and file");
    }

    static void RebindRegeneratesGeometry() {
        var (world, pad, rear, scene) = Setup(); Assert(Mesh(world, pad) == Baseline, "Baseline mesh: " + Mesh(world, pad));
        var result = new PatchEngine(scene).Apply(Doc(Binding("rebind-pad", At("Sj7c", "a", 186.9477))));
        Assert(result.Error == null && result.Outcomes["rebind-pad"].Applied && Entry(world, pad) == "Sj7c|a|186.9477" && Mesh(world, pad) == Rebound, "Rebind updates registration and mesh");
        Assert(world.Geometry(pad).CullingAligned && pad.Position[0] == 20 && Mesh(world, rear) == "Sj7c|a|210@1045" && Entry(world, rear) == "Sj7c|a|210", "Culling aligns and rear pad untouched");
    }

    static void RepetitionAndReplacementConverge() {
        var (world, pad, rear, scene) = Setup(); var engine = new PatchEngine(scene);
        engine.Apply(Doc(Binding("rebind", At("Sj7c", "a", 186.9477)))); var generations = world.Generations;
        var again = engine.Apply(Doc(Binding("rebind", At("Sj7c", "a", 186.9477)))).Outcomes["rebind"];
        Assert(again.Applied && world.Generations == generations && Mesh(world, pad) == Rebound && Entry(world, pad) == "Sj7c|a|186.9477", "Repeat apply is idempotent");
        Assert(ApplyOne(scene, Binding("rebind", At("Nnew", "a", 115))).Applied && Entry(world, pad) == "Nnew|a|115" && Mesh(world, pad) == "Nnew|a|115@1020"
            && !world.Buckets["Sj7c"].ContainsKey("Mg74") && Entry(world, rear) == "Sj7c|a|210", "Segment change regenerates and releases old bucket");
        (world, pad, rear, scene) = Setup(); foreach (var b in world.Buckets.Values) b.Remove("Mg74");
        pad.Segment = "Smissing"; world.Generated(pad); Assert(Mesh(world, pad) == "none", "Broken binding has no mesh");
        Assert(ApplyOne(scene, Binding("repair", At("Sj7c", "a", 185.9477)), "repair").Applied && Entry(world, pad) == "Sj7c|a|185.9477" && Mesh(world, pad) == Baseline, "Broken binding is repaired");
    }

    static void ASavedMeshUnderThePadContainerIsOutput() {
        HierarchyComponent Component(string label, bool createdAtRuntime, bool belowContainer) => new HierarchyComponent(label, null, HierarchyDependencies.IsOutput(createdAtRuntime, belowContainer));
        var before = new[] { Component("pad [Track.TrackMarker]", false, false), Component("pad [Track.TrackCurveMeshBuilder]", false, false), Component("pad/Curve Mesh [UnityEngine.MeshFilter]", false, true), Component("pad/Curve Mesh [UnityEngine.MeshRenderer]", false, true) };
        var after = new[] { Component("pad [Track.TrackMarker]", false, false), Component("pad [Track.TrackCurveMeshBuilder]", false, false), Component("pad/Curve Mesh [UnityEngine.MeshFilter]", true, true), Component("pad/Curve Mesh [UnityEngine.MeshRenderer]", true, true) };
        var never = new[] { Component("pad [Track.TrackMarker]", false, false), Component("pad [Track.TrackCurveMeshBuilder]", false, false) };
        var lines = HierarchyDependencies.Describe(true, before).ToArray();
        Assert(lines.SequenceEqual(HierarchyDependencies.Describe(true, after)) && lines.SequenceEqual(HierarchyDependencies.Describe(true, never)) && !lines.Any(l => l.Contains("Curve Mesh")) && lines.Length == 3 && !HierarchyDependencies.IsOutput(false, false), "Mesh output rules hold");
        var parents = new Dictionary<string, string> { ["crossing/Sign-Crossing0 (1)"] = "crossing", ["crossing/Crossing Pad"] = "crossing", ["crossing/Crossing Pad/Curve Mesh"] = "crossing/Crossing Pad", ["crossing"] = null };
        string Up(string node) => parents.TryGetValue(node, out var up) ? up : null; var padContainers = new[] { "crossing/Crossing Pad" };
        Assert(HierarchyDependencies.BelowContainer("crossing/Crossing Pad/Curve Mesh", padContainers, Up) && !HierarchyDependencies.BelowContainer("crossing/Crossing Pad", padContainers, Up)
            && !HierarchyDependencies.BelowContainer("crossing/Sign-Crossing0 (1)", padContainers, Up) && !HierarchyDependencies.BelowContainer("crossing/Crossing Pad/Curve Mesh", new string[0], Up), "Container output rules hold");
        HierarchyComponent Held(string path, string type, bool createdAtRuntime) => new HierarchyComponent(path + " [" + type + "]", null, HierarchyDependencies.IsOutput(createdAtRuntime, HierarchyDependencies.BelowContainer(path, padContainers, Up)));
        HierarchyComponent[] Crossing(bool generated) => new[] { Held("crossing/Sign-Crossing0 (1)", "Helpers.Culling.SimpleCuller", false), Held("crossing/Crossing Pad", "Track.TrackMarker", false), Held("crossing/Crossing Pad/Curve Mesh", "UnityEngine.MeshFilter", generated) };
        string[] Authored(HierarchyComponent[] all) => HierarchyDependencies.Describe(false, all.Where(c => !c.Generated)).ToArray();
        Assert(Authored(Crossing(false)).SequenceEqual(Authored(Crossing(true))) && !Authored(Crossing(true)).Any(l => l.Contains("Curve Mesh")), "Crossing object dependency lines exclude pad mesh");
    }

    static void UnknownGeneratedSourceIsRegeneratedOnce() {
        var (world, pad, rear, scene) = Setup(); var engine = new PatchEngine(scene);
        Assert(engine.Apply(Doc(Binding("same", At("Sj7c", "a", 185.9477)))).Outcomes["same"].Applied && world.Generations == 1 && Mesh(world, pad) == Baseline, "Unknown source regenerates once");
        Assert(engine.Apply(Doc(Binding("same", At("Sj7c", "a", 185.9477)))).Outcomes["same"].Applied && world.Generations == 1 && world.Geometry(rear).Source == null, "Repeat skips regeneration and rear stays native");
    }

    static void UnresolvedInputsChangeNothing() {
        foreach (var marker in new[] { At("Smissing", "a", 1), At("Sdup", "a", 1), At("Sj7c", "a", 500), At("Sj7c", "c", 1), At("Sj7c", "a", -1), "{\"segment\":\"\",\"end\":\"a\",\"distance\":1}", "{\"segment\":\"Sj7c\",\"end\":\"a\",\"distance\":1,\"offset\":2}" }) {
            var (world, pad, rear, scene) = Setup(); world.Segments["Sdup"] = new List<double> { 50, 50 };
            var result = new PatchEngine(scene).Apply(Doc(Binding("rebind", marker) + "," + Binding("keep", At("Sj7c", "a", 211), RearPath)));
            var outcome = result.Outcomes["rebind"];
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && Entry(world, pad) == "Sj7c|a|185.9477" && Mesh(world, pad) == Baseline && world.Geometry(pad).Source == null, "Invalid marker refused: " + marker);
            Assert(result.Outcomes["keep"].Applied && Mesh(world, rear) == "Sj7c|a|211@1045", "Independent rebind still applies");
        }
        foreach (var (path, prefix) in new[] { ("World/Roads Wilmot/Missing Pad", PatchEngine.TargetMissing), ("Ambiguous", PatchEngine.TargetAmbiguous) }) {
            var (world, pad, rear, scene) = Setup(); world.Objects["Ambiguous"] = new List<object> { pad, rear };
            var outcome = ApplyOne(scene, Binding("rebind", At("Sj7c", "a", 186), path));
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && outcome.Error.StartsWith(prefix, StringComparison.Ordinal) && world.Mutations == 0 && Mesh(world, pad) == Baseline && Mesh(world, rear) == "Sj7c|a|210@1045", "Unresolved target refused: " + path);
        }
        var (w, p, r, s) = Setup();
        var mismatch = new PatchEngine(s).Apply(DocFor("other", Binding("rebind", At("Sj7c", "a", 186.9477))));
        Assert(mismatch.Error != null && mismatch.Outcomes.Count == 0 && w.Mutations == 0 && Mesh(w, p) == Baseline, "Map mismatch rejects file");
        var depResult = new PatchEngine(s).Apply(Doc(Binding("dependent", At("Sj7c", "a", 212), RearPath, "[\"base\"]") + "," + Binding("base", At("Smissing", "a", 1))));
        Assert(!depResult.Outcomes["dependent"].Applied && depResult.Outcomes["dependent"].Failure == FailureKind.DependencyFailed && Mesh(w, r) == "Sj7c|a|210@1045", "Failed prerequisite isolates dependent");
        depResult = new PatchEngine(s).Apply(Doc(Binding("dependent", At("Sj7c", "a", 212), RearPath, "[\"base\"]") + "," + Binding("base", At("Sj7c", "a", 186.9477))));
        Assert(depResult.Outcomes["dependent"].Applied && Mesh(w, r) == "Sj7c|a|212@1045" && Mesh(w, p) == Rebound, "Dependencies resolve regardless of order");
    }

    static void DetachIsRefusedBeforeMutation() {
        var (world, pad, _, scene) = Setup(); var outcome = ApplyOne(scene, Binding("detach", "{\"detach\":true}"), "detach");
        Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && world.Mutations == 0 && Entry(world, pad) == "Sj7c|a|185.9477" && Mesh(world, pad) == Baseline && pad.Active, "Pad detach refused without mutation");
    }

    static void AFileLengthRebuildsOnlyItsPad() {
        var (world, pad, rear, scene) = Setup(); var rearBefore = Mesh(world, rear); world.Shapes["Sj7c"] = "curve";
        Assert(ApplyOne(scene, "\"lengthen\":{" + Target() + ",\"padLength\":30,\"dependsOn\":[]}", "lengthen").Applied
            && Mesh(world, pad) == Baseline + "~curve/30" && Mesh(world, rear) == rearBefore && Entry(world, pad) == "Sj7c|a|185.9477", "Only target pad rebuilds with new length");
    }

    static void AnEditedLengthSurvivesSaveAndClearsIndependently() {
        var (world, pad, _, session, editor, store) = Session();
        Assert(!session.SetPadLength(Pad, 0).Applied && !session.SetPadLength(Pad, Double.PositiveInfinity).Applied && Mesh(world, pad) == Baseline, "Invalid length refused");
        world.FailGenerate = true;
        Assert(!session.SetPadLength(Pad, 30).Applied && Mesh(world, pad) == Baseline && editor.UndoGroups.Count == 0, "Failed length edit restores without Undo entry");
        Assert(session.SetPadLength(Pad, 30).Applied && Mesh(world, pad) == Baseline + "/30" && session.SetPadLength(Pad, 12.5).Applied && Mesh(world, pad) == Baseline + "/12.5", "SetPadLength rebuilds pad");
        Assert(session.Bind(Pad, AtLoc(186.9477)).Applied && Mesh(world, pad) == Rebound + "/12.5" && editor.Save() == null && (double)Only(session)["padLength"] == 12.5, "Rebind preserves and Save writes length");
        var (fresh, freshPad, _, reopened, freshEditor, freshStore) = Session(store.Patch);
        Assert(Mesh(fresh, freshPad) == Rebound + "/12.5" && reopened.SetPadLength(Pad, null).Applied && Mesh(fresh, freshPad) == Rebound, "Reload applies and clear restores default");
        freshEditor.Undo(); Assert(Mesh(fresh, freshPad) == Rebound + "/12.5", "Undo restores length");
        freshEditor.Redo(); Assert(Mesh(fresh, freshPad) == Rebound && freshEditor.Save() == null && !freshStore.Patch.Contains("\"padLength\""), "Redo and Save drop cleared length");
    }

    static void AnEndBBindingIsStoredFromEndA() {
        var (world, pad, _, session, _, _) = Session();
        Assert(session.Bind(Pad, AtLoc(30, "Sj7c", "b")).Applied && Entry(world, pad) == "Sj7c|a|370" && Mesh(world, pad) == "Sj7c|a|370@1020", "End b stored and built from end a");
        var item = Only(session); Assert((string)item["relationships"]["trackMarker"]["end"] == "a" && (double)item["relationships"]["trackMarker"]["distance"] == 370, "File stores end a");
        Assert(session.Bind(Pad, AtLoc(12)).Applied && Entry(world, pad) == "Sj7c|a|12", "End a stored as entered");
        foreach (var bad in new[] { Loc(500, "Sj7c", "b"), Loc(5, "Smissing", "b") }) {
            var refused = session.Bind(Pad, MarkerBinding.At(bad));
            Assert(!refused.Applied && refused.Failure == FailureKind.Refused, "Invalid end-b location refused: " + bad);
        }
    }

    static void AFileBindingFromEndBBuildsThePadAtTheSameTrackPoint() {
        var (world, pad, _, scene) = Setup();
        var capabilities = new SceneCapabilities(() => new[] { "map" }); capabilities.Add(scene);
        var engine = new PatchEngine(capabilities); var patch = Doc(Binding("rebind", At("Sj7c", "b", 30)));
        Assert(engine.Apply(patch).Outcomes["rebind"].Applied && Entry(world, pad) == "Sj7c|a|370" && Mesh(world, pad) == "Sj7c|a|370@1020", "End b file binding builds at end a");
        var generations = world.Generations;
        Assert(engine.Apply(patch).Outcomes["rebind"].Applied && world.Generations == generations, "Reapply skips rebuild");
        var session = new PatchEditingSession(engine, new NativeMapEditor(), new Store { Patch = patch });
        Assert(session.Recheck(Pad).Applied && Entry(world, pad) == "Sj7c|a|370" && world.Generations == generations, "Recheck accepts end a equivalence without rebuild");
    }

    static void PlacementAndActivityKeepTheBinding() {
        var (world, pad, _, scene) = Setup();
        Assert(ApplyOne(scene, Placed("move"), "move").Applied && pad.Position[0] == 25 && Entry(world, pad) == "Sj7c|a|185.9477" && Mesh(world, pad) == "Sj7c|a|185.9477@1025", "Placement keeps binding and updates mesh");
        (world, pad, _, scene) = Setup();
        Assert(ApplyOne(scene, $"\"off\":{{{Target()},\"active\":false,\"dependsOn\":[]}}", "off").Applied && !pad.Active && world.Registrations(pad).Count == 0 && pad.Segment == "Sj7c", "Disable unregisters while keeping binding");
        Assert(ApplyOne(scene, Binding("on", At("Sj7c", "a", 186.9477), extra: ",\"active\":true"), "on").Applied && pad.Active && Entry(world, pad) == "Sj7c|a|186.9477" && Mesh(world, pad) == Rebound, "Enable with rebind activates and rebuilds");
    }

    static void PadsComposeWithGenericMarkers() {
        var (world, pad, rear, pads) = Setup(); var markerWorld = new FakeMarkerWorld();
        var sign = new FakeMarker { Id = "Mi4f", Segment = "S9sc", End = "a", Distance = 225.6681 };
        markerWorld.Objects["World/Large Scenery/Ela/Signs/Station Sign (1)"] = new List<object> { sign }; markerWorld.Load(sign); markerWorld.Relative(sign);
        var capabilities = new SceneCapabilities(() => new[] { "map" }); capabilities.Add(new TrackMarkerScene(markerWorld, Capability.Unchecked)); capabilities.Add(pads);
        var signBinding = "\"sign\":{\"target\":{\"scene\":\"BushnellWhittier\",\"path\":\"World/Large Scenery/Ela/Signs/Station Sign (1)\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"relationships\":{\"trackMarker\":{\"segment\":\"Nnew\",\"end\":\"b\",\"distance\":2}},\"dependsOn\":[]}";
        var wrongStructure = Binding("as-marker", At("Sj7c", "a", 190), RearPath).Replace("crossing-pad-v1", "track-marker-v1");
        var result = new PatchEngine(capabilities).Apply(Doc(signBinding + "," + Binding("pad", At("Sj7c", "a", 186.9477)) + "," + wrongStructure));
        Assert(result.Outcomes["sign"].Applied && result.Outcomes["pad"].Applied && Mesh(world, pad) == Rebound && sign.Segment == "Nnew" && Entry(markerWorld, sign) == "Nnew|b|2"
            && !result.Outcomes["as-marker"].Applied && Mesh(world, rear) == "Sj7c|a|210@1045", "Capabilities isolate pad, generic marker, and wrong structure");
        var incompatible = new SceneCapabilities(() => new[] { "map" });
        incompatible.Add(new TrackMarkerScene(markerWorld, Capability.Unchecked)); incompatible.AddUnavailable(CrossingPadScene.Structure, "pad builder missing");
        var isolated = new PatchEngine(incompatible).Apply(Doc(Binding("pad", At("Sj7c", "a", 186)) + "," + signBinding.Replace("\"distance\":2", "\"distance\":3")));
        Assert(!isolated.Outcomes["pad"].Applied && isolated.Outcomes["pad"].Failure == FailureKind.Refused && isolated.Outcomes["sign"].Applied, "Unavailable pad capability fails only pad edits");
    }

    static void PreflightRefusalChangesNothing() {
        foreach (var setup in new Action<FakePadWorld, FakeMarker, FakeMarker>[] {
            (_, p, _) => p.Pattern = "Another component consumes this marker's location changes",
            (w, _, r) => w.Buckets["Sj7c"]["Mg74"] = ("a", 1, r),
            (w, p, _) => w.Owners.Add(new FakeOwner { Name = "Consumer", Fields = { new ReferenceField("marker", true, () => p) } })
        }) {
            var (world, pad, rear, scene) = Setup(); setup(world, pad, rear);
            var before = Entry(world, pad);
            var outcome = ApplyOne(scene, Binding("rebind", At("Sj7c", "a", 186.9477)));
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && world.Mutations == 0 && Mesh(world, pad) == Baseline && Entry(world, pad) == before, "Preflight refusal leaves marker and mesh unchanged");
        }
    }

    static void GenerationFailureRestoresCapturedState() {
        foreach (var inject in new Action<FakePadWorld>[] { w => w.FailGenerate = true, w => w.EmptyGenerate = true, w => w.ThrowAfterLocation = true }) {
            var (world, pad, rear, scene) = Setup(); var engine = new PatchEngine(scene);
            engine.Apply(Doc(Binding("rear", At("Sj7c", "a", 212), RearPath))); inject(world);
            var outcome = engine.Apply(Doc(Binding("rebind", At("Sj7c", "a", 186.9477)))).Outcomes["rebind"];
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Restored && Entry(world, pad) == "Sj7c|a|185.9477" && pad.Distance == 185.9477 && Mesh(world, pad) == Baseline && world.Geometry(pad).CullingAligned && Mesh(world, rear) == "Sj7c|a|212@1045", "Failure restores captured pad state without breaking rear");
            var mutations = world.Mutations;
            var retry = engine.Apply(Doc(Binding("rebind", At("Sj7c", "a", 186.9477)))).Outcomes["rebind"];
            Assert(!retry.Applied && retry.Failure == FailureKind.AlreadyFailed && world.Mutations == mutations, "Failed operation is not retried in same load");
        }
    }

    static void IncompleteCleanupGuardsRetry() {
        var (world, pad, _, scene) = Setup(); world.StaleCulling = true; var engine = new PatchEngine(scene);
        var outcome = engine.Apply(Doc(Binding("rebind", At("Sj7c", "a", 186.9477)))).Outcomes["rebind"];
        Assert(!outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup && outcome.Remaining.Count > 0, "Incomplete culling cleanup reported");
        world.StaleCulling = false; var mutations = world.Mutations;
        var retry = engine.Apply(Doc(Binding("another", At("Sj7c", "a", 187)))).Outcomes["another"];
        Assert(!retry.Applied && retry.Failure == FailureKind.Blocked && world.Mutations == mutations, "Retry on unverified pad is blocked");
        (world, pad, _, scene) = Setup(); world.FailRestoreLocation = true; world.Segments["Sjdl"] = new List<double> { 400 };
        pad.Segment = "Sjdl"; foreach (var b in world.Buckets.Values) b.Remove("Mg74"); world.Load(pad); world.Generated(pad); world.FailGenerate = true;
        outcome = ApplyOne(scene, Binding("rebind", At("Sj7c", "a", 186.9477)));
        Assert(!outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup && outcome.Remaining.Count > 0, "Failed binding restore reported as incomplete cleanup");
    }

    static void EditingRebindUndoRedoAndRemoval() {
        var (world, pad, rear, session, mapEditor, _) = Session(); var before = session.ScenePatchFileText;
        var detach = session.Bind(Pad, MarkerBinding.Detached);
        Assert(!detach.Applied && detach.Failure == FailureKind.Refused && mapEditor.UndoGroups.Count == 0 && session.ScenePatchFileText == before && world.Mutations == 0, "Session pad detach refused without history");
        Assert(session.Bind(Pad, AtLoc(186.9477)).Applied && Entry(world, pad) == "Sj7c|a|186.9477" && Mesh(world, pad) == Rebound && pad.Position[0] == 20, "Session rebind regenerates mesh");
        var item = Only(session);
        Assert((string)item["target"]["structure"] == "crossing-pad-v1" && (double)item["relationships"]["trackMarker"]["distance"] == 186.9477 && item["placement"] == null && session.MinimumPatcherVersion == "0.5.0", "File stores pad binding and version");
        Assert(session.Bind(Pad, AtLoc(8, "Nnew")).Applied && Mesh(world, pad) == "Nnew|a|8@1020", "Replacement regenerates");
        mapEditor.Undo(); Assert(Entry(world, pad) == "Sj7c|a|186.9477" && Mesh(world, pad) == Rebound, "Undo restores prior binding");
        mapEditor.Undo(); Assert(Entry(world, pad) == "Sj7c|a|185.9477" && Mesh(world, pad) == Baseline && session.ScenePatchFileText.Contains("\"modifications\": {}"), "Undo restores native binding");
        mapEditor.Redo(); mapEditor.Redo(); Assert(Entry(world, pad) == "Nnew|a|8" && Mesh(world, pad) == "Nnew|a|8@1020", "Redo reapplies both rebindings");
        Assert(session.Edit(Pad, new Placement(new[] { 1030.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }), null).Applied && Mesh(world, pad) == "Nnew|a|8@1030" && Entry(world, pad) == "Nnew|a|8", "Placement edit keeps binding");
        Assert(session.Bind(Pad, null).Applied && Entry(world, pad) == "Sj7c|a|185.9477" && Mesh(world, pad) == "Sj7c|a|185.9477@1030", "Clear binding restores native binding");
        mapEditor.Undo(); Assert(Mesh(world, pad) == "Nnew|a|8@1030", "Undo restores cleared binding");
        Assert(session.Remove(Pad).Applied && Entry(world, pad) == "Sj7c|a|185.9477" && pad.Position[0] == 20 && Mesh(world, pad) == Baseline, "Remove restores underlying state");
        mapEditor.Undo(); Assert(Entry(world, pad) == "Nnew|a|8" && Mesh(world, pad) == "Nnew|a|8@1030" && Mesh(world, rear) == "Sj7c|a|210@1045" && Entry(world, rear) == "Sj7c|a|210", "Undo restores removal while rear stays untouched");
        (world, pad, rear, session, mapEditor, _) = Session(); before = session.ScenePatchFileText; world.FailGenerate = true;
        var failed = session.Bind(Pad, AtLoc(186.9477));
        Assert(!failed.Applied && failed.Failure == FailureKind.Restored && Mesh(world, pad) == Baseline && Entry(world, pad) == "Sj7c|a|185.9477" && session.ScenePatchFileText == before && mapEditor.UndoGroups.Count == 0, "Failed session rebind restores state");
        world.StaleCulling = true; failed = session.Bind(Pad, AtLoc(186.9477));
        Assert(!failed.Applied && failed.Failure == FailureKind.IncompleteCleanup, "Incomplete session cleanup reported");
        world.StaleCulling = false; Assert(session.Bind(Pad, AtLoc(187)).Failure == FailureKind.Blocked, "Unverified pad blocks edit");
        world.Generate(pad); Assert(session.Recheck(Pad).Applied && session.Bind(Pad, AtLoc(187)).Applied && Mesh(world, pad) == "Sj7c|a|187@1020", "Recheck unblocks pad");
    }

    static void SaveAndReloadReproduceThePadOnce() {
        var (world, _, rear, session, mapEditor, store) = Session();
        session.Bind(Pad, AtLoc(186.9477)); session.Bind(Rear, AtLoc(3.5, "Nnew", "b"));
        Assert(Entry(world, rear) == "Nnew|a|116.5" && mapEditor.Save() == null && store.Info.Contains("crankyant/scene-patcher >=0.5.0"), "Save records end-a location and version dependency");
        var (fresh, freshPad, freshRear, freshScene) = Setup(); var engine = new PatchEngine(freshScene);
        Assert(engine.Apply(store.Patch).Outcomes.Values.All(o => o.Applied) && Mesh(fresh, freshPad) == Rebound && Mesh(fresh, freshRear) == "Nnew|a|116.5@1045", "Reload reproduces bindings and meshes");
        var generations = fresh.Generations; engine.Apply(store.Patch);
        Assert(fresh.Generations == generations && Entry(fresh, freshPad) == "Sj7c|a|186.9477" && fresh.Buckets.Values.Sum(b => b.Count) == 2, "Repeat load does not duplicate");
        var (w2, p2, _, reopened, _, _) = Session(store.Patch);
        Assert(reopened.Blocked == null && reopened.Bind(Pad, AtLoc(185.9477)).Applied && Mesh(w2, p2) == Baseline, "Reopened session edits saved file");
    }

    static void CullingTogglesKeepTheInspectedPadFresh() {
        var (world, pad, rear, pads) = Setup(); var inspection = new FakePadInspection(world);
        var capabilities = new SceneCapabilities(() => world.MapIds, inspection); capabilities.Add(pads);
        var mapEditor = new NativeMapEditor(); var session = new PatchEditingSession(new PatchEngine(capabilities), mapEditor, new Store()); mapEditor.Session = session;
        var inventory = new SceneInventory(capabilities); inventory.Refresh();
        var pinned = inventory.Pin(inventory.Entries.Single(e => ReferenceEquals(e.Handle, pad)));
        world.Visible[pad] = false; world.Visible[rear] = false;
        inventory.CheckFreshness(); Assert(!inventory.IsStale, "Culling toggle keeps inventory fresh");
        world.Generate(rear); inventory.CheckFreshness(); Assert(!inventory.IsStale, "Regeneration at same location keeps inventory fresh");
        Assert(session.Bind(Pad, AtLoc(186.9477), pinned).Applied && Mesh(world, pad) == Rebound, "Pinned edit applies after culling toggle");
        inventory.CheckFreshness(); Assert(inventory.IsStale && !session.Bind(Pad, AtLoc(187), pinned).Applied && Mesh(world, pad) == Rebound, "Marker change makes inspection stale");
        inspection.DescribeAsPad = false; inventory.Refresh(); world.Visible[pad] = true;
        inventory.CheckFreshness(); Assert(inventory.IsStale, "Non-pad control marks culling toggle stale");
    }

    static (FakePadWorld world, FakeMarker pad, FakeMarker rear, SceneCapabilities capabilities, FakeTrackPoses tracks, PatchEditingSession session, NativeMapEditor mapEditor) TrackSession(bool withInspection = false, bool available = true, bool tokenUnavailable = false) {
        var (world, pad, rear, pads) = Setup(); world.TokenUnavailable = tokenUnavailable;
        var capabilities = new SceneCapabilities(() => world.MapIds, withInspection ? new FakePadInspection(world) : null);
        if (available) capabilities.Add(pads); else capabilities.AddUnavailable(CrossingPadScene.Structure, "Object reference not set to an instance of an object");
        var tracks = new FakeTrackPoses { Poses = { ["Sj7c|a|185.9477"] = new TrackPose(new double[] { 1020, 1, 2 }, new double[] { 0, 0, 0, 1 }) } };
        capabilities.Tracks = tracks;
        var mapEditor = new NativeMapEditor(); var session = new PatchEditingSession(new PatchEngine(capabilities), mapEditor, new Store()); mapEditor.Session = session;
        return (world, pad, rear, capabilities, tracks, session, mapEditor);
    }

    static void EditedPadsRegenerateWhenTheirCurvesChange() {
        var (world, pad, rear, _, _, session, mapEditor) = TrackSession();
        Assert(session.Bind(Rear, AtLoc(211)).Applied && Mesh(world, rear) == "Sj7c|a|211@1045" && session.HasTrackUpdates && !session.HasTrackFollowing, "Rear pad bound and requests track reconciliation");
        Assert(session.Follow(Pad, TrackAnchor.At(Loc(185.9477))).Applied && pad.Position[0] == 20 && Mesh(world, pad) == Baseline && !session.ReconcileTrackFollowing().Any(), "Pad follows track");
        var savedEdits = session.ScenePatchFileText; var undoCount = mapEditor.UndoGroups.Count;
        var padGen = world.PadGenerations[pad]; var rearGen = world.PadGenerations[rear];
        world.Shapes["Sj7c"] = "longer"; Assert(!session.ReconcileTrackFollowing().Any() && world.PadGenerations[pad] == padGen, "Curve change waits one check");
        var moved = session.ReconcileTrackFollowing();
        Assert(moved.Count == 2 && moved.All(item => item.Value.Applied) && world.PadGenerations[pad] == padGen + 1 && world.PadGenerations[rear] == rearGen + 1
            && Mesh(world, pad) == Baseline + "~longer" && Mesh(world, rear) == "Sj7c|a|211@1045~longer" && !session.ReconcileTrackFollowing().Any(), "Curve change regenerates both pads once");
        world.Shapes.Remove("Sj7c"); Assert(!session.ReconcileTrackFollowing().Any(), "Undone curve waits one check");
        moved = session.ReconcileTrackFollowing();
        Assert(moved.Count == 2 && moved.All(item => item.Value.Applied) && world.PadGenerations[pad] == padGen + 2 && world.PadGenerations[rear] == rearGen + 2
            && Mesh(world, pad) == Baseline && Mesh(world, rear) == "Sj7c|a|211@1045" && !session.ReconcileTrackFollowing().Any(), "Undo of curve change restores meshes");
        padGen = world.PadGenerations[pad]; var lines = 0;
        foreach (var shape in new[] { "drag-1", "drag-2", "drag-3", "drag-3", "drag-3", "drag-3" }) { world.Shapes["Sj7c"] = shape; lines += session.ReconcileTrackFollowing().Count(r => r.Value.Applied); }
        Assert(lines == 2 && world.PadGenerations[pad] == padGen + 1 && world.PadGenerations[rear] == rearGen + 3
            && Mesh(world, pad) == Baseline + "~drag-3" && Mesh(world, rear) == "Sj7c|a|211@1045~drag-3"
            && session.ScenePatchFileText == savedEdits && mapEditor.UndoGroups.Count == undoCount && Entry(world, rear) == "Sj7c|a|211", "Drag regenerates once at final curve without altering file or history");
        int resolutions = world.Resolutions, patterns = world.PatternChecks, builds = world.CurveBuilds, tokens = world.CurveTokens, generations = world.Generations;
        for (var i = 0; i < 8; i++) Assert(!session.ReconcileTrackFollowing().Any(), "Unchanged pad skips follow");
        Assert(world.Resolutions == resolutions && world.PatternChecks == patterns && world.CurveBuilds == builds && world.Generations == generations && world.CurveTokens > tokens, "Unchanged check uses curve token only");
        world.Objects[PadPath] = new List<object>(); Assert(!session.ReconcileTrackFollowing().Any() && world.Resolutions > resolutions, "Unconfirmed target falls back to resolution");
        world.Objects[PadPath] = new List<object> { pad };
    }

    static void InspectChooseAndFollowAPad() {
        foreach (var available in new[] { true, false }) {
            var (world, pad, _, capabilities, _, session, mapEditor) = TrackSession(withInspection: true, available: available);
            var inventory = new SceneInventory(capabilities); inventory.Refresh();
            var selected = inventory.Entries.Single(e => ReferenceEquals(e.Handle, pad));
            var snapTracks = new FakeSnapTracks();
            var segment = new SelectionCandidate(new object(), SelectionIdentity.Graph(SelectionKind.TrackSegment, "Sj7c"), "Track segment Sj7c", "N385-N28g");
            snapTracks.Items.Add(new SnapGeometry(segment, new[] { new double[] { 1020, 1, 2 } }));
            var choice = new PendingSelection(snapTracks, SelectionKind.TrackSegment, "Follow track"); choice.Offer(new[] { segment });
            Assert(choice.Confirm() && choice.Confirmed.Identity.Identifier == "Sj7c", "Segment confirmed");
            var feedback = new EditFeedback(); var anchor = TrackAnchor.At(Loc(185.9477));
            var followed = feedback.Run("follow", "Track following", null, inventory, selected, inspection => session.Follow(selected.Identity, anchor, inspection));
            if (available) {
                Assert(followed && session.FollowingOf(Pad) != null && Mesh(world, pad) == Baseline, "Inspected pad follows confirmed segment");
                for (var i = 0; i < 3; i++) Assert(!session.ReconcileTrackFollowing().Any(), "Held pad is current");
                inventory.Refresh(); var refreshed = inventory.Entries.Single(e => ReferenceEquals(e.Handle, pad));
                Assert(feedback.Run("follow", "Track following", null, inventory, refreshed, inspection => session.Follow(refreshed.Identity, anchor, inspection)), "Refreshed re-follow applies");
            } else {
                Assert(!followed && feedback.Recovery?.Kind == FailureKind.Refused && world.Mutations == 0 && mapEditor.UndoGroups.Count == 0 && Mesh(world, pad) == Baseline, "Unavailable capability refuses follow without mutation");
            }
        }
    }

    static void CurveChangesAndRemovalRegenerateFromTheCurrentTrack() {
        foreach (var tokenUnavailable in new[] { false, true }) {
            var (world, pad, rear, _, tracks, session, _) = TrackSession(tokenUnavailable: tokenUnavailable);
            const string anchor = "Sj7c|a|185.9477"; var unit = new double[] { 0, 0, 0, 1 };
            Assert(session.Follow(Pad, TrackAnchor.At(Loc(185.9477))).Applied && Mesh(world, pad) == Baseline, "Pad follows Sj7c");
            int Settle() { var lines = 0; for (var i = 0; i < 3; i++) lines += session.ReconcileTrackFollowing().Count(r => r.Value.Applied); return lines; }
            world.Shapes["Sj7c"] = "longitudinal"; Assert(Settle() == 1 && Mesh(world, pad) == Baseline + "~longitudinal", "Longitudinal change regenerates once");
            world.Shapes["Sj7c"] = "lateral"; tracks.Poses[anchor] = new TrackPose(new double[] { 1021, 1, 2 }, unit);
            Settle(); Assert(pad.Position[0] == 21 && Mesh(world, pad) == "Sj7c|a|185.9477@1021~lateral", "Lateral move regenerates on current curve");
            world.Shapes["Sj7c"] = "longitudinal"; tracks.Poses[anchor] = new TrackPose(new double[] { 1020, 1, 2 }, unit);
            Settle(); Assert(pad.Position[0] == 20 && Mesh(world, pad) == Baseline + "~longitudinal", "Undo lateral returns longitudinal mesh");
            world.Shapes.Remove("Sj7c"); Assert(Settle() == 1 && Mesh(world, pad) == Baseline, "Undo longitudinal restores baseline mesh once");
            world.Shapes["Sj7c"] = "longitudinal"; Settle(); Assert(Mesh(world, pad) == Baseline + "~longitudinal", "Pad follows edited track");
            world.Shapes.Remove("Sj7c");
            Assert(session.Remove(Pad).Applied && session.FollowingOf(Pad) == null && Mesh(world, pad) == Baseline && pad.Position[0] == 20 && Mesh(world, rear) == "Sj7c|a|210@1045", "Remove regenerates from restored track");
        }
    }

    static void PlacementUpdatesOfAHeldPadDoNoSceneWideWork() {
        var (world, pad, _, _, tracks, session, mapEditor) = TrackSession();
        const string anchor = "Sj7c|a|185.9477"; var unit = new double[] { 0, 0, 0, 1 };
        Assert(session.Follow(Pad, TrackAnchor.At(Loc(185.9477))).Applied, "Pad follows Sj7c"); session.ReconcileTrackFollowing();
        int resolutions = world.Resolutions, patterns = world.PatternChecks, warnings = world.WarningReconciliations, placements = world.PlacementChecks, lines = 0;
        for (var step = 1; step <= 6; step++) {
            world.Shapes["Sj7c"] = "drag-" + step; tracks.Poses[anchor] = new TrackPose(new double[] { 1020 + step * 0.1, 1, 2 }, unit);
            lines += session.ReconcileTrackFollowing().Count(r => r.Value.Applied);
        }
        Assert(lines == 6 && Math.Abs(pad.Position[0] - 20.6) < 1e-9 && Mesh(world, pad) == "Sj7c|a|185.9477@1020.6~drag-6", "Each drag step updates mesh");
        Assert(world.Resolutions == resolutions && world.PatternChecks == patterns && world.WarningReconciliations == warnings && world.PlacementChecks >= placements + 6, "Follow updates skip scene-wide checks");
        pad.Pattern = "Missing script on the pad object"; tracks.Poses[anchor] = new TrackPose(new double[] { 1021, 1, 2 }, unit);
        var refused = session.ReconcileTrackFollowing();
        Assert(refused.Count == 1 && !refused[0].Value.Applied && refused[0].Value.Failure == FailureKind.Refused && Math.Abs(pad.Position[0] - 20.6) < 1e-9, "Broken pattern refuses follow update");
        pad.Pattern = null; Assert(session.ReconcileTrackFollowing().Count(r => r.Value.Applied) == 1 && pad.Position[0] == 21, "Restored pattern follows again");
        warnings = world.WarningReconciliations; Assert(session.Bind(Pad, AtLoc(186)).Applied && world.WarningReconciliations > warnings, "Bind reconciles warnings");
        warnings = world.WarningReconciliations; mapEditor.Undo(); Assert(world.WarningReconciliations > warnings && pad.Distance == 185.9477, "Undo reconciles warnings");
        warnings = world.WarningReconciliations; Assert(session.Remove(Pad).Applied && world.WarningReconciliations > warnings, "Remove reconciles warnings");
    }
}
