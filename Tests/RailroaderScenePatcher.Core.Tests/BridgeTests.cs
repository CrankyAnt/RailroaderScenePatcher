// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class BridgeTests
{
    const string BridgePath = "World/Large Scenery/Ela/Ela Bridge";
    static readonly double[] Turned = { 0, 0.130526, 0, 0.991445 };
    static readonly string[] MapIds = { "map" };

    static string Bridge(
        string id,
        double x = 1055,
        double[]? rotation = null,
        string deps = "[]",
        string path = BridgePath,
        string extra = "",
        string structure = "bridge-colliders-v1"
    ) =>
        SceneMod(
            id,
            "BushnellWhittier-MapManager",
            path,
            "Helpers.Culling.RendererCuller",
            structure,
            new[] { x, 5, 7 },
            rotation ?? Turned,
            extra: extra,
            deps: deps
        );

    static (FakeBridgeWorld world, FakeBridge bridge, BridgeScene scene) Setup()
    {
        var world = new FakeBridgeWorld();
        var bridge = new FakeBridge();
        world.Add(BridgePath, bridge);
        return (world, bridge, new BridgeScene(world, Capability.Unchecked));
    }

    static double[] Offsets(FakeBridge bridge) => bridge.Colliders.SelectMany(c => c.Offset).ToArray();

    public static void Run()
    {
        GroundMaskTests.HeldMaskFollowsItsHolder(
            "Bridge",
            masks =>
            {
                var (world, bridge, _) = Setup();
                return (bridge, new BridgeScene(world, Capability.Unchecked, masks));
            },
            Doc(Bridge("move-bridge", 1300))
        );
        FixedPlacement();
        TargetResolutionIsExact();
        DependenciesRunAcrossCapabilitiesRegardlessOfOrder();
        RepeatedApplicationConverges();
        ActivityTakesCollidersAlong();
        PreflightRefusalLeavesStateUnchanged();
        FailureAfterMutationRestoresPlacementAndColliders();
        UnverifiedCleanupBlocksRetry();
        RegroupedConstructionSegmentsAreNoticed();
        IncompatibleBridgeCapabilityIsIsolated();
    }

    static void TargetResolutionIsExact()
    {
        var (world, _, scene) = Setup();
        world.Objects["World/Twin"] = new List<object> { new FakeBridge(), new FakeBridge() };
        foreach (
            var (id, path, structure) in new[]
            {
                ("missing", BridgePath + "/Steel", "bridge-colliders-v1"),
                ("twin", "World/Twin", "bridge-colliders-v1"),
                ("board-structure", BridgePath, "location-sign-v1"),
            }
        )
        {
            var outcome = new PatchEngine(scene).Apply(Doc(Bridge(id, path: path, structure: structure))).Outcomes[id];
            Assert(
                !outcome.Applied && outcome.ResolvedTarget == null && world.Mutations == 0,
                id + " does not resolve"
            );
        }
    }

    static void DependenciesRunAcrossCapabilitiesRegardlessOfOrder()
    {
        var (world, bridge, bridgeScene) = Setup();
        var boardScene = new Scene { Maps = new[] { "map" } };
        var box = new Box();
        boardScene.Objects["p"] = new List<object> { box };
        var capabilities = new SceneCapabilities(() => MapIds);
        capabilities.Add(boardScene);
        capabilities.Add(bridgeScene);
        string Board(string path) =>
            "\"board\":{\"target\":{\"scene\":\"s\",\"path\":\""
            + path
            + "\",\"component\":\"c\"},"
            + PatchJson.FixedPlacement(new[] { 112.0, 2, 3 })
            + ",\"dependsOn\":[]}";
        var result = new PatchEngine(capabilities).Apply(Doc(Bridge("bridge", deps: "[\"board\"]") + "," + Board("p")));
        Assert(
            result.Outcomes["bridge"].Applied
                && result.Outcomes["board"].Applied
                && box.X == 12
                && bridge.Position[0] == 55,
            "A bridge operation runs after its prerequisite listed later"
        );
        bridge.Position[0] = 50;
        result = new PatchEngine(capabilities).Apply(
            Doc(Bridge("bridge", deps: "[\"board\"]") + "," + Board("absent"))
        );
        Assert(
            !result.Outcomes["bridge"].Applied
                && result.Outcomes["bridge"].Failure == FailureKind.DependencyFailed
                && bridge.Position[0] == 50,
            "A failed prerequisite isolates the dependent bridge operation"
        );
    }

    static void RepeatedApplicationConverges()
    {
        var (world, bridge, scene) = Setup();
        var offsets = Offsets(bridge);
        var engine = new PatchEngine(scene);
        engine.Apply(Doc(Bridge("place-ela-bridge")));
        var second = engine.Apply(Doc(Bridge("place-ela-bridge")));
        Assert(
            second.Outcomes["place-ela-bridge"].Applied
                && bridge.Position.SequenceEqual(new[] { 55.0, 5, 7 })
                && Offsets(bridge).SequenceEqual(offsets),
            "Repeated application keeps the absolute placement and collider layout"
        );
        world.Origin = 1010;
        Assert(
            new PatchEngine(scene).Apply(Doc(Bridge("place-ela-bridge"))).Outcomes["place-ela-bridge"].Applied
                && bridge.Position[0] == 45,
            "A new load at another origin reaches the same map placement"
        );
        Assert(
            world.TrestlePosition.SequenceEqual(new[] { 60.0, 4, 7 }),
            "Repetition never moves the separate trestle"
        );
    }

    static void ActivityTakesCollidersAlong()
    {
        var (world, bridge, scene) = Setup();
        var engine = new PatchEngine(scene);
        var disable = Doc(Bridge("disable-bridge", extra: ",\"active\":false"));
        Assert(
            engine.Apply(disable).Outcomes["disable-bridge"].Applied && !bridge.Active,
            "An explicit disable deactivates the bridge root"
        );
        Assert(
            world.Observe(bridge).Colliders.All(c => !c.ActiveInHierarchy && c.Enabled),
            "Disabled bridge colliders stop colliding without changing their own flags"
        );
        bridge.Active = true;
        Assert(
            engine.Apply(disable).Outcomes["disable-bridge"].Applied && !bridge.Active,
            "Repeated application keeps the explicit disable after a later activation"
        );
        var enable = Doc(Bridge("enable-bridge", extra: ",\"active\":true"));
        Assert(
            new PatchEngine(scene).Apply(enable).Outcomes["enable-bridge"].Applied
                && world.Observe(bridge).Colliders.All(c => c.ActiveInHierarchy),
            "Enabling restores collision with the root"
        );
    }

    static void PreflightRefusalLeavesStateUnchanged()
    {
        var (world, bridge, scene) = Setup();
        world.Refused = "Unexpected track-owned component in the bridge hierarchy";
        var outcome = new PatchEngine(scene).Apply(Doc(Bridge("place-ela-bridge"))).Outcomes["place-ela-bridge"];
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.Refused
                && world.Mutations == 0
                && bridge.Position[0] == 50
                && bridge.Active,
            "Preflight refuses without touching the bridge"
        );
        world.Refused = null;
        bridge.Colliders.RemoveAt(1);
        var scene2 = new BridgeScene(world, Capability.Unchecked);
        scene2.Capture(bridge);
        bridge.Colliders.Add(new FakeCollider { Id = "Added#9", Offset = new[] { 0.0, 0, 0 } });
        outcome = new PatchEngine(scene2).Apply(Doc(Bridge("place-ela-bridge"))).Outcomes["place-ela-bridge"];
        Assert(
            !outcome.Applied && outcome.Failure == FailureKind.Refused && world.Mutations == 0,
            "A collider layout that changed since its first observation refuses mutation"
        );
    }

    static void FailureAfterMutationRestoresPlacementAndColliders()
    {
        foreach (
            var inject in new Action<FakeBridgeWorld>[]
            {
                w =>
                {
                    w.ThrowAfterPlacement = true;
                    w.DesyncOnPlacement = true;
                },
                w => w.DesyncOnPlacement = true,
                w => w.StaleBoundsOnPlacement = true,
            }
        )
        {
            var (world, bridge, scene) = Setup();
            var offsets = Offsets(bridge);
            inject(world);
            var engine = new PatchEngine(scene);
            var outcome = engine.Apply(Doc(Bridge("place-ela-bridge"))).Outcomes["place-ela-bridge"];
            Assert(
                !outcome.Applied && outcome.Failure == FailureKind.Restored,
                "Injected failure after mutation is restored: " + outcome.Failure
            );
            Assert(
                bridge.Position.SequenceEqual(new[] { 50.0, 5, 7 })
                    && bridge.Rotation.SequenceEqual(new[] { 0.0, 0, 0, 1 })
                    && Offsets(bridge).SequenceEqual(offsets),
                "Captured placement and collider layout are restored"
            );
            world.ThrowAfterPlacement = world.DesyncOnPlacement = world.StaleBoundsOnPlacement = false;
            Assert(
                engine.Apply(Doc(Bridge("place-ela-bridge"))).Outcomes["place-ela-bridge"].Failure
                    == FailureKind.AlreadyFailed,
                "A failed bridge operation is not retried in the same load"
            );
        }
    }

    static void UnverifiedCleanupBlocksRetry()
    {
        var (world, _, scene) = Setup();
        world.MoveTrestleOnPlacement = true;
        var engine = new PatchEngine(scene);
        var outcome = engine.Apply(Doc(Bridge("place-ela-bridge"))).Outcomes["place-ela-bridge"];
        Assert(
            !outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup,
            "Moved separate trestle reports incomplete cleanup: " + outcome.Failure
        );
        world.MoveTrestleOnPlacement = false;
        var mutations = world.Mutations;
        var retry = engine.Apply(Doc(Bridge("another-edit", 1060))).Outcomes["another-edit"];
        Assert(
            !retry.Applied && retry.Failure == FailureKind.Blocked && world.Mutations == mutations,
            "Retry on unverified bridge is blocked"
        );
    }

    static void RegroupedConstructionSegmentsAreNoticed()
    {
        foreach (
            var (from, to, keep, expected) in new[]
            {
                (new[] { "a", "b" }, new[] { "a,b" }, false, FailureKind.Restored),
                (new[] { "a,b" }, new[] { "a", "b" }, false, FailureKind.Restored),
                (new[] { "a", "b" }, new[] { "a,b" }, true, FailureKind.IncompleteCleanup),
                (new[] { "a,b" }, new[] { "a", "b" }, true, FailureKind.IncompleteCleanup),
            }
        )
        {
            var (world, bridge, scene) = Setup();
            world.Segments = from;
            world.SegmentsOnPlacement = to;
            world.KeepSegments = keep;
            var name = "[" + string.Join("|", from) + "] to [" + string.Join("|", to) + "]" + (keep ? " kept" : "");
            var outcome = new PatchEngine(scene).Apply(Doc(Bridge("place-ela-bridge"))).Outcomes["place-ela-bridge"];
            Assert(
                !outcome.Applied && outcome.Failure == expected,
                "Construction segments regrouped on placement, "
                    + name
                    + ", report "
                    + expected
                    + ": "
                    + outcome.Failure
            );
            Assert(
                keep || (bridge.Position.SequenceEqual(new[] { 50.0, 5, 7 }) && world.Segments.SequenceEqual(from)),
                "Restoration returns the bridge and its construction segments, " + name
            );
        }
    }

    static void IncompatibleBridgeCapabilityIsIsolated()
    {
        var boardScene = new Scene { Maps = new[] { "map" } };
        var box = new Box();
        boardScene.Objects["p"] = new List<object> { box };
        var capabilities = new SceneCapabilities(() => MapIds);
        capabilities.Add(boardScene);
        capabilities.AddUnavailable(BridgeScene.Structure, "RendererCuller.RequestUpdateCullingPosition is missing");
        var board =
            "\"board\":{\"target\":{\"scene\":\"s\",\"path\":\"p\",\"component\":\"c\"},"
            + PatchJson.FixedPlacement(new[] { 112.0, 2, 3 })
            + ",\"dependsOn\":[]}";
        var result = new PatchEngine(capabilities).Apply(Doc(Bridge("bridge") + "," + board));
        Assert(
            result.Error == null && result.Outcomes["board"].Applied && box.X == 12,
            "Unrelated supported work stays available"
        );
        Assert(
            !result.Outcomes["bridge"].Applied
                && result.Outcomes["bridge"].Failure == FailureKind.Refused
                && NotNull(result.Outcomes["bridge"].Error)
                    .Contains("RendererCuller.RequestUpdateCullingPosition is missing"),
            "The bridge operation reports the incompatible capability: " + result.Outcomes["bridge"].Error
        );
        Assert(
            new SceneCapabilities(() => MapIds).Capability == Capability.Incompatible,
            "Without any capability nothing can be placed"
        );
    }

    static void FixedPlacement()
    {
        var (world, bridge, scene) = Setup();
        var offsets = Offsets(bridge);
        var result = new PatchEngine(scene).Apply(Doc(Bridge("place-ela-bridge")));
        Assert(
            result.Error == null && result.Outcomes["place-ela-bridge"].Applied,
            "Bridge placement applies: " + result.Error + result.Outcomes["place-ela-bridge"].Error
        );
        Assert(
            bridge.Position.SequenceEqual(new[] { 55.0, 5, 7 }) && bridge.Rotation[1] == 0.130526,
            "Bridge root takes this mod's map placement through the current origin"
        );
        Assert(
            Offsets(bridge).SequenceEqual(offsets) && bridge.Colliders.All(c => c.Enabled),
            "Colliders keep their identity and follow the root"
        );
        Assert(world.TrestlePosition.SequenceEqual(new[] { 60.0, 4, 7 }), "Separate trestle stays where it was");
    }
}
