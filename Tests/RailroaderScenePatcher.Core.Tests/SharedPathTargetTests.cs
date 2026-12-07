// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// Objects that share a hierarchy path and component: a target names one of them by a key, the game's marker ID where
// the object has one, else its map position within a small tolerance. A target whose path is unique holds no key.
static class SharedPathTargetTests {
    public static void Run() {
        PositionKeyNamesOneObject();
        PositionKeyMatchesWithinToleranceAndNeverTheNearest();
        MarkerIdKeyNamesOneObject();
        KeyMatchingSeveralObjectsFails();
        UnkeyedTargetsKeepTheirOutcomes();
        KeyIsValidated();
        KeyedObjectMovedByItsModStillResolves();
        SnapMovesOnlyTheInspectedKeyedObject();
        EditingWritesTheKeyOnlyForSharedPaths();
        BaseMapSharedPathsHaveKeysAndNumbers();
        OutlinerNumbersObjectsThatShareAPath();
        Console.WriteLine("PASS: targets of objects that share a hierarchy path");
    }

    // A scene whose adapter fake supplies each object's key as the game gave it: its marker ID, or null, and its map
    // x/z.
    sealed class KeyedScene : Scene {
        public readonly Dictionary<object, TargetKey> Keys = new Dictionary<object, TargetKey>();
        public override bool SupportsTargetKeys => true;
        public override TargetKey KeyOf(object target) => Keys.TryGetValue(target, out var key) ? key : null;
        public Box Add(string path, double x, double z, string markerId = null) {
            var box = new Box { Position = new[] { x - Origin, 5, z }, Rotation = new[] { 0.0, 0, 0, 1 } };
            if (!Objects.TryGetValue(path, out var at)) Objects[path] = at = new List<object>();
            at.Add(box);
            Keys[box] = new TargetKey(markerId, new[] { x, z });
            return box;
        }
    }
    const string Shared = "World/Signs/Speed - Alarka Branch", Unique = "World/Signs/Loc: Wilmot";
    static string N(double v) => v.ToString(CultureInfo.InvariantCulture);
    static string Item(string id, string path, string key = "", double to = 9000) =>
        "\"" + id + "\":{\"target\":{\"scene\":\"s\",\"path\":\"" + path + "\",\"component\":\"c\"" + key + "},\"placement\":{\"mode\":\"fixed\",\"position\":[" + N(to) + ",2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}";
    static string At(double x, double z) => ",\"mapPosition\":[" + N(x) + "," + N(z) + "]";
    static string Marker(string id) => ",\"markerId\":\"" + id + "\"";
    static KeyedScene Signs(out Box first, out Box second) {
        var scene = new KeyedScene();
        first = scene.Add(Shared, 2286.12, -1678.4);
        second = scene.Add(Shared, 1859.5, 775.25);
        return scene;
    }

    // Two signs at one path: the map position of one names that sign alone, and the other keeps its place.
    static void PositionKeyNamesOneObject() {
        var scene = Signs(out var first, out var second);
        var before = second.Position.ToArray();
        var result = new PatchEngine(scene).Apply(Doc(Item("one", Shared, At(1859.5, 775.25))));
        Check(result.Outcomes["one"].Applied && second.Position[0] == 9000 - scene.Origin && first.Position[0] == 2286.12 - scene.Origin,
            "the map position names the second sign alone: " + result.Outcomes["one"].Error);
        Check(!before.SequenceEqual(second.Position) && scene.MutationCalls == 1, "only that sign changed");
    }

    // A map position matches within the tolerance on x and on z; one just outside it matches no object, even with
    // a sign a few metres away, and the modification fails with the missing-target reason.
    static void PositionKeyMatchesWithinToleranceAndNeverTheNearest() {
        var tolerance = TargetIdentity.MapPositionTolerance;
        Check(tolerance > 0 && tolerance <= 0.1, "the tolerance is small: " + tolerance);
        var scene = Signs(out var first, out var second);
        var near = new PatchEngine(scene).Apply(Doc(Item("near", Shared, At(1859.5 + tolerance * 0.9, 775.25 - tolerance * 0.9)))).Outcomes["near"];
        Check(near.Applied && second.Position[0] == 9000 - scene.Origin, "a position within the tolerance matches: " + near.Error);
        scene = Signs(out first, out second);
        var mutations = scene.MutationCalls;
        var off = new PatchEngine(scene).Apply(Doc(Item("off", Shared, At(1859.5 + tolerance * 1.5, 775.25)), Item("far", Shared, At(1862, 779)))).Outcomes;
        Check(!off["off"].Applied && off["off"].Error.StartsWith(TargetResolution.TargetMissing, StringComparison.Ordinal) && off["off"].ResolvedTarget == null, "a position just outside the tolerance matches no object: " + off["off"].Error);
        Check(!off["far"].Applied && off["far"].Error.StartsWith(TargetResolution.TargetMissing, StringComparison.Ordinal), "a position near a sign is never resolved to the nearest sign: " + off["far"].Error);
        Check(scene.MutationCalls == mutations && second.Position[0] == 1859.5 - scene.Origin, "the failed keys change nothing");
    }

    // Two markers at one path, each with its own marker ID: the marker ID names one of them.
    static void MarkerIdKeyNamesOneObject() {
        var scene = new KeyedScene();
        var west = scene.Add(Shared, 2286, -1678, "Mab1");
        var east = scene.Add(Shared, 1859, 775, "Mab2");
        var result = new PatchEngine(scene).Apply(Doc(Item("west", Shared, Marker("Mab1")), Item("none", Shared, Marker("Mzzz"))));
        Check(result.Outcomes["west"].Applied && west.Position[0] == 9000 - scene.Origin && east.Position[0] == 1859 - scene.Origin, "the marker ID names the first marker alone: " + result.Outcomes["west"].Error);
        Check(!result.Outcomes["none"].Applied && result.Outcomes["none"].Error.StartsWith(TargetResolution.TargetMissing, StringComparison.Ordinal), "an unknown marker ID matches no object: " + result.Outcomes["none"].Error);
        // A marker ID never stands in for a position: the position of a marker is no key that its marker ID replaces.
        var byPosition = new PatchEngine(scene).Apply(Doc(Item("east", Shared, At(1859, 775)))).Outcomes["east"];
        Check(byPosition.Applied, "a map position still names a marker exactly: " + byPosition.Error);
    }

    // A key that two objects at the path share fails the modification with the reason, and the others still apply.
    static void KeyMatchingSeveralObjectsFails() {
        var scene = new KeyedScene();
        var a = scene.Add(Shared, 100, 100, "Mdup");
        var b = scene.Add(Shared, 900, 900, "Mdup");
        var c = scene.Add(Unique, 50, 50);
        var result = new PatchEngine(scene).Apply(Doc(Item("dup", Shared, Marker("Mdup")), Item("other", Unique)));
        Check(!result.Outcomes["dup"].Applied && result.Outcomes["dup"].Error.StartsWith(TargetResolution.TargetAmbiguous, StringComparison.Ordinal) && result.Outcomes["dup"].ResolvedTarget == null,
            "a marker ID that two objects hold fails with the ambiguous-target reason: " + result.Outcomes["dup"].Error);
        Check(a.Position[0] == 100 - scene.Origin && b.Position[0] == 900 - scene.Origin && result.Outcomes["other"].Applied && c.Position[0] == 9000 - scene.Origin,
            "the failed modification changes nothing and the other applies");
        var twin = new KeyedScene();
        twin.Add(Shared, 100, 100); twin.Add(Shared, 100.01, 100);
        var close = new PatchEngine(twin).Apply(Doc(Item("close", Shared, At(100, 100)))).Outcomes["close"];
        Check(!close.Applied && close.Error.StartsWith(TargetResolution.TargetAmbiguous, StringComparison.Ordinal), "a map position that two objects match within the tolerance fails: " + close.Error);
    }

    // A scene patch file written before keys existed: a target with a unique path applies as before, and a target
    // without a key at a shared path still fails as ambiguous. The text of the file stays as it was.
    static void UnkeyedTargetsKeepTheirOutcomes() {
        var scene = Signs(out var first, out var second);
        var wilmot = scene.Add(Unique, 16377, 2296);
        var text = Doc(Item("unique", Unique), Item("shared", Shared));
        var result = new PatchEngine(scene).Apply(text);
        Check(result.Outcomes["unique"].Applied && wilmot.Position[0] == 9000 - scene.Origin, "a unique path without a key applies: " + result.Outcomes["unique"].Error);
        Check(!result.Outcomes["shared"].Applied && result.Outcomes["shared"].Error.StartsWith(TargetResolution.TargetAmbiguous, StringComparison.Ordinal), "a shared path without a key stays ambiguous: " + result.Outcomes["shared"].Error);
        var plain = new Scene(); plain.Objects[Unique] = new List<object> { new Box { Position = new[] { 1.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } } };
        Check(new PatchEngine(plain).Apply(text).Outcomes["unique"].Applied, "a scene without keys applies an unkeyed target as before");
        var keyed = new PatchEngine(plain).Apply(Doc(Item("keyed", Unique, At(1, 3)))).Outcomes["keyed"];
        Check(!keyed.Applied && keyed.Error.StartsWith(TargetResolution.TargetMissing, StringComparison.Ordinal), "a scene that supplies no keys matches no keyed target: " + keyed.Error);
    }

    // A key is a non-empty marker ID or two finite numbers, never both, and never beside padMarkerId.
    static void KeyIsValidated() {
        var scene = Signs(out _, out _);
        foreach (var (name, key) in new[] {
            ("empty marker", ",\"markerId\":\"\""), ("number marker", ",\"markerId\":5"), ("one number", ",\"mapPosition\":[1]"), ("three numbers", ",\"mapPosition\":[1,2,3]"),
            ("text", ",\"mapPosition\":[\"1\",2]"), ("both", Marker("Mab1") + At(1, 2)), ("with pad", At(1, 2) + ",\"padMarkerId\":\"Mbkd\"") }) {
            var outcome = new PatchEngine(scene).Apply(Doc(Item("bad", Shared, key))).Outcomes["bad"];
            Check(!outcome.Applied && outcome.Error.Contains("Invalid or unsupported target"), name + " is an invalid target: " + outcome.Error);
        }
        Check(scene.MutationCalls == 0, "invalid keys change nothing");
    }

    // The key is the object's key as the game gave it, so a sign that its modification moved still resolves by the
    // map position it had before, for the next edit and for removal.
    static void KeyedObjectMovedByItsModStillResolves() {
        var scene = Signs(out var first, out var second);
        var store = new Store(); var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), mapEditor, store); mapEditor.Session = session;
        var identity = new TargetIdentity("s", Shared, "c") { MapPosition = new[] { 1859.5, 775.25 } };
        Check(session.Placements.Edit(identity, new Placement(new[] { 5000.0, 2, 3 }, new[] { 0.0, 0, 0, 1 }), null).Applied && second.Position[0] == 5000 - scene.Origin, "a keyed edit moves the sign");
        Check(session.Placements.Edit(identity, new Placement(new[] { 6000.0, 2, 3 }, new[] { 0.0, 0, 0, 1 }), null).Applied && second.Position[0] == 6000 - scene.Origin, "a second edit finds the moved sign by its key");
        var target = (JObject)JObject.Parse(session.ScenePatchFileText)["modifications"].Single().First["target"];
        Check(target.Properties().Select(p => p.Name).SequenceEqual(new[] { "scene", "path", "component", "mapPosition" }) && (double)target["mapPosition"][0] == 1859.5 && (double)target["mapPosition"][1] == 775.25,
            "the scene patch file names the sign by its path and map position: " + target);
        Check(session.Settings.Remove(identity).Applied && second.Position[0] == 1859.5 - scene.Origin && first.Position[0] == 2286.12 - scene.Origin, "Remove modification returns the sign and leaves the other");
    }

    sealed class SnapTracks : ISnapScene {
        public readonly List<SnapGeometry> Items = new List<SnapGeometry>();
        public IEnumerable<string> MapIds => new[] { "map", "layer" };
        public IEnumerable<SnapGeometry> DiscoverSnapTargets(SelectionKind kind) => Items.Where(g => g.Candidate.Identity.Kind == kind);
        public IEnumerable<SelectionCandidate> Discover(SelectionKind kind) => DiscoverSnapTargets(kind).Select(g => g.Candidate);
        public IEnumerable<SelectionCandidate> Find(SelectionIdentity identity) => Discover(identity.Kind);
    }
    // Snap resolves the inspected object by its key like a scene patch file does: of two signs at one path it moves the
    // inspected one and leaves the other. Without a key, its refusal names the shared path instead of a bare "target".
    static void SnapMovesOnlyTheInspectedKeyedObject() {
        var scene = Signs(out var first, out var second);
        var firstId = TargetKeys.For("s", Shared, "c", null, new[] { 2286.12, -1678.4 }, 2);
        var secondId = TargetKeys.For("s", Shared, "c", null, new[] { 1859.5, 775.25 }, 2);
        SceneObservation Observed(Box box, TargetIdentity identity) => new SceneObservation(box, identity, "object", box.Active,
            new[] { box.X + scene.Origin, box.Position[1], box.Position[2] }, box.Rotation, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "fixed placement");
        scene.Observations = () => new[] { Observed(first, firstId), Observed(second, secondId) };
        var engine = new PatchEngine(scene); var editor = new NativeMapEditor(); var session = new PatchEditingSession(engine, editor, new Store()); editor.Session = session;
        var tracks = new SnapTracks();
        var node = new SnapGeometry(new SelectionCandidate(new object(), SelectionIdentity.Graph(SelectionKind.TrackNode, "node-a"), "Node A"), new[] { new[] { 1870.0, 6.0, 780.0 } });
        tracks.Items.Add(node);
        var snap = new SnapController(session, scene, tracks);
        var inventory = new SceneInventory(scene); inventory.Refresh();
        var pending = new PendingSelection(tracks, SelectionKind.TrackNode, "Snap physical position");
        pending.Offer(new[] { node.Candidate }); Check(pending.Confirm(), "the snap target confirms");
        var pin = inventory.Pin(inventory.Entries.Single(entry => ReferenceEquals(entry.Handle, second)));
        var before = first.Position.ToArray();
        var outcome = snap.Apply(snap.Prepare(secondId, pin, pending.Confirmed, node.Candidate));
        Check(outcome.Applied && second.Position[0] == 1870 - scene.Origin && second.Position[2] == 780 && first.Position.SequenceEqual(before),
            "snap moves the inspected sign of two at one path and leaves the other: " + outcome.Error);
        var unkeyed = new TargetIdentity("s", Shared, "c");
        string refusal = null;
        try { snap.Prepare(unkeyed, pin, pending.Confirmed, node.Candidate); } catch (InvalidOperationException e) { refusal = e.Message; }
        Check(refusal == TargetResolution.InspectedShared(unkeyed, 2) && refusal.Contains(Shared), "an unkeyed shared path refuses and names the path: " + refusal);
    }

    // The key that editing writes for an object: none for a unique path, the marker ID where the object has one at a
    // shared path, else its map position, rounded to the centimetre.
    static void EditingWritesTheKeyOnlyForSharedPaths() {
        var unique = TargetKeys.For("s", Unique, "c", null, new[] { 16377.0, 2296.0 }, 1);
        Check(unique.MarkerId == null && unique.MapPosition == null, "a unique path holds no key");
        var marker = TargetKeys.For("s", Shared, "c", "Mab1", new[] { 2286.0, -1678.0 }, 2);
        Check(marker.MarkerId == "Mab1" && marker.MapPosition == null, "a shared path holds the marker ID where the game has one");
        var board = TargetKeys.For("s", "World/Signs/Loc: Andrews", "c", null, new[] { -30354.4567, -20284.0049 }, 2);
        Check(board.MarkerId == null && board.MapPosition.SequenceEqual(new[] { -30354.46, -20284.0 }), "a shared path without a marker ID holds the map position: " + String.Join(",", board.MapPosition));
    }

    // Shared-path objects across all four keyed families: verify key kind and deterministic directional numbering.
    static void BaseMapSharedPathsHaveKeysAndNumbers() {
        var map = new BaseMapFixture();
        var listed = map.Objects.Where(o => o.Listed).ToArray();
        var shared = listed.GroupBy(o => o.Path + "\n" + o.Family).Where(g => g.Count() > 1).ToArray();
        var kinds = shared.SelectMany(g => g).GroupBy(o => o.Family).ToDictionary(g => g.Key, g => g.Count());
        foreach (var family in new[] { "Location sign", "Generic track marker", "Crossing pad marker", SceneObjectRules.Family })
            Check(kinds.ContainsKey(family) && kinds[family] >= 2, "Synthetic fixture covers shared-path family: " + family);
        // The key: a marker ID for an object with a track marker, a pad marker ID for a crossbuck, else the map position.
        foreach (var o in shared.SelectMany(g => g)) {
            var key = TargetKeys.KindOf(o.Components, o.Family == SceneObjectRules.Family);
            var expected = o.Family == "Location sign" ? TargetKeyKind.MapPosition : o.Family == SceneObjectRules.Family ? TargetKeyKind.PadMarkerId : TargetKeyKind.MarkerId;
            Check(key == expected, o.Path + " is keyed by " + expected + ", not " + key);
        }
        var actual = new List<string>();
        foreach (var g in shared.OrderBy(g => g.Key, StringComparer.Ordinal)) {
            var objects = g.ToArray();
            var numbers = SharedPathSequence.Numbers(objects.Select(o => o.At).ToArray(), map.Places);
            Check(numbers.OrderBy(n => n).SequenceEqual(Enumerable.Range(1, objects.Length)), g.Key + " gets contiguous 1..N sequence numbers");
            for (var i = 0; i < objects.Length; i++) actual.Add(objects[i].Path + " @ " + N(objects[i].At[0]) + "," + N(objects[i].At[1]) + " = " + numbers[i]);
        }
        string Number(string path, double x) => actual.Single(a => a.StartsWith(path + " @ " + N(x) + ",", StringComparison.Ordinal)).Split('=').Last().Trim();
        Check(Number(Shared, 2286) == "1" && Number(Shared, 1859) == "2", "the Alarka branch numbers run from the Alarka end to Alarka Jct");
        Check(Number("World/Signs/Loc: Cochran", 2250) == "1" && Number("World/Signs/Loc: Cochran", 1881) == "2", "Cochran's boards run towards Alarka Jct");
        Check(Number("World/Signs/Loc: Andrews", -30354) == "1" && Number("World/Signs/Loc: Andrews", -28881) == "2", "the main line runs west to east from Andrews");
        Check(Number("World/Signs/Loc: Sylva", 24344) == "1" && Number("World/Signs/Loc: E Sylva", 25418) == "2", "the main line runs towards Sylva in the east, past its end too");
        Check(Number("World/Roads Bryson/Old River Rd/Crossing Unprotected/Crossing Pad", 5350) == "1"
            && Number("World/Roads Bryson/Old River Rd/Crossing Unprotected/Crossing Pad", 6676) == "2"
            && Number("World/Roads Bryson/Old River Rd/Crossing Unprotected/Crossing Pad", 6924) == "3", "Old River Rd pads number west to east");
        Check(Number("World/Roads Bryson/Old River Rd/Crossing Unprotected/Sign-Crossing0 (1)", 5370) == "1"
            && Number("World/Roads Bryson/Old River Rd/Crossing Unprotected/Sign-Crossing0 (1)", 6708) == "2"
            && Number("World/Roads Bryson/Old River Rd/Crossing Unprotected/Sign-Crossing0 (1)", 6938) == "3", "Old River Rd crossbucks number west to east");
    }
    // The outliner shows the game's name with the sequence number for each object that shares its path and component;
    // the numbers follow where the game placed the objects, also after one of them moved, and the object keeps its path.
    sealed class Places : IOutlinerScene {
        public string WorldKey => "shared paths";
        public IHierarchyNode Facts(SceneObservation entry) => null;
        public double[] Bounds(SceneObservation entry) => null;
        public double[] Displacement(SceneObservation entry) => null;
        public ISceneEvidence Evidence => null;
        public IEnumerable<PlaceSource> PlaceSources(IReadOnlyList<SceneObservation> entries, List<string> notes) => new[] {
            new PlaceSource(PlaceSourceKind.MapDataArea, "Alarka", new[] { 4144.0, -3108 }), new PlaceSource(PlaceSourceKind.MapDataArea, "Cochran", new[] { 2084.0, -288 }),
            new PlaceSource(PlaceSourceKind.MapDataArea, "Alarka Jct", new[] { 1604.0, 1659 }), new PlaceSource(PlaceSourceKind.MapDataArea, "McClain", new[] { -6660.0, -176 }),
            new PlaceSource(PlaceSourceKind.MapDataArea, "Hemingway", new[] { 2833.0, 3075 }), new PlaceSource(PlaceSourceKind.MapDataArea, "Wilmot", new[] { 16507.0, 2281 }) };
    }
    static SceneObservation Marker(string path, double x, double z, double[] game = null, string markerId = null) =>
        new SceneObservation(new object(), new TargetIdentity("s", path, TargetKeys.MarkerComponent, TrackMarkerScene.Structure) { MarkerId = markerId }, "Generic track marker", true, new[] { x, 600, z }, new double[] { 0, 0, 0, 1 },
            new string[0], new string[0], new string[0], "Placement", new SceneObservationDetails { GamePosition = game ?? new[] { x, z } });
    static void OutlinerNumbersObjectsThatShareAPath() {
        var listing = new FakeInspectionScene();
        // The Alarka end sign moved by this mod far north: its number stays where the game placed it.
        var alarkaEnd = Marker(Shared, 1800, 9000, new[] { 2286.0, -1678 }, "Mab1");
        var junction = Marker(Shared, 1859, 775, markerId: "Mab2");
        var wilmot = new SceneObservation(new object(), new TargetIdentity("s", Unique, "Helpers.Culling.RendererCuller"), "Location sign", true, new[] { 16377.0, 600, 2296 }, new double[] { 0, 0, 0, 1 },
            new string[0], new string[0], new string[0], "Placement");
        listing.Objects.AddRange(new[] { junction, alarkaEnd, wilmot });
        var inventory = new SceneInventory(listing); inventory.Refresh();
        OutlinerGrouping.InvalidatePlaces();
        OutlinerGrouping.Scene = new Places();
        OutlinerGrouping.LogPending = false;
        try {
            OutlinerGrouping.ByPlace = false;
            var rows = OutlinerGrouping.Rows(inventory, "", OutlinerFilter.All, null, null);
            var tree = OutlinerGrouping.Build(rows, inventory.Entries, "", false, null);
            var labels = new Dictionary<SceneObservation, string>();
            void Collect(IEnumerable<OutlineNode> nodes) { foreach (var n in nodes) { if (n.Row != null) labels[n.Row] = n.Label; Collect(n.Children); } }
            Collect(tree.Tops);
            Check(labels[alarkaEnd] == "Speed - Alarka Branch (1)" && labels[junction] == "Speed - Alarka Branch (2)", "the Alarka branch signs are numbered from the Alarka end: " + labels[alarkaEnd] + " / " + labels[junction]);
            Check(labels[wilmot] == "Loc: Wilmot", "an object with a path of its own keeps the game's name: " + labels[wilmot]);
            Check(InventoryPresentationState.Name(alarkaEnd) == "Speed - Alarka Branch (1)", "the window names the object with its number too");
            Check(alarkaEnd.Identity.Path == Shared && alarkaEnd.DisplayName == "Speed - Alarka Branch", "the object keeps the game's name and path");
            // Search finds an object by the numbered name the outliner shows, as the modder reads and types it.
            foreach (var (search, expected) in new[] {
                ("Speed - Alarka Branch (1)", new[] { alarkaEnd }),
                ("speed - alarka branch (2)", new[] { junction }),
                ("Branch (2)", new[] { junction }),
                ("Speed - Alarka", new[] { alarkaEnd, junction }),
                ("Loc: Wilmot (1)", new SceneObservation[0]) }) {
                var found = OutlinerGrouping.Rows(inventory, search, OutlinerFilter.All, null, null);
                Check(found.Count == expected.Length && expected.All(found.Contains), "search '" + search + "' finds " + expected.Length + " objects, not " + found.Count);
            }
        } finally { OutlinerGrouping.Scene = null; OutlinerGrouping.InvalidatePlaces(); }
    }
}
