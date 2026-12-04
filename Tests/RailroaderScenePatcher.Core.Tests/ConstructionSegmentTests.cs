// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// The construction segments of a rail bridge construction as a relationship: omitted keeps the controller's native
// segments, an explicit reference replaces the set with exactly the selected segments, and an explicit detach is refused.
// Whole scene patch files apply against the controlled rail bridges of RailBridgeTests, whose construction controllers
// name their segments, and a controlled track graph that holds the loaded segment ids. The native split of Bryson
// Bridge 1's segment S-bryson leaves the halves S-bryson-a and S-bryson-b, as GraphEditor.SubdivideSegment does: the old
// id is gone and both halves have new ids.
static class ConstructionSegmentTests {
    const string SceneName = "BushnellWhittier-MapManager", Bryson = "World/Large Scenery/Bryson/Bridge 1", Almond = "World/Large Scenery/Almond Bridge";
    static TargetIdentity GroupId(string path) => new TargetIdentity(SceneName, path, SceneObjects.ComponentType, SceneObjects.Structure);
    static string Segments(string id, string path, string relationship, string extra = "") =>
        SceneMod(id, SceneName, path, SceneObjects.ComponentType, SceneObjects.Structure, extra: "\"relationships\":{\"constructionSegments\":" + relationship + "}" + extra);
    static string Ids(IEnumerable<string> ids) => ids == null ? "none" : String.Join(",", ids);

    static void FileRoutesRefuseADetach() {
        KeyValuePair<string, (FailureKind, string)> Failed(string key, FailureKind kind, string reason) => new KeyValuePair<string, (FailureKind, string)>(key, (kind, reason));
        var mixed = FilePanelState.FileVersionApplied(null, 1, new[] { Failed("b", FailureKind.Refused, "Reason one"), Failed("c", FailureKind.Refused, "Reason two."), Failed("d", FailureKind.IncompleteCleanup, "Reason three"), Failed("e", FailureKind.Restored, "Reason four") });
        Assert(mixed.Contains("2") && mixed.Contains("b (Reason one)") && mixed.Contains("c (Reason two)") && mixed.Contains("e (Reason four)") && mixed.Contains("d (Reason three)"), "Footer groups failure kinds separately");
        Assert(FilePanelState.FileVersionApplied("Map mismatch", 0, new KeyValuePair<string, (FailureKind, string)>[0]).Contains("Map mismatch"), "Map mismatch is reported");
        foreach (var (relationship, isDetach) in new[] { ("{\"detach\":true}", true), ("{\"segments\":[\"S-gone\"]}", false) }) {
            var f = Split(); var store = new Store(); var mapEditor = new NativeMapEditor();
            var session = new PatchEditingSession(f.Engine, mapEditor, store); mapEditor.Session = session;
            string Now() => String.Join(",", f.World.SegmentsOf[f.Bridge1].OrderBy(x => x, StringComparer.Ordinal));
            store.Patch = Doc(Segments("bad", Bryson, relationship)); session.CheckFileVersion();
            var used = session.UseFileVersion();
            var outcome = session.LastVersionApplication?.Outcomes?["bad"];
            Assert(used.Applied && outcome != null && !outcome.Applied && outcome.Failure == FailureKind.Refused && f.World.SegmentWrites == 0 && Now() == "S-bryson"
                && (!isDetach || outcome.Error == ConstructionSegmentRule.NoDetach), "Use file version refuses " + relationship + " before mutation");
            Assert(FilePanelState.FileVersionApplied(session.LastVersionApplication).Contains("bad (") && session.Changes(GroupId(Bryson)).Single().StartsWith(FailureLabels.Of(FailureKind.Refused), StringComparison.Ordinal),
                "Footer and Changes tab report the refusal");
            var afterUse = session.Outstanding(mapEditor.NativeDirty).ToArray(); var dirtyAfterUse = mapEditor.IsDirty;
            Assert(session.Remove(GroupId(Bryson)).Applied && Now() == "S-bryson" && !session.HasConstructionSegments(GroupId(Bryson)) && mapEditor.IsDirty, "Remove removes refused modification");
            mapEditor.Undo();
            Assert(session.IncompleteOperation == null && Now() == "S-bryson" && f.World.SegmentWrites == 0
                && session.HasConstructionSegments(GroupId(Bryson)) && mapEditor.IsDirty == dirtyAfterUse && session.Outstanding(mapEditor.NativeDirty).SequenceEqual(afterUse),
                "Undo puts refused modification back with matching persistence");
            mapEditor.Redo();
            Assert(session.IncompleteOperation == null && Now() == "S-bryson" && !session.HasConstructionSegments(GroupId(Bryson)) && mapEditor.IsDirty, "Redo removes it again");
            Assert(session.Edit(GroupId(Almond), new Placement(new[] { 3500.0, 540, 4400 }, new[] { 0.0, 0, 0, 1 }), null).Applied, "Later edit applies");
            for (var round = 0; round < 3; round++) {
                mapEditor.Undo(); mapEditor.Undo(); mapEditor.Redo(); mapEditor.Redo();
                Assert(session.IncompleteOperation == null && Now() == "S-bryson" && f.World.SegmentWrites == 0, "Round " + round + " Undo/Redo stays complete");
            }
            mapEditor.Undo(); mapEditor.Undo();
            Assert(session.IncompleteOperation == null && mapEditor.IsDirty == dirtyAfterUse && session.Outstanding(mapEditor.NativeDirty).SequenceEqual(afterUse), "Back at file version");
            var g = Split(); var importStore = new Store(); var importEditor = new NativeMapEditor();
            var importing = new PatchEditingSession(g.Engine, importEditor, importStore); importEditor.Session = importing;
            importStore.Patch = Doc(Segments("bad", Bryson, relationship)); importing.CheckFileVersion();
            Assert(importing.OpenImport().Applied, "Import opens");
            var imported = importing.ApplyImport();
            Assert(!imported.Applied && imported.Failure == FailureKind.Refused && g.World.SegmentWrites == 0, "Import refuses " + relationship + " before mutation");
        }
    }

    static void StaleRefusalLeavesAMissingTargetIncomplete() {
        var f = Split(); var store = new Store(); var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store); mapEditor.Session = session;
        var girder = new TargetIdentity(SceneName, RailBridgeTests.Girder, SceneObjects.ComponentType, SceneObjects.Structure);
        Assert(session.Edit(girder, new Placement(new[] { 4100.0, 529, 5667 }, new[] { 0.0, 0, 0, 1 }), null).Applied && session.Remove(girder).Applied, "Plate girder edit and removal apply");
        f.World.PlacementRefused[f.Bridge1] = "S-gone placement refused";
        var refused = session.Edit(GroupId(Bryson), new Placement(new[] { 3500.0, 540, 4400 }, new[] { 0.0, 0, 0, 1 }), null);
        Assert(!refused.Applied && refused.Failure == FailureKind.Refused, "Bryson move is refused");
        f.World.Objects.Remove(RailBridgeTests.Girder);
        mapEditor.Undo();
        Assert(session.IncompleteOperation != null && !session.IncompleteOperation.Contains("S-gone"), "Undo for missing target stays incomplete with its own reason");
    }

    internal static RailBridgeTests.Bridges Split() {
        var f = new RailBridgeTests.Bridges();
        f.World.Graph["S-bryson-a"] = 1; f.World.Graph["S-bryson-b"] = 1; f.World.Graph["S-almond"] = 1; f.World.Graph["S-twin"] = 2;
        f.World.SegmentsOf[f.Bridge1] = new[] { "S-bryson" }; f.World.SegmentsOf[f.AlmondRoot] = new[] { "S-almond" };
        return f;
    }

    public static void Run() {
        ReferenceReplacesTheSet();
        RefusalsComeBeforeMutation();
        FailuresRestoreThePriorSet();
        IncompleteCleanupBlocksTheRetryUntilRecheck();
        AWorldReloadReleasesTheBlockedRetry();
        RepairInScenePatchEditing();
        FileRoutesRefuseADetach();
        StaleRefusalLeavesAMissingTargetIncomplete();
        ElaControllerHoldsOnlyItsSegments();
        ConnectionsTabTexts();
        Console.WriteLine("PASS: construction segments");
    }

    sealed class Scenery : FakeTargetWorld<ObjectState>, IConstructionSegmentWorld {
        public string[] Ids = { "S-ela" };
        public readonly object Controller = new object();
        public readonly Dictionary<string, int> Graph = new Dictionary<string, int>(StringComparer.Ordinal) { ["S-ela"] = 1, ["S-ela-a"] = 1, ["S-ela-b"] = 1 };
        public int Writes;
        string[] native;
        public Scenery() { RequiredScene = SceneName; Add(Ela, Controller); }
        public override ObjectState Observe(object controller) => new ObjectState(new Placement(new[] { 10.0, 20, 30 }, new[] { 0.0, 0, 0, 1 }), true);
        protected override void ApplyActive(object target, bool active) => throw new NotSupportedException();
        protected override void ApplyPlacement(object target, Placement placement) => throw new NotSupportedException();
        public IReadOnlyList<string> ConstructionSegments(object target) => ReferenceEquals(target, Controller) ? Ids.ToArray() : null;
        public IReadOnlyList<string> NativeConstructionSegments(object target) => native ?? (native = Ids.ToArray());
        public int SegmentMatches(string id) => Graph.TryGetValue(id, out var count) ? count : 0;
        public void SetConstructionSegments(object target, IReadOnlyList<string> ids) { NativeConstructionSegments(target); Writes++; Ids = ids.ToArray(); }
    }
    const string Ela = "World/Large Scenery/Ela/Ela Bridge Scenery";
    static void ElaControllerHoldsOnlyItsSegments() {
        string Item(string id, double[] pos = null, bool? active = null, string extra = "") =>
            SceneMod(id, SceneName, Ela, ConstructionSceneryScene.ComponentType, ConstructionSceneryScene.Structure, pos, active: active, extra: extra);
        var world = new Scenery(); var scene = new SceneCapabilities(() => world.MapIds, null); scene.Add(new ConstructionSceneryScene(world)); var engine = new PatchEngine(scene);
        var result = engine.Apply(Doc(Item("segments", extra: "\"relationships\":{\"constructionSegments\":{\"segments\":[\"S-ela-a\",\"S-ela-b\"]}}"),
            Item("move", new[] { 0.0, 0, 0 }), Item("off", active: false)));
        Assert(result.Outcomes["segments"].Applied && String.Join(",", world.Ids) == "S-ela-a,S-ela-b", "Ela controller takes construction segments");
        Assert(!result.Outcomes["move"].Applied && result.Outcomes["move"].Failure == FailureKind.Refused && result.Outcomes["move"].Error == ConstructionSceneryScene.NoPlacement, "Placement of controller is refused");
        Assert(!result.Outcomes["off"].Applied && result.Outcomes["off"].Failure == FailureKind.Refused && result.Outcomes["off"].Error == ConstructionSceneryScene.NoActivity, "Activity of controller is refused");
        Assert(world.Writes == 1, "Only segments were written");
        var detached = new Scenery(); var detachScene = new SceneCapabilities(() => detached.MapIds, null); detachScene.Add(new ConstructionSceneryScene(detached));
        var refused = new PatchEngine(detachScene).Apply(Doc(Item("detach", extra: "\"relationships\":{\"constructionSegments\":{\"detach\":true}}"))).Outcomes["detach"];
        Assert(!refused.Applied && refused.Error == ConstructionSegmentRule.NoDetach && detached.Writes == 0, "Ela controller refuses detach before mutation");
        var unloaded = new Scenery { Refused = "The controller's scene isn't loaded." }; var unloadedScene = new SceneCapabilities(() => unloaded.MapIds, null); unloadedScene.Add(new ConstructionSceneryScene(unloaded));
        var preflight = new PatchEngine(unloadedScene).Apply(Doc(Item("segments", extra: "\"relationships\":{\"constructionSegments\":{\"segments\":[\"S-ela-a\"]}}"))).Outcomes["segments"];
        Assert(!preflight.Applied && preflight.Failure == FailureKind.Refused && unloaded.Writes == 0 && String.Join(",", unloaded.Ids) == "S-ela", "Preflight refusal changes nothing");
        var edited = new Scenery(); var editedScene = new SceneCapabilities(() => edited.MapIds, null); editedScene.Add(new ConstructionSceneryScene(edited));
        var mapEditor = new NativeMapEditor(); var session = new PatchEditingSession(new PatchEngine(editedScene), mapEditor, new Store()); mapEditor.Session = session;
        var id = new TargetIdentity(SceneName, Ela, ConstructionSceneryScene.ComponentType, ConstructionSceneryScene.Structure);
        Assert(session.SetConstructionSegments(id, new[] { "S-ela-b" }, null).Applied && String.Join(",", edited.Ids) == "S-ela-b"
            && session.MinimumPatcherVersion == ConstructionSegmentRule.RequiredVersion
            && session.Remove(id).Applied && String.Join(",", edited.Ids) == "S-ela", "Ela controller repair and removal work in editing");
    }

    static void RepairInScenePatchEditing() {
        var f = Split(); var store = new Store(); var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store); mapEditor.Session = session;
        var all = new[] { PatchEditingSession.NativeData, PatchEditingSession.PatchData, PatchEditingSession.Metadata };
        void Persistence(bool dirty, string[] outstanding, string step) =>
            Assert(mapEditor.IsDirty == dirty && session.Outstanding(mapEditor.NativeDirty).SequenceEqual(outstanding), step + ": dirty=" + mapEditor.IsDirty);
        string Now() => String.Join(",", f.World.SegmentsOf[f.Bridge1].OrderBy(s => s, StringComparer.Ordinal));
        var refused = session.SetConstructionSegments(GroupId(Bryson), new[] { "S-bryson-a", "S-gone" }, null);
        Assert(!refused.Applied && refused.Failure == FailureKind.Refused && store.Patch == null && !mapEditor.IsDirty && f.World.SegmentWrites == 0, "Preflight refusal leaves scene and file unchanged");
        var detach = session.SetConstructionSegments(GroupId(Bryson), null, null, detach: true);
        Assert(!detach.Applied && detach.Failure == FailureKind.Refused && !mapEditor.IsDirty, "Explicit detachment is refused before mutation");
        var repair = session.SetConstructionSegments(GroupId(Bryson), new[] { "S-bryson-b", "S-bryson-a" }, null);
        Assert(repair.Applied && Now() == "S-bryson-a,S-bryson-b" && session.ConstructionSegmentsOf(GroupId(Bryson)).Display == "S-bryson-a, S-bryson-b" && session.HasConstructionSegments(GroupId(Bryson)),
            "Repair to both halves applies and reads back");
        Assert(session.Changes(GroupId(Bryson)).Any(c => c.Contains("S-bryson") && c.Contains("S-bryson-a") && c.Contains("S-bryson-b")), "Changes tab names repair");
        Persistence(true, all, "After repair");
        mapEditor.Undo(); Assert(Now() == "S-bryson", "Undo returns segment set"); Persistence(false, new string[0], "After Undo");
        mapEditor.Redo(); Assert(Now() == "S-bryson-a,S-bryson-b", "Redo reapplies repair"); Persistence(true, all, "After Redo");
        Assert(session.Remove(GroupId(Bryson)).Applied && Now() == "S-bryson" && !session.HasConstructionSegments(GroupId(Bryson)), "Remove returns native segment set");
        mapEditor.Undo(); Assert(Now() == "S-bryson-a,S-bryson-b", "Undo of removal reapplies repair");
        Assert(session.Edit(GroupId(Bryson), new Placement(new[] { 3500.0, 540, 4400 }, new[] { 0.0, 0, 0, 1 }), null).Applied, "Move of repaired bridge applies");
        Assert(mapEditor.Save() == null && store.Info.Contains("crankyant/scene-patcher >=" + ConstructionSegmentRule.RequiredVersion) && (int)JObject.Parse(store.Patch)["formatVersion"] == 1,
            "Save keeps format version 1 and raises dependency");
        var item = (JObject)JObject.Parse(store.Patch)["modifications"].First.First;
        Assert(item.Properties().Select(p => p.Name).SequenceEqual(new[] { "target", "relationships", "placement", "dependsOn" })
            && item["relationships"]["constructionSegments"]["segments"].Select(s => (string)s).SequenceEqual(new[] { "S-bryson-a", "S-bryson-b" }),
            "Save writes relationship in canonical order and segments in ordinal order");
        Persistence(false, new string[0], "After Save");
        var fresh = Split();
        var reload = fresh.Engine.Apply(store.Patch);
        Assert(reload.Outcomes.Values.Single().Applied && fresh.World.SegmentsOf[fresh.Bridge1].OrderBy(s => s, StringComparer.Ordinal).SequenceEqual(new[] { "S-bryson-a", "S-bryson-b" }), "Reload reproduces repair");
        var strict = new Store { Info = "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.9.0\"]}}" };
        var other = Split(); var strictEditor = new NativeMapEditor(); var kept = new PatchEditingSession(other.Engine, strictEditor, strict); strictEditor.Session = kept;
        Assert(kept.SetConstructionSegments(GroupId(Bryson), new[] { "S-bryson-a" }, null).Applied && strictEditor.Save() == null && strict.Info.Contains(">=0.9.0") && !strict.Info.Contains(">=" + ConstructionSegmentRule.RequiredVersion),
            "Stricter existing constraint is retained");
        Assert(kept.SetConstructionSegments(GroupId(Bryson), null, null).Applied && String.Join(",", other.World.SegmentsOf[other.Bridge1]) == "S-bryson", "Clearing returns native set");
        var same = kept.SetConstructionSegments(GroupId(Bryson), new[] { "S-bryson" }, null);
        Assert(same.Applied && (same.Unchanged || same.Reverted), "Setting native set stores no modification");
    }

    static void RefusalsComeBeforeMutation() {
        foreach (var (what, path, relationship) in new[] {
            ("missing segment", Bryson, "{\"segments\":[\"S-bryson-a\",\"S-bryson-gone\"]}"),
            ("ambiguous segment", Bryson, "{\"segments\":[\"S-bryson-a\",\"S-twin\"]}"),
            ("detach", Bryson, "{\"detach\":true}"),
            ("duplicate segment", Bryson, "{\"segments\":[\"S-bryson-a\",\"S-bryson-a\"]}"),
            ("empty set", Bryson, "{\"segments\":[]}"),
            ("bridge without controller", RailBridgeTests.Girder, "{\"segments\":[\"S-bryson-a\"]}")
        }) {
            var f = Split();
            var result = f.Engine.Apply(Doc(Segments("edit", path, relationship), SceneMod("other", SceneName, Almond, SceneObjects.ComponentType, SceneObjects.Structure, active: false)));
            var outcome = result.Outcomes["edit"];
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && f.World.SegmentWrites == 0
                && Ids(f.World.SegmentsOf[f.Bridge1]) == "S-bryson" && Ids(f.World.SegmentsOf[f.AlmondRoot]) == "S-almond"
                && result.Outcomes["other"].Applied && !f.AlmondRoot.Active,
                what + " is refused before mutation while other modifications apply");
        }
        var native = Split();
        var back = native.Engine.Apply(Doc(Segments("native", Bryson, "{\"segments\":[\"S-bryson\"]}")));
        Assert(back.Outcomes["native"].Applied && native.World.SegmentWrites == 0, "Native set is accepted as it stands");
    }

    static void FailuresRestoreThePriorSet() {
        var f = Split(); f.World.ThrowAfterPlacement = true;
        var doc = RepairWithMove();
        var failed = f.Engine.Apply(doc).Outcomes["repair"];
        Assert(!failed.Applied && failed.Failure == FailureKind.Restored && Ids(f.World.SegmentsOf[f.Bridge1]) == "S-bryson" && f.World.SegmentWrites == 2,
            "Failed-attempt restoration returns captured prior segment set");
        var sticky = Split(); sticky.World.ThrowAfterPlacement = true; sticky.World.StickySegments = true;
        var left = sticky.Engine.Apply(doc).Outcomes["repair"];
        Assert(!left.Applied && left.Failure == FailureKind.IncompleteCleanup && left.Remaining.Any(line => line.Contains("S-bryson-a") && line.Contains("S-bryson-b") && line.Contains("S-bryson")),
            "Unverified restoration names remaining construction segments");
        sticky.World.ThrowAfterPlacement = false;
        var blocked = sticky.Engine.Apply(doc).Outcomes["repair"];
        Assert(!blocked.Applied && blocked.Failure == FailureKind.AlreadyFailed && sticky.World.SegmentWrites == 2, "Retry is blocked within the load");
    }

    static string RepairWithMove(string id = "repair") =>
        Doc(Segments(id, Bryson, "{\"segments\":[\"S-bryson-a\",\"S-bryson-b\"]}", "," + FixedPlacement(new[] { 3500.0, 540, 4400 })));

    static void IncompleteCleanupBlocksTheRetryUntilRecheck() {
        var f = Split(); var store = new Store(); var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store); mapEditor.Session = session;
        string Now() => String.Join(",", f.World.SegmentsOf[f.Bridge1].OrderBy(s => s, StringComparer.Ordinal));
        store.Patch = RepairWithMove(); session.CheckFileVersion();
        f.World.ThrowAfterPlacement = true; f.World.StickySegments = true;
        Assert(session.UseFileVersion().Applied, "Use file version runs");
        var outcome = session.LastVersionApplication?.Outcomes?["repair"];
        Assert(outcome != null && !outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup && outcome.Remaining.Any(l => l.Contains("S-bryson-a") && l.Contains("S-bryson")),
            "Incomplete cleanup reports remaining construction segments");
        var blocked = session.SetConstructionSegments(GroupId(Bryson), new[] { "S-bryson-a" }, null);
        Assert(!blocked.Applied && blocked.Failure == FailureKind.Blocked && Now() == "S-bryson-a,S-bryson-b", "Retry on bridge is blocked until cleanup is verified");
        f.World.StickySegments = false;
        Assert(session.Recheck(GroupId(Bryson)).Applied && Now() == "S-bryson-a,S-bryson-b" && Near(f.At(f.Bridge1), new[] { 3500.0, 540, 4400 }),
            "Recheck verifies bridge against scene patch file");
        Assert(session.SetConstructionSegments(GroupId(Bryson), new[] { "S-bryson-a" }, null).Applied && Now() == "S-bryson-a", "After Recheck retry applies");
    }

    static void AWorldReloadReleasesTheBlockedRetry() {
        var f = Split(); f.World.ThrowAfterPlacement = true; f.World.StickySegments = true;
        Assert(f.Engine.Apply(RepairWithMove(), "pack").Outcomes["repair"].Failure == FailureKind.IncompleteCleanup, "Attempt leaves incomplete cleanup");
        f.Engine.Reenter();
        Assert(f.Engine.Apply(RepairWithMove(), "pack").Outcomes["repair"].Failure == FailureKind.Blocked, "Over retained world retry stays blocked");
        var reloaded = Split();
        foreach (var path in new[] { Bryson, Bryson + "/Abutments", Bryson + "/Steel", Bryson + "/Steel/Plate Girder E (4)" }) {
            if (reloaded.World.Objects.ContainsKey(path)) f.World.Objects[path] = reloaded.World.Objects[path];
            if (reloaded.World.PartsAt.ContainsKey(path)) f.World.PartsAt[path] = reloaded.World.PartsAt[path];
        }
        f.World.SegmentsOf[reloaded.Bridge1] = new[] { "S-bryson" }; f.World.SetActive(reloaded.Bridge1, true);
        f.World.StickySegments = false; f.World.SegmentWrites = 0;
        var release = f.Engine.Reenter();
        Assert(release.Released > 0 && release.Failures.Count == 0, "Next load attempt releases reloaded bridge");
        Assert(f.Engine.Apply(RepairWithMove(), "pack").Outcomes["repair"].Applied && Ids(f.World.SegmentsOf[reloaded.Bridge1].OrderBy(s => s, StringComparer.Ordinal)) == "S-bryson-a,S-bryson-b",
            "After reload retry applies repair");
        var first = Split(); first.World.ThrowAfterPlacement = true; first.World.StickySegments = true;
        Assert(first.Engine.Apply(RepairWithMove(), "pack").Outcomes["repair"].Failure == FailureKind.IncompleteCleanup, "First session leaves incomplete cleanup");
        var next = Split();
        Assert(next.Engine.Apply(RepairWithMove(), "pack").Outcomes["repair"].Applied && Ids(next.World.SegmentsOf[next.Bridge1].OrderBy(s => s, StringComparer.Ordinal)) == "S-bryson-a,S-bryson-b",
            "New session applies repair");
    }

    static void ReferenceReplacesTheSet() {
        var f = Split();
        var moved = f.Engine.Apply(Doc(SceneMod("move", SceneName, Bryson, SceneObjects.ComponentType, SceneObjects.Structure, new[] { 3500.0, 540, 4400 })));
        Assert(moved.Outcomes["move"].Applied && Ids(f.World.SegmentsOf[f.Bridge1]) == "S-bryson" && f.World.SegmentWrites == 0, "Omitted setting keeps native segments");
        var repair = Doc(Segments("repair", Bryson, "{\"segments\":[\"S-bryson-b\",\"S-bryson-a\"]}"));
        Assert(f.Engine.Apply(repair).Outcomes["repair"].Applied && f.World.SegmentsOf[f.Bridge1].OrderBy(s => s, StringComparer.Ordinal).SequenceEqual(new[] { "S-bryson-a", "S-bryson-b" })
            && f.World.SegmentWrites == 1 && Ids(f.World.SegmentsOf[f.AlmondRoot]) == "S-almond", "Reference replaces set without touching other construction");
        f.Engine.Reenter();
        Assert(f.Engine.Apply(repair).Outcomes["repair"].Applied && f.World.SegmentsOf[f.Bridge1].Length == 2 && f.World.SegmentWrites == 1, "Repeated application writes nothing more");
        Assert(f.Scene.Read(f.Scene.Resolve(GroupId(Bryson)).Single()).Segments.Ids.Count == 2, "Group reads its construction segments");
    }

    static void ConnectionsTabTexts() {
        var bound = CommandBand.BoundSegments(new[] { "Marker segment=S1; end=a; distance=2", "Lower segment=S2", "Upper segment=S3; end=b",
            CommandBand.SegmentBinding("S4", true), CommandBand.SegmentBinding("S5", false), "Construction segment=S6", "Storage piles=0", "Construction target World/Steel" });
        Assert(bound.SequenceEqual(new[] { "S1", "S2", "S3", "S4", "S5", "S6" }), "Every current binding is a bound segment");
        SelectionCandidate Track(string id) => new SelectionCandidate(new object(), SelectionIdentity.Graph(SelectionKind.TrackSegment, id), id);
        var tracks = new[] { Track("S4"), Track("S5"), Track("S7") };
        var offered = SelectionOffers.For(tracks, false, new[] { SelectionIdentity.Graph(SelectionKind.TrackSegment, "S4"), SelectionIdentity.Graph(SelectionKind.TrackSegment, "S5") });
        Assert(offered.Select(c => c.Identity.Identifier).SequenceEqual(new[] { "S7" }), "Current construction segments are no candidates");
        Assert(CommandBand.SegmentIds(" S-a, S-b  S-c,,S-a ").SequenceEqual(new[] { "S-a", "S-b", "S-c", "S-a" }), "Field reads comma/space-separated ids");
        Assert(CommandBand.SegmentText(new[] { "S-b", "S-a" }) == "S-a, S-b", "Field shows set in ordinal order");
        Assert(CommandBand.AddSegment("S-a", "S-b") == "S-a, S-b" && CommandBand.AddSegment("S-a, S-b", "S-a") == "S-a, S-b" && CommandBand.AddSegment("", "S-a") == "S-a", "Picked adds segment once");
        SceneObservation ObserveSegments(string[] ids, ISet<string> known) => new SceneObservation(new object(), GroupId(Bryson),
            "Scene object", true, Array.Empty<double>(), Array.Empty<double>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "Construction segments",
            new SceneObservationDetails { ConnectionReferences = ids.Select(id => ObservedReference.ForId("Construction segment", ReferenceKind.Segment, id, ReferenceReadout.Membership(id, known), isBinding: true)) });
        var bridge = ObserveSegments(new[] { "cjwp8g", "S-a" }, new HashSet<string>(StringComparer.Ordinal) { "S-a" });
        Assert(bridge.MissingConstructionSegments.SequenceEqual(new[] { "cjwp8g" }), "Observation identifies missing segment");
        var picked = CommandBand.AddSegment("cjwp8g, S-a", "Sg6u0gppt", bridge.MissingConstructionSegments);
        Assert(picked == "S-a, Sg6u0gppt" && CommandBand.AddSegment(picked, "Sg6u04j9v", bridge.MissingConstructionSegments) == "S-a, Sg6u0gppt, Sg6u04j9v"
            && CommandBand.AddSegment("S-a, typed", "S-b", bridge.MissingConstructionSegments) == "S-a, typed, S-b", "Picked replaces missing segment and keeps others");
        var known = new HashSet<string>(new[] { "Six2y7zi0", "Six2ykbyk" }, StringComparer.Ordinal);
        var elaObservation = ObserveSegments(new[] { "31lvmw" }, known);
        var elaPicked = CommandBand.AddSegment(CommandBand.AddSegment("31lvmw", "Six2y7zi0", elaObservation.MissingConstructionSegments), "Six2ykbyk", elaObservation.MissingConstructionSegments);
        Assert(elaPicked == "Six2y7zi0, Six2ykbyk" && CommandBand.SegmentsReason(null, elaPicked, elaObservation.BoundSegmentIds.ToArray()) == null,
            "Picked drops Ela controller's missing segment and Set is offered");
        Assert(CommandBand.SegmentsReason(null, "", new[] { "S-a" }) != null && CommandBand.SegmentsReason(null, "S-b, S-a", new[] { "S-a", "S-b" }) != null
            && CommandBand.SegmentsReason(null, "S-a, S-c", new[] { "S-a", "S-b" }) == null && CommandBand.SegmentsReason("Inspect an object first.", "S-c", new[] { "S-a" }) == "Inspect an object first."
            && CommandBand.ClearSegmentsReason(false) != null && CommandBand.ClearSegmentsReason(true) == null, "SegmentsReason and ClearSegmentsReason enforce field rules");
        foreach (var structure in new[] { ConstructionSceneryScene.Structure, LocationSigns.Structure, BridgeScene.Structure, TrackMarkerScene.Structure, MilepostScene.Structure,
            CrossingCoverageScene.Structure, CrossingPadScene.Structure, SceneObjects.Structure, ChildObjects.Structure, StationMapIconRules.Structure, SpawnPoints.Structure,
            ExistingEquipmentScene.MastStructure, ExistingEquipmentScene.BellStructure })
            Assert(CommandBand.EditableStructure(structure), "Editable: " + structure);
        Assert(!CommandBand.EditableStructure(null) && !CommandBand.EditableStructure(StarterPlacementScene.Structure), "Null or starter placement is not editable here");
        var controllerEdits = SupportedEdits.Of(EditEntries.Of(SceneFamilies.BridgeConstruction, ConstructionSceneryScene.Structure, CommandBand.ConstructionSceneryOperations));
        Assert(SupportedEdits.ReasonOf(controllerEdits, SupportedEdits.Move) != null && SupportedEdits.ModeBlock(controllerEdits, CommandBand.NumericMode, true) == null, "Numeric stays open for Ela controller while Move is blocked");
        var ela = new TargetIdentity(SceneName, Ela, ConstructionSceneryScene.ComponentType, ConstructionSceneryScene.Structure);
        foreach (var task in Enum.GetValues(typeof(GuidedTaskKind)).Cast<GuidedTaskKind>())
            Assert(GuidedTaskState.TargetBlock(task, ela) != null, "Guided task " + task + " of Ela controller is unavailable");
        Assert(GuidedTaskState.Tasks.Count == 8 && GuidedTaskState.TargetBlock(GuidedTaskKind.Placement, GroupId(Bryson)) == null && CommandBand.InspectionOnlyRefusal(SceneFamilies.BridgeConstruction, false) == null,
            "Task count, rail bridge move, and inspection refusal hold");
        for (var mode = 0; mode < 4; mode++)
            Assert((SupportedEdits.ModeBlock(SupportedEdits.Of(EditEntries.Of(SceneFamilies.BridgeConstruction, ConstructionSceneryScene.Structure, null)), mode, true) == null) == (mode == CommandBand.NumericMode),
                "Only Numeric mode is available for controller");
    }
}
