// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// Category, kind, and place rules checked against the base-map fixture and synthetic objects.
static class SceneClassificationTests {
    public static void Run() {
        ClassificationFollowsCharacteristics();
        CrossingKindFollowsTheController();
        GroupsWhoseRulesRestOnFewExamplesKeepTheirClass();
        SignKindsFollowObservedFields();
        CategoryAndKindComeFromTheUnpatchedState();
        var map = new BaseMapFixture();
        TopObjectsAreTheInventorys(map);
        EveryListedObjectHasItsExpectedOutcome(map);
        NothingLandsInACatchAll(map);
        NamesGiveNoClassAndTownsGivePlaces(map);
        PlacesFallTogether(map);
        FictionalObjects();
        Console.WriteLine("PASS: scene classification");
    }

    static void ClassificationFollowsCharacteristics() {
        foreach (var (family, own, category, kind) in new[] {
            (SceneFamilies.Milepost, new[] { SceneObjectRules.Milepost }, "Signs", "Mileposts"),
            (SceneFamilies.SpawnPoint, new[] { "Character.SpawnPoint" }, "Spawn point", (string)null),
            (SceneFamilies.StationMapIcon, new[] { "UI.Map.MapIcon" }, "Station map icon", (string)null),
            (SceneFamilies.StarterPlacement, Array.Empty<string>(), "Starter placement", (string)null),
            (SceneFamilies.CrossingController, new[] { SceneObjectRules.CrossingController }, "Grade crossing", "Crossings with signals"),
            (SceneFamilies.CrossingPad, new[] { SceneObjectRules.PadBuilder, SceneObjectRules.Marker }, "Grade crossing", "Crossings without signals"),
            (SceneFamilies.CrossingMast, new[] { ExistingEquipmentScene.MastComponent }, "Grade crossing", "Crossings without signals"),
            (SceneFamilies.CrossingBell, new[] { ExistingEquipmentScene.BellComponent }, "Grade crossing", "Crossings without signals"),
            (SceneFamilies.TrackSpan, new[] { "Track.TrackSpan" }, "Grade crossing", "Crossings without signals"),
            (SceneFamilies.LocationSign, new[] { "Helpers.TextSynchronizer", SceneObjectRules.RendererCuller, "Map.Runtime.MaskComponents.CircleMapMask" }, "Signs", "Location signs"),
            (SceneFamilies.Bridge, new[] { SceneObjectRules.RendererCuller }, "Bridge", "Rail bridges"),
            (SceneFamilies.BridgeConstruction, new[] { SceneObjectRules.ConstructionController }, "Bridge", "Rail bridges"),
            (SceneFamilies.SceneObject, new[] { SceneObjectRules.LakeSurface }, "Water", "Lake surfaces"),
            (SceneFamilies.SceneObject, new[] { SceneObjectRules.StoragePile }, "Storage display", "Storage piles"),
            (SceneFamilies.SceneObject, new[] { SceneObjectRules.LogPond }, "Storage display", "Log ponds"),
        }) {
            foreach (var name in new[] { "Loc: Crossing Bridge", "Renamed object" }) {
                var row = new SceneObservation(new object(), new TargetIdentity("Map", "World/Objects/" + name, "UnityEngine.Transform"),
                    family, true, new double[3], new double[] { 0, 0, 0, 1 }, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
                    "Placement", new SceneObservationDetails { HolderPath = family == SceneFamilies.TrackSpan ? "World/Objects/Holder" : null });
                var found = SceneObjectRules.ClassOf(row, new Node(name).With(own));
                Check(found.Category == category && found.Kind == kind, family + " named " + name + " -> " + category + " / " + kind + " (got " + found + ")");
            }
        }
        foreach (var (name, components, heldName, expected) in new[] {
            ("Speed Sign", Array.Empty<string>(), "Station Sign", "Unclassified"),
            ("Platform", Array.Empty<string>(), "Mill", "Unclassified"),
            ("Platform", new[] { "UnityEngine.Light" }, "Spotlight Outdoor", "Lights / Spotlights"),
            ("Pavilion", Array.Empty<string>(), "Mill", "Unclassified"),
        }) {
            var found = SceneObjectRules.ClassOf(new Node(name, new Node("Holder", new Node(heldName))).With(components), "Objects/" + name);
            Check(found.ToString() == expected, "Names of " + name + " and what it holds give no class: expected " + expected + ", got " + found);
        }
    }

    // Joint session 2026-12-07: grade crossings keep the kinds with and without signals; every object of a crossing shares its kind.
    static void CrossingKindFollowsTheController() {
        const string With = "Crossings with signals", Without = "Crossings without signals";
        Node Pad() => new Node("Crossing Pad").With(SceneObjectRules.PadBuilder, SceneObjectRules.Marker);
        foreach (var (shape, family, holder, kind) in new (string, string, Func<Node, Node>, string)[] {
            ("pad under a controller", SceneFamilies.CrossingPad, held => new Node("Grade Crossing", held).With(SceneObjectRules.CrossingController), With),
            ("pad beside the folder's one controller", SceneFamilies.CrossingPad, held => new Node("Crossing Folder", new Node("Grade Crossing").With(SceneObjectRules.CrossingController), held), With),
            ("pad beside two controllers", SceneFamilies.CrossingPad, held => new Node("Crossing Folder", new Node("A").With(SceneObjectRules.CrossingController), new Node("B").With(SceneObjectRules.CrossingController), held), Without),
            ("pad of a crossing object", SceneFamilies.CrossingPad, held => new Node("Crossing Unprotected", held, new Node("Sign-Crossing0 (1)").Solid()), Without),
            ("mast under a controller", SceneFamilies.CrossingMast, held => new Node("Grade Crossing", new Node("Signal 1", held)).With(SceneObjectRules.CrossingController), With),
        }) {
            var own = family == SceneFamilies.CrossingPad ? Pad() : new Node("Signal 1").With(ExistingEquipmentScene.MastComponent);
            var root = new Node("World", holder(own));
            void Link(IHierarchyNode node) { foreach (var child in node.Children) Link(child); }
            Link(root);
            var found = SceneObjectRules.ClassOf(own, "World/" + own.Name, family, false);
            Check(found.Category == "Grade crossing" && found.Kind == kind, shape + " -> " + kind + " (got " + found + ")");
        }
    }

    // The seven base-map groups whose deciding rule rests on few examples (round 8 held-out check), each with the footprint, height,
    // rail distance and span distances measured on the base map. A neutral name keeps the category; it only drops the kind the
    // station board has from its name, because that board shows no text.
    static void GroupsWhoseRulesRestOnFewExamplesKeepTheirClass() {
        Node Model() => new Node("Model").With(Mesh).Solid();
        Node Lantern() => new Node("Lantern").With("UnityEngine.Light").Solid();
        Node Walkable(Node node) { node.Collider = true; return node; }
        foreach (var (path, node, foot, height, rail, near, expected, renamed) in new (string, Node, double, double, double, (string, double)[], string, string)[] {
            ("World/Large Scenery/Bryson/Bryson Section House", Walkable(new Node("Bryson Section House", Model(), Lantern())), 5.9, 3.3, 3.5, new (string, double)[0],
                "Trackside props", "Trackside props"),
            ("World/Large Scenery/Bryson/Bryson Tower Chance Clayton", Walkable(new Node("Bryson Tower Chance Clayton", Model(), Lantern())), 9.1, 10.1, 1.0, new[] { ("IndustryUnloader", 24.2), ("TeamTrack", 23.0) },
                "Trackside props", "Trackside props"),
            ("World/Large Scenery/Sylva/Sylva Depot", Walkable(new Node("Sylva Depot", Model())), 26.9, 7.9, 2.4, new[] { ("PassengerStop", 2.4) },
                "Stations / Depots", "Stations / Depots"),
            ("World/Large Scenery/Andrews/Coal & Oil", new Node("Coal & Oil", Model(), Model()), 11.4, 1.4, 6.5, new[] { ("IndustryUnloader", 6.5), ("PassengerStop", 11.5) },
                "Industry props", "Industry props"),
            ("World/Roads Barkers/1932 Chevy Truck LP", new Node("1932 Chevy Truck LP", Model()), 6.2, 2.2, 5.4, new (string, double)[0],
                "Trackside props", "Trackside props"),
            ("World/Large Scenery/Alarka/Wood Platform 2 x 2 (9)", Walkable(new Node("Wood Platform 2 x 2 (9)").With(Mesh).Solid()), 5.7, 1.3, 0.6, new[] { ("TeamTrack", 0.1), ("PassengerStop", 21.5) },
                "Loading docks", "Loading docks"),
            ("World/Large Scenery/Alarka Signs/Sign-Station", new Node("Sign-Station").With(Mesh).Solid(), 0.5, 2.6, 21.0, new (string, double)[0],
                "Signs / Station signs", "Signs / Other signs"),
        }) {
            var evidence = new TestEvidence();
            evidence.Measure(node, 0, 0, foot, height, rail, near);
            var names = path.Split('/');
            var holder = names.Length == 3 ? new Node(names[1], node) : Node.Scenery(new Node(names[2], node));
            var world = new Node("World", holder).With(SceneObjectRules.WorldTransformer);
            string Found() => SceneObjectRules.Classify(world, evidence).Where(v => ReferenceEquals(v.Node, node) && v.Disposition == GroupDisposition.Group)
                .Select(v => v.Subcategory == null ? v.Category : v.Category + " / " + v.Subcategory).SingleOrDefault();
            Check(Found() == expected, path + ": expected " + expected + ", got " + Found());
            node.Name = "Renamed object";
            Check(Found() == renamed, path + " with a neutral name: expected " + renamed + ", got " + Found());
        }
    }

    static void SignKindsFollowObservedFields() {
        foreach (var (components, type, text, layer, kind) in new[] {
            (new[] { Culler, SceneObjectRules.CircleMask, SceneObjectRules.TextSynchronizer }, (string)null, "Ela", 0, "Location signs"),
            (new[] { Culler, Marker, Relative, SceneObjectRules.TextSynchronizer }, "Generic", "25", 0, "Speed signs"),
            (new[] { Culler, Marker, Relative }, "Generic", (string)null, 0, "Painted signs"),
            (new[] { Culler, Marker, Relative, "TMPro.TextMeshPro" }, "Generic", (string)null, 0, "Text signs"),
            (new[] { SceneObjectRules.TextSynchronizer }, (string)null, "Ela", 0, "Station signs"),
        }) {
            foreach (var name in new[] { "Rail Bridge", "Renamed object" }) {
                var node = new Node(name) { MarkerType = type, SynchronizedText = text, Layer = layer }.With(components);
                var found = SceneObjectRules.ClassOf(node, "Objects/" + name, type == "Generic" ? SceneFamilies.TrackMarker : SceneFamilies.SceneObject, false);
                Check(found.Category == "Signs" && found.Kind == kind, name + " expected Signs / " + kind + ", got " + found);
            }
        }
        foreach (var (name, expected) in new[] { ("Speed - Ela", "Signs / Painted signs"), ("Renamed object", "Signs / Painted signs") }) {
            var node = new Node(name) { MarkerType = "Generic", SynchronizedText = "not a speed", Layer = 0 }
                .With(Culler, Marker, Relative, SceneObjectRules.TextSynchronizer);
            Check(SceneObjectRules.ClassOf(node, "Objects/" + name, SceneFamilies.TrackMarker, false).ToString() == expected,
                "Without speed text, a name gives no speed sign");
            node.SynchronizedText = "25";
            node.With(SceneObjectRules.CircleMask);
            Check(SceneObjectRules.ClassOf(node, "Objects/" + name, SceneFamilies.TrackMarker, false).ToString() == expected,
                "Circle mask does not establish a speed sign");
        }
        // The word rule reads the text the marker's boards show and, only where they show none, its own or held names.
        foreach (var (name, held, shown, kind) in new[] {
            ("Station Sign", "Board", null, "Station signs"), ("StationSign Ela", "Board", null, "Station signs"), ("Station Signs (1)", "Board", null, "Station signs"),
            ("West Board", "Sign-Station", null, "Station signs"), ("Derail Sign", "Board", null, "Painted signs"), ("Station Agent", "Board", null, "Painted signs"),
            ("Renamed object", "Label", "YARD\nLIMIT", "Yard limit signs"), ("Renamed object", "Label", "Begin CTC", "CTC signs"),
            ("Yard Limit Alarka", "Label", "Begin Circuit", "Text signs"), ("Yard Limit Alarka", "Label", "", "Yard limit signs"),
            ("Sign Begin CTC Andrews", "Board", null, "CTC signs"), ("Yard Office", "Board", null, "Painted signs"),
        }) {
            var node = new Node(name, new Node(held) { ShownText = shown }.With(shown == null ? new string[0] : new[] { "TMPro.TextMeshPro" })) { MarkerType = "Generic", Layer = 0 }.With(Culler, Marker, Relative);
            var found = SceneObjectRules.ClassOf(node, "Objects/" + name, SceneFamilies.TrackMarker, false);
            Check(found.ToString() == "Signs / " + kind, name + " holding " + held + " showing " + shown + " expected Signs / " + kind + ", got " + found);
        }
    }

    // Each world holds the scene objects after a Duplicate; the expected class is the one the object has without it.
    static void CategoryAndKindComeFromTheUnpatchedState() {
        Node Panel() => new Node("Panel").With("UnityEngine.MeshRenderer", "UnityEngine.MeshFilter").Solid();
        Node End() => new Node("End", Panel(), Panel(), Panel(), Panel(), Panel(), Panel());
        const string Clock = "RollingStock.ClockController", Light = "UnityEngine.Light";
        Node Roof() => new Node("Roof").With(Mesh).Solid();
        var depot = new Node("Hewitt Depot", Roof(), new Node("Clock").With(Clock));
        var renamed = new Node("Platform shelter", Roof()).CopyOf(depot);
        var copyOfCopy = new Node("Waiting room", Roof()).CopyOf(new Node("Hewitt Depot (2)", Roof()).CopyOf(new Node("Hewitt Depot", Roof(), new Node("Clock").With(Clock))));
        var bridge = new Node("Almond Bridge").With(SceneObjectRules.ConstructionController, Culler).Solid();
        var stripped = new Node("Almond Bridge").With(Culler).Solid().CopyOf(bridge);
        var lamp = new Node("Lamp").With(Light, Mesh).Solid();
        var lot = new Node("Bryson Lot", lamp, new Node("Crate").With(Mesh).Solid().CopyOf(new Node("Crate").With(Mesh).Solid()));
        var panel = Panel();
        var deck = new Node("Plate Girder Bridge", Panel(), panel, Panel(), Panel(), Panel(), End(), End(), Panel().CopyOf(panel)).With("UnityEngine.BoxCollider").Solid();
        foreach (var (edit, world, path, node, category, kind) in new[] {
            ("A copy that has another name", new Node("World", Node.Scenery(new Node("Hewitt", depot, renamed))), "World/Large Scenery/Hewitt/Platform shelter", renamed, "Stations", "Depots"),
            ("A copy of a copy", new Node("World", Node.Scenery(new Node("Hewitt", copyOfCopy))), "World/Large Scenery/Hewitt/Waiting room", copyOfCopy, "Stations", "Depots"),
            ("A copy without the construction controller of its source", new Node("World", new Node("Bridges", bridge, stripped)), "World/Bridges/Almond Bridge", stripped, "Bridge", "Rail bridges"),
            ("A copy of another object below a group that holds only lights", new Node("World", Node.Scenery(new Node("Bryson", lot))), "World/Large Scenery/Bryson/Bryson Lot", lot, "Lights", "Lamp posts"),
            ("A copy of a deck panel of a rail bridge", new Node("World", new Node("Bridges", deck)), "World/Bridges/Plate Girder Bridge", deck, "Bridge", "Rail bridges"),
        }) {
            var found = SceneObjectRules.ClassOf(node, path);
            Check(found.Category == category && found.Kind == kind, edit + ": expected " + category + " / " + kind + ", got " + found);
            var verdict = SceneObjectRules.Classify(world.With(SceneObjectRules.WorldTransformer)).LastOrDefault(v => ReferenceEquals(v.Node, node));
            Check(verdict?.Category == category && verdict.Subcategory == kind,
                edit + ": expected the verdict " + category + " / " + kind + ", got " + verdict?.Category + " / " + verdict?.Subcategory);
        }
    }

    static void TopObjectsAreTheInventorys(BaseMapFixture map) {
        var expected = map.Objects.Where(o => o.TopSceneObject).Select(o => o.Path).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        var found = map.Verdicts.Where(v => v.Disposition == GroupDisposition.Group || v.Disposition == GroupDisposition.InspectionOnly).Select(v => v.Path).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        var missing = expected.Except(found).ToArray(); var added = found.Except(expected).ToArray();
        Check(missing.Length == 0 && added.Length == 0 && expected.Length == found.Length,
            "Top objects mismatch (" + expected.Length + " vs " + found.Length + "); missing: " + String.Join(", ", missing) + "; added: " + String.Join(", ", added));
        var roots = new HashSet<string>(found);
        foreach (var part in map.Objects.Where(o => o.ChildObject)) {
            var above = part.Path; var held = false;
            while (!held && above.LastIndexOf('/') > 0) { above = above.Substring(0, above.LastIndexOf('/')); held = roots.Contains(above); }
            Check(held && !roots.Contains(part.Path), part.Path + " must sit below a top scene object");
        }
        var containers = map.Verdicts.Where(v => v.Disposition == GroupDisposition.GroupHolder).Select(v => v.Path).ToArray();
        Check(containers.SequenceEqual(new[] { "World/Large Scenery/Bryson/Bryson Yard" }), "Only Bryson Yard is GroupHolder: " + String.Join(", ", containers));
        foreach (var o in map.Objects.Where(o => o.TopSceneObject)) {
            var verdict = map.Verdicts.First(v => v.Path == o.Path);
            Check(verdict.Category == null || verdict.Category == map.ClassOf(o).Category, o.Path + " category mismatch: " + verdict.Category + " vs " + map.ClassOf(o).Category);
        }
    }

    static void EveryListedObjectHasItsExpectedOutcome(BaseMapFixture map) {
        var wrong = map.Objects.Where(o => o.Listed && !o.ChildObject && map.Outcome(o) != o.Expected).Select(o => o.Path + ": expected " + o.Expected + ", got " + map.Outcome(o)).ToArray();
        Check(wrong.Length == 0, wrong.Length + " unexpected outcomes: " + String.Join(" | ", wrong.Take(12)));
    }

    static void NothingLandsInACatchAll(BaseMapFixture map) {
        var lost = map.Objects.Where(o => o.Listed && !o.ChildObject && (!map.ClassOf(o).Recognised || map.Places.Of(o.Path, o.At) == null)).Select(o => o.Path).ToArray();
        Check(lost.Length == 0, "Unrecognised or unplaced listed objects: " + String.Join(", ", lost));
    }

    static void NamesGiveNoClassAndTownsGivePlaces(BaseMapFixture map) {
        var wrong = new List<string>();
        foreach (var o in map.Objects.Where(o => o.Listed && !o.ChildObject && o.Node != null)) {
            var found = map.ClassOf(o).ToString();
            var name = o.Node.Name; o.Node.Name = "Renamed object";
            var renamed = map.ClassOf(o).ToString(); o.Node.Name = name;
            // The one word rule names a station, yard limit or CTC board among signs the properties left loose; it never changes a category.
            var stationBoard = new[] { "Signs / Station signs", "Signs / Yard limit signs", "Signs / CTC signs" }.Contains(found)
                && new[] { "Signs / Painted signs", "Signs / Other signs", "Signs / Text signs" }.Contains(renamed);
            if (renamed != found && !stationBoard) wrong.Add(o.Path + ": " + found + ", renamed " + renamed);
        }
        Check(!map.Objects.Where(o => o.Listed && !o.ChildObject).Any(o => map.ClassOf(o).Kind == "Pavilion"), "No listed object has Pavilion kind");
        Check(wrong.Count == 0, "Renaming changes the class: " + String.Join(" | ", wrong.Take(10)));
        var towns = new HashSet<string>(map.MapData.Select(p => p.Name), StringComparer.Ordinal);
        var misplaced = map.Objects.Where(o => o.Listed && !o.ChildObject && o.Path.StartsWith("World/Large Scenery/", StringComparison.Ordinal)).Select(o => new { o, Parts = o.Path.Split('/') })
            .Where(x => x.Parts.Length == 4 && towns.Contains(x.Parts[2]) && !towns.Any(t => t != x.Parts[2] && x.Parts[3].Contains(t.Split(' ')[0])) && map.Places.Distance(map.Places.Named(x.Parts[2]), x.o.At) <= ScenePlaces.Close)
            .Where(x => map.Places.Of(x.o.Path, x.o.At)?.Name != x.Parts[2]).Select(x => x.o.Path + " @ " + map.Places.Of(x.o.Path, x.o.At)?.Name).ToArray();
        Check(misplaced.Length == 0, "Town folder objects misplaced: " + String.Join(" | ", misplaced.Take(10)));
    }

    static void PlacesFallTogether(BaseMapFixture map) {
        foreach (var (text, expected) in new[] {
            ("Connelly", "Connelly Creek"), ("Loc: Connelly", "Connelly Creek"),
            ("Barkers", "Barker's Creek"), ("Barker's", "Barker's Creek"),
            ("Sylva Int", "Sylva"), ("E Sylva", "Sylva"),
            ("E Whittier", "Whittier"), ("Whittier E", "Whittier"), ("Whittier W", "Whittier"),
            ("Alarka Jct", "Alarka Jct"), ("Alarka", "Alarka"),
        }) Check(map.Places.Named(text)?.Name == expected, text + " -> " + expected + ", got " + map.Places.Named(text)?.Name);
        var names = map.Places.All.Select(p => p.Name).ToArray();
        Check(names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Length, "Every place has one node");
        foreach (var a in map.Places.All) foreach (var b in map.Places.All) {
            if (ReferenceEquals(a, b) || ScenePlaces.NameTier(a.From) == ScenePlaces.NameTier(b.From)) continue;
            var at = ScenePlaces.Tokens(a.Name); var bt = ScenePlaces.Tokens(b.Name);
            Check(!(at.All(bt.Contains) && ScenePlaces.NameTier(a.From) < ScenePlaces.NameTier(b.From)) || map.Places.All.Count(p => ScenePlaces.NameTier(p.From) < ScenePlaces.NameTier(b.From) && ScenePlaces.Tokens(p.Name).All(bt.Contains)) > 1, b.Name + " holds words of " + a.Name);
        }
    }

    static BaseMapObject Fiction(string path, string family, double x, double z, string expected, params string[] components) =>
        new BaseMapObject { Listed = true, Path = path, Family = family, Structure = family == SceneObjectRules.Family ? "scene-object-v1" : null, Components = components, At = new[] { x, z }, Expected = expected };
    static BaseMapObject Below(string path, params string[] components) =>
        new BaseMapObject { Listed = true, Path = path, Family = SceneObjectRules.ChildFamily, Structure = BaseMapObject.Part, Components = components, At = new[] { 0.0, 0 }, Expected = "" };
    const string Baked = SceneObjectRules.Family, Culler = "Helpers.Culling.RendererCuller", Mesh = "UnityEngine.MeshRenderer", Marker = "Track.TrackMarker", Relative = "Track.TrackRelativePosition";

    static void FictionalObjects() {
        var fiction = Fictions();
        var map = new BaseMapFixture(fiction);
        var listed = fiction.Where(o => !o.ChildObject).ToArray();
        Check(listed.Length >= 10 && listed.Length <= 30, "Unexpected fictional count: " + listed.Length);
        var wrong = listed.Where(o => map.Outcome(o) != o.Expected).Select(o => o.Path + ": expected " + o.Expected + ", got " + map.Outcome(o)).ToArray();
        Check(wrong.Length == 0, "Fictional outcome mismatches: " + String.Join(" | ", wrong));
        foreach (var o in listed.Where(o => o.TopSceneObject)) {
            var verdict = map.Verdicts.FirstOrDefault(v => v.Path == o.Path);
            Check(verdict != null && verdict.Disposition == GroupDisposition.Group && verdict.Category == map.ClassOf(o).Category, o.Path + " top object mismatch: " + verdict?.Disposition + " " + verdict?.Category);
        }
    }

    // Shared with SupportedEditsTests.
    internal static BaseMapObject[] Fictions() => new[] {
        Fiction("World/Large Scenery/Hewitt/Hewitt Depot", Baked, -13800, -8190, "Stations / Depots @ Hewitt", "RollingStock.ClockController"),
        Below("World/Large Scenery/Hewitt/Hewitt Depot/Roof", Mesh),
        Fiction("World/Large Scenery/Judson/Judson flagstopstation", Baked, -9000, -3000, "Stations / Flag stops @ Judson").Shows("flag stop"),
        Below("World/Large Scenery/Judson/Judson flagstopstation/Station", Mesh),
        Fiction("World/Large Scenery/Wilmot/Tall Post Shade (4)", Baked, 16520, 2310, "Lights / Lamp posts @ Wilmot", Culler),
        Below("World/Large Scenery/Wilmot/Tall Post Shade (4)/Bulb", "UnityEngine.Light", Mesh),
        Fiction("World/Large Scenery/Ela/Gooseneck Lamp", Baked, 9440, 7450, "Lights / Lamp posts @ Ela", Culler),
        Below("World/Large Scenery/Ela/Gooseneck Lamp/Bulb", "UnityEngine.Light", Mesh),
        Fiction("World/Signs/Whistle Post - Judson", "Generic track marker", -9050, -3020, "Signs / Painted signs @ Judson", Marker, Relative, Culler),
        Fiction("World/Signs/Derail Sign Hewitt", "Generic track marker", -13790, -8200, "Signs / Painted signs @ Hewitt", Marker, Relative, Culler),
        Fiction("World/Signs/Loc: Judson", "Location sign", -9100, -3100, "Signs / Location signs @ Judson", Culler, "Map.Runtime.MaskComponents.CircleMapMask"),
        Fiction("World/Signs/Speed - Tunnel Curve", "Generic track marker", 16400, 2250, "Signs / Speed signs @ Wilmot", Marker, Relative, Culler, "Helpers.TextSynchronizer").Says("25"),
        Fiction("World/Mile Posts/M-12", "Milepost", 2000, -200, "Signs / Mileposts @ Cochran", Culler, Marker, Relative, "Helpers.MilePost"),
        Fiction("World/Roads Judson/Crossing Unprotected - Mill Road/Sign-Crossing0 (1)", Baked, -9010, -3010, "Grade crossing / Crossings without signals @ Judson", Culler),
        Fiction("World/Roads Judson/Crossing Unprotected - Mill Road/Crossing Pad", "Crossing pad marker", -9010, -3012, "Grade crossing / Crossings without signals @ Judson", Marker, Relative, "Track.TrackCurveMeshBuilder"),
        Fiction("World/Roads Judson/Crossing Unprotected - Mill Road/Board W", "Generic track marker", -9015, -3300, "Signs / Whistle signs @ Judson", Marker, Relative, Culler),
        Fiction("World/Roads Hewitt/Grade Crossing - Main St", "Grade crossing controller", -13810, -8180, "Grade crossing / Crossings with signals @ Hewitt", "Track.Crossings.GradeCrossingController"),
        Fiction("World/Roads Hewitt/Grade Crossing - Main St/Signal 1", "Crossing mast", -13811, -8181, "Grade crossing / Crossings with signals @ Hewitt", "Track.KeyValueLampMaterialController"),
        Fiction("World/Large Scenery/Judson/Judson Pulpwood", Baked, -9020, -2990, "Storage display / Storage piles @ Judson"),
        Below("World/Large Scenery/Judson/Judson Pulpwood/Pulpwood Pile P1", "Scenery.Pile"),
        Fiction("World/Large Scenery/Judson/Judson Lumber Mill", Baked, -9030, -2980, "Industry props @ Judson").Shows("loading span"),
        Below("World/Large Scenery/Judson/Judson Lumber Mill/Shed", Mesh),
        Fiction("World/Large Scenery/Judson/Judson Culled", Baked, -9040, -2970, "Industry props @ Judson", "Helpers.SimpleCuller").Shows("loading span"),
        Below("World/Large Scenery/Judson/Judson Culled/Pavilion", Mesh), Below("World/Large Scenery/Judson/Judson Culled/Pavilion (1)", Mesh),
        Fiction("World/Roads Hewitt/Hewitt Road Bridge 30m", Baked, -13700, -8100, "Bridge / Road bridges @ Hewitt", Culler, "Map.Runtime.MaskComponents.RectangleMapMask"),
        Below("World/Roads Hewitt/Hewitt Road Bridge 30m/Deck 1", Mesh),
        Fiction("World/Large Scenery/Judson/Timber Trestle", Baked, -9200, -3200, "Bridge / Rail bridges @ Judson", Mesh).Shows("carries track"),
        Fiction("World/Large Scenery/Hewitt/Hewitt Water Tank", Baked, -13820, -8200, "Unclassified @ Hewitt", Mesh),
        Fiction("World/Rivers/Nantahala Lake", Baked, -15000, -10000, "Water / Lake surfaces @ Nantahala", "LakePolygon", Mesh),
        Fiction("World/Roads Hewitt/1940 Ford Pickup", Baked, -13750, -8150, "Trackside props @ Hewitt").Shows("beside track"),
        Below("World/Roads Hewitt/1940 Ford Pickup/Body", Mesh),
        Fiction("World/Large Scenery/Judson/Judson Freight Shed", Baked, -9060, -2960, "Industry props @ Judson", Mesh).Shows("team track span"),
        Fiction("World/Large Scenery/Judson/Judson Platform", Baked, -8700, -2700, "Platform @ Judson", Mesh).Shows("low collider"),
        Fiction("World/Large Scenery/Judson/Judson Passenger Platform", Baked, -8600, -2600, "Platform @ Judson", Mesh).Shows("low collider by a team track"),
        Fiction("World/Large Scenery/Judson/Judson Bandstand", Baked, -8800, -2800, "Other props @ Judson", Mesh).Shows("away from track"),
        Fiction("World/POIs/Judson", "Spawn point", -9000, -3000, "Spawn point @ Judson", "Character.SpawnPoint"),
        Fiction("World/Map Labels/Station Icons/Judson Station", "Station map icon", -9005, -3005, "Station map icon @ Judson", "UI.Map.MapIcon"),
    };
}
