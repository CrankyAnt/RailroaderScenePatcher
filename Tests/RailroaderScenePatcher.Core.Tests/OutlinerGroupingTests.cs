// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using OutlineNode = RailroaderScenePatcher.Core.Scene.InventoryPresentationState.OutlineNode;

static class OutlinerGroupingTests {
    const string SceneName = "scene", Baked = SceneObjectRules.Family, Bryson = "World/Large Scenery/Bryson/",
        Dealer = Bryson + "Bryson Coal Dealer", Signs = Bryson + "Bryson Signs",
        Allen = "World/Roads Sylva/Grade Crossing - Allen", Stenzel = "World/Roads Whittier/Crossing Unprotected - Stenzel";

    static SceneObservation Entry(string path, string family, double x, double z, string category = null, string groupPath = null,
        string holderPath = null, string only = null, string[] problems = null, string padMarkerId = null, string displayName = null,
        string subcategory = null, bool crossbuck = false) =>
        new SceneObservation(new object(), new TargetIdentity(SceneName, path, "UnityEngine.Transform", padMarkerId: padMarkerId),
            family, true, new[] { x, 10, z }, new double[] { 0, 0, 0, 1 }, Array.Empty<string>(), Array.Empty<string>(),
            problems ?? Array.Empty<string>(), only ?? "Placement", new SceneObservationDetails {
                InspectionOnly = only, DisplayName = displayName, GroupPath = groupPath, Category = category, Subcategory = subcategory, HolderPath = holderPath, Crossbuck = crossbuck
            });

    sealed class World : IOutlinerScene {
        public string WorldKey => "world";
        public Dictionary<string, double[]> Moved = new Dictionary<string, double[]>();
        public double[] Displacement(SceneObservation entry) => Moved.TryGetValue(entry.Identity.Path, out var by) ? by : null;
        public IHierarchyNode Facts(SceneObservation entry) => entry.Identity.Path.EndsWith("Loc: Connelly", StringComparison.Ordinal) ? new Node("Loc: Connelly").With(SceneObjectRules.RendererCuller) : null;
        public double[] Bounds(SceneObservation entry) => null;
        public IEnumerable<PlaceSource> PlaceSources(IReadOnlyList<SceneObservation> entries, List<string> notes) => new[] {
            new PlaceSource(PlaceSourceKind.MapDataArea, "Bryson", new[] { 4400.0, 5400 }), new PlaceSource(PlaceSourceKind.MapDataArea, "Sylva", new[] { 25000.0, -800 }),
            new PlaceSource(PlaceSourceKind.MapDataArea, "Whittier", new[] { 12300.0, 5800 }), new PlaceSource(PlaceSourceKind.MapDataArea, "Connelly Creek", new[] { 12500.0, 2500 }),
            new PlaceSource(PlaceSourceKind.MapLabel, "Log Camp", new[] { 7300.0, 4350 }), new PlaceSource(PlaceSourceKind.MapLabel, "Connelly", new[] { 11277.0, 3799 }),
        };
    }

    static string Shape(IEnumerable<OutlineNode> nodes) =>
        String.Join(" ", nodes.Select(n => (n.Row == null ? "[" + n.Label + "]" : n.Label + (n.Context ? "~" : "")) + (n.Children.Count == 0 ? "" : "{" + Shape(n.Children) + "}")));

    static OutlineNode Find(IEnumerable<OutlineNode> nodes, string label) {
        foreach (var node in nodes) { if (node.Label == label) return node; var below = Find(node.Children, label); if (below != null) return below; }
        return null;
    }

    static void WithWorld(FakeInspectionScene scene, World world, Action<SceneInventory> body, bool byPlace = false) {
        var inventory = new SceneInventory(scene); inventory.Refresh();
        OutlinerGrouping.InvalidatePlaces(); OutlinerGrouping.Scene = world; OutlinerGrouping.LogPending = false; OutlinerGrouping.ByPlace = byPlace;
        try { body(inventory); } finally { OutlinerGrouping.Scene = null; OutlinerGrouping.ByPlace = false; OutlinerGrouping.LogPending = true; OutlinerGrouping.InvalidatePlaces(); }
    }

    static void InspectionOnlyRowsStandUnderTheirCategory() {
        var scene = new FakeInspectionScene();
        string groupReason = CommandBand.NotYetSupported("bridges with a moving span"), familyReason = CommandBand.InspectionOnlyRefusal("Odd fixture", false).Detail;
        var swing = Entry(Bryson + "Swing Bridge", Baked, 4450, 5450, "Bridge", only: groupReason, subcategory: "Rail bridges");
        var girder = Entry(Bryson + "Bridge 9", Baked, 4460, 5460, "Bridge", subcategory: "Rail bridges");
        var road = Entry("World/Large Scenery/Sylva/Sylva Road Bridge", Baked, 25040, -840, "Bridge", subcategory: "Road bridges");
        var stand = Entry("World/Large Scenery/Sylva/Odd Fixture", "Odd fixture", 25050, -850, only: familyReason);
        var thing = Entry("World/Large Scenery/Sylva/Thing", Baked, 25060, -860, SceneObjectCategories.Unclassified);
        var masked = Entry("World/Large Scenery/Sylva/Masked Thing", Baked, 25070, -870, only: CommandBand.NotYetSupported("groups with a spawn point"));
        scene.Objects.AddRange(new[] { swing, girder, road, stand, thing, masked });
        WithWorld(scene, new World(), inventory => {
            var all = OutlinerGrouping.Rows(inventory, "", OutlinerFilter.All, null, null);
            var tree = OutlinerGrouping.Build(all, inventory.Entries, "", false, null);
            Check(Shape(new[] { Find(tree.Tops, "Bridge") }) == "[Bridge]{[Rail bridges]{[Bryson]{Bridge 9 Swing Bridge}} [Road bridges]{[Sylva]{Sylva Road Bridge}}}"
                && Shape(new[] { Find(tree.Tops, SceneObjectCategories.Unclassified) }) == "[Unclassified]{[Sylva]{Masked Thing Odd Fixture Thing}}"
                && !tree.Tops.Any(t => t.Label.IndexOf("Inspection only", StringComparison.OrdinalIgnoreCase) >= 0), "By-category inspection-only");
            OutlinerGrouping.ByPlace = true;
            var byPlace = OutlinerGrouping.Build(all, inventory.Entries, "", false, null);
            Check(Shape(new[] { Find(byPlace.Tops, "Bryson") }) == "[Bryson]{[Bridge]{[Rail bridges]{Bridge 9 Swing Bridge}}}"
                && Shape(new[] { Find(Find(byPlace.Tops, "Sylva").Children, SceneObjectCategories.Unclassified) }) == "[Unclassified]{Masked Thing Odd Fixture Thing}"
                && swing.InspectionOnly == groupReason && stand.InspectionOnly == familyReason && masked.InspectionOnly != null
                && girder.InspectionOnly == null && thing.InspectionOnly == null, "By-place inspection-only");
        });
    }

    static void AModObjectAndItsPartsCountAsAdded() {
        const string secondMod = "othermod/rail-extras";
        var session = new PatchEditingSession(new ModObjectTests.Loaded().Engine, new NativeMapEditor(), new Store(), LoadedMod.PatcherId, "crankyant/fixed-placement-fixture");
        var modId = session.ModId;
        Check(modId == "crankyant/fixed-placement-fixture", "Edited mod ID");
        var copy = ModObjects.Path(Stenzel, modId, "mod-object-crossing-unprotected---stenzel");
        var foreign = ModObjects.Path(Stenzel, secondMod, "mod-object-crossing-unprotected---stenzel");
        var copied = new[] {
            Entry(copy + "/Sign-Crossing0 (1)", Baked, 12350, 5810, "Grade crossing", crossbuck: true),
            Entry(copy + "/Sign-Crossing0 (2)", Baked, 12350, 5812, "Grade crossing", crossbuck: true),
            Entry(copy + "/Crossing Pad", "Crossing pad marker", 12350, 5814, problems: new[] { "unbound" }),
        };
        var theirs = new[] { Entry(foreign + "/Sign-Crossing0 (1)", Baked, 12380, 5810, "Grade crossing", crossbuck: true), Entry(foreign + "/Crossing Pad", "Crossing pad marker", 12380, 5814) };
        var own = new[] { Entry(Stenzel + "/Sign-Crossing0 (1)", Baked, 12310, 5810, "Grade crossing", crossbuck: true), Entry(Stenzel + "/Crossing Pad", "Crossing pad marker", 12310, 5814) };
        var scene = new FakeInspectionScene(); scene.Objects.AddRange(own.Concat(copied).Concat(theirs));
        WithWorld(scene, new World(), inventory => {
            var target = CrossingObjectScene.Identity(SceneName, copy, null);
            Func<SceneObservation, bool> changed = row => TargetIdentity.SameObject(target, row.Identity);
            bool Added(SceneObservation row) => InventoryPresentationState.IsAdded(row, modId);
            var rows = OutlinerGrouping.Rows(inventory, "", OutlinerFilter.Changed, InventoryPresentationState.ChangedOrMade(changed, modId), null);
            Check(inventory.Entries.All(row => !changed(row)) && rows.Select(r => r.Identity.Path).SequenceEqual(copied.Select(r => r.Identity.Path))
                && copied.All(Added) && !own.Any(Added) && !theirs.Any(Added) && OutlinerGrouping.Build(rows, inventory.Entries, "", true, null).Listed == copied.Length, "Changed/Added for edited mod");
            var second = OutlinerGrouping.Rows(inventory, "", OutlinerFilter.Changed, InventoryPresentationState.ChangedOrMade(_ => false, secondMod), null);
            Check(second.SequenceEqual(theirs) && theirs.All(r => InventoryPresentationState.IsAdded(r, secondMod)) && !copied.Any(r => InventoryPresentationState.IsAdded(r, secondMod))
                && OutlinerGrouping.Rows(inventory, "", OutlinerFilter.Changed, InventoryPresentationState.ChangedOrMade(null, null), null).Count == 0
                && !copied.Concat(theirs).Any(r => InventoryPresentationState.IsAdded(r, null) || InventoryPresentationState.IsAdded(r, "")), "Second mod / null mod");
            var other = ModObjects.Path(Dealer, modId, "mod-object-bryson-coal-dealer");
            Check(Added(Entry(other, Baked, 0, 0)) && Added(Entry(other + "/Heap", Baked, 0, 0, groupPath: other)) && !Added(Entry(Dealer, Baked, 0, 0)) && !Added(null)
                && !copied.Any(r => InventoryPresentationState.IsAdded(r, LoadedMod.PatcherId))
                && OutlinerGrouping.Rows(inventory, "", OutlinerFilter.Changed, InventoryPresentationState.ChangedOrMade(_ => false, LoadedMod.PatcherId), null).Count == 0
                && ModObjects.MadeBy(copy, modId) && ModObjects.MadeBy(copy + "/Crossing Pad", modId) && !ModObjects.MadeBy(foreign, modId) && !ModObjects.MadeBy(Stenzel, modId) && !ModObjects.MadeBy(copy, null), "MadeBy and PatcherId");
        });
    }

    static void AMovedObjectIsListedWhereItNowStands() {
        const string far = "World/Large Scenery/Bryson/Bryson Signs/Speed 40", near = "World/Large Scenery/Bryson/Bryson Signs/Speed 25", judson = "World/Signs/Loc: Judson", shed = "World/Rocks/Shed";
        var scene = new FakeInspectionScene(); var world = new World();
        scene.Objects.AddRange(new[] { Entry(far, "Generic track marker", 4450, 5450), Entry(near, "Generic track marker", 4500, 5500), Entry(judson, "Location sign", -9000, -3000), Entry(shed, Baked, -9100, -3000, "Road scenery") });
        WithWorld(scene, world, inventory => {
            string PlaceOf(OutlinerGrouping.Result tree, string label) => tree.Tops.FirstOrDefault(t => Find(t.Children, label) != null)?.Label;
            OutlinerGrouping.Result Tree() => OutlinerGrouping.Build(OutlinerGrouping.Rows(inventory, "", OutlinerFilter.All, null, null), inventory.Entries, "", false, null);
            var before = Tree();
            Check(PlaceOf(before, "Speed 40") == "Bryson" && PlaceOf(before, "Speed 25") == "Bryson" && PlaceOf(before, "Loc: Judson") == "Judson" && PlaceOf(before, "Shed") == "Judson", "Initial places");
            world.Moved[far] = new[] { 6800.0 - 4450, 4500.0 - 5450 }; world.Moved[near] = new[] { 400.0, 0 }; world.Moved[judson] = new[] { 34000.0, 2000 };
            scene.Objects[0] = Entry(far, "Generic track marker", 6800, 4500); scene.Objects[1] = Entry(near, "Generic track marker", 4900, 5500); scene.Objects[2] = Entry(judson, "Location sign", 25000, -1000);
            inventory.Refresh();
            foreach (var invalidating in new[] { false, true }) {
                if (invalidating) OutlinerGrouping.InvalidatePlaces();
                var t = Tree();
                Check(PlaceOf(t, "Speed 40") == "Log Camp" && PlaceOf(t, "Speed 25") == "Bryson" && PlaceOf(t, "Loc: Judson") == "Sylva"
                    && PlaceOf(t, "Shed") == "Judson" && Find(t.Tops, "Speed 40") != null, "Moved places");
            }
        }, byPlace: true);
    }

    static void ExpansionStateRules() {
        var exp = new OutlinerExpansion();
        Check(!exp.Update("", null, Array.Empty<string>()).ForceExpand && exp.Update("Bridge", null, Array.Empty<string>()).ForceExpand && exp.Update("Swing Bridge", null, Array.Empty<string>()).ForceExpand, "Search ForceExpand");
        var clearedNoSel = exp.Update("", null, Array.Empty<string>());
        Check(!clearedNoSel.ForceExpand && clearedNoSel.OpenPath.Count == 0 && !clearedNoSel.ScrollToSelection, "Cleared without selection");

        exp = new OutlinerExpansion(); var path = new[] { "Bridge", "Rail bridges", "Bryson", "Bridge 9" };
        Check(!exp.Update("", "Girder", path).ScrollToSelection, "Normal selection no scroll");
        var s = exp.Update("Girder", "Girder", path); Check(s.ForceExpand && s.OpenPath.Count == 0 && !s.ScrollToSelection, "Search keeps OpenPath empty");
        var c = exp.Update("", "Girder", path); Check(!c.ForceExpand && c.OpenPath.SequenceEqual(path) && c.ScrollToSelection, "Cleared search scrolls");
        var p = exp.Update("", "Girder", path); Check(!p.ForceExpand && p.OpenPath.Count == 0 && p.ScrollToSelection, "Pending scroll");
        exp.FinishScroll();
        var f = exp.Update("", "Girder", path); Check(!f.ForceExpand && f.OpenPath.Count == 0 && !f.ScrollToSelection, "FinishScroll stops scroll");

        exp = new OutlinerExpansion(); exp.Update("", "Bridge 9", new[] { "Bridge", "Rail bridges", "Bryson" });
        var same = exp.Update("", "Bridge 9", new[] { "Bridge", "Rail bridges", "Bryson" });
        var moved = exp.Update("", "Bridge 9", new[] { "Bridge", "Rail bridges", "Sylva" });
        Check(!same.ForceExpand && same.OpenPath.Count == 0 && moved.OpenPath.SequenceEqual(new[] { "Bridge", "Rail bridges", "Sylva" }) && !moved.ScrollToSelection, "Selection move opens path");
    }

    public static void Run() {
        ExpansionStateRules();
        var scene = new FakeInspectionScene();
        var dealer = Entry(Dealer, Baked, 4410, 5410, "Industry building");
        var yardLimit = Entry(Signs + "/Yard Limit", "Generic track marker", 4300, 5300);
        var board = Entry("World/Signs/Loc: Connelly", "Location sign", 12040, 5565, problems: new[] { "The board's mask is missing" });
        var shed = Entry("World/Large Scenery/Sylva/Sylva Shed", Baked, 25020, -820, only: "map icon");
        var iconSigns = Entry("World/Large Scenery/Sylva/Depot Signs", Baked, 25030, -830, "Sign", only: "map icon");
        scene.Objects.AddRange(new[] {
            Entry(Dealer + "/Heap", Baked, 4411, 5411, groupPath: Dealer), dealer,
            Entry(Bryson + "Tall Post Shade (1)", Baked, 4420, 5420, "Lights"), Entry(Bryson + "Tall Post Shade", Baked, 4430, 5430, "Lights"),
            Entry("World/Large Scenery/Sylva/Tall Post Shade", Baked, 25010, -810, "Lights"), shed, Entry(Bryson + "Bryson Yard/Tall Post Shade", Baked, 4440, 5440, "Lights"),
            iconSigns, Entry(Signs, Baked, 0, 0, "Sign", only: "group"), yardLimit,
            Entry(Allen, "Grade crossing controller", 25100, -700), Entry(Allen + "/Track 1 East", "Track span", 25101, -701, holderPath: Allen),
            Entry(Allen + "/Signal 1/Signal 1", "Crossing mast", 25102, -702), Entry(Allen + "/Crossing Pad", "Crossing pad marker", 25103, -703),
            Entry(Stenzel + "/Sign-Crossing0 (2)", Baked, 12310, 5812, "Grade crossing", crossbuck: true), Entry(Stenzel + "/Sign-Crossing0 (1)", Baked, 12310, 5810, "Grade crossing", crossbuck: true),
            Entry(Stenzel + "/Crossing Pad", "Crossing pad marker", 12310, 5814), Entry(Stenzel + "/Whistle Sign E", "Generic track marker", 12400, 5900),
            board, Entry("World/Mile Posts/T-10", "Milepost", 4500, 5500), Entry("World/Mile Posts/T-2", "Milepost", 4510, 5510),
            Entry("World/Mile Posts/T-11", "Milepost", 25200, -600), Entry("World/Mile Posts/T-12", "Milepost", 25210, -610),
            Entry("Ops/OpsTrackSpans/Span-a", "Track span", 0, 0),
        });
        WithWorld(scene, new World(), inventory => {
            var all = OutlinerGrouping.Rows(inventory, "", OutlinerFilter.All, null, null);
            var tree = OutlinerGrouping.Build(all, inventory.Entries, "", false, null);
            Check(tree.Tops.Select(t => t.Label).SequenceEqual(new[] { "Grade crossing", "Industry building", "Lights", "Mileposts", "Sign" })
                && Shape(new[] { tree.Tops[1] }) == "[Industry building]{[Bryson]{Bryson Coal Dealer{Heap}} [Sylva]{Sylva Shed}}"
                && Shape(new[] { tree.Tops[2] }) == "[Lights]{[Bryson]{Tall Post Shade Tall Post Shade Tall Post Shade (1)} [Sylva]{Tall Post Shade}}", "Category shapes");
            var twins = Find(tree.Tops[2].Children, "Bryson").Children.Where(n => n.Label == "Tall Post Shade").ToArray();
            Check(twins.Length == 2 && twins[0].Key != twins[1].Key && twins[0].Row.Identity.Path == Bryson + "Bryson Yard/Tall Post Shade", "Twin keys and path order");
            var shedRow = Find(tree.Tops, "Sylva Shed");
            Check(ReferenceEquals(shedRow?.Row, shed) && shedRow.Row.InspectionOnly != null
                && ReferenceEquals(Find(tree.Tops, "Depot Signs")?.Row, iconSigns) && tree.Signs.Hidden.Single().Identity.Path == Signs
                && Find(tree.Tops, "Bryson Signs") == null && Find(tree.Tops, "Span-a") == null
                && OutlinerGrouping.HiddenCount(inventory.Entries) == 2 && tree.Listed == inventory.Entries.Count - 2 && tree.Unplaced == 0, "Hidden rows and counts");

            var mileposts = tree.Tops.Single(t => t.Label == "Mileposts"); var sign = tree.Tops.Single(t => t.Label == "Sign");
            Check(Shape(new[] { mileposts }) == "[Mileposts]{[Bryson]{T-2 T-10} [Sylva]{T-11 T-12}}"
                && Find(sign.Children, "T-2") == null && Find(sign.Children, "Mileposts") == null && sign.Children.All(c => c.Key.Contains("/" + OutlineTree.PlaceKey))
                && Shape(new[] { Find(sign.Children, "Connelly Creek") }) == "[Connelly Creek]{Loc: Connelly}"
                && Find(Find(sign.Children, "Bryson").Children, "Yard Limit") != null && Find(sign.Children, "Whistle Sign E") != null, "Mileposts and signs");

            var controller = Find(tree.Tops, "Grade Crossing - Allen");
            Check(controller?.Row != null && controller.Children.Select(c => c.Label).SequenceEqual(new[] { "Signal 1", "Crossing Pad", "Track 1 East" }) && controller.Count == 4
                && OutlinerGrouping.CrossingPartLabels(controller.Children.Where(c => c.Row.Family != SceneFamilies.TrackSpan).Reverse().Select(c => c.Row)).SequenceEqual(new[] { "Signal 1", "Crossing Pad" }), "Controller children and order");

            var crossing = Find(tree.Tops, "Crossing Unprotected - Stenzel");
            Check(crossing != null && crossing.Row == null && crossing.Children.Select(c => c.Label).SequenceEqual(new[] { "Sign-Crossing0 (1)", "Sign-Crossing0 (2)", "Crossing Pad" }) && crossing.Count == 3
                && tree.GroupNodes.TryGetValue(crossing.Key, out var node) && node.Label == crossing.Label && Math.Abs(node.Point[0] - 12310) < 0.01 && Math.Abs(node.Point[2] - 5812) < 0.01
                && Find(tree.Tops, "Whittier").Children.Contains(crossing), "Unprotected crossing node");

            OutlinerGrouping.ByPlace = true;
            var byPlace = OutlinerGrouping.Build(all, inventory.Entries, "", false, null);
            Check(byPlace.Tops.Select(t => t.Label + ":" + t.Count).SequenceEqual(new[] { "Bryson:8", "Connelly Creek:1", "Log Camp:0", "Sylva:9", "Whittier:4" })
                && byPlace.Tops[0].Children.Select(c => c.Label).SequenceEqual(new[] { "Industry building", "Lights", "Mileposts", "Sign" })
                && OutlineTree.Violations(byPlace.Tops, true, byPlace.Tops.Select(t => t.Label)).Count == 0
                && OutlineTree.Violations(tree.Tops, false, byPlace.Tops.Select(t => t.Label)).Count == 0, "By-place view");

            var kind = OutlinerGrouping.Rows(inventory, "Yard limits", OutlinerFilter.All, null, null);
            var place = OutlinerGrouping.Rows(inventory, "Connelly Creek", OutlinerFilter.All, null, null);
            Check(kind.SequenceEqual(new[] { yardLimit }) && InventoryPresentationState.Rows(inventory, "Yard limits", OutlinerFilter.All, null).Count == 0
                && place.SequenceEqual(new[] { board }) && OutlinerGrouping.Build(place, inventory.Entries, "Connelly Creek", true, null).Tops.Select(t => t.Label).SequenceEqual(new[] { "Connelly Creek" }), "Kind and place search");

            OutlinerGrouping.ByPlace = false;
            var heap = OutlinerGrouping.Build(OutlinerGrouping.Rows(inventory, "Heap", OutlinerFilter.All, null, null), inventory.Entries, "Heap", true, null);
            var mastOnly = OutlinerGrouping.Build(OutlinerGrouping.Rows(inventory, "Signal 1", OutlinerFilter.All, null, null), inventory.Entries, "Signal 1", true, null);
            Check(Shape(heap.Tops) == "[Industry building]{[Bryson]{Bryson Coal Dealer~{Heap}}}" && heap.Listed == 1
                && Shape(mastOnly.Tops) == "[Grade crossing]{[Sylva]{Grade Crossing - Allen~{Signal 1}}}" && mastOnly.Listed == 1
                && OutlinerGrouping.Rows(inventory, "", OutlinerFilter.Problems, null, null).SequenceEqual(new[] { board })
                && OutlinerGrouping.Rows(inventory, "", OutlinerFilter.Changed, row => ReferenceEquals(row, dealer), null).SequenceEqual(new[] { dealer })
                && OutlinerGrouping.Rows(inventory, "", OutlinerFilter.Changed, null, null).Count == 0
                && OutlinerGrouping.Rows(null, "", OutlinerFilter.All, null, null).Count == 0, "Part/mast context and filters");
        });
        InspectionOnlyRowsStandUnderTheirCategory();
        AMovedObjectIsListedWhereItNowStands();
        AModObjectAndItsPartsCountAsAdded();
        Console.WriteLine("PASS: outliner grouping");
    }
}
