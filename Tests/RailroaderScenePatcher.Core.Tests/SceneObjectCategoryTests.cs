// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Scene;

static class SceneObjectCategoryTests
{
    static readonly string[] YardLampSuffixes =
    {
        "",
        " (1)",
        " (2)",
        " (3)",
        " (4)",
        " (6)",
        " (7)",
        " (8)",
        " (9)",
        " (10)",
        " (11)",
        " (12)",
        " (13)",
    };

    public static void Run()
    {
        GroupHolderHasNoGroupEntry();
        VerdictsKeepObjectsOut();
        BridgesOutsideTheTable();
        BridgePlacementFollowsTheEvidence();
        Console.WriteLine("PASS: scene objects categories");
    }

    static SceneObjectVerdict? At(IEnumerable<SceneObjectVerdict> verdicts, string path) =>
        verdicts.SingleOrDefault(v => v.Path == path);

    static void GroupHolderHasNoGroupEntry()
    {
        var posts = YardLampSuffixes.Select(n => "Tall Post Shade" + n).ToArray();
        var yard = new Node(
            "Bryson Yard",
            posts
                .Select(name =>
                    new Node(name, new Node("Post").Solid(), new Node("Bulb").With("UnityEngine.Light").Solid()).With(
                        "Helpers.Culling.RendererCuller"
                    )
                )
                .ToArray()
        );
        var verdicts = SceneObjectRules.Classify(
            new Node(
                "World",
                Node.Scenery(new Node("Bryson", yard, new Node("Bryson Depot", new Node("Roof").Solid())))
            )
        );
        const string Yard = "World/Large Scenery/Bryson/Bryson Yard";
        Check(At(verdicts, Yard)?.Disposition == GroupDisposition.GroupHolder, "Bryson Yard is a group holder");
        var lamps = verdicts.Where(v => v.Path.StartsWith(Yard + "/", StringComparison.Ordinal)).ToArray();
        Check(
            lamps.Length == 13
                && lamps.All(v => v.Disposition == GroupDisposition.Group)
                && posts.All(n => lamps.Any(v => v.Path == Yard + "/" + n)),
            "All 13 yard lamps are groups"
        );
        var parts = SceneObjectRules.Parts(verdicts).Where(p => p.Disposition == PartDisposition.Part).ToArray();
        Check(
            posts.All(n => parts.Count(p => p.GroupPath == Yard + "/" + n) == 2)
                && !parts.Any(p => p.GroupPath == Yard),
            "Parts belong to each lamp, none to the holder"
        );

        var elsewhere = SceneObjectRules.Classify(
            new Node(
                "World",
                Node.Scenery(
                    new Node(
                        "Sylva",
                        new Node(
                            "East Yard",
                            new Node(
                                "Tall Post Shade",
                                new Node("Post").Solid(),
                                new Node("Bulb").With("UnityEngine.Light").Solid()
                            ).With(SceneObjectRules.RendererCuller),
                            new Node(
                                "Tall Post Shade (1)",
                                new Node("Post").Solid(),
                                new Node("Bulb").With("UnityEngine.Light").Solid()
                            ).With(SceneObjectRules.RendererCuller)
                        )
                    )
                )
            )
        );
        Check(
            At(elsewhere, "World/Large Scenery/Sylva/East Yard")?.Disposition == GroupDisposition.GroupHolder
                && At(elsewhere, "World/Large Scenery/Sylva/East Yard/Tall Post Shade")?.Disposition
                    == GroupDisposition.Group,
            "Group-holder rule is position/name independent"
        );

        var other = SceneObjectRules.Classify(
            new Node(
                "World",
                Node.Scenery(
                    new Node(
                        "Sylva",
                        new Node(
                            "Bryson Yard",
                            new Node("Tall Post Shade", new Node("Post").Solid()).With("UnityEngine.Light")
                        ),
                        new Node(
                            "Sylva Oil",
                            new Node("Tall Post Shade", new Node("Post").Solid()).With("Helpers.Culling.RendererCuller")
                        )
                    )
                )
            )
        );
        Check(
            At(other, "World/Large Scenery/Sylva/Bryson Yard")?.Disposition == GroupDisposition.Group,
            "Non-self-culling child stays in group"
        );
        Check(
            At(other, "World/Large Scenery/Sylva/Sylva Oil")?.Disposition == GroupDisposition.Group,
            "Wrapper around one self-culling child stays a group"
        );
    }

    static void VerdictsKeepObjectsOut()
    {
        var world = new Node(
            "World",
            Node.Scenery(
                new Node("Almond", new Node("Cube").Solid()),
                new Node("Almond", new Node("Cube (1)", new Node("Box").Solid())),
                new Node(
                    "Bryson",
                    new Node(
                        "Bryson Appalachian Hardwoods",
                        new Node("Building").With(SceneObjectRules.SimpleCuller),
                        new Node("Spotlight Outdoor").With("UnityEngine.Light").Solid(),
                        new Node("Spotlight Outdoor (1)").With("UnityEngine.Light").Solid()
                    )
                ),
                new Node(
                    "Sylva",
                    new Node("New Shed", new Node("Wall").Solid()),
                    new Node("Thing", new Node("Wall").Solid()),
                    new Node("Masked Thing", new Node("Wall").Solid()).With("Character.SpawnPoint")
                )
            )
        );
        var verdicts = SceneObjectRules.Classify(world);
        var cube = At(verdicts, "World/Large Scenery/Almond/Cube");
        Check(cube?.Disposition == GroupDisposition.NotListed && cube.Reason != null, "The Almond cube is not listed");
        Check(
            !SceneObjectRules
                .Parts(verdicts)
                .Any(p => p.Path.StartsWith("World/Large Scenery/Almond/Cube/", StringComparison.Ordinal)),
            "Unlisted group lists no parts"
        );
        Check(
            At(verdicts, "World/Large Scenery/Almond/Cube (1)")?.Disposition == GroupDisposition.Group,
            "Only the Almond cube's own path is excluded"
        );
        var hardwoods = At(verdicts, "World/Large Scenery/Bryson/Bryson Appalachian Hardwoods");
        Check(hardwoods?.Disposition == GroupDisposition.Group, "Hardwoods is a group");
        Check(
            At(verdicts, "World/Large Scenery/Sylva/New Shed")?.Disposition == GroupDisposition.Group
                && At(verdicts, "World/Large Scenery/Sylva/Thing")?.Disposition == GroupDisposition.Group,
            "Unrecognised groups are listed"
        );
        var masked = At(verdicts, "World/Large Scenery/Sylva/Masked Thing");
        Check(
            masked?.Disposition == GroupDisposition.InspectionOnly,
            "A group holding a spawn point is inspection-only"
        );
    }

    static void BridgesOutsideTheTable()
    {
        var world = new Node(
            "World",
            new Node(
                "Roads Bryson",
                new Node("Concrete Road Bridge - 20m", new Node("Deck").Solid()).With(
                    SceneObjectRules.RendererCuller,
                    "Map.Runtime.MaskComponents.RectangleMapMask"
                ),
                new Node(
                    "US19 Gov Island",
                    new Node("Grade Crossing Setup").With(SceneObjectRules.CrossingController).Family(),
                    new Node("Concrete Road Bridge - 60m", new Node("Deck").Solid()).With(
                        SceneObjectRules.RendererCuller,
                        "Map.Runtime.MaskComponents.RectangleMapMask"
                    )
                )
            ),
            Node.Scenery(new Node("Newtown", new Node("Plate Girder Bridge Span", new Node("Girder").Solid())))
        );
        var verdicts = SceneObjectRules.Classify(world);
        foreach (
            var path in new[]
            {
                "World/Roads Bryson/Concrete Road Bridge - 20m",
                "World/Roads Bryson/US19 Gov Island/Concrete Road Bridge - 60m",
            }
        )
        {
            var v = At(verdicts, path);
            Check(v?.Disposition == GroupDisposition.Group && v.Bridge == BridgeKind.Road, path + " is a road bridge");
        }
        var span = At(verdicts, "World/Large Scenery/Newtown/Plate Girder Bridge Span");
        Check(
            span?.Disposition == GroupDisposition.Group && span.Bridge == BridgeKind.None,
            "A bridge name alone makes no bridge"
        );
    }

    static void BridgePlacementFollowsTheEvidence()
    {
        const string mask = "Map.Runtime.MaskComponents.RectangleMapMask";
        foreach (
            var (components, kind) in new[]
            {
                (new[] { SceneObjectRules.RendererCuller, mask }, BridgeKind.Road),
                (new[] { SceneObjectRules.RendererCuller, SceneObjectRules.ConstructionController }, BridgeKind.Rail),
                (new[] { SceneObjectRules.RendererCuller }, BridgeKind.None),
                (new[] { mask }, BridgeKind.None),
            }
        )
        {
            foreach (var name in new[] { "Road Bridge", "Timber Trestle", "Viaduct", "Depot" })
            {
                var deck = new Node("Deck").Solid();
                var root = new Node(name, deck).With(components);
                root.ConstructionTargets = components.Contains(SceneObjectRules.ConstructionController)
                    ? new[] { deck }
                    : Array.Empty<Node>();
                var verdict = At(
                    SceneObjectRules.Classify(new Node("World", new Node("Scenery", root))),
                    "World/Scenery/" + name
                );
                Check(verdict?.Disposition == GroupDisposition.Group && verdict.Bridge == kind, name + " bridge kind");
            }
        }
        foreach (var name in new[] { "Rail Bridge", "Renamed object" })
        {
            var other = new Node("Separate object").Solid();
            var root = new Node(name, new Node("Deck").Solid()).With(
                SceneObjectRules.RendererCuller,
                SceneObjectRules.ConstructionController
            );
            root.ConstructionTargets = new[] { other };
            var verdict = NotNull(
                At(
                    SceneObjectRules.Classify(new Node("World", new Node("Scenery", root, other))),
                    "World/Scenery/" + name
                )
            );
            Check(
                verdict.Disposition == GroupDisposition.InspectionOnly && verdict.Bridge == BridgeKind.None,
                "Controller exemption requires own targets for " + name
            );
        }
    }
}
