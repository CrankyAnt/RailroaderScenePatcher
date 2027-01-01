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
        .Objects.Where(o => o.Listed && o.FamilyId == FamilyId.SpawnPoint)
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
        public readonly SceneCapabilities Scene;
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
            Scene = scene;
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
        AnUnderlyingModKeepsTheTeleportNameOfItsCopy();
        ASpawnPointStandsAtThePlaceOfEachModFeature();
        TheCopyRanksBelowEveryMapSpawnPointWithItsSourceRadius();
        FailureToRemoveAnUnfinishedModObjectReportsIncompleteCleanup();
        FailureToRemoveAPlacementReportsIncompleteCleanup();
        AMissingOriginalFallsBackToTheFirstMapSpawnPoint();
        NoCopyIsTheFallbackSourceOfAnother();
        OutsideChangesReachTheCopies();
        AFailedOutsideChangeRestoresTheCopies();
        ARefusedOutsideChangeLeavesTheCopyUntilItIsCorrectedOrRemoved();
        ARefusalBelongsToItsOwnEntryOnly();
        AFailedReplacementRestoresTheEarlierCopy();
        Console.WriteLine("PASS: spawn point copies");
    }

    static void ASpawnPointStandsAtThePlaceOfEachModFeature()
    {
        static string Variant(string key, string features, string placement) =>
            "\""
            + key
            + "\":{\"target\":"
            + Target(Alarka)
            + ",\"modFeatures\":["
            + features
            + "]"
            + placement
            + ",\"dependsOn\":[]}";
        var world = new World();
        var file = Doc(
            Variant("spawn", FeatureInstanceTests.YardItem, ""),
            Variant("spawn-2", FeatureInstanceTests.DepotItem, "," + FixedPlacement(AtBryson, Upright))
        );
        var original = NotNull(world.At(Alarka));
        var before = original.Position.ToArray();
        var mod = RuntimeRuns
            .Mod(new PatchSource(Mod, null, "1.0"), file)
            .Following(() => ModFeaturesOn.Of(new[] { FeatureInstanceTests.Yard, FeatureInstanceTests.Depot }));
        var runtime = new PatchRuntime(world.Engine, new TestDiagnostics(), "1.3.0", "game");
        runtime.BeforeNewGameStart(mod);
        Assert(world.Copy == null, "Only the original matters for the start of a new game");
        runtime.ApplyLoaded(new[] { mod }, null);
        Assert(
            original.Position.SequenceEqual(before)
                && Near(
                    NotNull(world.Copy).Position,
                    new[] { AtBryson[0] - world.Spawns.Origin, AtBryson[1], AtBryson[2] }
                ),
            "The original keeps its place, and the other mod feature has an instance"
        );
    }

    static void AnUnderlyingModKeepsTheTeleportNameOfItsCopy()
    {
        var made = ModObjects.Path(Alarka, LayeredMap.Underlying, Key);
        var world = new World();
        var map = new LayeredMap(
            world.Scene,
            Doc(ModObject(Key, Alarka, ",\"teleportName\":\"Bryson Yard\"").Replace(Target(Made), Target(made)))
        );
        Assert(world.Copy?.Name == "Bryson Yard", "The underlying mod names its copy");
        Assert(
            !map.Session.SetTeleportName(Id(made), "Other", null).Applied
                && !map.Session.SetTeleportName(Id(made), null, null).Applied
                && world.Copy?.Name == "Bryson Yard"
                && map.Entries.Count == 0,
            "The edited mod can't name it"
        );
        Assert(
            map.Session.Edit(Id(made), null, false).Applied
                && map.Session.Remove(Id(made)).Applied
                && world.Copy?.Name == "Bryson Yard",
            "Another setting and its removal keep the name"
        );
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

    static string Named(string name) => ModObject(Key, Alarka, ",\"teleportName\":\"" + name + "\"");

    static PatchEditingSession Loaded(World world, string patch, out Store store) =>
        Loaded(world, patch, out store, out _);

    static PatchEditingSession Loaded(World world, string patch, out Store store, out NativeMapEditor editor)
    {
        world.Engine.Apply(patch, Mod);
        store = new Store { Patch = patch };
        editor = new NativeMapEditor();
        var session = new PatchEditingSession(world.Engine, editor, store, LoadedMod.PatcherId, Mod);
        editor.Session = session;
        return session;
    }

    static Outcome Accept(PatchEditingSession session, bool import, bool fileWinsConflicts = false)
    {
        session.CheckFileVersion();
        if (!import)
            return session.UseFileVersion(session.ObservedVersion);
        Assert(session.OpenImport().Applied, "Overview opens");
        if (fileWinsConflicts)
            foreach (var conflict in NotNull(session.Import).Conflicts)
                session.ChooseImportVersion(conflict.Number, true);
        return session.ApplyImport();
    }

    static void FailTheNextPlacementBesides(World world, Spawn? kept) =>
        world.Spawns.InterceptSetPlacement = (target, _) =>
        {
            if (ReferenceEquals(target, kept))
                return false;
            world.Spawns.InterceptSetPlacement = null;
            throw new InvalidOperationException("injected failure before placement");
        };

    static void OutsideChangesReachTheCopies()
    {
        var other = ModObject(Key, Rhodo, ",\"teleportName\":\"First\"");
        foreach (var import in new[] { true, false })
        foreach (
            var (name, before, after, copy, source) in new (string, string, string, string?, string?)[]
            {
                ("added", "", Named("First"), "First", Alarka),
                ("renamed", Named("First"), Named("Second"), "Second", Alarka),
                ("name cleared", Named("First"), ModObject(Key, Alarka), ModObjects.NameOf(Made), Alarka),
                ("removed", Named("First"), "", null, null),
                ("made from another source", Named("First"), other, "First", Rhodo),
            }
        )
        {
            var world = new World();
            var session = Loaded(world, Doc(before), out var store);
            store.Patch = Doc(after);
            var told = 0;
            session.ModObjectsChanged = () => told++;
            var accepted = Accept(session, import);
            Assert(
                accepted.Applied
                    && world.Copy?.Name == copy
                    && (source == null || ReferenceEquals(world.BuiltFrom.Last(), world.At(source)))
                    && !session.Outstanding(false).Contains(SaveItem.PatchFile)
                    && told == 1,
                name + " outside: the copies match the file, import: " + import + ", " + accepted.Error
            );
            if (import)
                Assert(
                    NotNull(session.LastImport).Changes == 1 && NotNull(session.LastImport).NotApplied.Count == 0,
                    name + " outside: the result counts the change"
                );
        }
    }

    static void AFailedOutsideChangeRestoresTheCopies()
    {
        var moved =
            "\"move-rhodo\":{\"target\":"
            + Target(Rhodo)
            + ","
            + FixedPlacement(new[] { 5210.0, 650, -3100 }, Upright)
            + ",\"dependsOn\":[]}";
        foreach (var failing in new[] { moved, ModObject("mod-object-rhodo", Rhodo) })
        foreach (
            var (name, before, after) in new[]
            {
                ("added", "", Named("First")),
                ("renamed", Named("First"), Named("Second")),
                ("removed", Named("First"), ""),
            }
        )
        {
            var world = new World();
            var session = Loaded(world, Doc(before), out var store);
            var text = session.ScenePatchFileText;
            store.Patch = Doc(new[] { after, failing }.Where(item => item.Length != 0).ToArray());
            var first = world.Copy;
            FailTheNextPlacementBesides(world, first);
            var failed = Accept(session, true);
            Assert(
                !failed.Applied
                    && failed.Failure == FailureKind.Restored
                    && world.Spawns.InterceptSetPlacement == null
                    && session.ScenePatchFileText == text
                    && world.Copy?.Name == (before.Length == 0 ? null : "First")
                    && (world.Copy == null || Near(world.Spawns.ToMap(world.Copy.Position), AtBryson)),
                name + " outside: a failed import restores the copies: " + failed.Error
            );
        }
    }

    static void ARefusedOutsideChangeLeavesTheCopyUntilItIsCorrectedOrRemoved()
    {
        string Waiting(string entry) =>
            entry
                .Replace("\"dependsOn\":[]", "\"dependsOn\":[\"gone\"]")
                .Replace(FixedPlacement(AtBryson, Upright), FixedPlacement(new[] { 4600.0, 12, 5400 }, Upright));
        var other = ModObject(Key, Rhodo, ",\"teleportName\":\"Second\"");
        foreach (var import in new[] { true, false })
        foreach (var importNext in new[] { true, false })
        foreach (
            var (name, refused) in new[]
            {
                ("invalid name", Named("Bryson/Yard")),
                ("missing prerequisite", Waiting(Named("Second"))),
                ("missing prerequisite and another source", Waiting(other)),
                ("invalid name and another source", other.Replace("Second", "Bryson/Yard")),
            }
        )
        foreach (
            var (next, corrected, copy, source) in new (string, string?, string?, string?)[]
            {
                ("remove all", null, null, null),
                ("removed outside", "", null, null),
                ("corrected", Named("Second"), "Second", Alarka),
                ("corrected from another source", other, "Second", Rhodo),
                ("back as it was", Named("First"), "First", Alarka),
            }
        )
        {
            var world = new World();
            var session = Loaded(world, Doc(Named("First")), out var store);
            var first = world.Copy;
            store.Patch = Doc(refused);
            var accepted = Accept(session, import);
            var line = name + ", import: " + import + ", then " + next + ", import: " + importNext + ": ";
            Assert(
                accepted.Applied
                    && ReferenceEquals(world.Copy, first)
                    && first?.Name == "First"
                    && Near(world.Spawns.ToMap(first.Position), AtBryson)
                    && session.NotApplied(Id((string?)Modifications(session)[Key]?["target"]?["path"] ?? "")) != null,
                line + "the copy stays as it was and the modification counts as refused: " + accepted.Error
            );
            if (corrected != null)
                store.Patch = Doc(corrected);
            var outcome =
                corrected == null
                    ? session.RemoveAll(EmptyFileChoice.Keep, ShownFile.Version(session))
                    : Accept(session, importNext);
            Assert(
                outcome.Applied
                    && world.Copy?.Name == copy
                    && world.Marks.Count == (copy == null ? 0 : 1)
                    && (source == null || ReferenceEquals(world.BuiltFrom.Last(), world.At(source)))
                    && Modifications(session).Count == (copy == null ? 0 : 1)
                    && (copy == null || session.NotApplied(Id(ModObjects.Path(source ?? "", Mod, Key))) == null),
                line + "the world is as the file says: " + outcome.Error + " " + world.Copy?.Name
            );
        }
    }

    static void ARefusalBelongsToItsOwnEntryOnly()
    {
        foreach (
            var (name, step, refused) in new (string, Action<PatchEditingSession, NativeMapEditor>[], bool)[]
            {
                ("as read", Array.Empty<Action<PatchEditingSession, NativeMapEditor>>(), true),
                ("removed", new[] { RemoveAll }, false),
                ("removed and a valid copy with its key", new[] { RemoveAll, PlaceCopy }, false),
                ("copy undone", new[] { RemoveAll, PlaceCopy, Undo }, false),
                ("copy and removal undone", new[] { RemoveAll, PlaceCopy, Undo, Undo }, true),
                ("removal redone", new[] { RemoveAll, Undo, Redo }, false),
            }
        )
        {
            var world = new World();
            var session = Loaded(world, Doc(Named("Bryson/Yard")), out _, out var editor);
            foreach (var act in step)
                act(session, editor);
            Assert(
                session.ScenePatchFileDiagnostics.Count == (refused ? 1 : 0),
                name + ": " + session.ScenePatchFileDiagnostics.Count + " refusals"
            );
        }

        static void RemoveAll(PatchEditingSession session, NativeMapEditor editor) =>
            Assert(session.RemoveAll(EmptyFileChoice.Keep, ShownFile.Version(session)).Applied, "Remove all applies");
        static void PlaceCopy(PatchEditingSession session, NativeMapEditor editor)
        {
            Assert(session.PlaceModObject(Id(Alarka), new Placement(AtBryson, Upright)).Applied, "Copy is placed");
            Assert(Modifications(session)[Key] != null, "Copy reuses the free key");
        }
        static void Undo(PatchEditingSession session, NativeMapEditor editor) => editor.Undo();
        static void Redo(PatchEditingSession session, NativeMapEditor editor) => editor.Redo();
    }

    static void AFailedReplacementRestoresTheEarlierCopy()
    {
        var invalid = ModObject("mod-object-invalid", Rhodo, ",\"teleportName\":\"A/B\"");
        foreach (var import in new[] { true, false })
        {
            var world = new World();
            var session = Loaded(world, Doc(Named("First")), out var store, out var editor);
            var edited = session.SetTeleportName(Id(Made), "Edited", null);
            Assert(edited.Applied && world.Copy?.Name == "Edited", "An edit precedes the replacement");
            var text = session.ScenePatchFileText;
            var outstanding = session.Outstanding(false);
            var first = world.Copy;
            store.Patch = Doc(ModObject(Key, Rhodo, ",\"teleportName\":\"Second\""), invalid);
            FailTheNextPlacementBesides(world, first);
            var failed = Accept(session, import, fileWinsConflicts: true);
            Assert(
                !failed.Applied
                    && world.Spawns.InterceptSetPlacement == null
                    && world.Marks.Count == 1
                    && world.Copy?.Name == "Edited"
                    && ReferenceEquals(world.BuiltFrom.Last(), world.At(Alarka))
                    && session.ScenePatchFileText == text
                    && session.Outstanding(false).SequenceEqual(outstanding)
                    && session.NotApplied(Id(Made)) == null,
                "A failed replacement restores the copy and the file, import: " + import + ": " + failed.Error
            );
            editor.Undo();
            Assert(world.Copy?.Name == "First", "The earlier edit can still be undone, import: " + import);
            editor.Redo();
            var second = Accept(session, import, fileWinsConflicts: true);
            Assert(
                second.Applied
                    && world.Marks.Count == 1
                    && world.Copy?.Name == "Second"
                    && ReferenceEquals(world.BuiltFrom.Last(), world.At(Rhodo))
                    && session.NotApplied(Id(ModObjects.Path(Rhodo, Mod, "mod-object-invalid"))) != null,
                "A second try works and the refused modification doesn't block it, import: "
                    + import
                    + ": "
                    + second.Error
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
