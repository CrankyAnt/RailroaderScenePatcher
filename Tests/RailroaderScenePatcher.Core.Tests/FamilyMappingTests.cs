// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;

// Family names and row counts against the base-game fixture (inactive starter markers omitted, Plate Girder Bridge corrected).
static class FamilyMappingTests {
    const string FormerSceneObjects = "(former family of the scene objects with child objects)",
        LocationSignsBefore = "(former family of the location signs)", StarterPlacementsBefore = "(former family of the starter placement markers)",
        ControllersBefore = "(former family of the grade crossing controllers)", GenericMarkersBefore = "(former family of the generic track markers)";
    static readonly Dictionary<string, string> Renamed = new Dictionary<string, string> {
        [LocationSignsBefore] = "Location sign", [StarterPlacementsBefore] = "Starter placement marker",
        [ControllersBefore] = "Grade crossing controller", [GenericMarkersBefore] = "Generic track marker",
    };
    static readonly Dictionary<string, int> Kept = new Dictionary<string, int> {
        ["Milepost"] = 54, ["Crossing pad marker"] = 47, ["Spawn point"] = 22, ["Track span"] = 21, ["Station map icon"] = 15,
        ["Crossing mast"] = 8, ["Crossing bell"] = 4, ["Bridge"] = 1, ["Bridge construction scenery"] = 1,
    };

    internal static void Run() {
        CodeNamesFollowTheMapping();
        FixtureFamiliesChangeOnlyByTheMapping();
        Console.WriteLine("PASS: family values change only by the family mapping");
    }

    static string Former(string family, string structure) {
        if (family == SceneObjectRules.Family) return structure == null || structure == SceneObjects.Structure ? FormerSceneObjects : null;
        if (family == SceneObjectRules.ChildFamily) return structure == ChildObjects.Structure ? FormerSceneObjects : null;
        return Renamed.Where(pair => pair.Value == family).Select(pair => pair.Key).FirstOrDefault() ?? (Kept.ContainsKey(family ?? "") ? family : null);
    }

    static void CodeNamesFollowTheMapping() {
        foreach (var (actual, expected) in new[] {
            (SceneObjectRules.Family, "Scene object"), (SceneFamilies.SceneObject, "Scene object"),
            (SceneObjectRules.ChildFamily, "Child object"), (SceneFamilies.ChildObject, "Child object"),
            (SceneFamilies.LocationSign, "Location sign"), (StarterPlacements.Family, "Starter placement marker"), (SceneFamilies.StarterPlacement, "Starter placement marker"),
            (SceneFamilies.CrossingController, "Grade crossing controller"), (ObjectMarkingGeometry.ControllerFamily, "Grade crossing controller"),
            (SceneFamilies.CrossingMast, "Crossing mast"), (SceneFamilies.CrossingBell, "Crossing bell"),
            (SceneFamilies.Bridge, "Bridge"), (SceneFamilies.BridgeConstruction, "Bridge construction scenery"),
            (SceneFamilies.TrackMarker, "Generic track marker"), (SceneClassification.TrackMarker, "Track marker"),
            (SceneFamilies.Milepost, "Milepost"), (SceneFamilies.CrossingPad, "Crossing pad marker"),
            (SceneFamilies.SpawnPoint, "Spawn point"), (SceneFamilies.TrackSpan, "Track span"),
            (SceneFamilies.StationMapIcon, "Station map icon"), (SceneClassification.StarterPlacement, "Starter placement"),
            (SceneObjects.Structure, "scene-object-v1"), (ChildObjects.Structure, "child-object-v1"), (LocationSigns.Structure, "location-sign-v1"),
        }) Check(actual == expected, "Expected " + expected + ", got " + actual);
    }

    static void FixtureFamiliesChangeOnlyByTheMapping() {
        var map = new BaseMapFixture();
        var listed = map.Objects.Where(o => o.Listed).ToArray();
        var unknown = listed.Where(o => Former(o.Family, o.Structure) == null).Select(o => o.Path + " (" + o.Family + ", " + (o.Structure ?? "no structure") + ")").ToArray();
        Check(unknown.Length == 0, "Unexpected family/structure rows: " + String.Join("; ", unknown.Take(5)));
        var byFormer = listed.GroupBy(o => Former(o.Family, o.Structure)).ToDictionary(g => g.Key, g => g.ToArray());
        int Count(string key) => byFormer.TryGetValue(key, out var rows) ? rows.Length : 0;

        var former = byFormer[FormerSceneObjects];
        Check(former.Length == 1536, "Former scene-object family holds 1536 rows, got " + former.Length);
        Check(former.Count(o => o.Structure == SceneObjects.Structure && o.Family == SceneObjectRules.Family) == 135, "135 scene-object-v1 rows");
        Check(former.Count(o => o.Structure == ChildObjects.Structure && o.Family == SceneObjectRules.ChildFamily) == 1398, "1398 child-object-v1 rows");
        var unstructured = former.Where(o => o.Structure == null).ToArray();
        Check(unstructured.Length == 3 && unstructured.All(o => o.Family == SceneObjectRules.Family)
            && unstructured.Select(o => o.Path).OrderBy(p => p, StringComparer.Ordinal).SequenceEqual(new[] {
                "World/Large Scenery/Bryson/Bryson Signs", "World/Large Scenery/Ela/Signs", "World/Large Scenery/Sylva/Sylva Signs" }),
            "Three unstructured sign holders are Scene object");

        var signs = byFormer[LocationSignsBefore];
        Check(signs.Length == 55 && signs.All(o => o.Name.StartsWith("Loc:", StringComparison.Ordinal) && o.Family == "Location sign")
            && signs.Count(o => o.Structure == LocationSigns.Structure) == 8 && signs.Count(o => o.Structure == null) == 47, "55 Location sign rows");
        Check(Count(StarterPlacementsBefore) == 8 && byFormer[StarterPlacementsBefore].All(o => o.Family == "Starter placement marker"), "8 Starter placement marker rows");
        Check(Count(GenericMarkersBefore) == 103 && byFormer[GenericMarkersBefore].All(o => o.Family == "Generic track marker" && o.Structure != StarterPlacementScene.Structure), "103 Generic track marker rows");
        Check(Count(ControllersBefore) == 4 && byFormer[ControllersBefore].All(o => o.Family == "Grade crossing controller"), "4 Grade crossing controller rows");
        foreach (var pair in Kept) Check(Count(pair.Key) == pair.Value, pair.Key + " expected " + pair.Value + ", got " + Count(pair.Key));
        Check(byFormer.Keys.All(k => k == FormerSceneObjects || Renamed.ContainsKey(k) || Kept.ContainsKey(k)), "No unexpected family appears");
        Check(listed.Length == 1536 + 55 + 8 + 4 + 103 + Kept.Values.Sum(), "Unexpected listed total: " + listed.Length);

        var unused = new[] { "starter-bc", "starter-br-coaling", "starter-dbs1", "starter-dbs2", "starter-dbtt2", "starter-editor", "starter-ewh-coaling", "starter-wh-p" }
            .Select(n => "Setups/Starter Equipment Setup/" + n).ToArray();
        var found = map.Objects.Where(o => unused.Contains(o.Path)).ToArray();
        Check(found.Length == unused.Length && found.All(o => !o.Listed && o.Family == null), "Inactive starter markers are not listed");
        Check(!listed.Any(o => o.Family == SceneFamilies.TrackMarker && o.Path.StartsWith("Setups/", StringComparison.Ordinal)), "No Setups/ marker listed as Generic track marker");
    }
}
