// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class SceneClassificationTests {
    public static void Run() {
        TopObjectsAreTheInventorys(new BaseMapFixture());
        Console.WriteLine("PASS: scene classification");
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
    }

    static BaseMapObject Fiction(string path, string family, double x, double z, string expected, params string[] components) =>
        new BaseMapObject { Listed = true, Path = path, Family = family, Structure = family == SceneObjectRules.Family ? "scene-object-v1" : null, Components = components, At = new[] { x, z }, Expected = expected };
    static BaseMapObject Below(string path, params string[] components) =>
        new BaseMapObject { Listed = true, Path = path, Family = SceneObjectRules.ChildFamily, Structure = BaseMapObject.Part, Components = components, At = new[] { 0.0, 0 }, Expected = "" };
    const string Baked = SceneObjectRules.Family, Culler = "Helpers.Culling.RendererCuller", Mesh = "UnityEngine.MeshRenderer", Marker = "Track.TrackMarker", Relative = "Track.TrackRelativePosition";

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
