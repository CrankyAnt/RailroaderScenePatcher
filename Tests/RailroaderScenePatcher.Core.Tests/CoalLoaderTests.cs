// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// The Robinson Gap Mine Coal Loader is a decorative scene object with child objects under Other, like the other Robinson Gap Mine
// groups. In Railroader 0.6.3 the base map loads Robinson Gap coal by teleport between the spans of its industry (a
// TeleportLoadingIndustry in Map.json), not at the loader, so moving the loader does not move loading, and the patcher
// promises no loading function for it. The controlled hierarchy is the recorded Railroader 0.6.3 scene
// (Records/InventoryLedger/level4_mb_rows.json, Records/InventoryCoverage/renderer_coverage.csv): the car loader
// (RollingStock.CarContentSwapper) and its key-value objects stand on the top scene object; a simple culler on Model holds
// MineLoader, whose KeyValueBoolAnimator animates it and its 15 renderers, and Spotlight Outdoor.
static class CoalLoaderTests {
    internal const string Loader = "World/Large Scenery/Robinson Gap Mine/Coal Loader";
    static readonly string[] MineLoaderRenderers = { "Chute", "Cube", "Cube.001", "Cube.002", "Cube.003", "Cube.004", "Cube.005", "Cube.006", "Cube.007", "Cube.008",
        "Post", "Post.001", "Post.002", "Post.003", "Post.004" };
    internal static Node World() => new Node("World", Node.Scenery(new Node("Robinson Gap Mine",
        new Node("Coal Loader",
            new Node("Model",
                new Node("MineLoader", MineLoaderRenderers.Select(name => new Node(name).Solid()).ToArray()).With("UnityEngine.Animator", "RollingStock.Controls.KeyValueBoolAnimator"),
                new Node("Spotlight Outdoor").With("UnityEngine.Light", "Effects.NightLightController", "UnityEngine.Rendering.Universal.UniversalAdditionalLightData").Solid()).With(SceneObjectRules.SimpleCuller))
            .With("RollingStock.CarContentSwapper", "KeyValue.Runtime.KeyValueObject", "RollingStock.Controls.GlobalKeyValueObject"),
        new Node("Mine Office").Solid())));
    // A listed group beside the loader at Robinson Gap Mine.
    internal const string Neighbour = "World/Large Scenery/Robinson Gap Mine/Mine Office";
    const string Light = Loader + "/Model/Spotlight Outdoor", MineLoader = Loader + "/Model/MineLoader", Chute = MineLoader + "/Chute";
    // The word of the removed refusal; no outcome for the loader may carry it.
    const string CarLoaderWord = "car loader";

    public static void Run() {
        TheLoaderGroupIsListedUnderOther();
        TheObjectTabShowsTheDecorativeText();
        TheLoaderAndItsPartsTakeModifications();
        EditingHistorySaveAndRemoval();
        FileVersionsWithLoaderModificationsAreUsed();
        AnimatorsStayNoParts();
        TheMineLoaderGoesWithTheGroup();
        Console.WriteLine("PASS: coal loader");
    }

    // The loader group is listed under Industry building, as a loader that fills cars is, with the Mine Office beside
    // it, and its parts follow the part rule as in any other group.
    static void TheLoaderGroupIsListedUnderOther() {
        var verdicts = SceneObjectRules.Classify(World());
        var group = verdicts.SingleOrDefault(v => v.Path == Loader);
        var office = verdicts.SingleOrDefault(v => v.Path == Neighbour);
        Assert(group?.Disposition == GroupDisposition.Group && group.Reason == null && group.Category == SceneObjectCategories.IndustryBuilding && group.Subcategory == null,
            "The loader group is listed under Industry building: " + group?.Disposition + " " + group?.Reason + " " + group?.Category);
        Assert(office?.Disposition == GroupDisposition.Group && office.Category == group.Category, "The loader stands where the other Robinson Gap Mine groups stand: " + office?.Category);
        Assert(!verdicts.Any(v => v.Disposition == GroupDisposition.InspectionOnly), "Nothing of the loader stands in the Inspection only group");
        Assert(!SceneObjectRules.Exclusions.Any(e => e.Component == "RollingStock.CarContentSwapper"), "No inspection-only exclusion names the car loader");
        var parts = SceneObjectRules.Parts(verdicts).Where(p => p.GroupPath == Loader).ToDictionary(p => p.Path, p => p);
        Assert(parts[Light].Disposition == PartDisposition.Part && parts[Loader + "/Model"].Reason == SceneObjectRules.CullerOnlyChildren
            && parts[Loader + "/Model/MineLoader"].Reason == SceneObjectRules.AnimatedParts && parts[Chute].Reason == SceneObjectRules.AnimatedParts,
            "The part rule decides the loader's objects as in any group: " + String.Join("; ", parts.Values.Select(p => p.Path + " " + p.Disposition + " " + p.Reason)));
        // A car loader elsewhere keeps no group out either.
        var elsewhere = SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Town", new Node("Tipple", new Node("Chute").With("RollingStock.CarContentSwapper").Solid())))))
            .Single(v => v.Path == "World/Large Scenery/Town/Tipple");
        Assert(elsewhere.Disposition == GroupDisposition.Group && elsewhere.Reason == null, "A car loader deeper in a group keeps it listed: " + elsewhere.Disposition + " " + elsewhere.Reason);
    }

    // The Object tab shows the decorative Use in the game text of a group without a function of its own, for the group and for its part.
    static void TheObjectTabShowsTheDecorativeText() {
        var group = CommandBand.UseInGame(false, SceneObjectCategories.Unclassified, null, new string[0]);
        var part = CommandBand.UseInGame(true, SceneObjectCategories.Unclassified, null, new string[0]);
        Assert(group == CommandBand.Decorative && part == CommandBand.PartDecorative, "The decorative texts: " + group + " | " + part);
        Assert(group.IndexOf(CarLoaderWord, StringComparison.OrdinalIgnoreCase) < 0 && part.IndexOf(CarLoaderWord, StringComparison.OrdinalIgnoreCase) < 0, "No car loader reason");
    }

    // The loader, with its light and its animated chute, and a listed group beside it, as the group and part capabilities
    // see them. The game's adapter finds every loaded object at a path (BoardScene.LoadedAt); the part rule's verdicts
    // decide which of them resolve.
    const string SceneName = "BushnellWhittier-MapManager";
    static readonly double[] Home = { 317.85, 602.86, 2188.55 }, LightOffset = { 2.0, 8, 0 }, MineOffset = { 1.5, 4, -2 }, ChuteOffset = { 0.0, 3, 1 },
        MineRotation = { 0, 0.2588190451, 0, 0.9659258263 };
    sealed class LoaderWorld {
        public readonly FakeGroupWorld World = new FakeGroupWorld();
        public readonly FakeGroup Group = new FakeGroup { Parts = new List<FakePart>(), Cullers = new List<FakeCuller>(), RootCulling = null };
        public readonly FakeGroup Office = new FakeGroup { Parts = new List<FakePart>(), Cullers = new List<FakeCuller>(), RootCulling = null };
        // Model, the empty container whose simple culler shows it while the camera is near, is left out: the offsets of
        // its children stand for their place relative to the root. MineLoader is empty, and the game animates it and
        // everything below it.
        public readonly FakePart Mine, Spotlight, ChutePart;
        public readonly PatchEngine Engine;
        public LoaderWorld() {
            Group.Position = (double[])Home.Clone();
            Spotlight = Group.Add(new FakePart { Id = "Spotlight Outdoor#1", Offset = (double[])LightOffset.Clone() });
            Mine = Group.Add(new FakePart { Id = "MineLoader#3", Offset = (double[])MineOffset.Clone(), Rotation = (double[])MineRotation.Clone(), Animated = true, Empty = true });
            ChutePart = Group.Add(new FakePart { Id = "Chute#2", Offset = (double[])ChuteOffset.Clone(), Parent = Mine, Animated = true });
            Office.Position = new[] { 340.0, 602.86, 2190.0 };
            var verdicts = SceneObjectRules.Classify(CoalLoaderTests.World());
            World.GroupVerdicts = verdicts.ToDictionary(v => v.Path, v => v);
            World.Verdicts = SceneObjectRules.Parts(verdicts).ToDictionary(v => v.Path, v => v);
            World.Objects[Loader] = new List<object> { Group };
            World.Objects[Neighbour] = new List<object> { Office };
            World.PartsAt[Light] = new List<object> { Spotlight };
            World.PartsAt[MineLoader] = new List<object> { Mine };
            World.PartsAt[Chute] = new List<object> { ChutePart };
            World.SetActive(Group, true); World.SetActive(Office, true); World.Mutations = 0;
            var holds = new PartHolds();
            var scene = new SceneCapabilities(() => World.Maps, null);
            scene.Add(new SceneObjects(World, holds: holds)); scene.Add(new ChildObjects(World, holds));
            Engine = new PatchEngine(scene);
        }
        public bool MineUnmoved => Near(Mine.Offset, MineOffset) && Near(Mine.Rotation, MineRotation) && Near(ChutePart.Offset, ChuteOffset);
        public bool LoaderUnedited => Near(Group.Position, Home) && Near(Spotlight.Offset, LightOffset) && MineUnmoved
            && Group.Active && Spotlight.Active && Mine.Active && ChutePart.Active;
        public string State => "group " + String.Join(",", Group.Position) + " active " + Group.Active + ", light " + String.Join(",", Spotlight.Offset)
            + ", mine loader " + String.Join(",", Mine.Offset) + " rotation " + String.Join(",", Mine.Rotation) + " active " + Mine.Active + " in hierarchy " + InHierarchy(Mine)
            + ", chute " + String.Join(",", ChutePart.Offset);
    }
    static bool InHierarchy(FakePart part) { for (var p = part; p != null; p = p.Parent) if (!p.Active) return false; return part.Group.Active; }
    static string Mod(string id, string path, string structure, double x, bool? active = null) =>
        SceneMod(id, SceneName, path, "UnityEngine.Transform", structure, new[] { x, 602.86, 2178.55 }, active: active);
    static bool NoCarLoaderReason(ScenePatchFileResult result) => result.Outcomes.Values.All(o => (o.Error ?? "").IndexOf(CarLoaderWord, StringComparison.OrdinalIgnoreCase) < 0);

    static void TheLoaderAndItsPartsTakeModifications() {
        var f = new LoaderWorld();
        var result = f.Engine.Apply(Doc(Mod("group", Loader, SceneObjects.Structure, 1337.85), Mod("light", Light, ChildObjects.Structure, 1339.85),
            Mod("office", Neighbour, SceneObjects.Structure, 1350.0)));
        Assert(result.Outcomes.Values.All(o => o.Applied) && Math.Abs(f.Group.Position[0] - 337.85) < 1e-9 && Math.Abs(f.Office.Position[0] - 350.0) < 1e-9, "Loader, light, and neighbour move");
        var disabled = new LoaderWorld();
        Assert(disabled.Engine.Apply(Doc(Mod("off", Loader, SceneObjects.Structure, 1337.85, false))).Outcomes["off"].Applied && !disabled.Group.Active, "A disabled loader is switched off");
        var refused = new LoaderWorld();
        result = refused.Engine.Apply(Doc(Mod("chute", Chute, ChildObjects.Structure, 1337.85), Mod("loaderAsPart", Loader, ChildObjects.Structure, 1337.85)));
        Assert(!result.Outcomes["chute"].Applied && !result.Outcomes["loaderAsPart"].Applied && result.Outcomes["loaderAsPart"].Failure == FailureKind.Refused && refused.LoaderUnedited,
            "Animated object and top scene object as part are refused");
        Assert(NoCarLoaderReason(result), "No refusal names a car loader");
    }

    static void EditingHistorySaveAndRemoval() {
        var f = new LoaderWorld();
        var store = new Store(); var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store); mapEditor.Session = session;
        var identity = new TargetIdentity(SceneName, Loader, SceneObjects.ComponentType, SceneObjects.Structure);
        var moved = new Placement(new[] { 1337.85, 602.86, 2178.55 }, new[] { 0.0, 0, 0, 1 });
        Assert(session.Edit(identity, moved, null).Applied && Math.Abs(f.Group.Position[0] - 337.85) < 1e-9 && f.Spotlight.Offset.SequenceEqual(LightOffset), "The loader moves with its parts");
        Assert(session.Edit(identity, null, false).Applied && !f.Group.Active, "The loader is disabled");
        mapEditor.Undo(); Assert(f.Group.Active && Math.Abs(f.Group.Position[0] - 337.85) < 1e-9, "Undo re-enables the moved loader");
        mapEditor.Undo(); Assert(f.LoaderUnedited, "Undo returns the loader to its unedited place");
        mapEditor.Redo(); Assert(Math.Abs(f.Group.Position[0] - 337.85) < 1e-9 && f.Group.Active, "Redo reapplies the move");
        mapEditor.Redo(); Assert(!f.Group.Active, "Redo reapplies the disable");
        Assert(mapEditor.Save() == null && !mapEditor.IsDirty, "Save writes the loader's modification");
        var reloaded = new LoaderWorld();
        var reload = reloaded.Engine.Apply(store.Patch);
        Assert(reload.Outcomes.Count == 1 && reload.Outcomes.Values.Single().Applied && Math.Abs(reloaded.Group.Position[0] - 337.85) < 1e-9 && !reloaded.Group.Active && reloaded.Group.Parts.Count == 3,
            "A reload reproduces the moved and disabled loader without duplicated state");
        Assert(session.Remove(identity).Applied && f.LoaderUnedited, "Remove modification returns the loader to its unedited place");
    }

    static void FileVersionsWithLoaderModificationsAreUsed() {
        var f = new LoaderWorld();
        var loaderVersion = Doc(Mod("group", Loader, SceneObjects.Structure, 1337.85), Mod("office", Neighbour, SceneObjects.Structure, 1350.0));
        var load = f.Engine.Apply(loaderVersion, "author/pack");
        Assert(load.Outcomes.Values.All(o => o.Applied) && Math.Abs(f.Group.Position[0] - 337.85) < 1e-9, "The load applies the loader modification");
        var store = new Store { Patch = loaderVersion };
        var session = new PatchEditingSession(f.Engine, new NativeMapEditor(), store, scenePatchFileKey: "author/pack");
        store.Patch = Doc(Mod("office", Neighbour, SceneObjects.Structure, 1360.0)); session.CheckFileVersion();
        var chosen = session.UseFileVersion();
        Assert(chosen.Applied && session.LastVersionApplication.Outcomes.Values.All(o => o.Applied) && Math.Abs(f.Office.Position[0] - 360.0) < 1e-9 && f.LoaderUnedited, "Version without loader returns it home");
        store.Patch = loaderVersion; session.CheckFileVersion();
        chosen = session.UseFileVersion();
        Assert(chosen.Applied && session.LastVersionApplication.Outcomes.Values.All(o => o.Applied) && Math.Abs(f.Group.Position[0] - 337.85) < 1e-9, "The loader version is used again");
        Assert(NoCarLoaderReason(session.LastVersionApplication), "No outcome names a car loader");
    }

    static void AnimatorsStayNoParts() {
        Assert(SceneObjectRules.Animates(new[] { "UnityEngine.Animator", "RollingStock.Controls.KeyValueBoolAnimator" }) && !SceneObjectRules.Animates(new[] { "UnityEngine.Animator" })
            && !SceneObjectRules.Animates(new[] { "UnityEngine.Light" }) && !SceneObjectRules.Animates(null), "A key-value animator marks its object as animated");
        var verdicts = SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Town", new Node("Shed",
            new Node("Doors", new Node("Leaf").Solid()).With("UnityEngine.Animator", "RollingStock.Controls.KeyValueBoolAnimator"), new Node("Walls").Solid())))));
        var parts = SceneObjectRules.Parts(verdicts).ToDictionary(p => p.Path, p => p);
        const string shed = "World/Large Scenery/Town/Shed";
        Assert(parts[shed + "/Doors"].Reason == SceneObjectRules.AnimatedParts && parts[shed + "/Doors/Leaf"].Reason == SceneObjectRules.AnimatedParts
            && parts[shed + "/Walls"].Disposition == PartDisposition.Part, "The animated object and everything below it are no parts; its siblings are");
    }

    static void TheMineLoaderGoesWithTheGroup() {
        bool AtOrBelowMineLoader(string path) => path == MineLoader || path.StartsWith(MineLoader + "/", StringComparison.Ordinal);
        var verdicts = SceneObjectRules.Classify(World());
        var unlisted = SceneObjectRules.Parts(verdicts).Where(p => AtOrBelowMineLoader(p.Path)).ToList();
        Assert(unlisted.Count == 1 + MineLoaderRenderers.Length && unlisted.All(p => p.Disposition == PartDisposition.NotListed && p.Reason == SceneObjectRules.AnimatedParts),
            "MineLoader and its renderers are unlisted animated parts");
        Assert(!verdicts.Any(v => AtOrBelowMineLoader(v.Path)), "MineLoader is no group of its own");

        var f = new LoaderWorld();
        Assert(f.World.FindParts(SceneName, MineLoader).Count == 0, "MineLoader resolves as no part");
        foreach (var mod in new[] { Mod("mine", MineLoader, ChildObjects.Structure, 1337.85), Mod("mine", MineLoader, ChildObjects.Structure, 1317.85, false) }) {
            var alone = new LoaderWorld();
            var refused = alone.Engine.Apply(Doc(mod));
            Assert(refused.Outcomes.Count == 1 && !refused.Outcomes["mine"].Applied && refused.Outcomes["mine"].Failure == FailureKind.Refused && alone.LoaderUnedited,
                "A move or disable of MineLoader on its own is refused");
        }

        var store = new Store(); var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store); mapEditor.Session = session;
        var identity = new TargetIdentity(SceneName, Loader, SceneObjects.ComponentType, SceneObjects.Structure);
        var moved = new Placement(new[] { 1337.85, 604.86, 2178.55 }, Turn.Yaw(90));
        Assert(session.Edit(identity, moved, null).Applied && Math.Abs(f.Group.Position[0] - 337.85) < 1e-9 && f.MineUnmoved && InHierarchy(f.Mine) && InHierarchy(f.ChutePart),
            "MineLoader keeps its place relative to the moved group");
        Assert(session.Edit(identity, null, false).Applied && !InHierarchy(f.Mine) && !InHierarchy(f.ChutePart) && f.Mine.Active && f.MineUnmoved,
            "Disable makes MineLoader inactive in hierarchy with its own activity untouched");
        mapEditor.Undo(); Assert(InHierarchy(f.Mine) && f.MineUnmoved, "Undo of Disable brings MineLoader back");
        Assert(session.Remove(identity).Applied && f.LoaderUnedited, "Remove returns MineLoader to its unedited place");

        var dormant = new LoaderWorld(); dormant.Mine.Active = false;
        var dormantSession = new PatchEditingSession(dormant.Engine, new NativeMapEditor(), new Store());
        Assert(dormantSession.Edit(identity, moved, null).Applied && dormant.MineUnmoved && !dormant.Mine.Active, "Group move leaves inactive MineLoader inactive");
        Assert(dormantSession.Edit(identity, null, false).Applied && dormantSession.Edit(identity, null, true).Applied && !dormant.Mine.Active && dormant.MineUnmoved,
            "Disable and enable of the group never switch MineLoader on");
    }
}
