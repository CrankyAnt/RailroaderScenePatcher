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

static class RoadBridgeTests
{
    const string RectangleMask = "Map.Runtime.MaskComponents.RectangleMapMask",
        RendererCuller = "Helpers.Culling.RendererCuller";
    const string GovIsland = "World/Roads Bryson/US19 Gov Island",
        GovBridge = GovIsland + "/Concrete Road Bridge - 60m";
    static readonly string[] Roots =
    {
        "World/Large Scenery/Almond/Almond Road Bridge",
        "World/Large Scenery/Nantahala/Whittier Haywood Road Bridge",
        "World/Roads Bryson/Concrete Road Bridge - 20m",
        GovBridge,
        "World/Roads Dillsboro/Dillsboro Haywood Road Bridge",
        "World/Roads Dillsboro/Dillsboro Road Bridge 1",
        "World/Roads Dillsboro/Dillsboro Road Bridge 2",
        "World/Roads Dillsboro/Old Home Town Road Bridge",
        "World/Roads Sylva/Sylva Road Bridge",
        "World/Roads Sylva/Sylva Road Bridge 20m",
        "World/Roads Sylva/Sylva Road Bridge 20m (1)",
        "World/Roads Whittier/Concrete Road Bridge - 20m",
        "World/Roads Whittier/Whittier Road Bridge",
        "World/Roads Wilmot/Wilmot Road Bridge",
    };
    static readonly string[] SceneryTowns =  { "Almond", "Nantahala" },
        BridgePartNames =  { "Deck", "Abutment N", "Abutment S" },
        RetriedTiles =  { "5,0", "5,0" };

    static Node Bridge(string name) =>
        new Node(name, new Node("Deck").Solid(), new Node("Abutment N").Solid(), new Node("Abutment S").Solid()).With(
            RectangleMask,
            RendererCuller
        );

    internal static Node World()
    {
        var folders = new Dictionary<string, List<Node>>();
        var setup = new Node("Grade Crossing Setup", new Node("Mast").Solid())
            .With(SceneObjectRules.CrossingController)
            .Family();
        var island = new List<Node> { setup };
        foreach (var path in Roots)
        {
            var parts = path.Split('/');
            var folder =
                path == GovBridge ? island
                : folders.TryGetValue(parts[parts.Length - 2], out var found) ? found
                : folders[parts[parts.Length - 2]] = new List<Node>();
            folder.Add(Bridge(parts[parts.Length - 1]));
        }
        folders["Roads Bryson"].Add(new Node("US19 Gov Island", island.ToArray()));
        var towns = SceneryTowns.Select(town => new Node(town, folders[town].ToArray())).ToArray();
        return new Node(
            "World",
            new[] { Node.Scenery(towns) }
                .Concat(
                    folders
                        .Where(f => f.Key.StartsWith("Roads ", StringComparison.Ordinal))
                        .Select(f => new Node(f.Key, f.Value.ToArray()))
                )
                .ToArray()
        );
    }

    static SceneObjectVerdict? At(IReadOnlyList<SceneObjectVerdict> verdicts, string path) =>
        verdicts.SingleOrDefault(v => v.Path == path);

    public static void Run()
    {
        InventoryListsEachRoadBridgeOnceWithItsParts();
        PlacedModObjectsHideNoOtherRows();
        MoveCarriesMaskCullingAndColliders();
        PartMoveLeavesTheMaskOfTheRoot();
        DisabledMaskStaysUnregistered();
        FlatteningMaskMovesWithTheBridge();
        ActivityReleasesAndRegistersTheMask();
        FailuresRestorePlacementMaskAndCulling();
        TerrainWriteFailureIsIdentifiableAndRetryable();
        EditingHistorySaveAndReload();
        RoadBridgesFollowTrack();
        Console.WriteLine("PASS: road bridges");
    }

    static void RoadBridgesFollowTrack()
    {
        var f = new Span();
        var scene = f.Scene();
        scene.Tracks = new FakeTrackPoses(new TrackPose(new[] { 3000.0, 530, 4300 }, Upright));
        string Follow(string id, string path, string structure) =>
            SceneMod(
                id,
                SceneName,
                path,
                "UnityEngine.Transform",
                structure,
                extra: FollowingPlacementJson(TrackLocationAnchor("S1"))
            );
        var result = new PatchEngine(scene).Apply(
            Doc(
                Follow("follow-bridge", GovBridge, SceneObjects.Structure),
                Follow("follow-deck", GovBridge + "/Deck", ChildObjects.Structure)
            )
        );
        Assert(result.Outcomes.Values.All(o => o.Applied), "Following placement of a road bridge and its part applies");
    }

#if SCENE_PATCHER_FAULTS
    internal static void RunFailureAfterRebuild()
    {
        var f = new Span();
        FaultInjection.Arm(FaultInjection.AfterMutation);
        Outcome outcome;
        try
        {
            outcome = f.Engine.Apply(Doc(GroupMod("move-bridge", Far, yaw: 40))).Outcomes["move-bridge"];
        }
        finally
        {
            FaultInjection.Disarm();
        }
        Assert(
            !outcome.Applied && outcome.Failure == FailureKind.AwaitingOutput && f.Terrain.Rebuilds == 2,
            "The failed attempt is restored with a second rebuild: " + outcome.Failure + " / " + outcome.Error
        );
        Assert(
            Close(f.At(f.Group), Serialized)
                && f.RegisteredOnceAt(Serialized, 90)
                && TestAssert.Near(f.Culls(), Serialized)
                && f.CollidersFollow(),
            "Placement, culling, colliders, and registration are restored"
        );
        var output = f.Masks.Output(f.Group);
        Assert(
            !output.Settled
                && output.Error == null
                && f.Terrain.PendingTiles.Contains("4,0")
                && f.Terrain.PendingTiles.Contains("5,0"),
            "Terrain at both places is outstanding"
        );
        var again = f.Engine.Apply(Doc(GroupMod("again", Near))).Outcomes["again"];
        Assert(
            !again.Applied && again.Failure == FailureKind.AwaitingOutput && Close(f.At(f.Group), Serialized),
            "Next edit waits for restored terrain output"
        );
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        Assert(
            f.Masks.Output(f.Group).Settled
                && f.Engine.Apply(Doc(GroupMod("later", Near))).Outcomes["later"].Applied
                && f.RegisteredOnceAt(Near, 90),
            "Completed terrain output lifts the guard"
        );
    }
#endif

    static void InventoryListsEachRoadBridgeOnceWithItsParts()
    {
        var verdicts = SceneObjectRules.Classify(World());
        var parts = SceneObjectRules.Parts(verdicts).Where(p => p.Disposition == PartDisposition.Part).ToArray();
        foreach (var path in Roots)
        {
            var found = verdicts.Where(v => v.Path == path).ToArray();
            Assert(
                found.Length == 1 && found[0].Disposition == GroupDisposition.Group,
                path + " is listed once as a group: " + String.Join(", ", found.Select(v => v.Disposition))
            );
            Assert(
                parts
                    .Where(p => p.GroupPath == path)
                    .Select(p => p.Path.Substring(path.Length + 1))
                    .SequenceEqual(BridgePartNames),
                path + " lists its parts"
            );
        }
        Assert(
            At(verdicts, GovIsland) == null
                && At(verdicts, GovIsland + "/Grade Crossing Setup")?.Disposition == GroupDisposition.ExistingFamily,
            "US19 Gov Island stays a folder, and its grade-crossing setup keeps its family"
        );
        Assert(
            !parts.Any(p => p.GroupPath == GovBridge && p.Path.Contains("Grade Crossing Setup")),
            "The grade-crossing setup is no part of the road bridge beside it"
        );
    }

    static void PlacedModObjectsHideNoOtherRows()
    {
        static Node PadCopy() =>
            new Node("Crossing Pad [mod object crankyant:test mod-object-crossing-pad]")
                .With(SceneObjectRules.PadBuilder, SceneObjectRules.Marker)
                .Family()
                .Solid()
                .CopyOf(new Node("Crossing Pad").With(SceneObjectRules.PadBuilder, SceneObjectRules.Marker));
        static Node SignCopy() =>
            new Node("Sign [mod object crankyant:test mod-object-sign]")
                .With(RendererCuller)
                .Solid()
                .CopyOf(new Node("Sign").With(RendererCuller));
        static IEnumerable<string> Rows(IHierarchyNode world)
        {
            var verdicts = SceneObjectRules.Classify(world);
            return verdicts
                .Select(v => v.Path + " " + v.Disposition)
                .Concat(SceneObjectRules.Parts(verdicts).Select(p => p.Path + " " + p.Disposition + " " + p.GroupPath));
        }
        var before = new HashSet<string>(Rows(World()), StringComparer.Ordinal);
        foreach (
            var (shape, parent, copy) in new (string, string, Func<Node>)[]
            {
                ("a crossing pad beside a road bridge and a grade-crossing setup", GovIsland, PadCopy),
                ("a crossing pad among the road bridges of a folder", "World/Roads Dillsboro", PadCopy),
                ("a sign among the road bridges of a folder", "World/Roads Dillsboro", SignCopy),
            }
        )
        {
            var world = World();
            var holder = world;
            foreach (var name in parent.Split('/').Skip(1))
                holder = holder.Kids.Single(kid => kid.Name == name);
            holder.Kids.Add(copy());
            var missing = before.Except(Rows(world), StringComparer.Ordinal).ToArray();
            Assert(
                missing.Length == 0,
                "A mod object placed as " + shape + " hides no other rows: " + String.Join("; ", missing)
            );
        }
    }

    const string SceneName = "BushnellWhittier-MapManager",
        Control = "World/Roads Bryson/Concrete Road Bridge - 20m",
        OldHomeTown = "World/Roads Dillsboro/Old Home Town Road Bridge",
        Whittier = "World/Roads Whittier/Whittier Road Bridge";
    static readonly double[] Upright =  { 0, 0, 0, 1 },
        Serialized =  { 2100, 520, 300 },
        Near =  { 2110, 520, 300 },
        Far =  { 2700, 522, 340 },
        ControlAt =  { 2300, 520, 900 };

    sealed class Span : IDisposable
    {
        public readonly FakeGroupWorld World = new FakeGroupWorld();
        public readonly FakeMaskWorld Terrain;
        public readonly GroundMasks Masks;
        public readonly FakeGroup Group = Make(Serialized),
            Other = Make(ControlAt);
        public readonly FakePart Deck;
        public readonly FakeMask Mask,
            OtherMask;
        public readonly FakeCuller Culler;
        public readonly PatchEngine Engine;

        static FakeGroup Make(double[] at)
        {
            var group = new FakeGroup
            {
                Position = new[] { at[0] - 1000, at[1], at[2] },
                Parts = new List<FakePart>(),
                Cullers = new List<FakeCuller>(),
                RootCulling = null,
            };
            group.Add(new FakePart { Id = "Deck#1", Offset = new[] { 0.0, 4, 0 } });
            group.Add(new FakePart { Id = "Abutment N#2", Offset = new[] { 0.0, 0, 30 } });
            group.Add(new FakePart { Id = "Abutment S#3", Offset = new[] { 0.0, 0, -30 } });
            group.Cullers.Add(
                new FakeCuller
                {
                    Id = "RendererCuller#5",
                    OnRoot = true,
                    Simple = false,
                    Radius = 35,
                    Serialized = 35,
                }
            );
            group.Colliders.Add(
                new FakeGroupCollider { Id = "Deck|BoxCollider#11", Shape = FakeScenery.Box(8, 1, 60) }
            );
            group.Colliders.Add(
                new FakeGroupCollider { Id = "Abutment N|BoxCollider#12", Shape = FakeScenery.Box(8, 6, 2) }
            );
            group.Colliders.Add(
                new FakeGroupCollider { Id = "Abutment S|BoxCollider#13", Shape = FakeScenery.Box(8, 6, 2) }
            );
            return group;
        }

        public Span(string path = GovBridge, bool flattens = false, bool maskEnabled = true)
        {
            Terrain = new FakeMaskWorld(World);
            Masks = new GroundMasks(Terrain);
            Deck = Group.Parts[0];
            Culler = Group.Cullers[0];
            var verdicts = SceneObjectRules.Classify(RoadBridgeTests.World());
            World.GroupVerdicts = verdicts.ToDictionary(v => v.Path, v => v);
            World.Verdicts = SceneObjectRules
                .Parts(verdicts)
                .GroupBy(v => v.Path)
                .ToDictionary(g => g.Key, g => g.First());
            World.Objects[path] = new List<object> { Group };
            World.Objects[Control] = new List<object> { Other };
            World.PartsAt[path + "/Deck"] = new List<object> { Deck };
            World.SetActive(Group, true);
            World.SetActive(Other, true);
            World.Mutations = 0;
            Mask = Terrain.Add(
                new FakeMask
                {
                    Id = "mask",
                    Holder = path.Substring(path.LastIndexOf('/') + 1),
                    Group = Group,
                    Degrees = 90,
                    Flattens = flattens,
                    ComponentEnabled = maskEnabled,
                }
            );
            OtherMask = Terrain.Add(
                new FakeMask
                {
                    Id = "control",
                    Holder = "Concrete Road Bridge - 20m",
                    Group = Other,
                    Degrees = 90,
                }
            );
            Terrain.BuildTiles();
            Engine = new PatchEngine(Scene());
        }

        public SceneCapabilities Scene()
        {
            var holds = new PartHolds();
            var scene = new SceneCapabilities(() => World.Maps, null);
            scene.Add(new SceneObjects(World, holds: holds, masks: Masks));
            scene.Add(new ChildObjects(World, holds, masks: Masks));
            return scene;
        }

        public void Dispose()
        {
            Masks.Dispose();
            World.Dispose();
        }

        public double[] At(object handle) =>
            (
                (
                    handle is FakeGroup group
                        ? World.Observe(group).Root.Placement
                        : World.ObservePart(handle).Part.Placement
                ) ?? throw new InvalidOperationException("The fake has no placement")
            ).Position.ToArray();

        double[]? Sphere(FakeGroup group) =>
            group.Cullers[0].Registered is not { } registered
                ? null
                : new[] { registered[0] + World.Origin, registered[1], registered[2] };

        public double[]? Culls() => Sphere(Group);

        public bool CollidersFollow() =>
            World.Observe(Group).Colliders.Count == 3
            && World.Observe(Group).Colliders.All(c => c.BoundsFollow && c.Enabled);

        public bool RegisteredOnceAt(double[] centre, double yaw) =>
            Mask.Keys.Count == 1
            && Terrain.Store.Count == 1 + OtherMask.Keys.Count
            && Close(Terrain.Store[Mask.Keys[0]].Centre, centre)
            && TestAssert.Near(
                Terrain.Store[Mask.Keys[0]].Axis,
                new[] { Math.Sin(yaw * Math.PI / 180), 0, Math.Cos(yaw * Math.PI / 180) }
            );

        public bool ControlUnchanged() =>
            Close(At(Other), ControlAt)
            && Other.Active
            && OtherMask.Keys.Count == 1
            && Close(Terrain.Store[OtherMask.Keys[0]].Centre, ControlAt)
            && TestAssert.Near(Sphere(Other), ControlAt);

        public string Where() =>
            "bridge "
            + N(At(Group))
            + "; deck "
            + N(At(Deck))
            + "; culls "
            + (Culls() is { } culls ? N(culls) : "none")
            + "; colliders follow="
            + CollidersFollow()
            + "; "
            + String.Join(
                "; ",
                Mask.Keys.Where(Terrain.Store.ContainsKey)
                    .Select(k =>
                        "registration " + N(Terrain.Store[k].Centre) + " axis " + N(NotNull(Terrain.Store[k].Axis))
                    )
            )
            + "; control "
            + N(At(Other));
    }

    static string N(IEnumerable<double> values) =>
        String.Join(",", values.Select(v => Math.Round(v, 3).ToString("R", CultureInfo.InvariantCulture)));

    static string Mod(
        string id,
        string path,
        string structure,
        double[]? position = null,
        bool? active = null,
        double yaw = 0
    ) =>
        SceneMod(
            id,
            SceneName,
            path,
            "UnityEngine.Transform",
            structure,
            position,
            position == null ? null : Turn.Yaw(yaw),
            active
        );

    static string GroupMod(
        string id,
        double[]? position = null,
        bool? active = null,
        double yaw = 0,
        string path = GovBridge
    ) => Mod(id, path, SceneObjects.Structure, position, active, yaw);

    static string PartMod(string id, string path, double[]? position = null, bool? active = null) =>
        Mod(id, path, ChildObjects.Structure, position, active);

    static readonly TargetIdentity BridgeId = new TargetIdentity(
        SceneName,
        GovBridge,
        SceneObjects.ComponentType,
        SceneObjects.Structure
    );
    static readonly TargetIdentity DeckId = new TargetIdentity(
        SceneName,
        GovBridge + "/Deck",
        ChildObjects.ComponentType,
        ChildObjects.Structure
    );

    static void MoveCarriesMaskCullingAndColliders()
    {
        var f = new Span();
        Assert(
            f.RegisteredOnceAt(Serialized, 90) && TestAssert.Near(f.Culls(), Serialized),
            "Controlled bridge culls and is registered once"
        );
        var doc = Doc(GroupMod("move-bridge", Far, yaw: 40));
        Assert(f.Engine.Apply(doc).Outcomes["move-bridge"].Applied, "Bridge move applies");
        Assert(
            Close(f.At(f.Group), Far)
                && f.RegisteredOnceAt(Far, 130)
                && TestAssert.Near(f.Culls(), Far)
                && f.CollidersFollow()
                && Close(f.At(f.Deck), new[] { 2700.0, 526, 340 })
                && f.ControlUnchanged(),
            "Mask, culling, colliders, and deck follow; control unchanged: " + f.Where()
        );
        var output = f.Masks.Output(f.Group);
        Assert(
            output.Outstanding.Count == 2
                && !output.Settled
                && output.Error == null
                && f.Terrain.PendingTiles.Contains("4,0")
                && f.Terrain.PendingTiles.Contains("5,0"),
            "Terrain at old and new place is outstanding"
        );
        Assert(
            f.Masks.Output(f.Other).Outstanding.Count == 0 && f.Masks.Output(f.Other).Completed.Count == 0,
            "Control has no terrain output"
        );
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        Assert(
            f.Masks.Output(f.Group).Settled && f.Masks.Output(f.Group).Completed.Count == 2,
            "Rebuilt tiles complete both writes"
        );
        var rebuilds = f.Terrain.Rebuilds;
        Assert(
            f.Engine.Apply(doc).Outcomes["move-bridge"].Applied
                && f.RegisteredOnceAt(Far, 130)
                && f.Terrain.Rebuilds == rebuilds
                && f.Masks.Output(f.Group).Settled,
            "Repeated application leaves registration alone and starts no terrain output"
        );
        var shifted = new Span();
        shifted.World.Origin = 1010;
        Assert(
            shifted.Engine.Apply(doc).Outcomes["move-bridge"].Applied
                && shifted.RegisteredOnceAt(Far, 130)
                && TestAssert.Near(shifted.Culls(), Far),
            "Load at another origin reaches same placement and registration"
        );
    }

    static void PartMoveLeavesTheMaskOfTheRoot()
    {
        var f = new Span();
        Assert(
            f.Engine.Apply(Doc(PartMod("move-deck", GovBridge + "/Deck", new[] { 2120.0, 525, 310 })))
                .Outcomes["move-deck"]
                .Applied
                && Close(f.At(f.Deck), new[] { 2120.0, 525, 310 })
                && Close(f.At(f.Group), Serialized)
                && f.Terrain.Rebuilds == 0
                && f.RegisteredOnceAt(Serialized, 90)
                && f.Masks.Output(f.Deck).Outstanding.Count == 0
                && f.Masks.Output(f.Group).Outstanding.Count == 0,
            "Deck moves alone without touching root's mask or terrain"
        );
    }

    static void DisabledMaskStaysUnregistered()
    {
        var f = new Span(Whittier, maskEnabled: false);
        Assert(f.Mask.Keys.Count == 0 && f.Terrain.Store.Count == 1, "Disabled mask holds no registration");
        Assert(
            f.Engine.Apply(Doc(GroupMod("move-bridge", Far, path: Whittier))).Outcomes["move-bridge"].Applied
                && Close(f.At(f.Group), Far)
                && TestAssert.Near(f.Culls(), Far)
                && f.Mask.Keys.Count == 0
                && f.Terrain.Store.Count == 1
                && f.Terrain.Rebuilds == 0
                && f.Masks.Output(f.Group).Outstanding.Count == 0,
            "Bridge moves with disabled mask unregistered and no terrain output"
        );
        Assert(
            new PatchEngine(f.Scene())
                .Apply(Doc(GroupMod("hide", active: false, path: Whittier)))
                .Outcomes["hide"]
                .Applied
                && !f.Group.Active
                && f.Culls() == null
                && f.Mask.Keys.Count == 0
                && f.Masks.Output(f.Group).Outstanding.Count == 0,
            "Disable applies without terrain output"
        );
        Assert(
            new PatchEngine(f.Scene())
                .Apply(Doc(GroupMod("show", active: true, path: Whittier)))
                .Outcomes["show"]
                .Applied
                && f.Group.Active
                && TestAssert.Near(f.Culls(), Far)
                && f.Mask.Keys.Count == 0
                && f.Terrain.Store.Count == 1
                && f.Terrain.Rebuilds == 0
                && f.Masks.Output(f.Group).Outstanding.Count == 0
                && f.Masks.Output(f.Group).Completed.Count == 0,
            "Enable applies with disabled mask still unregistered"
        );
    }

    static void FlatteningMaskMovesWithTheBridge()
    {
        var f = new Span(OldHomeTown, flattens: true);
        Assert(
            f.Engine.Apply(Doc(GroupMod("move-bridge", Far, path: OldHomeTown))).Outcomes["move-bridge"].Applied
                && f.RegisteredOnceAt(Far, 90)
                && f.Masks.Output(f.Group).Outstanding.Count == 2,
            "Move carries flattening mask and tracks both places"
        );
        var s = new Span(OldHomeTown, flattens: true);
        var store = new Store();
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(s.Engine, mapEditor, store);
        mapEditor.Session = session;
        var id = new TargetIdentity(SceneName, OldHomeTown, SceneObjects.ComponentType, SceneObjects.Structure);
        Assert(
            session.Edit(id, new Placement(Far, Upright), null).Applied
                && s.RegisteredOnceAt(Far, 90)
                && mapEditor.IsDirty
                && mapEditor.CanUndo,
            "Move applies in editing"
        );
        mapEditor.Undo();
        Assert(s.RegisteredOnceAt(Serialized, 90) && !mapEditor.IsDirty, "Undo returns bridge and mask");
        Assert(
            session.Edit(id, null, false).Applied && !s.Group.Active && s.Mask.Keys.Count == 0,
            "Disable releases flattening mask"
        );
        mapEditor.Undo();
        Assert(s.Group.Active && s.RegisteredOnceAt(Serialized, 90), "Undo enables it with mask registered once");
    }

    static void ActivityReleasesAndRegistersTheMask()
    {
        var f = new Span();
        Assert(
            f.Engine.Apply(Doc(GroupMod("hide", active: false))).Outcomes["hide"].Applied
                && !f.Group.Active
                && f.Mask.Keys.Count == 0
                && f.Terrain.Store.Count == 1
                && f.Culls() == null
                && f.Masks.Output(f.Group).Outstanding.Count == 1,
            "Disabled bridge releases mask and culling sphere and tracks terrain"
        );
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        Assert(
            new PatchEngine(f.Scene()).Apply(Doc(GroupMod("hide", Near, false))).Outcomes["hide"].Applied
                && f.Mask.Keys.Count == 0
                && f.Masks.Output(f.Group).Settled,
            "Disabled bridge moves without registering"
        );
        Assert(
            new PatchEngine(f.Scene()).Apply(Doc(GroupMod("show", active: true))).Outcomes["show"].Applied
                && f.RegisteredOnceAt(Near, 90)
                && TestAssert.Near(f.Culls(), Near)
                && f.ControlUnchanged(),
            "Enable registers mask and culling sphere once"
        );
    }

    static void FailuresRestorePlacementMaskAndCulling()
    {
        var refused = new Span();
        var store = new Store();
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(refused.Engine, mapEditor, store);
        mapEditor.Session = session;
        refused.World.Refused = Refusal.Custom("The group's scene is not loaded");
        var edit = session.Edit(BridgeId, new Placement(Far, Upright), null);
        Assert(
            !edit.Applied
                && edit.Failure == FailureKind.Refused
                && refused.World.Mutations == 0
                && store.Patch == null
                && !mapEditor.IsDirty
                && refused.RegisteredOnceAt(Serialized, 90)
                && TestAssert.Near(refused.Culls(), Serialized)
                && refused.Terrain.Rebuilds == 0,
            "Preflight refusal leaves scene and file unchanged"
        );

        foreach (
            var (name, setup, yaw, verify) in new (string, Action<Span>, double, Action<Span>)[]
            {
                (
                    "post-placement throw",
                    s => s.World.ThrowAfterPlacement = true,
                    40,
                    s => Assert(s.Group.Active && s.CollidersFollow(), "Activity and colliders restored")
                ),
                (
                    "failed mask rebuild",
                    s => s.Terrain.FailRebuildCount = 1,
                    40,
                    s =>
                        Assert(
                            s.Masks.Output(s.Group).Settled
                                && s.Terrain.Store.Count == 2
                                && s.Engine.Apply(Doc(GroupMod("later", Far))).Outcomes["later"].Applied
                                && s.RegisteredOnceAt(Far, 90),
                            "Next edit applies"
                        )
                ),
                (
                    "detached collider",
                    s => s.World.DetachCollider = true,
                    0,
                    s => Assert(s.CollidersFollow() && s.Terrain.Rebuilds == 0, "Colliders restored before rebuild")
                ),
            }
        )
        {
            var s = new Span();
            setup(s);
            var outcome = s
                .Engine.Apply(
                    Doc(GroupMod("move-bridge", Far, name == "post-placement throw" ? false : (bool?)null, yaw))
                )
                .Outcomes["move-bridge"];
            Assert(
                !outcome.Applied
                    && outcome.Failure == FailureKind.Restored
                    && Close(s.At(s.Group), Serialized)
                    && s.RegisteredOnceAt(Serialized, 90)
                    && TestAssert.Near(s.Culls(), Serialized),
                name + ": restored"
            );
            verify(s);
        }

        foreach (
            var (name, setup, reset) in new (string, Action<Span>, Action<Span>)[]
            {
                (
                    "detached collider",
                    s => s.World.DetachCollider = s.World.KeepColliderDetached = true,
                    s => s.World.KeepColliderDetached = false
                ),
                (
                    "second mask rebuild failure",
                    s =>
                    {
                        s.Terrain.Add(
                            new FakeMask
                            {
                                Id = "second",
                                Holder = "Deck",
                                Group = s.Group,
                                On = s.Deck,
                            }
                        );
                        s.Terrain.FailAfterRebuilds = s.Terrain.Rebuilds + 1;
                    },
                    s => s.Terrain.FailAfterRebuilds = -1
                ),
            }
        )
        {
            var s = new Span();
            setup(s);
            var outcome = s.Engine.Apply(Doc(GroupMod("move-bridge", Far))).Outcomes["move-bridge"];
            Assert(!outcome.Applied && outcome.Failure == FailureKind.IncompleteCleanup, name + ": incomplete cleanup");
            reset(s);
            var mutations = s.World.Mutations;
            var retry = s.Engine.Apply(Doc(GroupMod("again", Near))).Outcomes["again"];
            Assert(
                !retry.Applied && retry.Failure == FailureKind.Blocked && s.World.Mutations == mutations,
                name + ": retry blocked"
            );
            Assert(
                s.Engine.Apply(Doc(GroupMod("control", new[] { 2310.0, 520, 900 }, path: Control)))
                    .Outcomes["control"]
                    .Applied,
                name + ": other bridge still editable"
            );
        }
    }

    static void TerrainWriteFailureIsIdentifiableAndRetryable()
    {
        var f = new Span();
        var store = new Store();
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store);
        mapEditor.Session = session;
        Assert(session.Edit(BridgeId, new Placement(Far, Upright), null).Applied, "Bridge move applies");
        f.Terrain.PendingTiles.Remove("5,0");
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        f.Terrain.Clock = TerrainOutput.Timeout + 1;
        f.Masks.Poll();
        var output = session.Output(BridgeId);
        Assert(
            output.Error != null && output.Completed.Count == 1 && output.Outstanding.Count == 1 && !output.Settled,
            "Failed write names completed and outstanding writes"
        );
        Assert(
            f.Masks.Failures.Count() == 1
                && Close(f.At(f.Group), Far)
                && f.RegisteredOnceAt(Far, 90)
                && TestAssert.Near(f.Culls(), Far),
            "Edit, culling, and registration are kept"
        );
        Assert(
            mapEditor.Save() == null && !session.Output(BridgeId).Settled,
            "Save does not report terrain output complete"
        );
        Assert(
            session.RetryOutput(BridgeId).Applied
                && session.RetryOutput(BridgeId).Applied
                && f.Terrain.Invalidated.SequenceEqual(RetriedTiles)
                && session.Output(BridgeId).Error == null
                && !session.Output(BridgeId).Settled
                && f.RegisteredOnceAt(Far, 90),
            "Retry requests only outstanding write"
        );
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        Assert(
            session.Output(BridgeId).Settled
                && session.Output(BridgeId).Completed.Count == 2
                && !f.Masks.Failures.Any()
                && !session.RetryOutput(BridgeId).Applied,
            "Retried write completes"
        );
    }

    static void EditingHistorySaveAndReload()
    {
        var f = new Span();
        var store = new Store();
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store);
        mapEditor.Session = session;
        Assert(
            session.Edit(BridgeId, new Placement(Far, Turn.Yaw(40)), null).Applied
                && f.RegisteredOnceAt(Far, 130)
                && TestAssert.Near(f.Culls(), Far),
            "Bridge move carries mask and culling"
        );
        mapEditor.Undo();
        Assert(
            Close(f.At(f.Group), Serialized)
                && f.RegisteredOnceAt(Serialized, 90)
                && TestAssert.Near(f.Culls(), Serialized)
                && f.CollidersFollow(),
            "Undo returns bridge, mask, and culling"
        );
        mapEditor.Redo();
        Assert(
            Close(f.At(f.Group), Far)
                && f.RegisteredOnceAt(Far, 130)
                && session.Output(BridgeId).Outstanding.Count == 2,
            "Redo tracks terrain at both places"
        );
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        Assert(session.Output(BridgeId).Settled, "Terrain output completes");
        var held = new[] { 2720.0, 527, 350 };
        Assert(session.Edit(DeckId, new Placement(held, Upright), null).Applied, "Deck takes placement");
        var removed = session.Remove(BridgeId);
        var inBridge = Turn.Rotate(
            Turn.Inverse(Turn.Yaw(40)),
            new[] { held[0] - Far[0], held[1] - Far[1], held[2] - Far[2] }
        );
        var deckHome = new[] { Serialized[0] + inBridge[0], Serialized[1] + inBridge[1], Serialized[2] + inBridge[2] };
        Assert(
            removed.Applied
                && Close(f.At(f.Group), Serialized)
                && f.RegisteredOnceAt(Serialized, 90)
                && TestAssert.Near(f.Culls(), Serialized)
                && Close(f.At(f.Deck), deckHome)
                && session.Output(BridgeId).Outstanding.Count == 2,
            "Remove restores bridge, mask, and culling and keeps deck relative"
        );
        f.Terrain.BuildTiles();
        f.Masks.Poll();
        mapEditor.Undo();
        Assert(
            Close(f.At(f.Group), Far) && f.RegisteredOnceAt(Far, 130) && Close(f.At(f.Deck), held),
            "Undo of removal moves bridge and mask again"
        );
        Assert(mapEditor.Save() == null, "Save succeeds");
        var fresh = new Span();
        Assert(
            fresh.Engine.Apply(NotNull(store.Patch)).Outcomes.Values.All(o => o.Applied)
                && fresh.RegisteredOnceAt(Far, 130)
                && TestAssert.Near(fresh.Culls(), Far)
                && Close(fresh.At(fresh.Deck), held)
                && fresh.Group.Cullers.Count == 1
                && fresh.Group.Colliders.Count == 3
                && fresh.ControlUnchanged(),
            "Reload reproduces move with one registration"
        );
        Assert(
            fresh.Engine.Apply(NotNull(store.Patch)).Outcomes.Values.All(o => o.Applied)
                && fresh.RegisteredOnceAt(Far, 130),
            "Applying again adds no registration"
        );
    }
}
