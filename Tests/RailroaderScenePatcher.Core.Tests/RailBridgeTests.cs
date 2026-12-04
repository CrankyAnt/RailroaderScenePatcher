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

// Rail bridges outside Ela: Bryson Bridge 1, Plate Girder Bridge and Almond Bridge join the Scene object
// family under Bridge / Rail bridges, each construction with its parts. Controlled hierarchies follow the Railroader 0.6.3
// scene (Records/InventoryLedger level4_mb_rows): Bryson Bridge 1 carries a renderer culler and its track construction
// controller on its root, above Abutments and Steel; the Almond Bridge top scene object below World/Large Scenery carries a simple
// culler and its construction controller above Abutments and Steel. Plate Girder Bridge has a box collider, five panels
// and two end sections.
static class RailBridgeTests {
    const string Large = "World/Large Scenery/", Bryson = Large + "Bryson/Bridge 1", Almond = Large + "Almond Bridge";
    internal const string Girder = Large + "Plate Girder Bridge";
    const string Controller = "Game.Mow.TrackConstructionScenery", RendererCuller = "Helpers.Culling.RendererCuller", SimpleCuller = "Helpers.SimpleCuller";
    static readonly string[] GirderNames = { "Plate Girder Bridge", "Plate Girder Bridge (1)", "Plate Girder Bridge (2)", "Plate Girder Bridge (3)", "Plate Girder Bridge (4)", "Plate Girder Bridge End", "Plate Girder Bridge End (1)" };
    internal static Node PlateGirderBridge() {
        Node Mesh(string name) => new Node(name).Solid().With("UnityEngine.MeshRenderer", "UnityEngine.MeshFilter");
        var panels = GirderNames.Take(5).Select(Mesh);
        var ends = GirderNames.Skip(5).Select(name => new Node(name, Enumerable.Range(1, 6).Select(i => Mesh("Model " + i)).ToArray()));
        return new Node("Plate Girder Bridge", panels.Concat(ends).ToArray()).Solid().With("UnityEngine.BoxCollider");
    }
    internal static Node World() => new Node("World", Node.Scenery(
        new Node("Almond Bridge", new Node("Abutments", new Node("Bridge Abutment").Solid(), new Node("Bridge Abutment End").Solid()),
            new Node("Steel", new Node("Girder Beam (1)").Solid(), new Node("Truss").Solid())).With(SimpleCuller, Controller),
        new Node("Bryson", new Node("Bridge 1", new Node("Abutments", new Node("Bridge Abutment").Solid(), new Node("Bridge Abutment (1)").Solid()).Solid(),
            new Node("Steel", new Node("Plate Girder W").Solid(), new Node("Plate Girder W").Solid(), new Node("Plate Girder E (4)").Solid()).Solid()).With(RendererCuller, Controller),
            new Node("Bryson Depot", new Node("Roof").Solid())),
        PlateGirderBridge(),
        new Node("Almond", new Node("Almond Road Bridge", new Node("Deck").Solid()).With("Map.Runtime.MaskComponents.RectangleMapMask", RendererCuller))));
    static SceneObjectVerdict At(IReadOnlyList<SceneObjectVerdict> verdicts, string path) => verdicts.SingleOrDefault(v => v.Path == path);

    public static void Run() {
        InventoryListsEachConstructionOnceWithItsParts();
        ConstructionMovesWithItsColliders();
        ExplicitDisableHoldsAgainstTheController();
        OwnCullingFollowsTheController();
        OwnCullingTakesOverAnObjectOutOfView();
        RailBridgesFollowTrack();
        SeparateTrackSceneryStays();
        FailuresRestoreColliderState();
        LoadFailuresShowAsNotApplied();
        ReadAgainShowsItsFailures();
        ImportClearsOnlyWhatItApplied();
        ObjectTabNamesTheConstructionSegments();
        MissingSegmentIsAProblemWithItsRepair();
        BridgeEditsInScenePatchEditing();
        Console.WriteLine("PASS: rail bridges");
    }

    static void ObjectTabNamesTheConstructionSegments() {
        Assert(CommandBand.SegmentBinding("seg-a", true) == "Construction segment=seg-a" && CommandBand.SegmentBinding("seg-a", null) == "Construction segment=seg-a",
            "Existing or unchecked segment is one binding line");
        Assert(CommandBand.SegmentBinding("seg-gone", false) == "Construction segment=seg-gone; no longer exists", "Missing segment keeps its id with remark");
        var bindings = new[] { "Storage piles=0", CommandBand.SegmentBinding("seg-a", true), CommandBand.SegmentBinding("seg-gone", false) };
        Assert(CommandBand.ConstructionSegments(bindings).SequenceEqual(new[] { "seg-a", "seg-gone" }), "Construction segments read back from bindings");
        ObservedReference Segment(string id, ReferenceStatus status) => ObservedReference.ForId("Construction segment", ReferenceKind.Segment, id, status, isBinding: true);
        var two = CommandBand.ConstructionUse(new[] { Segment("seg-a", ReferenceStatus.Observed), Segment("seg-gone", ReferenceStatus.Missing) }, false);
        Assert(two.Contains("seg-a") && two.Contains("seg-gone"), "Construction names its segments");
        Assert(CommandBand.ConstructionUse(new[] { Segment("seg-a", ReferenceStatus.Observed) }, true).Contains("seg-a"), "Stale readout names recorded ID");
        Assert(CommandBand.UseInGame(false, SceneObjectCategories.Bridge, null, new string[0]) == CommandBand.Decorative, "Plate girder bridge without controller is decorative");
        Assert(CommandBand.ConstructionBindings(new[] { "seg-a", "seg-gone", " " }, new HashSet<string> { "seg-a" })
            .SequenceEqual(new[] { "Construction segment=seg-a", "Construction segment=seg-gone; no longer exists", "Construction segment= ; no longer exists" }), "Inventory lines mark missing or empty segment");
        Assert(CommandBand.ConstructionBindings(new[] { "seg-a" }, null).SequenceEqual(new[] { "Construction segment=seg-a" }), "Without graph, segment is listed unchecked");
        Assert(CommandBand.ConstructionBindings(null, null).Count == 0, "No controller, no lines");
    }

    static void MissingSegmentIsAProblemWithItsRepair() {
        var known = new HashSet<string> { "seg-a", "seg-new-1", "seg-new-2" };
        var missing = CommandBand.ConstructionSegmentFindings(new[] { "seg-a", "cjwp8g" }, known, "no graph");
        Assert(missing.Problems.Count == 1 && missing.Problems[0].Text.Contains("cjwp8g") && missing.Note == null, "Missing segment reports a problem naming it");
        var empty = CommandBand.ConstructionSegmentFindings(new[] { " " }, known, "no graph");
        Assert(empty.Problems.Count == 1, "Empty segment ID is a problem");
        Assert(CommandBand.ConstructionSegmentFindings(new[] { "seg-new-1", "seg-new-2" }, known, "no graph").Problems.Count == 0, "Existing segments have no problem");
        var unknown = CommandBand.ConstructionSegmentFindings(new[] { "cjwp8g" }, null, "no graph");
        Assert(unknown.Problems.Count == 0 && unknown.Note != null && unknown.Note.Contains("no graph"), "Unavailable graph leaves an inspection note");
        var unknownEmpty = CommandBand.ConstructionSegmentFindings(new[] { "cjwp8g", "" }, null, "no graph");
        Assert(unknownEmpty.Problems.Single().Text == empty.Problems.Single().Text && unknownEmpty.Note == unknown.Note, "Empty ID remains a problem without graph");
        var absent = CommandBand.ConstructionSegmentFindings(null, null, "no graph");
        Assert(absent.Problems.Count == 0 && absent.Note == null, "No construction: no problem or note");
        Assert(CommandBand.ConstructionSegmentFindings(new[] { "cjwp8g", "cjwp8g", "", " " }, known, "no graph").Problems.Count == 2, "Each problem is listed once");
        var ids = new[] { "cjwp8g" };
        foreach (var structure in new[] { SceneObjects.Structure, ConstructionSceneryScene.Structure }) {
            var result = CommandBand.RepairableConstructionFindings(structure, ids, known, "no graph");
            Assert(result.Problems.Single().Text == missing.Problems.Single().Text && CommandBand.OffersConstructionRepair(result.Problems) && !CommandBand.OffersBindingRepair(result.Problems),
                "Editable construction offers only construction repair");
        }
        foreach (var structure in new[] { ChildObjects.Structure, null })
            Assert(CommandBand.RepairableConstructionFindings(structure, ids, known, "no graph").Problems.Count == 0, "Non-editable construction reports no problem");
        Assert(CommandBand.OffersConstructionRepair(empty.Problems) && !CommandBand.OffersBindingRepair(empty.Problems), "Empty segment offers only construction repair");
    }

    static void BridgeEditsInScenePatchEditing() {
        var f = new Bridges(); var store = new Store(); var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store); mapEditor.Session = session;
        var all = new[] { PatchEditingSession.NativeData, PatchEditingSession.PatchData, PatchEditingSession.Metadata };
        void Persistence(bool dirty, string[] outstanding, string step) =>
            Assert(mapEditor.IsDirty == dirty && session.Outstanding(mapEditor.NativeDirty).SequenceEqual(outstanding), step + ": dirty=" + mapEditor.IsDirty);
        const string Beam = Bryson + "/Steel/Plate Girder E (4)";
        Assert(session.Edit(PartId(Beam), new Placement(BeamTarget, Upright), null).Applied && session.Edit(GroupId(Bryson), new Placement(BridgeTarget, Upright), null).Applied
            && session.Edit(GroupId(Girder), new Placement(PlateTarget, Upright), false).Applied, "Girder, construction, and plate girder edits apply");
        Persistence(true, all, "After three edits");
        mapEditor.Undo(); Assert(Near(f.At(f.Plate), PlateAuthored) && f.Plate.Active, "Undo returns plate girder bridge");
        mapEditor.Undo(); Assert(Near(f.At(f.Bridge1), BridgeAuthored) && Near(f.Culls(), BridgeAuthored) && f.CollidersFollow() && Near(f.At(f.Beam), BeamTarget), "Undo returns construction with held girder");
        mapEditor.Undo(); Assert(Near(f.At(f.Beam), BeamAuthored), "Undo returns girder"); Persistence(false, new string[0], "After Undo back to unedited");
        mapEditor.Redo(); mapEditor.Redo(); mapEditor.Redo();
        Assert(Near(f.At(f.Beam), BeamWithBridge) && Near(f.At(f.Bridge1), BridgeTarget) && Near(f.At(f.Plate), PlateTarget) && !f.Plate.Active && Near(f.Culls(), BridgeTarget) && f.CollidersFollow(), "Redo reapplies every edit");
        Persistence(true, all, "After Redo");
        Assert(session.Remove(PartId(Beam)).Applied && Near(f.At(f.Beam), new[] { 3540.0, 539, 4429 }), "Remove returns girder to moved construction");
        mapEditor.Undo(); Assert(Near(f.At(f.Beam), BeamWithBridge), "Undo of removal holds girder again");
        Assert(mapEditor.Save() == null && store.Info.Contains("crankyant/scene-patcher >=" + SceneObjects.RequiredVersion) && (int)JObject.Parse(store.Patch)["formatVersion"] == 1,
            "Save keeps format version 1 and raises dependency");
        Persistence(false, new string[0], "After Save");
        var fresh = new Bridges();
        var reload = fresh.Engine.Apply(store.Patch);
        Assert(reload.Outcomes.Count == 3 && reload.Outcomes.Values.All(o => o.Applied) && Near(fresh.At(fresh.Beam), BeamWithBridge) && Near(fresh.At(fresh.Bridge1), BridgeTarget) && !fresh.Plate.Active
            && Near(fresh.Culls(), BridgeTarget) && fresh.Bridge1.Parts.Count == 3 && fresh.Bridge1.Cullers.Count == 1 && fresh.Bridge1.Colliders.Count == 2, "Reload reproduces moves without duplicated state");
        var before = store.Patch;
        Assert(!session.Edit(GroupId(Bryson), new Placement(new[] { Double.NaN, 0, 0 }, Upright), null).Applied && store.Patch == before && !mapEditor.IsDirty, "Refused edit leaves file and dirty state unchanged");
        var refused = new Bridges(); var refusedStore = new Store(); var refusedEditor = new NativeMapEditor(); var refusedSession = new PatchEditingSession(refused.Engine, refusedEditor, refusedStore); refusedEditor.Session = refusedSession;
        refused.World.Refused = "The group's scene is not loaded";
        Assert(!refusedSession.Edit(GroupId(Bryson), new Placement(BridgeTarget, Upright), null).Applied && refusedStore.Patch == null && !refusedEditor.IsDirty && refused.World.Mutations == 0, "Preflight refusal writes nothing");
        var held = new Bridges(); var heldEditor = new NativeMapEditor(); var heldSession = new PatchEditingSession(held.Engine, heldEditor, new Store()); heldEditor.Session = heldSession;
        Assert(heldSession.Edit(PartId(Bryson + "/Steel"), null, false).Applied && !held.Steel.Active, "Disable of steel applies");
        held.World.Controller(held.Steel, true);
        Assert(!held.Steel.Active, "Disabled steel holds");
        heldEditor.Undo(); Assert(held.Steel.Active && !held.World.Diverted(held.Steel), "Undo returns steel to controller choice");
        heldEditor.Redo(); Assert(!held.Steel.Active, "Redo holds steel off again");
        var strict = new Store { Info = "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.9.0\"]}}" };
        var other = new Bridges(); var strictEditor = new NativeMapEditor(); var kept = new PatchEditingSession(other.Engine, strictEditor, strict); strictEditor.Session = kept;
        Assert(kept.Edit(GroupId(Bryson), new Placement(BridgeTarget, Upright), null).Applied && strictEditor.Save() == null && strict.Info.Contains(">=0.9.0") && !strict.Info.Contains(">=" + SceneObjects.RequiredVersion), "Stricter constraint is retained");
    }

    // Bryson Bridge 1 and a plate girder bridge as the group and part capabilities see them: Bryson Bridge 1 with its
    // renderer culler on the root, its abutments and steel, which its construction controller switches, a girder below
    // the steel and a collider on each of abutments and steel; a plate girder bridge without parts, controller or collider.
    const string SceneName = "BushnellWhittier-MapManager";
    internal sealed class Bridges {
        public readonly FakeGroupWorld World = new FakeGroupWorld();
        public readonly FakeGroup Bridge1 = new FakeGroup { Position = new[] { 2391.0, 532, 4315 }, Parts = new List<FakePart>(), Cullers = new List<FakeCuller>(), RootCulling = null };
        public readonly FakeGroup Plate = new FakeGroup { Position = new[] { 4098.0, 529, 5667 }, Parts = new List<FakePart>(), Cullers = new List<FakeCuller>(), RootCulling = null };
        public readonly FakePart Abutments, Steel, Beam;
        // The Almond Bridge: the top scene object carries a simple culler of 200 m and the construction controller, which
        // switches its abutments and steel; a bolt stands below the abutments and a truss below the steel.
        public readonly FakeGroup AlmondRoot = new FakeGroup { Position = new[] { -7206.0, 529, 608 }, Parts = new List<FakePart>(), Cullers = new List<FakeCuller>(), RootCulling = true, RailBridge = true };
        public readonly FakePart AlmondAbutments, Bolt, AlmondSteel, Truss;
        public readonly FakeCuller AlmondCuller = new FakeCuller { Id = "SimpleCuller#21", OnRoot = true, Radius = 200, Authored = 200 };
        public readonly SceneCapabilities Scene;
        public readonly FakeCuller BridgeCuller = new FakeCuller { Id = "RendererCuller#3", OnRoot = true, Simple = false, Radius = 120, Authored = 120 };
        public readonly PatchEngine Engine;
        public Bridges() {
            Abutments = Bridge1.Add(new FakePart { Id = "Abutments#1", Offset = new[] { 0.0, 0, 0 }, Constructed = true });
            Steel = Bridge1.Add(new FakePart { Id = "Steel#2", Offset = new[] { 0.0, 0, 0 }, Constructed = true });
            Beam = Bridge1.Add(new FakePart { Id = "Plate Girder E (4)#3", Offset = new[] { 40.0, -1, 29 }, Parent = Steel });
            Bridge1.Cullers.Add(BridgeCuller);
            Bridge1.Colliders.Add(new FakeGroupCollider { Id = "Abutments|BoxCollider#11", Shape = "box size=4,6,4" });
            Bridge1.Colliders.Add(new FakeGroupCollider { Id = "Steel|BoxCollider#12", Shape = "box size=3,1,90" });
            var verdicts = SceneObjectRules.Classify(RailBridgeTests.World());
            World.GroupVerdicts = verdicts.ToDictionary(v => v.Path, v => v);
            World.Verdicts = SceneObjectRules.Parts(verdicts).GroupBy(v => v.Path).ToDictionary(g => g.Key, g => g.First());
            World.Objects[Bryson] = new List<object> { Bridge1 }; World.Objects[Girder] = new List<object> { Plate };
            World.PartsAt[Bryson + "/Abutments"] = new List<object> { Abutments }; World.PartsAt[Bryson + "/Steel"] = new List<object> { Steel };
            World.PartsAt[Bryson + "/Steel/Plate Girder E (4)"] = new List<object> { Beam };
            Bridge1.RailBridge = Plate.RailBridge = true;
            Bridge1.Scenery = "trestle 7 generated=True beams=12";
            AlmondAbutments = AlmondRoot.Add(new FakePart { Id = "Abutments#31", Offset = new[] { 0.0, 0, 0 }, Constructed = true });
            Bolt = AlmondRoot.Add(new FakePart { Id = "Bridge Abutment#32", Offset = new[] { -50.0, 3, -110 }, Parent = AlmondAbutments });
            AlmondSteel = AlmondRoot.Add(new FakePart { Id = "Steel#33", Offset = new[] { 0.0, 0, 0 }, Constructed = true });
            Truss = AlmondRoot.Add(new FakePart { Id = "Truss#34", Offset = new[] { -28.0, -1, -61 }, Parent = AlmondSteel });
            AlmondRoot.Cullers.Add(AlmondCuller);
            World.Objects[Almond] = new List<object> { AlmondRoot };
            World.PartsAt[Almond + "/Abutments"] = new List<object> { AlmondAbutments }; World.PartsAt[Almond + "/Abutments/Bridge Abutment"] = new List<object> { Bolt };
            World.PartsAt[Almond + "/Steel"] = new List<object> { AlmondSteel }; World.PartsAt[Almond + "/Steel/Truss"] = new List<object> { Truss };
            World.SetActive(Bridge1, true); World.SetActive(Plate, true); World.SetActive(AlmondRoot, true); World.Mutations = 0;
            var holds = new PartHolds();
            var scene = Scene = new SceneCapabilities(() => World.Maps, null);
            scene.Add(new SceneObjects(World, holds: holds)); scene.Add(new ChildObjects(World, holds));
            Engine = new PatchEngine(scene);
        }
        public double[] At(FakePart part) => World.ObservePart(part).Part.Placement.Position.ToArray();
        public double[] At(FakeGroup group) => World.Observe(group).Root.Placement.Position.ToArray();
        public double[] Culls() => BridgeCuller.Registered == null ? null : new[] { BridgeCuller.Registered[0] + World.Origin, BridgeCuller.Registered[1], BridgeCuller.Registered[2] };
        public bool CollidersFollow() => World.Observe(Bridge1).Colliders.All(c => c.BoundsFollow && c.Enabled);
        public string Where() => "bridge=" + N(At(Bridge1)) + "; steel=" + N(At(Steel)) + "; beam=" + N(At(Beam)) + "; plate=" + N(At(Plate)) + "; culls=" + (Culls() == null ? "none" : N(Culls())) + "; colliders follow=" + CollidersFollow();
    }
    static string N(IEnumerable<double> values) => String.Join(",", values.Select(v => Math.Round(v, 3).ToString("R", CultureInfo.InvariantCulture)));
    static string Mod(string id, string path, string structure, double[] position = null, bool? active = null) =>
        SceneMod(id, SceneName, path, "UnityEngine.Transform", structure, position, active: active);
    static string GroupMod(string id, string path, double[] position = null, bool? active = null) => Mod(id, path, SceneObjects.Structure, position, active);
    static string PartMod(string id, string path, double[] position = null, bool? active = null) => Mod(id, path, ChildObjects.Structure, position, active);
    static TargetIdentity GroupId(string path) => new TargetIdentity(SceneName, path, SceneObjects.ComponentType, SceneObjects.Structure);
    static TargetIdentity PartId(string path) => new TargetIdentity(SceneName, path, ChildObjects.ComponentType, ChildObjects.Structure);
    static readonly double[] Upright = { 0, 0, 0, 1 }, BridgeTarget = { 3500, 540, 4400 }, PlateTarget = { 5200, 529, 5700 }, BeamTarget = { 3560, 539, 4440 };
    static readonly double[] BridgeAuthored = { 3391, 532, 4315 }, PlateAuthored = { 5098, 529, 5667 }, BeamAuthored = { 3431, 531, 4344 };
    static readonly double[] BeamWithBridge = { BeamTarget[0] + BridgeTarget[0] - BridgeAuthored[0], BeamTarget[1] + BridgeTarget[1] - BridgeAuthored[1], BeamTarget[2] + BridgeTarget[2] - BridgeAuthored[2] };

    static void ConstructionMovesWithItsColliders() {
        var f = new Bridges();
        Assert(f.World.Observe(f.Bridge1).Colliders.Select(c => c.Id).SequenceEqual(new[] { "Abutments|BoxCollider#11", "Steel|BoxCollider#12" }), "Group observation lists bridge colliders");
        var doc = Doc(GroupMod("move-bryson", Bryson, BridgeTarget), GroupMod("move-plate", Girder, PlateTarget), PartMod("move-beam", Bryson + "/Steel/Plate Girder E (4)", BeamTarget));
        Assert(f.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied), "Rail bridge modifications apply");
        Assert(Near(f.At(f.Bridge1), BridgeTarget) && Near(f.At(f.Steel), BridgeTarget) && Near(f.At(f.Beam), BeamWithBridge) && Near(f.At(f.Plate), PlateTarget)
            && Near(f.Culls(), BridgeTarget) && f.CollidersFollow(), "Construction, parts, plate girder, culling, and colliders move to targets");
        var first = f.Where();
        Assert(f.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied) && f.Where() == first, "Repeated application accumulates no offset");
        var shifted = new Bridges(); shifted.World.Origin = 1010; shifted.Bridge1.Position[0] -= 10; shifted.Plate.Position[0] -= 10;
        Assert(shifted.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied) && N(shifted.At(shifted.Bridge1)) == N(BridgeTarget) && N(shifted.At(shifted.Beam)) == N(BeamWithBridge),
            "Load at another origin reaches the same map placements");
        var hidden = new Bridges();
        Assert(hidden.Engine.Apply(Doc(GroupMod("hide-bryson", Bryson, active: false))).Outcomes.Values.All(o => o.Applied) && !hidden.Bridge1.Active && hidden.Culls() == null,
            "Disabled construction holds no culling sphere");
    }

    static void ExplicitDisableHoldsAgainstTheController() {
        var f = new Bridges();
        Assert(f.Engine.Apply(Doc(PartMod("hide-steel", Bryson + "/Steel", active: false))).Outcomes["hide-steel"].Applied && !f.Steel.Active && f.World.Constructions.Held(f.Steel),
            "Disabling a switched part applies and holds it off");
        f.World.Controller(f.Steel, true);
        Assert(!f.Steel.Active, "Controller showing steel does not switch on disabled steel");
        Assert(f.Engine.Apply(Doc(PartMod("hide-steel", Bryson + "/Steel", active: false))).Outcomes["hide-steel"].Applied && !f.Steel.Active, "Repeated application keeps the hold");
        Assert(f.Engine.Apply(Doc(PartMod("show-steel", Bryson + "/Steel", active: true))).Outcomes["show-steel"].Applied && f.Steel.Active && !f.World.Diverted(f.Steel),
            "Enable returns steel to controller choice");
        f.World.Controller(f.Steel, false);
        Assert(!f.Steel.Active, "Controller switches enabled steel again");
        var hidden = new Bridges();
        hidden.Engine.Apply(Doc(PartMod("hide-steel", Bryson + "/Steel", active: false)));
        hidden.World.Controller(hidden.Steel, false);
        Assert(hidden.Engine.Apply(Doc(PartMod("show-steel", Bryson + "/Steel", active: true))).Outcomes["show-steel"].Applied
            && !hidden.Steel.Active && hidden.World.ObservePart(hidden.Steel).Part.Active == true, "Enable while controller hides steel leaves it hidden and reads enabled");
        Assert(f.Engine.Apply(Doc(PartMod("move-steel", Bryson + "/Steel", BeamTarget))).Outcomes["move-steel"].Applied && Near(f.At(f.Steel), BeamTarget), "Switched part moves");
        var group = new Bridges(); group.Bridge1.Constructed = true;
        Assert(group.Engine.Apply(Doc(GroupMod("hide-bryson", Bryson, active: false))).Outcomes["hide-bryson"].Applied && !group.Bridge1.Active, "Disabling switched top object applies");
        group.World.Controller(group.Bridge1, true);
        Assert(!group.Bridge1.Active && group.World.Observe(group.Bridge1).Root.Active == false, "Controller does not switch on disabled root");
        var flips = new Bridges(); flips.World.ConstructionFlips = true;
        Assert(flips.Engine.Apply(Doc(GroupMod("move-bryson", Bryson, BridgeTarget))).Outcomes["move-bryson"].Applied && !flips.Steel.Active, "Controller switching during move does not fail move");
        var failed = new Bridges(); failed.World.ThrowAfterPartPlacement = true;
        var outcome = failed.Engine.Apply(Doc(PartMod("hide-move-steel", Bryson + "/Steel", BeamTarget, false))).Outcomes["hide-move-steel"];
        failed.World.Controller(failed.Steel, true);
        Assert(!outcome.Applied && outcome.Failure == FailureKind.Restored && failed.Steel.Active && !failed.World.Constructions.Held(failed.Steel),
            "Failed disable is restored and controller switches steel again");
    }

    static void OwnCullingFollowsTheController() {
        var f = new Bridges();
        var far = new[] { -6206.0 + 600, 529, 608 + 400 };
        var bolt = new[] { -6206.0 - 450, 532, 608 - 500 };
        Assert(f.Engine.Apply(Doc(PartMod("move-steel", Almond + "/Steel", far), PartMod("move-bolt", Almond + "/Abutments/Bridge Abutment", bolt))).Outcomes.Values.All(o => o.Applied),
            "Steel and bolt move outside top scene object's sphere");
        FakeRegistration Own(FakePart part) => f.World.Native.Registered.SingleOrDefault(r => r.Owner == part);
        Assert(Own(f.AlmondSteel) != null && Own(f.Bolt) != null && f.World.Culling.Desired(f.AlmondSteel) != null && f.World.Culling.Desired(f.AlmondAbutments) != null
            && f.World.Diverted(f.AlmondSteel) && f.World.Diverted(f.AlmondAbutments), "Moved steel and bolt have own spheres and diverted controller writes");
        f.World.Controller(f.AlmondSteel, false);
        f.World.Show(Own(f.AlmondSteel), false); f.World.Show(Own(f.AlmondSteel), true);
        Assert(!f.AlmondSteel.Active, "Steel stays hidden when own sphere comes into view");
        f.World.Controller(f.AlmondSteel, true);
        Assert(f.AlmondSteel.Active, "Controller shows steel while sphere is in view");
        f.World.Show(Own(f.AlmondSteel), false); Assert(!f.AlmondSteel.Active, "Out of view, own culling hides steel");
        f.World.Show(Own(f.AlmondSteel), true); Assert(f.AlmondSteel.Active, "In view again, steel shows as controller chose");
        f.World.Controller(f.AlmondAbutments, false);
        f.World.Show(Own(f.Bolt), false); f.World.Show(Own(f.Bolt), true);
        Assert(!f.AlmondAbutments.Active, "Abutments above moved bolt stay as controller chose");
        Assert(f.Engine.Apply(Doc(PartMod("hide-steel", Almond + "/Steel", far, false))).Outcomes["hide-steel"].Applied && !f.AlmondSteel.Active && Own(f.AlmondSteel) == null,
            "Disabled culled steel holds no own sphere");
        f.World.Controller(f.AlmondSteel, true); Assert(!f.AlmondSteel.Active, "Disabled steel stays off against controller");
        Assert(f.Engine.Apply(Doc(PartMod("show-steel", Almond + "/Steel", far, true))).Outcomes["show-steel"].Applied && f.AlmondSteel.Active, "Enable shows steel as controller chose");
        Assert(f.Engine.Apply(Doc(PartMod("back-steel", Almond + "/Steel", new[] { -6206.0, 529, 608 }))).Outcomes["back-steel"].Applied
            && f.World.Culling.Desired(f.AlmondSteel) == null && !f.World.Diverted(f.AlmondSteel), "Steel back in root sphere returns to controller");
        f.World.Controller(f.AlmondSteel, false);
        Assert(!f.AlmondSteel.Active, "Controller switches steel directly again");
    }

    static void OwnCullingTakesOverAnObjectOutOfView() {
        var f = new Bridges();
        var far = new[] { -6206.0 + 600, 529, 608 + 400 };
        f.World.HideSpheresOnApply = true;
        Assert(f.Engine.Apply(Doc(PartMod("move-steel", Almond + "/Steel", far))).Outcomes["move-steel"].Applied, "Steel moves outside root sphere");
        var own = f.World.Native.Registered.Single(r => r.Owner == f.AlmondSteel);
        Assert(!f.AlmondSteel.Active && f.World.Diverted(f.AlmondSteel), "Out of view, own culling holds steel off and takes controller writes");
        f.World.Controller(f.AlmondSteel, false); f.World.Show(own, true);
        Assert(!f.AlmondSteel.Active, "Controller hide while out of view persists in view");
        f.World.Controller(f.AlmondSteel, true);
        Assert(f.AlmondSteel.Active, "Controller show shows steel in view");
    }

    static void RailBridgesFollowTrack() {
        var anchor = TrackAnchor.At(new TrackLocation("S1", "a", 10));
        foreach (var target in new[] { GroupId(Bryson), PartId(Bryson + "/Steel") }) {
            var group = target.Structure == SceneObjects.Structure;
            var f = new Bridges();
            var tracks = new TrackScene();
            tracks.Poses["S1|a|10"] = new TrackPose(new[] { 2391.0, 534, 4315 }, Upright);
            f.Scene.Tracks = tracks;
            var editor = new NativeMapEditor(); var store = new Store();
            var session = new PatchEditingSession(f.Engine, editor, store); editor.Session = session;
            var initial = group ? f.At(f.Bridge1) : f.At(f.Steel);
            Assert(session.Follow(target, anchor).Applied && Near(group ? f.At(f.Bridge1) : f.At(f.Steel), initial), target.Path + " starts following without moving");
            tracks.Poses["S1|a|10"] = new TrackPose(new[] { 2416.0, 534, 4315 }, Upright);
            var moved = session.ReconcileTrackFollowing().Single().Value;
            var expected = new[] { initial[0] + 25, initial[1], initial[2] };
            Assert(moved.Applied && Near(f.At(f.Steel), expected) && Near(f.At(f.Bridge1), group ? expected : BridgeAuthored), target.Path + " moves with track");
            Assert(editor.Save() == null && store.Patch.Contains("trackFollowing"), target.Path + " saves following placement");
            var fresh = new Bridges(); fresh.Scene.Tracks = tracks;
            var reloaded = fresh.Engine.Apply(store.Patch).Outcomes.Values.Single();
            Assert(reloaded.Applied && Near(fresh.At(fresh.Steel), expected) && Near(fresh.At(fresh.Bridge1), group ? expected : BridgeAuthored), target.Path + " reloads at saved offset");
        }
    }

    static void SeparateTrackSceneryStays() {
        var f = new Bridges(); f.World.DisturbScenery = true;
        var outcome = f.Engine.Apply(Doc(GroupMod("move-bryson", Bryson, BridgeTarget))).Outcomes["move-bryson"];
        Assert(!outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup, "Changed separate track scenery fails move: " + outcome.Failure + " / " + outcome.Error);
    }

    const string Key = "author/pack";
    static string Depending(string item, string on) => item.Replace("\"dependsOn\":[]", "\"dependsOn\":[\"" + on + "\"]");
    static void LoadFailuresShowAsNotApplied() {
        var f = new Bridges(); f.World.DetachCollider = true;
        var text = Doc(GroupMod("move-bryson", Bryson, BridgeTarget), Depending(GroupMod("move-plate", Girder, PlateTarget), "move-bryson"));
        var load = f.Engine.Apply(text, Key);
        Assert(load.Outcomes["move-bryson"].Failure == FailureKind.Restored && load.Outcomes["move-plate"].Failure == FailureKind.DependencyFailed,
            "Load fails move after mutation and dependent move by dependency");
        Assert(f.Engine.Apply(text, Key).Outcomes["move-bryson"].Failure == FailureKind.AlreadyFailed, "Second apply in same load reports AlreadyFailed");
        var session = new PatchEditingSession(f.Engine, new NativeMapEditor(), new Store { Patch = text }, scenePatchFileKey: Key);
        var bryson = session.NotApplied(GroupId(Bryson)); var plate = session.NotApplied(GroupId(Girder));
        Assert(bryson?.Kind == FailureKind.Restored && session.Refusal(GroupId(Bryson)) == null && plate?.Kind == FailureKind.DependencyFailed,
            "Failed/restored and dependency-failed show as not applied");
        Assert(session.Changes(GroupId(Bryson)).Single().StartsWith(FailureLabels.Of(FailureKind.Restored), StringComparison.Ordinal)
            && session.Changes(GroupId(Girder)).Single().StartsWith(FailureLabels.Of(FailureKind.DependencyFailed), StringComparison.Ordinal),
            "Changes tab names each failure kind");
        Assert(ReferenceEquals(CommandBand.Badges(true, false, CommandBand.ShownFailure(true, bryson.Kind)).Single(), CommandBand.NotApplied)
            && CommandBand.RowMarkers(false, true, false, CommandBand.ShownFailure(true, plate.Kind)) == "\u00d7", "Both show the not applied badge and marker");
    }

    static void ReadAgainShowsItsFailures() {
        var f = new Bridges(); f.World.DetachCollider = true;
        var store = new Store { Patch = "{ not a scene patch file" };
        var session = new PatchEditingSession(f.Engine, new NativeMapEditor(), store, scenePatchFileKey: Key);
        Assert(session.Blocked != null, "Session starts protected");
        store.Patch = Doc(GroupMod("move-bryson", Bryson, BridgeTarget));
        var reread = session.Reread(true);
        Assert(reread.Applied && session.LastReread.Outcomes["move-bryson"].Failure == FailureKind.Restored && session.NotApplied(GroupId(Bryson))?.Kind == FailureKind.Restored,
            "Read again applies the file and shows the failure");
    }

    static void ImportClearsOnlyWhatItApplied() {
        const string Gone = Large + "Gone Bridge";
        var f = new Bridges(); f.World.DetachCollider = true;
        var text = Doc(GroupMod("move-bryson", Bryson, BridgeTarget), GroupMod("move-gone", Gone, BridgeTarget));
        f.Engine.Apply(text, Key);
        var store = new Store { Patch = text }; var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store, scenePatchFileKey: Key); mapEditor.Session = session;
        Assert(session.NotApplied(GroupId(Bryson))?.Kind == FailureKind.Restored && session.NotApplied(GroupId(Gone))?.Kind == FailureKind.Refused, "Both load failures show");
        f.World.DetachCollider = false;
        void Import(string patch, string step) {
            store.Patch = patch; session.CheckFileVersion();
            Assert(session.OpenImport().Applied && session.ApplyImport().Applied, step + ": Import opens and applies");
        }
        var other = new[] { 3510.0, 540, 4400 };
        Import(Doc(GroupMod("move-bryson", Bryson, other), GroupMod("move-gone", Gone, other)), "First import");
        Assert(session.NotApplied(GroupId(Bryson)) == null && Near(f.At(f.Bridge1), other), "Applied entry clears its failure");
        Assert(session.LastImport.NotApplied.Any(line => line.StartsWith("move-gone", StringComparison.Ordinal)), "Unresolved entry is kept but not applied");
        Import(Doc(GroupMod("move-bryson", Bryson, other), GroupMod("move-gone", Gone, BridgeTarget)), "Second import");
        Assert(session.NotApplied(GroupId(Gone))?.Kind == FailureKind.Refused, "Back at loaded entry, unresolved modification shows load refusal again");
    }

    static void FailuresRestoreColliderState() {
        var refused = new Bridges(); refused.World.Refused = "The group's scene is not loaded";
        var outcome = refused.Engine.Apply(Doc(GroupMod("move-bryson", Bryson, BridgeTarget))).Outcomes["move-bryson"];
        Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && refused.World.Mutations == 0 && Near(refused.At(refused.Bridge1), BridgeAuthored) && Near(refused.Culls(), BridgeAuthored),
            "Preflight refusal leaves bridge untouched");

        foreach (var (name, setup, mod, id, verify) in new (string, Action<Bridges>, string, string, Action<Bridges>)[] {
            ("detached collider", f => f.World.DetachCollider = true, GroupMod("move-bryson", Bryson, BridgeTarget, false), "move-bryson",
                f => Assert(Near(f.At(f.Bridge1), BridgeAuthored) && f.Bridge1.Active && Near(f.Culls(), BridgeAuthored) && f.CollidersFollow(), "Restored bridge, culling, and colliders")),
            ("changed collider shape", f => f.World.ChangeColliderShape = true, PartMod("move-beam", Bryson + "/Steel/Plate Girder E (4)", BeamTarget), "move-beam",
                f => Assert(Near(f.At(f.Beam), BeamAuthored), "Restored beam")),
            ("post-placement throw", f => f.World.ThrowAfterPlacement = true, GroupMod("move-bryson", Bryson, BridgeTarget, false), "move-bryson",
                f => Assert(Near(f.At(f.Bridge1), BridgeAuthored) && f.Bridge1.Active && f.CollidersFollow(), "Restored bridge after throw"))
        }) {
            var f = new Bridges(); setup(f);
            outcome = f.Engine.Apply(Doc(mod)).Outcomes[id];
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Restored, name + ": restores on failure, got " + outcome.Failure);
            verify(f);
        }

        var stuck = new Bridges(); stuck.World.DetachCollider = stuck.World.KeepColliderDetached = true;
        outcome = stuck.Engine.Apply(Doc(GroupMod("move-bryson", Bryson, BridgeTarget))).Outcomes["move-bryson"];
        Assert(!outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup, "Incomplete cleanup is reported");
        stuck.World.KeepColliderDetached = false; var mutations = stuck.World.Mutations;
        var retry = stuck.Engine.Apply(Doc(GroupMod("again", Bryson, BridgeTarget))).Outcomes["again"];
        Assert(!retry.Applied && retry.Failure == FailureKind.Blocked && stuck.World.Mutations == mutations, "Retry on affected bridge is blocked");
    }

    static void InventoryListsEachConstructionOnceWithItsParts() {
        var verdicts = SceneObjectRules.Classify(World());
        foreach (var path in new[] { Bryson, Almond, Girder }) {
            var found = verdicts.Where(v => v.Path == path).ToArray();
            Assert(found.Length == 1 && found[0].Disposition == GroupDisposition.Group && found[0].Category == SceneObjectCategories.Bridge && found[0].Subcategory == SceneObjectCategories.RailBridges,
                path + " is listed once under Bridge / Rail bridges");
        }
        Assert(At(verdicts, Almond + "/Abutments") == null && At(verdicts, Almond + "/Steel") == null, "Almond Bridge parts are no top scene objects");
        var parts = SceneObjectRules.Parts(verdicts).Where(p => p.Disposition == PartDisposition.Part).ToArray();
        foreach (var path in new[] { Almond + "/Abutments", Almond + "/Steel", Almond + "/Steel/Truss", Bryson + "/Abutments", Bryson + "/Steel", Bryson + "/Steel/Plate Girder E (4)" })
            Assert(parts.Count(p => p.Path == path) == 1 && parts.Single(p => p.Path == path).GroupPath == (path.StartsWith(Almond, StringComparison.Ordinal) ? Almond : Bryson), path + " is one part of its construction");
        Assert(!parts.Any(p => p.Path == Bryson + "/Steel/Plate Girder W"), "Duplicate girder paths are no parts");
        Assert(parts.Where(p => p.GroupPath == Girder).Select(p => p.Node.Name).SequenceEqual(GirderNames), "Plate girder bridge lists five panels and two ends");
        Assert(SceneObjectRules.PartName(Almond, Almond + "/Steel") == "Almond Bridge / Steel", "Part is named with its construction");
        var other = At(SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Sylva", new Node("Tipple Scenery", new Node("Beam").Solid()).With(Controller))))), Large + "Sylva/Tipple Scenery");
        Assert(other?.Disposition == GroupDisposition.InspectionOnly && other.Reason == SceneObjectRules.ConstructionOutsideBridge && other.ReasonIsSentence,
            "Controller outside supported rail bridge stays inspection only");
        var masked = At(SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Other Bridge", new Node("Deck").Solid().With("Character.SpawnPoint"))
            .With(RendererCuller, Controller)))), Large + "Other Bridge");
        Assert(masked?.Disposition == GroupDisposition.InspectionOnly && masked.Subcategory == SceneObjectCategories.RailBridges, "Excluded kind keeps rail bridge inspection only under Rail bridges");
        Assert(SceneObjectRules.TrackOwnedRefusal(new[] { "UnityEngine.MeshRenderer", Controller }) == null, "Construction controller is no track-owned component");
        Assert(SceneObjectRules.TrackOwnedRefusal(new[] { "UnityEngine.MeshRenderer", "AutoTrestle.AutoTrestle" }).Contains("AutoTrestle.AutoTrestle")
            && SceneObjectRules.TrackOwnedRefusal(new[] { "Track.TrackSegment" }) != null, "Generated trestle or track component refuses the bridge");
        var road = At(verdicts, Large + "Almond/Almond Road Bridge");
        Assert(road?.Disposition == GroupDisposition.Group && road.Subcategory == SceneObjectCategories.RoadBridges, "Road bridge stands under Road bridges");
    }
}
