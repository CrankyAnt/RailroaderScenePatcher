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
        InventoryListsEachSpawnPointOnceWithoutProblems();
        GroupsWithSpawnPointsPointToTheFamily();
        RankCountsTheOtherActiveSpawnPoints();
        BindingsReadBack();
        RelationshipsAreRefusedBeforeMutation();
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
        Assert(session.Remove(AlarkaId).Applied && Unedited(spawn), "Remove returns serialized state captured before early apply");
    }
    static void NewGameStartLeavesOtherWorkForTheWorldLoad() {
        var (world, spawn, scene) = Setup();
        world.Objects["World/POIs/Bryson"] = new List<object> { new FakeSpawn() };
        world.Objects["World/POIs/Dillsboro"] = new List<object> { new FakeSpawn() };
        var dependent = Spawn("a-dependent", path: "World/POIs/Bryson").Replace("\"dependsOn\":[]", "\"dependsOn\":[\"move-alarka\"]");
        var following = SceneMod("following", "level4", "World/POIs/Dillsboro", SpawnPoints.Component, SpawnPoints.Structure,
            extra: FollowingPlacementJson(TrackLocationAnchor("S1")));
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
    // The Use in the game lines are window text and are checked in the game; the bindings they read are checked here.
    static void BindingsReadBack() {
        var bindings = new[] { SpawnPoints.NameBinding("Alarka"), SpawnPoints.PriorityBinding(0) };
        Assert(SpawnPoints.Priority(bindings.Select(binding => binding.Line)) == 0 && SpawnPoints.Priority(new[] { SpawnPoints.NameBinding("x").Line }) == null, "Priority reads back from bindings");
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
    static void SpawnPointRootIsNoGroupRow() {
        var verdicts = SceneObjectRules.Classify(new Node("World", new Node("POIs",
            new Node("Alarka").With(SpawnPoints.Component).Family(),
            new Node("Bryson").With(SpawnPoints.Component, "UnityEngine.BoxCollider").Solid().Family())));
        foreach (var path in new[] { "World/POIs/Alarka", "World/POIs/Bryson" })
            Assert(verdicts.Single(v => v.Path == path).Disposition == GroupDisposition.ExistingFamily, path + " is no group row");
    }
}
