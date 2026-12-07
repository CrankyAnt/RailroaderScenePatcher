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

// Mod objects: a modification with a source makes a new object from a supported scene object. The scene patch file
// holds the source, the mod object's own target and its placement under a key that is the mod object's identity in its
// mod; each load builds the object again from its source. The station building is the Alarka Jct Station of the base
// map fixture.
static class ModObjectTests {
    internal const string SceneName = "BushnellWhittier-MapManager", Station = "World/Large Scenery/Alarka Jct/Alarka Jct Station", Component = SceneObjects.ComponentType;
    const string Key = "mod-object-alarka-jct-station";
    internal static readonly string Made = ModObjects.Path(Station, "author/pack", Key);
    static readonly double[] Upright = { 0, 0, 0, 1 }, AtBryson = { 4493, 12, 5415 };
    static string Target(string path, string structure = SceneObjects.Structure) =>
        "{\"scene\":\"" + SceneName + "\",\"path\":\"" + path + "\",\"component\":\"" + Component + "\"" + (structure == null ? "" : ",\"structure\":\"" + structure + "\"") + "}";
    static string ModObject(string key, string source, string made, double[] position, string extra = "") =>
        "\"" + key + "\":{\"target\":" + Target(made) + ",\"source\":" + Target(source) + (position == null ? "" : ",\"placement\":" + FixedPlacement(position, "[0,0,0,1]")) + extra + ",\"dependsOn\":[]}";
    // A part of the station building: its platform, listed as the station's Mask.
    internal const string Part = Station + "/Mask";
    internal static TargetIdentity PartId(string path) => new TargetIdentity(SceneName, path, Component, ChildObjects.Structure);
    internal static TargetIdentity Id(string path) => new TargetIdentity(SceneName, path, Component, SceneObjects.Structure);

    // What builds mod objects in the controlled group world: a new group with the source's parts, placed where asked.
    internal sealed class Builder : IModObjectScene {
        readonly FakeGroupWorld world;
        public int Builds, Removes;
        public Builder(FakeGroupWorld world) { this.world = world; }
        public object Build(TargetIdentity identity, object source, Placement placement, string markerId) {
            if (world.Objects.TryGetValue(identity.Path, out var standing) && standing.Count != 0) throw new InvalidOperationException(ModObjects.Taken);
            // A part's copy is a group of its own beside the part's group, with no parts and no culler of the group.
            var part = source as FakePart;
            var from = part?.Group ?? (FakeGroup)source;
            var made = new FakeGroup { Position = new[] { placement.Position[0] - world.Origin, placement.Position[1], placement.Position[2] }, Rotation = (double[])placement.Rotation.Clone(), Parent = from.Parent };
            if (part != null) { made.Parts.Clear(); made.Cullers.Clear(); made.RootCulling = null; }
            // The copy holds the source's parts. It stands fully built: a part a switch of the game sets is on, and no
            // switch sets the copy's parts.
            else {
                made.RailBridge = from.RailBridge;
                made.Parts.Clear();
                foreach (var p in from.Parts) made.Add(new FakePart { Id = p.Id, Offset = (double[])p.Offset.Clone(), Rotation = (double[])p.Rotation.Clone(), Culled = p.Culled, Active = p.Active || p.Constructed });
            }
            world.Objects[identity.Path] = new List<object> { made };
            Builds++;
            return made;
        }
        public void Remove(object modObject) { foreach (var pair in world.Objects.Where(p => p.Value.Contains(modObject)).ToArray()) world.Objects.Remove(pair.Key); Removes++; }
    }
    // One loaded world: the station building of the base-game map, the scene object capability and what builds mod objects.
    internal sealed class Loaded {
        public readonly FakeGroupWorld World = new FakeGroupWorld();
        public readonly FakeGroup Building = new FakeGroup { Position = new[] { 733.0, 9, 1473 } };
        public readonly Builder Builder;
        public readonly PatchEngine Engine;
        public Loaded() {
            World.Objects[Station] = new List<object> { Building };
            World.PartsAt[Part] = new List<object> { Building.Parts[0] };
            var holds = new PartHolds();
            var scene = new SceneCapabilities(() => World.MapIds, null) { ModObjectWorld = Builder = new Builder(World) };
            scene.Add(new SceneObjects(World, holds: holds)); scene.Add(new ChildObjects(World, holds));
            Engine = new PatchEngine(scene);
        }
        public FakeGroup At(string path) => World.Objects.TryGetValue(path, out var found) && found.Count == 1 ? found[0] as FakeGroup : null;
        public FakeGroup ModObject => World.Objects.TryGetValue(Made, out var found) && found.Count == 1 ? (FakeGroup)found[0] : null;
        public double[] At(FakeGroup group) => World.Observe(group).Root.Placement.Position.ToArray();
    }

    internal static void Run() {
        PathsOfModObjects();
        EachLoadBuildsTheModObjectFromItsSource();
        AModObjectWithoutItsSourceFailsAlone();
        AModObjectNeedsItsPlacementAndItsOwnTarget();
        AModObjectLeavesWithItsModification();
        ARemovedModObjectsOwnedStateIsRetriedOnLoad();
        EachModBuildsItsOwnModObjectUnderTheSameKey();
        PlacingAddsTheModificationAndTheObject();
        EditsOfTheFamilyApplyToAModObject();
        AModObjectCanBeDuplicatedAgain();
        APartIsDuplicatedAsAStandaloneModObject();
        ChangesShowAnIndependentMoveOfAnAddedPart();
        ALocationSignCopyRebuildsItsGroundMaskWhereItStands();
        ABridgeCopyStandsFullyBuilt();
        TheElaBridgeIsDuplicated();
        ARoadBridgeIsDuplicated();
        RemoveTakesTheModObjectAndItsLaterEdits();
        AModObjectIsListedWhereItStands();
        StationNameFollowsItsPlace();
        PlacedModObjectsKeepTheirNumbers();
        CanonicalSaveOrdersAModObject();
        Console.WriteLine("PASS: mod objects");
    }

    static void PathsOfModObjects() {
        Assert(Made == Station + " [mod object author:pack " + Key + "]", "Path names source, mod and key");
        Assert(ModObjects.IsPath(Made) && !ModObjects.IsPath(Station) && !ModObjects.IsPath(Made + "/Mask"), "Only root mod object path is marked");
        Assert(ModObjects.RootOf(Made + "/Sign/Text") == Made && ModObjects.RootOf(Station + "/Mask") == null && ModObjects.Within(Made), "Descendants resolve to root mod object");
        Assert(ModObjects.Plain(Made + "/Mask") == Station + "/Mask", "Plain strips mod object mark");
        Assert(ModObjects.Path(Made, "author/pack", "second") == Station + " [mod object author:pack second]", "Mod object path never carries two marks");
    }

    static void EachLoadBuildsTheModObjectFromItsSource() {
        var doc = Doc(ModObject(Key, Station, Made, AtBryson));
        for (var load = 1; load <= 2; load++) {
            var world = new Loaded(); var before = world.At(world.Building);
            var result = world.Engine.Apply(doc, "author/pack");
            Assert(result.Error == null && result.Outcomes[Key].Applied && world.Builder.Builds == 1 && world.ModObject != null && Near(world.At(world.ModObject), AtBryson), "Load builds mod object at placement");
            Assert(Near(world.At(world.Building), before) && world.Building.Active && TargetIdentity.SameObject(result.Outcomes[Key].Target, Id(Made)), "Source stays; outcome names mod object");
            Assert(world.Engine.Apply(doc, "author/pack").Outcomes[Key].Applied && world.Builder.Builds == 1 && world.World.Objects[Made].Count == 1, "Re-apply builds no duplicate");
        }
    }

    static void AModObjectWithoutItsSourceFailsAlone() {
        var world = new Loaded();
        const string gone = "World/Large Scenery/Alarka Jct/Old Station";
        var result = world.Engine.Apply(Doc(ModObject("mod-object-old", gone, ModObjects.Path(gone, "author/pack", "mod-object-old"), AtBryson), ModObject(Key, Station, Made, AtBryson)), "author/pack");
        var failed = result.Outcomes["mod-object-old"];
        Assert(!failed.Applied && failed.Error == ModObjects.SourceMissing && failed.Cause == FailureCause.InvalidDefinition && failed.Failure == FailureKind.Refused, "Missing source refuses mod object");
        Assert(result.Outcomes[Key].Applied && world.Builder.Builds == 1, "Other mod object applies");
        var failing = new Loaded(); failing.World.ThrowAfterPlacement = true;
        var outcome = failing.Engine.Apply(Doc(ModObject(Key, Station, Made, AtBryson, ",\"active\":false")), "author/pack").Outcomes[Key];
        Assert(!outcome.Applied && failing.ModObject == null && failing.Builder.Removes == 1, "Failed state apply removes mod object");
    }

    static void AModObjectNeedsItsPlacementAndItsOwnTarget() {
        foreach (var (item, reason, step) in new[] {
            (ModObject(Key, Station, Made, null, ",\"active\":true"), ModObjects.NeedsPlacement, "missing placement"),
            (ModObject(Key, Station, Station + " copy", AtBryson), ModObjects.TargetShape, "missing mark"),
            ("\"" + Key + "\":{\"target\":" + Target(Made, null) + ",\"source\":" + Target(Station) + ",\"placement\":" + FixedPlacement(new[] { 1.0, 2, 3 }, "[0,0,0,1]") + ",\"dependsOn\":[]}",
                ModObjects.TargetShape, "different structure"),
        }) {
            var world = new Loaded();
            var outcome = world.Engine.Apply(Doc(item), "author/pack").Outcomes[Key];
            Assert(!outcome.Applied && outcome.Error == reason && outcome.Failure == FailureKind.Refused && world.Builder.Builds == 0, step + ": " + outcome.Error);
        }
        var file = ScenePatchFile.Load(Doc(ModObject(Key, Station, Made, null, ",\"active\":true")));
        Assert(file.CanWrite && file.Diagnostics.Count == 1, "Reading the file reports the invalid mod object");
    }

    static void AModObjectLeavesWithItsModification() {
        var world = new Loaded();
        world.Engine.Apply(Doc(ModObject(Key, Station, Made, AtBryson)), "author/pack");
        Assert(world.ModObject != null, "The mod object stands");
        world.Engine.Reenter();
        var result = world.Engine.Apply(Doc(), "author/pack");
        Assert(result.Error == null && world.ModObject == null && world.Builder.Removes == 1, "The mod object left with its modification");
        Assert(world.World.Objects[Station].Single() == world.Building, "The source stays");
    }

    // #38/#160: mod object identity is scoped to the supplying mod; another mod's mark or mismatched key is refused.
    static void EachModBuildsItsOwnModObjectUnderTheSameKey() {
        const string first = "author/pack", second = "other/rail-extras";
        string Mark(string mod) => ModObjects.Path(Station, mod, Key);
        var world = new Loaded();
        var mine = world.Engine.Apply(Doc(ModObject(Key, Station, Mark(first), AtBryson)), first).Outcomes[Key];
        var theirs = world.Engine.Apply(Doc(ModObject(Key, Station, Mark(second), new[] { 4500.0, 12, 5420 })), second).Outcomes[Key];
        Assert(mine.Applied && theirs.Applied && world.Builder.Builds == 2, "Both mods build their mod object under the same key");
        Assert(Mark(second) == Station + " [mod object other:rail-extras " + Key + "]" && world.World.Objects[Mark(first)].Count == 1 && world.World.Objects[Mark(second)].Count == 1
            && !ReferenceEquals(world.World.Objects[Mark(first)][0], world.World.Objects[Mark(second)][0]), "Each mod object stands under its own mod's mark");
        Assert(ModObjects.MadeBy(Mark(first), first) && !ModObjects.MadeBy(Mark(first), second) && ModObjects.MadeBy(Mark(second), second) && !ModObjects.MadeBy(Mark(second), first), "Each mod object is its own mod's");
        world.Engine.Reenter();
        var left = world.Engine.Apply(Doc(), second);
        Assert(left.Error == null && world.Builder.Removes == 1 && world.World.Objects.ContainsKey(Mark(first)) && !world.World.Objects.ContainsKey(Mark(second)), "The second mod's mod object leaves with its file; the first mod's stays");

        foreach (var (prebuild, mod, key, mark, step) in new[] {
            (false, second, Key, Mark(first), "other mod mark"),
            (false, first, Key, ModObjects.Path(Station, first, Key + "-2"), "other key mark"),
            (true, second, Key, Mark(first), "other mod mark while standing"),
            (true, first, Key + "-2", Mark(first), "other key mark while standing"),
        }) {
            var test = new Loaded();
            if (prebuild) Assert(test.Engine.Apply(Doc(ModObject(Key, Station, Mark(first), AtBryson)), first).Outcomes[Key].Applied && test.ModObject != null, "Standing mod object built");
            var items = prebuild && mod == first
                ? new[] { ModObject(Key, Station, Mark(first), AtBryson), ModObject(key, Station, mark, new[] { 4500.0, 12, 5420 }) }
                : new[] { ModObject(key, Station, mark, new[] { 4500.0, 12, 5420 }, ",\"active\":false") };
            var refused = test.Engine.Apply(Doc(items), mod).Outcomes[key];
            Assert(!refused.Applied && refused.Error == ModObjects.TargetShape && refused.Cause == FailureCause.InvalidDefinition && refused.Failure == FailureKind.Refused
                && test.Builder.Builds == (prebuild ? 1 : 0), step + ": " + refused.Error);
            if (prebuild) Assert(Near(test.At(test.ModObject), AtBryson) && test.ModObject.Active, "Standing mod object stays unchanged");
        }
    }

    internal static PatchEditingSession Session(Loaded world, out Store store, out NativeMapEditor editor) {
        store = new Store(); editor = new NativeMapEditor();
        var session = new PatchEditingSession(world.Engine, editor, store, LoadedMod.PatcherId, "author/pack"); editor.Session = session;
        return session;
    }
    static JObject Modifications(PatchEditingSession session) => (JObject)JObject.Parse(session.ScenePatchFileText)["modifications"];

    static void PlacingAddsTheModificationAndTheObject() {
        var world = new Loaded(); var session = Session(world, out var store, out var editor);
        var changes = 0; session.ModObjectsChanged = () => changes++;
        Assert(Modifications(session).Count == 0 && world.World.Objects.Count == 1 && !session.Saving.IsDirty(false), "Nothing exists before placing");
        var placed = session.ModObjectEdits.Place(Id(Station), new Placement(AtBryson, Upright));
        Assert(placed.Applied && TargetIdentity.SameObject(placed.Target, Id(Made)) && ReferenceEquals(placed.ResolvedTarget, world.ModObject), "Placing creates mod object");
        var item = (JObject)Modifications(session)[Key];
        Assert(Modifications(session).Count == 1 && item != null && (string)item["source"]["path"] == Station && (string)item["target"]["path"] == Made
            && (string)item["placement"]["mode"] == "fixed" && Near(item["placement"]["position"].Select(v => (double)v).ToArray(), AtBryson), "Modification holds source, target and placement");
        Assert(Near(world.At(world.ModObject), AtBryson) && session.ModObjectEdits.IsModObject(Id(Made)) && !session.ModObjectEdits.IsModObject(Id(Station)) && session.IsChanged(Id(Made)) && changes == 1, "Object stands at placement and is marked changed");
        editor.Undo(); Assert(Modifications(session).Count == 0 && world.ModObject == null && changes == 2 && session.IncompleteOperation == null, "Undo removes both");
        editor.Redo(); Assert(Modifications(session).Count == 1 && world.ModObject != null && Near(world.At(world.ModObject), AtBryson) && session.IncompleteOperation == null, "Redo restores both");
        session.Saving.Begin(); session.Saving.CompleteNativeSave();
        Assert(store.Patch != null && !session.Saving.IsDirty(false), "Save writes file");
        var next = new Loaded();
        Assert(next.Engine.Apply(store.Patch, "author/pack").Outcomes[Key].Applied && Near(next.At(next.ModObject), AtBryson), "Reload builds mod object at placement");
        var nextEditor = new NativeMapEditor(); var nextSession = new PatchEditingSession(next.Engine, nextEditor, new Store { Patch = store.Patch }, LoadedMod.PatcherId, "author/pack"); nextEditor.Session = nextSession;
        var there = new[] { 4520.0, 12, 5390 };
        var moved = nextSession.Placements.Edit(Id(Made), new Placement(there, Upright), null);
        var movedItem = (JObject)Modifications(nextSession)[Key];
        Assert(moved.Applied && Near(next.At(next.ModObject), there) && (string)movedItem["target"]["path"] == Made && (string)movedItem["source"]["path"] == Station, "Loaded session moves mod object");
        nextEditor.Undo(); Assert(Near(next.At(next.ModObject), AtBryson), "Undo returns to saved placement");
        Assert(nextSession.Placements.Edit(Id(Made), new Placement(there, Upright), null).Applied && Near(next.At(next.ModObject), there), "Move applies again");
        var refusing = new Loaded(); var refused = Session(refusing, out _, out _);
        refusing.World.ThrowAfterPlacement = true;
        var outcome = refused.ModObjectEdits.Place(Id(Station), new Placement(AtBryson, Upright));
        Assert(!outcome.Applied && Modifications(refused).Count == 0 && refusing.ModObject == null && !refused.Saving.IsDirty(false), "Refused placing click changes nothing");
    }

    static void EditsOfTheFamilyApplyToAModObject() {
        var world = new Loaded(); var session = Session(world, out _, out var editor);
        session.ModObjectEdits.Place(Id(Station), new Placement(AtBryson, Upright));
        var moved = new[] { 4500.0, 12, 5400 };
        Assert(session.Placements.Edit(Id(Made), new Placement(moved, Upright), null).Applied && Near(world.At(world.ModObject), moved), "Mod object moves");
        var disable = session.Placements.Edit(Id(Made), null, false);
        var item = (JObject)Modifications(session)[Key];
        Assert(disable.Applied && !world.ModObject.Active && Modifications(session).Count == 1 && (string)item["source"]["path"] == Station
            && (bool)item["active"] == false && Near(item["placement"]["position"].Select(v => (double)v).ToArray(), moved), "Edits stay in mod object modification");
        var back = session.Placements.Edit(Id(Made), new Placement(AtBryson, Upright), true);
        item = (JObject)Modifications(session)[Key];
        Assert(back.Applied && item["placement"] != null && item["source"] != null && item["active"] == null && world.ModObject.Active, "Mod object keeps placement and source");
        editor.Undo(); Assert(!world.ModObject.Active && Near(world.At(world.ModObject), moved), "Undo returns last edit");
        Assert(world.Building.Active && Near(world.At(world.Building), new[] { 1733.0, 9, 1473 }), "Source is unchanged");
    }

    static void AModObjectCanBeDuplicatedAgain() {
        var world = new Loaded(); var session = Session(world, out _, out _);
        session.ModObjectEdits.Place(Id(Station), new Placement(AtBryson, Upright));
        var second = session.ModObjectEdits.Place(Id(Made), new Placement(new[] { 2084.0, 12, -288 }, Upright));
        var item = (JObject)Modifications(session)[Key + "-2"];
        Assert(second.Applied && item != null && (string)item["source"]["path"] == Station && (string)item["target"]["path"] == ModObjects.Path(Station, "author/pack", Key + "-2")
            && ((JArray)item["dependsOn"]).Count == 0 && world.World.Objects.Count == 3 && world.Builder.Builds == 2, "Second mod object uses original source and own key");
    }

    static void APartIsDuplicatedAsAStandaloneModObject() {
        const string place = "World/Large Scenery/Alarka Jct/";
        var standalone = place + "Mask [mod object author:pack mod-object-mask]";
        var world = new Loaded(); var session = Session(world, out var store, out _);
        var parts = world.Building.Parts.Count;
        var placed = session.ModObjectEdits.Place(PartId(Part), new Placement(AtBryson, Upright), null, Station);
        Assert(placed.Applied && placed.Target?.Path == standalone && placed.Target.Structure == SceneObjects.Structure, "Part copy stands beside group as scene object");
        var item = (JObject)Modifications(session)["mod-object-mask"];
        Assert(item != null && (string)item["source"]["path"] == Part && (string)item["source"]["structure"] == ChildObjects.Structure && (string)item["target"]["structure"] == SceneObjects.Structure, "Modification made from part");
        var made = world.At(standalone);
        Assert(made != null && ReferenceEquals(placed.ResolvedTarget, made) && made.Parts.Count == 0 && Near(world.At(made), AtBryson), "Copy stands alone at point");
        Assert(world.Building.Parts.Count == parts && world.Building.Parts.All(p => p.Group == world.Building) && Near(world.At(world.Building), new[] { 1733.0, 9, 1473 }), "Group keeps parts and place");
        Assert(session.Placements.Edit(placed.Target, new Placement(new[] { 4500.0, 12, 5400 }, Upright), null).Applied && Near(world.At(made), new[] { 4500.0, 12, 5400 }), "Copy moves as scene object");
        var again = session.ModObjectEdits.Place(placed.Target, new Placement(new[] { 2084.0, 12, -288 }, Upright));
        Assert(again.Applied && again.Target.Path == place + "Mask [mod object author:pack mod-object-mask-2]" && (string)Modifications(session)["mod-object-mask-2"]["source"]["path"] == Part, "Re-copied part keeps part source");
        var station = session.ModObjectEdits.Place(Id(Station), new Placement(new[] { 3000.0, 12, 100 }, Upright));
        world.World.PartsAt[station.Target.Path + "/Mask"] = new List<object> { world.At(station.Target.Path).Parts[0] };
        var inner = session.ModObjectEdits.Place(PartId(station.Target.Path + "/Mask"), new Placement(new[] { 3100.0, 12, 100 }, Upright), null, station.Target.Path);
        Assert(inner.Applied && inner.Target.Path == place + "Mask [mod object author:pack mod-object-mask-4]" && (string)Modifications(session)["mod-object-mask-4"]["source"]["path"] == Part
            && ((JArray)Modifications(session)["mod-object-mask-4"]["dependsOn"]).Count == 0, "Part of mod object copied from map part");
        session.Saving.Begin(); session.Saving.CompleteNativeSave();
        var next = new Loaded();
        Assert(next.Engine.Apply(store.Patch, "author/pack").Outcomes.Values.All(o => o.Applied) && next.At(standalone) != null
            && Near(next.At(next.At(standalone)), new[] { 4500.0, 12, 5400 }) && next.Building.Parts.Count == parts, "Reload builds part copy beside group");
    }

    static void ChangesShowAnIndependentMoveOfAnAddedPart() {
        var world = new Loaded();
        var session = Session(world, out _, out _);
        var copy = session.ModObjectEdits.Place(Id(Station), new Placement(AtBryson, Upright));
        Assert(copy.Applied && session.Readout.Lines(copy.Target).Count == 0, "A fresh copy has no placement change");
        var part = PartId(copy.Target.Path + "/Mask");
        var mask = world.At(copy.Target.Path).Parts[0];
        world.World.PartsAt[part.Path] = new List<object> { mask };
        Assert(session.Readout.Lines(part).Count == 0, "A fresh part has no placement change");

        var start = world.World.ObservePart(mask).Part.Placement.Position;
        var moved = session.Placements.Edit(part, new Placement(new[] { start[0] + 10, start[1], start[2] }, Upright), null);
        Assert(moved.Applied, "Moving the copied part succeeds: " + moved.Error);
        var changes = session.Readout.Lines(part);
        Assert(changes.Count == 1 && changes[0].Contains("4493") && changes[0].Contains("4503"), "Changes describes the move from the copied part's own position");
    }

    sealed class BoardBuilder : IModObjectScene {
        readonly FakeBoardWorld world;
        public BoardBuilder(FakeBoardWorld world) { this.world = world; }
        public object Build(TargetIdentity identity, object source, Placement placement, string markerId) {
            if (world.Resolve(identity).Count != 0) throw new InvalidOperationException(ModObjects.Taken);
            var from = (FakeBoard)source;
            return world.Add(new FakeBoard { Scene = identity.Scene, Path = identity.Path, Position = (double[])placement.Position.Clone(), Rotation = (double[])placement.Rotation.Clone(), Masks = from.Masks, Flattens = from.Flattens, Parent = from.Parent });
        }
        public void Remove(object modObject) { var board = (FakeBoard)modObject; world.SetActive(board, false); world.Boards.Remove(board); }
    }
    static void ALocationSignCopyRebuildsItsGroundMaskWhereItStands() {
        const string sign = "World/Signs/Loc: Alarka";
        var at = new[] { 26310.0, 640, 393.8 };
        (FakeBoardWorld, FakeBoard, LocationSigns, PatchEngine) World() {
            var boards = new FakeBoardWorld();
            var board = boards.Add(new FakeBoard { Path = sign });
            boards.BuildTiles();
            var signs = new LocationSigns(boards);
            var scene = new SceneCapabilities(() => boards.MapIds, null) { ModObjectWorld = new BoardBuilder(boards) };
            scene.Add(signs);
            return (boards, board, signs, new PatchEngine(scene));
        }
        var (world, source, capability, engine) = World();
        var sourceKeys = source.Keys.ToArray();
        var editor = new NativeMapEditor(); var store = new Store();
        var session = new PatchEditingSession(engine, editor, store, LoadedMod.PatcherId, "author/pack"); editor.Session = session;
        var placed = session.ModObjectEdits.Place(new TargetIdentity(SceneName, sign, LocationSigns.CullerType, LocationSigns.Structure), new Placement(at, Upright));
        Assert(placed.Applied && placed.Target.Path == sign + " [mod object author:pack mod-object-loc--alarka]" && placed.Target.Structure == LocationSigns.Structure, "Location sign duplicated");
        var copy = (FakeBoard)placed.ResolvedTarget;
        Assert(copy != null && copy != source && Near(copy.Position, at) && Near(copy.Sphere, at)
            && copy.Keys.Count == 1 && copy.Keys.All(k => Near(world.MaskStore[k], at)) && world.Rebuilds == 1, "Copy stands with culling sphere and ground mask at new place");
        Assert(source.Keys.SequenceEqual(sourceKeys) && Near(world.MaskStore[sourceKeys[0]], source.Position), "Source keeps its ground mask");
        var output = capability.Output(copy);
        Assert(output.Error == null && output.Outstanding.Count != 0 && !world.PendingTiles.Contains("51,0") && world.PendingTiles.Contains("52,0"), "Terrain output outstanding at new place");
        world.BuildTiles(); capability.Poll();
        Assert(capability.Output(copy).Settled, "Rebuilt terrain settles copy output");
        session.Saving.Begin(); session.Saving.CompleteNativeSave();
        var (next, nextSource, _, nextEngine) = World();
        var result = nextEngine.Apply(store.Patch, "author/pack");
        var rebuilt = next.Boards.SingleOrDefault(b => b.Path == placed.Target.Path);
        Assert(result.Outcomes.Values.All(o => o.Applied) && rebuilt != null && rebuilt.Keys.All(k => Near(next.MaskStore[k], at)) && nextSource.Keys.Count == 1, "Reload rebuilds copy and mask");
    }

    static void ABridgeCopyStandsFullyBuilt() {
        const string bridge = "World/Large Scenery/Bryson/Bridge 1";
        var world = new Loaded();
        var source = new FakeGroup { Position = new[] { 900.0, 4, 300 }, RailBridge = true };
        foreach (var part in source.Parts) part.Constructed = true;
        source.Parts[2].Switch = GameSwitch.Progression;
        source.Add(new FakePart { Id = "Deck#4", Offset = new[] { 0.0, 1, 0 }, Constructed = true, Switch = GameSwitch.MapFeature });
        world.World.Objects[bridge] = new List<object> { source };
        world.World.SegmentsOf[source] = new[] { "segment-a", "segment-b" };
        world.World.Controller(source.Parts[1], false); world.World.Controller(source.Parts[3], false);
        var session = Session(world, out _, out _);
        var placed = session.ModObjectEdits.Place(Id(bridge), new Placement(AtBryson, Upright));
        Assert(placed.Applied && placed.Target.Path == bridge + " [mod object author:pack mod-object-bridge-1]", "Rail bridge duplicated");
        var copy = world.At(placed.Target.Path);
        Assert(copy != null && copy.Parts.Count == source.Parts.Count && copy.Parts.All(p => p.Active && !p.Constructed) && world.World.ConstructionSegments(copy) == null,
            "Copy stands built with all parts active and no construction segments");
        foreach (var part in new[] { source.Parts[0], source.Parts[2] }) world.World.Controller(part, false);
        world.World.Controller(source.Parts[3], true);
        Assert(!source.Parts[0].Active && !source.Parts[2].Active && source.Parts[3].Active && copy.Parts.All(p => p.Active), "Controller switches only source");
        var disabled = session.Placements.Edit(placed.Target, null, false);
        Assert(disabled.Applied && !copy.Active && source.Active && Near(world.At(copy), AtBryson) && Near(world.At(source), new[] { 1900.0, 4, 300 }), "Copy activity is independent");
        Assert(ConstructionSegmentRule.ShownWhenComplete("NoOverlap", 0x40) && ConstructionSegmentRule.ShownWhenComplete("Equal", 0)
            && !ConstructionSegmentRule.ShownWhenComplete("Equal", 0x40) && !ConstructionSegmentRule.ShownWhenComplete("Other", 0), "Complete-track condition matches rule");
    }

    sealed class BridgeBuilder : IModObjectScene {
        readonly FakeBridgeWorld world;
        public BridgeBuilder(FakeBridgeWorld world) { this.world = world; }
        public object Build(TargetIdentity identity, object source, Placement placement, string markerId) {
            if (world.Objects.ContainsKey(identity.Path)) throw new InvalidOperationException(ModObjects.Taken);
            var from = (FakeBridge)source;
            var made = new FakeBridge { Position = new[] { placement.Position[0] - world.Origin, placement.Position[1], placement.Position[2] }, Rotation = (double[])placement.Rotation.Clone(),
                Colliders = from.Colliders.Select(c => new FakeCollider { Id = c.Id, Offset = (double[])c.Offset.Clone(), Shape = c.Shape }).ToList() };
            world.Objects[identity.Path] = new List<object> { made };
            return made;
        }
        public void Remove(object modObject) { foreach (var pair in world.Objects.Where(p => p.Value.Contains(modObject)).ToArray()) world.Objects.Remove(pair.Key); }
    }
    static void TheElaBridgeIsDuplicated() {
        const string ela = "World/Large Scenery/Ela/Ela Bridge";
        var bridges = new FakeBridgeWorld(); var source = new FakeBridge();
        bridges.Objects[ela] = new List<object> { source };
        var scene = new SceneCapabilities(() => bridges.MapIds, null) { ModObjectWorld = new BridgeBuilder(bridges) };
        scene.Add(new BridgeScene(bridges, Capability.Unchecked));
        var editor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), editor, new Store(), LoadedMod.PatcherId, "author/pack"); editor.Session = session;
        var identity = new TargetIdentity(SceneName, ela, "Helpers.Culling.RendererCuller", BridgeScene.Structure);
        var placed = session.ModObjectEdits.Place(identity, new Placement(AtBryson, Upright));
        Assert(placed.Applied && placed.Target.Path == ela + " [mod object author:pack mod-object-ela-bridge]" && placed.Target.Structure == BridgeScene.Structure, "Ela bridge duplicated");
        var copy = (FakeBridge)placed.ResolvedTarget;
        Assert(copy != source && copy.Active && copy.Colliders.Count == source.Colliders.Count && Near(new[] { copy.Position[0] + bridges.Origin, copy.Position[1], copy.Position[2] }, AtBryson), "Copy holds source colliders at placement");
        Assert(session.Placements.Edit(placed.Target, null, false).Applied && !copy.Active && source.Active && Near(source.Position, new[] { 50.0, 5, 7 }), "Family edits apply to copy alone");
    }

    static void ARoadBridgeIsDuplicated() {
        const string road = "World/Large Scenery/Almond/Almond Road Bridge";
        var world = new Loaded();
        var source = new FakeGroup { Position = new[] { 600.0, 3, 200 } };
        world.World.Objects[road] = new List<object> { source };
        var placed = Session(world, out _, out _).ModObjectEdits.Place(Id(road), new Placement(AtBryson, Upright));
        Assert(placed.Applied && placed.Target.Path == road + " [mod object author:pack mod-object-almond-road-bridge]"
            && Near(world.At(world.At(placed.Target.Path)), AtBryson) && Near(world.At(source), new[] { 1600.0, 3, 200 }), "Road bridge copy stands at placement while source stays");
    }

    sealed class PlainScene : Scene, IModObjectScene {
        public int Removes;
        public readonly HashSet<object> Owned = new HashSet<object>();
        public bool RejectRelease;
        public override void Release(object target) {
            if (!Owned.Contains(target)) return;
            if (RejectRelease) throw new InvalidOperationException("The owned state is still registered");
            Owned.Remove(target);
        }
        public override bool Unsettled(object target) => false;
        public object Build(TargetIdentity identity, object source, Placement placement, string markerId) {
            var from = Objects.Single(p => p.Value.Contains(source)).Key;
            foreach (var pair in Objects.Where(p => p.Key == from || p.Key.StartsWith(from + "/", StringComparison.Ordinal)).ToArray()) {
                var box = (Box)pair.Value[0];
                Objects[identity.Path + pair.Key.Substring(from.Length)] = new List<object> { new Box { Position = (double[])box.Position.Clone(), Rotation = (double[])box.Rotation.Clone() } };
            }
            var made = (Box)Objects[identity.Path][0];
            made.Position = new[] { placement.Position[0] - Origin, placement.Position[1], placement.Position[2] }; made.Rotation = (double[])placement.Rotation.Clone();
            return made;
        }
        public void Remove(object modObject) {
            var path = Objects.Single(p => p.Value.Contains(modObject)).Key;
            foreach (var key in Objects.Keys.Where(k => k == path || k.StartsWith(path + "/", StringComparison.Ordinal)).ToArray()) Objects.Remove(key);
            Removes++;
        }
    }

    static void ARemovedModObjectsOwnedStateIsRetriedOnLoad() {
        const string mod = "author/pack", source = "Depot";
        var scene = new PlainScene();
        scene.Objects[source] = new List<object> { new Box { Rotation = new[] { 0.0, 0, 0, 1 } } };
        var engine = new PatchEngine(scene);
        var session = new PatchEditingSession(engine, new NativeMapEditor(), new Store(), LoadedMod.PatcherId, mod);
        var placed = session.ModObjectEdits.Place(new TargetIdentity("s", source, "c"), new Placement(AtBryson, Upright));
        var built = scene.Objects[placed.Target.Path].Single();
        scene.Owned.Add(built); scene.RejectRelease = true;
        engine.Apply(Doc(), mod);
        Assert(!scene.Objects.ContainsKey(placed.Target.Path) && scene.Owned.Contains(built), "Removed mod object retains unverified owned state");
        var incomplete = engine.Reenter();
        Assert(incomplete.Failures.Count == 1 && scene.Owned.Contains(built), "Incomplete cleanup retried and kept");
        scene.RejectRelease = false;
        var completed = engine.Reenter();
        Assert(completed.Failures.Count == 0 && completed.Released == 1 && !scene.Owned.Contains(built), "Next load releases remaining owned state");
    }

    static void RemoveTakesTheModObjectAndItsLaterEdits() {
        var scene = new PlainScene { Maps = new[] { "map" } };
        scene.Objects["Depot"] = new List<object> { new Box { Position = new[] { 1.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } } };
        scene.Objects["Depot/Clock"] = new List<object> { new Box { Position = new[] { 1.0, 5, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } } };
        scene.Objects["Other"] = new List<object> { new Box { Position = new[] { 9.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } } };
        var editor = new NativeMapEditor(); var session = new PatchEditingSession(new PatchEngine(scene), editor, new Store(), LoadedMod.PatcherId, "author/pack"); editor.Session = session;
        TargetIdentity At(string path) => new TargetIdentity("s", path, "c");
        var placed = session.ModObjectEdits.Place(At("Depot"), new Placement(new[] { 400.0, 2, 3 }, new[] { 0.0, 0, 0, 1 }));
        var made = placed.Target?.Path;
        Assert(placed.Applied && made == ModObjects.Path("Depot", "author/pack", "mod-object-depot"), "Depot duplicated");
        Assert(session.Placements.Edit(At(made + "/Clock"), new Placement(new[] { 401.0, 6, 3 }, new[] { 0.0, 0, 0, 1 }), null).Applied && session.Placements.Edit(At("Other"), null, false).Applied, "Child and sibling edits apply");
        var clock = Modifications(session).Properties().Single(p => (string)p.Value["target"]["path"] == made + "/Clock");
        Assert(((JArray)clock.Value["dependsOn"]).Select(d => (string)d).SequenceEqual(new[] { "mod-object-depot" }), "Child edit depends on mod object");
        var reload = new PlainScene { Maps = new[] { "map" } };
        foreach (var path in new[] { "Depot", "Depot/Clock", "Other" }) reload.Objects[path] = new List<object> { new Box { Position = new[] { 1.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } } };
        var loaded = new PatchEngine(reload).Apply(session.ScenePatchFileText, "author/pack");
        Assert(loaded.Outcomes.Values.All(o => o.Applied) && ((Box)reload.Objects[made + "/Clock"][0]).Position[1] == 6, "Load builds mod object then applies child edit");
        var removed = session.Settings.Remove(At(made));
        Assert(removed.Applied && scene.Removes == 1 && !scene.Objects.ContainsKey(made) && !scene.Objects.ContainsKey(made + "/Clock"), "Remove removes mod object and child");
        Assert(Modifications(session).Count == 1 && (string)Modifications(session).Properties().Single().Value["target"]["path"] == "Other", "Sibling modification stays");
        Assert(((Box)scene.Objects["Depot"][0]).Position[0] == 1 && ((Box)scene.Objects["Depot/Clock"][0]).Position[1] == 5, "Source stays unchanged");
        editor.Undo(); Assert(Modifications(session).Count == 3 && scene.Objects.ContainsKey(made) && ((Box)scene.Objects[made + "/Clock"][0]).Position[1] == 6 && session.IncompleteOperation == null, "Undo restores mod object and child edit");
        editor.Redo(); Assert(Modifications(session).Count == 1 && !scene.Objects.ContainsKey(made), "Redo removes them again");
    }

    static void AModObjectIsListedWhereItStands() {
        var map = new BaseMapFixture();
        var station = map.Objects.Single(o => o.Path == Station && o.Listed);
        Assert(map.Places.Of(Station, station.At)?.Name == "Alarka Jct", "The station building of the fixture is listed under Alarka Jct");
        Assert(map.Places.Of(Made, new[] { AtBryson[0], AtBryson[2] })?.Name == "Bryson", "Placed at Bryson, the mod object is listed under Bryson: " + map.Places.Of(Made, new[] { AtBryson[0], AtBryson[2] })?.Name);
        Assert(map.Places.Of(Made + "/Mask", new[] { AtBryson[0], AtBryson[2] })?.Name == "Bryson", "So is an object below it");
        Assert(map.Places.Of(Made, station.At)?.Name == "Alarka Jct", "Beside its source it is listed under the source's place, by where it stands");
        var icon = ModObjects.Path(StationMapIconRules.IconsPath + "/Bryson", "author/pack", "mod-object-bryson");
        Assert(ScenePlaces.SourcesOf(StationMapIconRules.IconsPath + "/Bryson", new[] { 1.0, 2 }).Count() == 1 && !ScenePlaces.SourcesOf(icon, new[] { 1.0, 2 }).Any(), "A duplicated station map icon names no place");
        var kind = SceneClassification.ClassOf(station.Node, Station).ToString();
        Assert(SceneClassification.ClassOf(station.Node, Made).ToString() == kind, "The mod object has its source's kind: " + SceneClassification.ClassOf(station.Node, Made));
    }

    static string OutlineLabel(SceneObservation entry, IReadOnlyList<SceneObservation> all) {
        var tree = OutlinerGrouping.Build(all, all, "", false, null);
        IEnumerable<OutlineNode> Nodes(IEnumerable<OutlineNode> nodes) =>
            nodes.SelectMany(node => new[] { node }.Concat(Nodes(node.Children)));
        return Nodes(tree.Tops).Single(node => node.Row == entry).Label;
    }

    static void StationNameFollowsItsPlace() {
        var map = new BaseMapFixture();
        var destination = map.Objects.Single(o => o.TopSceneObject && o.Name == "Nantahala Station");
        var source = map.Objects.Single(o => o.Listed && o.Path == Station);
        var world = new Loaded();
        var session = Session(world, out var store, out _);
        var entries = map.Observations(out var facts);
        var mapStation = entries.Single(e => e.Identity.Path == Station);
        var otherStation = entries.Single(e => e.Identity.Path == destination.Path);
        SceneObservation ObserveModObject(Loaded loaded) {
            var entry = new SceneObservation(loaded.ModObject, Id(Made), source.Family, true, loaded.At(loaded.ModObject), Upright,
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "Placement");
            facts[entry] = source;
            return entry;
        }
        OutlinerGrouping.InvalidatePlaces();
        OutlinerGrouping.Scene = map.Scene(facts);
        try {
            Assert(OutlineLabel(mapStation, entries) == "Alarka Jct Station" && OutlineLabel(otherStation, entries) == "Nantahala Station", "The map stations show their game names before placement");
            var placed = session.ModObjectEdits.Place(Id(Station), new Placement(new[] { destination.At[0], 12, destination.At[1] }, Upright));
            Assert(placed.Applied, "The station is placed: " + placed.Error);
            var modStation = ObserveModObject(world);
            var afterPlacement = entries.Concat(new[] { modStation }).ToArray();
            Assert(OutlineLabel(modStation, afterPlacement) == "Nantahala Station (2)", "The placed station is named Nantahala Station (2)");
            Assert(OutlineLabel(mapStation, afterPlacement) == "Alarka Jct Station" && OutlineLabel(otherStation, afterPlacement) == "Nantahala Station", "Both game stations retain their original shown names");
            var identity = Modifications(session)[Key]["target"].DeepClone();
            var moved = session.Placements.Edit(placed.Target, new Placement(AtBryson, Upright), null);
            Assert(moved.Applied, "The station moves: " + moved.Error);
            var movedStation = ObserveModObject(world);
            var afterMove = entries.Concat(new[] { movedStation }).ToArray();
            Assert(OutlineLabel(movedStation, afterMove) == "Bryson Station (1)", "The moved station is named Bryson Station (1)");
            Assert(Modifications(session).Count == 1 && JToken.DeepEquals(identity, Modifications(session)[Key]["target"]), "Moving preserves the scene patch file's modification key and target");
            session.Saving.Begin();
            session.Saving.CompleteNativeSave();
            var reloaded = new Loaded();
            var rebuilt = reloaded.Engine.Apply(store.Patch, "author/pack");
            Assert(rebuilt.Outcomes[Key].Applied, "The saved scene patch file rebuilds the moved station");
            var rebuiltStation = ObserveModObject(reloaded);
            Assert(OutlineLabel(rebuiltStation, entries.Concat(new[] { rebuiltStation }).ToArray()) == "Bryson Station (1)", "Loading preserves the move and yields the same shown name");
        } finally {
            OutlinerGrouping.Scene = null;
            OutlinerGrouping.InvalidatePlaces();
        }
    }

    static void PlacedModObjectsKeepTheirNumbers() {
        var scene = new PlainScene { Maps = new[] { "map" } };
        foreach (var path in new[] { "Depot", "Shed" }) scene.Objects[path] = new List<object> { new Box { Position = new[] { 1.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } } };
        var editor = new NativeMapEditor(); var keySession = new PatchEditingSession(new PatchEngine(scene), editor, new Store(), LoadedMod.PatcherId, "author/pack"); editor.Session = keySession;
        TargetIdentity At(string path) => new TargetIdentity("s", path, "c");
        string PlaceKey(string path) {
            var outcome = keySession.ModObjectEdits.Place(At(path), new Placement(new[] { 400.0 + scene.Objects.Count, 2, 3 }, new[] { 0.0, 0, 0, 1 }));
            Assert(outcome.Applied, "The session places a mod object: " + outcome.Error);
            return outcome.Target.Path.Substring(outcome.Target.Path.LastIndexOf(' ') + 1).TrimEnd(']');
        }
        var keys = new[] { PlaceKey("Depot"), PlaceKey("Shed"), PlaceKey("Depot") };
        Assert(keys.SequenceEqual(new[] { "mod-object-depot", "mod-object-shed-2", "mod-object-depot-3" }), "Each placement takes a sequence above every mod object key");
        Assert(keySession.Settings.Remove(At(ModObjects.Path("Shed", "author/pack", keys[1]))).Applied && PlaceKey("Shed") == "mod-object-shed-4", "A removal frees no sequence for the next placement");

        var map = new BaseMapFixture();
        var destination = map.Objects.Single(o => o.TopSceneObject && o.Name == "Nantahala Station");
        var alarka = map.Objects.Single(o => o.Listed && o.Path == Station);
        var nantahala = map.Objects.Single(o => o.Listed && o.Path == destination.Path);
        var entries = map.Observations(out var facts);
        var used = new HashSet<string>(StringComparer.Ordinal);
        SceneObservation Placed(BaseMapObject source, int n) {
            var stem = ModObjects.KeyPrefix + source.Name.ToLowerInvariant().Replace(' ', '-');
            var key = ModObjects.NextKey(stem, used); used.Add(key);
            var path = ModObjects.Path(source.Path, "author/pack", key);
            var entry = new SceneObservation(path, Id(path), source.Family, true, new[] { destination.At[0] + n, 12, destination.At[1] }, Upright,
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "Placement");
            facts[entry] = source;
            return entry;
        }
        OutlinerGrouping.InvalidatePlaces();
        OutlinerGrouping.Scene = map.Scene(facts);
        try {
            var placed = new List<SceneObservation>();
            var shown = new Dictionary<SceneObservation, string>();
            void Place(BaseMapObject source) {
                placed.Add(Placed(source, placed.Count + 1));
                var all = entries.Concat(placed).ToArray();
                foreach (var earlier in placed.Take(placed.Count - 1))
                    Assert(OutlineLabel(earlier, all) == shown[earlier], "A placed mod object keeps its shown name after placement " + placed.Count);
                foreach (var entry in placed) shown[entry] = OutlineLabel(entry, all);
            }
            for (var n = 1; n <= 10; n++) Place(n % 3 == 0 ? alarka : nantahala);
            Assert(placed.Select(e => shown[e]).SequenceEqual(Enumerable.Range(2, 10).Select(n => "Nantahala Station (" + n + ")")), "Placed stations are numbered in placement order");
            var gone = placed[3]; placed.Remove(gone); used.Remove(ModObjects.MarkOf(gone.Identity.Path).Split(' ').Last().TrimEnd(']'));
            var remaining = entries.Concat(placed).ToArray();
            foreach (var entry in placed) shown[entry] = OutlineLabel(entry, remaining);
            Place(nantahala); Place(alarka);
            Assert(shown[placed[placed.Count - 1]] == "Nantahala Station (12)", "The last placement after the removal comes last");

            const string crossing = "World/Large Scenery/Bryson/Grade Crossing - Bryson Everett";
            var masts = entries.Where(e => e.Family == SceneFamilies.CrossingMast && e.Identity.Path.StartsWith(crossing + "/", StringComparison.Ordinal)).ToArray();
            Assert(masts.Length == 2, "Bryson Everett has two map masts of the same kind");
            SceneObservation MastCopy(string key, double x) {
                var path = ModObjects.Path(crossing + "/Signal 1", "author/pack", key);
                var identity = new TargetIdentity(masts[0].Identity.Scene, path, ExistingEquipmentScene.MastComponent, ExistingEquipmentScene.MastStructure);
                var copy = new SceneObservation(path, identity, SceneFamilies.CrossingMast, true, new[] { x, 529, 5371 }, Upright,
                    Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "Placement", new SceneObservationDetails { HolderPath = crossing });
                facts[copy] = facts[masts[0]];
                return copy;
            }
            var first = MastCopy("mod-object-signal-1", 4386.85);
            var second = MastCopy("mod-object-signal-1-2", 4388.85);
            Assert(OutlineLabel(first, entries.Concat(new[] { first }).ToArray()) == "Bryson Signal 1 (3)", "The first mast copy follows both map masts");
            var withBoth = entries.Concat(new[] { first, second }).ToArray();
            Assert(OutlineLabel(first, withBoth) == "Bryson Signal 1 (3)" && OutlineLabel(second, withBoth) == "Bryson Signal 1 (4)",
                "Two mast copies at Bryson have consecutive numbers in placement order");
        } finally {
            OutlinerGrouping.Scene = null;
            OutlinerGrouping.InvalidatePlaces();
        }
    }

    // Save writes a mod object's source directly after its target, each in the order of a target.
    static void CanonicalSaveOrdersAModObject() {
        var world = new Loaded(); var session = Session(world, out var store, out _);
        session.ModObjectEdits.Place(Id(Station), new Placement(AtBryson, Upright));
        session.Saving.Begin(); session.Saving.CompleteNativeSave();
        var item = (JObject)JObject.Parse(store.Patch)["modifications"][Key];
        Assert(item.Properties().Select(p => p.Name).SequenceEqual(new[] { "target", "source", "placement", "dependsOn" }), "The members stand in the canonical order: " + String.Join(", ", item.Properties().Select(p => p.Name)));
        Assert(((JObject)item["source"]).Properties().Select(p => p.Name).SequenceEqual(new[] { "scene", "path", "component", "structure" }), "The source is written as a target is");
        Assert(session.MinimumPatcherVersion == ModObjects.RequiredVersion, "A mod object needs the patcher version that builds it: " + session.MinimumPatcherVersion);
    }
}
