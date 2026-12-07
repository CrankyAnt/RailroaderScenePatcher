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
    public int Generations, Resolutions, PatternChecks, CurveBuilds, CurveTokens;
    public readonly Dictionary<FakeMarker, int> PadGenerations = new Dictionary<FakeMarker, int>();
    public readonly Dictionary<string, string> Shapes = new Dictionary<string, string>();
    public readonly Dictionary<FakeMarker, bool> Visible = new Dictionary<FakeMarker, bool>();
    public bool FailGenerate, EmptyGenerate, StaleCulling, TokenUnavailable;
    public override string PatternProblem(object target) { PatternChecks++; return base.PatternProblem(target); }
    public override bool StillIdentifies(object target, TargetIdentity identity) {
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
        AFileRefusesPadPlacementBeforeMutation();
        AnEndBBindingIsStoredFromEndA();
        AFileBindingFromEndBBuildsThePadAtTheSameTrackPoint();
        ActivityKeepsTheBinding();
        PadsComposeWithGenericMarkers();
        PreflightRefusalChangesNothing();
        GenerationFailureRestoresCapturedState();
        EditingRebindUndoRedoAndRemoval();
        CullingTogglesKeepTheInspectedPadFresh();
        SavedPadBindingsRegenerateWithoutPlacement();
        EditedPadsRegenerateWhenTheirCurvesChange();
        CurveChangesAndRemovalRegenerateFromTheCurrentTrack();
        Console.WriteLine("PASS: crossing-pad rebinding with regenerated geometry and culling");
    }

    static void SavedPadBindingsRegenerateWithoutPlacement() {
        var binding = Binding("bind", At("Sj7c", "a", 186.9477));
        foreach (var modification in new[] { binding, binding.Replace(",\"structure\":\"crossing-pad-v1\"", "") }) {
            var (world, pad, rear, session, _, _) = Session(Doc(modification));
            Assert(session.TrackReconciliation.HasTrackUpdates && !session.TrackReconciliation.HasFollowingPlacement, "Saved pad binding requests track reconciliation");
            Assert(!session.TrackReconciliation.Run().Any() && Mesh(world, pad) == Rebound, "Pad ready for reconciliation");
            world.Shapes["Sj7c"] = "restored-curve"; Assert(!session.TrackReconciliation.Run().Any(), "Curve change waits until next check");
            world.FailGenerate = true;
            var failure = session.TrackReconciliation.Run().Single().Value;
            Assert(!failure.Applied && failure.Failure == FailureKind.Restored && Mesh(world, pad) == Rebound, "Failed rebuild preserves original mesh");
            Assert(session.TrackReconciliation.Run().Single().Value.Applied && Mesh(world, pad) == Rebound + "~restored-curve", "Later check rebuilds after recovery");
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
        CommandBand.ReleasePad(fields, null, start, released, () => outcome = session.Settings.Bind(Pad, AtLoc(Double.Parse(fields[2], System.Globalization.CultureInfo.InvariantCulture), fields[0], fields[1])));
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
        string[] Serialized(HierarchyComponent[] all) => HierarchyDependencies.Describe(false, all.Where(c => !c.Generated)).ToArray();
        Assert(Serialized(Crossing(false)).SequenceEqual(Serialized(Crossing(true))) && !Serialized(Crossing(true)).Any(l => l.Contains("Curve Mesh")), "Crossing object dependency lines exclude pad mesh");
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
        foreach (var (path, prefix) in new[] { ("World/Roads Wilmot/Missing Pad", TargetResolution.TargetMissing), ("Ambiguous", TargetResolution.TargetAmbiguous) }) {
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
        Assert(!session.Settings.SetPadLength(Pad, 0).Applied && !session.Settings.SetPadLength(Pad, Double.PositiveInfinity).Applied && Mesh(world, pad) == Baseline, "Invalid length refused");
        world.FailGenerate = true;
        Assert(!session.Settings.SetPadLength(Pad, 30).Applied && Mesh(world, pad) == Baseline && editor.UndoGroups.Count == 0, "Failed length edit restores without Undo entry");
        Assert(session.Settings.SetPadLength(Pad, 30).Applied && Mesh(world, pad) == Baseline + "/30" && session.Settings.SetPadLength(Pad, 12.5).Applied && Mesh(world, pad) == Baseline + "/12.5", "SetPadLength rebuilds pad");
        Assert(session.Settings.Bind(Pad, AtLoc(186.9477)).Applied && Mesh(world, pad) == Rebound + "/12.5" && editor.Save() == null && (double)Only(session)["padLength"] == 12.5, "Rebind preserves and Save writes length");
        var (fresh, freshPad, _, reopened, freshEditor, freshStore) = Session(store.Patch);
        Assert(Mesh(fresh, freshPad) == Rebound + "/12.5" && reopened.Settings.SetPadLength(Pad, null).Applied && Mesh(fresh, freshPad) == Rebound, "Reload applies and clear restores default");
        freshEditor.Undo(); Assert(Mesh(fresh, freshPad) == Rebound + "/12.5", "Undo restores length");
        freshEditor.Redo(); Assert(Mesh(fresh, freshPad) == Rebound && freshEditor.Save() == null && !freshStore.Patch.Contains("\"padLength\""), "Redo and Save drop cleared length");
    }

    static void AnEndBBindingIsStoredFromEndA() {
        var (world, pad, _, session, _, _) = Session();
        Assert(session.Settings.Bind(Pad, AtLoc(30, "Sj7c", "b")).Applied && Entry(world, pad) == "Sj7c|a|370" && Mesh(world, pad) == "Sj7c|a|370@1020", "End b stored and built from end a");
        var item = Only(session); Assert((string)item["relationships"]["trackMarker"]["end"] == "a" && (double)item["relationships"]["trackMarker"]["distance"] == 370, "File stores end a");
        Assert(session.Settings.Bind(Pad, AtLoc(12)).Applied && Entry(world, pad) == "Sj7c|a|12", "End a stored as entered");
        foreach (var bad in new[] { Loc(500, "Sj7c", "b"), Loc(5, "Smissing", "b") }) {
            var refused = session.Settings.Bind(Pad, MarkerBinding.At(bad));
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
        Assert(session.Commits.Recheck(Pad).Applied && Entry(world, pad) == "Sj7c|a|370" && world.Generations == generations, "Recheck accepts end a equivalence without rebuild");
    }

    static void AFileRefusesPadPlacementBeforeMutation() {
        var following = FollowingPlacementJson(TrackLocationAnchor("Sj7c", distance: 190));
        foreach (var placement in new[] { FixedPlacement(new[] { 1025.0, 1, 2 }), following }) {
            foreach (var target in new[] { Target(), Target().Replace(",\"structure\":\"crossing-pad-v1\"", "") }) {
                var (world, pad, rear, scene) = Setup();
                var rejected = $"\"move\":{{{target},{placement},\"active\":false,\"dependsOn\":[]}}";
                var store = new Store { Patch = Doc(rejected + "," + Binding("rear", At("Sj7c", "a", 211), RearPath)) };
                var engine = new PatchEngine(scene);
                var result = engine.Apply(store.Patch);
                var outcome = result.Outcomes["move"];
                Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && outcome.RefusalCode == RefusalCode.PadFollowsTrack, "A file refuses pad placement: " + outcome.Error);
                var session = new PatchEditingSession(engine, new NativeMapEditor(), store);
                Assert(session.Refusal(Pad) != null && session.Refusal(Pad) == outcome.Error, "The editor reports why the pad modification was refused");
                Assert(!session.Commits.Recheck(Pad).Applied && !session.TrackReconciliation.Run().Any(), "Later checks leave the refused entry unapplied");
                Assert(pad.Active && Mesh(world, pad) == Baseline && pad.Position[0] == 20 && Entry(world, pad) == "Sj7c|a|185.9477", "Refusal leaves the entire pad modification unapplied");
                Assert(result.Outcomes["rear"].Applied && Entry(world, rear) == "Sj7c|a|211", "An independent pad modification still applies");
            }
        }
    }

    static void ActivityKeepsTheBinding() {
        var (world, pad, _, scene) = Setup();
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
        var (world, pad, rear, scene) = Setup(); var engine = new PatchEngine(scene);
        engine.Apply(Doc(Binding("rear", At("Sj7c", "a", 212), RearPath))); world.EmptyGenerate = true;
        var outcome = engine.Apply(Doc(Binding("rebind", At("Sj7c", "a", 186.9477)))).Outcomes["rebind"];
        Assert(!outcome.Applied && outcome.Failure == FailureKind.Restored && Entry(world, pad) == "Sj7c|a|185.9477" && Mesh(world, pad) == Baseline
            && world.Geometry(pad).CullingAligned && Mesh(world, rear) == "Sj7c|a|212@1045", "Empty generation restores captured pad state without breaking rear");
        (world, pad, _, scene) = Setup(); world.FailRestoreLocation = true; world.Segments["Sjdl"] = new List<double> { 400 };
        pad.Segment = "Sjdl"; foreach (var b in world.Buckets.Values) b.Remove("Mg74"); world.Load(pad); world.Generated(pad); world.FailGenerate = true;
        outcome = ApplyOne(scene, Binding("rebind", At("Sj7c", "a", 186.9477)));
        Assert(!outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup && outcome.Remaining.Count > 0, "Failed binding restore reported as incomplete cleanup");
    }

    static void EditingRebindUndoRedoAndRemoval() {
        var (world, pad, rear, session, mapEditor, _) = Session(); var before = session.ScenePatchFileText;
        var detach = session.Settings.Bind(Pad, MarkerBinding.Detached);
        Assert(!detach.Applied && detach.Failure == FailureKind.Refused && mapEditor.UndoGroups.Count == 0 && session.ScenePatchFileText == before && world.Mutations == 0, "Session pad detach refused without history");
        Assert(session.Settings.Bind(Pad, AtLoc(8, "Nnew")).Applied && Mesh(world, pad) == "Nnew|a|8@1020", "Session rebind regenerates mesh");
        Assert(session.Settings.Bind(Pad, null).Applied && Entry(world, pad) == "Sj7c|a|185.9477" && Mesh(world, pad) == Baseline, "Clear binding restores native binding");
        mapEditor.Undo(); Assert(Mesh(world, pad) == "Nnew|a|8@1020" && Mesh(world, rear) == "Sj7c|a|210@1045", "Undo restores cleared binding without touching rear");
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
        Assert(session.Settings.Bind(Pad, AtLoc(186.9477), pinned).Applied && Mesh(world, pad) == Rebound, "Pinned edit applies after culling toggle");
        inventory.CheckFreshness(); Assert(inventory.IsStale && !session.Settings.Bind(Pad, AtLoc(187), pinned).Applied && Mesh(world, pad) == Rebound, "Marker change makes inspection stale");
        inspection.DescribeAsPad = false; inventory.Refresh(); world.Visible[pad] = true;
        inventory.CheckFreshness(); Assert(inventory.IsStale, "Non-pad control marks culling toggle stale");
    }

    static void EditedPadsRegenerateWhenTheirCurvesChange() {
        var (world, pad, rear, session, mapEditor, _) = Session();
        Assert(session.Settings.Bind(Rear, AtLoc(211)).Applied && Mesh(world, rear) == "Sj7c|a|211@1045" && session.TrackReconciliation.HasTrackUpdates && !session.TrackReconciliation.HasFollowingPlacement, "Rear pad bound and requests track reconciliation");
        Assert(session.Settings.Bind(Pad, AtLoc(186.9477)).Applied && Mesh(world, pad) == Rebound && !session.TrackReconciliation.Run().Any(), "Front pad is bound and its geometry is current");
        var savedEdits = session.ScenePatchFileText; var undoCount = mapEditor.UndoGroups.Count;
        var padGen = world.PadGenerations[pad]; var rearGen = world.PadGenerations[rear];
        world.Shapes["Sj7c"] = "longer"; Assert(!session.TrackReconciliation.Run().Any() && world.PadGenerations[pad] == padGen, "Curve change waits one check");
        var moved = session.TrackReconciliation.Run();
        Assert(moved.Count == 2 && moved.All(item => item.Value.Applied) && world.PadGenerations[pad] == padGen + 1 && world.PadGenerations[rear] == rearGen + 1
            && Mesh(world, pad) == Rebound + "~longer" && Mesh(world, rear) == "Sj7c|a|211@1045~longer" && !session.TrackReconciliation.Run().Any(), "Curve change regenerates both pads once");
        world.Shapes.Remove("Sj7c"); Assert(!session.TrackReconciliation.Run().Any(), "Undone curve waits one check");
        moved = session.TrackReconciliation.Run();
        Assert(moved.Count == 2 && moved.All(item => item.Value.Applied) && world.PadGenerations[pad] == padGen + 2 && world.PadGenerations[rear] == rearGen + 2
            && Mesh(world, pad) == Rebound && Mesh(world, rear) == "Sj7c|a|211@1045" && !session.TrackReconciliation.Run().Any(), "Undo of curve change restores meshes");
        padGen = world.PadGenerations[pad]; var lines = 0;
        foreach (var shape in new[] { "drag-1", "drag-2", "drag-3", "drag-3", "drag-3", "drag-3" }) { world.Shapes["Sj7c"] = shape; lines += session.TrackReconciliation.Run().Count(r => r.Value.Applied); }
        Assert(lines == 2 && world.PadGenerations[pad] == padGen + 1 && world.PadGenerations[rear] == rearGen + 3
            && Mesh(world, pad) == Rebound + "~drag-3" && Mesh(world, rear) == "Sj7c|a|211@1045~drag-3"
            && session.ScenePatchFileText == savedEdits && mapEditor.UndoGroups.Count == undoCount && Entry(world, rear) == "Sj7c|a|211", "Drag regenerates once at final curve without altering file or history");
        int resolutions = world.Resolutions, patterns = world.PatternChecks, builds = world.CurveBuilds, tokens = world.CurveTokens, generations = world.Generations;
        for (var i = 0; i < 8; i++) Assert(!session.TrackReconciliation.Run().Any(), "Unchanged pad skips follow");
        Assert(world.Resolutions == resolutions && world.PatternChecks == patterns && world.CurveBuilds == builds && world.Generations == generations && world.CurveTokens > tokens, "Unchanged check uses curve token only");
        world.Objects[PadPath] = new List<object>(); Assert(!session.TrackReconciliation.Run().Any() && world.Resolutions > resolutions, "Unconfirmed target falls back to resolution");
        world.Objects[PadPath] = new List<object> { pad };
    }

    static void CurveChangesAndRemovalRegenerateFromTheCurrentTrack() {
        foreach (var tokenUnavailable in new[] { false, true }) {
            var (world, pad, rear, session, _, _) = Session();
            world.TokenUnavailable = tokenUnavailable;
            Assert(session.Settings.Bind(Pad, AtLoc(186.9477)).Applied && Mesh(world, pad) == Rebound, "Pad starts at its edited track location");
            world.Shapes["Sj7c"] = "edited";
            for (var i = 0; i < 3; i++) session.TrackReconciliation.Run();
            Assert(Mesh(world, pad) == Rebound + "~edited", "Track edit regenerates geometry from the current curve");
            Assert(session.Settings.Remove(Pad).Applied && Mesh(world, pad) == Baseline + "~edited" && Mesh(world, rear) == "Sj7c|a|210@1045", "Remove restores the original binding on the current curve");
        }
    }
}
