// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// One scene spawn point under World/POIs: a transform without a renderer, collider or light.
class FakeSpawn {
    public double[] Position = { 4194.8, 645.5, -3139.2 }, Rotation = { 0, 0, 0, 1 };
    public bool Active = true;
}
// Controlled world: map coordinates are scene coordinates plus Origin on X, as the moving origin has them.
class FakeSpawnWorld : FakeTargetWorld<ObjectState> {
    // Failure injections: a placement that does not stick, once or always.
    public bool DriftOnPlacement, KeepDrift;
    public FakeSpawnWorld() { Origin = 1000; RequiredScene = "level4"; }
    public override ObjectState Observe(object target) {
        var spawn = (FakeSpawn)target;
        return new ObjectState(new Placement(ToMap(spawn.Position), (double[])spawn.Rotation.Clone()), spawn.Active);
    }
    protected override void ApplyActive(object target, bool active) => ((FakeSpawn)target).Active = active;
    protected override void ApplyPlacement(object target, Placement placement) {
        var spawn = (FakeSpawn)target;
        spawn.Position = ToScene(placement.Position);
        spawn.Rotation = (double[])placement.Rotation.Clone();
        if (DriftOnPlacement) { spawn.Position[1] += 3; DriftOnPlacement = KeepDrift; }
    }
}
static class SpawnPointTests {
    const string Alarka = "World/POIs/Alarka";
    static readonly TargetIdentity AlarkaId = new TargetIdentity("level4", Alarka, SpawnPoints.Component, SpawnPoints.Structure);
    static readonly double[] SpawnTurn = { 0, 0.707107, 0, 0.707107 };
    static string Spawn(string id, double x = 5210, string path = Alarka, string extra = "", bool placement = true, string structure = SpawnPoints.Structure, string component = SpawnPoints.Component) =>
        SceneMod(id, "level4", path, component, structure, placement ? new[] { x, 650, -3100 } : null, placement ? SpawnTurn : null, extra: extra);
    static (FakeSpawnWorld world, FakeSpawn spawn, SpawnPointScene scene) Setup() {
        var world = new FakeSpawnWorld(); var spawn = new FakeSpawn();
        world.Objects[Alarka] = new List<object> { spawn };
        return (world, spawn, new SpawnPointScene(world, Capability.Unchecked));
    }
    static bool Unedited(FakeSpawn spawn) => spawn.Position.SequenceEqual(new[] { 4194.8, 645.5, -3139.2 }) && spawn.Rotation.SequenceEqual(new[] { 0.0, 0, 0, 1 }) && spawn.Active;
    static bool Moved(FakeSpawn spawn) => Math.Abs(spawn.Position[0] - 4210) < 1e-9 && spawn.Position[1] == 650 && spawn.Position[2] == -3100 && spawn.Rotation[1] == 0.707107;
    public static void Run() {
        GroundMaskTests.HeldMaskFollowsItsHolder("Spawn point", masks => { var (world, spawn, _) = Setup(); return (spawn, new SpawnPointScene(world, Capability.Unchecked, masks)); }, Doc(Spawn("move-spawn", 5400)));
        FixedPlacementThroughTheOrigin();
        TargetResolutionIsExact();
        ActivityAndRepeatedApplication();
        PreflightRefusalLeavesSceneAndFileUnchanged();
        FailureAfterMutationRestoresPlacementAndActivity();
        UnverifiedCleanupBlocksRetry();
        EditingHistoryRemovalSaveAndReload();
        ObjectTabNamesTheUses();
        InventoryListsEachSpawnPointOnceWithoutProblems();
        GroupsWithSpawnPointsPointToTheFamily();
        DisabledSpawnPointIsNotOffered();
        UsesStateConditionsAndCounts();
        RankCountsTheOtherActiveSpawnPoints();
        NewGameStartIsNamedOnlyWhereTheGameStartsThere();
        UnreadSetupsAreNamedAsUnread();
        RelationshipsAreRefusedBeforeMutation();
        MinimumHoldsWithoutTheCapability();
        SpawnPointRootIsNoGroupRow();
        NewGameStartPlacesSpawnPointsFirst();
        NewGameStartLeavesOtherWorkForTheWorldLoad();
    }
    static void NewGameStartPlacesSpawnPointsFirst() {
        var (world, spawn, scene) = Setup();
        var engine = new PatchEngine(scene);
        var doc = Doc(Spawn("move-alarka", extra: ",\"active\":false"));
        var early = engine.BeforeNewGameStart(doc, "");
        Assert(early.Error == null && early.Outcomes["move-alarka"].Applied && Moved(spawn) && !spawn.Active, "Spawn point is moved and disabled before new game reads it");
        Assert(engine.Apply(doc, "").Outcomes["move-alarka"].Applied && Moved(spawn) && !spawn.Active, "World-load apply keeps the move");
        var session = new PatchEditingSession(engine, new NativeMapEditor(), new Store { Patch = doc });
        Assert(session.Remove(AlarkaId).Applied && Unedited(spawn), "Remove returns authored state captured before early apply");
    }
    static void NewGameStartLeavesOtherWorkForTheWorldLoad() {
        var (world, spawn, scene) = Setup();
        world.Objects["World/POIs/Bryson"] = new List<object> { new FakeSpawn() };
        world.Objects["World/POIs/Dillsboro"] = new List<object> { new FakeSpawn() };
        var dependent = Spawn("a-dependent", path: "World/POIs/Bryson").Replace("\"dependsOn\":[]", "\"dependsOn\":[\"move-alarka\"]");
        var following = SceneMod("following", "level4", "World/POIs/Dillsboro", SpawnPoints.Component, SpawnPoints.Structure,
            extra: "\"placement\":{\"mode\":\"trackFollowing\",\"track\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":10},\"offset\":[0,0,0],\"rotation\":[0,0,0,1]}");
        var engine = new PatchEngine(scene);
        var early = engine.BeforeNewGameStart(Doc(Spawn("move-alarka"), dependent, following), "");
        Assert(early.Outcomes["move-alarka"].Applied && !early.Outcomes.ContainsKey("a-dependent") && !early.Outcomes.ContainsKey("following")
            && world.Mutations == 1 && early.EarlyRouteUnavailable != null, "Only fixed, dependency-free spawn point modification applies early");
        world.Refused = "The scene spawn point's scene isn't loaded.";
        var refused = new PatchEngine(scene).BeforeNewGameStart(Doc(Spawn("move-alarka", 5220)), "");
        Assert(!refused.Outcomes.Any() && world.Mutations == 1 && refused.EarlyRouteUnavailable != null, "Unready target is left untouched without failure");
        world.Refused = null;
        Assert(engine.Apply(Doc(Spawn("move-alarka", 5220)), "").Outcomes["move-alarka"].Applied && Math.Abs(spawn.Position[0] - 4220) < 1e-9, "World-load apply runs every modification");
    }
    static void FixedPlacementThroughTheOrigin() {
        var (_, spawn, scene) = Setup();
        var result = new PatchEngine(scene).Apply(Doc(Spawn("move-alarka")));
        Assert(result.Error == null && result.Outcomes["move-alarka"].Applied && Moved(spawn) && spawn.Active, "Spawn point takes map placement through origin");
    }
    static void TargetResolutionIsExact() {
        var (world, _, scene) = Setup();
        var engine = new PatchEngine(scene);
        world.Objects["World/POIs/Twin"] = new List<object> { new FakeSpawn(), new FakeSpawn() };
        Assert(!engine.Apply(DocFor("other", Spawn("other-map"))).Outcomes.Any() && world.Mutations == 0, "Other map touches nothing");
        foreach (var (id, mod) in new[] {
            ("missing", Spawn("missing", path: "World/POIs/Nowhere")),
            ("twin", Spawn("twin", path: "World/POIs/Twin")),
            ("group", Spawn("group", structure: SceneObjects.Structure, component: "UnityEngine.Transform"))
        }) {
            var outcome = engine.Apply(Doc(mod)).Outcomes[id];
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && world.Mutations == 0, id + " does not resolve");
        }
        Assert(scene.Resolve(new TargetIdentity("level4", Alarka, SpawnPoints.Component, null)).Count == 1, "Identity without structure resolves by component");
    }
    static void ActivityAndRepeatedApplication() {
        var (world, spawn, scene) = Setup();
        var engine = new PatchEngine(scene);
        var disable = Doc(Spawn("hide-alarka", extra: ",\"active\":false"));
        Assert(engine.Apply(disable).Outcomes["hide-alarka"].Applied && !spawn.Active && Moved(spawn), "Explicit disable deactivates moved spawn point");
        spawn.Active = true;
        Assert(engine.Apply(disable).Outcomes["hide-alarka"].Applied && !spawn.Active && Moved(spawn), "Repeated application keeps placement and disable");
        world.Origin = 1010;
        Assert(new PatchEngine(scene).Apply(disable).Outcomes["hide-alarka"].Applied && Math.Abs(spawn.Position[0] - 4200) < 1e-9, "New load at another origin reaches same map placement");
        Assert(new PatchEngine(scene).Apply(Doc(Spawn("show-alarka", extra: ",\"active\":true", placement: false))).Outcomes["show-alarka"].Applied && spawn.Active, "Explicit enable activates spawn point");
    }
    static void PreflightRefusalLeavesSceneAndFileUnchanged() {
        var (world, spawn, scene) = Setup();
        world.Refused = "The scene spawn point's scene isn't loaded.";
        var outcome = new PatchEngine(scene).Apply(Doc(Spawn("move-alarka"))).Outcomes["move-alarka"];
        Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && world.Mutations == 0 && Unedited(spawn), "Preflight refusal leaves spawn point untouched");
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), mapEditor, new Store()); mapEditor.Session = session;
        var before = session.ScenePatchFileText;
        var edit = session.Edit(AlarkaId, new Placement(new[] { 5210.0, 650, -3100 }, SpawnTurn), null);
        Assert(!edit.Applied && edit.Failure == FailureKind.Refused && session.ScenePatchFileText == before && world.Mutations == 0 && Unedited(spawn) && !mapEditor.IsDirty,
            "Refused edit leaves scene and file unchanged");
    }
    static void FailureAfterMutationRestoresPlacementAndActivity() {
        foreach (var inject in new Action<FakeSpawnWorld>[] { w => w.ThrowAfterPlacement = true, w => w.DriftOnPlacement = true }) {
            var (world, spawn, scene) = Setup();
            inject(world);
            var outcome = new PatchEngine(scene).Apply(Doc(Spawn("move-alarka", extra: ",\"active\":false"))).Outcomes["move-alarka"];
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Restored && Unedited(spawn), "Failure after mutation restores placement and activity");
        }
    }
    static void UnverifiedCleanupBlocksRetry() {
        var (world, spawn, scene) = Setup();
        world.DriftOnPlacement = world.KeepDrift = true;
        var engine = new PatchEngine(scene);
        Assert(engine.Apply(Doc(Spawn("move-alarka"))).Outcomes["move-alarka"].Failure == FailureKind.IncompleteCleanup, "Incomplete cleanup is reported");
        world.DriftOnPlacement = world.KeepDrift = false;
        var mutations = world.Mutations;
        var retry = engine.Apply(Doc(Spawn("again", 5220))).Outcomes["again"];
        Assert(!retry.Applied && retry.Failure == FailureKind.Blocked && world.Mutations == mutations, "Retry on affected spawn point is blocked");
        Assert(new PatchEngine(scene).Apply(Doc(Spawn("again", 5220))).Outcomes["again"].Applied && Math.Abs(spawn.Position[0] - 4220) < 1e-9, "World reload lifts block");
    }
    static void EditingHistoryRemovalSaveAndReload() {
        var (_, spawn, scene) = Setup();
        var store = new Store(); var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), mapEditor, store); mapEditor.Session = session;
        var all = new[] { PatchEditingSession.NativeData, PatchEditingSession.PatchData, PatchEditingSession.Metadata };
        void Persistence(bool dirty, string[] outstanding, string step) =>
            Assert(mapEditor.IsDirty == dirty && session.Outstanding(mapEditor.NativeDirty).SequenceEqual(outstanding), step + ": dirty=" + mapEditor.IsDirty);
        var moved = new Placement(new[] { 5210.0, 650, -3100 }, SpawnTurn);
        Assert(session.Edit(AlarkaId, moved, null).Applied && Moved(spawn), "Move in scene patch editing moves spawn point");
        var item = (JObject)JObject.Parse(session.ScenePatchFileText)["modifications"].First.First;
        Assert((string)item["target"]["structure"] == SpawnPoints.Structure && (string)item["target"]["component"] == SpawnPoints.Component && item["placement"] != null && item["active"] == null,
            "Patch file records placement under spawn point structure");
        Assert(session.MinimumPatcherVersion == SpawnPoints.RequiredVersion, "Placement requires spawn point capability version");
        Assert(session.Edit(AlarkaId, null, false).Applied && !spawn.Active, "Disable deactivates spawn point");
        Persistence(true, all, "After two edits");
        mapEditor.Undo(); Assert(spawn.Active && Moved(spawn), "Undo enables moved spawn point");
        mapEditor.Undo(); Assert(Unedited(spawn), "Undo returns spawn point to scene placement");
        Persistence(false, new string[0], "After Undo back to unedited");
        mapEditor.Redo(); mapEditor.Redo(); Assert(Moved(spawn) && !spawn.Active, "Redo reapplies both edits");
        Persistence(true, all, "After Redo");
        Assert(session.Remove(AlarkaId).Applied && Unedited(spawn), "Remove returns spawn point to underlying state");
        mapEditor.Undo(); Assert(Moved(spawn) && !spawn.Active, "Undo of removal restores edits");
        Assert(mapEditor.Save() == null && store.Info.Contains("crankyant/scene-patcher >=" + SpawnPoints.RequiredVersion) && (int)JObject.Parse(store.Patch)["formatVersion"] == 1,
            "Save keeps format version 1 and raises dependency");
        Persistence(false, new string[0], "After Save");
        var fresh = new FakeSpawn(); var replay = new FakeSpawnWorld { Origin = 990 }; replay.Objects[Alarka] = new List<object> { fresh };
        var engine = new PatchEngine(new SpawnPointScene(replay, Capability.Unchecked));
        var reload = engine.Apply(store.Patch);
        Assert(((JObject)JObject.Parse(store.Patch)["modifications"]).Count == 1 && reload.Outcomes.Values.Single().Applied && Math.Abs(fresh.Position[0] - 4220) < 1e-9 && !fresh.Active,
            "Reload reproduces move from one modification");
        var once = String.Join(",", fresh.Position);
        Assert(engine.Apply(store.Patch).Outcomes.Values.All(o => o.Applied) && String.Join(",", fresh.Position) == once, "Applying again adds no offset");
        var strict = new Store { Info = "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.9.0\"]}}" };
        var (_, _, otherScene) = Setup(); var strictEditor = new NativeMapEditor();
        var kept = new PatchEditingSession(new PatchEngine(otherScene), strictEditor, strict); strictEditor.Session = kept;
        Assert(kept.Edit(AlarkaId, moved, null).Applied && strictEditor.Save() == null && strict.Info.Contains(">=0.9.0") && !strict.Info.Contains(">=" + SpawnPoints.RequiredVersion + "\""), "Stricter existing constraint is retained");
    }
    static void ObjectTabNamesTheUses() {
        var bindings = new[] { SpawnPoints.NameBinding("Alarka"), SpawnPoints.PriorityBinding(0), SpawnPoints.SetupBinding("alarka-jct-start") };
        var uses = SpawnPoints.Uses(bindings, 0);
        foreach (var expected in new[] { "rescue", "/tp", "new game", "alarka-jct-start", "Alarka" })
            Assert(uses.Any(line => line.IndexOf(expected, StringComparison.OrdinalIgnoreCase) >= 0), "Uses name " + expected);
        Assert(!uses.Any(line => line.IndexOf("quick search", StringComparison.OrdinalIgnoreCase) >= 0) && SpawnPoints.Dependency.IndexOf("quick search", StringComparison.OrdinalIgnoreCase) < 0,
            "No use or dependency names quick search");
        Assert(uses.Any(line => line.Contains("no native spawns")), "Without native spawns default start says so");
        var native = SpawnPoints.Uses(new[] { SpawnPoints.NameBinding("Alarka"), SpawnPoints.PriorityBinding(0) }, 2);
        Assert(!native.Any(line => line.StartsWith("New game:", StringComparison.Ordinal)) && native.Any(line => line.Contains("No start setup")),
            "With native spawns default start is omitted and missing setup is noted");
        Assert(SpawnPoints.Uses(new[] { SpawnPoints.NameBinding("Alarka"), SpawnPoints.PriorityBinding(0) }, null).Any(line => line.Contains("couldn't be read")),
            "Unknown native spawns are named as unread");
    }
    static SceneObservation Row(string name, bool enabled, int? priority = null, string family = SpawnPoints.Family) =>
        new SceneObservation(name, new TargetIdentity("level4", "World/POIs/" + name, SpawnPoints.Component, SpawnPoints.Structure), family, enabled,
            new double[] { 1, 2, 3 }, new double[] { 0, 0, 0, 1 }, priority == null ? new[] { SpawnPoints.NameBinding(name) } : new[] { SpawnPoints.NameBinding(name), SpawnPoints.PriorityBinding(priority.Value) }, new[] { SpawnPoints.Dependency }, BindingRules.Problems(enabled, new string[0], new string[0]),
            SpawnPoints.Operations, new SceneObservationDetails { RuntimeState = new string[0], Enabled = enabled, Notes = new string[0], InspectionOnly = null });
    static void InventoryListsEachSpawnPointOnceWithoutProblems() {
        var rows = new[] { Row("Bryson", true), Row("Alarka", false), Row("Whittier", true) };
        Assert(rows.All(r => r.Problems.Count == 0 && r.InspectionOnly == null), "Inactive spawn point shows no problem and none is inspection only");
    }
    static void GroupsWithSpawnPointsPointToTheFamily() {
        var verdict = SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Town", new Node("Depot", new Node("Spawn").With(SpawnPoints.Component), new Node("Shell").Solid())))))
            .Single(v => v.Path == "World/Large Scenery/Town/Depot");
        Assert(verdict.Disposition == GroupDisposition.InspectionOnly && verdict.Reason == SceneObjectRules.SpawnPointReason && verdict.ReasonIsSentence,
            "Group holding a spawn point names Spawn point family");
    }
    static void DisabledSpawnPointIsNotOffered() {
        var bindings = new[] { SpawnPoints.NameBinding("Alarka"), SpawnPoints.PriorityBinding(0), SpawnPoints.SetupBinding("alarka-jct-start") };
        var uses = SpawnPoints.Uses(bindings, 0, SpawnRank.Inactive);
        Assert(!uses.Any(line => line.Contains("list this spawn point as")) && !uses.Any(line => line.IndexOf("quick search", StringComparison.OrdinalIgnoreCase) >= 0), "Disabled spawn point is not offered");
        foreach (var expected in new[] { "rescue", "/tp" })
            Assert(uses.Any(line => line.IndexOf(expected, StringComparison.OrdinalIgnoreCase) >= 0 && line.Contains("disabled")), "Disabled spawn point says " + expected + " passes it by");
        Assert(!uses.Any(line => line.StartsWith("New game:", StringComparison.Ordinal)), "Disabled spawn point omits default start");
        Assert(uses.Any(line => line.Contains("alarka-jct-start") && line.Contains("disabled")), "Start setup still names disabled spawn point");
    }
    static void UsesStateConditionsAndCounts() {
        var bindings = new[] { SpawnPoints.NameBinding("Alarka"), SpawnPoints.PriorityBinding(0) };
        var one = SpawnPoints.Uses(bindings.Concat(new[] { SpawnPoints.SetupBinding("alarka-jct-start") }), 1);
        Assert(one.Any(line => line.Contains("1 native spawn,")) && !one.Any(line => line.Contains("1 native spawns")), "Singular native spawn");
        var tie = SpawnPoints.Uses(bindings, 0, new SpawnRank(true, 3, 0, 0));
        Assert(tie.Any(line => line.Contains("4 active") && line.Contains("isn't fixed")), "Tie counts this spawn point among active tied");
        Assert(!SpawnPoints.Uses(bindings, 0).Any(line => line.Contains("isn't fixed")), "Unique priority names no tie");
        Assert(SpawnPoints.Priority(bindings) == 0 && SpawnPoints.Priority(new[] { SpawnPoints.NameBinding("x") }) == null, "Priority reads back from bindings");
    }
    static void RankCountsTheOtherActiveSpawnPoints() {
        var alarka = Row("Alarka", true, 5);
        var rows = new[] { alarka, Row("Bryson", true, 5), Row("Cochran", true, 3), Row("Dillsboro", false, 9), Row("Ela", true),
            Row("Almond", true, 9, StarterPlacements.Family), Row("Alarka", true, 7) };
        var rank = SpawnPoints.Rank(alarka, rows);
        Assert(rank.Active && rank.SamePriority == 1 && rank.HigherPriority == 0 && rank.UnreadPriority == 1, "Alarka counts same, higher, and unread priorities");
        var cochran = SpawnPoints.Rank(rows[2], rows);
        Assert(cochran.HigherPriority == 3 && cochran.SamePriority == 0, "Cochran counts three higher active spawn points");
        Assert(!SpawnPoints.Rank(rows[3], rows).Active, "Disabled spawn point ranks inactive");
        var unread = SpawnPoints.Rank(rows[4], rows);
        Assert(unread.Active && unread.SamePriority == 0 && unread.HigherPriority == 0 && unread.UnreadPriority == 0, "Unprioritized spawn point counts no others");
        var alone = SpawnPoints.Rank(alarka, null);
        Assert(alone.Active && alone.SamePriority == 0 && alone.HigherPriority == 0 && alone.UnreadPriority == 0, "Without inventory rank counts no others");
    }
    static void NewGameStartIsNamedOnlyWhereTheGameStartsThere() {
        var bindings = new[] { SpawnPoints.NameBinding("Alarka"), SpawnPoints.PriorityBinding(5) };
        string Start(IReadOnlyList<string> lines) => lines.SingleOrDefault(line => line.StartsWith("New game:", StringComparison.Ordinal));
        foreach (var (nativeCount, rank, expected, notExpected) in new (int?, SpawnRank, string, string)[] {
            (0, null, "start here", null),
            (0, new SpawnRank(true, 0, 1, 0), null, null),
            (0, SpawnRank.Inactive, null, null),
            (3, null, null, null),
            (0, new SpawnRank(true, 2, 0, 0), "3 active", "start here"),
            (0, new SpawnRank(true, 0, 0, 1), "unless", null),
            (0, new SpawnRank(true, 0, 0, 2), "2 other", null),
            (0, new SpawnRank(true, 2, 0, 1), "3 active", "start here"),
            (null, null, "couldn't be read", null),
            (null, new SpawnRank(true, 0, 2, 0), null, null),
        }) {
            var line = Start(SpawnPoints.Uses(bindings, nativeCount, rank));
            if (expected == null) Assert(line == null, "Expected no New game line, got: " + line);
            else Assert(line != null && line.Contains(expected) && (notExpected == null || !line.Contains(notExpected)), "Unexpected New game line: " + line);
        }
        Assert(Start(SpawnPoints.Uses(new[] { SpawnPoints.NameBinding("Alarka") }, 0)) == null, "Without priority no default start is named");
        var withSetup = bindings.Concat(new[] { SpawnPoints.SetupBinding("ewh-steam") }).ToArray();
        Assert(SpawnPoints.Uses(withSetup, 0, SpawnRank.Inactive).Single(l => l.Contains("ewh-steam")).Contains("start here"), "Without native spawns setup starts here");
        var nativeSetup = SpawnPoints.Uses(withSetup, 2).Single(l => l.Contains("ewh-steam"));
        Assert(nativeSetup.Contains("2 native spawns") && !nativeSetup.Contains("start here"), "With native spawns setup claims no start here");
        var unreadSetup = SpawnPoints.Uses(withSetup, null).Single(l => l.Contains("ewh-steam"));
        Assert(unreadSetup.Contains("start here") && unreadSetup.Contains("couldn't be read"), "Unread native spawns make setup start conditional");
    }
    static void UnreadSetupsAreNamedAsUnread() {
        var uses = SpawnPoints.Uses(new[] { SpawnPoints.NameBinding("Alarka"), SpawnPoints.SetupsUnreadBinding("SetupDescriptor.spawnPoint is missing") }, 0);
        Assert(uses.Any(line => line.Contains("start setups couldn't be read") && line.Contains("spawnPoint is missing")) && !uses.Any(line => line.Contains("No start setup")),
            "Unread setups are named as unread, never as no setup");
        Assert(SpawnPoints.SetupBinding("  ") == null, "Blank setup identifier produces no binding");
    }
    static void RelationshipsAreRefusedBeforeMutation() {
        var (world, spawn, scene) = Setup();
        foreach (var (item, expected) in new[] {
            (Spawn("marker", extra: ",\"relationships\":{\"trackMarker\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":1}}"), "track-marker"),
            (Spawn("starter", placement: false, extra: ",\"starterPlacement\":{\"setup\":\"alarka-jct-start\",\"track\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":1}}"), StarterPlacements.NotAStarter) }) {
            var outcome = new PatchEngine(scene).Apply(Doc(item)).Outcomes.Values.Single();
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && outcome.Error.Contains(expected) && world.Mutations == 0 && Unedited(spawn), "Relationship on spawn point is refused before mutation");
        }
    }
    static void MinimumHoldsWithoutTheCapability() {
        var capabilities = new SceneCapabilities(() => new[] { "map" });
        capabilities.Add(new Scene { Maps = new[] { "map" } });
        capabilities.AddUnavailable(SpawnPoints.Structure, "The scene spawn point type is unavailable.");
        foreach (var patch in new[] { Doc(Spawn("move-alarka")), Doc(Spawn("by-component").Replace(",\"structure\":\"spawn-point-v1\"", "")) }) {
            var session = new PatchEditingSession(new PatchEngine(capabilities), new NativeMapEditor(), new Store { Patch = patch });
            Assert(session.MinimumPatcherVersion == SpawnPoints.RequiredVersion, "Spawn point target needs required version without capability");
        }
    }
    static void SpawnPointRootIsNoGroupRow() {
        var verdicts = SceneObjectRules.Classify(new Node("World", new Node("POIs",
            new Node("Alarka").With(SpawnPoints.Component).Family(),
            new Node("Bryson").With(SpawnPoints.Component, "UnityEngine.BoxCollider").Solid().Family())));
        foreach (var path in new[] { "World/POIs/Alarka", "World/POIs/Bryson" })
            Assert(verdicts.Single(v => v.Path == path).Disposition == GroupDisposition.ExistingFamily, path + " is no group row");
    }
}
