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

static class SpawnPointTests
{
    const string Alarka = "World/POIs/Alarka";
    static readonly TargetIdentity AlarkaId = new TargetIdentity(
        "level4",
        Alarka,
        SpawnPoints.Component,
        SpawnPoints.Structure
    );
    static readonly double[] SpawnTurn = { 0, 0.707107, 0, 0.707107 };

    static string Spawn(
        string id,
        double x = 5210,
        string path = Alarka,
        string extra = "",
        bool placement = true,
        string structure = SpawnPoints.Structure,
        string component = SpawnPoints.Component
    ) =>
        SceneMod(
            id,
            "level4",
            path,
            component,
            structure,
            placement ? new[] { x, 650, -3100 } : null,
            placement ? SpawnTurn : null,
            extra: extra
        );

    static (FakeSpawnWorld world, FakeSpawn spawn, SpawnPointScene scene) Setup()
    {
        var world = new FakeSpawnWorld();
        var spawn = new FakeSpawn();
        world.Objects[Alarka] = new List<object> { spawn };
        return (world, spawn, new SpawnPointScene(world, Capability.Unchecked));
    }

    static bool Unedited(FakeSpawn spawn) =>
        spawn.Position.SequenceEqual(new[] { 4194.8, 645.5, -3139.2 })
        && spawn.Rotation.SequenceEqual(new[] { 0.0, 0, 0, 1 })
        && spawn.Active;

    static bool Moved(FakeSpawn spawn) =>
        Math.Abs(spawn.Position[0] - 4210) < 1e-9
        && spawn.Position[1] == 650
        && spawn.Position[2] == -3100
        && spawn.Rotation[1] == 0.707107;

    public static void Run()
    {
        GroundMaskTests.HeldMaskFollowsItsHolder(
            "Spawn point",
            masks =>
            {
                var (world, spawn, _) = Setup();
                return (spawn, new SpawnPointScene(world, Capability.Unchecked, masks));
            },
            Doc(Spawn("move-spawn", 5400))
        );
        FixedPlacementThroughTheOrigin();
        TargetResolutionIsExact();
        ActivityAndRepeatedApplication();
        GroupsWithSpawnPointsPointToTheFamily();
        RelationshipsAreRefusedBeforeMutation();
        SpawnPointRootIsNoGroupRow();
        NewGameStartPlacesSpawnPointsFirst();
        NewGameStartLeavesOtherWorkForTheWorldLoad();
    }

    static void NewGameStartPlacesSpawnPointsFirst()
    {
        var (world, spawn, scene) = Setup();
        var engine = new PatchEngine(scene);
        var doc = Doc(Spawn("move-alarka", extra: ",\"active\":false"));
        var early = engine.BeforeNewGameStart(doc, "");
        Assert(
            early.Error == null && early.Outcomes["move-alarka"].Applied && Moved(spawn) && !spawn.Active,
            "Spawn point is moved and disabled before new game reads it"
        );
        Assert(
            engine.Apply(doc, "").Outcomes["move-alarka"].Applied && Moved(spawn) && !spawn.Active,
            "World-load apply keeps the move"
        );
        var session = new PatchEditingSession(engine, new NativeMapEditor(), new Store { Patch = doc });
        Assert(
            session.Remove(AlarkaId).Applied && Unedited(spawn),
            "Remove returns serialized state captured before early apply"
        );
    }

    static void NewGameStartLeavesOtherWorkForTheWorldLoad()
    {
        var (world, spawn, scene) = Setup();
        world.Objects["World/POIs/Bryson"] = new List<object> { new FakeSpawn() };
        world.Objects["World/POIs/Dillsboro"] = new List<object> { new FakeSpawn() };
        var dependent = Spawn("a-dependent", path: "World/POIs/Bryson")
            .Replace("\"dependsOn\":[]", "\"dependsOn\":[\"move-alarka\"]");
        var following = SceneMod(
            "following",
            "level4",
            "World/POIs/Dillsboro",
            SpawnPoints.Component,
            SpawnPoints.Structure,
            extra: FollowingPlacementJson(TrackLocationAnchor("S1"))
        );
        var engine = new PatchEngine(scene);
        var early = engine.BeforeNewGameStart(Doc(Spawn("move-alarka"), dependent, following), "");
        Assert(
            early.Outcomes["move-alarka"].Applied
                && !early.Outcomes.ContainsKey("a-dependent")
                && !early.Outcomes.ContainsKey("following")
                && world.Mutations == 1
                && early.EarlyRouteUnavailable != null,
            "Only fixed, dependency-free spawn point modification applies early"
        );
        world.Refused = "The scene spawn point's scene isn't loaded.";
        var refused = new PatchEngine(scene).BeforeNewGameStart(Doc(Spawn("move-alarka", 5220)), "");
        Assert(
            refused.Outcomes.Count == 0 && world.Mutations == 1 && refused.EarlyRouteUnavailable != null,
            "Unready target is left untouched without failure"
        );
        world.Refused = null;
        Assert(
            engine.Apply(Doc(Spawn("move-alarka", 5220)), "").Outcomes["move-alarka"].Applied
                && Math.Abs(spawn.Position[0] - 4220) < 1e-9,
            "World-load apply runs every modification"
        );
    }

    static void FixedPlacementThroughTheOrigin()
    {
        var (_, spawn, scene) = Setup();
        var result = new PatchEngine(scene).Apply(Doc(Spawn("move-alarka")));
        Assert(
            result.Error == null && result.Outcomes["move-alarka"].Applied && Moved(spawn) && spawn.Active,
            "Spawn point takes map placement through origin"
        );
    }

    static void TargetResolutionIsExact()
    {
        var (world, _, scene) = Setup();
        var engine = new PatchEngine(scene);
        world.Objects["World/POIs/Twin"] = new List<object> { new FakeSpawn(), new FakeSpawn() };
        Assert(
            engine.Apply(DocFor("other", Spawn("other-map"))).Outcomes.Count == 0 && world.Mutations == 0,
            "Other map touches nothing"
        );
        foreach (
            var (id, mod) in new[]
            {
                ("missing", Spawn("missing", path: "World/POIs/Nowhere")),
                ("twin", Spawn("twin", path: "World/POIs/Twin")),
                ("group", Spawn("group", structure: SceneObjects.Structure, component: "UnityEngine.Transform")),
            }
        )
        {
            var outcome = engine.Apply(Doc(mod)).Outcomes[id];
            Assert(
                !outcome.Applied && outcome.Failure == FailureKind.Refused && world.Mutations == 0,
                id + " does not resolve"
            );
        }
        Assert(
            scene.Resolve(new TargetIdentity("level4", Alarka, SpawnPoints.Component, null)).Count == 1,
            "Identity without structure resolves by component"
        );
    }

    static void ActivityAndRepeatedApplication()
    {
        var (world, spawn, scene) = Setup();
        var engine = new PatchEngine(scene);
        var disable = Doc(Spawn("hide-alarka", extra: ",\"active\":false"));
        Assert(
            engine.Apply(disable).Outcomes["hide-alarka"].Applied && !spawn.Active && Moved(spawn),
            "Explicit disable deactivates moved spawn point"
        );
        spawn.Active = true;
        Assert(
            engine.Apply(disable).Outcomes["hide-alarka"].Applied && !spawn.Active && Moved(spawn),
            "Repeated application keeps placement and disable"
        );
        world.Origin = 1010;
        Assert(
            new PatchEngine(scene).Apply(disable).Outcomes["hide-alarka"].Applied
                && Math.Abs(spawn.Position[0] - 4200) < 1e-9,
            "New load at another origin reaches same map placement"
        );
        Assert(
            new PatchEngine(scene)
                .Apply(Doc(Spawn("show-alarka", extra: ",\"active\":true", placement: false)))
                .Outcomes["show-alarka"]
                .Applied && spawn.Active,
            "Explicit enable activates spawn point"
        );
    }

    static void GroupsWithSpawnPointsPointToTheFamily()
    {
        var verdict = SceneObjectRules
            .Classify(
                new Node(
                    "World",
                    Node.Scenery(
                        new Node(
                            "Town",
                            new Node("Depot", new Node("Spawn").With(SpawnPoints.Component), new Node("Shell").Solid())
                        )
                    )
                )
            )
            .Single(v => v.Path == "World/Large Scenery/Town/Depot");
        Assert(
            verdict.Disposition == GroupDisposition.InspectionOnly
                && verdict.RefusalCode == RefusalCode.SpawnPoints
                && verdict.ReasonIsSentence,
            "Group holding a spawn point names Spawn point family"
        );
    }

    static void RelationshipsAreRefusedBeforeMutation()
    {
        var (world, spawn, scene) = Setup();
        foreach (
            var (item, expected) in new[]
            {
                (
                    Spawn(
                        "marker",
                        extra: ",\"relationships\":{\"trackMarker\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":1}}"
                    ),
                    "track-marker"
                ),
                (
                    Spawn(
                        "starter",
                        placement: false,
                        extra: ",\"starterPlacement\":{\"setup\":\"alarka-jct-start\",\"track\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":1}}"
                    ),
                    StarterPlacements.NotAStarter
                ),
            }
        )
        {
            var outcome = new PatchEngine(scene).Apply(Doc(item)).Outcomes.Values.Single();
            Assert(
                !outcome.Applied
                    && outcome.Failure == FailureKind.Refused
                    && NotNull(outcome.Error).Contains(expected)
                    && world.Mutations == 0
                    && Unedited(spawn),
                "Relationship on spawn point is refused before mutation"
            );
        }
    }

    static void SpawnPointRootIsNoGroupRow()
    {
        var verdicts = SceneObjectRules.Classify(
            new Node(
                "World",
                new Node(
                    "POIs",
                    new Node("Alarka").With(SpawnPoints.Component).Family(),
                    new Node("Bryson").With(SpawnPoints.Component, "UnityEngine.BoxCollider").Solid().Family()
                )
            )
        );
        foreach (var path in new[] { "World/POIs/Alarka", "World/POIs/Bryson" })
            Assert(
                verdicts.Single(v => v.Path == path).Disposition == GroupDisposition.ExistingFamily,
                path + " is no group row"
            );
    }
}
