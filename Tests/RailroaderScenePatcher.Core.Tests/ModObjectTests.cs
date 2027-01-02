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

static class ModObjectTests
{
    internal const string SceneName = "BushnellWhittier-MapManager",
        Station = "World/Large Scenery/Alarka Jct/Alarka Jct Station",
        Component = SceneObjects.ComponentType;
    const string Key = "mod-object-alarka-jct-station";
    internal static readonly string Made = ModObjects.Path(Station, "author/pack", Key);
    static readonly double[] Upright =  { 0, 0, 0, 1 },
        AtBryson =  { 4493, 12, 5415 };
    static readonly string[] DepotKeyOnly = { "mod-object-depot" };
    static readonly string[] ModObjectMemberOrder =  { "target", "source", "placement", "dependsOn" },
        TargetMemberOrder =  { "scene", "path", "component", "structure" };

    static string Target(string path, string? structure = SceneObjects.Structure) =>
        "{\"scene\":\""
        + SceneName
        + "\",\"path\":\""
        + path
        + "\",\"component\":\""
        + Component
        + "\""
        + (structure == null ? "" : ",\"structure\":\"" + structure + "\"")
        + "}";

    static string ModObject(string key, string source, string made, double[]? position, string extra = "") =>
        "\""
        + key
        + "\":{\"target\":"
        + Target(made)
        + ",\"source\":"
        + Target(source)
        + (position == null ? "" : ",\"placement\":" + FixedPlacement(position, "[0,0,0,1]"))
        + extra
        + ",\"dependsOn\":[]}";

    internal const string Part = Station + "/Mask";

    internal static TargetIdentity PartId(string path) =>
        new TargetIdentity(SceneName, path, Component, ChildObjects.Structure);

    internal static TargetIdentity Id(string path) =>
        new TargetIdentity(SceneName, path, Component, SceneObjects.Structure);

    internal sealed class Builder : IModObjectScene
    {
        readonly FakeGroupWorld world;
        public int Builds,
            Removes;
        public bool HoldsParts;

        public Builder(FakeGroupWorld world)
        {
            this.world = world;
        }

        public object Build(TargetIdentity identity, object source, Placement placement, string? markerId)
        {
            if (world.Objects.TryGetValue(identity.Path, out var standing) && standing.Count != 0)
                throw new InvalidOperationException(ModObjects.Taken);
            var part = source as FakePart;
            var from = part?.Group ?? (FakeGroup)source;
            var made = new FakeGroup
            {
                Position = new[] { placement.Position[0] - world.Origin, placement.Position[1], placement.Position[2] },
                Rotation = (double[])placement.Rotation.Clone(),
                Parent = from.Parent,
            };
            if (part != null)
            {
                made.Parts.Clear();
                made.Cullers.Clear();
                made.RootCulling = null;
            }
            else
            {
                made.RailBridge = from.RailBridge;
                made.Parts.Clear();
                foreach (var p in from.Parts)
                    made.Add(
                        new FakePart
                        {
                            Id = p.Id,
                            Offset = (double[])p.Offset.Clone(),
                            Rotation = (double[])p.Rotation.Clone(),
                            Culled = p.Culled,
                            Active = p.Active || p.Constructed,
                        }
                    );
                for (var i = 0; i < from.Parts.Count; i++)
                    if (from.Parts[i].Parent is { } parent)
                        made.Parts[i].Parent = made.Parts[from.Parts.IndexOf(parent)];
            }
            world.Objects[identity.Path] = new List<object> { made };
            Builds++;
            if (!HoldsParts)
                return made;
            world.ModObjects.Add(made);
            if (part != null)
                return made;
            var above = world.Objects.Single(pair => pair.Value.Contains(from)).Key + "/";
            foreach (
                var pair in world.PartsAt.Where(pair => pair.Key.StartsWith(above, StringComparison.Ordinal)).ToArray()
            )
                world.PartsAt[pair.Key.Replace(above, identity.Path + "/", StringComparison.Ordinal)] = pair
                    .Value.Select(p => (object)made.Parts[from.Parts.IndexOf((FakePart)p)])
                    .ToList();
            return made;
        }

        public void Remove(object modObject)
        {
            foreach (
                var path in world
                    .PartsAt.Where(pair => pair.Value.Any(p => ((FakePart)p).Group == modObject))
                    .Select(pair => pair.Key)
                    .ToArray()
            )
                world.PartsAt.Remove(path);
            foreach (var pair in world.Objects.Where(p => p.Value.Contains(modObject)).ToArray())
                world.Objects.Remove(pair.Key);
            Removes++;
        }
    }

    internal sealed class Loaded : IDisposable
    {
        public readonly FakeGroupWorld World = new FakeGroupWorld();
        public readonly FakeGroup Building = new FakeGroup { Position = new[] { 733.0, 9, 1473 } };
        public readonly Builder Builder;
        public readonly SceneCapabilities Scene;
        public readonly PatchEngine Engine;

        public Loaded(IInspectionScene? inspection = null)
        {
            World.Objects[Station] = new List<object> { Building };
            World.PartsAt[Part] = new List<object> { Building.Parts[0] };
            var holds = new PartHolds();
            var scene = new SceneCapabilities(() => World.MapIds, inspection)
            {
                ModObjectWorld = Builder = new Builder(World),
            };
            scene.Add(new SceneObjects(World, holds: holds));
            scene.Add(new ChildObjects(World, holds));
            Scene = scene;
            Engine = new PatchEngine(scene);
        }

        public FakeGroup? At(string path) =>
            World.Objects.TryGetValue(path, out var found) && found.Count == 1 ? found[0] as FakeGroup : null;

        public FakeGroup? ModObject =>
            World.Objects.TryGetValue(Made, out var found) && found.Count == 1 ? (FakeGroup)found[0] : null;

        public double[] At(FakeGroup group) => NotNull(World.Observe(group).Root.Placement).Position.ToArray();

        public void Dispose() => World.Dispose();
    }

    internal static void Run()
    {
        PathsOfModObjects();
        EachLoadBuildsTheModObjectFromItsSource();
        AModObjectWithoutItsSourceFailsAlone();
        AModObjectNeedsItsPlacementAndItsOwnTarget();
        AModObjectLeavesWithItsModification();
        ARemovedModObjectsOwnedStateIsRetriedOnLoad();
        EachModBuildsItsOwnModObjectUnderTheSameKey();
        PlacingAddsTheModificationAndTheObject();
        OnlyAnEligibleSourceIsDuplicated();
        EditsOfTheFamilyApplyToAModObject();
        AModObjectCanBeDuplicatedAgain();
        APartIsDuplicatedAsAStandaloneModObject();
        RemovingAMovedCopiedPartReturnsItToItsPlaceInTheCopy();
        ALocationSignCopyRebuildsItsGroundMaskWhereItStands();
        ABridgeCopyStandsFullyBuilt();
        TheElaBridgeIsDuplicated();
        ARoadBridgeIsDuplicated();
        RemoveTakesTheModObjectAndItsLaterEdits();
        RemovingACopyRespectsOutsideDependents();
        HistoryRefusesToRemoveACopyThatAnImportedPartEditNeeds();
        OutsideChangesReachACopyWithItsParts();
        AMovedStationKeepsItsKeyAndTarget();
        PlacedModObjectsKeepTheirNumbers();
        CanonicalSaveOrdersAModObject();
        ADroppedModObjectIsRemovedWithoutAbortingTheLoad();
        ACopyFollowsAChangedModId();
        Console.WriteLine("PASS: mod objects");
    }

    static void PathsOfModObjects()
    {
        Assert(Made == Station + " [mod object author:pack " + Key + "]", "Path names source, mod and key");
        Assert(
            ModObjects.IsRootPath(Made) && !ModObjects.IsRootPath(Station) && !ModObjects.IsRootPath(Made + "/Mask"),
            "Only root mod object path is marked"
        );
        Assert(
            ModObjects.RootOf(Made + "/Sign/Text") == Made
                && ModObjects.RootOf(Station + "/Mask") == null
                && ModObjects.Within(Made),
            "Descendants resolve to root mod object"
        );
        Assert(ModObjects.Plain(Made + "/Mask") == Station + "/Mask", "Plain strips mod object mark");
        Assert(
            ModObjects.Path(Made, "author/pack", "second") == Station + " [mod object author:pack second]",
            "Mod object path never carries two marks"
        );
    }

    static void EachLoadBuildsTheModObjectFromItsSource()
    {
        var doc = Doc(ModObject(Key, Station, Made, AtBryson));
        for (var load = 1; load <= 2; load++)
        {
            var world = new Loaded();
            var before = world.At(world.Building);
            var result = world.Engine.Apply(doc, "author/pack");
            Assert(
                result.Error == null
                    && result.Outcomes[Key].Applied
                    && world.Builder.Builds == 1
                    && world.ModObject != null
                    && Near(world.At(world.ModObject), AtBryson),
                "Load builds mod object at placement"
            );
            Assert(
                Near(world.At(world.Building), before)
                    && world.Building.Active
                    && TargetIdentity.SameObject(result.Outcomes[Key].Target, Id(Made)),
                "Source stays; outcome names mod object"
            );
            Assert(
                world.Engine.Apply(doc, "author/pack").Outcomes[Key].Applied
                    && world.Builder.Builds == 1
                    && world.World.Objects[Made].Count == 1,
                "Re-apply builds no duplicate"
            );
        }
    }

    static void AModObjectWithoutItsSourceFailsAlone()
    {
        var world = new Loaded();
        const string gone = "World/Large Scenery/Alarka Jct/Old Station";
        var result = world.Engine.Apply(
            Doc(
                ModObject("mod-object-old", gone, ModObjects.Path(gone, "author/pack", "mod-object-old"), AtBryson),
                ModObject(Key, Station, Made, AtBryson)
            ),
            "author/pack"
        );
        var failed = result.Outcomes["mod-object-old"];
        Assert(
            !failed.Applied
                && failed.Error == ModObjects.SourceMissing
                && failed.Cause == FailureCause.InvalidDefinition
                && failed.Failure == FailureKind.Refused,
            "Missing source refuses mod object"
        );
        Assert(result.Outcomes[Key].Applied && world.Builder.Builds == 1, "Other mod object applies");
        var failing = new Loaded();
        failing.World.ThrowAfterPlacement = true;
        var outcome = failing
            .Engine.Apply(Doc(ModObject(Key, Station, Made, AtBryson, ",\"active\":false")), "author/pack")
            .Outcomes[Key];
        Assert(
            !outcome.Applied && failing.ModObject == null && failing.Builder.Removes == 1,
            "Failed state apply removes mod object"
        );
    }

    static void AModObjectNeedsItsPlacementAndItsOwnTarget()
    {
        foreach (
            var (item, reason, step) in new[]
            {
                (
                    ModObject(Key, Station, Made, null, ",\"active\":true"),
                    ModObjects.NeedsPlacement,
                    "missing placement"
                ),
                (ModObject(Key, Station, Station + " copy", AtBryson), ModObjects.TargetShape, "missing mark"),
                (
                    "\""
                        + Key
                        + "\":{\"target\":"
                        + Target(Made, null)
                        + ",\"source\":"
                        + Target(Station)
                        + ",\"placement\":"
                        + FixedPlacement(new[] { 1.0, 2, 3 }, "[0,0,0,1]")
                        + ",\"dependsOn\":[]}",
                    ModObjects.TargetShape,
                    "different structure"
                ),
            }
        )
        {
            var world = new Loaded();
            var outcome = world.Engine.Apply(Doc(item), "author/pack").Outcomes[Key];
            Assert(
                !outcome.Applied
                    && outcome.Error == reason
                    && outcome.Failure == FailureKind.Refused
                    && world.Builder.Builds == 0,
                step + ": " + outcome.Error
            );
        }
        var file = ScenePatchFile.Load(Doc(ModObject(Key, Station, Made, null, ",\"active\":true")));
        Assert(
            file is ScenePatchFile && file.Diagnostics.Count == 1,
            "Reading the file reports the invalid mod object"
        );
    }

    static void AModObjectLeavesWithItsModification()
    {
        var world = new Loaded();
        world.Engine.Apply(Doc(ModObject(Key, Station, Made, AtBryson)), "author/pack");
        Assert(world.ModObject != null, "The mod object stands");
        world.Engine.Reenter();
        var result = world.Engine.Apply(Doc(), "author/pack");
        Assert(
            result.Error == null && world.ModObject == null && world.Builder.Removes == 1,
            "The mod object left with its modification"
        );
        Assert(world.World.Objects[Station].Single() == world.Building, "The source stays");
    }

    static void EachModBuildsItsOwnModObjectUnderTheSameKey()
    {
        const string first = "author/pack",
            second = "other/rail-extras";
        string Mark(string mod) => ModObjects.Path(Station, mod, Key);
        var world = new Loaded();
        var mine = world.Engine.Apply(Doc(ModObject(Key, Station, Mark(first), AtBryson)), first).Outcomes[Key];
        var theirs = world
            .Engine.Apply(Doc(ModObject(Key, Station, Mark(second), new[] { 4500.0, 12, 5420 })), second)
            .Outcomes[Key];
        Assert(
            mine.Applied && theirs.Applied && world.Builder.Builds == 2,
            "Both mods build their mod object under the same key"
        );
        Assert(
            Mark(second) == Station + " [mod object other:rail-extras " + Key + "]"
                && world.World.Objects[Mark(first)].Count == 1
                && world.World.Objects[Mark(second)].Count == 1
                && !ReferenceEquals(world.World.Objects[Mark(first)][0], world.World.Objects[Mark(second)][0]),
            "Each mod object stands under its own mod's mark"
        );
        Assert(
            ModObjects.MadeBy(Mark(first), first)
                && !ModObjects.MadeBy(Mark(first), second)
                && ModObjects.MadeBy(Mark(second), second)
                && !ModObjects.MadeBy(Mark(second), first),
            "Each mod object is its own mod's"
        );
        world.Engine.Reenter();
        var left = world.Engine.Apply(Doc(), second);
        Assert(
            left.Error == null
                && world.Builder.Removes == 1
                && world.World.Objects.ContainsKey(Mark(first))
                && !world.World.Objects.ContainsKey(Mark(second)),
            "The second mod's mod object leaves with its file; the first mod's stays"
        );

        foreach (
            var (prebuild, mod, key, mark, step) in new[]
            {
                (false, second, Key, Mark(first), "other mod mark"),
                (false, first, Key, ModObjects.Path(Station, first, Key + "-2"), "other key mark"),
                (true, second, Key, Mark(first), "other mod mark while standing"),
                (true, first, Key + "-2", Mark(first), "other key mark while standing"),
            }
        )
        {
            var test = new Loaded();
            if (prebuild)
                Assert(
                    test.Engine.Apply(Doc(ModObject(Key, Station, Mark(first), AtBryson)), first).Outcomes[Key].Applied
                        && test.ModObject != null,
                    "Standing mod object built"
                );
            var items =
                prebuild && mod == first
                    ? new[]
                    {
                        ModObject(Key, Station, Mark(first), AtBryson),
                        ModObject(key, Station, mark, new[] { 4500.0, 12, 5420 }),
                    }
                    : new[] { ModObject(key, Station, mark, new[] { 4500.0, 12, 5420 }, ",\"active\":false") };
            var refused = test.Engine.Apply(Doc(items), mod).Outcomes[key];
            Assert(
                !refused.Applied
                    && refused.Error
                        == (mod == second ? ModObjects.ChangedModId("author:pack", second) : ModObjects.TargetShape)
                    && refused.Cause == FailureCause.InvalidDefinition
                    && refused.Failure == FailureKind.Refused
                    && test.Builder.Builds == (prebuild ? 1 : 0),
                step + ": " + refused.Error
            );
            if (prebuild)
                Assert(
                    Near(test.At(NotNull(test.ModObject)), AtBryson) && NotNull(test.ModObject).Active,
                    "Standing mod object stays unchanged"
                );
        }
    }

    internal static PatchEditingSession Session(Loaded world, out Store store, out NativeMapEditor editor)
    {
        store = new Store();
        editor = new NativeMapEditor();
        var session = new PatchEditingSession(world.Engine, editor, store, LoadedMod.PatcherId, "author/pack");
        editor.Session = session;
        return session;
    }

    static JObject Modifications(PatchEditingSession session) =>
        NotNull((JObject?)JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]);

    static void PlacingAddsTheModificationAndTheObject()
    {
        var world = new Loaded();
        var session = Session(world, out var store, out var editor);
        var changes = 0;
        session.ModObjectsChanged = () => changes++;
        Assert(
            Modifications(session).Count == 0 && world.World.Objects.Count == 1 && !session.IsDirty(false),
            "Nothing exists before placing"
        );
        var placed = session.PlaceModObject(Id(Station), new Placement(AtBryson, Upright));
        Assert(
            placed.Applied
                && TargetIdentity.SameObject(placed.Target, Id(Made))
                && ReferenceEquals(placed.ResolvedTarget, world.ModObject),
            "Placing creates mod object"
        );
        var item = (JObject?)Modifications(session)[Key];
        Assert(
            Modifications(session).Count == 1
                && item != null
                && (string?)NotNull(item["source"])["path"] == Station
                && (string?)NotNull(item["target"])["path"] == Made
                && (string?)NotNull(item["placement"])["mode"] == "fixed"
                && Near(NotNull(NotNull(item["placement"])["position"]).Select(v => (double)v).ToArray(), AtBryson),
            "Modification holds source, target and placement"
        );
        Assert(
            Near(world.At(NotNull(world.ModObject)), AtBryson)
                && session.IsModObject(Id(Made))
                && !session.IsModObject(Id(Station))
                && session.IsChanged(Id(Made))
                && changes == 1,
            "Object stands at placement and is marked changed"
        );
        editor.Undo();
        Assert(
            Modifications(session).Count == 0
                && world.ModObject == null
                && changes == 2
                && session.IncompleteOperation == null,
            "Undo removes both"
        );
        editor.Redo();
        Assert(
            Modifications(session).Count == 1
                && world.ModObject != null
                && Near(world.At(world.ModObject), AtBryson)
                && session.IncompleteOperation == null,
            "Redo restores both"
        );
        session.BeginSave();
        session.CompleteNativeSave();
        Assert(store.Patch != null && !session.IsDirty(false), "Save writes file");
        var next = new Loaded();
        Assert(
            next.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes[Key].Applied
                && Near(next.At(NotNull(next.ModObject)), AtBryson),
            "Reload builds mod object at placement"
        );
        var nextEditor = new NativeMapEditor();
        var nextSession = new PatchEditingSession(
            next.Engine,
            nextEditor,
            new Store { Patch = store.Patch },
            LoadedMod.PatcherId,
            "author/pack"
        );
        nextEditor.Session = nextSession;
        var there = new[] { 4520.0, 12, 5390 };
        var moved = nextSession.Edit(Id(Made), new Placement(there, Upright), null);
        var movedItem = NotNull((JObject?)Modifications(nextSession)[Key]);
        Assert(
            moved.Applied
                && Near(next.At(NotNull(next.ModObject)), there)
                && (string?)NotNull(movedItem["target"])["path"] == Made
                && (string?)NotNull(movedItem["source"])["path"] == Station,
            "Loaded session moves mod object"
        );
        nextEditor.Undo();
        Assert(Near(next.At(NotNull(next.ModObject)), AtBryson), "Undo returns to saved placement");
        Assert(
            nextSession.Edit(Id(Made), new Placement(there, Upright), null).Applied
                && Near(next.At(NotNull(next.ModObject)), there),
            "Move applies again"
        );
        var refusing = new Loaded();
        var refused = Session(refusing, out _, out _);
        refusing.World.ThrowAfterPlacement = true;
        var outcome = refused.PlaceModObject(Id(Station), new Placement(AtBryson, Upright));
        Assert(
            !outcome.Applied
                && Modifications(refused).Count == 0
                && refusing.ModObject == null
                && !refused.IsDirty(false),
            "Refused placing click changes nothing"
        );
    }

    internal static void BesideEditorTools()
    {
        var world = new Loaded();
        var tools = new FakeEditorTools("author/pack") { Kind = EditorToolsKind.Structure };
        world.Engine.EditorTools = new EditorToolsEdits(tools, (_, message) =>
            throw new InvalidOperationException(message.Shown)
        );
        var session = Session(world, out _, out var editor);
        void Finds(string id, FakeGroup group) =>
            tools.Finds(
                id,
                group,
                () => new EditorToolsEntry(id, new Placement(world.At(group), Upright)),
                (placement, _) => world.World.SetPlacement(group, placement)
            );
        Finds("station", world.Building);
        Assert(session.PlaceModObject(Id(Station), new Placement(AtBryson, Upright)).Applied, "The object is added");
        var added = NotNull(world.ModObject);
        Finds("added", added);
        var moved = new[] { 4500.0, 12, 5400 };
        Assert(session.Edit(Id(Made), new Placement(moved, Upright), null).Applied, "The added object moves");
        void Acts(double[] expected, string when, params EditorToolsEntry[] edits)
        {
            tools.Files["author/pack"] = FakeEditorTools.Edits(edits);
            tools.PlaceAll();
            session.EditorToolsActed(tools.Kind);
            Assert(
                Near(world.At(added), expected),
                "The added object " + when + ": " + String.Join(",", world.At(added))
            );
        }
        var other = new EditorToolsEntry("station", new Placement(new[] { 700.0, 9, 1400 }, Upright));
        Acts(moved, "stays after an edit of another object", other);
        Acts(moved, "stays after its restore");
        var edited = new[] { 4600.0, 12, 5400 };
        Acts(edited, "is placed by its own edit", new EditorToolsEntry("added", new Placement(edited, Upright)));
        Assert(
            !session.Remove(Id(Made)).Applied && ReferenceEquals(world.ModObject, added),
            "A managed added object isn't removed"
        );
        tools.Registers = editor.Register;
        tools.Acted = kind => session.EditorToolsActed(kind);
        var taken = session.TakeOver(Id(Made));
        Assert(
            taken.Applied && Near(world.At(added), edited) && !session.IsManaged(Id(Made)),
            "A managed added object is taken over: " + taken.Error
        );
        editor.Undo();
        Assert(session.IsManaged(Id(Made)), "Undo of taking over");
        Acts(moved, "returns after the restore of its own edit");
        editor.Undo();
        Acts(AtBryson, "shows its first place after Undo", other);
        editor.Redo();
        Acts(moved, "shows its last place after Redo");
    }

    static void EditsOfTheFamilyApplyToAModObject()
    {
        var world = new Loaded();
        var session = Session(world, out _, out var editor);
        session.PlaceModObject(Id(Station), new Placement(AtBryson, Upright));
        var moved = new[] { 4500.0, 12, 5400 };
        Assert(
            session.Edit(Id(Made), new Placement(moved, Upright), null).Applied
                && Near(world.At(NotNull(world.ModObject)), moved),
            "Mod object moves"
        );
        var disable = session.Edit(Id(Made), null, false);
        var item = NotNull((JObject?)Modifications(session)[Key]);
        Assert(
            disable.Applied
                && !NotNull(world.ModObject).Active
                && Modifications(session).Count == 1
                && (string?)NotNull(item["source"])["path"] == Station
                && (bool)NotNull(item["active"]) == false
                && Near(NotNull(NotNull(item["placement"])["position"]).Select(v => (double)v).ToArray(), moved),
            "Edits stay in mod object modification"
        );
        var back = session.Edit(Id(Made), new Placement(AtBryson, Upright), true);
        item = NotNull((JObject?)Modifications(session)[Key]);
        Assert(
            back.Applied
                && item["placement"] != null
                && item["source"] != null
                && item["active"] == null
                && NotNull(world.ModObject).Active,
            "Mod object keeps placement and source"
        );
        editor.Undo();
        Assert(
            !NotNull(world.ModObject).Active && Near(world.At(NotNull(world.ModObject)), moved),
            "Undo returns last edit"
        );
        Assert(
            world.Building.Active && Near(world.At(world.Building), new[] { 1733.0, 9, 1473 }),
            "Source is unchanged"
        );
    }

    sealed class RefusingBuilder : IModObjectScene
    {
        public int Builds;

        public object Build(TargetIdentity identity, object source, Placement placement, string? markerId)
        {
            Builds++;
            throw new InvalidOperationException("Nothing may be built");
        }

        public void Remove(object modObject) { }
    }

    static SceneObservation Observed(object handle, TargetIdentity identity, FamilyId family) =>
        new SceneObservation(
            handle,
            identity,
            family,
            true,
            AtBryson,
            Upright,
            Array.Empty<ObservedBinding>(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            null
        );

    static void OnlyAnEligibleSourceIsDuplicated()
    {
        const string ela = "World/Large Scenery/Ela/Ela Bridge Scenery";
        var elaId = new TargetIdentity(
            SceneName,
            ela,
            ConstructionSceneryScene.ComponentType,
            ConstructionSceneryScene.Structure
        );
        (PatchEditingSession Session, Func<int> Builds) Ela()
        {
            var world = new ConstructionSegmentTests.Scenery();
            var builder = new RefusingBuilder();
            var scene = new SceneCapabilities(
                () => world.MapIds,
                new FakeInspectionScene(
                    new[] { Observed(world.Controller, elaId, FamilyId.BridgeConstruction) },
                    world.MapIds.ToArray()
                )
            )
            {
                ModObjectWorld = builder,
            };
            scene.Add(new ConstructionSceneryScene(world));
            var editor = new NativeMapEditor();
            var session = new PatchEditingSession(
                new PatchEngine(scene),
                editor,
                new Store(),
                LoadedMod.PatcherId,
                "author/pack"
            );
            editor.Session = session;
            return (session, () => builder.Builds);
        }
        (PatchEditingSession Session, Func<int> Builds) SceneObject(params FamilyId[] below)
        {
            var inspection = new FakeInspectionScene();
            var world = new Loaded(inspection);
            inspection.Maps = world.World.MapIds.ToArray();
            inspection.Objects.Add(Observed(world.Building, Id(Station), FamilyId.SceneObject));
            inspection.Below = new Dictionary<object, FamilyId[]> { [world.Building] = below };
            return (Session(world, out _, out _), () => world.Builder.Builds);
        }
        var rows = new (
            string Name,
            Func<(PatchEditingSession Session, Func<int> Builds)> Arrange,
            TargetIdentity Source,
            bool Refused
        )[]
        {
            ("Ela Bridge Scenery is refused", Ela, elaId, true),
            (
                "A scene object holding a crossing pad is refused",
                () => SceneObject(FamilyId.SceneObject, FamilyId.CrossingPad),
                Id(Station),
                true
            ),
            (
                "A scene object holding only copied families is placed",
                () => SceneObject(FamilyId.SceneObject, FamilyId.ChildObject),
                Id(Station),
                false
            ),
        };
        foreach (var row in rows)
        {
            var (session, builds) = row.Arrange();
            var placed = session.PlaceModObject(row.Source, new Placement(AtBryson, Upright));
            if (!row.Refused)
                Assert(placed.Applied && Modifications(session).Count == 1 && builds() == 1, row.Name);
            else
                Assert(
                    !placed.Applied
                        && placed.Failure == FailureKind.Refused
                        && placed.Error != null
                        && Modifications(session).Count == 0
                        && builds() == 0
                        && !session.IsDirty(false),
                    row.Name + ": " + placed.Error
                );
        }
    }

    static void AModObjectCanBeDuplicatedAgain()
    {
        var world = new Loaded();
        var session = Session(world, out _, out _);
        session.PlaceModObject(Id(Station), new Placement(AtBryson, Upright));
        var second = session.PlaceModObject(Id(Made), new Placement(new[] { 2084.0, 12, -288 }, Upright));
        var item = (JObject?)Modifications(session)[Key + "-2"];
        Assert(
            second.Applied
                && item != null
                && (string?)NotNull(item["source"])["path"] == Station
                && (string?)NotNull(item["target"])["path"] == ModObjects.Path(Station, "author/pack", Key + "-2")
                && NotNull((JArray?)item["dependsOn"]).Count == 0
                && world.World.Objects.Count == 3
                && world.Builder.Builds == 2,
            "Second mod object uses original source and own key"
        );
    }

    static void APartIsDuplicatedAsAStandaloneModObject()
    {
        const string place = "World/Large Scenery/Alarka Jct/";
        var standalone = place + "Mask [mod object author:pack mod-object-mask]";
        var world = new Loaded();
        var session = Session(world, out var store, out _);
        var parts = world.Building.Parts.Count;
        var placed = session.PlaceModObject(PartId(Part), new Placement(AtBryson, Upright), null, Station);
        Assert(
            placed.Applied && placed.Target?.Path == standalone && placed.Target.Structure == SceneObjects.Structure,
            "Part copy stands beside group as scene object"
        );
        var item = (JObject?)Modifications(session)["mod-object-mask"];
        Assert(
            item != null
                && (string?)NotNull(item["source"])["path"] == Part
                && (string?)NotNull(item["source"])["structure"] == ChildObjects.Structure
                && (string?)NotNull(item["target"])["structure"] == SceneObjects.Structure,
            "Modification made from part"
        );
        var made = world.At(standalone);
        Assert(
            made != null
                && ReferenceEquals(placed.ResolvedTarget, made)
                && made.Parts.Count == 0
                && Near(world.At(made), AtBryson),
            "Copy stands alone at point"
        );
        Assert(
            world.Building.Parts.Count == parts
                && world.Building.Parts.All(p => p.Group == world.Building)
                && Near(world.At(world.Building), new[] { 1733.0, 9, 1473 }),
            "Group keeps parts and place"
        );
        Assert(
            session.Edit(NotNull(placed.Target), new Placement(new[] { 4500.0, 12, 5400 }, Upright), null).Applied
                && Near(world.At(NotNull(made)), new[] { 4500.0, 12, 5400 }),
            "Copy moves as scene object"
        );
        var again = session.PlaceModObject(NotNull(placed.Target), new Placement(new[] { 2084.0, 12, -288 }, Upright));
        Assert(
            again.Applied
                && NotNull(again.Target).Path == place + "Mask [mod object author:pack mod-object-mask-2]"
                && (string?)NotNull(NotNull(Modifications(session)["mod-object-mask-2"])["source"])["path"] == Part,
            "Re-copied part keeps part source"
        );
        var station = session.PlaceModObject(Id(Station), new Placement(new[] { 3000.0, 12, 100 }, Upright));
        world.World.PartsAt[NotNull(station.Target).Path + "/Mask"] = new List<object>
        {
            NotNull(world.At(NotNull(station.Target).Path)).Parts[0],
        };
        var inner = session.PlaceModObject(
            PartId(NotNull(station.Target).Path + "/Mask"),
            new Placement(new[] { 3100.0, 12, 100 }, Upright),
            null,
            NotNull(station.Target).Path
        );
        Assert(
            inner.Applied
                && NotNull(inner.Target).Path == place + "Mask [mod object author:pack mod-object-mask-4]"
                && (string?)NotNull(NotNull(Modifications(session)["mod-object-mask-4"])["source"])["path"] == Part
                && NotNull((JArray?)NotNull(Modifications(session)["mod-object-mask-4"])["dependsOn"]).Count == 0,
            "Part of mod object copied from map part"
        );
        session.BeginSave();
        session.CompleteNativeSave();
        var next = new Loaded();
        Assert(
            next.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.All(o => o.Applied)
                && next.At(standalone) != null
                && Near(next.At(NotNull(next.At(standalone))), new[] { 4500.0, 12, 5400 })
                && next.Building.Parts.Count == parts,
            "Reload builds part copy beside group"
        );
    }

    static void RemovingAMovedCopiedPartReturnsItToItsPlaceInTheCopy()
    {
        var world = new Loaded();
        var session = Session(world, out _, out _);
        var copy = session.PlaceModObject(Id(Station), new Placement(AtBryson, Upright));
        Assert(copy.Applied, "The copy is placed: " + copy.Error);
        var part = PartId(NotNull(copy.Target).Path + "/Mask");
        var mask = NotNull(world.At(NotNull(copy.Target).Path)).Parts[0];
        world.World.PartsAt[part.Path] = new List<object> { mask };
        var start = NotNull(world.World.ObservePart(mask).Part.Placement).Position.ToArray();
        Assert(Math.Abs(start[0] - 4493) < 0.001, "The copied part stands at its place in the copy: " + start[0]);
        var moved = new[] { start[0] + 10, start[1], start[2] };
        Assert(
            session.Edit(part, new Placement(moved, Upright), null).Applied
                && Near(NotNull(world.World.ObservePart(mask).Part.Placement).Position, moved),
            "Moving the copied part succeeds"
        );
        Assert(
            session.Remove(part).Applied && Near(NotNull(world.World.ObservePart(mask).Part.Placement).Position, start),
            "Removing the move returns the part to its place in the copy"
        );
    }

    sealed class BoardBuilder : IModObjectScene
    {
        readonly FakeBoardWorld world;

        public BoardBuilder(FakeBoardWorld world)
        {
            this.world = world;
        }

        public object Build(TargetIdentity identity, object source, Placement placement, string? markerId)
        {
            if (world.Resolve(identity).Count != 0)
                throw new InvalidOperationException(ModObjects.Taken);
            var from = (FakeBoard)source;
            return world.Add(
                new FakeBoard
                {
                    Scene = identity.Scene,
                    Path = identity.Path,
                    Position = (double[])placement.Position.Clone(),
                    Rotation = (double[])placement.Rotation.Clone(),
                    Masks = from.Masks,
                    Parent = from.Parent,
                }
            );
        }

        public void Remove(object modObject)
        {
            var board = (FakeBoard)modObject;
            world.SetActive(board, false);
            world.Boards.Remove(board);
        }
    }

    static void ALocationSignCopyRebuildsItsGroundMaskWhereItStands()
    {
        const string sign = "World/Signs/Loc: Alarka";
        var at = new[] { 26310.0, 640, 393.8 };
        (FakeBoardWorld, FakeBoard, LocationSigns, PatchEngine) World()
        {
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
        var editor = new NativeMapEditor();
        var store = new Store();
        var session = new PatchEditingSession(engine, editor, store, LoadedMod.PatcherId, "author/pack");
        editor.Session = session;
        var placed = session.PlaceModObject(
            new TargetIdentity(SceneName, sign, LocationSigns.CullerType, LocationSigns.Structure),
            new Placement(at, Upright)
        );
        Assert(
            placed.Applied
                && NotNull(placed.Target).Path == sign + " [mod object author:pack mod-object-loc--alarka]"
                && NotNull(placed.Target).Structure == LocationSigns.Structure,
            "Location sign duplicated"
        );
        var copy = (FakeBoard)NotNull(placed.ResolvedTarget);
        Assert(
            copy != null
                && copy != source
                && Near(copy.Position, at)
                && Near(copy.Sphere, at)
                && copy.Keys.Count == 1
                && copy.Keys.All(k => Near(world.MaskStore[k], at))
                && world.Rebuilds == 1,
            "Copy stands with culling sphere and ground mask at new place"
        );
        Assert(
            source.Keys.SequenceEqual(sourceKeys) && Near(world.MaskStore[sourceKeys[0]], source.Position),
            "Source keeps its ground mask"
        );
        var output = capability.Output(NotNull(copy));
        Assert(
            output.Error == null
                && output.Outstanding.Count != 0
                && !world.PendingTiles.Contains("51,0")
                && world.PendingTiles.Contains("52,0"),
            "Terrain output outstanding at new place"
        );
        world.BuildTiles();
        capability.Poll();
        Assert(capability.Output(NotNull(copy)).Settled, "Rebuilt terrain settles copy output");
        session.BeginSave();
        session.CompleteNativeSave();
        var (next, nextSource, _, nextEngine) = World();
        var result = nextEngine.Apply(NotNull(store.Patch), "author/pack");
        var rebuilt = next.Boards.SingleOrDefault(b => b.Path == NotNull(placed.Target).Path);
        Assert(
            result.Outcomes.Values.All(o => o.Applied)
                && rebuilt != null
                && rebuilt.Keys.All(k => Near(next.MaskStore[k], at))
                && nextSource.Keys.Count == 1,
            "Reload rebuilds copy and mask"
        );
    }

    static void ABridgeCopyStandsFullyBuilt()
    {
        const string bridge = "World/Large Scenery/Bryson/Bridge 1";
        var world = new Loaded();
        var source = new FakeGroup { Position = new[] { 900.0, 4, 300 }, RailBridge = true };
        foreach (var part in source.Parts)
            part.Constructed = true;
        source.Parts[2].Switch = GameSwitch.Progression;
        source.Add(
            new FakePart
            {
                Id = "Deck#4",
                Offset = new[] { 0.0, 1, 0 },
                Constructed = true,
                Switch = GameSwitch.MapFeature,
            }
        );
        world.World.Objects[bridge] = new List<object> { source };
        world.World.SegmentsOf[source] = new[] { "segment-a", "segment-b" };
        world.World.Controller(source.Parts[1], false);
        world.World.Controller(source.Parts[3], false);
        var session = Session(world, out _, out _);
        var placed = session.PlaceModObject(Id(bridge), new Placement(AtBryson, Upright));
        Assert(
            placed.Applied && NotNull(placed.Target).Path == bridge + " [mod object author:pack mod-object-bridge-1]",
            "Rail bridge duplicated"
        );
        var copy = world.At(NotNull(placed.Target).Path);
        Assert(
            copy != null
                && copy.Parts.Count == source.Parts.Count
                && copy.Parts.All(p => p.Active && !p.Constructed)
                && world.World.ConstructionSegments(copy) == null,
            "Copy stands built with all parts active and no construction segments"
        );
        foreach (var part in new[] { source.Parts[0], source.Parts[2] })
            world.World.Controller(part, false);
        world.World.Controller(source.Parts[3], true);
        Assert(
            !source.Parts[0].Active
                && !source.Parts[2].Active
                && source.Parts[3].Active
                && NotNull(copy).Parts.All(p => p.Active),
            "Controller switches only source"
        );
        var disabled = session.Edit(NotNull(placed.Target), null, false);
        Assert(
            disabled.Applied
                && !NotNull(copy).Active
                && source.Active
                && Near(world.At(NotNull(copy)), AtBryson)
                && Near(world.At(source), new[] { 1900.0, 4, 300 }),
            "Copy activity is independent"
        );
        Assert(
            ConstructionSegmentRule.ShownWhenComplete(ConstructionCondition.NoOverlap, 0x40)
                && ConstructionSegmentRule.ShownWhenComplete(ConstructionCondition.Equal, 0)
                && !ConstructionSegmentRule.ShownWhenComplete(ConstructionCondition.Equal, 0x40)
                && !ConstructionSegmentRule.ShownWhenComplete(ConstructionCondition.Other, 0),
            "Complete-track condition matches rule"
        );
    }

    sealed class BridgeBuilder : IModObjectScene
    {
        readonly FakeBridgeWorld world;

        public BridgeBuilder(FakeBridgeWorld world)
        {
            this.world = world;
        }

        public object Build(TargetIdentity identity, object source, Placement placement, string? markerId)
        {
            if (world.Objects.ContainsKey(identity.Path))
                throw new InvalidOperationException(ModObjects.Taken);
            var from = (FakeBridge)source;
            var made = new FakeBridge
            {
                Position = new[] { placement.Position[0] - world.Origin, placement.Position[1], placement.Position[2] },
                Rotation = (double[])placement.Rotation.Clone(),
                Colliders = from
                    .Colliders.Select(c => new FakeCollider
                    {
                        Id = c.Id,
                        Offset = (double[])c.Offset.Clone(),
                        Shape = c.Shape,
                    })
                    .ToList(),
            };
            world.Objects[identity.Path] = new List<object> { made };
            return made;
        }

        public void Remove(object modObject)
        {
            foreach (var pair in world.Objects.Where(p => p.Value.Contains(modObject)).ToArray())
                world.Objects.Remove(pair.Key);
        }
    }

    static void TheElaBridgeIsDuplicated()
    {
        const string ela = "World/Large Scenery/Ela/Ela Bridge";
        var bridges = new FakeBridgeWorld();
        var source = new FakeBridge();
        bridges.Objects[ela] = new List<object> { source };
        var scene = new SceneCapabilities(() => bridges.MapIds, null) { ModObjectWorld = new BridgeBuilder(bridges) };
        scene.Add(new BridgeScene(bridges, Capability.Unchecked));
        var editor = new NativeMapEditor();
        var session = new PatchEditingSession(
            new PatchEngine(scene),
            editor,
            new Store(),
            LoadedMod.PatcherId,
            "author/pack"
        );
        editor.Session = session;
        var identity = new TargetIdentity(SceneName, ela, "Helpers.Culling.RendererCuller", BridgeScene.Structure);
        var placed = session.PlaceModObject(identity, new Placement(AtBryson, Upright));
        Assert(
            placed.Applied
                && NotNull(placed.Target).Path == ela + " [mod object author:pack mod-object-ela-bridge]"
                && NotNull(placed.Target).Structure == BridgeScene.Structure,
            "Ela bridge duplicated"
        );
        var copy = (FakeBridge)NotNull(placed.ResolvedTarget);
        Assert(
            copy != source
                && copy.Active
                && copy.Colliders.Count == source.Colliders.Count
                && Near(new[] { copy.Position[0] + bridges.Origin, copy.Position[1], copy.Position[2] }, AtBryson),
            "Copy holds source colliders at placement"
        );
        Assert(
            session.Edit(NotNull(placed.Target), null, false).Applied
                && !copy.Active
                && source.Active
                && Near(source.Position, new[] { 50.0, 5, 7 }),
            "Family edits apply to copy alone"
        );
    }

    static void ARoadBridgeIsDuplicated()
    {
        const string road = "World/Large Scenery/Almond/Almond Road Bridge";
        var world = new Loaded();
        var source = new FakeGroup { Position = new[] { 600.0, 3, 200 } };
        world.World.Objects[road] = new List<object> { source };
        var placed = Session(world, out _, out _).PlaceModObject(Id(road), new Placement(AtBryson, Upright));
        Assert(
            placed.Applied
                && NotNull(placed.Target).Path == road + " [mod object author:pack mod-object-almond-road-bridge]"
                && Near(world.At(NotNull(world.At(NotNull(placed.Target).Path))), AtBryson)
                && Near(world.At(source), new[] { 1600.0, 3, 200 }),
            "Road bridge copy stands at placement while source stays"
        );
    }

    sealed class PlainScene : Scene, IModObjectScene
    {
        public int Removes;
        public readonly HashSet<object> Owned = new HashSet<object>();
        public bool RejectRelease;

        public override void Release(object target)
        {
            if (!Owned.Contains(target))
                return;
            if (RejectRelease)
                throw new InvalidOperationException("The owned state is still registered");
            Owned.Remove(target);
        }

        public override bool Unsettled(object target) => false;

        public object Build(TargetIdentity identity, object source, Placement placement, string? markerId)
        {
            var from = Objects.Single(p => p.Value.Contains(source)).Key;
            foreach (
                var pair in Objects
                    .Where(p => p.Key == from || p.Key.StartsWith(from + "/", StringComparison.Ordinal))
                    .ToArray()
            )
            {
                var box = (Box)pair.Value[0];
                Objects[string.Concat(identity.Path, pair.Key.AsSpan(from.Length))] = new List<object>
                {
                    new Box { Position = (double[])box.Position.Clone(), Rotation = (double[])box.Rotation.Clone() },
                };
            }
            var made = (Box)Objects[identity.Path][0];
            made.Position = new[] { placement.Position[0] - Origin, placement.Position[1], placement.Position[2] };
            made.Rotation = (double[])placement.Rotation.Clone();
            return made;
        }

        public void Remove(object modObject)
        {
            var path = Objects.Single(p => p.Value.Contains(modObject)).Key;
            foreach (
                var key in Objects
                    .Keys.Where(k => k == path || k.StartsWith(path + "/", StringComparison.Ordinal))
                    .ToArray()
            )
                Objects.Remove(key);
            Removes++;
        }
    }

    static void ARemovedModObjectsOwnedStateIsRetriedOnLoad()
    {
        const string mod = "author/pack",
            source = "Depot";
        var scene = new PlainScene();
        scene.Objects[source] = new List<object> { new Box { Rotation = new[] { 0.0, 0, 0, 1 } } };
        var engine = new PatchEngine(scene);
        var session = new PatchEditingSession(engine, new NativeMapEditor(), new Store(), LoadedMod.PatcherId, mod);
        var placed = session.PlaceModObject(new TargetIdentity("s", source, "c"), new Placement(AtBryson, Upright));
        var built = scene.Objects[NotNull(placed.Target).Path].Single();
        scene.Owned.Add(built);
        scene.RejectRelease = true;
        engine.Apply(Doc(), mod);
        Assert(
            !scene.Objects.ContainsKey(NotNull(placed.Target).Path) && scene.Owned.Contains(built),
            "Removed mod object retains unverified owned state"
        );
        var incomplete = engine.Reenter();
        Assert(incomplete.Failures.Count == 1 && scene.Owned.Contains(built), "Incomplete cleanup retried and kept");
        scene.RejectRelease = false;
        var completed = engine.Reenter();
        Assert(
            completed.Failures.Count == 0 && completed.Released == 1 && !scene.Owned.Contains(built),
            "Next load releases remaining owned state"
        );
    }

    static void RemoveTakesTheModObjectAndItsLaterEdits()
    {
        var scene = new PlainScene { Maps = new[] { "map" } };
        scene.Objects["Depot"] = new List<object>
        {
            new Box { Position = new[] { 1.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } },
        };
        scene.Objects["Depot/Clock"] = new List<object>
        {
            new Box { Position = new[] { 1.0, 5, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } },
        };
        scene.Objects["Other"] = new List<object>
        {
            new Box { Position = new[] { 9.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } },
        };
        var editor = new NativeMapEditor();
        var session = new PatchEditingSession(
            new PatchEngine(scene),
            editor,
            new Store(),
            LoadedMod.PatcherId,
            "author/pack"
        );
        editor.Session = session;
        TargetIdentity At(string path) => new TargetIdentity("s", path, "c");
        var placed = session.PlaceModObject(At("Depot"), new Placement(new[] { 400.0, 2, 3 }, new[] { 0.0, 0, 0, 1 }));
        var made = placed.Target?.Path;
        Assert(
            placed.Applied && made == ModObjects.Path("Depot", "author/pack", "mod-object-depot"),
            "Depot duplicated"
        );
        Assert(
            session
                .Edit(At(made + "/Clock"), new Placement(new[] { 401.0, 6, 3 }, new[] { 0.0, 0, 0, 1 }), null)
                .Applied && session.Edit(At("Other"), null, false).Applied,
            "Child and sibling edits apply"
        );
        var clock = Modifications(session)
            .Properties()
            .Single(p => (string?)NotNull(p.Value["target"])["path"] == made + "/Clock");
        Assert(
            NotNull((JArray?)clock.Value["dependsOn"]).Select(d => (string?)d).SequenceEqual(DepotKeyOnly),
            "Child edit depends on mod object"
        );
        var reload = new PlainScene { Maps = new[] { "map" } };
        foreach (var path in new[] { "Depot", "Depot/Clock", "Other" })
            reload.Objects[path] = new List<object>
            {
                new Box { Position = new[] { 1.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } },
            };
        var loaded = new PatchEngine(reload).Apply(NotNull(session.ScenePatchFileText), "author/pack");
        Assert(
            loaded.Outcomes.Values.All(o => o.Applied) && ((Box)reload.Objects[made + "/Clock"][0]).Position[1] == 6,
            "Load builds mod object then applies child edit"
        );
        var removed = session.Remove(At(NotNull(made)));
        Assert(
            removed.Applied
                && scene.Removes == 1
                && !scene.Objects.ContainsKey(NotNull(made))
                && !scene.Objects.ContainsKey(made + "/Clock"),
            "Remove removes mod object and child"
        );
        Assert(
            Modifications(session).Count == 1
                && (string?)NotNull(Modifications(session).Properties().Single().Value["target"])["path"] == "Other",
            "Sibling modification stays"
        );
        Assert(
            ((Box)scene.Objects["Depot"][0]).Position[0] == 1
                && ((Box)scene.Objects["Depot/Clock"][0]).Position[1] == 5,
            "Source stays unchanged"
        );
        editor.Undo();
        Assert(
            Modifications(session).Count == 3
                && scene.Objects.ContainsKey(NotNull(made))
                && ((Box)scene.Objects[made + "/Clock"][0]).Position[1] == 6
                && session.IncompleteOperation == null,
            "Undo restores mod object and child edit"
        );
        editor.Redo();
        Assert(
            Modifications(session).Count == 1 && !scene.Objects.ContainsKey(NotNull(made)),
            "Redo removes them again"
        );
    }

    static void RemovingACopyRespectsOutsideDependents()
    {
        const string Shed = "shed-off";
        static TargetIdentity At(string path) => new TargetIdentity("s", path, "c");
        static Box BoxAt(double x, double y) =>
            new Box { Position = new[] { x, y, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } };
        static PlainScene World()
        {
            var world = new PlainScene { Maps = new[] { "map" } };
            world.Objects["Depot"] = new List<object> { BoxAt(1, 2) };
            world.Objects["Depot/Clock"] = new List<object> { BoxAt(1, 5) };
            world.Objects["Other"] = new List<object> { BoxAt(9, 2) };
            world.Objects["Shed"] = new List<object> { BoxAt(12, 2) };
            return world;
        }
        static bool Active(PlainScene world, string path) => ((Box)world.Objects[path][0]).Active;
        static bool Edited(PlainScene world, string copyPath) =>
            world.Objects.ContainsKey(copyPath)
            && ((Box)world.Objects[copyPath + "/Clock"][0]).Position[1] == 6
            && !Active(world, "Other");
        static bool Removed(PlainScene world, string copyPath) =>
            !world.Objects.ContainsKey(copyPath)
            && !world.Objects.ContainsKey(copyPath + "/Clock")
            && Active(world, "Other");
        var authorStore = new Store();
        var authorEditor = new NativeMapEditor();
        var authoring = new PatchEditingSession(
            new PatchEngine(World()),
            authorEditor,
            authorStore,
            LoadedMod.PatcherId,
            "author/pack"
        );
        authorEditor.Session = authoring;
        var made = NotNull(
            authoring.PlaceModObject(At("Depot"), new Placement(new[] { 400.0, 2, 3 }, new[] { 0.0, 0, 0, 1 })).Target
        ).Path;
        Assert(
            authoring
                .Edit(At(made + "/Clock"), new Placement(new[] { 401.0, 6, 3 }, new[] { 0.0, 0, 0, 1 }), null)
                .Applied
                && authoring.Edit(At("Other"), null, false).Applied
                && authorEditor.Save() == null,
            "The copy, its part edit and an outside edit are saved"
        );
        string KeyOf(string path) =>
            Modifications(authoring).Properties().Single(p => (string?)NotNull(p.Value["target"])["path"] == path).Name;
        var copy = KeyOf(made);
        var clock = KeyOf(made + "/Clock");
        var outside = KeyOf("Other");
        var pathOf = new Dictionary<string, string> { [outside] = "Other", [Shed] = "Shed" };
        string[] None = Array.Empty<string>(),
            Copy =  { copy },
            Clock =  { clock },
            OtherOnly =  { outside };
        var rows = new (
            string Line,
            bool RemoveAll,
            string[] OtherNames,
            string[]? ClockNames,
            string[]? ShedNames,
            string[] Blockers
        )[]
        {
            ("Remove modification while an outside entry names a part edit", false, Clock, null, null, OtherOnly),
            ("Remove modification while an outside entry names the copy", false, Copy, null, null, OtherOnly),
            (
                "Remove modification while one outside entry names the copy and another names the part edit",
                false,
                Copy,
                null,
                Clock,
                new[] { outside, Shed }
            ),
            ("Remove all with an outside entry that names a part edit", true, Clock, null, null, None),
            ("Remove all with an outside entry that names the copy", true, Copy, null, null, None),
            (
                "Remove all with an outside entry that names a part edit that does not name the copy",
                true,
                Clock,
                None,
                null,
                None
            ),
        };
        foreach (var (line, removeAll, otherNames, clockNames, shedNames, blockers) in rows)
        {
            var file = JObject.Parse(NotNull(authorStore.Patch));
            var entries = NotNull((JObject?)file["modifications"]);
            NotNull((JObject?)entries[outside])["dependsOn"] = new JArray(otherNames.Cast<object>().ToArray());
            if (clockNames != null)
                NotNull((JObject?)entries[clock])["dependsOn"] = new JArray(clockNames.Cast<object>().ToArray());
            if (shedNames != null)
                entries[Shed] = new JObject
                {
                    ["target"] = new JObject
                    {
                        ["scene"] = "s",
                        ["path"] = "Shed",
                        ["component"] = "c",
                    },
                    ["active"] = false,
                    ["dependsOn"] = new JArray(shedNames.Cast<object>().ToArray()),
                };
            var text = file.ToString();
            var scene = World();
            var engine = new PatchEngine(scene);
            Assert(
                engine.Apply(text, "author/pack").Outcomes.Values.All(o => o.Applied),
                line + ": the file applies on load"
            );
            var store = new Store { Patch = text };
            var history = new NativeMapEditor();
            var session = new PatchEditingSession(engine, history, store, LoadedMod.PatcherId, "author/pack");
            history.Session = session;
            bool Steps(int undo, int redo) =>
                history.UndoGroups.Count == undo
                && history.RedoGroups.Count == redo
                && session.IncompleteOperation == null;
            void SavedFileReloads(string when, bool edited)
            {
                Assert(history.Save() == null, line + ": Save " + when);
                var again = World();
                var reloaded = new PatchEngine(again).Apply(NotNull(store.Patch), "author/pack");
                Assert(
                    reloaded.Outcomes.Values.All(o => o.Applied)
                        && reloaded.Outcomes.Count == (edited ? 3 : 0)
                        && (edited ? Edited(again, made) : Removed(again, made)),
                    line + ": the file saved " + when + " applies on reload"
                );
            }
            Outcome Removal() =>
                removeAll
                    ? session.RemoveAll(EmptyFileChoice.Keep, ShownFile.Version(session))
                    : session.Remove(At(made));
            if (blockers.Length == 0)
            {
                var removed = Removal();
                Assert(
                    removed.Applied && session.ModificationCount == 0 && Removed(scene, made) && Steps(1, 0),
                    line + ": one step removes the copy, its part edit and the other entry: " + removed.Error
                );
                history.Undo();
                Assert(
                    session.ModificationCount == 3 && Edited(scene, made) && Steps(0, 1),
                    line + ": Undo restores and applies all three entries"
                );
                SavedFileReloads("after Undo", edited: true);
                history.Redo();
                Assert(
                    history.Refusal == null && session.ModificationCount == 0 && Removed(scene, made) && Steps(1, 0),
                    line + ": Redo removes all three again"
                );
                SavedFileReloads("after Redo", edited: false);
                continue;
            }
            var before = session.ScenePatchFileText;
            var count = session.ModificationCount;
            var refused = Removal();
            Assert(
                !refused.Applied && refused.Error != null && blockers.All(refused.Error.Contains),
                line + ": the removal is refused and names every outside dependent: " + refused.Error
            );
            Assert(
                ScenePatchFile.SameContent(session.ScenePatchFileText, before)
                    && session.ModificationCount == count
                    && Edited(scene, made)
                    && (shedNames == null || !Active(scene, "Shed"))
                    && Steps(0, 0),
                line + ": the refusal changes neither the file, the world nor the history"
            );
            foreach (var blocker in blockers)
                Assert(session.Remove(At(pathOf[blocker])).Applied, line + ": dependent " + blocker + " is removed");
            var retried = Removal();
            Assert(
                retried.Applied
                    && session.ModificationCount == 0
                    && Removed(scene, made)
                    && session.IncompleteOperation == null,
                line + ": the removal applies once nothing outside names the removed entries: " + retried.Error
            );
        }
    }

    static void OutsideChangesReachACopyWithItsParts()
    {
        const string mod = "author/pack",
            key = "mod-object-depot";
        var made = ModObjects.Path("Depot", mod, key);
        static string Entry(string id, string path, double x, string extra = "", string deps = "") =>
            "\""
            + id
            + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
            + path
            + "\",\"component\":\"c\"},\"placement\":"
            + FixedPlacement(new[] { x, 6, 3 }, "[0,0,0,1]")
            + extra
            + ",\"dependsOn\":["
            + deps
            + "]}";
        static string From(string source) =>
            ",\"source\":{\"scene\":\"s\",\"path\":\"" + source + "\",\"component\":\"c\"}";
        var copy = Entry(key, made, 400, From("Depot"));
        var clock = Entry("clock", made + "/Clock", 401, deps: "\"" + key + "\"");
        var other = Entry("other", "Other", 150);
        var sourceless = Entry("mod-object-gone", ModObjects.Path("Gone", mod, "mod-object-gone"), 300, From("Gone"));
        foreach (
            var (before, after, fails, clockAt, notApplied) in new (string, string, bool, double?, string?)[]
            {
                (Doc(), Doc(copy, clock), false, 401, null),
                (Doc(copy, clock), Doc(), false, null, null),
                (Doc(copy, clock), Doc(other), true, 401, null),
                (Doc(copy), Doc(clock, other), false, null, "clock"),
                (Doc(), Doc(sourceless, other), false, null, "mod-object-gone"),
            }
        )
        {
            var scene = new PlainScene { Maps = new[] { "map" } };
            foreach (var path in new[] { "Depot", "Depot/Clock", "Other" })
                scene.Objects[path] = new List<object>
                {
                    new Box { Position = new[] { 1.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } },
                };
            var engine = new PatchEngine(scene);
            engine.Apply(before, mod);
            var store = new Store { Patch = before };
            var session = new PatchEditingSession(engine, new NativeMapEditor(), store, LoadedMod.PatcherId, mod);
            store.Patch = after;
            session.CheckFileVersion();
            Assert(session.OpenImport().Applied, "Overview opens");
            if (fails)
                scene.FailingTarget = scene.Objects["Other"][0];
            var result = session.ApplyImport();
            scene.FailingTarget = null;
            var part = scene.Objects.TryGetValue(made + "/Clock", out var found) ? (Box)found.Single() : null;
            Assert(
                result.Applied == !fails && part?.X + scene.Origin == clockAt,
                "The part edit matches the accepted file: " + result.Error
            );
            if (result.Applied)
                Assert(
                    NotNull(session.LastImport).NotApplied.Select(entry => entry.Key).SingleOrDefault() == notApplied
                        && NotNull(session.LastImport).Changes
                            == NotNull(JObject.Parse(after)["modifications"])
                                .Concat(NotNull(JObject.Parse(before)["modifications"]))
                                .Count() - (notApplied == null ? 0 : 1),
                    "Import counts what it applied"
                );
        }
    }

    static void ACopyFollowsAChangedModId()
    {
        const string before = "author/old-name",
            after = "author/new-name",
            key = "mod-object-depot";
        static string Entry(string id, string path, double x, string extra) =>
            "\""
            + id
            + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
            + path
            + "\",\"component\":\"c\"},\"placement\":"
            + FixedPlacement(new[] { x, 6, 3 }, "[0,0,0,1]")
            + extra
            + "}";
        static string From(string path) =>
            ",\"source\":{\"scene\":\"s\",\"path\":\"" + path + "\",\"component\":\"c\"},\"dependsOn\":[]";
        var made = ModObjects.Path("Depot", before, key);
        var text = Doc(
            Entry(key, made, 400, From("Depot")),
            Entry("clock", made + "/Clock", 401, ",\"dependsOn\":[\"" + key + "\"]")
        );
        foreach (var replaced in new[] { false, true })
        {
            var scene = new PlainScene { Maps = new[] { "map" } };
            foreach (var path in new[] { "Depot", "Depot/Clock" })
                scene.Objects[path] = new List<object>
                {
                    new Box { Position = new[] { 1.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } },
                };
            var outcomes = new PatchEngine(scene)
                .Apply(replaced ? text.Replace("author:old-name", "author:new-name") : text, after)
                .Outcomes;
            Assert(
                outcomes[key].Applied == replaced
                    && outcomes["clock"].Applied == replaced
                    && (
                        replaced
                        || NotNull(outcomes[key].Error).Contains(before)
                            && NotNull(outcomes[key].Error).Contains(after)
                            && NotNull(outcomes[key].Error).Contains("author:old-name")
                            && NotNull(outcomes[key].Error).Contains("author:new-name")
                    ),
                "Replacing the old mod ID in the paths restores the copy and its part: " + outcomes[key].Error
            );
        }
    }

    static void HistoryRefusesToRemoveACopyThatAnImportedPartEditNeeds()
    {
        const string Bench = "bench-off";
        static TargetIdentity At(string path) => new TargetIdentity("s", path, "c");
        static void Parts(PlainScene scene)
        {
            scene.Objects["Depot"] = new List<object>
            {
                new Box { Position = new[] { 1.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } },
            };
            scene.Objects["Depot/Clock"] = new List<object>
            {
                new Box { Position = new[] { 1.0, 5, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } },
            };
            scene.Objects["Depot/Bench"] = new List<object>
            {
                new Box { Position = new[] { 2.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } },
            };
        }
        foreach (
            var (line, redo, replaceClock) in new (string Line, bool Redo, bool ReplaceClock)[]
            {
                ("Undo of the placement", false, false),
                ("Redo of the removal with its recorded part edit", true, false),
                ("Redo after Import replaced a recorded part edit under the same key", true, true),
            }
        )
        {
            var scene = new PlainScene { Maps = new[] { "map" } };
            Parts(scene);
            var store = new Store();
            var history = new NativeMapEditor();
            var session = new PatchEditingSession(
                new PatchEngine(scene),
                history,
                store,
                LoadedMod.PatcherId,
                "author/pack"
            );
            history.Session = session;
            var made = NotNull(
                session.PlaceModObject(At("Depot"), new Placement(new[] { 400.0, 2, 3 }, new[] { 0.0, 0, 0, 1 })).Target
            ).Path;
            if (redo)
            {
                Assert(
                    session
                        .Edit(At(made + "/Clock"), new Placement(new[] { 401.0, 6, 3 }, new[] { 0.0, 0, 0, 1 }), null)
                        .Applied && session.Remove(At(made)).Applied,
                    line + ": part edit and removal"
                );
                history.Undo();
                Assert(Modifications(session).Count == 2, line + ": Undo restores the copy and its part edit");
            }
            Assert(history.Save() == null, line + ": the copy is saved");
            var blocker = replaceClock
                ? Modifications(session)
                    .Properties()
                    .Single(p => (string?)NotNull(p.Value["target"])["path"] == made + "/Clock")
                    .Name
                : Bench;
            var part = made + (replaceClock ? "/Clock" : "/Bench");
            bool PartChanged(PlainScene world) =>
                replaceClock ? ((Box)world.Objects[part][0]).Position[1] == 7 : !((Box)world.Objects[part][0]).Active;
            void ImportPart(string what, bool present)
            {
                var outside = JObject.Parse(NotNull(store.Patch));
                var entries = NotNull((JObject?)outside["modifications"]);
                if (!present)
                    entries.Remove(blocker);
                else if (replaceClock)
                    NotNull(NotNull(NotNull((JObject?)entries[blocker])["placement"])["position"])[1] = 7.0;
                else
                    entries[Bench] = new JObject
                    {
                        ["target"] = new JObject
                        {
                            ["scene"] = "s",
                            ["path"] = part,
                            ["component"] = "c",
                        },
                        ["active"] = false,
                        ["dependsOn"] = new JArray(DepotKeyOnly.Cast<object>().ToArray()),
                    };
                store.Patch = outside.ToString();
                session.CheckFileVersion();
                Assert(session.OpenImport().Applied, line + ": " + what + " opens");
                var conflicts = NotNull(session.Import).Conflicts;
                Assert(
                    conflicts.Count == (replaceClock && present ? 1 : 0),
                    line + ": " + what + " conflicts only where the part edit has history steps"
                );
                foreach (var conflict in conflicts)
                    session.ChooseImportVersion(conflict.Number, useFile: true);
                Assert(session.ApplyImport().Applied, line + ": " + what);
            }
            void Step()
            {
                if (redo)
                    history.Redo();
                else
                    history.Undo();
            }
            ImportPart(
                replaceClock
                    ? "Import replaces the recorded part edit with the file version"
                    : "Import adds an edit to a part of the copy",
                present: true
            );
            Assert(PartChanged(scene), line + ": the imported part edit applies");
            var text = session.ScenePatchFileText;
            var undoSteps = history.UndoGroups.Count;
            var redoSteps = history.RedoGroups.Count;
            Step();
            Assert(
                history.Refusal != null
                    && history.Refusal.Contains(blocker)
                    && history.UndoGroups.Count == undoSteps
                    && history.RedoGroups.Count == redoSteps,
                line + ": the step is refused, names the imported part edit and stays in place"
            );
            Assert(
                ScenePatchFile.SameContent(session.ScenePatchFileText, text)
                    && session.IncompleteOperation == null
                    && scene.Objects.ContainsKey(made)
                    && PartChanged(scene),
                line + ": the refused step changes neither the file nor the world"
            );
            Assert(
                history.Save() == null && ScenePatchFile.SameContent(store.Patch, text),
                line + ": Save after the refusal keeps the part edit"
            );
            var reload = new PlainScene { Maps = new[] { "map" } };
            Parts(reload);
            Assert(
                new PatchEngine(reload).Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.All(o => o.Applied)
                    && PartChanged(reload),
                line + ": the saved file applies on reload with the imported part edit"
            );
            ImportPart("Import removes the part edit", present: false);
            Step();
            Assert(
                history.Refusal == null
                    && Modifications(session).Count == 0
                    && !scene.Objects.ContainsKey(made)
                    && session.IncompleteOperation == null,
                line + ": the step removes the copy once nothing below it remains"
            );
        }
    }

    static void AMovedStationKeepsItsKeyAndTarget()
    {
        var map = new BaseMapFixture();
        var destination = map.Objects.Single(o => o.TopSceneObject && o.Name == "Nantahala Station");
        var world = new Loaded();
        var session = Session(world, out var store, out _);
        var placed = session.PlaceModObject(
            Id(Station),
            new Placement(new[] { destination.At[0], 12, destination.At[1] }, Upright)
        );
        Assert(placed.Applied, "The station is placed: " + placed.Error);
        var identity = NotNull(NotNull(Modifications(session)[Key])["target"]).DeepClone();
        var moved = session.Edit(NotNull(placed.Target), new Placement(AtBryson, Upright), null);
        Assert(
            moved.Applied && Near(world.At(NotNull(world.ModObject)), AtBryson),
            "The station moves: " + moved.Error
        );
        Assert(
            Modifications(session).Count == 1
                && JToken.DeepEquals(identity, NotNull(Modifications(session)[Key])["target"]),
            "Moving preserves the scene patch file's modification key and target"
        );
        session.BeginSave();
        session.CompleteNativeSave();
        var reloaded = new Loaded();
        var rebuilt = reloaded.Engine.Apply(NotNull(store.Patch), "author/pack");
        Assert(
            rebuilt.Outcomes[Key].Applied && Near(reloaded.At(NotNull(reloaded.ModObject)), AtBryson),
            "The saved scene patch file rebuilds the moved station where it stands"
        );
    }

    static void PlacedModObjectsKeepTheirNumbers()
    {
        var scene = new PlainScene { Maps = new[] { "map" } };
        foreach (var path in new[] { "Depot", "Shed" })
            scene.Objects[path] = new List<object>
            {
                new Box { Position = new[] { 1.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } },
            };
        var editor = new NativeMapEditor();
        var keySession = new PatchEditingSession(
            new PatchEngine(scene),
            editor,
            new Store(),
            LoadedMod.PatcherId,
            "author/pack"
        );
        editor.Session = keySession;
        TargetIdentity At(string path) => new TargetIdentity("s", path, "c");
        string PlaceKey(string path)
        {
            var outcome = keySession.PlaceModObject(
                At(path),
                new Placement(new[] { 400.0 + scene.Objects.Count, 2, 3 }, new[] { 0.0, 0, 0, 1 })
            );
            Assert(outcome.Applied, "The session places a mod object: " + outcome.Error);
            return NotNull(outcome.Target)
                .Path.Substring(NotNull(outcome.Target).Path.LastIndexOf(' ') + 1)
                .TrimEnd(']');
        }
        var keys = new[] { PlaceKey("Depot"), PlaceKey("Shed"), PlaceKey("Depot") };
        Assert(
            keys.SequenceEqual(new[] { "mod-object-depot", "mod-object-shed-2", "mod-object-depot-3" }),
            "Each placement takes a sequence above every mod object key"
        );
        Assert(
            keySession.Remove(At(ModObjects.Path("Shed", "author/pack", keys[1]))).Applied
                && PlaceKey("Shed") == "mod-object-shed-4",
            "A removal frees no sequence for the next placement"
        );
    }

    static void CanonicalSaveOrdersAModObject()
    {
        var world = new Loaded();
        var session = Session(world, out var store, out _);
        session.PlaceModObject(Id(Station), new Placement(AtBryson, Upright));
        session.BeginSave();
        session.CompleteNativeSave();
        var item = NotNull((JObject?)NotNull(NotNull(JObject.Parse(NotNull(store.Patch))["modifications"])[Key]));
        Assert(
            item.Properties().Select(p => p.Name).SequenceEqual(ModObjectMemberOrder),
            "The members stand in the canonical order: " + String.Join(", ", item.Properties().Select(p => p.Name))
        );
        Assert(
            NotNull((JObject?)item["source"]).Properties().Select(p => p.Name).SequenceEqual(TargetMemberOrder),
            "The source is written as a target is"
        );
        Assert(
            session.MinimumPatcherVersion == ModObjects.RequiredVersion,
            "A mod object needs the patcher version that builds it: " + session.MinimumPatcherVersion
        );
    }

    sealed class DroppingScene : Scene, IModObjectScene
    {
        public readonly List<string> RemovedPaths = new List<string>();
        readonly Dictionary<object, string> pathsByObject = new Dictionary<object, string>();
        public bool ThrowOnRemove;

        public object Build(TargetIdentity identity, object source, Placement placement, string? markerId)
        {
            var box = new Box
            {
                Position = new[] { placement.Position[0] - Origin, placement.Position[1], placement.Position[2] },
                Rotation = (double[])placement.Rotation.Clone(),
            };
            Objects[identity.Path] = new List<object> { box };
            pathsByObject[box] = identity.Path;
            return box;
        }

        public void Remove(object modObject)
        {
            if (pathsByObject.TryGetValue(modObject, out var path))
                RemovedPaths.Add(path);
            if (ThrowOnRemove)
                throw new InvalidOperationException("remove failed");
            if (path != null)
                Objects.Remove(path);
        }
    }

    static void ADroppedModObjectIsRemovedWithoutAbortingTheLoad()
    {
        static string Fixed(string id, string path, double x) =>
            "\""
            + id
            + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
            + path
            + "\",\"component\":\"c\"},\"placement\":{\"mode\":\"fixed\",\"position\":["
            + x
            + ",2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}";
        static string Copy(string id, string made, double x) =>
            "\""
            + id
            + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
            + made
            + "\",\"component\":\"c\"},\"source\":{\"scene\":\"s\",\"path\":\"a\",\"component\":\"c\"},"
            + "\"placement\":{\"mode\":\"fixed\",\"position\":["
            + x
            + ",2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}";
        var made = ModObjects.Path("a", "pack", "mod-object-a");
        var scene = new DroppingScene { Origin = 0 };
        var source = new Box { Position = new[] { 1.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } };
        scene.Objects["a"] = new List<object> { source };
        var engine = new PatchEngine(scene);
        Assert(
            engine.Apply(Doc(Copy("mod-object-a", made, 10)), "pack").Outcomes["mod-object-a"].Applied
                && scene.Objects.ContainsKey(made),
            "The mod object is built"
        );
        var sourceDropped = engine.Apply(Doc(Fixed("mod-object-a", "a", 55)), "pack");
        Assert(
            sourceDropped.Outcomes["mod-object-a"].Applied
                && scene.RemovedPaths.SequenceEqual(new[] { made })
                && !scene.Objects.ContainsKey(made)
                && source.X == 55,
            "Dropping the source member while keeping the modification key removes the old mod object"
        );

        scene.RemovedPaths.Clear();
        Assert(
            engine.Apply(Doc(Copy("mod-object-a", made, 10)), "pack").Outcomes["mod-object-a"].Applied
                && scene.Objects.ContainsKey(made),
            "The mod object is built again"
        );
        scene.ThrowOnRemove = true;
        var isolated = engine.Apply(Doc(Fixed("other", "a", 77)), "pack");
        Assert(
            isolated.Error == null
                && isolated.Outcomes["other"].Applied
                && source.X == 77
                && scene.RemovedPaths.SequenceEqual(new[] { made }),
            "A failing removal of a dropped mod object does not abort the load"
        );
    }
}
