// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// Compact synthetic scene fixture covering every patcher family and structural edge case
// without pinning Railroader map inventories or row counts.
sealed class BaseMapObject {
    public bool Listed;
    public string Path, Family, Structure, Expected;
    public string[] Components;
    public double[] At;
    public Node Node;
    public string Name => Path.Substring(Path.LastIndexOf('/') + 1);
    public bool TopSceneObject => Listed && Family == SceneObjectRules.Family;
    public bool ChildObject => Listed && Family == SceneObjectRules.ChildFamily;
    public const string Part = "child-object-v1";
}

sealed class BaseMapFixture {
    const string Culler = "Helpers.Culling.RendererCuller", Simple = "Helpers.SimpleCuller",
        GoCuller = "Helpers.Culling.GameObjectCuller", Mesh = "UnityEngine.MeshRenderer",
        Marker = "Track.TrackMarker", Relative = "Track.TrackRelativePosition",
        TextSync = "Helpers.TextSynchronizer", Milepost = "Helpers.MilePost",
        Pad = "Track.TrackCurveMeshBuilder", RectMask = "Map.Runtime.MaskComponents.RectangleMapMask",
        CircleMask = "Map.Runtime.MaskComponents.CircleMapMask", Construction = "Game.Mow.TrackConstructionScenery",
        Crossing = "Track.Crossings.GradeCrossingController", KvObj = "KeyValue.Runtime.KeyValueObject",
        GlobalKv = "RollingStock.Controls.GlobalKeyValueObject", Mast = "Track.KeyValueLampMaterialController",
        Bell = "Audio.IntegerLoopingPlayer", Span = "Track.TrackSpan", Spawn = "Character.SpawnPoint",
        MapIcon = "UI.Map.MapIcon", Canvas = "UnityEngine.Canvas", Rect = "UnityEngine.RectTransform";

    public readonly List<BaseMapObject> Objects = new List<BaseMapObject>();
    public readonly List<PlaceSource> MapData = new List<PlaceSource>();
    public readonly Node World = new Node("World").With(SceneObjectRules.WorldTransformer);
    public ScenePlaces Places;
    public IReadOnlyList<SceneObjectVerdict> Verdicts;

    static bool GivesPresence(string type) =>
        type == "UnityEngine.Light" || type.EndsWith("Collider", StringComparison.Ordinal)
        || (type.EndsWith("Renderer", StringComparison.Ordinal) && !SceneObjectRules.EffectRenderers.Contains(type) && type != "UnityEngine.CanvasRenderer");

    static BaseMapObject Obj(string path, string family, string structure, double x, double z, string expected, params string[] components) =>
        new BaseMapObject { Listed = true, Path = path, Family = family, Structure = structure, At = new[] { x, z }, Expected = expected, Components = components };
    static BaseMapObject Child(string path, double x, double z, params string[] components) =>
        new BaseMapObject { Listed = true, Path = path, Family = SceneObjectRules.ChildFamily, Structure = BaseMapObject.Part, At = new[] { x, z }, Expected = "", Components = components };
    static BaseMapObject Unlisted(string path, double x, double z, params string[] components) =>
        new BaseMapObject { Listed = false, Path = path, At = new[] { x, z }, Expected = "", Components = components };

    static IEnumerable<PlaceSource> SyntheticPlaces() => new[] {
        new PlaceSource(PlaceSourceKind.MapDataArea, "Alarka", new[] { 4144.0, -3108 }),
        new PlaceSource(PlaceSourceKind.MapDataPassengerStop, "Alarka", new[] { 4193.0, -3133 }),
        new PlaceSource(PlaceSourceKind.MapDataArea, "Alarka Jct", new[] { 1604.0, 1659 }),
        new PlaceSource(PlaceSourceKind.MapDataPassengerStop, "Alarka Jct", new[] { 1725.0, 1467 }),
        new PlaceSource(PlaceSourceKind.MapDataArea, "Almond", new[] { -6361.0, -1250 }),
        new PlaceSource(PlaceSourceKind.MapDataPassengerStop, "Almond", new[] { -6301.0, -1369 }),
        new PlaceSource(PlaceSourceKind.MapDataArea, "Andrews", new[] { -29644.0, -19913 }),
        new PlaceSource(PlaceSourceKind.MapDataPassengerStop, "Andrews", new[] { -29987.0, -20090 }),
        new PlaceSource(PlaceSourceKind.MapDataArea, "Barker's Creek", new[] { 18414.0, 203 }),
        new PlaceSource(PlaceSourceKind.MapDataArea, "Bryson", new[] { 4421.0, 5340 }),
        new PlaceSource(PlaceSourceKind.MapDataPassengerStop, "Bryson", new[] { 4493.0, 5415 }),
        new PlaceSource(PlaceSourceKind.MapDataArea, "Cochran", new[] { 2084.0, -288 }),
        new PlaceSource(PlaceSourceKind.MapDataPassengerStop, "Cochran", new[] { 2003.0, -213 }),
        new PlaceSource(PlaceSourceKind.MapDataArea, "Connelly Creek", new[] { 12505.0, 2506 }),
        new PlaceSource(PlaceSourceKind.MapDataArea, "Dillsboro", new[] { 21912.0, -1610 }),
        new PlaceSource(PlaceSourceKind.MapDataPassengerStop, "Dillsboro", new[] { 22374.0, -1417 }),
        new PlaceSource(PlaceSourceKind.MapDataArea, "Ela", new[] { 9465.0, 7469 }),
        new PlaceSource(PlaceSourceKind.MapDataPassengerStop, "Ela", new[] { 9560.0, 7407 }),
        new PlaceSource(PlaceSourceKind.MapDataArea, "Hemingway", new[] { 2833.0, 3075 }),
        new PlaceSource(PlaceSourceKind.MapDataPassengerStop, "Hemingway", new[] { 2834.0, 3064 }),
        new PlaceSource(PlaceSourceKind.MapDataArea, "Hewitt", new[] { -13705.0, -8136 }),
        new PlaceSource(PlaceSourceKind.MapDataArea, "Nantahala", new[] { -16162.0, -11084 }),
        new PlaceSource(PlaceSourceKind.MapDataPassengerStop, "Nantahala", new[] { -15596.0, -10599 }),
        new PlaceSource(PlaceSourceKind.MapDataArea, "Rhodo", new[] { -23000.0, -18000 }),
        new PlaceSource(PlaceSourceKind.MapDataArea, "Sylva", new[] { 25075.0, -681 }),
        new PlaceSource(PlaceSourceKind.MapDataPassengerStop, "Sylva", new[] { 24636.0, -940 }),
        new PlaceSource(PlaceSourceKind.MapDataArea, "Whittier", new[] { 12278.0, 5770 }),
        new PlaceSource(PlaceSourceKind.MapDataPassengerStop, "Whittier", new[] { 12255.0, 5873 }),
        new PlaceSource(PlaceSourceKind.MapDataArea, "Wilmot", new[] { 16507.0, 2281 }),
        new PlaceSource(PlaceSourceKind.MapDataPassengerStop, "Wilmot", new[] { 16483.0, 2296 }),
    };

    static IEnumerable<BaseMapObject> SyntheticObjects() {
        const string sc = SceneObjectRules.Family, sStruct = SceneObjects.Structure,
            brysonCrossing = "World/Large Scenery/Bryson/Grade Crossing - Bryson Everett",
            alarkaCrossing = "World/Large Scenery/Alarka Jct/Crossing Unprotected (1)",
            nantahalaCrossing = "World/Large Scenery/Nantahala/Crossing Unprotected",
            oldRiver = "World/Roads Bryson/Old River Rd/Crossing Unprotected";
        return new[] {
            // Area progression containers under World/Large Scenery.
            Unlisted("World/Large Scenery/Alarka", 4350, -3310, SceneObjectRules.AreaProgression),
            Unlisted("World/Large Scenery/Alarka Jct", 1730, 1290, SceneObjectRules.AreaProgression),
            Unlisted("World/Large Scenery/Almond", -6320, -1340, SceneObjectRules.AreaProgression),
            Unlisted("World/Large Scenery/Bryson", 4200, 5200, SceneObjectRules.AreaProgression),
            Unlisted("World/Large Scenery/Ela", 9465, 7469, SceneObjectRules.AreaProgression),
            Unlisted("World/Large Scenery/Nantahala", -15586, -10599, SceneObjectRules.AreaProgression),
            Unlisted("World/Large Scenery/Sylva", 25075, -681, SceneObjectRules.AreaProgression),

            // Stations and depots with child parts / ground masks.
            Obj("World/Large Scenery/Alarka Jct/Alarka Jct Station", sc, sStruct, 1733, 1473, "Station building / Stations @ Alarka Jct", Mesh),
            Child("World/Large Scenery/Alarka Jct/Alarka Jct Station/Mask", 1732, 1473, RectMask, Mesh),
            Obj("World/Large Scenery/Alarka/Alarka Depot", sc, sStruct, 4180, -3133, "Station building / Depots @ Alarka", Mesh),
            Child("World/Large Scenery/Alarka/Alarka Depot/Mask", 4180, -3133, RectMask, Mesh),
            Obj("World/Large Scenery/Nantahala/Nantahala Station", sc, sStruct, -15586, -10599, "Station building / Stations @ Nantahala", Mesh),
            Child("World/Large Scenery/Nantahala/Nantahala Station/Hall", -15586, -10599, Mesh),

            // GroupHolder container (Bryson Yard) holding multiple independent lights.
            Obj("World/Large Scenery/Bryson/Bryson Yard/Tall Post Shade", sc, sStruct, 4168, 5317, "Lights / Tall Post Shade @ Bryson", Culler, Mesh),
            Child("World/Large Scenery/Bryson/Bryson Yard/Tall Post Shade/Bulb", 4168, 5317, Mesh),
            Obj("World/Large Scenery/Bryson/Bryson Yard/Tall Post Shade (1)", sc, sStruct, 4801, 5576, "Lights / Tall Post Shade @ Bryson", Culler, Mesh),
            Child("World/Large Scenery/Bryson/Bryson Yard/Tall Post Shade (1)/Bulb", 4801, 5575, Mesh),

            // Rail bridges, road bridges, dedicated Bridge family, and bridge construction scenery.
            Obj("World/Large Scenery/Almond/Almond Road Bridge", sc, sStruct, -6338, -1095, "Bridge / Road bridges @ Almond", RectMask, Culler, Mesh),
            Obj("World/Large Scenery/Almond Bridge", sc, sStruct, -6206, 608, "Bridge / Rail bridges @ Almond", Simple, Construction, Mesh),
            Child("World/Large Scenery/Almond Bridge/Deck", -6206, 608, Mesh),
            Obj("World/Large Scenery/Bryson/Bridge 1", sc, sStruct, 3391, 4315, "Bridge / Rail bridges @ Bryson", Culler, Construction, Mesh),
            Obj("World/Large Scenery/Ela/Ela Bridge", SceneFamilies.Bridge, BridgeScene.Structure, 8616, 7275, "Bridge / Rail bridges @ Ela", Culler),
            Obj("World/Large Scenery/Ela/Ela Bridge Scenery", SceneFamilies.BridgeConstruction, ConstructionSceneryScene.Structure, 8617, 7278, "Bridge / Rail bridges @ Ela", Construction),

            // Marker groups and their child track markers.
            Obj("World/Large Scenery/Bryson/Bryson Signs", sc, null, 4400, 5345, "Sign / Yard limits @ Bryson", Simple),
            Obj("World/Large Scenery/Bryson/Bryson Signs/Speed Sign (2)", SceneFamilies.TrackMarker, TrackMarkerScene.Structure, 5323, 5736, "Sign / Speed signs @ Bryson", TextSync, Marker, Relative, Culler),
            Obj("World/Large Scenery/Bryson/Bryson Signs/Yard Limit", SceneFamilies.TrackMarker, TrackMarkerScene.Structure, 4957, 5589, "Sign / Yard limits @ Bryson", Marker, Relative, Culler),
            Obj("World/Large Scenery/Bryson/Bryson Signs/Yard Limit (1)", SceneFamilies.TrackMarker, TrackMarkerScene.Structure, 3904, 4966, "Sign / Yard limits @ Bryson", Marker, Relative, Culler),
            Obj("World/Large Scenery/Ela/Signs", sc, null, 9257, 7558, "Sign / Station signs @ Ela"),
            Obj("World/Large Scenery/Ela/Signs/Station Sign", SceneFamilies.TrackMarker, TrackMarkerScene.Structure, 8889, 7593, "Sign / Station signs @ Ela", Marker, Relative),
            Obj("World/Large Scenery/Sylva/Sylva Signs", sc, null, 24333, -922, "Sign / Yard limits @ Sylva"),
            Obj("World/Large Scenery/Sylva/Sylva Signs/Yard Limit Trackside", SceneFamilies.TrackMarker, TrackMarkerScene.Structure, 24333, -922, "Sign / Yard limits @ Sylva", Marker, Relative, Culler),

            // Protected grade crossing with bell, 3 pads, 2 masts, and detection spans.
            Obj(brysonCrossing, SceneFamilies.CrossingController, CrossingCoverageScene.Structure, 4387, 5379, "Grade crossing @ Bryson", Crossing, KvObj, GlobalKv, GoCuller),
            Obj(brysonCrossing + "/Crossing Bell", SceneFamilies.CrossingBell, ExistingEquipmentScene.BellStructure, 4387, 5379, "Grade crossing @ Bryson", Bell),
            Obj(brysonCrossing + "/Crossing Pad", SceneFamilies.CrossingPad, CrossingPadScene.Structure, 4387, 5376, "Grade crossing @ Bryson", Marker, Relative, Pad),
            Obj(brysonCrossing + "/Crossing Pad 2", SceneFamilies.CrossingPad, CrossingPadScene.Structure, 4385, 5381, "Grade crossing @ Bryson", Marker, Relative, Pad),
            Obj(brysonCrossing + "/Crossing Pad 3", SceneFamilies.CrossingPad, CrossingPadScene.Structure, 4384, 5386, "Grade crossing @ Bryson", Marker, Relative, Pad),
            Obj(brysonCrossing + "/Signal 1/Signal 1", SceneFamilies.CrossingMast, ExistingEquipmentScene.MastStructure, 4378, 5389, "Grade crossing @ Bryson", Mast),
            Obj(brysonCrossing + "/Signal 2/Signal 2", SceneFamilies.CrossingMast, ExistingEquipmentScene.MastStructure, 4393, 5376, "Grade crossing @ Bryson", Mast),
            Obj(brysonCrossing + "/Track 1 East", SceneFamilies.TrackSpan, null, 4387, 5379, "Grade crossing @ Bryson", Span),
            Obj(brysonCrossing + "/Track 1 Island", SceneFamilies.TrackSpan, null, 4387, 5379, "Grade crossing @ Bryson", Span),

            // Unprotected crossings (Alarka Jct, Nantahala, and shared-path Old River Rd).
            Obj(alarkaCrossing + "/Crossing Pad", SceneFamilies.CrossingPad, CrossingPadScene.Structure, 1620, 1211, "Grade crossing @ Alarka Jct", Marker, Relative, Pad),
            Obj(alarkaCrossing + "/Sign-Crossing0 (1)", sc, sStruct, 1617, 1216, "Grade crossing @ Alarka Jct", Culler, Mesh),
            Obj(alarkaCrossing + "/Sign-Crossing0 (2)", sc, sStruct, 1623, 1206, "Grade crossing @ Alarka Jct", Culler, Mesh),
            Obj(alarkaCrossing + "/Whistle Sign E", SceneFamilies.TrackMarker, TrackMarkerScene.Structure, 1618, 1231, "Sign / Whistle signs @ Alarka Jct", Marker, Relative),
            Obj(nantahalaCrossing + "/Crossing Pad", SceneFamilies.CrossingPad, CrossingPadScene.Structure, -15583, -10584, "Grade crossing @ Nantahala", Marker, Relative, Pad),
            Obj(nantahalaCrossing + "/Sign-Crossing0 (1)", sc, sStruct, -15594, -10582, "Grade crossing @ Nantahala", Culler, Mesh),
            Obj(nantahalaCrossing + "/Sign-Crossing0 (2)", sc, sStruct, -15577, -10584, "Grade crossing @ Nantahala", Culler, Mesh),
            Obj(oldRiver + "/Crossing Pad", SceneFamilies.CrossingPad, null, 6676, 5474, "Grade crossing @ Bryson", Marker, Relative, Pad),
            Obj(oldRiver + "/Crossing Pad", SceneFamilies.CrossingPad, null, 6924, 5505, "Grade crossing @ Bryson", Marker, Relative, Pad),
            Obj(oldRiver + "/Crossing Pad", SceneFamilies.CrossingPad, null, 5350, 5747, "Grade crossing @ Bryson", Marker, Relative, Pad),
            Obj(oldRiver + "/Sign-Crossing0 (1)", sc, sStruct, 5370, 5743, "Grade crossing @ Bryson", Culler, Mesh),
            Obj(oldRiver + "/Sign-Crossing0 (1)", sc, sStruct, 6708, 5473, "Grade crossing @ Bryson", Culler, Mesh),
            Obj(oldRiver + "/Sign-Crossing0 (1)", sc, sStruct, 6938, 5505, "Grade crossing @ Bryson", Culler, Mesh),
            Obj(oldRiver + "/Whistle Sign E", SceneFamilies.TrackMarker, null, 6913, 5504, "Sign / Whistle signs @ Bryson", Marker, Relative),
            Obj(oldRiver + "/Whistle Sign E", SceneFamilies.TrackMarker, null, 5680, 5737, "Sign / Whistle signs @ Bryson", Marker, Relative),

            // Mileposts, location signs, markers (including refused), spawn points, map icons, starters.
            Obj("World/Mile Posts/T-45.1 Origin", SceneFamilies.Milepost, MilepostScene.Structure, 25581, 364, "Mileposts @ Sylva", Culler, TextSync, Marker, Relative, Milepost),
            Obj("World/Mile Posts/T-47", SceneFamilies.Milepost, MilepostScene.Structure, 23406, -1036, "Mileposts @ Dillsboro", Culler, TextSync, Marker, Relative, Milepost),
            Obj("World/Large Scenery/Alarka Signs/Speed Sign", SceneFamilies.TrackMarker, TrackMarkerScene.Structure, 1206, 1177, "Sign / Speed signs @ Alarka Jct", TextSync, Marker, Relative, Culler),
            Obj("World/Signs/Loc: Alarka", SceneFamilies.LocationSign, LocationSigns.Structure, 3795, -2732, "Sign / Location signs @ Alarka", Culler, CircleMask, TextSync),
            Obj("World/Signs/Loc: Connelly", SceneFamilies.LocationSign, LocationSigns.Structure, 12505, 2506, "Sign / Location signs @ Connelly Creek", Culler, CircleMask, TextSync),
            Obj("World/Signs/Loc: Barker's", SceneFamilies.LocationSign, LocationSigns.Structure, 18414, 203, "Sign / Location signs @ Barker's Creek", Culler, CircleMask, TextSync),
            Obj("World/Signs/Loc: Sylva Int", SceneFamilies.LocationSign, LocationSigns.Structure, 24636, -940, "Sign / Location signs @ Sylva", Culler, CircleMask, TextSync),
            Obj("World/Signs/Loc: E Whittier", SceneFamilies.LocationSign, LocationSigns.Structure, 12365, 4914, "Sign / Location signs @ Whittier", Culler, CircleMask, TextSync),
            Obj("World/Signs/Loc: Whittier E", SceneFamilies.LocationSign, LocationSigns.Structure, 12365, 4914, "Sign / Location signs @ Whittier", Culler, CircleMask, TextSync),
            Obj("World/Signs/Loc: Whittier W", SceneFamilies.LocationSign, LocationSigns.Structure, 12255, 5873, "Sign / Location signs @ Whittier", Culler, CircleMask, TextSync),
            Unlisted("World/Roads Barkers", 18414, 203),
            Obj("World/Signs/Refused Speed Sign", SceneFamilies.TrackMarker, null, 4450, 5350, "Sign / Speed signs @ Bryson", Marker, Relative),
            Obj("World/POIs/Alarka", SpawnPoints.Family, SpawnPoints.Structure, 4195, -3139, "Spawn point @ Alarka", Spawn),
            Obj("World/POIs/Alarka Jct", SpawnPoints.Family, SpawnPoints.Structure, 1759, 1366, "Spawn point @ Alarka Jct", Spawn),
            Obj("World/POIs/Bryson", SpawnPoints.Family, SpawnPoints.Structure, 4477, 5399, "Spawn point @ Bryson", Spawn),
            Obj("World/POIs/Rhodo", SpawnPoints.Family, SpawnPoints.Structure, -22927, -17922, "Spawn point @ Rhodo", Spawn),
            Obj("World/Map Labels/Station Icons/Alarka Jct Station", SceneFamilies.StationMapIcon, StationMapIconRules.Structure, 1735, 1474, "Station map icon @ Alarka Jct", Rect, Canvas, MapIcon),
            Obj("Setups/Starter Equipment Setup/starter-ewh-btrk1", StarterPlacements.Family, StarterPlacementScene.Structure, 12278, 5770, "Starter placement @ Whittier", Marker),

            // Shared-path directional pairs (Alarka branch, Cochran, Andrews, Sylva, E Sylva).
            Obj("World/Signs/Speed - Alarka Branch", SceneFamilies.TrackMarker, null, 2286, -1678, "Sign / Speed signs @ Alarka", TextSync, Marker, Relative, Culler),
            Obj("World/Signs/Speed - Alarka Branch", SceneFamilies.TrackMarker, null, 1859, 775, "Sign / Speed signs @ Alarka Jct", TextSync, Marker, Relative, Culler),
            Obj("World/Signs/Loc: Cochran", SceneFamilies.LocationSign, null, 2250, -474, "Sign / Location signs @ Cochran", Culler, CircleMask, TextSync),
            Obj("World/Signs/Loc: Cochran", SceneFamilies.LocationSign, null, 1881, -81, "Sign / Location signs @ Cochran", Culler, CircleMask, TextSync),
            Obj("World/Signs/Loc: Andrews", SceneFamilies.LocationSign, null, -30354, -20284, "Sign / Location signs @ Andrews", Culler, CircleMask, TextSync),
            Obj("World/Signs/Loc: Andrews", SceneFamilies.LocationSign, null, -28881, -19781, "Sign / Location signs @ Andrews", Culler, CircleMask, TextSync),
            Obj("World/Signs/Loc: Sylva", SceneFamilies.LocationSign, null, 24756, -931, "Sign / Location signs @ Sylva", Culler, CircleMask, TextSync),
            Obj("World/Signs/Loc: Sylva", SceneFamilies.LocationSign, null, 24344, -924, "Sign / Location signs @ Sylva", Culler, CircleMask, TextSync),
            Obj("World/Signs/Loc: E Sylva", SceneFamilies.LocationSign, null, 25136, -884, "Sign / Location signs @ Sylva", Culler, CircleMask, TextSync),
            Obj("World/Signs/Loc: E Sylva", SceneFamilies.LocationSign, null, 25418, -81, "Sign / Location signs @ Sylva", Culler, CircleMask, TextSync),
        };
    }

    public BaseMapFixture(IEnumerable<BaseMapObject> extra = null) {
        MapData.AddRange(SyntheticPlaces());
        Objects.AddRange(SyntheticObjects());
        if (extra != null) Objects.AddRange(extra);
        var first = new Dictionary<string, Node> { ["World"] = World };
        Node At(string path) {
            if (first.TryGetValue(path, out var found)) return found;
            var slash = path.LastIndexOf('/');
            var made = new Node(path.Substring(slash + 1)); made.Own.Add("UnityEngine.Transform");
            var parent = At(path.Substring(0, slash));
            parent.Kids.Add(made); made.Parent = parent;
            return first[path] = made;
        }
        var taken = new HashSet<string>();
        foreach (var o in Objects.Where(o => o.Path.StartsWith("World/", StringComparison.Ordinal))
            .OrderBy(o => o.Path.Count(c => c == '/')).ThenBy(o => o.Path, StringComparer.Ordinal)) {
            Node node;
            if (taken.Add(o.Path)) node = At(o.Path);
            else {
                var slash = o.Path.LastIndexOf('/'); var parent = At(o.Path.Substring(0, slash));
                node = new Node(o.Name) { Parent = parent }; node.Own.Add("UnityEngine.Transform"); parent.Kids.Add(node);
            }
            node.Own.AddRange(o.Components);
            node.HasFamily = o.Listed && o.Family != null && !SceneObjectRules.InFamilies(o.Family);
            node.Physical = node.HasFamily || o.Components.Any(GivesPresence);
            o.Node = node;
        }
        Places = ScenePlaces.From(MapData.Concat(Objects.Where(o => !o.ChildObject).SelectMany(o => ScenePlaces.SourcesOf(o.Path, o.At))));
        Verdicts = SceneObjectRules.Classify(World);
    }

    public SceneClass ClassOf(BaseMapObject o) {
        var node = o.Node ?? new Node(o.Name).With(o.Components);
        var crossingSpan = false;
        if (o.Family == SceneFamilies.TrackSpan)
            for (var parent = node.Parent; parent != null; parent = parent.Parent) crossingSpan |= parent.Components.Contains(SceneObjectRules.CrossingController);
        return SceneObjectRules.ClassOf(node, o.Path, o.Family, crossingSpan, Places.StripPlaces);
    }
    public string Outcome(BaseMapObject o) => ClassOf(o) + " @ " + (Places.Of(o.Path, o.At)?.Name ?? "no place");

    public List<SceneObservation> Observations(out Dictionary<SceneObservation, BaseMapObject> source) {
        var roots = Verdicts.Where(v => v.Disposition == GroupDisposition.Group || v.Disposition == GroupDisposition.InspectionOnly)
            .GroupBy(v => v.Path).ToDictionary(g => g.Key, g => g.First());
        var controllers = new HashSet<string>(Objects.Where(o => o.Listed && o.Family == SceneFamilies.CrossingController).Select(o => o.Path));
        string Above(string path, Func<string, bool> found) {
            for (var slash = path.LastIndexOf('/'); slash > 0; slash = path.LastIndexOf('/')) { path = path.Substring(0, slash); if (found(path)) return path; }
            return null;
        }
        source = new Dictionary<SceneObservation, BaseMapObject>();
        var rows = new List<SceneObservation>();
        foreach (var o in Objects.Where(o => o.Listed)) {
            SceneObjectVerdict root = null;
            if (o.TopSceneObject) roots.TryGetValue(o.Path, out root);
            var structure = root?.Disposition == GroupDisposition.Group ? SceneObjects.Structure : o.Structure;
            var row = new SceneObservation(new object(), new TargetIdentity("BushnellWhittier-MapManager", o.Path, "UnityEngine.Transform", structure),
                o.Family, true, new[] { o.At[0], 0, o.At[1] }, new double[] { 0, 0, 0, 1 },
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "Placement", new SceneObservationDetails {
                    InspectionOnly = root?.Disposition == GroupDisposition.InspectionOnly ? root.Reason : null,
                    GroupPath = o.ChildObject ? Above(o.Path, roots.ContainsKey) : null, Category = root?.Category, Subcategory = root?.Subcategory,
                    HolderPath = o.Family == SceneFamilies.TrackSpan ? Above(o.Path, controllers.Contains) : null,
                    Bridge = root?.Bridge ?? BridgeKind.None, Crossbuck = root?.Crossbuck == true
                });
            source[row] = o; rows.Add(row);
        }
        return rows;
    }

    public IOutlinerScene Scene(Dictionary<SceneObservation, BaseMapObject> source) => new FixtureScene { Map = this, Source = source };
    sealed class FixtureScene : IOutlinerScene {
        public BaseMapFixture Map; public Dictionary<SceneObservation, BaseMapObject> Source;
        public string WorldKey => "base map";
        public IHierarchyNode Facts(SceneObservation entry) => Source[entry].Node;
        public double[] Bounds(SceneObservation entry) => null;
        public double[] Displacement(SceneObservation entry) => null;
        public IEnumerable<PlaceSource> PlaceSources(IReadOnlyList<SceneObservation> entries, List<string> notes) =>
            Map.MapData.Concat(Map.Objects.Where(o => !o.Listed).SelectMany(o => ScenePlaces.SourcesOf(o.Path, o.At)));
    }
}
