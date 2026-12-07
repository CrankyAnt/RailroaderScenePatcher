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

// A duplicated spawn point: a teleport point under the name its modder gives it. The teleport name is a value of the
// copy's own modification and becomes the copy's object name in the game, by which the console's teleport command
// finds it; the target path, ending with the mark, stays its identity. The copy takes a priority below
// every map spawn point and keeps its source's radius; when its original is missing, the first loaded spawn point in
// the fixed order is its source, never another copy. The spawn points are those of the base-game map fixture.
static class SpawnPointCopyTests {
    const string Scene = "level4", Alarka = "World/POIs/Alarka", AlarkaJct = "World/POIs/Alarka Jct", Rhodo = "World/POIs/Rhodo", Key = "mod-object-alarka", Mod = "author/pack";
    static readonly string Made = ModObjects.Path(Alarka, Mod, Key);
    static readonly double[] Upright = { 0, 0, 0, 1 }, AtBryson = { 4493, 12, 5415 };
    static TargetIdentity Id(string path) => new TargetIdentity(Scene, path, SpawnPoints.Component, SpawnPoints.Structure);
    static readonly BaseMapFixture Map = new BaseMapFixture();
    // The spawn points of the base-game map fixture, in the fixed order: by hierarchy path in ordinal order.
    static readonly string[] MapSpawns = Map.Objects.Where(o => o.Listed && o.Family == SpawnPoints.Family).Select(o => o.Path).OrderBy(p => p, StringComparer.Ordinal).ToArray();
    // Priorities the fixture does not record: Alarka is the default start, Rhodo the lowest, the others 0.
    static int PriorityOf(string path) => path == Alarka ? 10 : path == Rhodo ? -5 : 0;

    // A scene spawn point with the fields of Character.SpawnPoint and its object name.
    sealed class Spawn : FakeSpawn { public int Priority; public double Radius = 3; public string Name; }
    // The loaded map with its spawn points, and the host that builds copies as the native world does: a copy keeps the
    // source's fields, as Object.Instantiate copies them, and stands under its target path, by which the scene finds it
    // whatever its object name.
    sealed class World : ModObjectHost, ISpawnPointPriorities {
        public readonly FakeSpawnWorld Spawns = new FakeSpawnWorld();
        public readonly List<KeyValuePair<string, Spawn>> Loaded = new List<KeyValuePair<string, Spawn>>();
        public readonly Dictionary<Spawn, string> Marks = new Dictionary<Spawn, string>();
        public readonly List<object> BuiltFrom = new List<object>();
        public readonly PatchEngine Engine;
        // A host that wrongly lists the copies it built first among the identical spawn points, under their object names.
        public bool ListsCopies;
        public bool RejectPriority, RejectRemoval;
        public override bool SupportsSources => true;
        public override bool SupportsNames => true;
        public World(IEnumerable<string> missing = null) {
            foreach (var path in MapSpawns.Except(missing ?? Enumerable.Empty<string>())) {
                var spawn = new Spawn { Priority = PriorityOf(path), Radius = path == Alarka ? 7.5 : 3, Name = ModObjects.NameOf(path) };
                Spawns.Objects[path] = new List<object> { spawn };
                Loaded.Add(new KeyValuePair<string, Spawn>(path, spawn));
            }
            var scene = new SceneCapabilities(() => Spawns.MapIds, null) { ModObjectWorld = this, SpawnPriorities = this };
            scene.Add(new SpawnPointScene(Spawns, Capability.Unchecked));
            Engine = new PatchEngine(scene);
        }
        public Spawn At(string path) => Spawns.Objects.TryGetValue(path, out var found) && found.Count == 1 ? (Spawn)found[0] : null;
        public Spawn Copy => Marks.Keys.SingleOrDefault();
        public override object Build(TargetIdentity identity, object source, Placement placement, string markerId) {
            if (At(identity.Path) != null) throw new InvalidOperationException(ModObjects.Taken);
            var from = (Spawn)source;
            var made = new Spawn { Position = new[] { placement.Position[0] - Spawns.Origin, placement.Position[1], placement.Position[2] }, Rotation = (double[])placement.Rotation.Clone(),
                Priority = from.Priority, Radius = from.Radius, Name = ModObjects.NameOf(identity.Path) };
            Spawns.Objects[identity.Path] = new List<object> { made };
            Marks[made] = made.Name;
            BuiltFrom.Add(source);
            return made;
        }
        public override void Remove(object modObject) {
            if (RejectRemoval) throw new InvalidOperationException("The mod object could not be removed");
            foreach (var pair in Spawns.Objects.Where(p => p.Value.Contains(modObject)).ToArray()) Spawns.Objects.Remove(pair.Key);
            Marks.Remove((Spawn)modObject);
        }
        // Each map spawn point has a build of its own, as spawn points with different models or radii do.
        public override string BuildOf(object source) => source is Spawn spawn ? "v1:1:spawn-point-" + spawn.Name : null;
        public override IReadOnlyList<SourceInstance> Identical(TargetIdentity source, string build) => Instances().Where(i => BuildOf(i.Handle) == build).ToArray();
        public override IReadOnlyList<SourceInstance> Instances(TargetIdentity source) => Instances().ToArray();
        IEnumerable<SourceInstance> Instances() =>
            (ListsCopies ? Marks.Keys.Select(c => new SourceInstance("World/POIs/" + c.Name, c)) : Enumerable.Empty<SourceInstance>())
                .Concat(Loaded.Where(p => At(p.Key) != null).Select(p => new SourceInstance(p.Key, p.Value)));
        public override void Name(object modObject, string name) { var copy = (Spawn)modObject; copy.Name = name ?? Marks[copy]; }
        public override string NameOf(object modObject) => ((Spawn)modObject).Name;
        public IReadOnlyList<int> MapPriorities(string scene) => Loaded.Where(p => At(p.Key) != null).Select(p => p.Value.Priority).ToArray();
        public int Priority(object spawnPoint) => ((Spawn)spawnPoint).Priority;
        public void SetPriority(object spawnPoint, int priority) {
            ((Spawn)spawnPoint).Priority = priority;
            if (RejectPriority) throw new InvalidOperationException("The spawn point priority write failed");
        }
    }
    static PatchEditingSession Session(World world, out Store store, out NativeMapEditor editor) {
        store = new Store(); editor = new NativeMapEditor();
        var session = new PatchEditingSession(world.Engine, editor, store, LoadedMod.PatcherId, Mod); editor.Session = session;
        return session;
    }
    static JObject Modifications(PatchEditingSession session) => (JObject)JObject.Parse(session.ScenePatchFileText)["modifications"];
    static string Target(string path) => "{\"scene\":\"" + Scene + "\",\"path\":\"" + path + "\",\"component\":\"" + SpawnPoints.Component + "\",\"structure\":\"" + SpawnPoints.Structure + "\"}";
    static string ModObject(string key, string source, string extra = "", bool build = true) =>
        "\"" + key + "\":{\"target\":" + Target(ModObjects.Path(source, Mod, key)) + ",\"source\":" + Target(source).TrimEnd('}') + (build ? ",\"build\":\"v1:1:spawn-point-" + ModObjects.NameOf(source) + "\"" : "") + "}"
        + "," + FixedPlacement(AtBryson, Upright) + extra + ",\"dependsOn\":[]}";

    internal static void Run() {
        DuplicateIsActiveOnASpawnPoint();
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
        TheObjectTabShowsTheFieldAndTheNote();
        TheOutlinerAndTheHeadingShowTheTeleportName();
        Console.WriteLine("PASS: spawn point copies");
    }

    static void FailureToRemoveAnUnfinishedModObjectReportsIncompleteCleanup() {
        foreach (var failDuringPreparation in new[] { true, false }) {
            var world = new World { RejectPriority = failDuringPreparation, RejectRemoval = true };
            world.Spawns.ThrowAfterPlacement = !failDuringPreparation;
            var result = world.Engine.Apply(Doc(ModObject(Key, Alarka)), Mod).Outcomes[Key];
            var remaining = world.Copy;
            Assert(remaining != null && !result.Applied && result.Failure == FailureKind.IncompleteCleanup && ReferenceEquals(result.ResolvedTarget, remaining) && result.Remaining.Count > 0,
                "Failed removal leaves tracked mod object after " + (failDuringPreparation ? "preparation" : "application"));
            var session = Session(world, out _, out _);
            Assert(!session.Commits.Recheck(Id(Made)).Applied && session.CleanupUnverified(Id(Made)), "Recheck cannot verify failed removal");
            world.RejectRemoval = false;
            world.Engine.Apply(Doc(), Mod);
            Assert(world.Copy == null && world.At(Made) == null, "Removing entry lets later application remove unfinished mod object");
        }
    }

    static void FailureToRemoveAPlacementReportsIncompleteCleanup() {
        var world = new World { RejectRemoval = true };
        var session = Session(world, out _, out var editor);
        var before = session.ScenePatchFileText;
        var undoCount = editor.UndoGroups.Count;
        world.Spawns.ThrowAfterPlacement = true;
        var result = session.ModObjectEdits.Place(Id(Alarka), new Placement(AtBryson, Upright));
        Assert(!result.Applied && result.Failure == FailureKind.IncompleteCleanup && result.Remaining.Count > 0
            && TargetIdentity.SameObject(result.Target, Id(Made)) && world.At(Made) == world.Copy && world.Copy != null,
            "Placement and removal failure reports incomplete cleanup");
        Assert(session.ScenePatchFileText == before && editor.UndoGroups.Count == undoCount, "Failed placement leaves file and Undo history unchanged");
        Assert(session.CleanupNeedsReload(result.Target) && !session.Commits.Recheck(result.Target).Applied, "Recheck cannot clear guard while mod object still needs removal");
        world.RejectRemoval = false;
        world.Engine.Apply(Doc(), Mod);
        Assert(world.Copy == null && !session.CleanupUnverified(result.Target), "Reapplying file removes unfinished mod object and clears guard");
    }

    static void DuplicateIsActiveOnASpawnPoint() {
        var rows = Map.Observations(out _).Where(r => r.Family == SpawnPoints.Family).ToArray();
        Assert(rows.Length == MapSpawns.Length && rows.Length > 0 && rows.All(r => DuplicateState.Reason(r, new[] { SpawnPoints.Family }) == null), "Duplicate is active on fixture spawn points");
    }

    static void PlacingLeavesTheTeleportNameEmpty() {
        var world = new World(); var session = Session(world, out _, out _);
        var placed = session.ModObjectEdits.Place(Id(Alarka), new Placement(AtBryson, Upright));
        Assert(placed.Applied && TargetIdentity.SameObject(placed.Target, Id(Made)), "Spawn point is duplicated");
        var item = (JObject)Modifications(session)[Key];
        Assert(item != null && item[ModObjects.TeleportNameMember] == null && session.Settings.TeleportNameOf(Id(Made)) == null && world.Copy.Name == ModObjects.NameOf(Made),
            "Copy has no teleport name after placing and uses mark name");
    }

    static void TheTeleportNameIsTheObjectName() {
        var world = new World(); var session = Session(world, out _, out var editor);
        session.ModObjectEdits.Place(Id(Alarka), new Placement(AtBryson, Upright));
        var named = session.Settings.SetTeleportName(Id(Made), "  Bryson Yard ", null);
        var item = (JObject)Modifications(session)[Key];
        Assert(named.Applied && (string)item[ModObjects.TeleportNameMember] == "Bryson Yard" && session.Settings.TeleportNameOf(Id(Made)) == "Bryson Yard"
            && world.Copy.Name == "Bryson Yard" && (string)item["target"]["path"] == Made && Modifications(session).Count == 1,
            "Teleport name sets modification value and object name while keeping target path");
        editor.Undo(); Assert(world.Copy.Name == ModObjects.NameOf(Made) && session.Settings.TeleportNameOf(Id(Made)) == null, "Undo returns mark name");
        editor.Redo(); Assert(world.Copy.Name == "Bryson Yard" && session.Settings.TeleportNameOf(Id(Made)) == "Bryson Yard", "Redo restores teleport name");
        Assert(session.Settings.SetTeleportName(Id(Made), "", null).Applied && world.Copy.Name == ModObjects.NameOf(Made) && Modifications(session)[Key][ModObjects.TeleportNameMember] == null,
            "Empty field clears teleport name");
    }

    static void ASlashIsRefusedWithItsReason() {
        var world = new World(); var session = Session(world, out _, out _);
        session.ModObjectEdits.Place(Id(Alarka), new Placement(AtBryson, Upright));
        session.Settings.SetTeleportName(Id(Made), "Bryson Yard", null);
        var before = session.ScenePatchFileText;
        var refused = session.Settings.SetTeleportName(Id(Made), "Bryson/Yard", null);
        Assert(!refused.Applied && refused.Failure == FailureKind.Refused && session.ScenePatchFileText == before && world.Copy.Name == "Bryson Yard", "Slash is refused and changes nothing");
        Assert(TeleportNameField.Refusal("Bryson/Yard") == ModObjects.TeleportNameSlash && TeleportNameField.Refusal(" Bryson Yard ") == null && TeleportNameField.Refusal("") == null, "Field validates slash");
        var load = new World().Engine.Apply(Doc(ModObject(Key, Alarka, ",\"teleportName\":\"Bryson/Yard\"")), Mod).Outcomes[Key];
        Assert(!load.Applied && load.Error == ModObjects.TeleportNameSlash && load.Cause == FailureCause.InvalidDefinition, "File with slash in teleport name fails that copy");
    }

    static void MovingAndRenamingKeepTheIdentity() {
        var world = new World(); var session = Session(world, out _, out var editor);
        session.ModObjectEdits.Place(Id(Alarka), new Placement(AtBryson, Upright));
        session.Settings.SetTeleportName(Id(Made), "Bryson Yard", null);
        var move = session.Placements.Edit(Id(Made), new Placement(new[] { 4520.0, 12, 5390 }, Upright), null);
        var disable = session.Placements.Edit(Id(Made), null, false);
        var item = (JObject)Modifications(session)[Key];
        Assert(move.Applied && disable.Applied && (string)item[ModObjects.TeleportNameMember] == "Bryson Yard" && world.Copy.Name == "Bryson Yard" && !world.Copy.Active,
            "Moving and disabling keep teleport name");
        var target = item["target"].DeepClone(); var source = item["source"].DeepClone(); var placement = item["placement"].DeepClone();
        var renamed = session.Settings.SetTeleportName(Id(Made), "Whittier Siding", null);
        item = (JObject)Modifications(session)[Key];
        Assert(renamed.Applied && JToken.DeepEquals(target, item["target"]) && JToken.DeepEquals(source, item["source"]) && JToken.DeepEquals(placement, item["placement"]) && (bool)item["active"] == false,
            "Rename leaves target path, source, placement, and activity unchanged");
        editor.Undo();
        Assert(world.Copy.Name == "Bryson Yard" && !world.Copy.Active, "Undo of rename returns earlier name only");
    }

    static void TheTeleportNameHoldsThroughSaveAndReload() {
        var world = new World(); var session = Session(world, out var store, out _);
        session.ModObjectEdits.Place(Id(Alarka), new Placement(AtBryson, Upright));
        session.Settings.SetTeleportName(Id(Made), "Bryson Yard", null);
        session.Saving.Begin(); session.Saving.CompleteNativeSave();
        Assert(store.Patch != null && store.Patch.Contains("\"teleportName\": \"Bryson Yard\""), "Save writes teleport name");
        var next = new World();
        Assert(next.Engine.Apply(store.Patch, Mod).Outcomes[Key].Applied && next.At(Made)?.Name == "Bryson Yard", "Reload builds copy under mark with teleport name");
        var nextEditor = new NativeMapEditor();
        var nextSession = new PatchEditingSession(next.Engine, nextEditor, new Store { Patch = store.Patch }, LoadedMod.PatcherId, Mod); nextEditor.Session = nextSession;
        Assert(nextSession.Settings.TeleportNameOf(Id(Made)) == "Bryson Yard" && nextSession.Placements.Edit(Id(Made), new Placement(new[] { 4500.0, 12, 5400 }, Upright), null).Applied && next.At(Made).Name == "Bryson Yard",
            "Reloaded session reads teleport name and edits copy by mark");
    }

    static void OnlyADuplicatedSpawnPointTakesATeleportName() {
        var world = new World();
        var map = "\"move-alarka\":{\"target\":" + Target(Alarka) + ",\"teleportName\":\"Home\"," + FixedPlacement(new[] { 5210.0, 650, -3100 }, Upright) + ",\"dependsOn\":[]}";
        var outcome = world.Engine.Apply(Doc(map), Mod).Outcomes["move-alarka"];
        Assert(!outcome.Applied && outcome.Error == ModObjects.TeleportNameOnlySpawnPoints, "Map spawn point modification refuses teleport name");
        var refused = Session(world, out _, out _).Settings.SetTeleportName(Id(Alarka), "Home", null);
        Assert(!refused.Applied && refused.Failure == FailureKind.Refused && world.At(Alarka).Name == "Alarka", "Set teleport name refuses map spawn point");
        Assert(ModObjects.TakesTeleportName(SpawnPoints.Structure) && !ModObjects.TakesTeleportName(SceneObjects.Structure), "Only spawn point structure takes teleport name");
    }

    static void TheCopyRanksBelowEveryMapSpawnPointWithItsSourceRadius() {
        var world = new World(); var session = Session(world, out _, out _);
        session.ModObjectEdits.Place(Id(Alarka), new Placement(AtBryson, Upright));
        var copy = world.Copy;
        Assert(copy.Priority == -6 && world.Loaded.All(p => p.Value.Priority > copy.Priority) && copy.Radius == 7.5, "Copy ranks below map spawn points and keeps source radius");
        Assert(SpawnPointCopies.Priority(new[] { 3, 1 }, 9) == 0 && SpawnPointCopies.Priority(new int[0], 4) == 3 && SpawnPointCopies.Priority(new[] { Int32.MinValue }, 0) == Int32.MinValue, "Priority rule: one below lowest");
        var again = session.ModObjectEdits.Place(Id(Made), new Placement(new[] { 4600.0, 12, 5400 }, Upright));
        var second = (JObject)Modifications(session).Properties().Single(p => p.Name != Key).Value;
        Assert(again.Applied && (string)second["source"]["path"] == Alarka && second[ModObjects.TeleportNameMember] == null && world.Marks.Keys.All(c => c.Priority == -6),
            "Copy of a copy names map spawn point as source and ranks below map");
        var early = new World().Engine.BeforeNewGameStart(Doc(ModObject(Key, Alarka)), Mod);
        Assert(!early.Outcomes.ContainsKey(Key) && early.EarlyRouteUnavailable == null, "No copy is built before new game starts");
    }

    static void AMissingOriginalFallsBackToTheFirstMapSpawnPoint() {
        foreach (var build in new[] { true, false }) {
            var world = new World(new[] { Alarka });
            Assert(world.Identical(Id(Alarka), "v1:1:spawn-point-Alarka").Count == 0, "No loaded spawn point has build of Alarka");
            ScenePatchFileResult result = null;
            var log = RecordingLog.Capture(false, () => result = world.Engine.Apply(Doc(ModObject(Key, Alarka, ",\"teleportName\":\"Bryson Yard\"", build)), Mod));
            Assert(MapSpawns.First(p => p != Alarka) == AlarkaJct, "Alarka Jct is first loaded spawn point in fixed order");
            Assert(result.Outcomes[Key].Applied && ReferenceEquals(world.BuiltFrom.Single(), world.At(AlarkaJct)), "Copy is built from Alarka Jct");
            Assert(world.At(Made).Name == "Bryson Yard" && world.At(Made).Priority == -6 && world.At(Made).Radius == 3, "Copy takes teleport name, lower priority, and fallback radius");
            var warning = log.At(LogLevel.Warning).Single();
            Assert(warning.Contains(Key) && warning.Contains(Mod) && warning.Contains(AlarkaJct) && warning.Contains(Alarka), "Player log names fallback");
        }
    }

    static void NoCopyIsTheFallbackSourceOfAnother() {
        var world = new World(new[] { Alarka }) { ListsCopies = true };
        var result = world.Engine.Apply(Doc(ModObject("mod-object-a", AlarkaJct, ",\"teleportName\":\"Aaa\""), ModObject("mod-object-b", Alarka)), Mod);
        Assert(result.Outcomes["mod-object-a"].Applied && result.Outcomes["mod-object-b"].Applied
            && world.BuiltFrom.Count == 2 && world.BuiltFrom.All(s => world.Loaded.Any(p => ReferenceEquals(p.Value, s))) && ReferenceEquals(world.BuiltFrom[1], world.At(AlarkaJct)),
            "Second copy is built from map spawn point Alarka Jct, not first copy");
    }

    static SceneObservation CopyRow(string name, int priority = -6) =>
        new SceneObservation(new object(), Id(Made), SpawnPoints.Family, true, AtBryson, Upright, new[] { SpawnPoints.NameBinding(name), SpawnPoints.PriorityBinding(priority) },
            new string[0], new string[0], SpawnPoints.Operations);

    static void TheObjectTabShowsTheFieldAndTheNote() {
        var placed = CopyRow(ModObjects.NameOf(Made));
        Assert(TeleportNameField.Shows(placed) && TeleportNameField.Value(placed) == "" && TeleportNameField.Note(placed) == TeleportNameField.EmptyNote, "After placing, field is empty and note shows");
        var named = CopyRow("Bryson Yard");
        Assert(TeleportNameField.Value(named) == "Bryson Yard" && TeleportNameField.Note(named) == null, "With teleport name, field holds it and note is gone");
        var map = Map.Observations(out _).First(r => r.Family == SpawnPoints.Family);
        Assert(!TeleportNameField.Shows(map) && TeleportNameField.Note(map) == null && SpawnPoints.TeleportName(map) == null, "Map spawn point has no teleport name field");
        Assert(TeleportNameField.Tip.IndexOf("quick search", StringComparison.OrdinalIgnoreCase) < 0, "Tooltip promises no quick search");
    }

    static void TheOutlinerAndTheHeadingShowTheTeleportName() {
        var map = new BaseMapFixture();
        var entries = map.Observations(out var facts);
        var source = map.Objects.Single(o => o.Listed && o.Path == Alarka);
        string Label(SceneObservation entry, IReadOnlyList<SceneObservation> all) {
            var tree = OutlinerGrouping.Build(all, all, "", false, null);
            IEnumerable<OutlineNode> Nodes(IEnumerable<OutlineNode> nodes) => nodes.SelectMany(node => new[] { node }.Concat(Nodes(node.Children)));
            return Nodes(tree.Tops).Single(node => node.Row == entry).Label;
        }
        OutlinerGrouping.InvalidatePlaces();
        OutlinerGrouping.Scene = map.Scene(facts);
        try {
            var unnamed = CopyRow(ModObjects.NameOf(Made)); facts[unnamed] = source;
            var all = entries.Concat(new[] { unnamed }).ToArray();
            Assert(Label(unnamed, all) != ModObjects.NameOf(Made) && !Label(unnamed, all).Contains("[mod object"), "Unnamed copy has generated name");
            var named = CopyRow("Bryson Yard"); facts[named] = source;
            all = entries.Concat(new[] { named }).ToArray();
            Assert(Label(named, all) == "Bryson Yard", "Outliner shows teleport name");
            var inventory = new SceneInventory(new FakeInspectionScene(all)); inventory.Refresh();
            Assert(OutlinerNames.InspectorName(named, inventory, null) == "Bryson Yard", "Inspector heading shows teleport name");
            Assert(Label(entries.Single(e => e.Identity.Path == Alarka), all) == "Alarka", "Map spawn point keeps its own name");
        } finally { OutlinerGrouping.InvalidatePlaces(); OutlinerGrouping.Scene = null; }
    }
}
