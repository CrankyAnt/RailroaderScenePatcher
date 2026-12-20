// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class SceneClassificationTests
{
    public static void Run()
    {
        TopObjectsAreTheInventorys(new BaseMapFixture());
        CategoryAndKindComeFromTheUnpatchedState();
        Console.WriteLine("PASS: scene classification");
    }

    static void CategoryAndKindComeFromTheUnpatchedState()
    {
        const string Clock = "RollingStock.ClockController",
            Light = "UnityEngine.Light",
            Mesh = "UnityEngine.MeshRenderer",
            Culler = "Helpers.Culling.RendererCuller";
        Node Panel() => new Node("Panel").With("UnityEngine.MeshRenderer", "UnityEngine.MeshFilter").Solid();
        Node End() => new Node("End", Panel(), Panel(), Panel(), Panel(), Panel(), Panel());
        Node Roof() => new Node("Roof").With(Mesh).Solid();
        var depot = new Node("Hewitt Depot", Roof(), new Node("Clock").With(Clock));
        var renamed = new Node("Platform shelter", Roof()).CopyOf(depot);
        var copyOfCopy = new Node("Waiting room", Roof()).CopyOf(
            new Node("Hewitt Depot (2)", Roof()).CopyOf(new Node("Hewitt Depot", Roof(), new Node("Clock").With(Clock)))
        );
        var bridge = new Node("Almond Bridge").With(SceneObjectRules.ConstructionController, Culler).Solid();
        var stripped = new Node("Almond Bridge").With(Culler).Solid().CopyOf(bridge);
        var unsourced = new Node("Almond Bridge").With(Culler).Solid();
        var lamp = new Node("Lamp").With(Light, Mesh).Solid();
        var lot = new Node(
            "Bryson Lot",
            lamp,
            new Node("Crate").With(Mesh).Solid().CopyOf(new Node("Crate").With(Mesh).Solid())
        );
        var deckSource = new Node("Plate Girder Bridge", Panel(), Panel(), End(), End())
            .With(SceneObjectRules.ConstructionController, Culler)
            .Solid();
        var deck = new Node("Plate Girder Bridge (2)", Panel(), End()).With(Culler).Solid().CopyOf(deckSource);
        var rows = new (
            string Case,
            Node World,
            Node Node,
            SceneCategory Category,
            SceneKind? Kind,
            BridgeKind Bridge
        )[]
        {
            (
                "A copy under another name",
                new Node("World", Node.Scenery(new Node("Hewitt", depot, renamed))),
                renamed,
                SceneCategory.Stations,
                SceneKind.Depots,
                BridgeKind.None
            ),
            (
                "A copy of a copy",
                new Node("World", Node.Scenery(new Node("Hewitt", copyOfCopy))),
                copyOfCopy,
                SceneCategory.Stations,
                SceneKind.Depots,
                BridgeKind.None
            ),
            (
                "A copy without the construction controller of its source",
                new Node("World", new Node("Bridges", bridge, stripped)),
                stripped,
                SceneCategory.Bridge,
                SceneKind.RailBridges,
                BridgeKind.Rail
            ),
            (
                "A group that holds only lights",
                new Node("World", Node.Scenery(new Node("Bryson", lot))),
                lot,
                SceneCategory.Lights,
                SceneKind.LampPosts,
                BridgeKind.None
            ),
            (
                "A copy of a rail bridge deck without the construction controller",
                new Node("World", new Node("Bridges", deck)),
                deck,
                SceneCategory.Bridge,
                SceneKind.RailBridges,
                BridgeKind.Rail
            ),
        };
        foreach (var (edit, world, node, category, kind, bridgeKind) in rows)
        {
            var found = SceneObjectRules.ClassOf(node);
            Check(
                found.Category == category && found.Kind == kind,
                edit + ": expected " + category + " / " + kind + ", got " + found
            );
            var verdict = SceneObjectRules
                .Classify(world.With(SceneObjectRules.WorldTransformer))
                .LastOrDefault(v => ReferenceEquals(v.Node, node));
            Check(
                verdict?.Category == category && verdict.Kind == kind && verdict.Bridge == bridgeKind,
                edit
                    + ": expected the verdict "
                    + category
                    + " / "
                    + kind
                    + ", got "
                    + verdict?.Category
                    + " / "
                    + verdict?.Kind
            );
        }
        var withoutSource = SceneObjectRules.ClassOf(unsourced);
        Check(
            withoutSource.Category != SceneCategory.Bridge,
            "A native bridge without a construction controller and without a source is not a rail bridge"
        );
    }

    static void TopObjectsAreTheInventorys(BaseMapFixture map)
    {
        var expected = map
            .Objects.Where(o => o.TopSceneObject)
            .Select(o => o.Path)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();
        var found = map
            .Verdicts.Where(v =>
                v.Disposition == GroupDisposition.Group || v.Disposition == GroupDisposition.InspectionOnly
            )
            .Select(v => v.Path)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();
        var missing = expected.Except(found).ToArray();
        var added = found.Except(expected).ToArray();
        Check(
            missing.Length == 0 && added.Length == 0 && expected.Length == found.Length,
            "Top objects mismatch ("
                + expected.Length
                + " vs "
                + found.Length
                + "); missing: "
                + String.Join(", ", missing)
                + "; added: "
                + String.Join(", ", added)
        );
        var roots = new HashSet<string>(found);
        foreach (var part in map.Objects.Where(o => o.ChildObject))
        {
            var above = part.Path;
            var held = false;
            while (!held && above.LastIndexOf('/') > 0)
            {
                above = above.Substring(0, above.LastIndexOf('/'));
                held = roots.Contains(above);
            }
            Check(held && !roots.Contains(part.Path), part.Path + " must sit below a top scene object");
        }
        var containers = map
            .Verdicts.Where(v => v.Disposition == GroupDisposition.GroupHolder)
            .Select(v => v.Path)
            .ToArray();
        Check(
            containers.SequenceEqual(new[] { "World/Large Scenery/Bryson/Bryson Yard" }),
            "Only Bryson Yard is GroupHolder: " + String.Join(", ", containers)
        );
    }
}
