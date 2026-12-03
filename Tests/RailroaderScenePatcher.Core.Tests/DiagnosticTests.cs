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
    sealed class Messages : IPatchDiagnostics {
        public readonly List<PatchFailure> Rows = new List<PatchFailure>();
        public void Warning(PatchFailure failure) { Rows.Add(failure); }
    }
    sealed class Warnings : ICurrentWarnings {
        public readonly List<CurrentWarning> Rows = new List<CurrentWarning>();
        public IEnumerable<CurrentWarning> Current => Rows;
        public void Remove(CurrentWarning row) { Rows.Remove(row); }
    }
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    const string ScenePatchFile = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"move\":{\"target\":{\"scene\":\"scene\",\"path\":\"sign\",\"component\":\"board\"},\"dependsOn\":[],\"active\":false}}}";
    public static void Run() {
        var scene = new Scene(); var box = new Box(); scene.Objects["sign"] = new List<object> { box };
        scene.FailApply = true;
        var messages = new Messages();
        var runtime = new PatchRuntime(new PatchEngine(scene), messages, "0.5.0", "game-build");
        var source = new PatchSource("example/mod", "Example Mod", "2.1", "Example author", "https://example.com/mod");
        runtime.Apply(ScenePatchFile, source);
        runtime.Apply(ScenePatchFile, source);
        Check(messages.Rows.Count == 1, "Repeated callbacks must retain one attributed failure per operation within a load");
        var failure = messages.Rows.Single();
        Check(failure.Source == "Railroader Scene Patcher" && failure.Operation == "move" && failure.ObjectPath == "sign", "Diagnostic source, operation and affected object must identify the failure");
        Check(failure.Message.StartsWith("Example Mod [example/mod; version 2.1].", StringComparison.Ordinal), "The description starts with the supplying mod; its separate originator supplies the diagnostic source once");
        Check(failure.Cause == FailureCause.Unknown && failure.ReportTo == "Scene Patcher author", "An injected native mutation fault must not blame the supplying mod");
        Check(failure.Message.Contains("Example Mod") && failure.Message.Contains("example/mod") && failure.Message.Contains("2.1") && failure.Message.Contains("0.5.0") && failure.Message.Contains("game-build"), "Reports must include supplying identity and relevant versions");
        Check(failure.Message.EndsWith("Patcher 0.5.0; game game-build. Report this to the Scene Patcher author.", StringComparison.Ordinal) && !failure.Message.Contains("Example author") && !failure.Message.Contains("https://example.com/mod"),
            "A patcher failure names only the maintainer as whom to report to: " + failure.Message);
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
            get { return null; }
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
            else {
                Native._location = new SerializedLocation { segmentId = value.Segment, distance = (float)value.Distance, end = value.End == "a" ? NativeEnd.A : NativeEnd.B };
                Native.InvalidateCache();
                Native.OnLocationChanged?.Invoke();
            }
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
    static void FixedPlacementPreservesBrokenBindingWarning() {
        var world = new SerializedWorld(); var marker = new FakeMarker { Id = "M5pp", Segment = "Shuo", Distance = 58.69453 };
        world.Objects["sign"] = new List<object> { marker }; world.Segments["replacement"] = new List<double> { 100 };
        var target = new TargetIdentity("scene", "sign", "Track.TrackMarker", "track-marker-v1");
        var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
        var mapEditor = new NativeMapEditor(); var session = new PatchEditingSession(engine, mapEditor, new Store()); mapEditor.Session = session;
        var existing = new CurrentWarning(new object(), "System", "M5pp", "Whistle sign", "Original broken Shuo reference");
        world.Messages.Rows.Add(existing);
        var moved = session.Edit(target, new Placement(new[] { 1040.0, 1, 2 }, new[] { 0.0, 0, 0, 1 }), null);
        Check(moved.Applied && world.NativeChecks == 0 && ReferenceEquals(world.Messages.Rows.Single(), existing), "Fixed placement preserves the existing warning without another native check: " + moved.Error);
        Check(session.Bind(target, MarkerBinding.At(new TrackLocation("replacement", "a", 58.69453))).Applied, "Repair applies after placement");
        mapEditor.Undo();
        Check(world.Native._location.segmentId == "Shuo" && world.NativeChecks == 1, "Undo of repair runs the native check for the restored broken binding");
        mapEditor.Redo();
        Check(session.Remove(target).Applied && world.Native._location.segmentId == "Shuo" && world.NativeChecks == 2, "Removing the repair runs the native check for the restored broken binding");
    }
    static void GizmoPlacementPreservesBrokenBindingWarning() {
        const string path = "World/Mile Posts/T-83";
        var world = new SerializedWorld(); var marker = new FakeMarker { Id = "M5pp", Segment = "Shuo", Distance = 58.69453 };
        world.Objects[path] = new List<object> { marker };
        var scene = new SceneCapabilities(() => world.MapIds, new FakeMarkerInspection(world));
        scene.Add(new TrackMarkerScene(world, Capability.Checked));
        var engine = new PatchEngine(scene);
        var mapEditor = new NativeMapEditor(); var session = new PatchEditingSession(engine, mapEditor, new Store()); mapEditor.Session = session;
        var inventory = new SceneInventory(scene); inventory.Refresh();
        var entry = inventory.Entries.Single();
        var gesture = new PlacementGesture(engine, session, entry.Identity, inventory.PinCompared(entry));
        var placement = new Placement(new[] { 1040.0, 1, 2 }, new[] { 0.0, 0, 0, 1 });
        Check(gesture.Preview(placement).Applied && world.Messages.Rows.Count == 0, "A preview with an unchanged broken binding does not emit a warning");
        var completed = gesture.Complete();
        Check(completed.Applied && world.Position(marker)[0] == 1040 && world.Location(marker).Segment == "Shuo", "The gizmo moves the marker without changing its binding: " + completed.Error);
        Check(world.Messages.Rows.Count == 0, "Releasing the gizmo must not emit a warning for the same broken binding");
    }
    static void RemoveRepairRestoresTheNativeSerializedReference() {
        var world = new SerializedWorld(); var marker = new FakeMarker { Id = "M5pp", Segment = "Shuo", Distance = 58.69453 };
        world.Objects["sign"] = new List<object> { marker }; world.Segments["replacement"] = new List<double> { 100 };
        var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
        var json = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"repair\":{\"target\":{\"scene\":\"scene\",\"path\":\"sign\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"dependsOn\":[],\"relationships\":{\"trackMarker\":{\"segment\":\"replacement\",\"end\":\"a\",\"distance\":58.69453}}}}}";
        var control = new CurrentWarning(new object(), "Control", "unrelated", "Control", "Keep this unrelated message");
        world.Messages.Rows.Add(control);
        var target = new TargetIdentity("scene", "sign", "Track.TrackMarker", "track-marker-v1");
        Check(engine.BeforeNativeCheck(json, "fixture", target).Outcomes["repair"].Applied, "The complete scene patch file repairs the native marker before its native check");
        Check(engine.Apply(json, "fixture").Outcomes["repair"].Applied, "The later world-load callback retains the same original underlying reference");
        var mapEditor = new NativeMapEditor(); var session = new PatchEditingSession(engine, mapEditor, new Store { Patch = json }); mapEditor.Session = session;
        var removed = session.Remove(target);
        Check(removed.Applied, "Remove must restore the original serialized missing reference instead of refusing it: " + removed.Error);
        Check(world.Native._location.segmentId == "Shuo" && Math.Abs(world.Native._location.distance - 58.69453) < 0.001 && world.Registrations(marker).Count == 0, "Removal restores the original native reference with no graph registration");
        Check(world.Messages.Rows.Count == 2 && world.Messages.Rows.Any(r => r.Key == "M5pp") && world.Native.Invalidations == 2, "Verified removal invalidates the native cache and restores its broken-binding warning alongside the control");
        mapEditor.Undo();
        Check(world.Native._location.segmentId == "replacement" && world.Registrations(marker).Count == 1, "Undo removal restores the repaired native binding and its registration");
        Check(world.Messages.Rows.Count == 1 && ReferenceEquals(world.Messages.Rows[0], control), "Undo removes only the warning emitted for the restored broken binding after repair verifies");
        mapEditor.Redo();
        Check(world.Native._location.segmentId == "Shuo" && world.Registrations(marker).Count == 0, "Redo removal restores the original broken native binding");
        Check(world.Messages.Rows.Count == 2, "Redo removal restores its native warning");
        var row = world.Messages.Rows.Single(r => r.Key == "M5pp");
        world.Messages.Rows.Remove(row); world.Messages.Rows.Add(new CurrentWarning(row.Token, row.Source, row.Key, row.Originator, "Updated by another native check"));
        mapEditor.Undo();
        Check(world.Messages.Rows.Count == 2 && world.Messages.Rows.Any(r => ReferenceEquals(r, control)), "History reconciliation preserves a row changed after attribution and the unrelated control");
        var invalidations = world.Native.Invalidations;
        var invalid = new PatchEngine(new TrackMarkerScene(world, Capability.Checked)).Apply(json.Replace("\"segment\":\"replacement\"", "\"segment\":\"Shuo\""));
        Check(!invalid.Outcomes["repair"].Applied && world.Native.Invalidations == invalidations, "Supporting captured broken references never permits a newly defined missing replacement through preflight");
    }
    static void GroupActivityRefusalKeepsAccurateDiagnostics() {
        var world = new FakeMarkerWorld(); var marker = new FakeMarker { Id = "sign", Segment = "S9sc", Distance = 20 };
        world.Objects["sign"] = new List<object> { marker }; world.Relative(marker); world.LoadFollower(marker);
        var capabilities = new SceneCapabilities(() => world.MapIds); capabilities.Add(new TrackMarkerScene(world, Capability.Checked));
        var messages = new Messages(); var runtime = new PatchRuntime(new PatchEngine(capabilities), messages, "0.5.0", "game-build");
        var source = new PatchSource("example/mod", "Example Mod", "2.1");
        var json = ScenePatchFile.Replace("\"component\":\"board\"", "\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"").Replace("\"active\":false", "\"active\":true");
        var result = runtime.Apply(json, source);
        Check(!result.Outcomes["move"].Applied && world.Mutations == 0 && messages.Rows.Single().Cause == FailureCause.InvalidDefinition && messages.Rows[0].ReportTo == "mod author", "A state without a relationship still enforces group activity rules and reports the invalid supplied value accurately");
        runtime.Apply(json, source);
        Check(messages.Rows.Count == 1, "Repeated group-activity refusal does not duplicate its attributed diagnostic");
        runtime = new PatchRuntime(new PatchEngine(capabilities), messages, "0.5.0", "game-build");
        Check(runtime.Apply(json.Replace("\"active\":true", "\"active\":false"), source).Outcomes["move"].Applied, "Explicit disable remains supported through the runtime diagnostic boundary");
        world.SetGroupEnabled("ela", false); world.SetGroupEnabled("ela", true);
        Check(!marker.Active && marker.Held && messages.Rows.Count == 1, "Group activation respects the explicit disable without an invented failure diagnostic");
    }
    static void UnavailableEarlyPrerequisiteDefersWithoutFailingTheLoad() {
        var world = new FakeMarkerWorld(); var marker = new FakeMarker { Id = "sign", Segment = "missing" };
        world.Objects["sign"] = new List<object> { marker };
        var messages = new Messages();
        var runtime = new PatchRuntime(new PatchEngine(new TrackMarkerScene(world, Capability.Checked)), messages, "0.5.0", "game-build");
        var source = new PatchSource("example/mod", "Example Mod", "2.1");
        var json = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"repair\":{\"target\":{\"scene\":\"scene\",\"path\":\"sign\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"dependsOn\":[],\"relationships\":{\"trackMarker\":{\"segment\":\"late-track\",\"end\":\"a\",\"distance\":10}}}}}";
        var early = runtime.BeforeNativeCheck(json, source, new TargetIdentity("scene", "sign", "Track.TrackMarker", "track-marker-v1"));
        Check(early.Outcomes.Count == 0 && early.EarlyRouteUnavailable.Contains("late-track") && messages.Rows.Count == 0 && marker.Segment == "missing", "Unavailable early prerequisites defer without consuming the runtime attempt or silencing the native check");
        world.Segments["late-track"] = new List<double> { 100 };
        var later = runtime.Apply(json, source);
        Check(later.Outcomes["repair"].Applied && marker.Segment == "late-track" && messages.Rows.Count == 0, "World-load application can repair after the actual early prerequisite becomes available");
    }
    static void IsolatedFailuresKeepIndependentWork() {
        var scene = new Scene(); var broken = new Box(); var independent = new Box();
        scene.Objects["sign"] = new List<object> { broken }; scene.Objects["other"] = new List<object> { independent };
        scene.FailingTarget = broken;
        var json = JObject.Parse(ScenePatchFile); var entries = (JObject)json["modifications"];
        var second = (JObject)entries["move"].DeepClone(); second["target"]["path"] = "other"; entries["independent"] = second;
        var messages = new Messages(); var runtime = new PatchRuntime(new PatchEngine(scene), messages, "0.5.0", "game-build");
        var source = new PatchSource("example/mod", "Example Mod", "2.1");
        var result = runtime.Apply(json.ToString(), source);
        Check(!result.Outcomes["move"].Applied && broken.Active && result.Outcomes["independent"].Applied && !independent.Active, "A failed operation restores its object while independent scene patch file work continues");
        runtime.Apply(json.ToString(), source);
        Check(messages.Rows.Count == 1 && messages.Rows[0].Operation == "move", "Only the failed operation gets an attributed row, including after a repeated callback");
    }
    static void ScenePatchFileAndOperationDiagnosticsAreDistinct() {
        var scene = new Scene { Capability = Capability.Incompatible };
        var messages = new Messages();
        var runtime = new PatchRuntime(new PatchEngine(scene), messages, "0.5.0", "game-build");
        var source = new PatchSource("example/mod", "Example Mod", "2.1");
        runtime.Apply(ScenePatchFile, source);
        scene.Capability = Capability.Checked;
        runtime.Apply(ScenePatchFile.Replace("\"move\":{", "\"document\":{"), source);
        Check(messages.Rows.Count == 2, "A modification named document is distinct from a failure of the whole scene patch file");
    }
    static void ExactFallbackRequiresVerifiedRepair() {
        var scene = new Scene(); var box = new Box(); scene.Objects["sign"] = new List<object> { box };
        var runtime = new PatchRuntime(new PatchEngine(scene), new Messages(), "0.5.0", "game-build");
        var source = new PatchSource("example/mod", "Example Mod", "2.1");
        var warnings = new Warnings();
        var row = new CurrentWarning(new object(), "System", "marker-id", "Sign", "Original invalid binding");
        var other = new CurrentWarning(new object(), "System", "other-id", "Other sign", "Unrelated warning");
        warnings.Rows.Add(row); warnings.Rows.Add(other);
        var attribution = new WarningAttribution(row, box, "Graph unavailable at the native check");
        Check(!runtime.Reconcile(source, "move", attribution, warnings, () => true), "Warning removal requires an applied operation");
        runtime.Apply(ScenePatchFile, source);
        Check(!runtime.Reconcile(source, "move", attribution, warnings, () => false), "An applied result alone is insufficient without independent repair verification");
        Check(!runtime.Reconcile(source, "move", new WarningAttribution(row, box, null), warnings, () => true), "An available early route forbids fallback");
        var changed = new CurrentWarning(row.Token, "System", "marker-id", "Sign", "Changed warning");
        warnings.Rows[0] = changed;
        Check(!runtime.Reconcile(source, "move", attribution, warnings, () => true), "A row updated after attribution must remain");
        warnings.Rows[0] = row;
        warnings.Rows.Add(new CurrentWarning(new object(), row.Source, row.Key, row.Originator, row.Description));
        Check(!runtime.Reconcile(source, "move", attribution, warnings, () => true), "Ambiguous warning identity must remain");
        warnings.Rows.RemoveAt(2);
        Check(runtime.Reconcile(source, "move", attribution, warnings, () => !box.Active), "Exact current warning can be reconciled after independent verification");
        Check(warnings.Rows.Count == 1 && ReferenceEquals(warnings.Rows[0], other), "Reconciliation preserves unrelated structured warning rows");
        Check(!runtime.Reconcile(source, "move", attribution, warnings, () => true), "Repeated callback cannot remove anything else");
        warnings.Rows.Insert(0, row);
        runtime.Apply("{broken", source);
        Check(!runtime.Reconcile(source, "move", attribution, warnings, () => true), "A later rejected complete scene patch file must invalidate its previous repair permission");
    }
    static void InvalidDefinitionsAndEditingRecovery() {
        // The target exists and is off, so only the activity check keeps 42, which reads as true, from applying.
        var scene = new Scene(); var sign = new Box { Active = false }; scene.Objects["sign"] = new List<object> { sign };
        var messages = new Messages();
        var runtime = new PatchRuntime(new PatchEngine(scene), messages, "0.5.0", "game-build");
        var source = new PatchSource("example/mod", "Example Mod", "2.1");
        runtime.Apply(ScenePatchFile.Replace("\"active\":false", "\"active\":42"), source);
        Check(messages.Rows.Count == 1 && messages.Rows[0].Cause == FailureCause.InvalidDefinition && messages.Rows[0].ReportTo == "mod author", "A demonstrably invalid supplied value directs reports to its mod author");
        Check(messages.Rows[0].Message.Contains("Invalid activity") && !sign.Active && scene.MutationCalls == 0, "The invalid activity value is the reported cause, and the object does not change");
        Check(!messages.Rows[0].Message.Contains("Mod author:") && !messages.Rows[0].Message.Contains("Published website"), "Absent optional metadata must not be invented");
        runtime = new PatchRuntime(new PatchEngine(scene), messages, "0.5.0", "game-build");
        runtime.Apply(ScenePatchFile.Replace("\"active\":false", "\"futureOperation\":true"), source);
        runtime.Apply("{broken", source);
        runtime.Apply(ScenePatchFile.Replace("\"formatVersion\":1", "\"formatVersion\":2"), source);
        runtime.Apply(ScenePatchFile.Replace("\"mapId\":\"map\"", "\"mapId\":\"other\""), source);
        Check(messages.Rows.Count == 1 && scene.MutationCalls == 0, "Unknown content, unreadable formats and inapplicable maps are reported only in the native map editor and never mutate");
    }
    static void EarlyRepairAppliesRenameBeforeBindingWithoutRepeating() {
        var world = new FakeMarkerWorld();
        var sign = new FakeMarker { Id = "shared", Segment = "missing" };
        var peer = new FakeMarker { Id = "shared", Segment = "Sjdl" };
        world.Objects["sign"] = new List<object> { sign };
        world.Objects["yard"] = new List<object> { peer };
        world.Load(peer);
        var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
        var target = new TargetIdentity("scene", "sign", "Track.TrackMarker", TrackMarkerScene.Structure);
        const string json = @"{
            ""formatVersion"":1,""sourceMap"":{""mapId"":""map""},""modifications"":{
                ""bind"":{""target"":{""scene"":""scene"",""path"":""sign"",""component"":""Track.TrackMarker""},
                    ""dependsOn"":[""rename""],""relationships"":{""trackMarker"":{""segment"":""Nnew"",""end"":""a"",""distance"":10}}},
                ""rename"":{""target"":{""scene"":""scene"",""path"":""yard"",""component"":""Track.TrackMarker""},
                    ""dependsOn"":[],""markerId"":""yard""}
            }}";
        world.Segments.Remove("Nnew");
        var deferred = engine.BeforeNativeCheck(json, "fixture", target);
        Check(deferred.Outcomes.Count == 0 && deferred.EarlyRouteUnavailable.Contains("Nnew") &&
            world.Mutations == 0 && peer.Id == "shared" && sign.Segment == "missing",
            "An unavailable binding must leave the prerequisite rename and native warning state untouched");
        world.Segments["Nnew"] = new List<double> { 120 };
        var early = engine.BeforeNativeCheck(json, "fixture", target);
        Check(early.Outcomes.TryGetValue("bind", out var binding) && binding.Applied &&
            peer.Id == "yard" && sign.Segment == "Nnew", "The native check must see the prerequisite rename and repaired binding");
        var mutations = world.Mutations;
        var normal = engine.Apply(json, "fixture");
        Check(normal.Outcomes.Count == 2 && normal.Outcomes.Values.All(o => o.Applied) && world.Mutations == mutations,
            "The normal pass must confirm both early operations without writing them again");
        var revised = engine.Apply(json.Replace(@"""distance"":10", @"""distance"":20"), "fixture");
        Check(revised.Outcomes["bind"].Applied && sign.Distance == 20 && world.Mutations > mutations,
            "A new file revision must apply its changed values");
    }
    static void EarlyRepairIgnoresOnlyAnInvalidOverlappingDefinition() {
        const string targetJson = @"{""scene"":""scene"",""path"":""sign"",""component"":""Track.TrackMarker""}";
        var target = new TargetIdentity("scene", "sign", "Track.TrackMarker", TrackMarkerScene.Structure);
        foreach (var (activity, shouldApplyEarly) in new[] { ("\"invalid\"", true), ("false", false) }) {
            var world = new FakeMarkerWorld();
            var sign = new FakeMarker { Id = "Whistle", Segment = "missing" };
            world.Objects["sign"] = new List<object> { sign };
            var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
            var json = @"{""formatVersion"":1,""sourceMap"":{""mapId"":""map""},""modifications"":{
                ""other"":{""target"":" + targetJson + @",""dependsOn"":[],""active"":" + activity + @"},
                ""repair"":{""target"":" + targetJson + @",""dependsOn"":[],
                ""relationships"":{""trackMarker"":{""segment"":""Nnew"",""end"":""a"",""distance"":10}}}}}";
            var early = engine.BeforeNativeCheck(json, "fixture", target);
            Check((early.Outcomes.TryGetValue("repair", out var repair) && repair.Applied) == shouldApplyEarly &&
                sign.Segment == (shouldApplyEarly ? "Nnew" : "missing") && !early.Outcomes.ContainsKey("other"),
                "Only a separately invalid definition leaves an overlapping repair safe to apply before the native read");
            var normal = engine.Apply(json, "fixture");
            Check(normal.Outcomes["repair"].Applied && sign.Segment == "Nnew" && normal.Outcomes["other"].Applied == !shouldApplyEarly,
                "Normal application still accounts for both definitions");
        }
    }

    static void EarlyCheckUsesCompleteScenePatchFileProtection() {
        var world = new FakeMarkerWorld();
        var marker = new FakeMarker { Id = "sign", Segment = "missing" };
        world.Objects["sign"] = new List<object> { marker }; world.Segments["replacement"] = new List<double> { 100 };
        var messages = new Messages();
        var engine = new PatchEngine(new TrackMarkerScene(world, Capability.Checked));
        var runtime = new PatchRuntime(engine, messages, "0.5.0", "game-build");
        var source = new PatchSource("example/mod", "Example Mod", "2.1");
        var json = "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"map\"},\"modifications\":{\"repair\":{\"target\":{\"scene\":\"scene\",\"path\":\"sign\",\"component\":\"Track.TrackMarker\",\"structure\":\"track-marker-v1\"},\"dependsOn\":[],\"relationships\":{\"trackMarker\":{\"segment\":\"replacement\",\"end\":\"a\",\"distance\":10}}}}}";
        var target = new TargetIdentity("scene", "sign", "Track.TrackMarker", "track-marker-v1");
        runtime.BeforeNativeCheck(json.Substring(0, json.Length - 2) + ",\"\":{}}}", source, target);
        Check(marker.Segment == "missing", "An invalid complete scene patch file must not repair even a valid early entry");
        var result = runtime.BeforeNativeCheck(json, source, target);
        // The controlled native check runs after the public callback and remains enabled for unresolved cases.
        Check(result.Outcomes["repair"].Applied && marker.Segment == "replacement" && world.Registrations(marker).Count == 1, "The original native check must observe the repaired binding and registration");
        Check(messages.Rows.Count == 0, "A successful early repair must not create a patch failure diagnostic");
        runtime.Apply(json, source);
        Check(world.Registrations(marker).Count == 1, "The later world-load callback must converge without duplicate graph registrations");
        var mapEditor = new NativeMapEditor(); var session = new PatchEditingSession(engine, mapEditor, new Store { Patch = json }); mapEditor.Session = session;
        Check(session.Remove(target).Applied && marker.Segment == "missing" && world.Registrations(marker).Count == 0, "scene patch editing removal after early repair restores the original underlying binding and registration");
        var unresolved = new FakeMarker { Id = "unpatched", Segment = "missing" };
        world.Objects["unpatched"] = new List<object> { unresolved };
        var skipped = runtime.BeforeNativeCheck(json, source, new TargetIdentity("scene", "unpatched", "Track.TrackMarker", "track-marker-v1"));
        Check(skipped.Outcomes.Count == 0 && unresolved.Segment == "missing" && messages.Rows.Count == 0, "Unpatched broken relationships remain the game's diagnostic responsibility");
        var badRuntime = new PatchRuntime(new PatchEngine(new TrackMarkerScene(world, Capability.Checked)), messages, "0.5.0", "game-build");
        badRuntime.Apply(json.Replace("\"segment\":\"replacement\"", "\"segment\":\"absent\""), source);
        Check(messages.Rows.Count == 1 && messages.Rows[0].Cause == FailureCause.InvalidDefinition, "A supplied missing replacement reference is an invalid definition, with no mutation");
    }
}
