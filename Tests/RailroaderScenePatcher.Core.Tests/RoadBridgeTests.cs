// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// The road bridges of the base-game map join the Scene object and Child object families under Bridge /
// Road bridges, each with its parts. A road bridge carries a renderer culler and its own scene ground mask on its root,
// so a move takes the mask's registration along, with the terrain output at the old and the new place tracked to
// completion. The roads themselves are native map data.
static class RoadBridgeTests {
    const string RectangleMask = "Map.Runtime.MaskComponents.RectangleMapMask", RendererCuller = "Helpers.Culling.RendererCuller";
    const string GovIsland = "World/Roads Bryson/US19 Gov Island", GovBridge = GovIsland + "/Concrete Road Bridge - 60m";
    // The road bridge roots of the Railroader 0.6.3 scene (level5).
    static readonly string[] Roots = {
        "World/Large Scenery/Almond/Almond Road Bridge", "World/Large Scenery/Nantahala/Whittier Haywood Road Bridge",
        "World/Roads Bryson/Concrete Road Bridge - 20m", GovBridge,
        "World/Roads Dillsboro/Dillsboro Haywood Road Bridge", "World/Roads Dillsboro/Dillsboro Road Bridge 1", "World/Roads Dillsboro/Dillsboro Road Bridge 2", "World/Roads Dillsboro/Old Home Town Road Bridge",
        "World/Roads Sylva/Sylva Road Bridge", "World/Roads Sylva/Sylva Road Bridge 20m", "World/Roads Sylva/Sylva Road Bridge 20m (1)",
        "World/Roads Whittier/Concrete Road Bridge - 20m", "World/Roads Whittier/Whittier Road Bridge", "World/Roads Wilmot/Wilmot Road Bridge" };
    // A road bridge as the scene has it: the mask and the renderer culler on the root, above the deck and the abutments.
    static Node Bridge(string name) => new Node(name, new Node("Deck").Solid(), new Node("Abutment N").Solid(), new Node("Abutment S").Solid()).With(RectangleMask, RendererCuller);
    internal static Node World() {
        var folders = new Dictionary<string, List<Node>>();
        var setup = new Node("Grade Crossing Setup", new Node("Mast").Solid()).With(SceneObjectRules.CrossingController).Family();
        var island = new List<Node> { setup };
        foreach (var path in Roots) {
            var parts = path.Split('/');
            var folder = path == GovBridge ? island : folders.TryGetValue(parts[parts.Length - 2], out var found) ? found : folders[parts[parts.Length - 2]] = new List<Node>();
            folder.Add(Bridge(parts[parts.Length - 1]));
        }
        folders["Roads Bryson"].Add(new Node("US19 Gov Island", island.ToArray()));
        var towns = new[] { "Almond", "Nantahala" }.Select(town => new Node(town, folders[town].ToArray())).ToArray();
        return new Node("World", new[] { Node.Scenery(towns) }.Concat(folders.Where(f => f.Key.StartsWith("Roads ", StringComparison.Ordinal)).Select(f => new Node(f.Key, f.Value.ToArray()))).ToArray());
    }
    static SceneObjectVerdict At(IReadOnlyList<SceneObjectVerdict> verdicts, string path) => verdicts.SingleOrDefault(v => v.Path == path);

    public static void Run() {
        InventoryListsEachRoadBridgeOnceWithItsParts();
        MoveCarriesMaskCullingAndColliders();
        PartMoveLeavesTheMaskOfTheRoot();
        DisabledMaskStaysUnregistered();
        FlatteningMaskMovesWithTheBridge();
        ActivityReleasesAndRegistersTheMask();
        FailuresRestorePlacementMaskAndCulling();
        TerrainWriteFailureIsIdentifiableAndRetryable();
        EditingHistorySaveAndReload();
        ObjectTabNamesTheMaskAndTheNativeRoad();
        RoadBridgesDoNotFollowTrack();
        UseInGameReadsTheRoadBridgeSubgroup();
        Console.WriteLine("PASS: road bridges");
    }

    static void RoadBridgesDoNotFollowTrack() {
        Assert(SceneObjectRules.FollowingRefusal(BridgeKind.Road) != null && SceneObjectRules.FollowingRefusal(BridgeKind.Rail) == null && SceneObjectRules.FollowingRefusal(BridgeKind.None) == null,
            "Only road bridges refuse track following");
        var f = new Span(); var scene = f.Scene(); scene.Tracks = new FakeTrackPoses(new TrackPose(new[] { 3000.0, 530, 4300 }, Upright));
        string Follow(string id, string path, string structure) =>
            SceneMod(id, SceneName, path, "UnityEngine.Transform", structure, extra: "\"placement\":{\"mode\":\"trackFollowing\",\"track\":{\"segment\":\"S1\",\"end\":\"a\",\"distance\":10},\"offset\":[0,0,0],\"rotation\":[0,0,0,1]}");
        var result = new PatchEngine(scene).Apply(Doc(Follow("follow-bridge", GovBridge, SceneObjects.Structure), Follow("follow-deck", GovBridge + "/Deck", ChildObjects.Structure)));
        Assert(result.Outcomes.Values.All(o => !o.Applied && o.Failure == FailureKind.Refused) && f.World.Mutations == 0 && f.RegisteredOnceAt(Authored, 90) && f.Terrain.Rebuilds == 0,
            "Track-following placement of a road bridge and its part is refused before mutation");
        var roadEdits = SupportedEdits.Of(EditEntries.Of(SceneObjectRules.Family, SceneObjects.Structure, CommandBand.GroupOperations, BridgeKind.Road));
        Assert(SupportedEdits.ModeBlock(roadEdits, CommandBand.FollowMode, true) != null
            && SupportedEdits.ModeBlock(roadEdits, CommandBand.NumericMode, true) == null && SupportedEdits.ModeBlock(roadEdits, CommandBand.GizmoMode, true) == null,
            "Follow is unavailable for a road bridge; Numeric and Gizmo stay");
    }
    static void UseInGameReadsTheRoadBridgeSubgroup() {
        SceneObservation Entry(string path, string[] dependencies, string groupPath = null, string subcategory = null) =>
            new SceneObservation(new object(), new TargetIdentity(SceneName, path, "UnityEngine.Transform"), SceneObjectRules.Family, true, new double[] { 1, 2, 3 }, new double[] { 0, 0, 0, 1 },
                new string[0], dependencies, new string[0], CommandBand.GroupOperations, new SceneObservationDetails {
                    GroupPath = groupPath, Category = groupPath == null ? SceneObjectCategories.Bridge : null, Subcategory = subcategory, Bridge = subcategory == SceneObjectCategories.RoadBridges ? BridgeKind.Road : BridgeKind.None
                });
        var line = CommandBand.GroundMaskDependency(true, new[] { "Concrete Road Bridge - 60m" }, false, group: true);
        var bridge = Entry(GovBridge, new[] { "Culling", line }, subcategory: SceneObjectCategories.RoadBridges);
        Assert(CommandBand.UseInGame(Entry(GovBridge + "/Deck", new[] { "Culling" }, GovBridge), bridge) == CommandBand.PartDecorative, "A part of a road bridge keeps the part's text");
        var filedOnly = new SceneObservation(new object(), new TargetIdentity(SceneName, GovBridge, "UnityEngine.Transform"), SceneObjectRules.Family, true, new double[] { 1, 2, 3 }, new double[] { 0, 0, 0, 1 },
            new string[0], new[] { "Culling", line }, new string[0], CommandBand.GroupOperations, new SceneObservationDetails { Category = SceneObjectCategories.Bridge, Subcategory = SceneObjectCategories.RoadBridges });
        Assert(!CommandBand.UseInGame(filedOnly, null).Contains("Map Editor"), "Filed-only road bridge has no road bridge text");
        var unmasked = Entry(Whittier, new[] { "Culling" }, subcategory: SceneObjectCategories.RoadBridges);
        Assert(!CommandBand.HoldsGroundMask(unmasked.Dependencies), "A road bridge whose mask is disabled has no terrain output");
        var rail = Entry("World/Large Scenery/Plate Girder Bridge/Plate Girder Bridge", new[] { "Culling" }, subcategory: SceneObjectCategories.RailBridges);
        Assert(CommandBand.UseInGame(rail, null) == CommandBand.Decorative, "A rail bridge without a controller keeps its text");
    }

#if SCENE_PATCHER_FAULTS
    internal static void RunFailureAfterRebuild() {
        var f = new Span();
        FaultInjection.Arm(FaultInjection.AfterMutation);
        Outcome outcome;
        try { outcome = f.Engine.Apply(Doc(GroupMod("move-bridge", Far, yaw: 40))).Outcomes["move-bridge"]; } finally { FaultInjection.Disarm(); }
        Assert(!outcome.Applied && outcome.Failure == FailureKind.AwaitingOutput && f.Terrain.Rebuilds == 2, "The failed attempt is restored with a second rebuild: " + outcome.Failure + " / " + outcome.Error);
        Assert(Close(f.At(f.Group), Authored) && f.RegisteredOnceAt(Authored, 90) && Close(f.Culls(), Authored) && f.CollidersFollow(), "Placement, culling, colliders, and registration are restored");
        var output = f.Masks.Output(f.Group);
        Assert(!output.Settled && output.Error == null && output.Outstanding.Any(l => l.Contains("x=2100,")) && output.Outstanding.Any(l => l.Contains("x=2700,")), "Terrain at both places is outstanding");
        var again = f.Engine.Apply(Doc(GroupMod("again", Near))).Outcomes["again"];
        Assert(!again.Applied && again.Failure == FailureKind.AwaitingOutput && Close(f.At(f.Group), Authored), "Next edit waits for restored terrain output");
        f.Terrain.BuildTiles(); f.Masks.Poll();
        Assert(f.Masks.Output(f.Group).Settled && f.Engine.Apply(Doc(GroupMod("later", Near))).Outcomes["later"].Applied && f.RegisteredOnceAt(Near, 90), "Completed terrain output lifts the guard");
    }
#endif

    // The Object tab of a road bridge: its root holds the ground mask, so the dependency line names the group, not a
    // part; Use in the game says the bridge is decorative, that its road is native map data, and what the mask does.
    // A bridge whose mask flattens the terrain height names that, and moving it stays offered.
    static void ObjectTabNamesTheMaskAndTheNativeRoad() {
        var line = CommandBand.GroundMaskDependency(true, new[] { "Concrete Road Bridge - 60m" }, false, group: true);
        var flat = CommandBand.GroundMaskDependency(true, new[] { "Old Home Town Road Bridge" }, true, group: true);
        Assert(CommandBand.HoldsGroundMask(new[] { line }) && CommandBand.HoldsGroundMask(new[] { flat }), "Both lines carry terrain output");
        Assert(CommandBand.GroundMaskUse(CommandBand.PartDecorative, true, new[] { "Culling" }, roadBridge: true) == CommandBand.PartDecorative, "A part of a road bridge keeps the part's text");
    }

    // Each road bridge root is listed once as a group of the family under Bridge / Road bridges, with its parts; the
    // 60-metre bridge inside US19 Gov Island is one of them, beside that folder's grade-crossing setup, which keeps
    // its own family.
    static void InventoryListsEachRoadBridgeOnceWithItsParts() {
        var verdicts = SceneObjectRules.Classify(World());
        var parts = SceneObjectRules.Parts(verdicts).Where(p => p.Disposition == PartDisposition.Part).ToArray();
        foreach (var path in Roots) {
            var found = verdicts.Where(v => v.Path == path).ToArray();
            Assert(found.Length == 1 && found[0].Disposition == GroupDisposition.Group && found[0].Category == SceneObjectCategories.Bridge && found[0].Subcategory == SceneObjectCategories.RoadBridges,
                path + " is listed once as a group under Bridge / Road bridges: " + String.Join(", ", found.Select(v => v.Disposition + " " + v.Category + "/" + v.Subcategory + " " + v.Reason)));
            Assert(parts.Where(p => p.GroupPath == path).Select(p => p.Path.Substring(path.Length + 1)).SequenceEqual(new[] { "Deck", "Abutment N", "Abutment S" }), path + " lists its parts");
        }
        Assert(At(verdicts, GovIsland) == null && At(verdicts, GovIsland + "/Grade Crossing Setup")?.Disposition == GroupDisposition.ExistingFamily, "US19 Gov Island stays a folder, and its grade-crossing setup keeps its family");
        Assert(!parts.Any(p => p.GroupPath == GovBridge && p.Path.Contains("Grade Crossing Setup")), "The grade-crossing setup is no part of the road bridge beside it");
        Assert(SceneObjectRules.PartName(GovBridge, GovBridge + "/Deck") == "Concrete Road Bridge - 60m / Deck", "A part is named with its bridge");
    }

    // The 60-metre bridge inside US19 Gov Island and, as the unedited control, the 20-metre bridge beside its folder, as
    // the group and part capabilities see them: each with a renderer culler and a rectangle mask on its root, above a
    // deck and two abutments, and a collider on the deck and on each abutment.
    const string SceneName = "BushnellWhittier-MapManager", Control = "World/Roads Bryson/Concrete Road Bridge - 20m", OldHomeTown = "World/Roads Dillsboro/Old Home Town Road Bridge", Whittier = "World/Roads Whittier/Whittier Road Bridge";
    static readonly double[] Upright = { 0, 0, 0, 1 }, Authored = { 2100, 520, 300 }, Near = { 2110, 520, 300 }, Far = { 2700, 522, 340 }, ControlAt = { 2300, 520, 900 };
    sealed class Span {
        public readonly FakeGroupWorld World = new FakeGroupWorld();
        public readonly FakeMaskWorld Terrain;
        public readonly GroundMasks Masks;
        public readonly FakeGroup Group = Make(Authored), Other = Make(ControlAt);
        public readonly FakePart Deck;
        public readonly FakeMask Mask, OtherMask;
        public readonly FakeCuller Culler;
        public readonly PatchEngine Engine;
        static FakeGroup Make(double[] at) {
            var group = new FakeGroup { Position = new[] { at[0] - 1000, at[1], at[2] }, Parts = new List<FakePart>(), Cullers = new List<FakeCuller>(), RootCulling = null };
            group.Add(new FakePart { Id = "Deck#1", Offset = new[] { 0.0, 4, 0 } });
            group.Add(new FakePart { Id = "Abutment N#2", Offset = new[] { 0.0, 0, 30 } });
            group.Add(new FakePart { Id = "Abutment S#3", Offset = new[] { 0.0, 0, -30 } });
            group.Cullers.Add(new FakeCuller { Id = "RendererCuller#5", OnRoot = true, Simple = false, Radius = 35, Authored = 35 });
            group.Colliders.Add(new FakeGroupCollider { Id = "Deck|BoxCollider#11", Shape = "box size=8,1,60" });
            group.Colliders.Add(new FakeGroupCollider { Id = "Abutment N|BoxCollider#12", Shape = "box size=8,6,2" });
            group.Colliders.Add(new FakeGroupCollider { Id = "Abutment S|BoxCollider#13", Shape = "box size=8,6,2" });
            return group;
        }
        public Span(string path = GovBridge, bool flattens = false, bool maskEnabled = true) {
            Terrain = new FakeMaskWorld(World); Masks = new GroundMasks(Terrain);
            Deck = Group.Parts[0]; Culler = Group.Cullers[0];
            var verdicts = SceneObjectRules.Classify(RoadBridgeTests.World());
            World.GroupVerdicts = verdicts.ToDictionary(v => v.Path, v => v);
            World.Verdicts = SceneObjectRules.Parts(verdicts).GroupBy(v => v.Path).ToDictionary(g => g.Key, g => g.First());
            World.Objects[path] = new List<object> { Group }; World.Objects[Control] = new List<object> { Other };
            World.PartsAt[path + "/Deck"] = new List<object> { Deck };
            World.SetActive(Group, true); World.SetActive(Other, true); World.Mutations = 0;
            Mask = Terrain.Add(new FakeMask { Id = "mask", Holder = path.Substring(path.LastIndexOf('/') + 1), Group = Group, Degrees = 90, Flattens = flattens, ComponentEnabled = maskEnabled });
            OtherMask = Terrain.Add(new FakeMask { Id = "control", Holder = "Concrete Road Bridge - 20m", Group = Other, Degrees = 90 });
            Terrain.BuildTiles();
            Engine = new PatchEngine(Scene());
        }
        public SceneCapabilities Scene() {
            var holds = new PartHolds(); var scene = new SceneCapabilities(() => World.Maps, null);
            scene.Add(new SceneObjects(World, holds: holds, masks: Masks)); scene.Add(new ChildObjects(World, holds, masks: Masks));
            return scene;
        }
        public double[] At(object handle) => (handle is FakeGroup group ? World.Observe(group).Root.Placement : World.ObservePart(handle).Part.Placement).Position.ToArray();
        double[] Sphere(FakeGroup group) => group.Cullers[0].Registered == null ? null : new[] { group.Cullers[0].Registered[0] + World.Origin, group.Cullers[0].Registered[1], group.Cullers[0].Registered[2] };
        public double[] Culls() => Sphere(Group);
        public bool CollidersFollow() => World.Observe(Group).Colliders.Count == 3 && World.Observe(Group).Colliders.All(c => c.BoundsFollow && c.Enabled);
        // The bridge's mask holds one registration in the terrain system, at the place, with its long side turned yaw
        // degrees from north; the only other registration is the control's.
        public bool RegisteredOnceAt(double[] centre, double yaw) =>
            Mask.Keys.Count == 1 && Terrain.Store.Count == 1 + OtherMask.Keys.Count && Close(Terrain.Store[Mask.Keys[0]].Centre, centre) && Close(Terrain.Store[Mask.Keys[0]].Axis, new[] { Math.Sin(yaw * Math.PI / 180), 0, Math.Cos(yaw * Math.PI / 180) });
        // The control bridge, its culling sphere and its mask's one registration stand where the scene has them.
        public bool ControlUnchanged() => Close(At(Other), ControlAt) && Other.Active && OtherMask.Keys.Count == 1 && Close(Terrain.Store[OtherMask.Keys[0]].Centre, ControlAt) && Close(Sphere(Other), ControlAt);
        public string Where() => "bridge " + N(At(Group)) + "; deck " + N(At(Deck)) + "; culls " + (Culls() == null ? "none" : N(Culls())) + "; colliders follow=" + CollidersFollow() + "; " +
            String.Join("; ", Mask.Keys.Where(Terrain.Store.ContainsKey).Select(k => "registration " + N(Terrain.Store[k].Centre) + " axis " + N(Terrain.Store[k].Axis))) + "; control " + N(At(Other));
    }
    static string N(IEnumerable<double> values) => String.Join(",", values.Select(v => Math.Round(v, 3).ToString("R", CultureInfo.InvariantCulture)));
    static string Mod(string id, string path, string structure, double[] position = null, bool? active = null, double yaw = 0) =>
        SceneMod(id, SceneName, path, "UnityEngine.Transform", structure, position, position == null ? null : Turn.Yaw(yaw), active);
    static string GroupMod(string id, double[] position = null, bool? active = null, double yaw = 0, string path = GovBridge) => Mod(id, path, SceneObjects.Structure, position, active, yaw);
    static string PartMod(string id, string path, double[] position = null, bool? active = null) => Mod(id, path, ChildObjects.Structure, position, active);
    static readonly TargetIdentity BridgeId = new TargetIdentity(SceneName, GovBridge, SceneObjects.ComponentType, SceneObjects.Structure);
    static readonly TargetIdentity DeckId = new TargetIdentity(SceneName, GovBridge + "/Deck", ChildObjects.ComponentType, ChildObjects.Structure);

    static void MoveCarriesMaskCullingAndColliders() {
        var f = new Span();
        Assert(f.RegisteredOnceAt(Authored, 90) && Close(f.Culls(), Authored), "Controlled bridge culls and is registered once");
        var doc = Doc(GroupMod("move-bridge", Far, yaw: 40));
        Assert(f.Engine.Apply(doc).Outcomes["move-bridge"].Applied, "Bridge move applies");
        Assert(Close(f.At(f.Group), Far) && f.RegisteredOnceAt(Far, 130) && Close(f.Culls(), Far) && f.CollidersFollow() && Close(f.At(f.Deck), new[] { 2700.0, 526, 340 }) && f.ControlUnchanged(),
            "Mask, culling, colliders, and deck follow; control unchanged: " + f.Where());
        var output = f.Masks.Output(f.Group);
        Assert(output.Outstanding.Count == 2 && !output.Settled && output.Error == null && output.Outstanding.Any(l => l.Contains("x=2100,")) && output.Outstanding.Any(l => l.Contains("x=2700,")),
            "Terrain at old and new place is outstanding");
        Assert(f.Masks.Output(f.Other).Outstanding.Count == 0 && f.Masks.Output(f.Other).Completed.Count == 0, "Control has no terrain output");
        f.Terrain.BuildTiles(); f.Masks.Poll();
        Assert(f.Masks.Output(f.Group).Settled && f.Masks.Output(f.Group).Completed.Count == 2, "Rebuilt tiles complete both writes");
        var rebuilds = f.Terrain.Rebuilds;
        Assert(f.Engine.Apply(doc).Outcomes["move-bridge"].Applied && f.RegisteredOnceAt(Far, 130) && f.Terrain.Rebuilds == rebuilds && f.Masks.Output(f.Group).Settled,
            "Repeated application leaves registration alone and starts no terrain output");
        var shifted = new Span(); shifted.World.Origin = 1010;
        Assert(shifted.Engine.Apply(doc).Outcomes["move-bridge"].Applied && shifted.RegisteredOnceAt(Far, 130) && Close(shifted.Culls(), Far), "Load at another origin reaches same placement and registration");
    }

    static void PartMoveLeavesTheMaskOfTheRoot() {
        var f = new Span();
        Assert(f.Engine.Apply(Doc(PartMod("move-deck", GovBridge + "/Deck", new[] { 2120.0, 525, 310 }))).Outcomes["move-deck"].Applied
            && Close(f.At(f.Deck), new[] { 2120.0, 525, 310 }) && Close(f.At(f.Group), Authored)
            && f.Terrain.Rebuilds == 0 && f.RegisteredOnceAt(Authored, 90) && f.Masks.Output(f.Deck).Outstanding.Count == 0 && f.Masks.Output(f.Group).Outstanding.Count == 0,
            "Deck moves alone without touching root's mask or terrain");
    }

    static void DisabledMaskStaysUnregistered() {
        var f = new Span(Whittier, maskEnabled: false);
        Assert(f.Mask.Keys.Count == 0 && f.Terrain.Store.Count == 1, "Disabled mask holds no registration");
        Assert(f.Engine.Apply(Doc(GroupMod("move-bridge", Far, path: Whittier))).Outcomes["move-bridge"].Applied
            && Close(f.At(f.Group), Far) && Close(f.Culls(), Far) && f.Mask.Keys.Count == 0 && f.Terrain.Store.Count == 1 && f.Terrain.Rebuilds == 0 && f.Masks.Output(f.Group).Outstanding.Count == 0,
            "Bridge moves with disabled mask unregistered and no terrain output");
        Assert(new PatchEngine(f.Scene()).Apply(Doc(GroupMod("hide", active: false, path: Whittier))).Outcomes["hide"].Applied && !f.Group.Active && f.Culls() == null && f.Mask.Keys.Count == 0 && f.Masks.Output(f.Group).Outstanding.Count == 0,
            "Disable applies without terrain output");
        Assert(new PatchEngine(f.Scene()).Apply(Doc(GroupMod("show", active: true, path: Whittier))).Outcomes["show"].Applied
            && f.Group.Active && Close(f.Culls(), Far) && f.Mask.Keys.Count == 0 && f.Terrain.Store.Count == 1 && f.Terrain.Rebuilds == 0 && f.Masks.Output(f.Group).Outstanding.Count == 0 && f.Masks.Output(f.Group).Completed.Count == 0,
            "Enable applies with disabled mask still unregistered");
    }

    static void FlatteningMaskMovesWithTheBridge() {
        var f = new Span(OldHomeTown, flattens: true);
        Assert(f.Engine.Apply(Doc(GroupMod("move-bridge", Far, path: OldHomeTown))).Outcomes["move-bridge"].Applied && f.RegisteredOnceAt(Far, 90) && f.Masks.Output(f.Group).Outstanding.Count == 2,
            "Move carries flattening mask and tracks both places");
        var s = new Span(OldHomeTown, flattens: true); var store = new Store(); var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(s.Engine, mapEditor, store); mapEditor.Session = session;
        var id = new TargetIdentity(SceneName, OldHomeTown, SceneObjects.ComponentType, SceneObjects.Structure);
        Assert(session.Edit(id, new Placement(Far, Upright), null).Applied && s.RegisteredOnceAt(Far, 90) && mapEditor.IsDirty && mapEditor.CanUndo, "Move applies in editing");
        mapEditor.Undo(); Assert(s.RegisteredOnceAt(Authored, 90) && !mapEditor.IsDirty, "Undo returns bridge and mask");
        Assert(session.Edit(id, null, false).Applied && !s.Group.Active && s.Mask.Keys.Count == 0, "Disable releases flattening mask");
        mapEditor.Undo(); Assert(s.Group.Active && s.RegisteredOnceAt(Authored, 90), "Undo enables it with mask registered once");
    }

    static void ActivityReleasesAndRegistersTheMask() {
        var f = new Span();
        Assert(f.Engine.Apply(Doc(GroupMod("hide", active: false))).Outcomes["hide"].Applied && !f.Group.Active && f.Mask.Keys.Count == 0 && f.Terrain.Store.Count == 1 && f.Culls() == null && f.Masks.Output(f.Group).Outstanding.Count == 1,
            "Disabled bridge releases mask and culling sphere and tracks terrain");
        f.Terrain.BuildTiles(); f.Masks.Poll();
        Assert(new PatchEngine(f.Scene()).Apply(Doc(GroupMod("hide", Near, false))).Outcomes["hide"].Applied && f.Mask.Keys.Count == 0 && f.Masks.Output(f.Group).Settled, "Disabled bridge moves without registering");
        Assert(new PatchEngine(f.Scene()).Apply(Doc(GroupMod("show", active: true))).Outcomes["show"].Applied && f.RegisteredOnceAt(Near, 90) && Close(f.Culls(), Near) && f.ControlUnchanged(),
            "Enable registers mask and culling sphere once");
    }

    static void FailuresRestorePlacementMaskAndCulling() {
        var refused = new Span(); var store = new Store(); var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(refused.Engine, mapEditor, store); mapEditor.Session = session;
        refused.World.Refused = "The group's scene is not loaded";
        var edit = session.Edit(BridgeId, new Placement(Far, Upright), null);
        Assert(!edit.Applied && edit.Failure == FailureKind.Refused && refused.World.Mutations == 0 && store.Patch == null && !mapEditor.IsDirty
            && refused.RegisteredOnceAt(Authored, 90) && Close(refused.Culls(), Authored) && refused.Terrain.Rebuilds == 0,
            "Preflight refusal leaves scene and file unchanged");

        foreach (var (name, setup, yaw, verify) in new (string, Action<Span>, double, Action<Span>)[] {
            ("post-placement throw", s => s.World.ThrowAfterPlacement = true, 40, s => Assert(s.Group.Active && s.CollidersFollow(), "Activity and colliders restored")),
            ("failed mask rebuild", s => s.Terrain.FailRebuildCount = 1, 40, s => Assert(s.Masks.Output(s.Group).Settled && s.Terrain.Store.Count == 2 && s.Engine.Apply(Doc(GroupMod("later", Far))).Outcomes["later"].Applied && s.RegisteredOnceAt(Far, 90), "Next edit applies")),
            ("detached collider", s => s.World.DetachCollider = true, 0, s => Assert(s.CollidersFollow() && s.Terrain.Rebuilds == 0, "Colliders restored before rebuild"))
        }) {
            var s = new Span(); setup(s);
            var outcome = s.Engine.Apply(Doc(GroupMod("move-bridge", Far, name == "post-placement throw" ? false : (bool?)null, yaw))).Outcomes["move-bridge"];
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Restored && Close(s.At(s.Group), Authored) && s.RegisteredOnceAt(Authored, 90) && Close(s.Culls(), Authored), name + ": restored");
            verify(s);
        }

        foreach (var (name, setup, reset) in new (string, Action<Span>, Action<Span>)[] {
            ("detached collider", s => s.World.DetachCollider = s.World.KeepColliderDetached = true, s => s.World.KeepColliderDetached = false),
            ("second mask rebuild failure", s => { s.Terrain.Add(new FakeMask { Id = "second", Holder = "Deck", Group = s.Group, On = s.Deck }); s.Terrain.FailAfterRebuilds = s.Terrain.Rebuilds + 1; }, s => s.Terrain.FailAfterRebuilds = -1)
        }) {
            var s = new Span(); setup(s);
            var outcome = s.Engine.Apply(Doc(GroupMod("move-bridge", Far))).Outcomes["move-bridge"];
            Assert(!outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup, name + ": incomplete cleanup");
            reset(s); var mutations = s.World.Mutations;
            var retry = s.Engine.Apply(Doc(GroupMod("again", Near))).Outcomes["again"];
            Assert(!retry.Applied && retry.Failure == FailureKind.Blocked && s.World.Mutations == mutations, name + ": retry blocked");
            Assert(s.Engine.Apply(Doc(GroupMod("control", new[] { 2310.0, 520, 900 }, path: Control))).Outcomes["control"].Applied, name + ": other bridge still editable");
        }
    }

    static void TerrainWriteFailureIsIdentifiableAndRetryable() {
        var f = new Span(); var store = new Store(); var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store); mapEditor.Session = session;
        Assert(session.Edit(BridgeId, new Placement(Far, Upright), null).Applied, "Bridge move applies");
        f.Terrain.PendingTiles.Remove("5,0"); f.Terrain.BuildTiles(); f.Masks.Poll();
        f.Terrain.Clock = TerrainOutput.Timeout + 1; f.Masks.Poll();
        var output = session.Output(BridgeId);
        Assert(output.Error != null && output.Completed.Count == 1 && output.Outstanding.Count == 1 && !output.Settled
            && output.Completed[0].Contains("x=2100,") && output.Outstanding[0].Contains("x=2700,"), "Failed write names completed and outstanding writes");
        Assert(f.Masks.Failures.Count() == 1 && Close(f.At(f.Group), Far) && f.RegisteredOnceAt(Far, 90) && Close(f.Culls(), Far), "Edit, culling, and registration are kept");
        Assert(mapEditor.Save() == null && !session.Output(BridgeId).Settled, "Save does not report terrain output complete");
        Assert(session.RetryOutput(BridgeId).Applied && session.RetryOutput(BridgeId).Applied && f.Terrain.Invalidated.SequenceEqual(new[] { "5,0", "5,0" })
            && session.Output(BridgeId).Error == null && !session.Output(BridgeId).Settled && f.RegisteredOnceAt(Far, 90), "Retry requests only outstanding write");
        f.Terrain.BuildTiles(); f.Masks.Poll();
        Assert(session.Output(BridgeId).Settled && session.Output(BridgeId).Completed.Count == 2 && !f.Masks.Failures.Any() && !session.RetryOutput(BridgeId).Applied, "Retried write completes");
    }

    static void EditingHistorySaveAndReload() {
        var f = new Span(); var store = new Store(); var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store); mapEditor.Session = session;
        var all = new[] { PatchEditingSession.NativeData, PatchEditingSession.PatchData, PatchEditingSession.Metadata };
        void Persistence(bool dirty, string[] outstanding, string step) =>
            Assert(mapEditor.IsDirty == dirty && session.Outstanding(mapEditor.NativeDirty).SequenceEqual(outstanding), step + ": dirty=" + mapEditor.IsDirty);
        Assert(session.Edit(BridgeId, new Placement(Far, Turn.Yaw(40)), null).Applied && f.RegisteredOnceAt(Far, 130) && Close(f.Culls(), Far), "Bridge move carries mask and culling");
        Persistence(true, all, "After move");
        mapEditor.Undo(); Assert(Close(f.At(f.Group), Authored) && f.RegisteredOnceAt(Authored, 90) && Close(f.Culls(), Authored) && f.CollidersFollow(), "Undo returns bridge, mask, and culling");
        Persistence(false, new string[0], "After Undo");
        mapEditor.Redo(); Assert(Close(f.At(f.Group), Far) && f.RegisteredOnceAt(Far, 130) && Close(f.Culls(), Far), "Redo reapplies move, mask, and culling");
        Persistence(true, all, "After Redo");
        Assert(session.Output(BridgeId).Outstanding.Count == 2, "History tracks terrain at both places");
        f.Terrain.BuildTiles(); f.Masks.Poll(); Assert(session.Output(BridgeId).Settled, "Terrain output completes");
        var held = new[] { 2720.0, 527, 350 };
        Assert(session.Edit(DeckId, new Placement(held, Upright), null).Applied, "Deck takes placement");
        var removed = session.Remove(BridgeId);
        var inBridge = Turn.Rotate(Turn.Inverse(Turn.Yaw(40)), new[] { held[0] - Far[0], held[1] - Far[1], held[2] - Far[2] });
        var deckHome = new[] { Authored[0] + inBridge[0], Authored[1] + inBridge[1], Authored[2] + inBridge[2] };
        Assert(removed.Applied && Close(f.At(f.Group), Authored) && f.RegisteredOnceAt(Authored, 90) && Close(f.Culls(), Authored) && Close(f.At(f.Deck), deckHome)
            && session.Output(BridgeId).Outstanding.Count == 2, "Remove restores bridge, mask, and culling and keeps deck relative");
        f.Terrain.BuildTiles(); f.Masks.Poll();
        mapEditor.Undo(); Assert(Close(f.At(f.Group), Far) && f.RegisteredOnceAt(Far, 130) && Close(f.At(f.Deck), held), "Undo of removal moves bridge and mask again");
        Persistence(true, all, "After Undo of removal");
        Assert(mapEditor.Save() == null && store.Info.Contains("crankyant/scene-patcher >=" + SceneObjects.RequiredVersion) && (int)JObject.Parse(store.Patch)["formatVersion"] == 1, "Save keeps format version 1 and raises dependency");
        Persistence(false, new string[0], "After Save");
        var fresh = new Span();
        var reload = fresh.Engine.Apply(store.Patch);
        Assert(reload.Outcomes.Count == 2 && reload.Outcomes.Values.All(o => o.Applied) && fresh.RegisteredOnceAt(Far, 130) && Close(fresh.Culls(), Far) && Close(fresh.At(fresh.Deck), held)
            && fresh.Group.Cullers.Count == 1 && fresh.Group.Colliders.Count == 3 && fresh.ControlUnchanged(), "Reload reproduces move with one registration");
        Assert(fresh.Engine.Apply(store.Patch).Outcomes.Values.All(o => o.Applied) && fresh.RegisteredOnceAt(Far, 130), "Applying again adds no registration");
        var strict = new Store { Info = "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.9.0\"]}}" };
        var other = new Span(); var strictEditor = new NativeMapEditor(); var kept = new PatchEditingSession(other.Engine, strictEditor, strict); strictEditor.Session = kept;
        Assert(kept.Edit(BridgeId, new Placement(Far, Upright), null).Applied && strictEditor.Save() == null && strict.Info.Contains(">=0.9.0") && !strict.Info.Contains(">=" + SceneObjects.RequiredVersion), "Stricter constraint retained");
    }
}
