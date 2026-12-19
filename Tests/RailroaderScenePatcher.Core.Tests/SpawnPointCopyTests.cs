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

static class SpawnPointCopyTests
{
    const string Scene = "level4",
        Alarka = "World/POIs/Alarka",
        AlarkaJct = "World/POIs/Alarka Jct",
        Rhodo = "World/POIs/Rhodo",
        Key = "mod-object-alarka",
        Mod = "author/pack";
    static readonly string Made = ModObjects.Path(Alarka, Mod, Key);
    static readonly double[] Upright =  { 0, 0, 0, 1 },
        AtBryson =  { 4493, 12, 5415 };
    static readonly int[] ThreeAndOne = { 3, 1 };

    static TargetIdentity Id(string path) =>
        new TargetIdentity(Scene, path, SpawnPoints.Component, SpawnPoints.Structure);

    static readonly BaseMapFixture Map = new BaseMapFixture();
    static readonly string[] MapSpawns = Map
        .Objects.Where(o => o.Listed && o.Family == SpawnPoints.Family)
        .Select(o => o.Path)
        .OrderBy(p => p, StringComparer.Ordinal)
        .ToArray();

    static int PriorityOf(string path) =>
        path == Alarka ? 10
        : path == Rhodo ? -5
        : 0;

    sealed class Spawn : FakeSpawn
    {
        public int Priority;
        public double Radius = 3;
        public required string Name;
    }

    sealed class World : ModObjectHost, ISpawnPointPriorities
    {
        public readonly FakeSpawnWorld Spawns = new FakeSpawnWorld();
        public readonly List<KeyValuePair<string, Spawn>> Loaded = new List<KeyValuePair<string, Spawn>>();
        public readonly Dictionary<Spawn, string> Marks = new Dictionary<Spawn, string>();
        public readonly List<object> BuiltFrom = new List<object>();
        public readonly PatchEngine Engine;
        public bool ListsCopies;
        public bool RejectPriority,
            RejectRemoval;
        public override bool SupportsSources => true;
        public override bool SupportsNames => true;

        public World(IEnumerable<string>? missing = null)
        {
            foreach (var path in MapSpawns.Except(missing ?? Enumerable.Empty<string>()))
            {
                var spawn = new Spawn
                {
                    Priority = PriorityOf(path),
                    Radius = path == Alarka ? 7.5 : 3,
                    Name = ModObjects.NameOf(path),
                };
                Spawns.Objects[path] = new List<object> { spawn };
                Loaded.Add(new KeyValuePair<string, Spawn>(path, spawn));
            }
            var scene = new SceneCapabilities(() => Spawns.MapIds, null)
            {
                ModObjectWorld = this,
                SpawnPriorities = this,
            };
            scene.Add(new SpawnPointScene(Spawns, Capability.Unchecked));
            Engine = new PatchEngine(scene);
        }

        public Spawn? At(string path) =>
            Spawns.Objects.TryGetValue(path, out var found) && found.Count == 1 ? (Spawn)found[0] : null;

        public Spawn? Copy => Marks.Keys.SingleOrDefault();

        public override object Build(TargetIdentity identity, object source, Placement placement, string? markerId)
        {
            if (At(identity.Path) != null)
                throw new InvalidOperationException(ModObjects.Taken);
            var from = (Spawn)source;
            var made = new Spawn
            {
                Position = new[]
                {
                    placement.Position[0] - Spawns.Origin,
                    placement.Position[1],
                    placement.Position[2],
                },
                Rotation = (double[])placement.Rotation.Clone(),
                Priority = from.Priority,
                Radius = from.Radius,
                Name = ModObjects.NameOf(identity.Path),
            };
            Spawns.Objects[identity.Path] = new List<object> { made };
            Marks[made] = made.Name;
            BuiltFrom.Add(source);
            return made;
        }

        public override void Remove(object modObject)
        {
            if (RejectRemoval)
                throw new InvalidOperationException("The mod object could not be removed");
            foreach (var pair in Spawns.Objects.Where(p => p.Value.Contains(modObject)).ToArray())
                Spawns.Objects.Remove(pair.Key);
            Marks.Remove((Spawn)modObject);
        }

        public override string? BuildOf(object source) =>
            source is Spawn spawn ? "v1:1:spawn-point-" + spawn.Name : null;

        public override IReadOnlyList<SourceInstance> Identical(TargetIdentity source, string build) =>
            Instances().Where(i => BuildOf(i.Handle) == build).ToArray();

        public override IReadOnlyList<SourceInstance> Instances(TargetIdentity source) => Instances().ToArray();

        IEnumerable<SourceInstance> Instances() =>
            (
                ListsCopies
                    ? Marks.Keys.Select(c => new SourceInstance("World/POIs/" + c.Name, c))
                    : Enumerable.Empty<SourceInstance>()
            ).Concat(Loaded.Where(p => At(p.Key) != null).Select(p => new SourceInstance(p.Key, p.Value)));

        public override void Name(object modObject, string? name)
        {
            var copy = (Spawn)modObject;
            copy.Name = name ?? Marks[copy];
        }

        public override string NameOf(object modObject) => ((Spawn)modObject).Name;

        public IReadOnlyList<int> MapPriorities(string scene) =>
            Loaded.Where(p => At(p.Key) != null).Select(p => p.Value.Priority).ToArray();

        public int Priority(object spawnPoint) => ((Spawn)spawnPoint).Priority;

        public void SetPriority(object spawnPoint, int priority)
        {
            ((Spawn)spawnPoint).Priority = priority;
            if (RejectPriority)
                throw new InvalidOperationException("The spawn point priority write failed");
        }
    }

    static PatchEditingSession Session(World world, out Store store, out NativeMapEditor editor)
    {
        store = new Store();
        editor = new NativeMapEditor();
        var session = new PatchEditingSession(world.Engine, editor, store, LoadedMod.PatcherId, Mod);
        editor.Session = session;
        return session;
    }

    static JObject Modifications(PatchEditingSession session) =>
        NotNull((JObject?)JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]);

    static string Target(string path) =>
        "{\"scene\":\""
        + Scene
        + "\",\"path\":\""
        + path
        + "\",\"component\":\""
        + SpawnPoints.Component
        + "\",\"structure\":\""
        + SpawnPoints.Structure
        + "\"}";

    static string ModObject(string key, string source, string extra = "", bool build = true) =>
        "\""
        + key
        + "\":{\"target\":"
        + Target(ModObjects.Path(source, Mod, key))
        + ",\"source\":"
        + Target(source).TrimEnd('}')
        + (build ? ",\"build\":\"v1:1:spawn-point-" + ModObjects.NameOf(source) + "\"" : "")
        + "}"
        + ","
        + FixedPlacement(AtBryson, Upright)
        + extra
        + ",\"dependsOn\":[]}";

    internal static void Run()
    {
        PlacingLeavesTheTeleportNameEmpty();
        TheTeleportNameIsTheObjectName();
        ASlashIsRefusedWithItsReason();
        MovingAndRenamingKeepTheIdentity();
        TheTeleportNameHoldsThroughSaveAndReload();
        OnlyADuplicatedSpawnPointTakesATeleportName();
        TheCopyRanksBelowEveryMapSpawnPointWithItsSourceRadius();
        FailureToRemoveAnUnfinishedModObjectReportsIncompleteCleanup();
        FailureToRemoveAPlacementReportsIncompleteCleanup();
        AMissingOriginalFallsBackToTheFirstMapSpawnPoint();
        NoCopyIsTheFallbackSourceOfAnother();
        Console.WriteLine("PASS: spawn point copies");
    }

    static void FailureToRemoveAnUnfinishedModObjectReportsIncompleteCleanup()
    {
        foreach (var failDuringPreparation in new[] { true, false })
        {
            var world = new World { RejectPriority = failDuringPreparation, RejectRemoval = true };
            world.Spawns.ThrowAfterPlacement = !failDuringPreparation;
            var result = world.Engine.Apply(Doc(ModObject(Key, Alarka)), Mod).Outcomes[Key];
            var remaining = world.Copy;
            Assert(
                remaining != null
                    && !result.Applied
                    && result.Failure == FailureKind.IncompleteCleanup
                    && ReferenceEquals(result.ResolvedTarget, remaining)
                    && result.Remaining.Count > 0,
                "Failed removal leaves tracked mod object after "
                    + (failDuringPreparation ? "preparation" : "application")
            );
            var session = Session(world, out _, out _);
            Assert(
                !session.Recheck(Id(Made)).Applied && session.CleanupUnverified(Id(Made)),
                "Recheck cannot verify failed removal"
            );
            world.RejectRemoval = false;
            world.Engine.Apply(Doc(), Mod);
            Assert(
                world.Copy == null && world.At(Made) == null,
                "Removing entry lets later application remove unfinished mod object"
            );
        }
    }

    static void FailureToRemoveAPlacementReportsIncompleteCleanup()
    {
        var world = new World { RejectRemoval = true };
        var session = Session(world, out _, out var editor);
        var before = session.ScenePatchFileText;
        var undoCount = editor.UndoGroups.Count;
        world.Spawns.ThrowAfterPlacement = true;
        var result = session.PlaceModObject(Id(Alarka), new Placement(AtBryson, Upright));
        Assert(
            !result.Applied
                && result.Failure == FailureKind.IncompleteCleanup
                && result.Remaining.Count > 0
                && TargetIdentity.SameObject(result.Target, Id(Made))
                && world.At(Made) == world.Copy
                && world.Copy != null,
            "Placement and removal failure reports incomplete cleanup"
        );
        Assert(
            session.ScenePatchFileText == before && editor.UndoGroups.Count == undoCount,
            "Failed placement leaves file and Undo history unchanged"
        );
        Assert(
            session.CleanupNeedsReload(NotNull(result.Target)) && !session.Recheck(NotNull(result.Target)).Applied,
            "Recheck cannot clear guard while mod object still needs removal"
        );
        world.RejectRemoval = false;
        world.Engine.Apply(Doc(), Mod);
        Assert(
            world.Copy == null && !session.CleanupUnverified(NotNull(result.Target)),
            "Reapplying file removes unfinished mod object and clears guard"
        );
    }

    static void PlacingLeavesTheTeleportNameEmpty()
    {
        var world = new World();
        var session = Session(world, out _, out _);
        var placed = session.PlaceModObject(Id(Alarka), new Placement(AtBryson, Upright));
        Assert(placed.Applied && TargetIdentity.SameObject(placed.Target, Id(Made)), "Spawn point is duplicated");
        var item = (JObject?)Modifications(session)[Key];
        Assert(
            item != null
                && item[ModObjects.TeleportNameMember] == null
                && NotNull(world.Copy).Name == ModObjects.NameOf(Made),
            "Copy has no teleport name after placing and uses mark name"
        );
    }

    static void TheTeleportNameIsTheObjectName()
    {
        var world = new World();
        var session = Session(world, out _, out var editor);
        session.PlaceModObject(Id(Alarka), new Placement(AtBryson, Upright));
        var named = session.SetTeleportName(Id(Made), "  Bryson Yard ", null);
        var item = NotNull((JObject?)Modifications(session)[Key]);
        Assert(
            named.Applied
                && (string?)item[ModObjects.TeleportNameMember] == "Bryson Yard"
                && NotNull(world.Copy).Name == "Bryson Yard"
                && (string?)NotNull(item["target"])["path"] == Made
                && Modifications(session).Count == 1,
            "Teleport name sets modification value and object name while keeping target path"
        );
        editor.Undo();
        Assert(
            NotNull(world.Copy).Name == ModObjects.NameOf(Made)
                && NotNull(Modifications(session)[Key])[ModObjects.TeleportNameMember] == null,
            "Undo returns mark name"
        );
        editor.Redo();
        Assert(
            NotNull(world.Copy).Name == "Bryson Yard"
                && (string?)NotNull(Modifications(session)[Key])[ModObjects.TeleportNameMember] == "Bryson Yard",
            "Redo restores teleport name"
        );
        Assert(
            session.SetTeleportName(Id(Made), "", null).Applied
                && NotNull(world.Copy).Name == ModObjects.NameOf(Made)
                && NotNull(Modifications(session)[Key])[ModObjects.TeleportNameMember] == null,
            "Empty field clears teleport name"
        );
    }

    static void ASlashIsRefusedWithItsReason()
    {
        var world = new World();
        var session = Session(world, out _, out _);
        session.PlaceModObject(Id(Alarka), new Placement(AtBryson, Upright));
        session.SetTeleportName(Id(Made), "Bryson Yard", null);
        var before = session.ScenePatchFileText;
        var refused = session.SetTeleportName(Id(Made), "Bryson/Yard", null);
        Assert(
            !refused.Applied
                && refused.Failure == FailureKind.Refused
                && session.ScenePatchFileText == before
                && NotNull(world.Copy).Name == "Bryson Yard",
            "Slash is refused and changes nothing"
        );
        var load = new World()
            .Engine.Apply(Doc(ModObject(Key, Alarka, ",\"teleportName\":\"Bryson/Yard\"")), Mod)
            .Outcomes[Key];
        Assert(
            !load.Applied && load.Error == ModObjects.TeleportNameSlash && load.Cause == FailureCause.InvalidDefinition,
            "File with slash in teleport name fails that copy"
        );
    }

    static void MovingAndRenamingKeepTheIdentity()
    {
        var world = new World();
        var session = Session(world, out _, out var editor);
        session.PlaceModObject(Id(Alarka), new Placement(AtBryson, Upright));
        session.SetTeleportName(Id(Made), "Bryson Yard", null);
        var move = session.Edit(Id(Made), new Placement(new[] { 4520.0, 12, 5390 }, Upright), null);
        var disable = session.Edit(Id(Made), null, false);
        var item = NotNull((JObject?)Modifications(session)[Key]);
        Assert(
            move.Applied
                && disable.Applied
                && (string?)item[ModObjects.TeleportNameMember] == "Bryson Yard"
                && NotNull(world.Copy).Name == "Bryson Yard"
                && !NotNull(world.Copy).Active,
            "Moving and disabling keep teleport name"
        );
        var target = NotNull(item["target"]).DeepClone();
        var source = NotNull(item["source"]).DeepClone();
        var placement = NotNull(item["placement"]).DeepClone();
        var renamed = session.SetTeleportName(Id(Made), "Whittier Siding", null);
        item = NotNull((JObject?)Modifications(session)[Key]);
        Assert(
            renamed.Applied
                && JToken.DeepEquals(target, item["target"])
                && JToken.DeepEquals(source, item["source"])
                && JToken.DeepEquals(placement, item["placement"])
                && (bool)NotNull(item["active"]) == false,
            "Rename leaves target path, source, placement, and activity unchanged"
        );
        editor.Undo();
        Assert(
            NotNull(world.Copy).Name == "Bryson Yard" && !NotNull(world.Copy).Active,
            "Undo of rename returns earlier name only"
        );
    }

    static void TheTeleportNameHoldsThroughSaveAndReload()
    {
        var world = new World();
        var session = Session(world, out var store, out _);
        session.PlaceModObject(Id(Alarka), new Placement(AtBryson, Upright));
        session.SetTeleportName(Id(Made), "Bryson Yard", null);
        session.BeginSave();
        session.CompleteNativeSave();
        Assert(
            store.Patch != null && store.Patch.Contains("\"teleportName\": \"Bryson Yard\""),
            "Save writes teleport name"
        );
        var next = new World();
        Assert(
            next.Engine.Apply(NotNull(store.Patch), Mod).Outcomes[Key].Applied && next.At(Made)?.Name == "Bryson Yard",
            "Reload builds copy under mark with teleport name"
        );
        var nextEditor = new NativeMapEditor();
        var nextSession = new PatchEditingSession(
            next.Engine,
            nextEditor,
            new Store { Patch = store.Patch },
            LoadedMod.PatcherId,
            Mod
        );
        nextEditor.Session = nextSession;
        Assert(
            nextSession.Edit(Id(Made), new Placement(new[] { 4500.0, 12, 5400 }, Upright), null).Applied
                && NotNull(next.At(Made)).Name == "Bryson Yard"
                && (string?)NotNull(Modifications(nextSession)[Key])[ModObjects.TeleportNameMember] == "Bryson Yard",
            "Reloaded session reads teleport name and edits copy by mark"
        );
    }

    static void OnlyADuplicatedSpawnPointTakesATeleportName()
    {
        var world = new World();
        var map =
            "\"move-alarka\":{\"target\":"
            + Target(Alarka)
            + ",\"teleportName\":\"Home\","
            + FixedPlacement(new[] { 5210.0, 650, -3100 }, Upright)
            + ",\"dependsOn\":[]}";
        var outcome = world.Engine.Apply(Doc(map), Mod).Outcomes["move-alarka"];
        Assert(
            !outcome.Applied && outcome.Error == ModObjects.TeleportNameOnlySpawnPoints,
            "Map spawn point modification refuses teleport name"
        );
        var refused = Session(world, out _, out _).SetTeleportName(Id(Alarka), "Home", null);
        Assert(
            !refused.Applied && refused.Failure == FailureKind.Refused && NotNull(world.At(Alarka)).Name == "Alarka",
            "Set teleport name refuses map spawn point"
        );
        Assert(
            ModObjects.TakesTeleportName(SpawnPoints.Structure)
                && !ModObjects.TakesTeleportName(SceneObjects.Structure),
            "Only spawn point structure takes teleport name"
        );
    }

    static void TheCopyRanksBelowEveryMapSpawnPointWithItsSourceRadius()
    {
        var world = new World();
        var session = Session(world, out _, out _);
        session.PlaceModObject(Id(Alarka), new Placement(AtBryson, Upright));
        var copy = NotNull(world.Copy);
        Assert(
            copy.Priority == -6 && world.Loaded.All(p => p.Value.Priority > copy.Priority) && copy.Radius == 7.5,
            "Copy ranks below map spawn points and keeps source radius"
        );
        Assert(
            SpawnPointCopies.Priority(ThreeAndOne, 9) == 0
                && SpawnPointCopies.Priority(Array.Empty<int>(), 4) == 3
                && SpawnPointCopies.Priority(new[] { Int32.MinValue }, 0) == Int32.MinValue,
            "Priority rule: one below lowest"
        );
        var again = session.PlaceModObject(Id(Made), new Placement(new[] { 4600.0, 12, 5400 }, Upright));
        var second = (JObject)Modifications(session).Properties().Single(p => p.Name != Key).Value;
        Assert(
            again.Applied
                && (string?)NotNull(second["source"])["path"] == Alarka
                && second[ModObjects.TeleportNameMember] == null
                && world.Marks.Keys.All(c => c.Priority == -6),
            "Copy of a copy names map spawn point as source and ranks below map"
        );
        var early = new World().Engine.BeforeNewGameStart(Doc(ModObject(Key, Alarka)), Mod);
        Assert(
            !early.Outcomes.ContainsKey(Key) && early.EarlyRouteUnavailable == null,
            "No copy is built before new game starts"
        );
    }

    static void AMissingOriginalFallsBackToTheFirstMapSpawnPoint()
    {
        foreach (var build in new[] { true, false })
        {
            var world = new World(new[] { Alarka });
            Assert(
                world.Identical(Id(Alarka), "v1:1:spawn-point-Alarka").Count == 0,
                "No loaded spawn point has build of Alarka"
            );
            var result = world.Engine.Apply(
                Doc(ModObject(Key, Alarka, ",\"teleportName\":\"Bryson Yard\"", build)),
                Mod
            );
            Assert(
                MapSpawns.First(p => p != Alarka) == AlarkaJct,
                "Alarka Jct is first loaded spawn point in fixed order"
            );
            Assert(
                result.Outcomes[Key].Applied && ReferenceEquals(world.BuiltFrom.Single(), world.At(AlarkaJct)),
                "Copy is built from Alarka Jct"
            );
            Assert(
                NotNull(world.At(Made)).Name == "Bryson Yard"
                    && NotNull(world.At(Made)).Priority == -6
                    && NotNull(world.At(Made)).Radius == 3,
                "Copy takes teleport name, lower priority, and fallback radius"
            );
        }
    }

    static void NoCopyIsTheFallbackSourceOfAnother()
    {
        var world = new World(new[] { Alarka }) { ListsCopies = true };
        var result = world.Engine.Apply(
            Doc(ModObject("mod-object-a", AlarkaJct, ",\"teleportName\":\"Aaa\""), ModObject("mod-object-b", Alarka)),
            Mod
        );
        Assert(
            result.Outcomes["mod-object-a"].Applied
                && result.Outcomes["mod-object-b"].Applied
                && world.BuiltFrom.Count == 2
                && world.BuiltFrom.All(s => world.Loaded.Any(p => ReferenceEquals(p.Value, s)))
                && ReferenceEquals(world.BuiltFrom[1], world.At(AlarkaJct)),
            "Second copy is built from map spawn point Alarka Jct, not first copy"
        );
    }
}
