// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class ConstructionSegmentTests
{
    static readonly string[] ActivityKeys =  { "off", "on" },
        ElaSecondHalf =  { "S-ela-b" },
        BrysonNative =  { "S-bryson" };
    static readonly string[] BrysonHalves =  { "S-bryson-a", "S-bryson-b" },
        BrysonHalvesReversed =  { "S-bryson-b", "S-bryson-a" };
    static readonly string[] CanonicalMemberOrder = { "target", "relationships", "placement", "dependsOn" };
    const string SceneName = "BushnellWhittier-MapManager",
        Bryson = "World/Large Scenery/Bryson/Bridge 1",
        Almond = "World/Large Scenery/Almond Bridge";

    static TargetIdentity GroupId(string path) =>
        new TargetIdentity(SceneName, path, SceneObjects.ComponentType, SceneObjects.Structure);

    static string Segments(string id, string path, string relationship, string extra = "") =>
        SceneMod(
            id,
            SceneName,
            path,
            SceneObjects.ComponentType,
            SceneObjects.Structure,
            extra: "\"relationships\":{\"constructionSegments\":" + relationship + "}" + extra
        );

    static string Ids(IEnumerable<string> ids) => ids == null ? "none" : String.Join(",", ids);

    static void FileRoutesRefuseADetach()
    {
        const string relationship = "{\"detach\":true}";
        var f = Split();
        var store = new Store();
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store);
        mapEditor.Session = session;
        string Now() => String.Join(",", f.World.SegmentsOf[f.Bridge1].OrderBy(x => x, StringComparer.Ordinal));
        store.Patch = Doc(Segments("bad", Bryson, relationship));
        session.CheckFileVersion();
        var used = session.UseFileVersion(session.ObservedVersion);
        var outcome = session.LastVersionApplication?.Outcomes?["bad"];
        Assert(
            used.Applied
                && outcome != null
                && !outcome.Applied
                && outcome.Failure == FailureKind.Refused
                && f.World.SegmentWrites == 0
                && Now() == "S-bryson"
                && outcome.Error == ConstructionSegmentRule.NoDetach,
            "Use file version refuses " + relationship + " before mutation"
        );
        var afterUse = session.Outstanding(mapEditor.NativeDirty).ToArray();
        var dirtyAfterUse = mapEditor.IsDirty;
        Assert(
            session.Remove(GroupId(Bryson)).Applied
                && Now() == "S-bryson"
                && !session.HasConstructionSegments(GroupId(Bryson))
                && mapEditor.IsDirty,
            "Remove removes refused modification"
        );
        mapEditor.Undo();
        Assert(
            session.IncompleteOperation == null
                && Now() == "S-bryson"
                && f.World.SegmentWrites == 0
                && session.HasConstructionSegments(GroupId(Bryson))
                && mapEditor.IsDirty == dirtyAfterUse
                && session.Outstanding(mapEditor.NativeDirty).SequenceEqual(afterUse),
            "Undo puts refused modification back with matching persistence"
        );
        mapEditor.Redo();
        Assert(
            session.IncompleteOperation == null
                && Now() == "S-bryson"
                && !session.HasConstructionSegments(GroupId(Bryson))
                && mapEditor.IsDirty,
            "Redo removes it again"
        );
        Assert(
            session
                .Edit(GroupId(Almond), new Placement(new[] { 3500.0, 540, 4400 }, new[] { 0.0, 0, 0, 1 }), null)
                .Applied,
            "Later edit applies"
        );
        for (var round = 0; round < 3; round++)
        {
            mapEditor.Undo();
            mapEditor.Undo();
            mapEditor.Redo();
            mapEditor.Redo();
            Assert(
                session.IncompleteOperation == null && Now() == "S-bryson" && f.World.SegmentWrites == 0,
                "Round " + round + " Undo/Redo stays complete"
            );
        }
        mapEditor.Undo();
        mapEditor.Undo();
        Assert(
            session.IncompleteOperation == null
                && mapEditor.IsDirty == dirtyAfterUse
                && session.Outstanding(mapEditor.NativeDirty).SequenceEqual(afterUse),
            "Back at file version"
        );
        var g = Split();
        var importStore = new Store();
        var importEditor = new NativeMapEditor();
        var importing = new PatchEditingSession(g.Engine, importEditor, importStore);
        importEditor.Session = importing;
        importStore.Patch = Doc(Segments("bad", Bryson, relationship));
        importing.CheckFileVersion();
        Assert(importing.OpenImport().Applied, "Import opens");
        var imported = importing.ApplyImport();
        Assert(
            !imported.Applied && imported.Failure == FailureKind.Refused && g.World.SegmentWrites == 0,
            "Import refuses " + relationship + " before mutation"
        );
    }

    static void StaleRefusalLeavesAMissingTargetIncomplete()
    {
        var f = Split();
        var store = new Store();
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store);
        mapEditor.Session = session;
        var girder = new TargetIdentity(
            SceneName,
            RailBridgeTests.Girder,
            SceneObjects.ComponentType,
            SceneObjects.Structure
        );
        Assert(
            session.Edit(girder, new Placement(new[] { 4100.0, 529, 5667 }, new[] { 0.0, 0, 0, 1 }), null).Applied
                && session.Remove(girder).Applied,
            "Plate girder edit and removal apply"
        );
        f.World.PlacementRefused[f.Bridge1] = new Refusal(RefusalCode.Other, "S-gone placement refused");
        var refused = session.Edit(
            GroupId(Bryson),
            new Placement(new[] { 3500.0, 540, 4400 }, new[] { 0.0, 0, 0, 1 }),
            null
        );
        Assert(!refused.Applied && refused.Failure == FailureKind.Refused, "Bryson move is refused");
        f.World.Objects.Remove(RailBridgeTests.Girder);
        mapEditor.Undo();
        Assert(
            session.IncompleteOperation != null && !session.IncompleteOperation.Contains("S-gone"),
            "Undo for missing target stays incomplete with its own reason"
        );
    }

    static void AnUnsortedSegmentListIsSavedOnce()
    {
        var f = Split();
        var text = Doc(Segments("repair", Bryson, "{\"segments\":[\"S-bryson-b\",\"S-bryson-a\"]}"));
        f.Engine.Apply(text);
        var store = new Store { Patch = text };
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store);
        mapEditor.Session = session;
        bool Outstanding() => session.Outstanding(false).Contains(PatchEditingSession.PatchData);
        Assert(!Outstanding(), "An unsorted list is Saved as read");
        Assert(
            session
                .Edit(GroupId(Almond), new Placement(new[] { 3500.0, 540, 4400 }, new[] { 0.0, 0, 0, 1 }), null)
                .Applied
                && Outstanding()
                && mapEditor.Save() == null
                && !Outstanding()
                && session.VersionState == FileVersionState.None,
            "A Save that sorts the list leaves nothing to save"
        );
        var writes = store.PatchWrites;
        Assert(mapEditor.Save() == null && store.PatchWrites == writes, "A second Save writes nothing");
    }

    internal static RailBridgeTests.Bridges Split()
    {
        var f = new RailBridgeTests.Bridges();
        f.World.Graph["S-bryson-a"] = 1;
        f.World.Graph["S-bryson-b"] = 1;
        f.World.Graph["S-almond"] = 1;
        f.World.Graph["S-twin"] = 2;
        f.World.SegmentsOf[f.Bridge1] = new[] { "S-bryson" };
        f.World.SegmentsOf[f.AlmondRoot] = new[] { "S-almond" };
        return f;
    }

    public static void Run()
    {
        ReferenceReplacesTheSet();
        RefusalsComeBeforeMutation();
        FailuresRestoreThePriorSet();
        AWorldReloadReleasesTheBlockedRetry();
        RepairInScenePatchEditing();
        FileRoutesRefuseADetach();
        StaleRefusalLeavesAMissingTargetIncomplete();
        AnUnsortedSegmentListIsSavedOnce();
        ElaControllerPlacementAndSegmentsAreIndependent();
        AMovedBridgeKeepsItsPlaceWithoutItsSegments();
        Console.WriteLine("PASS: construction segments");
    }

    internal sealed class Scenery : FakeTargetWorld<ObjectState>, IConstructionSegmentWorld
    {
        public string[] Ids = { "S-ela" };
        public readonly object Controller = new object();
        public readonly Dictionary<string, int> Graph = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["S-ela"] = 1,
            ["S-ela-a"] = 1,
            ["S-ela-b"] = 1,
        };
        public int Writes;
        public bool FailOnce,
            Sticky;
        public Placement Placement = new Placement(new[] { 10.0, 20, 30 }, new[] { 0.0, 0, 0, 1 });
        string[]? native;

        public Scenery()
        {
            RequiredScene = SceneName;
            Add(Ela, Controller);
        }

        public override ObjectState Observe(object controller) => new ObjectState(Placement, true);

        protected override void ApplyActive(object target, bool active) => throw new NotSupportedException();

        protected override void ApplyPlacement(object target, Placement placement) => Placement = placement;

        public IReadOnlyList<string>? ConstructionSegments(object target) =>
            ReferenceEquals(target, Controller) ? Ids.ToArray() : null;

        public IReadOnlyList<string> NativeConstructionSegments(object target) => native ?? (native = Ids.ToArray());

        public int SegmentMatches(string id) => Graph.TryGetValue(id, out var count) ? count : 0;

        public void SetConstructionSegments(object target, IReadOnlyList<string> ids)
        {
            NativeConstructionSegments(target);
            Writes++;
            if (Sticky)
            {
                Ids = new[] { "S-ela-a" };
                throw new InvalidOperationException("injected sticky segment failure");
            }
            Ids = ids.ToArray();
            if (FailOnce)
            {
                FailOnce = false;
                throw new InvalidOperationException("injected segment failure");
            }
        }
    }

    const string Ela = "World/Large Scenery/Ela/Ela Bridge Scenery";

    static void ElaControllerPlacementAndSegmentsAreIndependent()
    {
        string Item(string id, double[]? pos = null, bool? active = null, string extra = "") =>
            SceneMod(
                id,
                SceneName,
                Ela,
                ConstructionSceneryScene.ComponentType,
                ConstructionSceneryScene.Structure,
                pos,
                active: active,
                extra: extra
            );
        var world = new Scenery();
        var scene = new SceneCapabilities(() => world.MapIds, null);
        scene.Add(new ConstructionSceneryScene(world));
        var engine = new PatchEngine(scene);
        var result = engine.Apply(
            Doc(
                Item(
                    "segments",
                    extra: "\"relationships\":{\"constructionSegments\":{\"segments\":[\"S-ela-a\",\"S-ela-b\"]}}"
                ),
                Item("move", new[] { 0.0, 0, 0 }),
                Item("off", active: false),
                Item("on", active: true)
            )
        );
        Assert(
            result.Outcomes["segments"].Applied && String.Join(",", world.Ids) == "S-ela-a,S-ela-b",
            "Ela controller takes construction segments"
        );
        Assert(
            result.Outcomes["move"].Applied
                && world.Placement.Position.SequenceEqual(new[] { 0.0, 0, 0 })
                && world.Writes == 1,
            "Moving the controller applies placement without rewriting its segments"
        );
        Assert(
            ActivityKeys.All(key =>
                !result.Outcomes[key].Applied && result.Outcomes[key].RefusalCode == RefusalCode.ControllerNoActivity
            )
                && world.Mutations == 1,
            "Explicit activity is refused before mutation"
        );
        world.FailOnce = true;
        var failed = engine
            .Apply(
                Doc(
                    Item(
                        "combined",
                        new[] { 40.0, 50, 60 },
                        extra: "\"relationships\":{\"constructionSegments\":{\"segments\":[\"S-ela\"]}}"
                    )
                )
            )
            .Outcomes["combined"];
        Assert(
            failed.Failure == FailureKind.Restored
                && world.Placement.Position.SequenceEqual(new[] { 0.0, 0, 0 })
                && world.Ids.SequenceEqual(new[] { "S-ela-a", "S-ela-b" }),
            "A failed combined edit restores placement and segments"
        );
        var detached = new Scenery();
        var detachScene = new SceneCapabilities(() => detached.MapIds, null);
        detachScene.Add(new ConstructionSceneryScene(detached));
        var refused = new PatchEngine(detachScene)
            .Apply(Doc(Item("detach", extra: "\"relationships\":{\"constructionSegments\":{\"detach\":true}}")))
            .Outcomes["detach"];
        Assert(
            !refused.Applied && refused.Error == ConstructionSegmentRule.NoDetach && detached.Writes == 0,
            "Ela controller refuses detach before mutation"
        );
        var unloaded = new Scenery { Refused = "The controller's scene isn't loaded." };
        var unloadedScene = new SceneCapabilities(() => unloaded.MapIds, null);
        unloadedScene.Add(new ConstructionSceneryScene(unloaded));
        var preflight = new PatchEngine(unloadedScene)
            .Apply(
                Doc(
                    Item("segments", extra: "\"relationships\":{\"constructionSegments\":{\"segments\":[\"S-ela-a\"]}}")
                )
            )
            .Outcomes["segments"];
        Assert(
            !preflight.Applied
                && preflight.Failure == FailureKind.Refused
                && unloaded.Writes == 0
                && String.Join(",", unloaded.Ids) == "S-ela",
            "Preflight refusal changes nothing"
        );
        var edited = new Scenery();
        var editedScene = new SceneCapabilities(() => edited.MapIds, null);
        editedScene.Add(new ConstructionSceneryScene(edited));
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(editedScene), mapEditor, new Store());
        mapEditor.Session = session;
        var id = new TargetIdentity(
            SceneName,
            Ela,
            ConstructionSceneryScene.ComponentType,
            ConstructionSceneryScene.Structure
        );
        Assert(
            session.SetConstructionSegments(id, ElaSecondHalf, null).Applied
                && String.Join(",", edited.Ids) == "S-ela-b"
                && session.MinimumPatcherVersion == ConstructionSegmentRule.RequiredVersion
                && session.Remove(id).Applied
                && String.Join(",", edited.Ids) == "S-ela",
            "Ela controller repair and removal work in editing"
        );
    }

    static void AMovedBridgeKeepsItsPlaceWithoutItsSegments()
    {
        double[] place =  { 3500, 540, 4400 },
            upright =  { 0, 0, 0, 1 },
            moved =  { 3600, 540, 4400 };
        string[] other =  { "S-other" },
            replacement =  { "S-new" };
        foreach (var separate in new[] { false, true })
        foreach (var remove in new[] { false, true })
        {
            var when =
                (separate ? "Separate controller" : "Group") + (remove ? ", Remove modification" : ", other segments");
            var bridges = Split();
            var scenery = new Scenery();
            var graph = separate ? scenery.Graph : bridges.World.Graph;
            graph["S-new"] = 1;
            SceneCapabilities scene;
            if (separate)
            {
                scene = new SceneCapabilities(() => scenery.MapIds, null);
                scene.Add(new ConstructionSceneryScene(scenery));
            }
            else
                scene = bridges.Scene;
            var target = separate
                ? new TargetIdentity(
                    SceneName,
                    Ela,
                    ConstructionSceneryScene.ComponentType,
                    ConstructionSceneryScene.Structure
                )
                : GroupId(Bryson);
            var item =
                "\"m\":{\"target\":"
                + LayeredMap.TargetJson(target)
                + ","
                + FixedPlacement(place, upright)
                + ",\"relationships\":{\"constructionSegments\":{\"segments\":[\"S-gone\"]}},\"dependsOn\":[]}";
            var map = new LayeredMap(scene, null, Doc(item));
            string State()
            {
                var state = scene.Read(scene.Resolve(target).Single());
                return String.Join(",", NotNull(state.Placement).Position)
                    + " | "
                    + state.Segments?.Display
                    + " | "
                    + map.Session.NotApplied(target)?.Reason
                    + map.Session.IncompleteOperation;
            }
            const string lost = "3500,540,4400 | S-gone | ";
            for (var load = 0; load < 2; load++)
            {
                if (load == 1)
                    map.Repeat();
                Assert(State() == lost, when + ", load " + load + ": " + State());
            }
            var refused = map.Session.SetConstructionSegments(target, other, null);
            Assert(!refused.Applied && State() == lost, when + ", a new missing segment is refused: " + State());
            var edit = map.Session.Edit(target, new Placement(moved, upright), null);
            Assert(edit.Applied, when + ", move: " + edit.Error);
            map.MapEditor.Undo();
            Assert(State() == lost, when + ", Undo of the move: " + State());
            var repaired = remove
                ? map.Session.Remove(target)
                : map.Session.SetConstructionSegments(target, replacement, null);
            Assert(
                repaired.Applied && (remove || State() == "3500,540,4400 | S-new | "),
                when + ": " + repaired.Error + State()
            );
            var after = State();
            map.MapEditor.Undo();
            Assert(State() == lost, when + ", Undo: " + State());
            map.MapEditor.Redo();
            Assert(State() == after, when + ", Redo: " + State());
        }
    }

    static void RepairInScenePatchEditing()
    {
        var f = Split();
        var store = new Store();
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store);
        mapEditor.Session = session;
        string Now() => String.Join(",", f.World.SegmentsOf[f.Bridge1].OrderBy(s => s, StringComparer.Ordinal));
        var detach = session.SetConstructionSegments(GroupId(Bryson), null, null, detach: true);
        Assert(
            !detach.Applied && detach.Failure == FailureKind.Refused && !mapEditor.IsDirty,
            "Explicit detachment is refused before mutation"
        );
        var repair = session.SetConstructionSegments(GroupId(Bryson), BrysonHalvesReversed, null);
        Assert(
            repair.Applied
                && Now() == "S-bryson-a,S-bryson-b"
                && NotNull(session.ConstructionSegmentsOf(GroupId(Bryson))).Ids is { Count: 2 } ids
                && ids.Contains("S-bryson-a")
                && ids.Contains("S-bryson-b")
                && session.HasConstructionSegments(GroupId(Bryson)),
            "Repair to both halves applies and reads back"
        );
        Assert(
            session
                .Changes(GroupId(Bryson))
                .Any(c => c.Contains("S-bryson") && c.Contains("S-bryson-a") && c.Contains("S-bryson-b")),
            "Changes tab names repair"
        );
        Assert(
            session
                .Edit(GroupId(Bryson), new Placement(new[] { 3500.0, 540, 4400 }, new[] { 0.0, 0, 0, 1 }), null)
                .Applied,
            "Move of repaired bridge applies"
        );
        Assert(mapEditor.Save() == null, "Save succeeds");
        var item = NotNull(
            (JObject?)NotNull(NotNull(JObject.Parse(NotNull(store.Patch))["modifications"]).First).First
        );
        Assert(
            item.Properties().Select(p => p.Name).SequenceEqual(CanonicalMemberOrder)
                && NotNull(NotNull(NotNull(item["relationships"])["constructionSegments"])["segments"])
                    .Select(s => (string?)s)
                    .SequenceEqual(BrysonHalves),
            "Save writes relationship in canonical order and segments in ordinal order"
        );
        Assert(
            session.SetConstructionSegments(GroupId(Bryson), null, null).Applied && Now() == "S-bryson",
            "Clearing returns native set"
        );
        var same = session.SetConstructionSegments(GroupId(Bryson), BrysonNative, null);
        Assert(same.Applied && (same.Unchanged || same.Reverted), "Setting native set stores no modification");
    }

    static void RefusalsComeBeforeMutation()
    {
        foreach (
            var (what, path, relationship) in new[]
            {
                ("detach", Bryson, "{\"detach\":true}"),
                ("duplicate segment", Bryson, "{\"segments\":[\"S-bryson-a\",\"S-bryson-a\"]}"),
                ("empty set", Bryson, "{\"segments\":[]}"),
                ("bridge without controller", RailBridgeTests.Girder, "{\"segments\":[\"S-bryson-a\"]}"),
            }
        )
        {
            var f = Split();
            var result = f.Engine.Apply(
                Doc(
                    Segments("edit", path, relationship),
                    SceneMod(
                        "other",
                        SceneName,
                        Almond,
                        SceneObjects.ComponentType,
                        SceneObjects.Structure,
                        active: false
                    )
                )
            );
            var outcome = result.Outcomes["edit"];
            Assert(
                !outcome.Applied
                    && outcome.Failure == FailureKind.Refused
                    && f.World.SegmentWrites == 0
                    && Ids(f.World.SegmentsOf[f.Bridge1]) == "S-bryson"
                    && Ids(f.World.SegmentsOf[f.AlmondRoot]) == "S-almond"
                    && result.Outcomes["other"].Applied
                    && !f.AlmondRoot.Active,
                what + " is refused before mutation while other modifications apply"
            );
        }
        var stale = Doc(Segments("stale", Bryson, "{\"segments\":[\"S-bryson\"]}"));
        foreach (var repaired in new[] { false, true })
        {
            var f = Split();
            if (repaired)
                Assert(
                    f.Engine.Apply(
                            Doc(Segments("repair", Bryson, "{\"segments\":[\"S-bryson-a\",\"S-bryson-b\"]}")),
                            "a/repair"
                        )
                        .Outcomes["repair"]
                        .Applied,
                    "Another mod repairs the bridge"
                );
            var writes = f.World.SegmentWrites;
            var loaded = f.Engine.Apply(stale, "b/stale").Outcomes["stale"];
            Assert(
                loaded.Applied
                    && f.World.SegmentWrites == writes + (repaired ? 1 : 0)
                    && Ids(f.World.SegmentsOf[f.Bridge1]) == "S-bryson",
                "A later file that names the split segment sets its own list, repaired: " + repaired
            );
        }
        var whole = Split();
        whole.World.Graph["S-bryson"] = 1;
        Assert(
            whole.Engine.Apply(stale).Outcomes["stale"].Applied && whole.World.SegmentWrites == 0,
            "A list whose segments exist is accepted as it stands"
        );
    }

    static void FailuresRestoreThePriorSet()
    {
        var f = Split();
        f.World.ThrowAfterPlacement = true;
        var doc = RepairWithMove();
        var failed = f.Engine.Apply(doc).Outcomes["repair"];
        Assert(
            !failed.Applied
                && failed.Failure == FailureKind.Restored
                && Ids(f.World.SegmentsOf[f.Bridge1]) == "S-bryson"
                && f.World.SegmentWrites == 2,
            "Failed-attempt restoration returns captured prior segment set"
        );
        var sticky = Split();
        sticky.World.ThrowAfterPlacement = true;
        sticky.World.StickySegments = true;
        var left = sticky.Engine.Apply(doc).Outcomes["repair"];
        Assert(
            !left.Applied
                && left.Failure == FailureKind.IncompleteCleanup
                && left.Remaining.Any(line =>
                    line.Contains("S-bryson-a") && line.Contains("S-bryson-b") && line.Contains("S-bryson")
                ),
            "Unverified restoration names remaining construction segments"
        );
        sticky.World.ThrowAfterPlacement = false;
        var blocked = sticky.Engine.Apply(doc).Outcomes["repair"];
        Assert(
            !blocked.Applied && blocked.Failure == FailureKind.AlreadyFailed && sticky.World.SegmentWrites == 2,
            "Retry is blocked within the load"
        );
    }

    static string RepairWithMove(string id = "repair") =>
        Doc(
            Segments(
                id,
                Bryson,
                "{\"segments\":[\"S-bryson-a\",\"S-bryson-b\"]}",
                "," + FixedPlacement(new[] { 3500.0, 540, 4400 })
            )
        );

    static void AWorldReloadReleasesTheBlockedRetry()
    {
        var f = Split();
        f.World.ThrowAfterPlacement = true;
        f.World.StickySegments = true;
        Assert(
            f.Engine.Apply(RepairWithMove(), "pack").Outcomes["repair"].Failure == FailureKind.IncompleteCleanup,
            "Attempt leaves incomplete cleanup"
        );
        f.Engine.Reenter();
        Assert(
            f.Engine.Apply(RepairWithMove(), "pack").Outcomes["repair"].Failure == FailureKind.Blocked,
            "Over retained world retry stays blocked"
        );
        var reloaded = Split();
        foreach (
            var path in new[] { Bryson, Bryson + "/Abutments", Bryson + "/Steel", Bryson + "/Steel/Plate Girder E (4)" }
        )
        {
            if (reloaded.World.Objects.TryGetValue(path, out var objects))
                f.World.Objects[path] = objects;
            if (reloaded.World.PartsAt.TryGetValue(path, out var parts))
                f.World.PartsAt[path] = parts;
        }
        f.World.SegmentsOf[reloaded.Bridge1] = new[] { "S-bryson" };
        f.World.SetActive(reloaded.Bridge1, true);
        f.World.StickySegments = false;
        f.World.SegmentWrites = 0;
        var release = f.Engine.Reenter();
        Assert(release.Released > 0 && release.Failures.Count == 0, "Next load attempt releases reloaded bridge");
        Assert(
            f.Engine.Apply(RepairWithMove(), "pack").Outcomes["repair"].Applied
                && Ids(f.World.SegmentsOf[reloaded.Bridge1].OrderBy(s => s, StringComparer.Ordinal))
                    == "S-bryson-a,S-bryson-b",
            "After reload retry applies repair"
        );
        var first = Split();
        first.World.ThrowAfterPlacement = true;
        first.World.StickySegments = true;
        Assert(
            first.Engine.Apply(RepairWithMove(), "pack").Outcomes["repair"].Failure == FailureKind.IncompleteCleanup,
            "First session leaves incomplete cleanup"
        );
        var next = Split();
        Assert(
            next.Engine.Apply(RepairWithMove(), "pack").Outcomes["repair"].Applied
                && Ids(next.World.SegmentsOf[next.Bridge1].OrderBy(s => s, StringComparer.Ordinal))
                    == "S-bryson-a,S-bryson-b",
            "New session applies repair"
        );
    }

    static void ReferenceReplacesTheSet()
    {
        var f = Split();
        var moved = f.Engine.Apply(
            Doc(
                SceneMod(
                    "move",
                    SceneName,
                    Bryson,
                    SceneObjects.ComponentType,
                    SceneObjects.Structure,
                    new[] { 3500.0, 540, 4400 }
                )
            )
        );
        Assert(
            moved.Outcomes["move"].Applied
                && Ids(f.World.SegmentsOf[f.Bridge1]) == "S-bryson"
                && f.World.SegmentWrites == 0,
            "Omitted setting keeps native segments"
        );
        var repair = Doc(Segments("repair", Bryson, "{\"segments\":[\"S-bryson-b\",\"S-bryson-a\"]}"));
        Assert(
            f.Engine.Apply(repair).Outcomes["repair"].Applied
                && f.World.SegmentsOf[f.Bridge1].OrderBy(s => s, StringComparer.Ordinal).SequenceEqual(BrysonHalves)
                && f.World.SegmentWrites == 1
                && Ids(f.World.SegmentsOf[f.AlmondRoot]) == "S-almond",
            "Reference replaces set without touching other construction"
        );
        f.Engine.Reenter();
        Assert(
            f.Engine.Apply(repair).Outcomes["repair"].Applied
                && f.World.SegmentsOf[f.Bridge1].Length == 2
                && f.World.SegmentWrites == 1,
            "Repeated application writes nothing more"
        );
        Assert(
            NotNull(f.Scene.Read(f.Scene.Resolve(GroupId(Bryson)).Single()).Segments).Ids.Count == 2,
            "Group reads its construction segments"
        );
    }
}
