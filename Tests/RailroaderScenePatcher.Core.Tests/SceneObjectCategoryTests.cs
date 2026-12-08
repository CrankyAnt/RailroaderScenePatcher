// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// Top scene object categories, group holders, exclusions, bridge evidence, and outliner nesting.
static class SceneObjectCategoryTests {
    // Railroader 0.6.3 Large Scenery catalogue: parent | child | kind | category | cue the game object shows.
    const string Table = @"
Alarka Jct | Alarka Jct Station | Group | Stations / Flag stops | flag stop
Alarka Jct | Crossing Unprotected (1)/Sign-Crossing0 (1) | Group | Grade crossing / Crossings without signals
Alarka Jct | Crossing Unprotected (1)/Sign-Crossing0 (2) | Group | Grade crossing / Crossings without signals
Alarka Jct | Crossing Unprotected/Sign-Crossing0 (1) | Group | Grade crossing / Crossings without signals
Alarka Jct | Crossing Unprotected/Sign-Crossing0 (2) | Group | Grade crossing / Crossings without signals
Alarka Jct | Tall Post Shade | Group | Lights / Lamp posts | lamp
Alarka Signs | Sign-Station | Group | Signs / Station signs | single board
Alarka | Alarka Depot | Group | Stations / Depots | clock
Alarka | Platform | Group | Loading docks | dock on loading span
Alarka | Tall Post Shade | Group | Lights / Lamp posts | lamp
Alarka | Wood Platform 2 x 2 (6) | Group | Loading docks | dock on team track
Alarka | Wood Platform 2 x 2 (7) | Group | Loading docks | dock on team track
Alarka | Wood Platform 2 x 2 (8) | Group | Loading docks | dock on team track
Alarka | Wood Platform 2 x 2 (9) | Group | Loading docks | dock on team track
Alarka | Wood Platform Ramp 2 x 4 (1) | Group | Loading docks | dock on team track
Almond Bridge |  | Group | Bridge / Rail bridges
Almond | Almond Depot | Group | Stations / Depots | clock
Almond | Almond Road Bridge | Group | Bridge / Road bridges
Almond | Tall Post Shade | Group | Lights / Lamp posts | lamp
Andrews | Andrews Depot | Group | Stations / Depots | name board
Andrews | Andrews Snowbird Paper | Group | Storage display / Storage piles
Andrews | Coal & Oil | Group | Industry props | loading span
Andrews | Grain Elevator | Group | Loading docks | dock on loading span
Andrews | Tall Post Shade | Group | Lights / Lamp posts | lamp
Andrews | Tall Post Shade (1) | Group | Lights / Lamp posts | lamp
Andrews | Tall Post Shade (2) | Group | Lights / Lamp posts | lamp
Bryson | Bridge 1 | Group | Bridge / Rail bridges
Bryson | Bryson Coal Dealer | Group | Industry props | loading span
Bryson | Bryson Depot | Group | Stations / Depots | clock
Bryson | Bryson House Track | Group | Loading docks | dock on team track
Bryson | Bryson Oil | Group | Lights / Lamp posts | lamp
Bryson | Bryson Oil Crossing/Crossing Unprotected/Sign-Crossing0 (1) | Group | Grade crossing / Crossings without signals
Bryson | Bryson Oil Crossing/Crossing Unprotected/Sign-Crossing0 (2) | Group | Grade crossing / Crossings without signals
Bryson | Bryson Section House | Group | Trackside props | beside track
Bryson | Bryson Signs | Group | Signs / Other signs | mixed markers
Bryson | Bryson Tower Chance Clayton | Group | Trackside props | beside track
Bryson | Bryson Turntable | Group | Trackside props | repair span
Bryson | Bryson Yard | Container | -
Bryson | Bryson Yard/Tall Post Shade | Group | Lights / Lamp posts | lamp
Bryson | Bryson Yard/Tall Post Shade (1) | Group | Lights / Lamp posts | lamp
Bryson | Bryson Yard/Tall Post Shade (2) | Group | Lights / Lamp posts | lamp
Bryson | Bryson Yard/Tall Post Shade (3) | Group | Lights / Lamp posts | lamp
Bryson | Bryson Yard/Tall Post Shade (4) | Group | Lights / Lamp posts | lamp
Bryson | Bryson Yard/Tall Post Shade (6) | Group | Lights / Lamp posts | lamp
Bryson | Bryson Yard/Tall Post Shade (7) | Group | Lights / Lamp posts | lamp
Bryson | Bryson Yard/Tall Post Shade (8) | Group | Lights / Lamp posts | lamp
Bryson | Bryson Yard/Tall Post Shade (9) | Group | Lights / Lamp posts | lamp
Bryson | Bryson Yard/Tall Post Shade (10) | Group | Lights / Lamp posts | lamp
Bryson | Bryson Yard/Tall Post Shade (11) | Group | Lights / Lamp posts | lamp
Bryson | Bryson Yard/Tall Post Shade (12) | Group | Lights / Lamp posts | lamp
Bryson | Bryson Yard/Tall Post Shade (13) | Group | Lights / Lamp posts | lamp
Cochran | Cochran flagstopstation | Group | Stations / Flag stops | flag stop
Dillsboro Turntable | Roundhouse 3 | Group | Trackside props | repair span
Ela | Crossing Unprotected - Bryson Everett/Sign-Crossing0 (1) | Group | Grade crossing / Crossings without signals
Ela | Crossing Unprotected - Bryson Everett/Sign-Crossing0 (2) | Group | Grade crossing / Crossings without signals
Ela | Signs | Group | Signs / Station signs | station boards
Ela | flagstopstation | Group | Stations / Flag stops | flag stop
Hewitt | Mine 1 | Group | Industry props | loading span
Nantahala | Crossing Unprotected/Sign-Crossing0 (1) | Group | Grade crossing / Crossings without signals
Nantahala | Crossing Unprotected/Sign-Crossing0 (2) | Group | Grade crossing / Crossings without signals
Nantahala | Nantahala Station | Group | Stations / Flag stops | flag stop
Nantahala | Whittier Haywood Road Bridge | Group | Bridge / Road bridges
Plate Girder Bridge |  | Group | Bridge / Rail bridges | carries track
Rhodo | Rhodo Station | Group | Stations / Flag stops | flag stop
Sylva | Sylva Culled | Group | Industry props | loading span
Sylva | Sylva Depot | Group | Stations / Depots | passenger span
Sylva | Sylva Paperboard | Group | Storage display / Storage piles
Sylva | Sylva Signs | Group | Signs / Text signs | text markers
Topton | Topton Station | Group | Stations / Flag stops | flag stop
Whittier | Connelly | Group | Storage display / Storage piles
Whittier | Connelly Culled | Group | Industry props | loading span
Whittier | Southern Combination Depot | Group | Stations / Depots | clock
Whittier | Spotlight Outdoor | Group | Lights / Spotlights | light
Whittier | Spotlight Outdoor (1) | Group | Lights / Spotlights | light
Whittier | Tall Post Shade | Group | Lights / Lamp posts | lamp
Whittier | Tall Post Shade (1) | Group | Lights / Lamp posts | lamp
Whittier | Whittier Log Pond | Group | Storage display / Log ponds
Whittier | Whittier Saw Mill Culled | Group | Industry props | loading span
Whittier | Whittier Signs | Group | Signs / Station signs | single board
Whittier | Whittier Stenzel | Group | Lights / Spotlights
Wilmot | Wilmot Station | Group | Stations / Flag stops | flag stop";

    sealed class Row { public string Path, Cue; public bool Container; public string Category, Kind; }
    static readonly Row[] Rows = Table.Split('\n').Select(l => l.Trim()).Where(l => l.Length != 0).Select(l => {
        var cells = l.Split('|').Select(c => c.Trim()).ToArray();
        var cat = cells[3].Split(new[] { " / " }, StringSplitOptions.None);
        return new Row { Path = ("World/Large Scenery/" + cells[0] + "/" + cells[1]).TrimEnd('/'), Container = cells[2] == "Container", Category = cells[2] == "Container" ? null : cat[0], Kind = cat.Length > 1 ? cat[1] : null, Cue = cells.Length > 4 ? cells[4] : "" };
    }).ToArray();
    static readonly string[] Categories = { "Stations", "Platform", "Lights", "Signs", "Grade crossing", "Bridge", "Storage display", "Water", "Industry props", "Loading docks", "Trackside props", "Other props", "Unclassified" };

    public static void Run() {
        Check(Rows.Where(r => !r.Container).All(r => Categories.Contains(r.Category)), "Catalogue categories belong to rules");
        EveryRootTakesItsTableCategory();
        GroupHolderHasNoGroupEntry();
        VerdictsKeepObjectsOut();
        OutlinerNestsAndSelectsGroups();
        OutlinerDissolvesGroupsWithOnePartAndNoGeometryOfTheirOwn();
        SeparatePartsKeepTheirComplexsCategory();
        BridgesOutsideTheTable();
        BridgePlacementFollowsTheEvidence();
        Console.WriteLine("PASS: scene objects categories");
    }

    static readonly Dictionary<string, Action<Node>> Contents = new Dictionary<string, Action<Node>> {
        ["Bryson House Track"] = n => n.Kids.Add(new Node("Culled", new Node("Wood Platform 2 x 2").Solid(), new Node("Wood Platform Ramp 2 x 4").Solid()).With("Helpers.SimpleCuller")),
        ["Whittier Stenzel"] = n => { n.Kids.Add(new Node("Spotlight Outdoor").With("UnityEngine.Light").Solid()); n.Kids.Add(new Node("Spotlight Outdoor (1)").With("UnityEngine.Light").Solid()); },
        ["Sylva Culled"] = n => { n.With("Helpers.SimpleCuller"); n.Kids.Add(new Node("Pavilion", new Node("Roof").Solid())); },
        ["Connelly Culled"] = n => { n.With("Helpers.SimpleCuller"); n.Kids.Add(new Node("Pavilion", new Node("Roof").Solid())); n.Kids.Add(new Node("Spotlight Outdoor").Solid()); },
        ["Connelly"] = n => n.Kids.Add(new Node("Log Pile L1a").With("Scenery.Pile")),
        ["Andrews Snowbird Paper"] = n => n.Kids.Add(new Node("Pulpwood Piles", new Node("P1").With("Scenery.Pile"))),
        ["Sylva Paperboard"] = n => n.Kids.Add(new Node("Pulpwood Piles", new Node("P1").With("Scenery.Pile"))),
        ["Whittier Log Pond"] = n => n.Kids.Add(new Node("LogPond").With("Scenery.LogPond")),
        ["Whittier Signs"] = n => n.Kids.Add(new Node("Sign-Station").Solid()),
        ["Almond Bridge"] = n => { n.With("Helpers.SimpleCuller", "Game.Mow.TrackConstructionScenery"); n.Kids.Add(new Node("Steel").Solid()); },
        ["Bridge 1"] = n => { n.With(SceneObjectRules.RendererCuller, SceneObjectRules.ConstructionController); n.Kids.Add(new Node("Steel").Solid()); },
        ["Plate Girder Bridge"] = n => { n.Solid().With("UnityEngine.BoxCollider"); n.Kids.AddRange(RailBridgeTests.PlateGirderBridge().Kids); },
        ["Almond Road Bridge"] = RoadBridgeFacts,
        ["Whittier Haywood Road Bridge"] = RoadBridgeFacts,
    };
    static void RoadBridgeFacts(Node node) {
        node.With(SceneObjectRules.RendererCuller, "Map.Runtime.MaskComponents.RectangleMapMask");
        node.Kids.Add(new Node("Deck").Solid());
    }
    // Component cues sit on the object; game data cues go to the evidence.
    static void Cue(Node node, string cue, TestEvidence evidence, double x) {
        Node Marker(string name, bool text) => new Node(name) { MarkerType = "Generic" }.With(SceneObjectRules.Marker, SceneObjectRules.RendererCuller).With(text ? new[] { "TMPro.TextMeshPro" } : new string[0]).Solid().Family();
        switch (cue) {
            case "": break;
            case "clock": node.Kids.Add(new Node("Clock").With("RollingStock.ClockController")); break;
            case "name board": node.Kids.Add(new Node("Name Board", new Node("Board").Solid()) { SynchronizedText = "Andrews" }.With(SceneObjectRules.TextSynchronizer)); break;
            case "lamp": node.With(SceneObjectRules.RendererCuller).Kids.Add(new Node("Bulb").With("UnityEngine.Light", "UnityEngine.MeshRenderer").Solid()); break;
            case "light": node.With("UnityEngine.Light"); break;
            case "single board": node.With("UnityEngine.MeshRenderer"); evidence.Give(node, cue, x, 0); break;
            case "station boards": node.Kids.Clear(); node.Kids.Add(Marker("Station Sign", false)); node.Kids.Add(Marker("Station Sign (1)", false)); break;
            case "painted markers": case "text markers": case "mixed markers":
                node.Kids.Clear(); node.Kids.Add(Marker("Marker", cue != "painted markers")); node.Kids.Add(Marker("Marker (1)", cue == "text markers")); break;
            default: evidence.Give(node, cue, x, 0); break;
        }
    }
    static Node Find(Node parent, string name) { var found = parent.Kids.FirstOrDefault(k => k.Name == name); if (found == null) parent.Kids.Add(found = new Node(name)); return found; }
    static Node World(TestEvidence evidence) {
        var world = new Node("World");
        var x = 0.0;
        foreach (var row in Rows) {
            var at = world;
            foreach (var name in row.Path.Split('/').Skip(1)) at = Find(at, name);
            if (row.Container) continue;
            if (at.Name.StartsWith("Sign-Crossing0", StringComparison.Ordinal)) { at.With("Helpers.Culling.RendererCuller"); at.Kids.Add(new Node("LOD0").Solid()); }
            else if (Contents.TryGetValue(at.Name, out var fill)) fill(at);
            else at.Kids.Add(new Node("Model").Solid());
            Cue(at, row.Cue, evidence, x += 100);
        }
        Find(Find(world, "Large Scenery"), "Almond").With(SceneObjectRules.AreaProgression);
        void Pads(Node node) {
            if (node.Kids.Any(k => k.Name.StartsWith("Sign-Crossing0", StringComparison.Ordinal))) node.Kids.Add(new Node("Pad").With("Track.TrackCurveMeshBuilder").Solid().Family());
            foreach (var kid in node.Kids) Pads(kid);
        }
        Pads(world);
        return world;
    }
    static SceneObjectVerdict At(IEnumerable<SceneObjectVerdict> verdicts, string path) => verdicts.SingleOrDefault(v => v.Path == path);

    static void EveryRootTakesItsTableCategory() {
        var evidence = new TestEvidence();
        var verdicts = SceneObjectRules.Classify(World(evidence), evidence);
        foreach (var row in Rows.Where(r => !r.Container)) {
            var v = At(verdicts, row.Path);
            Check(v != null && (v.Disposition == GroupDisposition.Group || v.Disposition == GroupDisposition.InspectionOnly), row.Path + " is listed");
            Check(v.Category == row.Category && v.Kind == row.Kind, row.Path + " expected " + row.Category + "/" + row.Kind + ", got " + v.Category + "/" + v.Kind);
        }
        var listed = verdicts.Where(v => v.Disposition == GroupDisposition.Group || v.Disposition == GroupDisposition.InspectionOnly).ToArray();
        Check(listed.Length == Rows.Count(r => !r.Container), "Catalogue group count mismatch: " + listed.Length);
        var stenzel = new Node("World", Node.Scenery(new Node("Whittier", new Node("Whittier Stenzel", new Node("Spotlight Outdoor").With("UnityEngine.Light").Solid(), new Node("Spotlight Outdoor (1)").With("UnityEngine.Light").Solid()))));
        var lights = SceneObjectRules.Classify(stenzel);
        Check(At(lights, "World/Large Scenery/Whittier/Whittier Stenzel")?.Category == "Lights" && SceneObjectRules.Parts(lights).Count(p => p.Disposition == PartDisposition.Part && p.GroupPath == "World/Large Scenery/Whittier/Whittier Stenzel") == 2,
            "Whittier Stenzel is Lights with two spotlight parts");
    }

    static void GroupHolderHasNoGroupEntry() {
        var posts = new[] { "", " (1)", " (2)", " (3)", " (4)", " (6)", " (7)", " (8)", " (9)", " (10)", " (11)", " (12)", " (13)" }.Select(n => "Tall Post Shade" + n).ToArray();
        var yard = new Node("Bryson Yard", posts.Select(name => new Node(name, new Node("Post").Solid(), new Node("Bulb").With("UnityEngine.Light").Solid()).With("Helpers.Culling.RendererCuller")).ToArray());
        var verdicts = SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Bryson", yard, new Node("Bryson Depot", new Node("Roof").Solid())))));
        const string Yard = "World/Large Scenery/Bryson/Bryson Yard";
        Check(At(verdicts, Yard)?.Disposition == GroupDisposition.GroupHolder, "Bryson Yard is a group holder");
        var lamps = verdicts.Where(v => v.Path.StartsWith(Yard + "/", StringComparison.Ordinal)).ToArray();
        Check(lamps.Length == 13 && lamps.All(v => v.Disposition == GroupDisposition.Group && v.Category == "Lights") && posts.All(n => lamps.Any(v => v.Path == Yard + "/" + n)), "All 13 yard lamps are Lights groups");
        var parts = SceneObjectRules.Parts(verdicts).Where(p => p.Disposition == PartDisposition.Part).ToArray();
        Check(posts.All(n => parts.Count(p => p.GroupPath == Yard + "/" + n) == 2) && !parts.Any(p => p.GroupPath == Yard), "Parts belong to each lamp, none to the holder");

        var elsewhere = SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Sylva", new Node("East Yard",
            new Node("Tall Post Shade", new Node("Post").Solid(), new Node("Bulb").With("UnityEngine.Light").Solid()).With(SceneObjectRules.RendererCuller),
            new Node("Tall Post Shade (1)", new Node("Post").Solid(), new Node("Bulb").With("UnityEngine.Light").Solid()).With(SceneObjectRules.RendererCuller))))));
        Check(At(elsewhere, "World/Large Scenery/Sylva/East Yard")?.Disposition == GroupDisposition.GroupHolder && At(elsewhere, "World/Large Scenery/Sylva/East Yard/Tall Post Shade")?.Category == "Lights",
            "Group-holder rule is position/name independent");

        var other = SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Sylva", new Node("Bryson Yard", new Node("Tall Post Shade", new Node("Post").Solid()).With("UnityEngine.Light")),
            new Node("Sylva Oil", new Node("Tall Post Shade", new Node("Post").Solid()).With("Helpers.Culling.RendererCuller"))))));
        Check(At(other, "World/Large Scenery/Sylva/Bryson Yard")?.Disposition == GroupDisposition.Group && At(other, "World/Large Scenery/Sylva/Bryson Yard").Category == "Lights", "Non-self-culling child stays in group");
        Check(At(other, "World/Large Scenery/Sylva/Sylva Oil")?.Disposition == GroupDisposition.Group, "Wrapper around one self-culling child stays a group");
    }

    static void VerdictsKeepObjectsOut() {
        var world = new Node("World", Node.Scenery(
            new Node("Almond", new Node("Cube").Solid()),
            new Node("Almond", new Node("Cube (1)", new Node("Box").Solid())),
            new Node("Bryson", new Node("Bryson Appalachian Hardwoods", new Node("Building").With(SceneObjectRules.SimpleCuller),
                new Node("Spotlight Outdoor").With("UnityEngine.Light").Solid(), new Node("Spotlight Outdoor (1)").With("UnityEngine.Light").Solid())),
            new Node("Sylva", new Node("New Shed", new Node("Wall").Solid()), new Node("Thing", new Node("Wall").Solid()), new Node("Masked Thing", new Node("Wall").Solid()).With("Character.SpawnPoint"))));
        var verdicts = SceneObjectRules.Classify(world);
        var cube = At(verdicts, "World/Large Scenery/Almond/Cube");
        Check(cube?.Disposition == GroupDisposition.NotListed && cube.Reason == SceneObjectRules.NoFunction && cube.Category == null, "The Almond cube is not listed");
        Check(!SceneObjectRules.Parts(verdicts).Any(p => p.Path.StartsWith("World/Large Scenery/Almond/Cube/", StringComparison.Ordinal)), "Unlisted group lists no parts");
        Check(At(verdicts, "World/Large Scenery/Almond/Cube (1)")?.Disposition == GroupDisposition.Group, "Only the Almond cube's own path is excluded");
        // Joint session 2026-12-07: the Hardwoods lamps move and stay lit with the patcher; the owner supports the group as lights.
        var hardwoods = At(verdicts, "World/Large Scenery/Bryson/Bryson Appalachian Hardwoods");
        Check(hardwoods?.Disposition == GroupDisposition.Group && hardwoods.Category == "Lights" && hardwoods.Kind == "Spotlights", "Hardwoods is a group of spotlights");
        Check(At(verdicts, "World/Large Scenery/Sylva/New Shed")?.Category == "Unclassified" && At(verdicts, "World/Large Scenery/Sylva/Thing")?.Category == "Unclassified",
            "A name alone gives no class: unrecognised listed groups -> Unclassified");
        var masked = At(verdicts, "World/Large Scenery/Sylva/Masked Thing");
        Check(masked?.Disposition == GroupDisposition.InspectionOnly && masked.Category == null, "Unrecognised inspection-only group has null verdict category");
    }

    static SceneObservation Entry(string path, string category = null, string kind = null, string groupPath = null, string only = null, string family = SceneObjectRules.Family, string[] dependencies = null) =>
        new SceneObservation(new object(), new TargetIdentity("scene", path, "UnityEngine.Transform"), groupPath != null && family == SceneObjectRules.Family ? SceneObjectRules.ChildFamily : family, true, new double[] { 1, 2, 3 }, new double[] { 0, 0, 0, 1 },
            new string[0], dependencies ?? new string[0], new string[0], only ?? "Placement",
            new SceneObservationDetails { InspectionOnly = only, GroupPath = groupPath, Category = category, Kind = kind });

    static void OutlinerNestsAndSelectsGroups() {
        const string Bryson = "World/Large Scenery/Bryson/", Dealer = Bryson + "Bryson Coal Dealer";
        var scene = new FakeInspectionScene();
        var group = Entry(Dealer, "Industry props", dependencies: new[] { "Component scene/" + Dealer + "/Heap [UnityEngine.MeshRenderer]", "Culling and colliders of every part follow the top scene object" });
        var part = Entry(Dealer + "/Heap", groupPath: Dealer);
        var sign = Entry("World/Sign", family: "Generic track marker");
        scene.Objects.AddRange(new[] {
            Entry(Dealer + "/Bent/Beams", groupPath: Dealer),
            Entry(Bryson + "Bridge 1", "Bridge", "Rail bridges", only: "not yet supported"),
            group, part, Entry("World/Large Scenery/Almond/Almond Road Bridge", "Bridge", "Road bridges"),
            Entry(Bryson + "Bryson Depot", "Stations"),
            Entry("World/Large Scenery/Sylva/New Pond", only: "not yet supported"), sign,
        });
        var inventory = new SceneInventory(scene); inventory.Refresh();
        var found = InventoryPresentationState.Rows(inventory, "Heap", OutlinerFilter.All, null);
        var dealerRow = inventory.Entries.Single(row => row.Identity.Path == Dealer);
        // #38 item 338: search matches the row and the object's own path, not text that names other objects.
        Check(!found.Contains(dealerRow) && !dealerRow.MatchesItself("Heap") && dealerRow.MatchesItself("coal dealer") && !dealerRow.MatchesItself("colliders"),
            "Group matches its own name and path, not a dependency line");
        Check(InventoryPresentationState.Rows(inventory, "Rail bridges", OutlinerFilter.All, null).Select(r => r.Identity.Path).SequenceEqual(new[] { Bryson + "Bridge 1" }), "Search matches category");
        Check(ReferenceEquals(InventoryPresentationState.GroupOf(inventory, part), group) && InventoryPresentationState.GroupOf(inventory, group) == null && InventoryPresentationState.GroupOf(inventory, sign) == null,
            "GroupOf returns parent group only for parts");
        Check(InventoryPresentationState.PartOf(part).Contains("Bryson Coal Dealer") && InventoryPresentationState.PartOf(group) == null, "PartOf labels parts only");
    }

    // A top without geometry of its own that holds exactly one part in range is no group, whether the group range split
    // the others off or the game holds only that part. Geometry below the top that no listed part holds is the top's own,
    // as the Coal Loader's animated model under a culler-only wrapper. Split-off parts sit beside their group; a group with
    // no part left keeps its row.
    // variant | kind (marker: sign group of track markers, part: group with child objects) | parts in range | split-off parts | top object present | unlisted geometry below the top | group listed
    const string DissolveTable = @"
one marker left             | marker | 1 | 1 | no  | no  | no
one part left               | part   | 1 | 1 | no  | no  | no
no part left                | part   | 0 | 2 | no  | no  | yes
two parts left              | part   | 2 | 1 | no  | no  | yes
two markers left            | marker | 2 | 1 | no  | no  | yes
one part, nothing split     | part   | 1 | 0 | no  | no  | no
one marker, nothing split   | marker | 1 | 0 | no  | no  | no
two parts, nothing split    | part   | 2 | 0 | no  | no  | yes
one part left, present top  | part   | 1 | 1 | yes | no  | yes
one part, unlisted model    | part   | 1 | 0 | no  | yes | yes";
    // The group's facts hold every listed part as a solid child, which must not count, and optionally an unlisted solid model.
    sealed class Solidity : IOutlinerScene {
        public SceneObservation Group; public IReadOnlyList<SceneObservation> Rows; public bool Present, UnlistedModel;
        public Dictionary<SceneObservation, IHierarchyNode> Given = new Dictionary<SceneObservation, IHierarchyNode>();
        public string WorldKey => "dissolve";
        public ISceneEvidence Evidence => null;
        public IHierarchyNode Facts(SceneObservation entry) {
            if (Given.TryGetValue(entry, out var given)) return given;
            var node = new Node(Last(entry.Identity.Path));
            if (!ReferenceEquals(entry, Group)) return node.Solid();
            if (Present) node.Solid();
            foreach (var row in Rows.Where(r => !ReferenceEquals(r, Group))) node.Kids.Add(new Node(Last(row.Identity.Path), new Node("Mesh").Solid()).Solid());
            if (UnlistedModel) node.Kids.Add(new Node("Model", new Node("MineLoader", new Node("Chute").Solid()).Driven()).With(SceneObjectRules.SimpleCuller));
            return node;
        }
        public double[] Bounds(SceneObservation entry) => null;
        public double[] Displacement(SceneObservation entry) => null;
        public IEnumerable<PlaceSource> PlaceSources(IReadOnlyList<SceneObservation> entries, List<string> notes) => Array.Empty<PlaceSource>();
        static string Last(string path) => path.Substring(path.LastIndexOf('/') + 1);
    }
    static void OutlinerDissolvesGroupsWithOnePartAndNoGeometryOfTheirOwn() {
        const string Group = "World/Large Scenery/Ela/Signs";
        IEnumerable<InventoryPresentationState.OutlineNode> All(IEnumerable<InventoryPresentationState.OutlineNode> nodes) => nodes.SelectMany(n => new[] { n }.Concat(All(n.Children)));
        foreach (var line in DissolveTable.Split('\n').Select(l => l.Trim()).Where(l => l.Length != 0)) {
            var cells = line.Split('|').Select(c => c.Trim()).ToArray();
            var markers = cells[1] == "marker"; int inRange = Int32.Parse(cells[2]), splitOff = Int32.Parse(cells[3]);
            var group = new SceneObservation(new object(), new TargetIdentity("scene", Group, "UnityEngine.Transform", SceneObjects.Structure), SceneObjectRules.Family, true,
                new double[] { 0, 0, 0 }, new double[] { 0, 0, 0, 1 }, new string[0], new string[0], new string[0], "Placement");
            SceneObservation Part(int i, bool separate) => markers
                ? new SceneObservation(new object(), new TargetIdentity("scene", Group + "/Station Sign (" + i + ")", TargetKeys.MarkerComponent, TrackMarkerScene.Structure), SceneFamilies.TrackMarker, true,
                    new double[] { i, 0, 0 }, new double[] { 0, 0, 0, 1 }, new string[0], new string[0], new string[0], "Placement", new SceneObservationDetails { SeparatePart = separate, SeparateFrom = separate ? Group : null })
                : new SceneObservation(new object(), new TargetIdentity("scene", Group + "/Shed (" + i + ")", "UnityEngine.Transform", ChildObjects.Structure), SceneObjectRules.ChildFamily, true,
                    new double[] { i, 0, 0 }, new double[] { 0, 0, 0, 1 }, new string[0], new string[0], new string[0], "Placement", new SceneObservationDetails { SeparatePart = separate, SeparateFrom = separate ? Group : null, GroupPath = separate ? null : Group });
            var kept = Enumerable.Range(0, inRange).Select(i => Part(i, false)).ToArray();
            var split = Enumerable.Range(inRange, splitOff).Select(i => Part(i, true)).ToArray();
            var rows = new[] { group }.Concat(kept).Concat(split).ToList();
            var scene = new Solidity { Group = group, Rows = rows, Present = cells[4] == "yes", UnlistedModel = cells[5] == "yes" };
            OutlinerGrouping.InvalidatePlaces(); OutlinerGrouping.Scene = scene;
            try {
                var tops = OutlinerGrouping.Build(rows, rows, "", false, null).Tops;
                // A row stands on the group's level when no other row holds it; folders above it hold no row.
                var holders = new Dictionary<SceneObservation, InventoryPresentationState.OutlineNode>();
                foreach (var node in All(tops)) foreach (var child in node.Children) if (child.Row != null) holders[child.Row] = node;
                bool AtTop(SceneObservation r) => All(tops).Any(n => ReferenceEquals(n.Row, r)) && (!holders.TryGetValue(r, out var holder) || holder.Row == null);
                var groupNode = All(tops).FirstOrDefault(n => ReferenceEquals(n.Row, group));
                var listed = groupNode != null;
                Check(listed == (cells[6] == "yes"), line + ": group listed");
                Check(split.All(AtTop), line + ": split-off parts sit beside the group");
                Check(kept.All(r => listed ? groupNode.Children.Any(c => ReferenceEquals(c.Row, r)) : AtTop(r)), line + ": parts in range nest only in a listed group");
            } finally { OutlinerGrouping.Scene = null; OutlinerGrouping.InvalidatePlaces(); }
        }
    }

    // A part dragged out of its group range keeps the group's category, and its own kind only where its own category is the
    // same. The group's own class never changes, and a part back in range is listed in its group again. A Duplicate copy of the
    // part, which stands beside the group, keeps its source's class: the class the source is listed under as an object of its own,
    // or, for a source within its standing group, the group's category with the source's own kind where its category is the same.
    // part's place | group's class | part's own class | part listed as | group listed as | copy listed as
    const string SeparatePartTable = @"
out of a standing group  | Industry props         | Loading docks            | Industry props           | Industry props        | Industry props
out of a standing group  | Stations / Depots      | Unclassified             | Stations / Depots        | Stations / Depots     | Stations / Depots
out of a standing group  | Bridge / Road bridges  | Other props              | Bridge / Road bridges    | Bridge / Road bridges | Bridge / Road bridges
out of a standing group  | Signs / Other signs    | Signs / Yard limit signs | Signs / Yard limit signs | Signs / Other signs   | Signs / Yard limit signs
out of a standing group  | Bridge / Rail bridges  | Bridge                   | Bridge                   | Bridge / Rail bridges | Bridge
out of a dissolved group | Industry props         | Loading docks            | Industry props           | -                     | Industry props
left in dissolved group  | Industry props         | Other props              | Industry props           | -                     | Industry props
left in dissolved group  | Signs / Station signs  | Signs / Painted signs    | Signs / Painted signs    | -                     | Signs / Painted signs
out of a crossing holder | Industry props         | Loading docks            | Loading docks            | Industry props        | Loading docks
back in its group        | Industry props         | Loading docks            | Industry props           | Industry props        | Industry props
back in its group        | Bridge / Rail bridges  | Unclassified             | Bridge / Rail bridges    | Bridge / Rail bridges | Bridge / Rail bridges
back in its group        | Signs / Other signs    | Signs / Yard limit signs | Signs / Other signs      | Signs / Other signs   | Signs / Yard limit signs";
    static void SeparatePartsKeepTheirComplexsCategory() {
        const string Group = "World/Large Scenery/Whittier/Whittier Saw Mill", Holder = "World/Large Scenery/Whittier/Crossing Unprotected";
        IEnumerable<InventoryPresentationState.OutlineNode> All(IEnumerable<InventoryPresentationState.OutlineNode> nodes) => nodes.SelectMany(n => new[] { n }.Concat(All(n.Children)));
        (string, string) Class(string text) { var at = text.IndexOf(" / ", StringComparison.Ordinal); return at < 0 ? (text, null) : (text.Substring(0, at), text.Substring(at + 3)); }
        foreach (var line in SeparatePartTable.Split('\n').Select(l => l.Trim()).Where(l => l.Length != 0)) {
            var cells = line.Split('|').Select(c => c.Trim()).ToArray();
            var (groupCategory, groupKind) = Class(cells[1]); var (ownCategory, ownKind) = Class(cells[2]);
            bool dissolved = cells[0].Contains("dissolved"), left = cells[0].StartsWith("left", StringComparison.Ordinal), back = cells[0].StartsWith("back", StringComparison.Ordinal);
            var from = cells[0].Contains("holder") ? Holder : Group;
            var group = new SceneObservation(new object(), new TargetIdentity("scene", Group, "UnityEngine.Transform", SceneObjects.Structure), SceneObjectRules.Family, true,
                new double[] { 0, 0, 0 }, new double[] { 0, 0, 0, 1 }, new string[0], new string[0], new string[0], "Placement",
                new SceneObservationDetails { Category = groupCategory, Kind = groupKind });
            SceneObservation Part(string name, bool separate, string category, string kind) =>
                new SceneObservation(new object(), new TargetIdentity("scene", (separate ? from : Group) + "/" + name, "UnityEngine.Transform", ChildObjects.Structure), SceneObjectRules.ChildFamily, true,
                    new double[] { separate ? 1600 : 1, 0, 0 }, new double[] { 0, 0, 0, 1 }, new string[0], new string[0], new string[0], "Placement",
                    new SceneObservationDetails { SeparatePart = separate, SeparateFrom = separate ? from : null, GroupPath = separate ? null : Group, Category = category, Kind = kind });
            // The part under test, and one other part of the group in range, which keeps the group when it stands.
            var part = Part("Jetty", !left && !back, ownCategory, ownKind);
            var rows = new List<SceneObservation> { group, part };
            if (!left) rows.Add(Part("Log Deck", false, "Other props", null));
            // A copy beside the group; on its own it has its source's own class, as the unpatched state gives it.
            var copyPath = ModObjects.Path(Group.Substring(0, Group.LastIndexOf('/')) + "/Jetty", "author/pack", "mod-object-jetty");
            var copy = new SceneObservation(new object(), new TargetIdentity("scene", copyPath, "UnityEngine.Transform", SceneObjects.Structure), SceneObjectRules.Family, true,
                new double[] { 2, 0, 0 }, new double[] { 0, 0, 0, 1 }, new string[0], new string[0], new string[0], "Placement",
                new SceneObservationDetails { Category = ownCategory, Kind = ownKind });
            var source = new Node("Jetty");
            var hierarchy = new Node("World", new Node("Large Scenery", new Node("Whittier", new Node(from.Substring(from.LastIndexOf('/') + 1), source))));
            void Link(IHierarchyNode node) { foreach (var child in node.Children) Link(child); }
            Link(hierarchy);
            var scene = new Solidity { Group = group, Rows = rows.ToList(), Present = !dissolved && !left };
            scene.Given[copy] = new Node(copyPath.Substring(copyPath.LastIndexOf('/') + 1)).CopyOf(new Node("Jetty (2)").CopyOf(source));
            rows.Add(copy);
            OutlinerGrouping.InvalidatePlaces(); OutlinerGrouping.Scene = scene;
            try {
                var built = OutlinerGrouping.Build(rows, rows, "", false, null);
                var (category, kind) = Class(cells[3]);
                // A part in its group is listed within the group's row; an object of its own is listed under its own class.
                var listed = back ? OutlinerGrouping.ListedClass(rows, group) : OutlinerGrouping.ListedClass(rows, part);
                Check(listed.Category == category && listed.Kind == kind && built.Shown[part][0] == category, line + ": the part is listed as " + cells[3] + ", got " + listed);
                var groupNode = All(built.Tops).FirstOrDefault(n => ReferenceEquals(n.Row, group));
                Check((groupNode != null) == (cells[4] != "-"), line + ": the group row is listed only while the group stands");
                if (groupNode != null) {
                    var (shownCategory, shownKind) = Class(cells[4]);
                    var groupClass = OutlinerGrouping.ListedClass(rows, group);
                    Check(groupClass.Category == shownCategory && groupClass.Kind == shownKind && built.Shown[group][0] == shownCategory, line + ": the group keeps " + cells[4] + ", got " + groupClass);
                }
                Check(!back || groupNode != null && groupNode.Children.Any(c => ReferenceEquals(c.Row, part)), line + ": the part back in range is listed in its group");
                var (copyCategory, copyKind) = Class(cells[5]);
                var copied = OutlinerGrouping.ListedClass(rows, copy);
                Check(copied.Category == copyCategory && copied.Kind == copyKind && built.Shown[copy][0] == copyCategory, line + ": a copy of the part is listed as " + cells[5] + ", got " + copied);
            } finally { OutlinerGrouping.Scene = null; OutlinerGrouping.InvalidatePlaces(); }
        }
    }

    static void BridgesOutsideTheTable() {
        var world = new Node("World", new Node("Roads Bryson",
            new Node("Concrete Road Bridge - 20m", new Node("Deck").Solid()).With(SceneObjectRules.RendererCuller, "Map.Runtime.MaskComponents.RectangleMapMask"),
            new Node("US19 Gov Island", new Node("Grade Crossing Setup").With(SceneObjectRules.CrossingController).Family(),
                new Node("Concrete Road Bridge - 60m", new Node("Deck").Solid()).With(SceneObjectRules.RendererCuller, "Map.Runtime.MaskComponents.RectangleMapMask"))),
            Node.Scenery(new Node("Newtown", new Node("Plate Girder Bridge Span", new Node("Girder").Solid()))));
        var verdicts = SceneObjectRules.Classify(world);
        foreach (var path in new[] { "World/Roads Bryson/Concrete Road Bridge - 20m", "World/Roads Bryson/US19 Gov Island/Concrete Road Bridge - 60m" }) {
            var v = At(verdicts, path);
            Check(v?.Disposition == GroupDisposition.Group && v.Category == "Bridge" && v.Kind == "Road bridges", path + " expected Bridge / Road bridges");
        }
        var span = At(verdicts, "World/Large Scenery/Newtown/Plate Girder Bridge Span");
        Check(span?.Category == SceneObjectCategories.Unclassified && span.Bridge == BridgeKind.None, "A bridge name alone gives no class");
        Check(SceneObjectRules.ClassOf(null, "World/Large Scenery/Ela/Span", "Bridge", false).ToString() == "Bridge / Rail bridges"
            && SceneObjectRules.ClassOf(null, "World/Large Scenery/Ela/Scenery", "Bridge construction scenery", false).ToString() == "Bridge / Rail bridges"
            && SceneObjectRules.ClassOf(null, "World/Large Scenery/Ela/Marker", "Generic track marker", false).ToString() == "Track marker",
            "Bridge families map to Bridge / Rail bridges regardless of name");
    }

    static void BridgePlacementFollowsTheEvidence() {
        const string mask = "Map.Runtime.MaskComponents.RectangleMapMask";
        foreach (var (components, recognizedKind, expectedKind) in new[] {
            (new[] { SceneObjectRules.RendererCuller, mask }, BridgeKind.Road, SceneObjectCategories.RoadBridges),
            (new[] { SceneObjectRules.RendererCuller, SceneObjectRules.ConstructionController }, BridgeKind.Rail, SceneObjectCategories.RailBridges),
            (new[] { SceneObjectRules.RendererCuller }, BridgeKind.None, null),
            (new[] { mask }, BridgeKind.None, null),
        }) {
            foreach (var name in new[] { "Road Bridge", "Timber Trestle", "Viaduct", "Depot" }) {
                var deck = new Node("Deck").Solid();
                var root = new Node(name, deck).With(components);
                root.ConstructionTargets = components.Contains(SceneObjectRules.ConstructionController) ? new[] { deck } : Array.Empty<Node>();
                var verdict = At(SceneObjectRules.Classify(new Node("World", new Node("Scenery", root))), "World/Scenery/" + name);
                var kind = recognizedKind;
                Check(verdict?.Disposition == GroupDisposition.Group && verdict.Bridge == kind, name + " bridge kind");
                var category = kind == BridgeKind.None ? SceneObjectCategories.Unclassified : "Bridge";
                Check(verdict.Category == category && verdict.Kind == expectedKind, name + " category/kind");
                var edits = SupportedEdits.Of(EditEntries.Of(SceneObjectRules.Family, SceneObjects.Structure, ObjectOperations.GroupOperations, verdict.Bridge));
                Check(SupportedEdits.ReasonOf(edits, SupportedEdits.Move) == null && SupportedEdits.ReasonOf(edits, SupportedEdits.Follow) == null, name + " SupportedEdits");
            }
        }
        foreach (var name in new[] { "Rail Bridge", "Renamed object" }) {
            var other = new Node("Separate object").Solid();
            var root = new Node(name, new Node("Deck").Solid()).With(SceneObjectRules.RendererCuller, SceneObjectRules.ConstructionController);
            root.ConstructionTargets = new[] { other };
            var verdict = At(SceneObjectRules.Classify(new Node("World", new Node("Scenery", root, other))), "World/Scenery/" + name);
            Check(verdict.Disposition == GroupDisposition.InspectionOnly && verdict.Bridge == BridgeKind.None, "Controller exemption requires own targets for " + name);
        }
    }
}
