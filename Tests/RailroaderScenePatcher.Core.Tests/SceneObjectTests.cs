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
using RailroaderScenePatcher.Core.Scene;

static class SceneObjectTests
{
    const string Scene = "BushnellWhittier-MapManager",
        HousePath = "World/Large Scenery/Bryson/Bryson House Track";
    static readonly double[] DefaultTurn = { 0, 0.130526, 0, 0.991445 };
    static readonly string[] AnimatorOnly = { "UnityEngine.Animator" };
    static readonly string[] LightOnly = { "UnityEngine.Light" };

    static string Group(string id, double x = 1110, string path = HousePath, string extra = "") =>
        SceneMod(
            id,
            Scene,
            path,
            "UnityEngine.Transform",
            SceneObjects.Structure,
            new[] { x, 10, 20 },
            DefaultTurn,
            extra: extra
        );

    static (FakeGroupWorld world, FakeGroup group, SceneObjects scene) Setup()
    {
        var world = new FakeGroupWorld();
        var group = new FakeGroup();
        world.Objects[HousePath] = new List<object> { group };
        var scene = new SceneObjects(world);
        world.SetActive(group, true);
        world.Mutations = 0;
        return (world, group, scene);
    }

    static double[] Offsets(FakeGroup group) => group.Parts.SelectMany(p => p.Offset).ToArray();

    static bool[] Activity(FakeGroup group) => group.Parts.Select(p => p.Active).ToArray();

    static SceneObjectVerdict? At(IReadOnlyList<SceneObjectVerdict> verdicts, string path) =>
        verdicts.SingleOrDefault(v => v.Path == path);

    static readonly TargetIdentity Identity = new TargetIdentity(
        Scene,
        HousePath,
        SceneObjects.ComponentType,
        SceneObjects.Structure
    );

    public static void Run()
    {
        ListsSimpleTopObjects();
        GroupMembershipUsesMapPlacements();
        APartModObjectDirectlyBelowLargeSceneryIsATopObject();
        LeavesOutGroupsThatHoldAnExcludedKind();
        CoverageRulesKeepObjectsOut();
        NativeObjectsStayOutRegardlessOfNames();
        WorldChildrenUnderARuleStayOut();
        BridgeScopeFollowsConstructionTargets();
        ARailBridgeIsRecognisedByTheTrackItCarries();
        CrossingContainersHoldTheirChildren();
        GroupMoveMovesTheWholeGroup();
        EnabledChangesOnlyTheRoot();
        UnmatchedAndAmbiguousPathsFailBeforeMutation();
        RepeatedApplicationAccumulatesNoOffset();
        FailureAfterMutationRestoresTheGroup();
        SpanScopeFollowsProvenance();
        EffectsGiveNoPresence();
        ListingDoesNotFollowTheCamera();
        AnimatedDrivenAndPileExclusionRulesHold();
        Console.WriteLine(
            "PASS: scene object with child objects rule, coverage rules, group placement and activity, refusal, restoration and scene patch editing"
        );
    }

    static void GroupMembershipUsesMapPlacements()
    {
        const string span = "Track.TrackSpan";
        foreach (
            var row in new[]
            {
                (
                    Name: "largest set rather than first",
                    X: new[] { -340.0, 0, 275, 290 },
                    Staying: -1,
                    OtherRoot: -1,
                    Members: new[] { 1, 2, 3 }
                ),
                (
                    Name: "first equal set in hierarchy order",
                    X: new[] { 600.0, 300, 0 },
                    Staying: -1,
                    OtherRoot: -1,
                    Members: new[] { 0, 1 }
                ),
                (
                    Name: "exact group range",
                    X: new[] { 0.0, 373, 800, 900 },
                    Staying: -1,
                    OtherRoot: -1,
                    Members: new[] { 0, 1 }
                ),
                (
                    Name: "nearby object under another root",
                    X: new[] { 0.0, 30, 600, 50 },
                    Staying: -1,
                    OtherRoot: 3,
                    Members: new[] { 0, 1 }
                ),
                (
                    Name: "detection span stays at track",
                    X: new[] { 0.0, 300, 600, 660 },
                    Staying: 3,
                    OtherRoot: -1,
                    Members: new[] { 0, 1 }
                ),
                (
                    Name: "no pair within range",
                    X: new[] { 0.0, 374, 750 },
                    Staying: -1,
                    OtherRoot: -1,
                    Members: new[] { 0 }
                ),
            }
        )
        {
            var parts = row.X.Select((_, i) => new Node("Part " + (row.X.Length - i)).Solid()).ToArray();
            if (row.Staying >= 0)
                parts[row.Staying].With(span).Family();
            var root = new Node("Root", parts.Where((_, i) => i != row.OtherRoot).ToArray()).Solid();
            var other =
                row.OtherRoot == -1 ? new Node("Other").Solid() : new Node("Other", parts[row.OtherRoot]).Solid();
            var positions = parts
                .Select((p, i) => (p, at: new[] { row.X[i], 0, 0 }))
                .ToDictionary(p => (IHierarchyNode)p.p, p => p.at);
            var listed = SceneObjectRules.Parts(
                SceneObjectRules.Classify(new Node("World", new Node("Structures", root, other))),
                p => positions.TryGetValue(p, out var at) ? at : null
            );
            var members = listed
                .Where(v => v.GroupPath == "World/Structures/Root" && v.Disposition == PartDisposition.Part)
                .Select(v => Array.IndexOf(parts, v.Node))
                .ToArray();
            Assert(
                members.SequenceEqual(row.Members)
                    && parts
                        .Where((_, i) => i != row.Staying)
                        .All(p => listed.Any(v => ReferenceEquals(v.Node, p) && v.Disposition == PartDisposition.Part)),
                row.Name
            );
        }
    }

    static void ARailBridgeIsRecognisedByTheTrackItCarries()
    {
        foreach (
            var (name, spans, rootComponents, cue, kind) in new (
                string Name,
                int Spans,
                string[] RootComponents,
                string Cue,
                BridgeKind Kind
            )[]
            {
                ("five spans carry track", 5, new[] { "UnityEngine.BoxCollider" }, "carries track", BridgeKind.Rail),
                ("six spans carry track", 6, new[] { "UnityEngine.BoxCollider" }, "carries track", BridgeKind.Rail),
                (
                    "a culler on the root, carries track",
                    5,
                    new[] { "UnityEngine.BoxCollider", SceneObjectRules.RendererCuller },
                    "carries track",
                    BridgeKind.Rail
                ),
                (
                    "five spans away from track",
                    5,
                    new[] { "UnityEngine.BoxCollider" },
                    "away from track",
                    BridgeKind.None
                ),
            }
        )
        {
            var deck = new Node(
                "Unlabelled deck",
                Enumerable
                    .Range(1, spans)
                    .Select(i => new Node("Span " + i).Solid())
                    .Append(new Node("End", new Node("Floor").Solid(), new Node("Side").Solid()))
                    .ToArray()
            )
                .Solid()
                .With(rootComponents);
            var evidence = new TestEvidence();
            evidence.Give(deck, cue, 0, 0);
            var verdicts = SceneObjectRules.Classify(new Node("World", Node.Scenery(deck)), evidence);
            var bridge = verdicts.Single();
            Assert(
                ReferenceEquals(bridge.Node, deck)
                    && bridge.Disposition == GroupDisposition.Group
                    && bridge.Bridge == kind
                    && (bridge.Kind == SceneObjectCategories.RailBridges) == (kind == BridgeKind.Rail),
                name + ": bridge kind " + bridge.Bridge + ", category " + bridge.Category + " / " + bridge.Kind
            );
            var parts = SceneObjectRules.Parts(verdicts).Where(p => p.Disposition == PartDisposition.Part).ToArray();
            Assert(
                parts.Length == spans + 3 && parts.All(p => p.GroupPath == bridge.Path),
                name + ": every span, the end and its two models are parts of the group"
            );
        }
    }

    static void NativeObjectsStayOutRegardlessOfNames()
    {
        var types = new[]
        {
            "Game.MapObjectActivation",
            "Track.TurntableController",
            "Track.TrackObjectManager",
            "Track.TrackRebuilder",
            "Track.TrackLodController",
            "Track.SwitchStand",
            "Track.SwitchPointRails",
            "Track.Signals.SignalStorage",
            "Track.Signals.CTCSwitchMonitor",
            "Track.Signals.CTCPanelController",
            "Track.Signals.CTCSignalModelController",
            "Cameras.StationaryCameraController",
            "Game.Progression.MapFeature",
            "Game.Progression.SetupDescriptor",
            "Model.Ops.OpsController",
            "Map.Runtime.MapManager",
            "RollingStock.BuilderPhotoController",
            "UI.Map.MapLabel",
        };
        foreach (var name in new[] { "CTC", "Renamed", "Depot" })
        foreach (var type in types)
        {
            var part = new Node("Part").Solid();
            var holder = new Node(name, part).With(type);
            var verdicts = SceneObjectRules.Classify(new Node("Renamed world", holder));
            Assert(
                !SceneObjectRules.InScope(holder)
                    && !SceneObjectRules.InScope(part)
                    && verdicts.Count == 1
                    && verdicts[0].Disposition == GroupDisposition.NotListed,
                type
            );
        }
        var marker = new Node("Renamed placement").With(SceneObjectRules.Marker);
        _ = new Node("Renamed setup", marker).With(SceneObjectRules.SetupDescriptor).Children;
        Assert(
            SceneObjectRules.InScope(marker, starterPlacement: true) && !SceneObjectRules.InScope(marker),
            "Setup marker scope"
        );
        Assert(
            SceneObjectRules
                .Classify(new Node("Renamed world", new Node("CTC", new Node("MapManager").Solid())))
                .Single()
                .Disposition == GroupDisposition.Group,
            "Former root names do not exclude scenery"
        );
        foreach (var directional in new[] { true, false })
        {
            var light = new Node("Renamed light") { DirectionalLight = directional }.With("UnityEngine.Light");
            Assert(SceneObjectRules.InScope(light) != directional, "Directional light only");
        }
        var model = new Node("Mesh").Solid();
        var milepost = new Node("Renamed milepost", model).With(SceneObjectRules.Milepost);
        _ = milepost.Children;
        Assert(SceneObjectRules.InScope(milepost) && !SceneObjectRules.InScope(model), "Milepost stays one object");
        var shed = new Node(
            "Shed",
            new Node("Renamed prop").With(SceneObjectRules.MapObject).Solid(),
            new Node("Roof").Solid()
        );
        var places = Node.Scenery(new Node("Renamed town", shed));
        places.Name = "Renamed scenery";
        var group = SceneObjectRules.Classify(new Node("Renamed world", places)).Single();
        Assert(
            group.Node == shed && group.Disposition == GroupDisposition.InspectionOnly && group.Reason != null,
            "Group with native object is inspection only"
        );
    }

    static void WorldChildrenUnderARuleStayOut()
    {
        var rows = new (string Name, Func<Node, Node> Shape, bool Excluded)[]
        {
            (
                "Not saved",
                node =>
                {
                    node.Serialized = false;
                    return node;
                },
                true
            ),
            ("Telegraph poles", node => node.With("TelegraphPoles.TelegraphPoleManager"), true),
            ("Track objects", node => node.With("Track.TrackObjectManager"), true),
            ("Map loader", node => node.With("Game.MapLoader"), true),
            ("Terrain", node => node.With("Map.Runtime.MapManager"), true),
            ("Map labels", node => node.With("UI.Map.MapLabel"), true),
            ("Structures", node => node, false),
        };
        var categories = rows.Select(row =>
                row.Shape(
                    new Node(row.Name, new Node("Shed " + row.Name).Solid(), new Node("Barn " + row.Name).Solid())
                )
            )
            .ToArray();
        var verdicts = SceneObjectRules.Classify(new Node("World", categories));
        for (var i = 0; i < rows.Length; i++)
        {
            var below = verdicts
                .Where(v => v.Path.StartsWith("World/" + rows[i].Name, StringComparison.Ordinal))
                .ToArray();
            Assert(
                below.Length != 0
                    && (
                        rows[i].Excluded
                            ? below.All(v => v.Disposition == GroupDisposition.NotListed)
                            : below.All(v => v.Disposition == GroupDisposition.Group)
                    ),
                "World child rule: " + rows[i].Name
            );
        }
    }

    static void SpanScopeFollowsProvenance()
    {
        foreach (
            var (a, b, c, listed) in new[]
            {
                (false, false, false, false),
                (true, false, false, true),
                (false, true, false, true),
                (false, false, true, true),
            }
        )
            Assert(SceneObjectRules.SpanListed(a, b, c) == listed, "Runtime span stays out; crossings keep spans");
    }

    static void BridgeScopeFollowsConstructionTargets()
    {
        foreach (
            var (name, shape, listed) in new[]
            {
                ("Bridge", "separate", true),
                ("Renamed", "separate", true),
                ("Bridge", "no-collider", false),
                ("Bridge", "no-culler", false),
                ("Bridge", "no-targets", false),
                ("Bridge", "unrelated-target", false),
                ("Bridge", "on-bridge", false),
            }
        )
        {
            var deck = new Node("Renamed deck") { Collider = shape != "no-collider" };
            var root = new Node(name, deck);
            if (shape != "no-culler")
                root.With(SceneObjectRules.RendererCuller);
            var control = shape == "on-bridge" ? root : new Node("Renamed controller");
            control.With(SceneObjectRules.ConstructionController);
            control.ConstructionTargets =
                shape == "no-targets" ? Array.Empty<Node>()
                : shape == "unrelated-target" ? new[] { deck, new Node("Unrelated") }
                : new[] { deck };
            _ = root.Children;
            Assert(
                ReferenceEquals(SceneObjectRules.ControlledBridge(control), listed ? root : null),
                "Bridge scope for " + shape
            );
        }
    }

    static void ListingDoesNotFollowTheCamera()
    {
        Node Paperboard(bool near)
        {
            Node Pile(string name)
            {
                var pile = new Node(name).With("Scenery.Pile");
                if (near)
                {
                    var collider = new Node("Pile Collider").With("UnityEngine.MeshCollider").Solid();
                    collider.Serialized = false;
                    pile.Kids.Add(collider);
                }
                return pile;
            }
            return new Node(
                "World",
                Node.Scenery(
                    new Node(
                        "Sylva",
                        new Node("Sylva Paperboard", Pile("Pile"), Pile("Pile (1)")).With(
                            "Scenery.BulkIndustryStorageSynchronizer"
                        )
                    )
                )
            );
        }
        SceneObjectVerdict Verdict(bool near) =>
            NotNull(At(SceneObjectRules.Classify(Paperboard(near)), "World/Large Scenery/Sylva/Sylva Paperboard"));
        Assert(
            Verdict(false).Disposition == GroupDisposition.Group
                && Verdict(true).Disposition == Verdict(false).Disposition
                && Verdict(true).Reason == Verdict(false).Reason,
            "Pile collider created near camera does not alter verdict"
        );
        var runtime = new Node("Spawned Marker").With("Track.TrackMarker").Solid();
        runtime.Serialized = false;
        var shed = NotNull(
            At(
                SceneObjectRules.Classify(
                    new Node(
                        "World",
                        Node.Scenery(new Node("Town", new Node("Shed", new Node("Wall").Solid(), runtime)))
                    )
                ),
                "World/Large Scenery/Town/Shed"
            )
        );
        Assert(shed.Disposition == GroupDisposition.Group, "Runtime child does not make group inspection only");
    }

    static void EffectsGiveNoPresence()
    {
        foreach (
            var (type, r, c, l, expected) in new[]
            {
                ("UnityEngine.Transform", false, false, false, false),
                ("UnityEngine.VFX.VisualEffect", false, false, false, false),
                ("UnityEngine.VFX.VFXRenderer", true, false, false, false),
                ("Effects.ClockDrivenVisualEffect", false, false, false, false),
                ("UnityEngine.ParticleSystemRenderer", true, false, false, false),
                ("UnityEngine.MeshRenderer", true, false, false, true),
                ("UnityEngine.SkinnedMeshRenderer", true, false, false, true),
                ("UnityEngine.BoxCollider", false, true, false, true),
                ("UnityEngine.Light", false, false, true, true),
            }
        )
            Assert(SceneObjectRules.GivesPresence(type, r, c, l) == expected, type);
    }

    static void RepeatedApplicationAccumulatesNoOffset()
    {
        var (world, group, scene) = Setup();
        var offsets = Offsets(group);
        var engine = new PatchEngine(scene);
        engine.Apply(Doc(Group("move-house")));
        Assert(
            engine.Apply(Doc(Group("move-house"))).Outcomes["move-house"].Applied
                && group.Position.SequenceEqual(new[] { 110.0, 10, 20 })
                && Offsets(group).SequenceEqual(offsets),
            "Repeated apply keeps placement"
        );
        world.Origin = 1010;
        Assert(
            new PatchEngine(scene).Apply(Doc(Group("move-house"))).Outcomes["move-house"].Applied
                && group.Position[0] == 100,
            "Changed origin reaches same map placement"
        );
    }

    static void FailureAfterMutationRestoresTheGroup()
    {
        foreach (
            var (inject, extra) in new (Action<FakeGroupWorld>, string)[]
            {
                (w => w.SkipCullingRefresh = true, ""),
                (w => w.LeavePartBehind = true, ",\"active\":false"),
            }
        )
        {
            var (world, group, scene) = Setup();
            var offsets = Offsets(group);
            inject(world);
            var outcome = new PatchEngine(scene).Apply(Doc(Group("move-house", extra: extra))).Outcomes["move-house"];
            Assert(
                !outcome.Applied
                    && outcome.Failure == FailureKind.Restored
                    && group.Position.SequenceEqual(new[] { 100.0, 10, 20 })
                    && group.Rotation[3] == 1
                    && group.Active
                    && Offsets(group).SequenceEqual(offsets)
                    && group.Cullers.All(c => c.Registered.SequenceEqual(new[] { 100.0, 10, 20 })),
                "Failure restores group"
            );
        }
    }

    static void GroupMoveMovesTheWholeGroup()
    {
        var (_, group, scene) = Setup();
        var offsets = Offsets(group);
        var activity = Activity(group);
        var result = new PatchEngine(scene).Apply(Doc(Group("move-house")));
        Assert(
            result.Error == null
                && result.Outcomes["move-house"].Applied
                && group.Position.SequenceEqual(new[] { 110.0, 10, 20 })
                && group.Rotation[1] == 0.130526
                && Offsets(group).SequenceEqual(offsets)
                && Activity(group).SequenceEqual(activity)
                && group.Cullers.All(c => c.Registered.SequenceEqual(new[] { 110.0, 10, 20 })),
            "Group, parts, and culling move"
        );
    }

    static void EnabledChangesOnlyTheRoot()
    {
        var (world, group, scene) = Setup();
        var activity = Activity(group);
        Assert(
            new PatchEngine(scene)
                .Apply(Doc(Group("disable-house", extra: ",\"active\":false")))
                .Outcomes["disable-house"]
                .Applied
                && !group.Active
                && Activity(group).SequenceEqual(activity)
                && group.Cullers.All(c => c.Registered == null)
                && group.RootCulling == false,
            "Disable affects root"
        );
        Assert(
            new PatchEngine(scene)
                .Apply(Doc(Group("enable-house", extra: ",\"active\":true")))
                .Outcomes["enable-house"]
                .Applied
                && group.Active
                && Activity(group).SequenceEqual(activity)
                && group.Cullers.All(c => c.Registered != null)
                && group.RootCulling == true,
            "Enable restores root"
        );
        world.KeepRootCulling = true;
        var stuck = new PatchEngine(scene).Apply(Doc(Group("stuck", extra: ",\"active\":false"))).Outcomes["stuck"];
        Assert(
            !stuck.Applied && stuck.Failure == FailureKind.Restored && group.Active && group.RootCulling == true,
            "Unpaused root culler restores"
        );
    }

    static void UnmatchedAndAmbiguousPathsFailBeforeMutation()
    {
        var (world, group, scene) = Setup();
        world.Objects["World/Large Scenery/Bryson/Twin"] = new List<object> { new FakeGroup(), new FakeGroup() };
        var result = new PatchEngine(scene).Apply(
            Doc(
                Group("missing", path: HousePath + "/Platform"),
                Group("twin", path: "World/Large Scenery/Bryson/Twin"),
                Group("move-house")
            )
        );
        Assert(
            !result.Outcomes["missing"].Applied
                && !result.Outcomes["twin"].Applied
                && result.Outcomes["twin"].ResolvedTarget == null
                && result.Outcomes["move-house"].Applied
                && world.Mutations == 1
                && group.Position[0] == 110,
            "Bad paths fail without blocking sibling"
        );
        Assert(
            !new PatchEngine(scene)
                .Apply(Doc(Group("transform-elsewhere").Replace("scene-object-v1", "bridge-colliders-v1")))
                .Outcomes["transform-elsewhere"]
                .Applied,
            "Other structure not resolved"
        );
    }

    static Node Pad() =>
        new Node("Crossing Pad").With("Track.TrackMarker", "Track.TrackCurveMeshBuilder").Solid().Family();

    static Node Whistle(string side) =>
        new Node("Whistle Sign " + side).With("Track.TrackMarker", "Track.TrackRelativePosition").Solid().Family();

    static Node Crossbuck(string name) =>
        new Node(name, new Node("LOD0").Solid(), new Node("LOD1").Solid()).With("Helpers.Culling.RendererCuller");

    static Node Unprotected(string name) =>
        new Node(
            name,
            Pad(),
            Whistle("E"),
            Whistle("W"),
            Crossbuck("Sign-Crossing0 (1)"),
            Crossbuck("Sign-Crossing0 (2)")
        );

    static void CrossingContainersHoldTheirChildren()
    {
        var setup = new Node("Grade Crossing Setup", new Node("Mast").Solid())
            .With("Track.Crossings.GradeCrossingController")
            .Family();
        var world = new Node(
            "World",
            new Node(
                "Roads Bryson",
                new Node(
                    "US19 Gov Island",
                    setup,
                    new Node("Concrete Road Bridge - 60m")
                        .With(SceneObjectRules.RendererCuller, "Map.Runtime.MaskComponents.RectangleMapMask")
                        .Solid()
                ),
                new Node(
                    "Old River Rd",
                    Unprotected("Crossing Unprotected"),
                    Unprotected("Crossing Unprotected"),
                    Unprotected("Crossing Unprotected")
                ),
                Unprotected("Crossing Unprotected (1)")
            ),
            Node.Scenery(new Node("Bryson", new Node("Station Yard", Pad(), new Node("Shed").Solid())))
        );
        var verdicts = SceneObjectRules.Classify(world);
        Assert(
            At(verdicts, "World/Roads Bryson/US19 Gov Island") == null
                && At(verdicts, "World/Roads Bryson/US19 Gov Island/Grade Crossing Setup")?.Disposition
                    == GroupDisposition.ExistingFamily,
            "Crossing container holds children"
        );
        Assert(
            At(verdicts, "World/Roads Bryson/US19 Gov Island/Concrete Road Bridge - 60m") is SceneObjectVerdict island
                && island.Disposition == GroupDisposition.Group
                && island.Bridge == BridgeKind.Road,
            "Road bridge in container listed"
        );
        var crossbucks = verdicts
            .Where(v =>
                v.Path.StartsWith("World/Roads Bryson/Old River Rd/", StringComparison.Ordinal) && v.Path.EndsWith(')')
            )
            .ToArray();
        Assert(
            At(verdicts, "World/Roads Bryson/Old River Rd") == null
                && crossbucks.Length == 6
                && crossbucks.All(v => v.Disposition == GroupDisposition.Group && v.Crossbuck),
            "Unprotected containers expose crossbucks"
        );
        var single = verdicts
            .Where(v => v.Path.StartsWith("World/Roads Bryson/Crossing Unprotected (1)/", StringComparison.Ordinal))
            .ToArray();
        Assert(
            single.Count(v => v.Disposition == GroupDisposition.ExistingFamily) == 3
                && single.Count(v => v.Crossbuck && v.Disposition == GroupDisposition.Group) == 2
                && At(verdicts, "World/Roads Bryson/Crossing Unprotected (1)") == null,
            "Pad/whistles keep families"
        );
        var yard = At(verdicts, "World/Large Scenery/Bryson/Station Yard");
        Assert(
            yard?.Disposition == GroupDisposition.InspectionOnly && yard.Reason != null,
            "Group holding pad is inspection only"
        );
    }

    static void CoverageRulesKeepObjectsOut()
    {
        var runtime = new Node("Spawned Car").Solid();
        runtime.Serialized = false;
        var world = new Node(
            "World",
            new Node(
                "Signs",
                new Node("Loc: Sylva Int").Solid().Family(),
                new Node("USGS Comment").With("Helpers.Comment")
            ),
            new Node("Roads Bryson", runtime, new Node("br-depot").With("Game.MapObjectActivation").Solid()),
            new Node(
                "Map Labels",
                new Node("Bryson").With("UI.Map.MapLabel").Solid(),
                new Node(
                    "Station Icons",
                    new Node("Icon").With("UI.Map.MapIcon", "UnityEngine.Canvas").Solid().Family()
                )
            ),
            new Node("Builder Photo Setup", new Node("Backdrop").Solid()).With(SceneObjectRules.PhotoController),
            new Node("Track", new Node("Segment Mesh").Solid()).With("Track.TrackObjectManager", "Game.MapLoader"),
            new Node("Telegraph Poles", new Node("Pole").Solid()).With("TelegraphPoles.TelegraphPoleManager")
        ).With(SceneObjectRules.WorldTransformer);
        var verdicts = SceneObjectRules.Classify(world);
        foreach (
            var (path, disposition) in new[]
            {
                ("World/Signs/Loc: Sylva Int", GroupDisposition.ExistingFamily),
                ("World/Signs/USGS Comment", GroupDisposition.NotListed),
                ("World/Roads Bryson/Spawned Car", GroupDisposition.NotListed),
                ("World/Roads Bryson/br-depot", GroupDisposition.NotListed),
                ("World/Map Labels/Bryson", GroupDisposition.NotListed),
                ("World/Builder Photo Setup/Backdrop", GroupDisposition.NotListed),
                ("World/Track/Segment Mesh", GroupDisposition.NotListed),
                ("World/Telegraph Poles/Pole", GroupDisposition.NotListed),
            }
        )
            Assert(
                At(verdicts, path) is SceneObjectVerdict v
                    && v.Disposition == disposition
                    && (disposition != GroupDisposition.NotListed || v.Reason != null),
                path
            );
        Assert(
            At(verdicts, "World/Map Labels/Station Icons") == null
                && At(verdicts, "World/Map Labels/Station Icons/Icon")?.Disposition == GroupDisposition.ExistingFamily,
            "Station icon keeps family"
        );
    }

    static void LeavesOutGroupsThatHoldAnExcludedKind()
    {
        foreach (
            var (name, component) in new[]
            {
                ("Bryson Depot", "Model.StationAgent"),
                ("Station Icons", "UI.Map.MapIcon"),
            }
        )
        {
            var world = new Node(
                "World",
                Node.Scenery(
                    new Node("Town", new Node(name, new Node("Part").With(component), new Node("Shell").Solid()))
                )
            );
            var verdict = At(SceneObjectRules.Classify(world), "World/Large Scenery/Town/" + name);
            Assert(verdict?.Disposition == GroupDisposition.InspectionOnly && verdict.Reason != null, name);
        }
        var signs = At(
            SceneObjectRules.Classify(
                new Node(
                    "World",
                    Node.Scenery(
                        new Node(
                            "Bryson",
                            new Node("Bryson Signs", new Node("Yard Limit").With("Track.TrackMarker").Solid().Family())
                        )
                    )
                )
            ),
            "World/Large Scenery/Bryson/Bryson Signs"
        );
        Assert(
            signs?.Disposition == GroupDisposition.Group && signs.Reason == null,
            "Group with track markers stays Group"
        );
        var girder = RailBridgeTests.PlateGirderBridge();
        var rails = new TestEvidence();
        rails.Give(girder, "carries track", 0, 0);
        var verdicts = SceneObjectRules.Classify(
            new Node(
                "World",
                Node.Scenery(
                    new Node(
                        "Almond Bridge",
                        new Node("Abutments", new Node("Abutment").Solid()),
                        new Node("Steel", new Node("Girder").Solid())
                    ).With("Helpers.SimpleCuller", "Game.Mow.TrackConstructionScenery"),
                    girder,
                    new Node(
                        "Bryson",
                        new Node("Bridge 1", new Node("Deck").Solid()).With(
                            "Helpers.Culling.RendererCuller",
                            "Game.Mow.TrackConstructionScenery"
                        )
                    ),
                    new Node(
                        "Almond",
                        new Node("Almond Road Bridge", new Node("Deck").Solid()).With(
                            "Map.Runtime.MaskComponents.RectangleMapMask",
                            "Helpers.Culling.RendererCuller"
                        )
                    )
                ),
                new Node(
                    "Roads Sylva",
                    new Node("Sylva Road Bridge 20m", new Node("Deck").Solid()).With(
                        "Map.Runtime.MaskComponents.RectangleMapMask",
                        "Helpers.Culling.RendererCuller"
                    )
                ),
                new Node(
                    "POIs",
                    new Node("Alarka").With("Character.SpawnPoint"),
                    new Node("Bryson").With("Character.SpawnPoint")
                ),
                new Node(
                    "Map Labels",
                    new Node(
                        "Station Icons",
                        new Node("Bryson")
                            .With(
                                "UI.Map.MapIcon",
                                "UnityEngine.Canvas",
                                "UnityEngine.UI.Image",
                                "UnityEngine.BoxCollider"
                            )
                            .Solid()
                            .Family()
                    )
                )
            ).With(SceneObjectRules.WorldTransformer),
            rails
        );
        foreach (
            var path in new[]
            {
                "World/Large Scenery/Almond Bridge",
                RailBridgeTests.Girder,
                "World/Large Scenery/Bryson/Bridge 1",
            }
        )
            Assert(
                At(verdicts, path)?.Disposition == GroupDisposition.Group
                    && NotNull(At(verdicts, path)).Bridge == BridgeKind.Rail,
                path
            );
        foreach (
            var path in new[]
            {
                "World/Large Scenery/Almond/Almond Road Bridge",
                "World/Roads Sylva/Sylva Road Bridge 20m",
            }
        )
            Assert(
                At(verdicts, path)?.Disposition == GroupDisposition.Group
                    && NotNull(At(verdicts, path)).Bridge == BridgeKind.Road,
                path
            );
        foreach (var path in new[] { "World/POIs/Alarka", "World/POIs/Bryson" })
            Assert(
                At(verdicts, path)?.Disposition == GroupDisposition.NotListed
                    && NotNull(At(verdicts, path)).Reason != null,
                path
            );
        Assert(
            At(verdicts, "World/Map Labels/Station Icons") == null
                && At(verdicts, "World/Map Labels/Station Icons/Bryson")?.Disposition
                    == GroupDisposition.ExistingFamily,
            "Station icons keep family"
        );
    }

    static void APartModObjectDirectlyBelowLargeSceneryIsATopObject()
    {
        var made = ModObjects.Path("World/Large Scenery/Deck", "author/pack", "mod-object-deck");
        var verdicts = SceneObjectRules.Classify(
            new Node(
                "World",
                Node.Scenery(
                    new Node("Almond Bridge", new Node("Deck", new Node("Mesh").Solid())).Solid(),
                    new Node(ModObjects.NameOf(made), new Node("Mesh").Solid()) { PatcherOwned = true }
                )
            )
        );
        Assert(
            At(verdicts, "World/Large Scenery/Almond Bridge")?.Disposition == GroupDisposition.Group
                && At(verdicts, made)?.Disposition == GroupDisposition.Group
                && At(verdicts, made + "/Mesh") == null,
            "Mod object is top group"
        );
    }

    static void ListsSimpleTopObjects()
    {
        var verdicts = SceneObjectRules.Classify(
            new Node(
                "World",
                Node.Scenery(new Node("Bryson", new Node("Bryson House Track", new Node("Platform").Solid()))),
                new Node("Roads Barkers", new Node("1932 Chevy Truck LP").Solid())
            )
        );
        Assert(
            At(verdicts, "World/Large Scenery/Bryson/Bryson House Track")?.Disposition == GroupDisposition.Group
                && At(verdicts, "World/Roads Barkers/1932 Chevy Truck LP")?.Disposition == GroupDisposition.Group
                && At(verdicts, "World/Large Scenery/Bryson") == null
                && At(verdicts, "World/Large Scenery/Bryson/Bryson House Track/Platform") == null
                && At(verdicts, "World/Large Scenery") == null,
            "Only top scene objects listed"
        );
    }

    static void AnimatedDrivenAndPileExclusionRulesHold()
    {
        const string animator = "RollingStock.Controls.KeyValueBoolAnimator",
            toggle = "RollingStock.Controls.KeyValuePickableToggle",
            lantern = "Effects.LanternController",
            sync = "Scenery.BulkIndustryStorageSynchronizer";
        Assert(
            SceneObjectRules.Animates(new[] { "UnityEngine.Animator", animator })
                && !SceneObjectRules.Animates(AnimatorOnly)
                && !SceneObjectRules.Animates(LightOnly)
                && !SceneObjectRules.Animates(null),
            "KeyValueBoolAnimator marks object animated"
        );
        Assert(
            !SceneObjectRules.Exclusions.Any(e =>
                e.Component == "RollingStock.CarContentSwapper" || e.Component == toggle
            ),
            "Car loader and pickable toggle are not inspection-only exclusions"
        );
        Assert(
            SceneObjectRules.DrivenFields.Any(d => d.Component == lantern && d.Field == "filamentRenderer")
                && SceneObjectRules.DrivenFields.Any(d =>
                    d.Component == "RollingStock.GaugeNeedle" && d.Field == "needle"
                ),
            "DrivenFields names lantern filament and gauge needle"
        );

        var pileCollider = new Node("Pile Collider").With("UnityEngine.MeshCollider").Solid();
        pileCollider.Serialized = false;
        var world = new Node(
            "World",
            Node.Scenery(
                new Node(
                    "Robinson Gap Mine",
                    new Node(
                        "Coal Loader",
                        new Node(
                            "Model",
                            new Node("MineLoader", new Node("Chute").Solid()).With("UnityEngine.Animator", animator),
                            new Node("Spotlight Outdoor").With("UnityEngine.Light").Solid()
                        ).With(SceneObjectRules.SimpleCuller)
                    ).With("RollingStock.CarContentSwapper")
                ),
                new Node(
                    "Whittier",
                    new Node("Connelly", new Node("Log Pile L1a", pileCollider).With("Scenery.Pile")).With(sync)
                ),
                new Node(
                    "Dillsboro Turntable",
                    new Node(
                        "Roundhouse 3",
                        new Node(
                            "Stall (1)",
                            new Node("Roundhouse Modular A Floor").Solid(),
                            new Node("Roundhouse Modular A Stall", new Node("Door").Solid()).With(
                                "UnityEngine.Animator",
                                animator,
                                toggle
                            )
                        ),
                        new Node("TrainmanLantern", new Node("Flame").Solid().Driven(), new Node("Globe").Solid()).With(
                            toggle,
                            lantern
                        )
                    ).With(SceneObjectRules.RendererCuller)
                )
            )
        );
        var repair = new TestEvidence();
        repair.Give(world.Kids[0].Kids.Single(k => k.Name == "Dillsboro Turntable").Kids[0], "repair span", 0, 0);
        repair.Give(world.Kids[0].Kids.Single(k => k.Name == "Robinson Gap Mine").Kids[0], "loading span", 500, 0);
        repair.Give(world.Kids[0].Kids.Single(k => k.Name == "Dillsboro Turntable").Kids[0], "loading span", 0, 0);
        var verdicts = SceneObjectRules.Classify(world, repair);
        var parts = SceneObjectRules.Parts(verdicts).ToDictionary(p => p.Path, p => p);
        const string loader = "World/Large Scenery/Robinson Gap Mine/Coal Loader",
            connelly = "World/Large Scenery/Whittier/Connelly",
            roundhouse = "World/Large Scenery/Dillsboro Turntable/Roundhouse 3";
        foreach (var path in new[] { loader, connelly, roundhouse })
            Assert(At(verdicts, path)?.Disposition == GroupDisposition.Group, "Group: " + path);
        foreach (
            var (path, disp, rule) in new[]
            {
                (loader + "/Model", PartDisposition.NotListed, PartRule.CullerOnly),
                (loader + "/Model/MineLoader", PartDisposition.NotListed, PartRule.Animated),
                (loader + "/Model/MineLoader/Chute", PartDisposition.NotListed, PartRule.Animated),
                (loader + "/Model/Spotlight Outdoor", PartDisposition.Part, PartRule.None),
                (connelly + "/Log Pile L1a", PartDisposition.Part, PartRule.None),
                (roundhouse + "/Stall (1)", PartDisposition.Part, PartRule.None),
                (roundhouse + "/Stall (1)/Roundhouse Modular A Floor", PartDisposition.Part, PartRule.None),
                (roundhouse + "/Stall (1)/Roundhouse Modular A Stall", PartDisposition.NotListed, PartRule.Animated),
                (
                    roundhouse + "/Stall (1)/Roundhouse Modular A Stall/Door",
                    PartDisposition.NotListed,
                    PartRule.Animated
                ),
                (roundhouse + "/TrainmanLantern", PartDisposition.Part, PartRule.None),
                (roundhouse + "/TrainmanLantern/Flame", PartDisposition.NotListed, PartRule.Animated),
                (roundhouse + "/TrainmanLantern/Globe", PartDisposition.Part, PartRule.None),
            }
        )
            Assert(parts[path].Disposition == disp && parts[path].Rule == rule, "Part verdict: " + path);
        Assert(
            !parts.Values.Any(p =>
                p.Disposition == PartDisposition.Part && p.Path.EndsWith("Pile Collider", StringComparison.Ordinal)
            ),
            "Runtime Pile Collider is excluded"
        );

        var gw = new FakeGroupWorld { GroupVerdicts = verdicts.ToDictionary(v => v.Path, v => v), Verdicts = parts };
        var group = new FakeGroup
        {
            Parts = new List<FakePart>(),
            Cullers = new List<FakeCuller>(),
            RootCulling = null,
        };
        var mine = group.Add(
            new FakePart
            {
                Id = "MineLoader#1",
                Offset = new[] { 1.5, 4, -2 },
                Animated = true,
                Empty = true,
                Active = false,
            }
        );
        var light = group.Add(new FakePart { Id = "Spotlight Outdoor#2", Offset = new[] { 2.0, 8, 0 } });
        gw.Objects[loader] = new List<object> { group };
        gw.PartsAt[loader + "/Model/MineLoader"] = new List<object> { mine };
        gw.PartsAt[loader + "/Model/Spotlight Outdoor"] = new List<object> { light };
        gw.SetActive(group, true);
        var holds = new PartHolds();
        var cap = new SceneCapabilities(() => gw.Maps, null);
        cap.Add(new SceneObjects(gw, holds: holds));
        cap.Add(new ChildObjects(gw, holds));
        var engine = new PatchEngine(cap);
        var refused = engine
            .Apply(
                Doc(
                    SceneMod(
                        "mine",
                        Scene,
                        loader + "/Model/MineLoader",
                        "UnityEngine.Transform",
                        ChildObjects.Structure,
                        new[] { 1337.0, 10, 20 }
                    )
                )
            )
            .Outcomes["mine"];
        Assert(
            !refused.Applied
                && refused.Failure == FailureKind.Refused
                && gw.FindParts(Scene, loader + "/Model/MineLoader").Count == 0,
            "Animated MineLoader refuses direct part edits"
        );
        var session = new PatchEditingSession(engine, new NativeMapEditor(), new Store());
        var loaderId = new TargetIdentity(Scene, loader, SceneObjects.ComponentType, SceneObjects.Structure);
        Assert(
            session.Edit(loaderId, new Placement(new[] { 1337.0, 10, 20 }, Turn.Yaw(90)), null).Applied
                && !mine.Active
                && Near(mine.Offset, new[] { 1.5, 4, -2 }),
            "Group move leaves dormant MineLoader inactive"
        );
        Assert(
            session.Edit(loaderId, null, false).Applied
                && session.Edit(loaderId, null, true).Applied
                && !mine.Active
                && Near(mine.Offset, new[] { 1.5, 4, -2 }),
            "Group disable/enable never switches dormant MineLoader on"
        );
    }
}
