// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class DiagnosticTests {
    sealed class Warnings : ICurrentWarnings {
        public readonly List<CurrentWarning> Rows = new List<CurrentWarning>();
        public IEnumerable<CurrentWarning> Current => Rows;
        public void Remove(CurrentWarning row) { Rows.Remove(row); }
    }

    const string ScenePatchFile = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"move\":{\"target\":{\"scene\":\"scene\",\"path\":\"sign\",\"component\":\"board\"},\"dependsOn\":[],\"active\":false}}}";
    static readonly TargetIdentity SignTarget = new TargetIdentity("scene", "sign", "Track.TrackMarker", TrackMarkerScene.Structure);
    static readonly PatchSource ModSource = new PatchSource("example/mod", "Example Mod", "2.1");

    public static void Run() {
        var scene = new Scene { FailApply = true }; scene.Objects["sign"] = new List<object> { new Box() };
        var messages = new TestDiagnostics();
        var runtime = new PatchRuntime(new PatchEngine(scene), messages, "0.5.0", "game-build");
        var source = new PatchSource("example/mod", "Example Mod", "2.1", "Example author", "https://example.com/mod");
        runtime.Apply(ScenePatchFile, source);
        runtime.Apply(ScenePatchFile, source);
        var failure = messages.Rows.Single();
        Check(failure.Source == "Railroader Scene Patcher" && failure.Operation == "move" && failure.ObjectPath == "sign"
            && failure.Cause == FailureCause.Unknown && failure.ReportTo == "Scene Patcher author", "Failure attribution and deduplication");
        Check(failure.Message.Contains("Example Mod") && failure.Message.Contains("example/mod") && failure.Message.Contains("2.1") && failure.Message.Contains("0.5.0") && failure.Message.Contains("game-build")
            && !failure.Message.Contains("Example author") && !failure.Message.Contains("https://example.com/mod"), "Report includes mod/version info without leaking optional contact fields");

        InvalidDefinitionsAndEditingRecovery();
        EarlyCheckUsesCompleteScenePatchFileProtection();
        EarlyRepairAppliesRenameBeforeBindingWithoutRepeating();
        EarlyRepairIgnoresOnlyAnInvalidOverlappingDefinition();
        ExactFallbackRequiresVerifiedRepair();
        ScenePatchFileAndOperationDiagnosticsAreDistinct();
        IsolatedFailuresKeepIndependentWork();
        UnavailableEarlyPrerequisiteDefersWithoutFailingTheLoad();
        GroupActivityRefusalKeepsAccurateDiagnostics();
        FixedPlacementPreservesBrokenBindingWarning();
        GizmoPlacementPreservesBrokenBindingWarning();
        RemoveRepairRestoresTheNativeSerializedReference();
        Console.WriteLine("PASS: runtime diagnostics, early repair, exact fallback attribution and within-load deduplication");
    }

    public enum NativeEnd { A, B }
    public sealed class NativeSegment { public string Id; }
    public sealed class NativeLocation {
        public NativeLocation(NativeSegment segment, float distance, NativeEnd end) { Segment = segment; Distance = distance; End = end; }
        public NativeSegment Segment; public float Distance; public NativeEnd End;
    }
    public struct SerializedLocation { public string segmentId; public float distance; public NativeEnd end; }
    public sealed class NativeMarker {
        public SerializedLocation _location;
        public Action OnLocationChanged = null;
        public int Invalidations;
        public void InvalidateCache() { Invalidations++; }
        public NativeLocation Location {
            get => null;
            set { _location = value == null ? default(SerializedLocation) : new SerializedLocation { segmentId = value.Segment.Id, distance = value.Distance, end = value.End }; InvalidateCache(); OnLocationChanged?.Invoke(); }
        }
    }

    sealed class SerializedWorld : FakeMarkerWorld {
        public readonly Warnings Messages = new Warnings();
        readonly NativeMarkerWarnings warningHistory = new NativeMarkerWarnings();
        public int NativeChecks;
        public readonly NativeMarker Native = new NativeMarker { _location = new SerializedLocation { segmentId = "Shuo", distance = 58.69453f, end = NativeEnd.A } };
        public override void SetLocation(object target, TrackLocation value) {
            if (value == null) Native.Location = null;
            else if (Segments.ContainsKey(value.Segment)) Native.Location = new NativeLocation(new NativeSegment { Id = value.Segment }, (float)value.Distance, value.End == "a" ? NativeEnd.A : NativeEnd.B);
            else { Native._location = new SerializedLocation { segmentId = value.Segment, distance = (float)value.Distance, end = value.End == "a" ? NativeEnd.A : NativeEnd.B }; Native.InvalidateCache(); Native.OnLocationChanged?.Invoke(); }
            var stored = Native._location;
            base.SetLocation(target, stored.segmentId == null ? null : new TrackLocation(stored.segmentId, stored.end == NativeEnd.A ? "a" : "b", stored.distance));
        }
        public override void AfterVerifiedState(object target) {
            warningHistory.Verified(target, Segments.ContainsKey(Native._location.segmentId ?? ""), ((FakeMarker)target).Active, Messages, () => {
                NativeChecks++;
                var row = new CurrentWarning(new object(), "System", "M5pp", "Whistle sign", "Original broken Shuo reference");
                Messages.Rows.RemoveAll(r => r.Source == row.Source && r.Key == row.Key); Messages.Rows.Add(row); return row;
            });
        }
    }

    static (SerializedWorld World, FakeMarker Marker) SerializedSetup(string path = "sign") {
        var world = new SerializedWorld(); var marker = new FakeMarker { Id = "M5pp", Segment = "Shuo", Distance = 58.69453 };
        world.Objects[path] = new List<object> { marker };
        return (world, marker);
    }

    static void FixedPlacementPreservesBrokenBindingWarning() {
        var (world, _) = SerializedSetup(); world.Segments["replacement"] = new List<double> { 100 };
        var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
        var mapEditor = new NativeMapEditor(); var session = new PatchEditingSession(engine, mapEditor, new Store()); mapEditor.Session = session;
        var existing = new CurrentWarning(new object(), "System", "M5pp", "Whistle sign", "Original broken Shuo reference");
        world.Messages.Rows.Add(existing);
        Check(session.Placements.Edit(SignTarget, new Placement(new[] { 1040.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }), null).Applied && world.NativeChecks == 0 && ReferenceEquals(world.Messages.Rows.Single(), existing), "Fixed placement preserves warning");
        Check(session.Settings.Bind(SignTarget, MarkerBinding.At(new TrackLocation("replacement", "a", 58.69453))).Applied, "Repair applies");
        mapEditor.Undo(); Check(world.Native._location.segmentId == "Shuo" && world.NativeChecks == 1, "Undo runs native check for restored broken binding");
        mapEditor.Redo(); Check(session.Settings.Remove(SignTarget).Applied && world.Native._location.segmentId == "Shuo" && world.NativeChecks == 2, "Remove runs native check for restored broken binding");
    }

    static void GizmoPlacementPreservesBrokenBindingWarning() {
        var (world, marker) = SerializedSetup("World/Mile Posts/T-83");
        var scene = new SceneCapabilities(() => world.MapIds, new FakeMarkerInspection(world)); scene.Add(new TrackMarkerScene(world, Capability.Checked));
        var engine = new PatchEngine(scene); var mapEditor = new NativeMapEditor(); var session = new PatchEditingSession(engine, mapEditor, new Store()); mapEditor.Session = session;
        var inventory = new SceneInventory(scene); inventory.Refresh(); var entry = inventory.Entries.Single();
        var gesture = new PlacementGesture(engine, session, entry.Identity, inventory.PinCompared(entry));
        Check(gesture.Preview(new Placement(new[] { 1040.0, 1, 2 }, new[] { 0.0, 0, 0, 1 })).Applied && world.Messages.Rows.Count == 0, "Preview emits no warning");
        Check(gesture.Complete().Applied && world.Position(marker)[0] == 1040 && world.Location(marker).Segment == "Shuo" && world.Messages.Rows.Count == 0, "Gizmo release moves marker without warning");
    }

    static void RemoveRepairRestoresTheNativeSerializedReference() {
        var (world, marker) = SerializedSetup(); world.Segments["replacement"] = new List<double> { 100 };
        var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
        const string json = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"repair\":{\"target\":{\"scene\":\"scene\",\"path\":\"sign\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"dependsOn\":[],\"relationships\":{\"trackMarker\":{\"segment\":\"replacement\",\"end\":\"a\",\"distance\":58.69453}}}}}";
        var control = new CurrentWarning(new object(), "Control", "unrelated", "Control", "Keep this unrelated message");
        world.Messages.Rows.Add(control);
        Check(engine.BeforeNativeCheck(json, "fixture", SignTarget).Outcomes["repair"].Applied && engine.Apply(json, "fixture").Outcomes["repair"].Applied, "Early repair and load apply");
        var mapEditor = new NativeMapEditor(); var session = new PatchEditingSession(engine, mapEditor, new Store { Patch = json }); mapEditor.Session = session;
        Check(session.Settings.Remove(SignTarget).Applied && world.Native._location.segmentId == "Shuo" && Math.Abs(world.Native._location.distance - 58.69453) < 0.001 && world.Registrations(marker).Count == 0, "Remove restores native broken reference");
        Check(world.Messages.Rows.Count == 2 && world.Messages.Rows.Any(r => r.Key == "M5pp") && world.Native.Invalidations == 2, "Remove invalidates cache and restores warning");
        mapEditor.Undo(); Check(world.Native._location.segmentId == "replacement" && world.Registrations(marker).Count == 1 && world.Messages.Rows.Count == 1 && ReferenceEquals(world.Messages.Rows[0], control), "Undo restores repair and removes warning");
        mapEditor.Redo(); Check(world.Native._location.segmentId == "Shuo" && world.Registrations(marker).Count == 0 && world.Messages.Rows.Count == 2, "Redo restores broken binding and warning");
        var row = world.Messages.Rows.Single(r => r.Key == "M5pp");
        world.Messages.Rows.Remove(row); world.Messages.Rows.Add(new CurrentWarning(row.Token, row.Source, row.Key, row.Originator, "Updated"));
        mapEditor.Undo(); Check(world.Messages.Rows.Count == 2 && world.Messages.Rows.Any(r => ReferenceEquals(r, control)), "History preserves updated warning and control");
        var invalidations = world.Native.Invalidations;
        Check(!new PatchEngine(new TrackMarkerScene(world, Capability.Checked)).Apply(json.Replace("\"segment\":\"replacement\"", "\"segment\":\"Shuo\"")).Outcomes["repair"].Applied && world.Native.Invalidations == invalidations, "Preflight rejects newly defined missing replacement");
    }

    static void GroupActivityRefusalKeepsAccurateDiagnostics() {
        var world = new FakeMarkerWorld(); var marker = new FakeMarker { Id = "sign", Segment = "S9sc", Distance = 20 };
        world.Objects["sign"] = new List<object> { marker }; world.Relative(marker); world.LoadFollower(marker);
        var capabilities = new SceneCapabilities(() => world.MapIds); capabilities.Add(new TrackMarkerScene(world, Capability.Checked));
        var messages = new TestDiagnostics(); var runtime = new PatchRuntime(new PatchEngine(capabilities), messages, "0.5.0", "game-build");
        var json = ScenePatchFile.Replace("\"component\":\"board\"", "\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"").Replace("\"active\":false", "\"active\":true");
        Check(!runtime.Apply(json, ModSource).Outcomes["move"].Applied && world.Mutations == 0 && messages.Rows.Single().Cause == FailureCause.InvalidDefinition && messages.Rows[0].ReportTo == "mod author", "Group activity refusal reports to mod author");
        runtime.Apply(json, ModSource); Check(messages.Rows.Count == 1, "Repeated refusal deduplicates");
        runtime = new PatchRuntime(new PatchEngine(capabilities), messages, "0.5.0", "game-build");
        Check(runtime.Apply(json.Replace("\"active\":true", "\"active\":false"), ModSource).Outcomes["move"].Applied, "Explicit disable applies");
        world.SetGroupEnabled("ela", false); world.SetGroupEnabled("ela", true);
        Check(!marker.Active && marker.Held && messages.Rows.Count == 1, "Explicit disable holds on group activation");
    }

    static void UnavailableEarlyPrerequisiteDefersWithoutFailingTheLoad() {
        var world = new FakeMarkerWorld(); var marker = new FakeMarker { Id = "sign", Segment = "missing" }; world.Objects["sign"] = new List<object> { marker };
        var messages = new TestDiagnostics();
        var runtime = new PatchRuntime(new PatchEngine(new TrackMarkerScene(world, Capability.Checked)), messages, "0.5.0", "game-build");
        const string json = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"repair\":{\"target\":{\"scene\":\"scene\",\"path\":\"sign\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"dependsOn\":[],\"relationships\":{\"trackMarker\":{\"segment\":\"late-track\",\"end\":\"a\",\"distance\":10}}}}}";
        var early = runtime.BeforeNativeCheck(json, ModSource, SignTarget);
        Check(early.Outcomes.Count == 0 && early.EarlyRouteUnavailable.Contains("late-track") && messages.Rows.Count == 0 && marker.Segment == "missing", "Unavailable prerequisite defers cleanly");
        world.Segments["late-track"] = new List<double> { 100 };
        Check(runtime.Apply(json, ModSource).Outcomes["repair"].Applied && marker.Segment == "late-track" && messages.Rows.Count == 0, "Load repairs once prerequisite exists");
    }

    static void IsolatedFailuresKeepIndependentWork() {
        var scene = new Scene(); var broken = new Box(); var independent = new Box();
        scene.Objects["sign"] = new List<object> { broken }; scene.Objects["other"] = new List<object> { independent }; scene.FailingTarget = broken;
        var json = JObject.Parse(ScenePatchFile); var entries = (JObject)json["modifications"];
        var second = (JObject)entries["move"].DeepClone(); second["target"]["path"] = "other"; entries["independent"] = second;
        var messages = new TestDiagnostics(); var runtime = new PatchRuntime(new PatchEngine(scene), messages, "0.5.0", "game-build");
        var result = runtime.Apply(json.ToString(), ModSource);
        Check(!result.Outcomes["move"].Applied && broken.Active && result.Outcomes["independent"].Applied && !independent.Active, "Failed operation restores while independent work applies");
        runtime.Apply(json.ToString(), ModSource);
        Check(messages.Rows.Count == 1 && messages.Rows[0].Operation == "move", "Only failed operation gets attributed row");
    }

    static void ScenePatchFileAndOperationDiagnosticsAreDistinct() {
        var scene = new Scene { Capability = Capability.Incompatible }; var messages = new TestDiagnostics();
        var runtime = new PatchRuntime(new PatchEngine(scene), messages, "0.5.0", "game-build");
        runtime.Apply(ScenePatchFile, ModSource);
        scene.Capability = Capability.Checked;
        runtime.Apply(ScenePatchFile.Replace("\"move\":{", "\"document\":{"), ModSource);
        Check(messages.Rows.Count == 2, "Whole-file failure and 'document' operation failure are distinct");
    }

    static void ExactFallbackRequiresVerifiedRepair() {
        var scene = new Scene(); var box = new Box(); scene.Objects["sign"] = new List<object> { box };
        var runtime = new PatchRuntime(new PatchEngine(scene), new TestDiagnostics(), "0.5.0", "game-build");
        var warnings = new Warnings();
        var row = new CurrentWarning(new object(), "System", "marker-id", "Sign", "Original invalid binding");
        var other = new CurrentWarning(new object(), "System", "other-id", "Other sign", "Unrelated warning");
        warnings.Rows.Add(row); warnings.Rows.Add(other);
        var attribution = new WarningAttribution(row, box, "Graph unavailable");
        Check(!runtime.Reconcile(ModSource, "move", attribution, warnings, () => true), "Requires applied operation");
        runtime.Apply(ScenePatchFile, ModSource);
        Check(!runtime.Reconcile(ModSource, "move", attribution, warnings, () => false) && !runtime.Reconcile(ModSource, "move", new WarningAttribution(row, box, null), warnings, () => true), "Requires verified repair and unavailable early route");
        warnings.Rows[0] = new CurrentWarning(row.Token, "System", "marker-id", "Sign", "Changed warning");
        Check(!runtime.Reconcile(ModSource, "move", attribution, warnings, () => true), "Updated warning remains");
        warnings.Rows[0] = row; warnings.Rows.Add(new CurrentWarning(new object(), row.Source, row.Key, row.Originator, row.Description));
        Check(!runtime.Reconcile(ModSource, "move", attribution, warnings, () => true), "Ambiguous warning remains");
        warnings.Rows.RemoveAt(2);
        Check(runtime.Reconcile(ModSource, "move", attribution, warnings, () => !box.Active) && warnings.Rows.Count == 1 && ReferenceEquals(warnings.Rows[0], other), "Exact verified warning reconciles preserving unrelated row");
        Check(!runtime.Reconcile(ModSource, "move", attribution, warnings, () => true), "Repeated callback removes nothing else");
        warnings.Rows.Insert(0, row); runtime.Apply("{broken", ModSource);
        Check(!runtime.Reconcile(ModSource, "move", attribution, warnings, () => true), "Rejected file invalidates prior repair permission");
    }

    static void InvalidDefinitionsAndEditingRecovery() {
        var scene = new Scene(); var sign = new Box { Active = false }; scene.Objects["sign"] = new List<object> { sign };
        var messages = new TestDiagnostics(); var runtime = new PatchRuntime(new PatchEngine(scene), messages, "0.5.0", "game-build");
        runtime.Apply(ScenePatchFile.Replace("\"active\":false", "\"active\":42"), ModSource);
        Check(messages.Rows.Count == 1 && messages.Rows[0].Cause == FailureCause.InvalidDefinition && messages.Rows[0].ReportTo == "mod author" && !sign.Active && scene.MutationCalls == 0, "Invalid activity reports to mod author without mutation");
        Check(!messages.Rows[0].Message.Contains("Mod author:") && !messages.Rows[0].Message.Contains("Published website"), "Absent optional metadata not invented");
        runtime = new PatchRuntime(new PatchEngine(scene), messages, "0.5.0", "game-build");
        foreach (var bad in new[] { ScenePatchFile.Replace("\"active\":false", "\"futureOperation\":true"), "{broken", ScenePatchFile.Replace("\"formatVersion\":1", "\"formatVersion\":2"), ScenePatchFile.Replace("\"mapId\":\"map\"", "\"mapId\":\"other\"") })
            runtime.Apply(bad, ModSource);
        Check(messages.Rows.Count == 1 && scene.MutationCalls == 0, "Unknown fields, unreadable files and mismatched maps emit no load diagnostic");
    }

    static void EarlyRepairAppliesRenameBeforeBindingWithoutRepeating() {
        var world = new FakeMarkerWorld(); var sign = new FakeMarker { Id = "shared", Segment = "missing" }; var peer = new FakeMarker { Id = "shared", Segment = "Sjdl" };
        world.Objects["sign"] = new List<object> { sign }; world.Objects["yard"] = new List<object> { peer }; world.Load(peer);
        var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
        const string json = @"{""formatVersion"":1,""sourceMap"":{""mapId"":""map""},""modifications"":{""bind"":{""target"":{""scene"":""scene"",""path"":""sign"",""component"":""Track.TrackMarker""},""dependsOn"":[""rename""],""relationships"":{""trackMarker"":{""segment"":""Nnew"",""end"":""a"",""distance"":10}}},""rename"":{""target"":{""scene"":""scene"",""path"":""yard"",""component"":""Track.TrackMarker""},""dependsOn"":[],""markerId"":""yard""}}}";
        world.Segments.Remove("Nnew");
        var deferred = engine.BeforeNativeCheck(json, "fixture", SignTarget);
        Check(deferred.Outcomes.Count == 0 && deferred.EarlyRouteUnavailable.Contains("Nnew") && world.Mutations == 0 && peer.Id == "shared" && sign.Segment == "missing", "Unavailable binding leaves prerequisite untouched");
        world.Segments["Nnew"] = new List<double> { 120 };
        var early = engine.BeforeNativeCheck(json, "fixture", SignTarget);
        Check(early.Outcomes.TryGetValue("bind", out var binding) && binding.Applied && peer.Id == "yard" && sign.Segment == "Nnew", "Early check applies rename and binding");
        var mutations = world.Mutations;
        var normal = engine.Apply(json, "fixture");
        Check(normal.Outcomes.Count == 2 && normal.Outcomes.Values.All(o => o.Applied) && world.Mutations == mutations, "Normal pass converges without rewriting");
        Check(engine.Apply(json.Replace(@"""distance"":10", @"""distance"":20"), "fixture").Outcomes["bind"].Applied && sign.Distance == 20 && world.Mutations > mutations, "Revised file applies updated values");
    }

    static void EarlyRepairIgnoresOnlyAnInvalidOverlappingDefinition() {
        const string targetJson = @"{""scene"":""scene"",""path"":""sign"",""component"":""Track.TrackMarker""}";
        foreach (var (activity, shouldApplyEarly) in new[] { ("\"invalid\"", true), ("false", false) }) {
            var world = new FakeMarkerWorld(); var sign = new FakeMarker { Id = "Whistle", Segment = "missing" }; world.Objects["sign"] = new List<object> { sign };
            var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
            var json = @"{""formatVersion"":1,""sourceMap"":{""mapId"":""map""},""modifications"":{""other"":{""target"":" + targetJson + @",""dependsOn"":[],""active"":" + activity + @"},""repair"":{""target"":" + targetJson + @",""dependsOn"":[],""relationships"":{""trackMarker"":{""segment"":""Nnew"",""end"":""a"",""distance"":10}}}}}";
            var early = engine.BeforeNativeCheck(json, "fixture", SignTarget);
            Check((early.Outcomes.TryGetValue("repair", out var repair) && repair.Applied) == shouldApplyEarly && sign.Segment == (shouldApplyEarly ? "Nnew" : "missing") && !early.Outcomes.ContainsKey("other"), "Overlapping invalid vs valid definition");
            var normal = engine.Apply(json, "fixture");
            Check(normal.Outcomes["repair"].Applied && sign.Segment == "Nnew" && normal.Outcomes["other"].Applied == !shouldApplyEarly, "Normal pass accounts for both");
        }
    }

    static void EarlyCheckUsesCompleteScenePatchFileProtection() {
        var world = new FakeMarkerWorld(); var marker = new FakeMarker { Id = "sign", Segment = "missing" };
        world.Objects["sign"] = new List<object> { marker }; world.Segments["replacement"] = new List<double> { 100 };
        var messages = new TestDiagnostics(); var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
        var runtime = new PatchRuntime(engine, messages, "0.5.0", "game-build");
        const string json = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"repair\":{\"target\":{\"scene\":\"scene\",\"path\":\"sign\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"dependsOn\":[],\"relationships\":{\"trackMarker\":{\"segment\":\"replacement\",\"end\":\"a\",\"distance\":10}}}}}";
        runtime.BeforeNativeCheck(json.Substring(0, json.Length - 2) + ",\"\":{}}}", ModSource, SignTarget);
        Check(marker.Segment == "missing", "Invalid complete file blocks early repair");
        Check(runtime.BeforeNativeCheck(json, ModSource, SignTarget).Outcomes["repair"].Applied && marker.Segment == "replacement" && world.Registrations(marker).Count == 1 && messages.Rows.Count == 0, "Early repair applies cleanly");
        runtime.Apply(json, ModSource); Check(world.Registrations(marker).Count == 1, "Load converges without duplicate registrations");
        var mapEditor = new NativeMapEditor(); var session = new PatchEditingSession(engine, mapEditor, new Store { Patch = json }); mapEditor.Session = session;
        Check(session.Settings.Remove(SignTarget).Applied && marker.Segment == "missing" && world.Registrations(marker).Count == 0, "Editing remove restores original broken state");
        var unresolved = new FakeMarker { Id = "unpatched", Segment = "missing" }; world.Objects["unpatched"] = new List<object> { unresolved };
        Check(runtime.BeforeNativeCheck(json, ModSource, new TargetIdentity("scene", "unpatched", "Track.TrackMarker", "track-marker-v1")).Outcomes.Count == 0 && unresolved.Segment == "missing" && messages.Rows.Count == 0, "Unpatched target stays untouched");
        new PatchRuntime(new PatchEngine(new TrackMarkerScene(world, Capability.Checked)), messages, "0.5.0", "game-build").Apply(json.Replace("\"segment\":\"replacement\"", "\"segment\":\"absent\""), ModSource);
        Check(messages.Rows.Count == 1 && messages.Rows[0].Cause == FailureCause.InvalidDefinition, "Missing replacement target reports InvalidDefinition");
    }
}
