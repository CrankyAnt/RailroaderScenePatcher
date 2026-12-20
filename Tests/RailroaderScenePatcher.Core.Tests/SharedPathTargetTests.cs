// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class SharedPathTargetTests
{
    public static void Run()
    {
        PositionKeyNamesOneObject();
        PositionKeyMatchesWithinToleranceAndNeverTheNearest();
        MarkerIdKeyNamesOneObject();
        KeyMatchingSeveralObjectsFails();
        UnkeyedTargetsKeepTheirOutcomes();
        KeyIsValidated();
        KeyedObjectMovedByItsModStillResolves();
        SnapMovesOnlyTheInspectedKeyedObject();
        EditingWritesTheKeyOnlyForSharedPaths();
        BaseMapSharedPathsHaveKeys();
        Console.WriteLine("PASS: targets of objects that share a hierarchy path");
    }

    sealed class KeyedScene : Scene
    {
        public readonly Dictionary<object, TargetKey> Keys = new Dictionary<object, TargetKey>();
        public override bool SupportsTargetKeys => true;

        public override TargetKey? KeyOf(object target) => Keys.TryGetValue(target, out var key) ? key : null;

        public Box Add(string path, double x, double z, string? markerId = null)
        {
            var box = new Box { Position = new[] { x - Origin, 5, z }, Rotation = new[] { 0.0, 0, 0, 1 } };
            if (!Objects.TryGetValue(path, out var at))
                Objects[path] = at = new List<object>();
            at.Add(box);
            Keys[box] = new TargetKey(markerId, new[] { x, z });
            return box;
        }
    }

    const string Shared = "World/Signs/Speed - Alarka Branch",
        Unique = "World/Signs/Loc: Wilmot";
    static readonly string[] KeyedTargetProperties = { "scene", "path", "component", "mapPosition" };
    static readonly double[] SecondSignMapPosition = { 1859.5, 775.25 };
    static readonly double[] SnapNodePosition = { 1870.0, 6.0, 780.0 };
    static readonly double[] WilmotMapPosition = { 16377.0, 2296.0 };

    static string N(double v) => v.ToString(CultureInfo.InvariantCulture);

    static string Item(string id, string path, string key = "", double to = 9000) =>
        "\""
        + id
        + "\":{\"target\":{\"scene\":\"s\",\"path\":\""
        + path
        + "\",\"component\":\"c\""
        + key
        + "},\"placement\":{\"mode\":\"fixed\",\"position\":["
        + N(to)
        + ",2,3],\"rotation\":[0,0,0,1]},\"dependsOn\":[]}";

    static string At(double x, double z) => ",\"mapPosition\":[" + N(x) + "," + N(z) + "]";

    static string Marker(string id) => ",\"markerId\":\"" + id + "\"";

    static KeyedScene Signs(out Box first, out Box second)
    {
        var scene = new KeyedScene();
        first = scene.Add(Shared, 2286.12, -1678.4);
        second = scene.Add(Shared, 1859.5, 775.25);
        return scene;
    }

    static void PositionKeyNamesOneObject()
    {
        var scene = Signs(out var first, out var second);
        var before = second.Position.ToArray();
        var result = new PatchEngine(scene).Apply(Doc(Item("one", Shared, At(1859.5, 775.25))));
        Check(
            result.Outcomes["one"].Applied
                && second.Position[0] == 9000 - scene.Origin
                && first.Position[0] == 2286.12 - scene.Origin,
            "the map position names the second sign alone: " + result.Outcomes["one"].Error
        );
        Check(!before.SequenceEqual(second.Position) && scene.MutationCalls == 1, "only that sign changed");
    }

    static void PositionKeyMatchesWithinToleranceAndNeverTheNearest()
    {
        var tolerance = TargetIdentity.MapPositionTolerance;
        Check(tolerance > 0 && tolerance <= 0.1, "the tolerance is small: " + tolerance);
        var scene = Signs(out var first, out var second);
        var near = new PatchEngine(scene)
            .Apply(Doc(Item("near", Shared, At(1859.5 + tolerance * 0.9, 775.25 - tolerance * 0.9))))
            .Outcomes["near"];
        Check(
            near.Applied && second.Position[0] == 9000 - scene.Origin,
            "a position within the tolerance matches: " + near.Error
        );
        scene = Signs(out first, out second);
        var mutations = scene.MutationCalls;
        var off = new PatchEngine(scene)
            .Apply(Doc(Item("off", Shared, At(1859.5 + tolerance * 1.5, 775.25)), Item("far", Shared, At(1862, 779))))
            .Outcomes;
        Check(
            !off["off"].Applied
                && NotNull(off["off"].Error).StartsWith(PatchEngine.TargetMissing, StringComparison.Ordinal)
                && off["off"].ResolvedTarget == null,
            "a position just outside the tolerance matches no object: " + off["off"].Error
        );
        Check(
            !off["far"].Applied
                && NotNull(off["far"].Error).StartsWith(PatchEngine.TargetMissing, StringComparison.Ordinal),
            "a position near a sign is never resolved to the nearest sign: " + off["far"].Error
        );
        Check(
            scene.MutationCalls == mutations && second.Position[0] == 1859.5 - scene.Origin,
            "the failed keys change nothing"
        );
    }

    static void MarkerIdKeyNamesOneObject()
    {
        var scene = new KeyedScene();
        var west = scene.Add(Shared, 2286, -1678, "Mab1");
        var east = scene.Add(Shared, 1859, 775, "Mab2");
        var result = new PatchEngine(scene).Apply(
            Doc(Item("west", Shared, Marker("Mab1")), Item("none", Shared, Marker("Mzzz")))
        );
        Check(
            result.Outcomes["west"].Applied
                && west.Position[0] == 9000 - scene.Origin
                && east.Position[0] == 1859 - scene.Origin,
            "the marker ID names the first marker alone: " + result.Outcomes["west"].Error
        );
        Check(
            !result.Outcomes["none"].Applied
                && NotNull(result.Outcomes["none"].Error)
                    .StartsWith(PatchEngine.TargetMissing, StringComparison.Ordinal),
            "an unknown marker ID matches no object: " + result.Outcomes["none"].Error
        );
        var byPosition = new PatchEngine(scene).Apply(Doc(Item("east", Shared, At(1859, 775)))).Outcomes["east"];
        Check(byPosition.Applied, "a map position still names a marker exactly: " + byPosition.Error);
    }

    static void KeyMatchingSeveralObjectsFails()
    {
        var scene = new KeyedScene();
        var a = scene.Add(Shared, 100, 100, "Mdup");
        var b = scene.Add(Shared, 900, 900, "Mdup");
        var c = scene.Add(Unique, 50, 50);
        var result = new PatchEngine(scene).Apply(Doc(Item("dup", Shared, Marker("Mdup")), Item("other", Unique)));
        Check(
            !result.Outcomes["dup"].Applied
                && NotNull(result.Outcomes["dup"].Error)
                    .StartsWith(PatchEngine.TargetAmbiguous, StringComparison.Ordinal)
                && result.Outcomes["dup"].ResolvedTarget == null,
            "a marker ID that two objects hold fails with the ambiguous-target reason: " + result.Outcomes["dup"].Error
        );
        Check(
            a.Position[0] == 100 - scene.Origin
                && b.Position[0] == 900 - scene.Origin
                && result.Outcomes["other"].Applied
                && c.Position[0] == 9000 - scene.Origin,
            "the failed modification changes nothing and the other applies"
        );
        var twin = new KeyedScene();
        twin.Add(Shared, 100, 100);
        twin.Add(Shared, 100.01, 100);
        var close = new PatchEngine(twin).Apply(Doc(Item("close", Shared, At(100, 100)))).Outcomes["close"];
        Check(
            !close.Applied && NotNull(close.Error).StartsWith(PatchEngine.TargetAmbiguous, StringComparison.Ordinal),
            "a map position that two objects match within the tolerance fails: " + close.Error
        );
    }

    static void UnkeyedTargetsKeepTheirOutcomes()
    {
        var scene = Signs(out var first, out var second);
        var wilmot = scene.Add(Unique, 16377, 2296);
        var text = Doc(Item("unique", Unique), Item("shared", Shared));
        var result = new PatchEngine(scene).Apply(text);
        Check(
            result.Outcomes["unique"].Applied && wilmot.Position[0] == 9000 - scene.Origin,
            "a unique path without a key applies: " + result.Outcomes["unique"].Error
        );
        Check(
            !result.Outcomes["shared"].Applied
                && NotNull(result.Outcomes["shared"].Error)
                    .StartsWith(PatchEngine.TargetAmbiguous, StringComparison.Ordinal),
            "a shared path without a key stays ambiguous: " + result.Outcomes["shared"].Error
        );
        var plain = new Scene();
        plain.Objects[Unique] = new List<object>
        {
            new Box { Position = new[] { 1.0, 2, 3 }, Rotation = new[] { 0.0, 0, 0, 1 } },
        };
        Check(
            new PatchEngine(plain).Apply(text).Outcomes["unique"].Applied,
            "a scene without keys applies an unkeyed target as before"
        );
        var keyed = new PatchEngine(plain).Apply(Doc(Item("keyed", Unique, At(1, 3)))).Outcomes["keyed"];
        Check(
            !keyed.Applied && NotNull(keyed.Error).StartsWith(PatchEngine.TargetMissing, StringComparison.Ordinal),
            "a scene that supplies no keys matches no keyed target: " + keyed.Error
        );
    }

    static void KeyIsValidated()
    {
        var scene = Signs(out _, out _);
        foreach (
            var (name, key) in new[]
            {
                ("empty marker", ",\"markerId\":\"\""),
                ("number marker", ",\"markerId\":5"),
                ("one number", ",\"mapPosition\":[1]"),
                ("three numbers", ",\"mapPosition\":[1,2,3]"),
                ("text", ",\"mapPosition\":[\"1\",2]"),
                ("both", Marker("Mab1") + At(1, 2)),
                ("with pad", At(1, 2) + ",\"padMarkerId\":\"Mbkd\""),
            }
        )
        {
            var outcome = new PatchEngine(scene).Apply(Doc(Item("bad", Shared, key))).Outcomes["bad"];
            Check(
                !outcome.Applied && outcome.Failure == FailureKind.Refused,
                name + " is an invalid target: " + outcome.Error
            );
        }
        Check(scene.MutationCalls == 0, "invalid keys change nothing");
    }

    static void KeyedObjectMovedByItsModStillResolves()
    {
        var scene = Signs(out var first, out var second);
        var store = new Store();
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), mapEditor, store);
        mapEditor.Session = session;
        var identity = new TargetIdentity("s", Shared, "c") { MapPosition = new[] { 1859.5, 775.25 } };
        Check(
            session.Edit(identity, new Placement(new[] { 5000.0, 2, 3 }, new[] { 0.0, 0, 0, 1 }), null).Applied
                && second.Position[0] == 5000 - scene.Origin,
            "a keyed edit moves the sign"
        );
        Check(
            session.Edit(identity, new Placement(new[] { 6000.0, 2, 3 }, new[] { 0.0, 0, 0, 1 }), null).Applied
                && second.Position[0] == 6000 - scene.Origin,
            "a second edit finds the moved sign by its key"
        );
        var target = NotNull(
            (JObject?)
                NotNull(NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]).Single().First)[
                    "target"
                ]
        );
        Check(
            target.Properties().Select(p => p.Name).SequenceEqual(KeyedTargetProperties)
                && (double)NotNull(NotNull(target["mapPosition"])[0]) == 1859.5
                && (double)NotNull(NotNull(target["mapPosition"])[1]) == 775.25,
            "the scene patch file names the sign by its path and map position: " + target
        );
        Check(
            session.Remove(identity).Applied
                && second.Position[0] == 1859.5 - scene.Origin
                && first.Position[0] == 2286.12 - scene.Origin,
            "Remove modification returns the sign and leaves the other"
        );
    }

    sealed class SnapTracks : ISnapScene
    {
        public readonly List<SnapGeometry> Items = new List<SnapGeometry>();
        public IEnumerable<string> MapIds => new[] { "map", "layer" };

        public IEnumerable<SnapGeometry> DiscoverSnapTargets(SelectionKind kind) =>
            Items.Where(g => g.Candidate.Identity.Kind == kind);

        public IEnumerable<SelectionCandidate> Discover(SelectionKind kind) =>
            DiscoverSnapTargets(kind).Select(g => g.Candidate);

        public IEnumerable<SelectionCandidate> Find(SelectionIdentity identity) => Discover(identity.Kind);
    }

    static void SnapMovesOnlyTheInspectedKeyedObject()
    {
        var scene = Signs(out var first, out var second);
        var firstId = TargetKeys.For("s", Shared, "c", null, new[] { 2286.12, -1678.4 }, 2);
        var secondId = TargetKeys.For("s", Shared, "c", null, SecondSignMapPosition, 2);
        SceneObservation Observed(Box box, TargetIdentity identity) =>
            new SceneObservation(
                box,
                identity,
                FamilyId.SceneObject,
                box.Active,
                new[] { box.X + scene.Origin, box.Position[1], box.Position[2] },
                box.Rotation,
                Array.Empty<ObservedBinding>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                "fixed placement"
            );
        scene.Observations = () => new[] { Observed(first, firstId), Observed(second, secondId) };
        var engine = new PatchEngine(scene);
        var editor = new NativeMapEditor();
        var session = new PatchEditingSession(engine, editor, new Store());
        editor.Session = session;
        var tracks = new SnapTracks();
        var node = new SnapGeometry(
            new SelectionCandidate(new object(), SelectionIdentity.Graph(SelectionKind.TrackNode, "node-a"), "Node A"),
            new[] { SnapNodePosition }
        );
        tracks.Items.Add(node);
        var snap = new SnapController(session, scene, tracks);
        var inventory = new SceneInventory(scene);
        inventory.Refresh();
        var pending = new PendingSelection(tracks, SelectionKind.TrackNode, "Snap physical position");
        pending.Offer(new[] { node.Candidate });
        Check(pending.Confirm(), "the snap target confirms");
        var pin = inventory.Pin(inventory.Entries.Single(entry => ReferenceEquals(entry.Handle, second)));
        var before = first.Position.ToArray();
        var outcome = snap.Apply(snap.Prepare(secondId, pin, pending.Confirmed, node.Candidate));
        Check(
            outcome.Applied
                && second.Position[0] == 1870 - scene.Origin
                && second.Position[2] == 780
                && first.Position.SequenceEqual(before),
            "snap moves the inspected sign of two at one path and leaves the other: " + outcome.Error
        );
        var unkeyed = new TargetIdentity("s", Shared, "c");
        string? refusal = null;
        try
        {
            snap.Prepare(unkeyed, pin, pending.Confirmed, node.Candidate);
        }
        catch (InvalidOperationException e)
        {
            refusal = e.Message;
        }
        Check(
            refusal == PatchEngine.InspectedShared(unkeyed, 2) && refusal.Contains(Shared),
            "an unkeyed shared path refuses and names the path: " + refusal
        );
    }

    static void EditingWritesTheKeyOnlyForSharedPaths()
    {
        var unique = TargetKeys.For("s", Unique, "c", null, WilmotMapPosition, 1);
        Check(unique.MarkerId == null && unique.MapPosition == null, "a unique path holds no key");
        var marker = TargetKeys.For("s", Shared, "c", "Mab1", new[] { 2286.0, -1678.0 }, 2);
        Check(
            marker.MarkerId == "Mab1" && marker.MapPosition == null,
            "a shared path holds the marker ID where the game has one"
        );
        var board = TargetKeys.For("s", "World/Signs/Loc: Andrews", "c", null, new[] { -30354.4567, -20284.0049 }, 2);
        Check(
            board.MarkerId == null && board.MapPosition.SequenceEqual(new[] { -30354.46, -20284.0 }),
            "a shared path without a marker ID holds the map position: " + String.Join(",", NotNull(board.MapPosition))
        );
    }

    static void BaseMapSharedPathsHaveKeys()
    {
        var map = new BaseMapFixture();
        var listed = map.Objects.Where(o => o.Listed).ToArray();
        var shared = listed.GroupBy(o => o.Path + "\n" + o.FamilyId).Where(g => g.Count() > 1).ToArray();
        var kinds = shared.SelectMany(g => g).GroupBy(o => o.FamilyId).ToDictionary(g => g.Key, g => g.Count());
        foreach (
            var family in new[]
            {
                FamilyId.LocationSign,
                FamilyId.TrackMarker,
                FamilyId.CrossingPad,
                FamilyId.SceneObject,
            }
        )
            Check(
                kinds.ContainsKey(family) && kinds[family] >= 2,
                "Synthetic fixture covers shared-path family: " + family
            );
        foreach (var o in shared.SelectMany(g => g))
        {
            var key = TargetKeys.KindOf(o.Components, o.FamilyId == FamilyId.SceneObject);
            var expected =
                o.FamilyId == FamilyId.LocationSign ? TargetKeyKind.MapPosition
                : o.FamilyId == FamilyId.SceneObject ? TargetKeyKind.PadMarkerId
                : TargetKeyKind.MarkerId;
            Check(key == expected, o.Path + " is keyed by " + expected + ", not " + key);
        }
    }
}
