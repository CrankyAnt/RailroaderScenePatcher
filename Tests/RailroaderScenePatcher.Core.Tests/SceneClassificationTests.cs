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
        SignKindsFollowObservedFields();
        var map = new BaseMapFixture();
        if (Environment.GetEnvironmentVariable("RSP_FIXTURE_WRITE") == "1") { map.WriteExpected(); map = new BaseMapFixture(); }
        if (Environment.GetEnvironmentVariable("RSP_FIXTURE_READOUT") == "1") Readout(map);
        TopObjectsAreTheInventorys(map);
        EveryListedObjectHasItsExpectedOutcome(map);
        NothingLandsInACatchAll(map);
        ChangesAreTheKnownOnes(map);
        PlaceChangesAreTheKnownOnes(map);
        OutcomesMatchWhatTheNamesSay(map);
        PlacesFallTogether(map);
        FictionalObjects();
        Console.WriteLine("PASS: scene classification");
    }

    static void ClassificationFollowsCharacteristics() {
        foreach (var (family, own, category, kind) in new[] {
            (SceneFamilies.Milepost, new[] { SceneObjectRules.Milepost }, "Mileposts", (string)null),
            (SceneFamilies.SpawnPoint, new[] { "Character.SpawnPoint" }, "Spawn point", (string)null),
            (SceneFamilies.StationMapIcon, new[] { "UI.Map.MapIcon" }, "Station map icon", (string)null),
            (SceneFamilies.StarterPlacement, Array.Empty<string>(), "Starter placement", (string)null),
            (SceneFamilies.CrossingController, new[] { SceneObjectRules.CrossingController }, "Grade crossing", (string)null),
            (SceneFamilies.CrossingPad, new[] { SceneObjectRules.PadBuilder, SceneObjectRules.Marker }, "Grade crossing", (string)null),
            (SceneFamilies.CrossingMast, new[] { ExistingEquipmentScene.MastComponent }, "Grade crossing", (string)null),
            (SceneFamilies.CrossingBell, new[] { ExistingEquipmentScene.BellComponent }, "Grade crossing", (string)null),
            (SceneFamilies.TrackSpan, new[] { "Track.TrackSpan" }, "Grade crossing", (string)null),
            (SceneFamilies.LocationSign, new[] { "Helpers.TextSynchronizer", SceneObjectRules.RendererCuller, "Map.Runtime.MaskComponents.CircleMapMask" }, "Sign", "Location signs"),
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
            ("Speed Sign", Array.Empty<string>(), "Station Sign", "Sign / Speed signs"),
            ("Platform", Array.Empty<string>(), "Mill", "Platform"),
            ("Platform", new[] { "UnityEngine.Light" }, "Spotlight Outdoor", "Lights / Spotlight Outdoor"),
            ("Pavilion", Array.Empty<string>(), "Mill", "Industry building"),
        }) {
            var found = SceneObjectRules.ClassOf(new Node(name, new Node("Holder", new Node(heldName))).With(components), "Objects/" + name);
            Check(found.ToString() == expected, "Held name for " + name + " expected " + expected + ", got " + found);
        }
    }

    static void SignKindsFollowObservedFields() {
        foreach (var (components, type, text, layer, kind) in new[] {
            (new[] { Culler, SceneObjectRules.CircleMask, SceneObjectRules.TextSynchronizer }, (string)null, "Ela", 0, "Location signs"),
            (new[] { Culler, Marker, Relative, SceneObjectRules.TextSynchronizer }, "Generic", "25", 0, "Speed signs"),
            (new[] { Marker, Relative }, "Generic", (string)null, 4, "Whistle signs"),
            (new[] { SceneObjectRules.TextSynchronizer }, (string)null, "Ela", 0, "Station signs"),
        }) {
            foreach (var name in new[] { "Rail Bridge", "Renamed object" }) {
                var node = new Node(name) { MarkerType = type, SynchronizedText = text, Layer = layer }.With(components);
                var found = SceneObjectRules.ClassOf(node, "Objects/" + name, type == "Generic" ? SceneFamilies.TrackMarker : SceneFamilies.SceneObject, false);
                Check(found.Category == "Sign" && found.Kind == kind, name + " expected Sign / " + kind + ", got " + found);
            }
        }
        foreach (var (name, expected) in new[] { ("Speed - Ela", "Sign / Speed signs"), ("Renamed object", "Track marker") }) {
            var node = new Node(name) { MarkerType = "Generic", SynchronizedText = "not a speed", Layer = 0 }
                .With(Culler, Marker, Relative, SceneObjectRules.TextSynchronizer);
            Check(SceneObjectRules.ClassOf(node, "Objects/" + name, SceneFamilies.TrackMarker, false).ToString() == expected,
                "Without speed text, only matching name gives speed sign");
            node.SynchronizedText = "25";
            node.With(SceneObjectRules.CircleMask);
            Check(SceneObjectRules.ClassOf(node, "Objects/" + name, SceneFamilies.TrackMarker, false).ToString() == expected,
                "Circle mask does not establish a speed sign");
        }
    }

    static void Readout(BaseMapFixture map) {
        foreach (var place in map.Places.All.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
            Console.WriteLine("PLACE " + place.Name + " [" + place.From + "] names: " + String.Join("; ", place.Names) + " points (" + place.PointsFrom + "): " + String.Join(" ", place.Points.Select(p => Math.Round(p[0]) + "," + Math.Round(p[1]))));
        foreach (var o in map.Objects.Where(o => o.Listed && !o.ChildObject)) {
            var named = map.Places.NamedInPath(o.Path).FirstOrDefault(); var nearest = map.Places.Nearest(o.At);
            Console.WriteLine("ROW " + o.Path + " | " + o.Family + " | today " + o.Today + " | " + map.Outcome(o) + " | named " + (named?.Name ?? "-") + " " + Math.Round(map.Places.Distance(named, o.At)) + " nearest " + nearest?.Name + " " + Math.Round(map.Places.Distance(nearest, o.At)));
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

    static readonly Dictionary<string, string[]> KnownChanges = new Dictionary<string, string[]> {
        ["Other -> Industry building"] = new[] { "World/Large Scenery/Robinson Gap Mine/Coal Loader" },
        ["Other -> Water"] = new[] { "World/Rivers/Fontana Lake (1)", "World/Rivers/Fontana Lake (2)" },
        ["Other -> Road scenery"] = new[] { "World/Roads Barkers/1932 Chevy Truck LP" },
        ["Track marker -> Station building"] = new[] { "World/Large Scenery/Hemingway/Hemingway flagstopstation" },
    };
    static Dictionary<string, string[]> Known(BaseMapFixture map) => KnownChanges.Concat(new[] { new KeyValuePair<string, string[]>("Sign -> Mileposts",
        map.Objects.Where(o => o.Listed && o.Family == "Milepost").Select(o => o.Path).ToArray()) }).ToDictionary(p => p.Key, p => p.Value);

    static void ChangesAreTheKnownOnes(BaseMapFixture map) {
        var changes = map.Objects.Where(o => o.Listed && !o.ChildObject).Select(o => new { o.Path, From = o.Today.Split(new[] { " / " }, StringSplitOptions.None)[0], To = map.ClassOf(o).Category })
            .Where(c => c.From != c.To).GroupBy(c => c.From + " -> " + c.To).ToDictionary(g => g.Key, g => g.Select(c => c.Path).ToArray());
        if (Environment.GetEnvironmentVariable("RSP_FIXTURE_READOUT") == "1") foreach (var change in changes) Console.WriteLine("CHANGE " + change.Key + " (" + change.Value.Length + "): " + String.Join(", ", change.Value));
        var known = Known(map);
        var unknown = changes.Where(c => !known.TryGetValue(c.Key, out var paths) || !paths.OrderBy(p => p, StringComparer.Ordinal).SequenceEqual(c.Value.OrderBy(p => p, StringComparer.Ordinal))).Select(c => c.Key + " (" + c.Value.Length + "): " + String.Join(", ", c.Value.Take(5))).ToArray();
        Check(unknown.Length == 0 && changes.Count == known.Count, "Unexpected category changes: " + String.Join(" | ", unknown));
    }

    static readonly (string Why, string From, string To, (string Path, double X, double Z)[] Objects)[] KnownPlaceChanges = {
        ("Whittier stands at its map label, farther from these objects than EWH Interchange", "Whittier", "EWH Interchange", new[] {
            ("Setups/Starter Equipment Setup/starter-ewh-wreck", 12582.0, 4885.0), ("Setups/Starter Equipment Setup/starter-wh-l", 12499.0, 4929.0),
            ("World/Mile Posts/T-56", 13718.0, 4249.0), ("World/Mile Posts/T-57", 12329.0, 4954.0) }),
        ("Alarka Jct stands at its map label, farther than the Robinson Branch Loc: board", "Alarka Jct", "Robinson Branch", new[] { ("World/Large Scenery/Robinson Gap Mine/Coal Loader", 1318.0, 2189.0) }),
        ("Brooks stands at its map label, farther than the Robinson Branch Loc: board", "Brooks", "Robinson Branch", new[] { ("World/Large Scenery/Sylva/Sylva Signs", 0.0, 0.0) }),
        ("Dillsboro stands at its map label, farther than Sylva", "Dillsboro", "Sylva", new[] { ("World/Mile Posts/T-47", 23406.0, -1036.0) }),
        ("Barker's Creek stands at its map label, farther than Cowee", "Barker's Creek", "Cowee", new[] { ("World/Mile Posts/T-50", 19455.0, -439.0) }),
        ("Walker stands at its area, farther than Bryson", "Walker", "Bryson", new[] { ("World/Mile Posts/T-63", 5873.0, 5706.0) }),
        ("Bryson stands at its map label, farther than Hemingway", "Bryson", "Hemingway", new[] {
            ("World/Mile Posts/T-65", 3338.0, 4280.0), ("World/Signs/Speed - Bryson Horseshoe", 1861.0, 3766.0), ("World/Signs/Speed - Bryson Horseshoe", 1679.0, 3999.0),
            ("World/Signs/Speed - Bryson Horseshoe Above", 2005.0, 3922.0) }),
        ("Andrews stands at its map label, farther than Rhodo", "Andrews", "Rhodo", new[] { ("World/Mile Posts/T-96", -26223.0, -19308.0) }),
        ("Wesser stands at its map label, farther than Almond", "Wesser", "Almond", new[] { ("World/Signs/Speed - Fontana South Curve", -6496.0, -3752.0) }),
    };

    // Baseline snapshot check using all source points instead of PositionOrder.
    static string PreviousPlace(BaseMapFixture map, BaseMapObject o) {
        var points = new Dictionary<ScenePlace, List<double[]>>();
        var sources = map.MapData.Concat(map.Objects.Where(x => !x.ChildObject).SelectMany(x => ScenePlaces.SourcesOf(x.Path, x.At)));
        foreach (var g in sources.GroupBy(s => new { Tier = ScenePlaces.NameTier(s.Kind), Loc = s.Kind == PlaceSourceKind.LocBoard, s.Kind, Key = String.Join(" ", ScenePlaces.Tokens(s.Name)) })) {
            var place = map.Places.All.FirstOrDefault(p => p.Names.Any(n => String.Join(" ", ScenePlaces.Tokens(n)) == g.Key.Key));
            if (place == null) continue;
            if (!points.TryGetValue(place, out var list)) points[place] = list = new List<double[]>();
            var at = (ScenePlaces.NameTier(g.Key.Kind) == 0 ? sources.Where(s => ScenePlaces.NameTier(s.Kind) == 0 && String.Join(" ", ScenePlaces.Tokens(s.Name)) == g.Key.Key) : g).Select(s => s.At).ToArray();
            if (g.Key.Loc) list.AddRange(at);
            else { var xs = at.Select(p => p[0]).OrderBy(v => v).ToArray(); var zs = at.Select(p => p[1]).OrderBy(v => v).ToArray(); double Mid(double[] v) => v.Length % 2 == 1 ? v[v.Length / 2] : (v[v.Length / 2 - 1] + v[v.Length / 2]) / 2; var point = new[] { Mid(xs), Mid(zs) }; if (!list.Any(p => p[0] == point[0] && p[1] == point[1])) list.Add(point); }
        }
        double Distance(ScenePlace p) => p == null || !points.TryGetValue(p, out var list) || list.Count == 0 ? Double.PositiveInfinity : list.Min(q => Math.Sqrt((q[0] - o.At[0]) * (q[0] - o.At[0]) + (q[1] - o.At[1]) * (q[1] - o.At[1])));
        var named = map.Places.NamedInPath(o.Path);
        var near = named.FirstOrDefault(p => Distance(p) <= ScenePlaces.Close) ?? named.Where(p => Distance(p) <= ScenePlaces.NameReach).OrderBy(Distance).FirstOrDefault();
        return (near ?? map.Places.All.OrderBy(Distance).First()).Name;
    }

    static void PlaceChangesAreTheKnownOnes(BaseMapFixture map) {
        var changed = map.Objects.Where(o => o.Listed && !o.ChildObject).Select(o => new { o, From = PreviousPlace(map, o), To = map.Places.Of(o.Path, o.At)?.Name }).Where(c => c.From != c.To)
            .Select(c => c.From + " -> " + c.To + ": " + c.o.Path + " @ " + c.o.At[0] + "," + c.o.At[1]).OrderBy(s => s, StringComparer.Ordinal).ToArray();
        var known = KnownPlaceChanges.SelectMany(k => k.Objects.Select(x => k.From + " -> " + k.To + ": " + x.Path + " @ " + x.X + "," + x.Z)).OrderBy(s => s, StringComparer.Ordinal).ToArray();
        Check(changed.SequenceEqual(known), "Unexpected place changes: " + String.Join(" | ", changed.Except(known)) + "; missing: " + String.Join(" | ", known.Except(changed)));
        foreach (var k in KnownPlaceChanges) foreach (var x in k.Objects) {
            var row = map.Objects.Single(o => o.Listed && o.Path == x.Path && o.At[0] == x.X && o.At[1] == x.Z);
            Check(row.Expected.EndsWith(" @ " + k.To, StringComparison.Ordinal), x.Path + " @ " + x.X + "," + x.Z + " expected at " + k.To + " (" + k.Why + "), got " + row.Expected);
        }
    }

    static void OutcomesMatchWhatTheNamesSay(BaseMapFixture map) {
        var wrong = new List<string>();
        var prefixes = new[] { ("Loc: ", "Location signs"), ("Whistle Sign", "Whistle signs"), ("Speed", "Speed signs"), ("Yard Limit", "Yard limits") };
        foreach (var o in map.Objects.Where(o => o.Listed && !o.ChildObject)) {
            var found = map.ClassOf(o);
            if (!o.Name.StartsWith("Loc: ", StringComparison.Ordinal) && o.Family == "Milepost") {
                if (found.Category != "Mileposts" || found.Kind != null) wrong.Add(o.Path + ": " + found);
                continue;
            }
            var kind = prefixes.Where(p => o.Name.StartsWith(p.Item1, StringComparison.Ordinal)).Select(p => p.Item2).FirstOrDefault();
            if (kind != null && (found.Kind != kind || found.Category != "Sign")) wrong.Add(o.Path + ": " + found + ", expected Sign / " + kind);
        }
        Check(!map.Objects.Where(o => o.Listed && !o.ChildObject).Any(o => map.ClassOf(o).Kind == "Pavilion"), "No listed object has Pavilion kind");
        Check(wrong.Count == 0, "Sign kinds mismatch: " + String.Join(" | ", wrong.Take(10)));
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
        new BaseMapObject { Listed = true, Path = path, Family = family, Structure = family == SceneObjectRules.Family ? "scene-object-v1" : null, Components = components, At = new[] { x, z }, Today = "", Expected = expected };
    static BaseMapObject Below(string path, params string[] components) =>
        new BaseMapObject { Listed = true, Path = path, Family = SceneObjectRules.ChildFamily, Structure = BaseMapObject.Part, Components = components, At = new[] { 0.0, 0 }, Today = "", Expected = "" };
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
        if (Environment.GetEnvironmentVariable("RSP_FIXTURE_READOUT") == "1") foreach (var o in listed) Console.WriteLine("FICTION " + o.Path + " | " + map.Outcome(o));
    }

    // Shared with SupportedEditsTests.
    internal static BaseMapObject[] Fictions() => new[] {
        Fiction("World/Large Scenery/Hewitt/Hewitt Depot", Baked, -13800, -8190, "Station building / Depots @ Hewitt"),
        Below("World/Large Scenery/Hewitt/Hewitt Depot/Roof", Mesh),
        Fiction("World/Large Scenery/Judson/Judson flagstopstation", Baked, -9000, -3000, "Station building / Flag stop stations @ Judson"),
        Below("World/Large Scenery/Judson/Judson flagstopstation/Station", Mesh),
        Fiction("World/Large Scenery/Wilmot/Tall Post Shade (4)", Baked, 16520, 2310, "Lights / Tall Post Shade @ Wilmot", Culler),
        Below("World/Large Scenery/Wilmot/Tall Post Shade (4)/Bulb", "UnityEngine.Light"),
        Fiction("World/Large Scenery/Ela/Gooseneck Lamp", Baked, 9440, 7450, "Lights / Gooseneck Lamp @ Ela", Culler),
        Below("World/Large Scenery/Ela/Gooseneck Lamp/Bulb", "UnityEngine.Light"),
        Fiction("World/Signs/Whistle Post - Judson", "Generic track marker", -9050, -3020, "Sign / Whistle signs @ Judson", Marker, Relative, Culler),
        Fiction("World/Signs/Derail Sign Hewitt", "Generic track marker", -13790, -8200, "Sign / Other signs @ Hewitt", Marker, Relative, Culler),
        Fiction("World/Signs/Loc: Judson", "Location sign", -9100, -3100, "Sign / Location signs @ Judson", Culler, "Map.Runtime.MaskComponents.CircleMapMask"),
        Fiction("World/Signs/Speed - Tunnel Curve", "Generic track marker", 16400, 2250, "Sign / Speed signs @ Wilmot", Marker, Relative, Culler),
        Fiction("World/Mile Posts/M-12", "Milepost", 2000, -200, "Mileposts @ Cochran", Culler, Marker, Relative, "Helpers.MilePost"),
        Fiction("World/Roads Judson/Crossing Unprotected - Mill Road/Sign-Crossing0 (1)", Baked, -9010, -3010, "Grade crossing @ Judson", Culler),
        Fiction("World/Roads Judson/Crossing Unprotected - Mill Road/Crossing Pad", "Crossing pad marker", -9010, -3012, "Grade crossing @ Judson", Marker, Relative, "Track.TrackCurveMeshBuilder"),
        Fiction("World/Roads Hewitt/Grade Crossing - Main St", "Grade crossing controller", -13810, -8180, "Grade crossing @ Hewitt", "Track.Crossings.GradeCrossingController"),
        Fiction("World/Roads Hewitt/Grade Crossing - Main St/Signal 1", "Crossing mast", -13811, -8181, "Grade crossing @ Hewitt", "Track.KeyValueLampMaterialController"),
        Fiction("World/Large Scenery/Judson/Judson Pulpwood", Baked, -9020, -2990, "Storage display / Storage piles @ Judson"),
        Below("World/Large Scenery/Judson/Judson Pulpwood/Pulpwood Pile P1", "Scenery.Pile"),
        Fiction("World/Large Scenery/Judson/Judson Lumber Mill", Baked, -9030, -2980, "Industry building / Lumber Mill @ Judson"),
        Below("World/Large Scenery/Judson/Judson Lumber Mill/Shed", Mesh),
        Fiction("World/Large Scenery/Judson/Judson Culled", Baked, -9040, -2970, "Industry building @ Judson", "Helpers.SimpleCuller"),
        Below("World/Large Scenery/Judson/Judson Culled/Pavilion", Mesh), Below("World/Large Scenery/Judson/Judson Culled/Pavilion (1)", Mesh),
        Fiction("World/Roads Hewitt/Hewitt Road Bridge 30m", Baked, -13700, -8100, "Bridge / Road bridges @ Hewitt", Culler, "Map.Runtime.MaskComponents.RectangleMapMask"),
        Below("World/Roads Hewitt/Hewitt Road Bridge 30m/Deck 1", Mesh),
        Fiction("World/Large Scenery/Judson/Timber Trestle", Baked, -9200, -3200, "Bridge @ Judson", Mesh),
        Fiction("World/Large Scenery/Hewitt/Hewitt Water Tank", Baked, -13820, -8200, "Railroad service building / Water Tank @ Hewitt", Mesh),
        Fiction("World/Rivers/Nantahala Lake", Baked, -15000, -10000, "Water / Lake surfaces @ Nantahala", "LakePolygon", Mesh),
        Fiction("World/Roads Hewitt/1940 Ford Pickup", Baked, -13750, -8150, "Road scenery / 1940 Ford Pickup @ Hewitt"),
        Below("World/Roads Hewitt/1940 Ford Pickup/Body", Mesh),
        Fiction("World/POIs/Judson", "Spawn point", -9000, -3000, "Spawn point @ Judson", "Character.SpawnPoint"),
        Fiction("World/Map Labels/Station Icons/Judson Station", "Station map icon", -9005, -3005, "Station map icon @ Judson", "UI.Map.MapIcon"),
    };
}
