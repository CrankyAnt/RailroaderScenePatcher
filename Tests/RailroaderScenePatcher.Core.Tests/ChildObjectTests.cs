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

static class ChildObjectTests
{
    const string SceneName = "BushnellWhittier-MapManager",
        Mill = "World/Large Scenery/Whittier/Whittier Saw Mill";
    static readonly double[] Identity =  { 0, 0, 0, 1 },
        JettyTarget =  { 1130, 10, 30 },
        GroupTarget =  { 1110, 10, 20 },
        MillAt =  { 1100, 10, 20 },
        JettyTurn = Turn.Yaw(30),
        GroupTurn = Turn.Yaw(15);
    static readonly string[] ListedPartPaths = { "Jetty", "Jetty/Piece", "Jetty/Piece (1)", "Lamp", "Platform" };
    static readonly string[] PatcherDependency = { "crankyant/scene-patcher" };

    static string N(IEnumerable<double> v) =>
        String.Join(",", v.Select(x => Math.Round(x, 3).ToString("R", CultureInfo.InvariantCulture)));

    static string Mod(
        string id,
        string path,
        string structure,
        double[]? position = null,
        double[]? rotation = null,
        bool? active = null
    ) => SceneMod(id, SceneName, path, "UnityEngine.Transform", structure, position, rotation, active);

    static string Part(
        string id,
        string name,
        double[]? position = null,
        double[]? rotation = null,
        bool? active = null
    ) => Mod(id, Mill + "/" + name, ChildObjects.Structure, position, rotation, active);

    static string Group(string id, double[] position, double[] rotation) =>
        Mod(id, Mill, SceneObjects.Structure, position, rotation);

    static TargetIdentity PartId(string name) =>
        new TargetIdentity(SceneName, Mill + "/" + name, ChildObjects.ComponentType, ChildObjects.Structure);

    static readonly TargetIdentity GroupId = new TargetIdentity(
        SceneName,
        Mill,
        SceneObjects.ComponentType,
        SceneObjects.Structure
    );

    internal sealed class Fixture : FakeInspectionScene, IDisposable
    {
        public bool ObjectOnly;
        public readonly FakeGroupWorld World = new FakeGroupWorld();
        public readonly FakeGroup Group = new FakeGroup();
        public readonly FakePart Platform,
            Ramp,
            Lamp,
            Jetty,
            Post;
        public readonly PartHolds Holds = new PartHolds();
        public readonly FakeMaskWorld Terrain;
        public readonly GroundMasks Masks;
        public readonly SceneCapabilities Scene;
        public readonly ChildObjects Parts;
        public readonly PatchEngine Engine;

        public Fixture(bool membership = false)
        {
            World.SupportsMembership = membership;
            Platform = Group.Parts[0];
            Ramp = Group.Parts[1];
            Lamp = Group.Parts[2];
            Jetty = Group.Add(new FakePart { Id = "Jetty#4", Offset = new[] { 0.0, 0, -6 } });
            Post = Group.Add(
                new FakePart
                {
                    Id = "Jetty/Post#5",
                    Offset = new[] { 1.0, 0, -6 },
                    Parent = Jetty,
                }
            );
            Group.Cullers.Add(
                new FakeCuller
                {
                    Id = "Jetty|Helpers.Culling.RendererCuller",
                    On = Jetty,
                    Renders = { Jetty.Renderer, Post.Renderer },
                }
            );
            World.Objects[Mill] = new List<object> { Group };
            foreach (
                var (name, part) in new[]
                {
                    ("Platform", Platform),
                    ("Ramp", Ramp),
                    ("Lamp", Lamp),
                    ("Jetty", Jetty),
                    ("Jetty/Post", Post),
                }
            )
                World.PartsAt[Mill + "/" + name] = new List<object> { part };
            World.SetActive(Group, true);
            World.Mutations = 0;
            Terrain = new FakeMaskWorld(World);
            Masks = new GroundMasks(Terrain);
            Scene = new SceneCapabilities(() => World.Maps, this);
            Scene.Add(new SceneObjects(World, holds: Holds, masks: Masks));
            Scene.Add(Parts = new ChildObjects(World, Holds, masks: Masks));
            Engine = new PatchEngine(Scene);
        }

        public override IEnumerable<string> MapIds => World.Maps;

        public override IEnumerable<SceneObservation> Discover()
        {
            yield return Of(Group);
            foreach (var pair in World.PartsAt)
                yield return Of(pair.Value[0]);
        }

        SceneObservation Of(object handle)
        {
            var observed = World.Observe(Group);
            if (handle == Group)
            {
                var root = observed.Root;
                var rootPlacement = NotNull(root.Placement);
                return new SceneObservation(
                    Group,
                    GroupId,
                    FamilyId.SceneObject,
                    root.Active == true,
                    rootPlacement.Position,
                    rootPlacement.Rotation,
                    Array.Empty<ObservedBinding>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    "group"
                );
            }
            var part = (FakePart)handle;
            var state = World.ObservePart(part).Part;
            var path = World.PartsAt.Single(p => p.Value.Contains(part)).Key;
            var active = observed.Root.Active == true;
            for (var p = part; p != null; p = p.Parent)
                active &= observed.Parts.Single(o => ReferenceEquals(o.Handle, p)).ActiveSelf;
            var placement = NotNull(state.Placement);
            return new SceneObservation(
                part,
                new TargetIdentity(SceneName, path, ChildObjects.ComponentType, ChildObjects.Structure),
                FamilyId.ChildObject,
                active,
                placement.Position,
                placement.Rotation,
                Array.Empty<ObservedBinding>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                "part",
                new SceneObservationDetails { GroupPath = Mill }
            );
        }

        public override SceneObservation Observe(object handle, TargetIdentity identity) => Of(handle);

        public override IEnumerable<SceneObservation> ObserveRelated(object handle, TargetIdentity identity)
        {
            var found = new List<SceneObservation> { Of(handle) };
            if (!ObjectOnly)
                found.AddRange(
                    World.PartsAt.Select(p => p.Value[0]).Where(part => World.Below(part, handle)).Select(Of)
                );
            return found;
        }

        public override bool Present(object handle) => true;

        public Placement MapOf(FakePart part) => NotNull(World.ObservePart(part).Part.Placement);

        public void BuildTerrain()
        {
            Terrain.BuildTiles();
            Masks.Poll();
        }

        public void Dispose()
        {
            Masks.Dispose();
            Scene.Dispose();
        }
    }

    static bool SameTurn(IReadOnlyList<double> a, IReadOnlyList<double> b) =>
        Math.Abs(Math.Abs(a.Zip(b, (x, y) => x * y).Sum()) - 1) < 1e-6;

    static double[] Plus(double[] a, double[] b) => a.Zip(b, (x, y) => x + y).ToArray();

    static double[] InGroup(double[] rootPosition, double[] rootTurn, double[] offset) =>
        Plus(rootPosition, Turn.Rotate(rootTurn, offset));

    static string Where(Fixture f) => String.Join("; ", f.Group.Parts.Select(p => p.Id + "=" + N(f.MapOf(p).Position)));

    static string Final(Fixture f) =>
        Where(f) + " | root " + N(NotNull(f.World.Observe(f.Group).Root.Placement).Position);

    static double[] JettyAt(double[] rootPosition, double[] rootTurn) =>
        InGroup(
            rootPosition,
            rootTurn,
            new[] { JettyTarget[0] - MillAt[0], JettyTarget[1] - MillAt[1], JettyTarget[2] - MillAt[2] }
        );

    static double[] JettyTurnAt(double[] rootTurn) => Turn.Multiply(rootTurn, JettyTurn);

    static (Store, NativeMapEditor, PatchEditingSession) Session(Fixture f, Store? store = null)
    {
        store = store ?? new Store();
        var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(f.Engine, mapEditor, store);
        mapEditor.Session = session;
        return (store, mapEditor, session);
    }

    public static void Run()
    {
        PartRuleListsSceneObjectsOfListedGroups();
        CullerOnlyChildrenAreNoPartsButTheirChildrenAre();
        GroupHolderAndTopObjectPathsFailBeforeMutation();
        CullerOnlyChildPathFailsBeforeMutation();
        PartEditChangesOnlyThatPart();
        OwnPlacementMovesWithTheGroup();
        FollowingPartKeepsItsPlaceWhenTheGroupMoves();
        ACancelledPreviewKeepsThePartFollowing();
        GroupAndPartInOneFileInEitherKeyOrder();
        GroupAndPartInTwoModsInEitherLoadOrder();
        SeparatePlacementSurvivesSaveAndReload();
        SeparatePartKeepsItsCullingDuringGroupDisable();
        RecordedMembershipIgnoresKeyAndLoadOrder();
        RemovingSeparatePlacementRestoresMapMembership();
        FailedSeparatePlacementRestoresPreviousMembership();
        OwnPlacementMovesThroughAGroupGizmoPreview();
        AGroupAndItsPartTurnTogetherAndThePartTurnsOnce();
        PartsOfOneGroupAreDraggedTogetherWithTheirGround();
        GroundThatStaysBehindIsNotReportedAsPutBack();
        RemovalReturnsThePartToItsPlaceInTheGroup();
        UnmatchedAndAmbiguousPartPathsFailBeforeMutation();
        RepeatedApplicationAccumulatesNoOffset();
        CullingFollowsAPartMove();
        FailureAfterMutationRestoresThePart();
        ActivityOfACullerSwitchedPartIsRefused();
        RefusalWithoutDetailStopsEditsAndReleaseRefresh();
        NestedPartKeepsItsPlaceInItsParent();
        CullerSwitchedPartKeepsTheCullersState();
        EditOfAPartWithAChildLeavesTheInventoryCurrent();
        PartsTheGameAnimatesDoNotMakeTheInventoryStale();
        Console.WriteLine(
            "PASS: child objects: part rule, part-only edits, own placement through group moves and previews, ordering, removal, culling, refusal, restoration and scene patch editing"
        );
    }

    static void PartRuleListsSceneObjectsOfListedGroups()
    {
        var spawned = new Node("Spawned Sawdust").Solid();
        spawned.Serialized = false;
        var world = new Node(
            "World",
            Node.Scenery(
                new Node(
                    "Whittier",
                    new Node(
                        "Whittier Saw Mill",
                        new Node("Jetty", new Node("Piece").Solid(), new Node("Piece (1)").Solid()),
                        new Node("Platform").Solid(),
                        new Node("Board", new Node("Nail").Solid()).Solid(),
                        new Node("Board", new Node("Nail").Solid()).Solid(),
                        new Node("Lamp", new Node("LOD0").Solid().Lod(), new Node("LOD1").Solid().Lod()).With(
                            "UnityEngine.LODGroup"
                        ),
                        new Node("Anchor"),
                        spawned,
                        new Node("Pole Manager").Solid().With("TelegraphPoles.TelegraphPoleManager"),
                        new Node("Sign").Solid().Family()
                    )
                ),
                new Node(
                    "Bryson",
                    new Node("Bryson Depot", new Node("Agent").With("Model.StationAgent"), new Node("Bench").Solid())
                )
            )
        );
        var parts = SceneObjectRules.Parts(SceneObjectRules.Classify(world));
        PartVerdict? At(string name) => parts.SingleOrDefault(v => v.Path == Mill + "/" + name);
        Assert(
            parts
                .Where(v => v.Disposition == PartDisposition.Part)
                .Select(v => v.Path.Substring(Mill.Length + 1))
                .OrderBy(p => p, StringComparer.Ordinal)
                .SequenceEqual(ListedPartPaths),
            "Listed parts mismatch"
        );
        Assert(parts.All(v => v.GroupPath == Mill), "Parts belong to Mill");
        Assert(
            parts.Count(v => v.Path.StartsWith(Mill + "/Board", StringComparison.Ordinal)) == 4
                && parts
                    .Where(v => v.Path.StartsWith(Mill + "/Board", StringComparison.Ordinal))
                    .All(v => v.Disposition == PartDisposition.NotListed && v.Rule == PartRule.Ambiguous),
            "Ambiguous siblings excluded"
        );
        foreach (
            var (name, disp, rule) in new[]
            {
                ("Lamp/LOD0", PartDisposition.NotListed, PartRule.LodLevel),
                ("Lamp/LOD1", PartDisposition.NotListed, PartRule.LodLevel),
                ("Anchor", PartDisposition.NotListed, PartRule.NoPresence),
                ("Spawned Sawdust", PartDisposition.NotListed, PartRule.RuntimeObject),
                ("Pole Manager", PartDisposition.NotListed, PartRule.Scope),
                ("Platform", PartDisposition.Part, PartRule.None),
                ("Sign", PartDisposition.ExistingFamily, PartRule.None),
            }
        )
            Assert(At(name)?.Disposition == disp && NotNull(At(name)).Rule == rule, name);
        Assert(
            !parts.Any(v => v.Path.StartsWith("World/Large Scenery/Bryson/", StringComparison.Ordinal)),
            "Inspection-only group has no parts"
        );
    }

    static void CullerOnlyChildrenAreNoPartsButTheirChildrenAre()
    {
        const string House = "World/Large Scenery/Bryson/Bryson House Track",
            Sylva = "World/Large Scenery/Sylva/Sylva Culled";
        var world = new Node(
            "World",
            Node.Scenery(
                new Node(
                    "Bryson",
                    new Node(
                        "Bryson House Track",
                        new Node(
                            "Culled",
                            new Node("Wood Platform 2 x 2").Solid(),
                            new Node("Wood Platform 2 x 2 (1)").Solid(),
                            new Node("Culled Ramp", new Node("Ramp").Solid()).With(SceneObjectRules.SimpleCuller)
                        ).With(SceneObjectRules.SimpleCuller),
                        new Node("Lamp").Solid().With(SceneObjectRules.RendererCuller),
                        new Node(
                            "Tall Post Shade (5)",
                            new Node("Bulb").Solid(),
                            new Node("Tall Post Shade").Solid(),
                            new Node("Spotlight Outdoor").Solid()
                        ).With(SceneObjectRules.RendererCuller),
                        new Node("Stenzel Mfg", new Node("Sign").Solid()).Solid().With(SceneObjectRules.SimpleCuller),
                        new Node("Pad", new Node("Mesh").Solid()).With(SceneObjectRules.SimpleCuller).Family(),
                        new Node(
                            "Shed",
                            new Node("LOD0", new Node("Mesh").Solid()).With(SceneObjectRules.SimpleCuller).Lod()
                        )
                            .With("UnityEngine.LODGroup")
                            .Solid()
                    )
                ),
                new Node(
                    "Sylva",
                    new Node("Sylva Culled", new Node("Depot Model").Solid(), new Node("Shed Model").Solid()).With(
                        SceneObjectRules.SimpleCuller
                    )
                )
            )
        );
        var verdicts = SceneObjectRules.Classify(world);
        Assert(
            verdicts.Single(v => v.Path == House).Disposition == GroupDisposition.Group
                && verdicts.Single(v => v.Path == Sylva).Disposition == GroupDisposition.Group,
            "Both groups listed"
        );
        var parts = SceneObjectRules.Parts(verdicts);
        Assert(
            parts
                .Where(v => v.Disposition == PartDisposition.Part)
                .Select(v => v.Path)
                .OrderBy(p => p, StringComparer.Ordinal)
                .SequenceEqual(
                    new[]
                    {
                        House + "/Culled/Culled Ramp/Ramp",
                        House + "/Culled/Wood Platform 2 x 2",
                        House + "/Culled/Wood Platform 2 x 2 (1)",
                        House + "/Lamp",
                        House + "/Shed",
                        House + "/Stenzel Mfg",
                        House + "/Stenzel Mfg/Sign",
                        House + "/Tall Post Shade (5)",
                        House + "/Tall Post Shade (5)/Bulb",
                        House + "/Tall Post Shade (5)/Spotlight Outdoor",
                        House + "/Tall Post Shade (5)/Tall Post Shade",
                        Sylva + "/Depot Model",
                        Sylva + "/Shed Model",
                    }
                ),
            "Listed parts mismatch"
        );
        var containers = parts
            .Where(v => v.Rule == PartRule.CullerOnly)
            .Select(v => v.Path)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToArray();
        Assert(
            containers.SequenceEqual(new[] { House + "/Culled", House + "/Culled/Culled Ramp" })
                && parts
                    .Where(v => containers.Contains(v.Path))
                    .All(v => v.Disposition == PartDisposition.NotListed && v.GroupPath == House),
            "Culler-only containers excluded at any depth"
        );
        Assert(
            parts.Single(v => v.Path == House + "/Pad").Disposition == PartDisposition.ExistingFamily
                && parts.Single(v => v.Path == House + "/Shed/LOD0").Rule == PartRule.LodLevel,
            "ExistingFamily and LOD keep rules"
        );
        Assert(
            SceneObjectRules.PartRefusalDetail(parts.Single(v => v.Path == House + "/Culled"))?.Code
                == RefusalCode.Parts
                && SceneObjectRules.PartRefusalDetail(parts.Single(v => v.Path == House + "/Lamp")) == null,
            "Culler-only child refused"
        );
    }

    static void GroupHolderAndTopObjectPathsFailBeforeMutation()
    {
        const string Yard = "World/Large Scenery/Bryson/Bryson Yard",
            Post = Yard + "/Tall Post Shade";
        var f = new Fixture();
        var verdicts = SceneObjectRules.Classify(
            new Node(
                "World",
                Node.Scenery(
                    new Node(
                        "Bryson",
                        new Node(
                            "Bryson Yard",
                            new Node("Tall Post Shade", new Node("Bulb").Solid()).With(SceneObjectRules.RendererCuller),
                            new Node("Tall Post Shade (1)", new Node("Bulb").Solid()).With(
                                SceneObjectRules.RendererCuller
                            )
                        )
                    )
                )
            )
        );
        var yardVerdict = verdicts.Single(v => v.Path == Yard);
        var lamp = verdicts.Single(v => v.Path == Post);
        Assert(
            yardVerdict.Disposition == GroupDisposition.GroupHolder
                && SceneObjectRules.GroupRefusalDetail(yardVerdict)?.Code == RefusalCode.Groups
                && SceneObjectRules.GroupRefusalDetail(lamp) == null
                && SceneObjectRules.GroupRefusalDetail(null) == null,
            "GroupHolder refusal"
        );
        Assert(
            SceneObjectRules.PartRefusalDetail(null, lamp)?.Code == RefusalCode.WholeGroup
                && SceneObjectRules.PartRefusalDetail(null, null) == null,
            "TopObject refusal"
        );
        Assert(
            SceneObjectRules.ResolvesGroup(yardVerdict)
                && SceneObjectRules.ResolvesGroup(lamp)
                && !SceneObjectRules.ResolvesGroup(null),
            "Group resolution scope"
        );
        f.World.GroupVerdicts = verdicts.ToDictionary(v => v.Path);
        f.World.GroupVerdicts[Mill] = SceneObjectRules
            .Classify(
                new Node(
                    "World",
                    Node.Scenery(new Node("Whittier", new Node("Whittier Saw Mill", new Node("Platform").Solid())))
                )
            )
            .Single();
        var post = new FakeGroup();
        f.World.Objects[Yard] = new List<object> { new FakeGroup() };
        f.World.Objects[Post] = new List<object> { post };
        var before = f.World.Mutations;
        var json = Doc(
            Mod("yard", Yard, SceneObjects.Structure, active: false),
            Mod("post-as-part", Post, ChildObjects.Structure, GroupTarget),
            Part("move-jetty", "Jetty", JettyTarget, JettyTurn)
        );
        var diagnostics = new TestDiagnostics();
        var result = NotNull(
            new PatchRuntime(f.Engine, diagnostics, "0.5.0", "0.6.3")
                .ApplyLoaded(
                    new[]
                    {
                        new LoadedMod(
                            new PatchSource("example/map", "Example Map", "1.0.0", "Example author"),
                            json,
                            null,
                            editTarget: true
                        ),
                    },
                    null
                )
                .Single()
                .Result
        );
        var warning = diagnostics.Failures.Single(failure => failure.Operation == "yard");
        Assert(warning.Cause == FailureCause.InvalidDefinition, "Diagnostic reports the invalid definition");
        var yard = result.Outcomes["yard"];
        var part = result.Outcomes["post-as-part"];
        Assert(
            !yard.Applied
                && yard.Failure == FailureKind.Refused
                && (yard.Error ?? "").Contains(SceneObjectRules.GroupHolderRefusal),
            "Yard edit refused"
        );
        Assert(
            !part.Applied
                && part.Failure == FailureKind.Refused
                && (part.Error ?? "").Contains(SceneObjectRules.TopObjectRefusal),
            "Top object as part refused"
        );
        Assert(
            result.Outcomes["move-jetty"].Applied
                && f.World.Mutations == before + 1
                && Near(f.MapOf(f.Jetty).Position, JettyTarget),
            "Other modification applies"
        );
        Assert(
            f.Scene.Resolve(new TargetIdentity(SceneName, Post, SceneObjects.ComponentType)).Single() == post
                && f.Engine.Apply(Doc(Mod("post", Post, SceneObjects.Structure, GroupTarget))).Outcomes["post"].Applied,
            "Top object resolves as group"
        );
    }

    static void CullerOnlyChildPathFailsBeforeMutation()
    {
        var f = new Fixture();
        var mill = new Node(
            "Whittier Saw Mill",
            new Node("Platform").Solid(),
            new Node("Ramp").Solid(),
            new Node("Lamp").Solid(),
            new Node("Jetty", new Node("Post").Solid()).Solid(),
            new Node("Culled", new Node("Piece").Solid()).With(SceneObjectRules.SimpleCuller)
        );
        f.World.Verdicts = SceneObjectRules
            .Parts(SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Whittier", mill)))))
            .ToDictionary(v => v.Path);
        f.World.PartsAt[Mill + "/Culled"] = new List<object>
        {
            f.Group.Add(new FakePart { Id = "Culled#8", Offset = new[] { 4.0, 0, 4 } }),
        };
        f.World.PartsAt[Mill + "/Culled/Piece"] = new List<object>
        {
            f.Group.Add(new FakePart { Id = "Culled/Piece#9", Offset = new[] { 4.0, 0, 5 } }),
        };
        Assert(
            f.World.FindParts(SceneName, Mill + "/Culled").Count == 1
                && f.World.FindParts(SceneName, Mill + "/Culled/Piece").Count == 1,
            "Culler-only child resolves"
        );
        var before = f.World.Mutations;
        var result = f.Engine.Apply(
            Doc(Part("container", "Culled", JettyTarget), Part("move-jetty", "Jetty", JettyTarget, JettyTurn))
        );
        var failure = result.Outcomes["container"];
        Assert(
            !failure.Applied
                && failure.Failure == FailureKind.Refused
                && failure.Error == SceneObjectRules.CullerOnlyRefusal,
            "Culler-only child fails with refusal"
        );
        Assert(
            result.Outcomes["move-jetty"].Applied
                && f.World.Mutations == before + 1
                && Near(f.MapOf(f.Jetty).Position, JettyTarget),
            "Sibling modification applies"
        );
    }

    static void PartEditChangesOnlyThatPart()
    {
        var f = new Fixture();
        var root = NotNull(f.World.Observe(f.Group).Root.Placement);
        var others = new[] { f.Platform, f.Ramp, f.Lamp }.Select(p => (double[])p.Offset.Clone()).ToArray();
        Assert(
            f.Engine.Apply(Doc(Part("move-jetty", "Jetty", JettyTarget, JettyTurn))).Outcomes["move-jetty"].Applied,
            "Part move applies"
        );
        Assert(
            Near(f.MapOf(f.Jetty).Position, JettyTarget)
                && SameTurn(f.MapOf(f.Jetty).Rotation, JettyTurn)
                && Near(f.MapOf(f.Post).Position, Plus(JettyTarget, Turn.Rotate(JettyTurn, new[] { 1.0, 0, 0 }))),
            "Part and descendant move"
        );
        var now = f.World.Observe(f.Group).Root;
        Assert(
            Near(NotNull(now.Placement).Position, root.Position)
                && now.Active == true
                && new[] { f.Platform, f.Ramp, f.Lamp }
                    .Select(p => p.Offset)
                    .Zip(others, (a, b) => Near(a, b))
                    .All(x => x),
            "Root and siblings stay"
        );
        Assert(
            f.Engine.Apply(Doc(Part("hide-platform", "Platform", active: false))).Outcomes["hide-platform"].Applied
                && !f.Platform.Active
                && f.Ramp.Active
                && f.Jetty.Active
                && f.Post.Active
                && f.Group.Active
                && Near(f.MapOf(f.Jetty).Position, JettyTarget),
            "Disable affects only Platform"
        );
    }

    static void OwnPlacementMovesWithTheGroup()
    {
        var f = new Fixture();
        f.Engine.Apply(Doc(Part("move-jetty", "Jetty", JettyTarget, JettyTurn)), "first");
        Assert(
            f.Engine.Apply(Doc(Group("move-mill", GroupTarget, GroupTurn)), "second").Outcomes["move-mill"].Applied,
            "Group move applies"
        );
        Assert(
            Near(f.MapOf(f.Jetty).Position, JettyAt(GroupTarget, GroupTurn))
                && SameTurn(f.MapOf(f.Jetty).Rotation, JettyTurnAt(GroupTurn)),
            "Held part moves relative to group"
        );
        Assert(
            Near(
                f.MapOf(f.Post).Position,
                Plus(f.MapOf(f.Jetty).Position, Turn.Rotate(f.MapOf(f.Jetty).Rotation, new[] { 1.0, 0, 0 }))
            ) && Near(f.MapOf(f.Platform).Position, InGroup(GroupTarget, GroupTurn, new[] { 0.0, 0, 5 })),
            "Children follow"
        );
    }

    sealed class OneTrack : ITrackPoseScene
    {
        public TrackPose Pose = new TrackPose(new[] { 1125.0, 10, 30 }, Identity);

        public bool HasTrackGraph => true;

        public IReadOnlyList<double> SegmentLengths(string segment) => new[] { 1000.0 };

        public bool HasNode(string node) => true;

        public TrackPose TrackPose(FollowAnchor anchor) => Pose;

        public TrackLocation? TrackAt(double[] position) => null;

        public SegmentBuild? BuildOf(string segment) => null;
    }

    static void FollowingPartKeepsItsPlaceWhenTheGroupMoves()
    {
        var f = new Fixture();
        var track = new OneTrack();
        f.Scene.Tracks = track;
        var (_, _, session) = Session(f);
        Assert(
            session.Edit(PartId("Jetty"), new Placement(JettyTarget, JettyTurn), null).Applied
                && session.Follow(PartId("Jetty"), FollowAnchor.At(new TrackLocation("S1", "a", 10))).Applied,
            "Part follows track"
        );
        var moved = session.Edit(GroupId, new Placement(GroupTarget, GroupTurn), null);
        Assert(moved.Applied, "Group with a following part moves: " + moved.Failure + " " + moved.Error);
        Assert(
            Near(f.MapOf(f.Jetty).Position, JettyTarget)
                && SameTurn(f.MapOf(f.Jetty).Rotation, JettyTurn)
                && Near(f.MapOf(f.Platform).Position, InGroup(GroupTarget, GroupTurn, new[] { 0.0, 0, 5 })),
            "Following part stays at its track while the group moves: " + Final(f)
        );
        track.Pose = new TrackPose(new[] { 1135.0, 10, 30 }, Identity);
        Assert(
            session.ReconcileFollowingAndPads().Single().Value.Applied
                && Near(f.MapOf(f.Jetty).Position, new[] { 1140.0, 10, 30 }),
            "Following part follows its track after the group move: " + Final(f)
        );
    }

    static void ACancelledPreviewKeepsThePartFollowing()
    {
        var f = new Fixture();
        var track = new OneTrack();
        f.Scene.Tracks = track;
        var (_, mapEditor, session) = Session(f);
        Assert(
            session.Edit(PartId("Jetty"), new Placement(JettyTarget, JettyTurn), null).Applied
                && session.Follow(PartId("Jetty"), FollowAnchor.At(new TrackLocation("S1", "a", 10))).Applied,
            "Part follows track"
        );
        var file = session.ScenePatchFileText;
        var steps = mapEditor.UndoGroups.Count;
        var inventory = new SceneInventory(f.Scene);
        inventory.Refresh();
        var gesture = OneObjectGesture.Begin(
            f.Engine,
            session,
            PartId("Jetty"),
            inventory.Pin(inventory.Entries.Single(e => ReferenceEquals(e.Handle, f.Jetty)))
        );
        Assert(
            gesture.Preview(new Placement(new[] { 1200.0, 10, 30 }, Identity)).Applied && gesture.Cancel().Applied,
            "Preview cancels"
        );
        Assert(
            Near(f.MapOf(f.Jetty).Position, JettyTarget)
                && session.ScenePatchFileText == file
                && mapEditor.UndoGroups.Count == steps,
            "Cancel returns the part and leaves file and history"
        );
        Assert(
            session.Edit(GroupId, new Placement(GroupTarget, GroupTurn), null).Applied
                && Near(f.MapOf(f.Jetty).Position, JettyTarget)
                && SameTurn(f.MapOf(f.Jetty).Rotation, JettyTurn),
            "The part stays at its track when its group moves after the cancel: " + Final(f)
        );
        track.Pose = new TrackPose(new[] { 1135.0, 10, 30 }, Identity);
        Assert(
            session.ReconcileFollowingAndPads().Single().Value.Applied
                && Near(f.MapOf(f.Jetty).Position, new[] { 1140.0, 10, 30 }),
            "The part follows its track after the cancel: " + Final(f)
        );
    }

    static void GroupAndPartInOneFileInEitherKeyOrder()
    {
        var first = new Fixture();
        var second = new Fixture();
        var a = first.Engine.Apply(
            Doc(Group("a-mill", GroupTarget, GroupTurn), Part("b-jetty", "Jetty", JettyTarget, JettyTurn))
        );
        var b = second.Engine.Apply(
            Doc(Part("a-jetty", "Jetty", JettyTarget, JettyTurn), Group("b-mill", GroupTarget, GroupTurn))
        );
        Assert(
            a.Outcomes.Values.All(o => o.Applied)
                && b.Outcomes.Values.All(o => o.Applied)
                && Final(first) == Final(second)
                && Near(first.MapOf(first.Jetty).Position, JettyAt(GroupTarget, GroupTurn)),
            "Single-file key order invariant"
        );
    }

    static void GroupAndPartInTwoModsInEitherLoadOrder()
    {
        var first = new Fixture();
        var second = new Fixture();
        var parts = Doc(Part("move-jetty", "Jetty", JettyTarget, JettyTurn));
        var groups = Doc(Group("move-mill", GroupTarget, GroupTurn));
        var m1 = new LoadedMod(new PatchSource("author/parts", "Parts", "1.0.0"), parts, PatcherDependency);
        var m2 = new LoadedMod(new PatchSource("author/groups", "Groups", "1.0.0"), groups, PatcherDependency);
        new PatchRuntime(first.Engine, new TestDiagnostics(), "0.5.0", "test").ApplyLoaded(new[] { m1, m2 }, null);
        new PatchRuntime(second.Engine, new TestDiagnostics(), "0.5.0", "test").ApplyLoaded(new[] { m2, m1 }, null);
        Assert(
            Final(first) == Final(second) && Near(first.MapOf(first.Jetty).Position, JettyAt(GroupTarget, GroupTurn)),
            "Multi-mod load order invariant"
        );
    }

    static void OwnPlacementMovesThroughAGroupGizmoPreview()
    {
        foreach (var complete in new[] { true, false })
        {
            var f = new Fixture();
            var (_, _, session) = Session(f);
            Assert(
                session.Edit(PartId("Jetty"), new Placement(JettyTarget, JettyTurn), null).Applied,
                "Part edit applies"
            );
            var inventory = new SceneInventory(f.Scene);
            inventory.Refresh();
            var gesture = OneObjectGesture.Begin(
                f.Engine,
                session,
                GroupId,
                inventory.Pin(inventory.Entries.Single(e => ReferenceEquals(e.Handle, f.Group)))
            );
            foreach (var x in new[] { 1105.0, 1110.0 })
                Assert(
                    gesture.Preview(new Placement(new[] { x, 10.0, 20 }, GroupTurn)).Applied
                        && Near(f.MapOf(f.Jetty).Position, JettyAt(new[] { x, 10.0, 20 }, GroupTurn))
                        && Near(
                            f.MapOf(f.Platform).Position,
                            InGroup(new[] { x, 10.0, 20 }, GroupTurn, new[] { 0.0, 0, 5 })
                        ),
                    "Group preview moves part"
                );
            Assert((complete ? gesture.Complete() : gesture.Cancel()).Applied, "Gesture ends");
            var root = complete ? GroupTarget : MillAt;
            var turn = complete ? GroupTurn : Identity;
            Assert(
                Near(f.MapOf(f.Jetty).Position, JettyAt(root, turn))
                    && SameTurn(f.MapOf(f.Jetty).Rotation, JettyTurnAt(turn))
                    && Near(f.MapOf(f.Platform).Position, InGroup(root, turn, new[] { 0.0, 0, 5 })),
                "Gesture outcome kept"
            );
        }
    }

    static void AGroupAndItsPartTurnTogetherAndThePartTurnsOnce()
    {
        double[] quarter = Turn.Yaw(90),
            groupAfter =  { 1090, 10, 30 },
            gameRounding =  { 0.002, 0, 0.002 };
        var around = new WorldPoint(1100, 10, 30);
        foreach (
            var (kind, prepare, before, after, ownEdit) in new (
                string,
                Action<Fixture, PatchEditingSession>,
                double[],
                double[],
                bool
            )[]
            {
                ("member", (_, _) => { }, new[] { 1100.0, 10, 14 }, new[] { 1084.0, 10, 30 }, false),
                (
                    "member with its own placement",
                    (_, session) => session.Edit(PartId("Jetty"), new Placement(JettyTarget, Identity), null),
                    JettyTarget,
                    new[] { 1100.0, 10, 0 },
                    false
                ),
                (
                    "part that follows track",
                    (f, session) =>
                    {
                        f.Scene.Tracks = new OneTrack();
                        session.Edit(PartId("Jetty"), new Placement(JettyTarget, Identity), null);
                        session.Follow(PartId("Jetty"), FollowAnchor.At(new TrackLocation("S1", "a", 10)));
                    },
                    JettyTarget,
                    new[] { 1100.0, 10, 0 },
                    true
                ),
                (
                    "separate part",
                    (_, session) =>
                        session.Edit(PartId("Jetty"), new Placement(new[] { 1600.0, 10, 20 }, Identity), null),
                    new[] { 1600.0, 10, 20 },
                    new[] { 1090.0, 10, -470 },
                    true
                ),
            }
        )
        foreach (var way in new[] { "entered", "dragged", "cancelled" })
        {
            var rule = kind + ", " + way;
            var f = new Fixture(membership: true);
            var (_, mapEditor, session) = Session(f);
            prepare(f, session);
            var steps = mapEditor.UndoGroups.Count;
            var file = NotNull(session.ScenePatchFileText);
            bool Stands(double[] group, double[] part, double[] turn) =>
                PlacementMath.Near(NotNull(f.World.Observe(f.Group).Root.Placement).Position, group)
                && PlacementMath.Near(f.MapOf(f.Jetty).Position, part)
                && SameTurn(f.MapOf(f.Jetty).Rotation, turn)
                && mapEditor.UndoGroups.Count == steps + (ReferenceEquals(turn, quarter) ? 1 : 0);
            JToken? PartEntry(string text) =>
                NotNull(JObject.Parse(text)["modifications"])
                    .Children<JProperty>()
                    .SingleOrDefault(entry => (string?)NotNull(entry.Value["target"])["path"] == PartId("Jetty").Path)
                    ?.Value;
            Assert(Stands(MillAt, before, Identity), "Starts where expected: " + rule + " " + Final(f));
            var inventory = new SceneInventory(f.Scene);
            inventory.Refresh();
            var objects = new object[] { f.Jetty, f.Group }
                .Select(handle => inventory.Entries.Single(entry => ReferenceEquals(entry.Handle, handle)))
                .Select(entry => (Entry: entry, Inspected: inventory.Pin(entry)))
                .ToArray();
            if (way == "entered")
            {
                var placed = session.EditPlacements(
                    objects
                        .Select(item =>
                            (
                                item.Entry.Identity,
                                GizmoDrag.Turned(
                                    new Placement(
                                        Plus(
                                            item.Entry.Position.ToArray(),
                                            ReferenceEquals(item.Entry.Handle, f.Jetty) ? gameRounding : new double[3]
                                        ),
                                        item.Entry.Rotation.ToArray()
                                    ),
                                    quarter,
                                    around
                                ),
                                item.Inspected
                            )
                        )
                        .ToArray()
                );
                Assert(placed.Applied, "Applies: " + rule + " " + placed.Error);
            }
            else
            {
                var gesture = new PlacementGesture(
                    f.Engine,
                    session,
                    objects.Select(item => (item.Entry.Identity, item.Inspected)).ToArray()
                );
                foreach (var degrees in new[] { 0.01, 30, 60, 90 })
                {
                    var shown = gesture.Preview(start => GizmoDrag.Turned(start, Turn.Yaw(degrees), around));
                    Assert(shown.Applied, "Preview applies: " + rule + " " + shown.Error);
                }
                Assert(
                    Near(f.MapOf(f.Jetty).Position, after) && mapEditor.UndoGroups.Count == steps,
                    "The preview shows the part in its place in the turned selection: " + rule + " " + Final(f)
                );
                var ended = way == "dragged" ? gesture.Complete() : gesture.Cancel();
                Assert(ended.Applied, "Ends: " + rule + " " + ended.Error);
                if (way == "cancelled")
                {
                    Assert(
                        Stands(MillAt, before, Identity) && session.ScenePatchFileText == file,
                        "Cancel puts both back: " + rule + " " + Final(f)
                    );
                    continue;
                }
            }
            Assert(Stands(groupAfter, after, quarter), "One step turns both once: " + rule + " " + Final(f));
            var turned = NotNull(session.ScenePatchFileText);
            Assert(
                JToken.DeepEquals(PartEntry(file), PartEntry(turned)) != ownEdit,
                "A part that moves along with its group keeps its own modification as it was: " + rule
            );
            mapEditor.Undo();
            Assert(
                Stands(MillAt, before, Identity) && session.ScenePatchFileText == file,
                "One Undo returns both: " + rule + " " + Final(f)
            );
            mapEditor.Redo();
            Assert(
                Stands(groupAfter, after, quarter) && session.ScenePatchFileText == turned,
                "Redo turns both again: " + rule + " " + Final(f)
            );
        }
    }

    static void PartsOfOneGroupAreDraggedTogetherWithTheirGround()
    {
        foreach (
            var (kind, dragged, masked) in new (string, Func<Fixture, FakePart[]>, Func<Fixture, FakePart[]>)[]
            {
                ("two parts", f => new[] { f.Jetty, f.Platform }, _ => Array.Empty<FakePart>()),
                ("a part and a ground mask", f => new[] { f.Jetty, f.Platform }, f => new[] { f.Platform }),
                ("two ground masks", f => new[] { f.Platform, f.Lamp }, f => new[] { f.Platform, f.Lamp }),
                (
                    "every part of the group",
                    f => new[] { f.Jetty, f.Platform, f.Ramp, f.Lamp },
                    f => new[] { f.Platform }
                ),
            }
        )
        foreach (
            var (change, edit) in new (string, Func<Placement, Placement>)[]
            {
                ("moved", start => GizmoDrag.Moved(start, new[] { 9.5, 0, 0 })),
                ("moved out of range of the group", start => GizmoDrag.Moved(start, new[] { 950.0, 0, 0 })),
                ("turned", start => GizmoDrag.Turned(start, Turn.Yaw(90), new WorldPoint(1100, 10, 20))),
            }
        )
        foreach (var completed in new[] { true, false })
        {
            var rule = kind + ", " + change + (completed ? "" : ", canceled");
            using var f = new Fixture(membership: true);
            AddMasks(f, masked(f));
            var (_, mapEditor, session) = Session(f);
            var parts = dragged(f);
            var objects = Pinned(f, parts);
            var before = parts.Select(f.MapOf).ToArray();
            var after = before.Select(edit).ToArray();
            bool Stand(Placement[] places) =>
                parts.Zip(places, (part, place) => PlacementMath.SamePlacement(f.MapOf(part), place)).All(same => same)
                && f.Terrain.All.All(mask =>
                    Near(f.Terrain.Store[mask.Keys.Single()].Centre, f.MapOf(NotNull(mask.On)).Position)
                );
            var gesture = new PlacementGesture(f.Engine, session, objects);
            Assert(gesture.Preview(edit).Applied && Stand(after), "The preview shows all: " + rule + " " + Final(f));
            var ended = completed ? gesture.Complete() : gesture.Cancel();
            Assert(
                ended.Applied && Stand(completed ? after : before) && mapEditor.UndoGroups.Count == (completed ? 1 : 0),
                "Ends with all in place: " + rule + " " + ended.Error + " " + Final(f)
            );
            f.BuildTerrain();
            if (completed)
            {
                mapEditor.Undo();
                f.BuildTerrain();
                Assert(Stand(before), "One Undo returns all: " + rule + " " + Final(f));
            }
            foreach (var (target, _) in objects)
            {
                var again = session.Edit(target, new Placement(JettyTarget, Identity), null);
                Assert(again.Applied, "Each can still be edited: " + rule + " " + again.Error);
                f.BuildTerrain();
            }
        }
    }

    static void GroundThatStaysBehindIsNotReportedAsPutBack()
    {
        foreach (var completed in new[] { true, false })
        foreach (var besideAnother in new[] { true, false })
        {
            var rule = (completed ? "completed" : "canceled") + (besideAnother ? ", beside another part" : "");
            using var f = new Fixture(membership: true);
            AddMasks(f, f.Platform);
            var (_, mapEditor, session) = Session(f);
            var objects = Pinned(f, besideAnother ? new[] { f.Jetty, f.Platform } : new[] { f.Platform });
            var gesture = new PlacementGesture(f.Engine, session, objects);
            Assert(
                gesture.Preview(start => GizmoDrag.Moved(start, new[] { 9.5, 0, 0 })).Applied,
                "Drag starts: " + rule
            );
            f.Terrain.FailRebuildCount = 1;
            var ended = completed ? gesture.Complete() : gesture.Cancel();
            Assert(
                !ended.Applied && gesture.CleanupFailure != null && mapEditor.UndoGroups.Count == 0,
                "A ground mask that couldn't be put back is reported: " + rule
            );
            f.BuildTerrain();
            Assert(
                !session.Edit(objects[^1].Target, new Placement(JettyTarget, Identity), null).Applied,
                "It can't be edited before it is checked again: " + rule
            );
        }
    }

    static void AddMasks(Fixture f, params FakePart[] holders)
    {
        foreach (var part in holders)
            f.Terrain.Add(
                new FakeMask
                {
                    Id = part.Id,
                    Holder = part.Id,
                    Group = f.Group,
                    On = part,
                }
            );
        f.BuildTerrain();
    }

    static (TargetIdentity Target, InspectedTarget Inspected)[] Pinned(Fixture f, FakePart[] parts)
    {
        var inventory = new SceneInventory(f.Scene);
        inventory.Refresh();
        return parts
            .Select(part => inventory.Entries.Single(entry => ReferenceEquals(entry.Handle, part)))
            .Select(entry => (entry.Identity, inventory.Pin(entry)))
            .ToArray();
    }

    static void RemovalReturnsThePartToItsPlaceInTheGroup()
    {
        var f = new Fixture();
        var (_, mapEditor, session) = Session(f);
        Assert(
            session.Edit(PartId("Jetty"), new Placement(JettyTarget, JettyTurn), null).Applied
                && session.Edit(GroupId, new Placement(GroupTarget, GroupTurn), null).Applied
                && Near(f.MapOf(f.Jetty).Position, JettyAt(GroupTarget, GroupTurn)),
            "Setup"
        );
        Assert(
            session.Remove(PartId("Jetty")).Applied
                && Near(f.MapOf(f.Jetty).Position, InGroup(GroupTarget, GroupTurn, new[] { 0.0, 0, -6 }))
                && SameTurn(f.MapOf(f.Jetty).Rotation, GroupTurn)
                && Near(f.MapOf(f.Post).Position, InGroup(GroupTarget, GroupTurn, new[] { 1.0, 0, -6 }))
                && f.Group.Cullers.Single(c => c.OnRoot).Radius == 10
                && f.World.Native.Registered.Count == 0,
            "Remove returns part and releases culling"
        );
        Assert(
            session.Edit(GroupId, new Placement(new[] { 1120.0, 10, 20 }, GroupTurn), null).Applied
                && Near(f.MapOf(f.Jetty).Position, InGroup(new[] { 1120.0, 10, 20 }, GroupTurn, new[] { 0.0, 0, -6 })),
            "Returned part follows group"
        );
        mapEditor.Undo();
        mapEditor.Undo();
        Assert(Near(f.MapOf(f.Jetty).Position, JettyAt(GroupTarget, GroupTurn)), "Undo restores held placement");
    }

    static void SeparatePlacementSurvivesSaveAndReload()
    {
        var outside = new[] { 1600.0, 10, 20 };
        var f = new Fixture(membership: true);
        var (store, editor, session) = Session(f);
        Assert(
            session.Edit(PartId("Jetty"), new Placement(outside, JettyTurn), null).Applied && editor.Save() == null,
            "Edit and save"
        );
        var placement = (JObject)NotNull(
            NotNull(JObject.Parse(NotNull(store.Patch))["modifications"]).Children<JProperty>().Single().Value[
                "placement"
            ]
        );
        Assert(
            (bool?)placement["separatePart"] == true
                && Near(NotNull(placement["position"]).Values<double>().ToArray<double>(), outside),
            "Records separatePart"
        );
        var reload = new Fixture(membership: true);
        Assert(
            reload.Engine.Apply(NotNull(store.Patch)).Outcomes.Values.Single().Applied
                && reload.Engine.Apply(Doc(Group("mill", GroupTarget, GroupTurn))).Outcomes["mill"].Applied
                && Near(reload.MapOf(reload.Jetty).Position, outside)
                && SameTurn(reload.MapOf(reload.Jetty).Rotation, JettyTurn)
                && Near(reload.MapOf(reload.Platform).Position, InGroup(GroupTarget, GroupTurn, new[] { 0.0, 0, 5 })),
            "Separate stays; member moves"
        );
    }

    static void SeparatePartKeepsItsCullingDuringGroupDisable()
    {
        var outside = new[] { 1504.0, 10, 20 };
        foreach (var placedByPatch in new[] { true, false })
        {
            var f = new Fixture(membership: true);
            f.Group.Cullers.RemoveAll(c => c.OnRoot);
            f.Group.RootCulling = null;
            var holder = f.Group.Add(
                new FakePart
                {
                    Id = "Culled#6",
                    Offset = new double[3],
                    Empty = true,
                }
            );
            f.Ramp.Parent = holder;
            f.Platform.Parent = holder;
            var culler = new FakeCuller
            {
                Id = "Culled/SimpleCuller#7",
                On = holder,
                Simple = true,
            };
            f.Group.Cullers.Add(culler);
            f.World.PartsAt[Mill + "/Culled/Ramp"] = f.World.PartsAt[Mill + "/Ramp"];
            f.World.PartsAt.Remove(Mill + "/Ramp");
            string Activity(bool enabled) => Mod("mill", Mill, SceneObjects.Structure, active: enabled);
            if (placedByPatch)
                Assert(
                    f.Engine.Apply(
                            Doc(
                                Part("ramp", "Culled/Ramp", outside)
                                    .Replace("\"mode\":\"fixed\"", "\"mode\":\"fixed\",\"separatePart\":true")
                            )
                        )
                        .Outcomes["ramp"]
                        .Applied,
                    "Patch places ramp"
                );
            else
            {
                f.Ramp.Offset = new[] { 404.0, 0, 0 };
                f.World.MapSeparate.Add(f.Ramp);
            }
            Assert(
                f.World.Renders(f.Ramp)
                    && f.World.Renders(f.Platform)
                    && f.Engine.Apply(Doc(Activity(false))).Outcomes["mill"].Applied
                    && !f.World.Renders(f.Platform),
                "Disable hides member"
            );
            FakeGroupWorld.See(f.Group, culler, false);
            Assert(f.World.Renders(f.Ramp) && Near(f.MapOf(f.Ramp).Position, outside), "Separate ignores holder hide");
            var sphere = f.World.Native.Registered.Single(r => r.Owner == f.Ramp && r.Culler == culler);
            FakeGroupWorld.Show(sphere, false);
            Assert(!f.World.Renders(f.Ramp), "Own sphere culls ramp");
            FakeGroupWorld.Show(sphere, true);
            f.Group.Active = false;
            Assert(!f.World.Renders(f.Ramp), "Game switch hides ramp");
            f.Group.Active = true;
            Assert(
                f.Engine.Apply(Doc(Activity(true))).Outcomes["mill"].Applied
                    && f.World.Renders(f.Ramp)
                    && !f.World.Renders(f.Platform),
                "Enable restores culling"
            );
            FakeGroupWorld.See(f.Group, culler, true);
            Assert(f.World.Renders(f.Platform), "Member reappears");
        }
    }

    static void RecordedMembershipIgnoresKeyAndLoadOrder()
    {
        var movedRoot = new[] { 1580.0, 10, 20 };
        foreach (var separate in new[] { true, false })
        {
            var position = separate ? new[] { 1600.0, 10, 20 } : JettyTarget;
            var expected = separate ? position : JettyAt(movedRoot, GroupTurn);
            Fixture Arrange()
            {
                var f = new Fixture(membership: true);
                if (!separate)
                {
                    f.World.SetPartPlacement(f.Jetty, new Placement(new[] { 1600.0, 10, 20 }, JettyTurn));
                    f.World.MapSeparate.Add(f.Jetty);
                }
                return f;
            }
            void CheckOrder(Fixture f) =>
                Assert(
                    f.World.IsSeparatePart(f.Jetty) == separate && Near(f.MapOf(f.Jetty).Position, expected),
                    "Membership preserved: " + Where(f)
                );
            foreach (var partFirst in new[] { true, false })
            {
                var part = Part(partFirst ? "a-jetty" : "b-jetty", "Jetty", position, JettyTurn)
                    .Replace(
                        "\"mode\":\"fixed\"",
                        "\"mode\":\"fixed\",\"separatePart\":" + (separate ? "true" : "false")
                    );
                var group = Group(partFirst ? "b-mill" : "a-mill", movedRoot, GroupTurn);
                var oneFile = Arrange();
                Assert(oneFile.Engine.Apply(Doc(group, part)).Outcomes.Values.All(o => o.Applied), "One file applies");
                CheckOrder(oneFile);
                var twoFiles = Arrange();
                var mods = new[]
                {
                    new LoadedMod(new PatchSource("author/parts", "Parts", "1.0.0"), Doc(part), PatcherDependency),
                    new LoadedMod(new PatchSource("author/groups", "Groups", "1.0.0"), Doc(group), PatcherDependency),
                };
                var results = new PatchRuntime(twoFiles.Engine, new TestDiagnostics(), "0.5.0", "test")
                    .ApplyLoaded(partFirst ? mods : mods.Reverse(), null)
                    .ToArray();
                Assert(
                    results.Length == 2 && results.All(r => NotNull(r.Result).Outcomes.Values.Single().Applied),
                    "Two mods apply"
                );
                CheckOrder(twoFiles);
            }
        }
    }

    static void RemovingSeparatePlacementRestoresMapMembership()
    {
        var f = new Fixture(membership: true);
        var (_, editor, session) = Session(f);
        var outside = new[] { 1600.0, 10, 20 };
        Assert(
            session.Edit(PartId("Jetty"), new Placement(outside, JettyTurn), null).Applied
                && f.World.IsSeparatePart(f.Jetty),
            "Separate"
        );
        Assert(
            session.Edit(GroupId, new Placement(GroupTarget, GroupTurn), null).Applied
                && session.Remove(PartId("Jetty")).Applied
                && !f.World.IsSeparatePart(f.Jetty)
                && Near(f.MapOf(f.Jetty).Position, InGroup(GroupTarget, GroupTurn, new[] { 0.0, 0, -6 }))
                && SameTurn(f.MapOf(f.Jetty).Rotation, GroupTurn),
            "Remove restores map membership"
        );
        editor.Undo();
        Assert(f.World.IsSeparatePart(f.Jetty) && Near(f.MapOf(f.Jetty).Position, outside), "Undo restores separation");
        editor.Redo();
        Assert(
            !f.World.IsSeparatePart(f.Jetty)
                && Near(f.MapOf(f.Jetty).Position, InGroup(GroupTarget, GroupTurn, new[] { 0.0, 0, -6 })),
            "Redo restores map membership again"
        );
        editor.Undo();
        Assert(
            f.World.IsSeparatePart(f.Jetty) && Near(f.MapOf(f.Jetty).Position, outside),
            "Undo after Redo restores separation"
        );
        Assert(
            session
                .Edit(PartId("Jetty"), new Placement(JettyAt(GroupTarget, GroupTurn), JettyTurnAt(GroupTurn)), null)
                .Applied
                && !f.World.IsSeparatePart(f.Jetty)
                && editor.Save() == null,
            "Rejoin saves"
        );
        var savedPart = ((JObject)NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"]))
            .Properties()
            .Single(p => (string?)NotNull(p.Value["target"])["path"] == PartId("Jetty").Path)
            .Value;
        Assert((bool?)NotNull(savedPart["placement"])["separatePart"] == false, "Records rejoined membership");
    }

    static void FailedSeparatePlacementRestoresPreviousMembership()
    {
        var f = new Fixture(membership: true);
        var (_, _, session) = Session(f);
        var original = f.MapOf(f.Jetty);
        var document = session.ScenePatchFileText;
        var outside = new Placement(new[] { 1600.0, 10, 20 }, JettyTurn);
        f.World.ThrowAfterPartPlacement = true;
        var failed = session.Edit(PartId("Jetty"), outside, null);
        Assert(
            !failed.Applied
                && failed.Failure == FailureKind.Restored
                && session.ScenePatchFileText == document
                && !f.World.IsSeparatePart(f.Jetty)
                && Near(f.MapOf(f.Jetty).Position, original.Position)
                && SameTurn(f.MapOf(f.Jetty).Rotation, original.Rotation),
            "Failure restores"
        );
        Assert(
            session.Edit(PartId("Jetty"), outside, null).Applied && f.World.IsSeparatePart(f.Jetty),
            "Retry succeeds"
        );
    }

    static void UnmatchedAndAmbiguousPartPathsFailBeforeMutation()
    {
        var f = new Fixture();
        f.World.PartsAt[Mill + "/Twin"] = new List<object>
        {
            f.Group.Add(new FakePart { Id = "Twin#6", Offset = new[] { 2.0, 0, 2 } }),
            f.Group.Add(new FakePart { Id = "Twin#7", Offset = new[] { 2.0, 0, 3 } }),
        };
        var result = f.Engine.Apply(
            Doc(
                Part("missing", "Shed", JettyTarget),
                Part("twin", "Twin", JettyTarget),
                Part("move-jetty", "Jetty", JettyTarget, JettyTurn)
            )
        );
        Assert(
            !result.Outcomes["missing"].Applied
                && !result.Outcomes["twin"].Applied
                && result.Outcomes["twin"].ResolvedTarget == null
                && result.Outcomes["move-jetty"].Applied
                && f.World.Mutations == 1
                && Near(f.MapOf(f.Jetty).Position, JettyTarget),
            "Bad paths fail cleanly"
        );
        Assert(
            !f
                .Engine.Apply(
                    Doc(
                        Part("group-path", "Jetty")
                            .Replace(ChildObjects.Structure, SceneObjects.Structure)
                            .Replace("\"dependsOn\"", "\"active\":false,\"dependsOn\"")
                    )
                )
                .Outcomes["group-path"]
                .Applied,
            "Part path not group"
        );
    }

    static void RepeatedApplicationAccumulatesNoOffset()
    {
        var f = new Fixture();
        var doc = Doc(Group("move-mill", GroupTarget, GroupTurn), Part("move-jetty", "Jetty", JettyTarget, JettyTurn));
        f.Engine.Apply(doc);
        var first = Final(f);
        Assert(
            f.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied) && Final(f) == first,
            "Repeated apply keeps placements"
        );
        f.World.Origin = 1010;
        Assert(
            new PatchEngine(f.Scene).Apply(doc).Outcomes.Values.All(o => o.Applied)
                && Near(f.MapOf(f.Jetty).Position, JettyAt(GroupTarget, GroupTurn)),
            "Changed origin matches"
        );
    }

    static void CullingFollowsAPartMove()
    {
        var f = new Fixture();
        var far = new[] { 1160.0, 10, 20 };
        Assert(f.Engine.Apply(Doc(Part("far-jetty", "Jetty", far))).Outcomes["far-jetty"].Applied, "Far move applies");
        var root = f.Group.Cullers.Single(c => c.OnRoot);
        var jetty = f.Group.Cullers.Single(c => c.On == f.Jetty);
        Assert(
            root.Radius == 10
                && jetty.Radius == 10
                && NotNull(f.World.Plan).Regions.Any(r => r.CullerId == root.Id && r.Owner == f.Jetty)
                && f.World.Native.Registered.Any(r => r.Culler == root && r.Owner == f.Jetty)
                && Near(jetty.Registered, new[] { 160.0, 10, 20 }),
            "Own sphere and culler refreshed"
        );
        var g = new Fixture();
        g.World.SkipCullingRefresh = true;
        var outcome = g.Engine.Apply(Doc(Part("far-jetty", "Jetty", far))).Outcomes["far-jetty"];
        Assert(
            !outcome.Applied
                && outcome.Failure == FailureKind.Restored
                && Near(g.MapOf(g.Jetty).Position, new[] { 1100.0, 10, 14 })
                && g.Group.Cullers.Single(c => c.OnRoot).Radius == 10
                && Near(g.Group.Cullers.Single(c => c.On == g.Jetty).Registered, new[] { 100.0, 10, 14 })
                && g.World.Native.Registered.Count == 0,
            "Skipped refresh restores"
        );
    }

    static void FailureAfterMutationRestoresThePart()
    {
        foreach (
            var (inject, active) in new (Action<FakeGroupWorld>, bool?)[]
            {
                (w => w.ThrowAfterPartPlacement = true, false),
                (w => w.MoveSibling = true, null),
            }
        )
        {
            var f = new Fixture();
            var platform = (double[])f.Platform.Offset.Clone();
            inject(f.World);
            var outcome = f.Engine.Apply(Doc(Part("move-jetty", "Jetty", JettyTarget, JettyTurn, active))).Outcomes[
                "move-jetty"
            ];
            Assert(
                !outcome.Applied
                    && outcome.Failure == FailureKind.Restored
                    && Near(f.MapOf(f.Jetty).Position, new[] { 1100.0, 10, 14 })
                    && SameTurn(f.MapOf(f.Jetty).Rotation, Identity)
                    && f.Jetty.Active
                    && Near(f.Platform.Offset, platform),
                "Part and sibling restored"
            );
            Assert(
                f.Engine.Apply(Doc(Group("move-mill", GroupTarget, GroupTurn))).Outcomes.Values.Single().Applied
                    && Near(f.MapOf(f.Jetty).Position, InGroup(GroupTarget, GroupTurn, new[] { 0.0, 0, -6 })),
                "Restored part holds no own placement"
            );
        }
    }

    static void ActivityOfACullerSwitchedPartIsRefused()
    {
        var f = new Fixture();
        f.Lamp.Switched = true;
        var outcome = f.Engine.Apply(Doc(Part("hide-lamp", "Lamp", active: false))).Outcomes["hide-lamp"];
        Assert(
            !outcome.Applied && outcome.Failure == FailureKind.Refused && f.World.Mutations == 0 && f.Lamp.Active,
            "Culler-switched part refuses activity"
        );
        Assert(
            f.Engine.Apply(Doc(Part("move-lamp", "Lamp", new[] { 1095.0, 12, 20 }))).Outcomes["move-lamp"].Applied,
            "Placement still edits"
        );
    }

    static void RefusalWithoutDetailStopsEditsAndReleaseRefresh()
    {
        foreach (
            var (name, group, part, edit, code, invalid) in new (
                string,
                Refusal?,
                Refusal?,
                string,
                RefusalCode,
                bool
            )[]
            {
                (
                    "group refused by scene",
                    new Refusal(RefusalCode.Scene),
                    null,
                    Group("move-mill", GroupTarget, GroupTurn),
                    RefusalCode.Scene,
                    false
                ),
                (
                    "group holder refused",
                    new Refusal(RefusalCode.Groups),
                    null,
                    Group("move-mill", GroupTarget, GroupTurn),
                    RefusalCode.Groups,
                    true
                ),
                (
                    "part refused",
                    null,
                    new Refusal(RefusalCode.Parts),
                    Part("move-lamp", "Lamp", new[] { 1095.0, 12, 20 }),
                    RefusalCode.Parts,
                    false
                ),
            }
        )
        {
            var f = new Fixture();
            f.World.Refused = group;
            f.World.PartRefused = part;
            var outcome = f.Engine.Apply(Doc(edit)).Outcomes.Values.Single();
            Assert(
                !outcome.Applied && outcome.Failure == FailureKind.Refused && f.World.Mutations == 0,
                name + ": refusal without detail stops the edit before any mutation"
            );
            Assert(
                outcome.RefusalCode == code,
                name + ": the outcome keeps the refusal code " + code + ": " + outcome.RefusalCode
            );
            Assert(
                (outcome.Cause == FailureCause.InvalidDefinition) == invalid,
                name + ": the outcome is an invalid definition only for a group holder: " + outcome.Cause
            );
            f.World.Refused = null;
            f.World.PartRefused = null;
            Assert(
                f.Engine.Apply(Doc(Part("move-jetty", "Jetty", JettyTarget, JettyTurn))).Outcomes["move-jetty"].Applied,
                name + ": setup part edit applies"
            );
            f.World.Refused = group;
            f.World.PartRefused = part;
            f.World.Plan = null;
            f.Parts.Release(f.Jetty);
            Assert(
                (f.World.Plan == null) == (group != null),
                name + ": part release refreshes culling only when the group is not refused"
            );
        }
    }

    static void NestedPartKeepsItsPlaceInItsParent()
    {
        double[] PostOnJetty(Fixture f) =>
            Plus(f.MapOf(f.Jetty).Position, Turn.Rotate(f.MapOf(f.Jetty).Rotation, new[] { 1.0, 0, 0 }));
        foreach (var undo in new[] { false, true })
        {
            var f = new Fixture();
            var (_, mapEditor, session) = Session(f);
            Assert(
                session.Edit(PartId("Jetty"), new Placement(JettyTarget, JettyTurn), null).Applied
                    && session.Edit(PartId("Jetty/Post"), null, false).Applied
                    && session.Edit(GroupId, new Placement(GroupTarget, GroupTurn), null).Applied,
                "Setup"
            );
            if (undo)
            {
                mapEditor.Undo();
                mapEditor.Undo();
            }
            else
                Assert(session.Edit(PartId("Jetty/Post"), null, true).Applied, "Enable applies");
            Assert(
                f.Post.Active
                    && Near(f.MapOf(f.Post).Position, PostOnJetty(f))
                    && Near(f.MapOf(f.Jetty).Position, undo ? JettyTarget : JettyAt(GroupTarget, GroupTurn)),
                "Nested post keeps place"
            );
        }
        var g = new Fixture();
        var (_, _, edits) = Session(g);
        var postTarget = new[] { 1150.0, 10, 40 };
        Assert(
            edits.Edit(PartId("Jetty/Post"), new Placement(postTarget, Identity), null).Applied
                && edits.Edit(PartId("Jetty"), new Placement(JettyTarget, JettyTurn), null).Applied
                && Near(g.MapOf(g.Post).Position, postTarget),
            "Held post stays"
        );
        Assert(
            edits.Remove(PartId("Jetty/Post")).Applied && Near(g.MapOf(g.Post).Position, PostOnJetty(g)),
            "Remove post returns to jetty"
        );
        Assert(
            edits.Remove(PartId("Jetty")).Applied
                && Near(g.MapOf(g.Jetty).Position, new[] { 1100.0, 10, 14 })
                && Near(g.MapOf(g.Post).Position, new[] { 1101.0, 10, 14 }),
            "Remove jetty returns both"
        );
    }

    static void CullerSwitchedPartKeepsTheCullersState()
    {
        var f = new Fixture();
        f.Lamp.Switched = true;
        var (_, _, session) = Session(f);
        Assert(
            session.Edit(PartId("Lamp"), new Placement(new[] { 1095.0, 12, 20 }, Identity), null).Applied,
            "Move applies"
        );
        f.Lamp.Active = false;
        f.Lamp.Shown = false;
        Assert(
            session.Edit(PartId("Lamp"), new Placement(new[] { 1094.0, 12, 20 }, Identity), null).Applied
                && !f.Lamp.Active,
            "Move keeps culler state"
        );
        f.Lamp.Active = true;
        f.Lamp.Shown = true;
        Assert(
            session.Remove(PartId("Lamp")).Applied
                && f.Lamp.Active
                && Near(f.MapOf(f.Lamp).Position, new[] { 1097.0, 12, 20 }),
            "Remove keeps culler state"
        );

        var g = new Fixture();
        g.Lamp.Switched = true;
        g.Lamp.Active = false;
        var (store, editor, edits) = Session(g);
        Assert(
            edits.Edit(PartId("Lamp"), new Placement(new[] { 1095.0, 12, 20 }, Identity), null).Applied
                && !g.Lamp.Active,
            "Initial move keeps off"
        );
        g.Lamp.Active = true;
        Assert(
            edits.Edit(PartId("Lamp"), new Placement(new[] { 1094.0, 12, 20 }, Identity), null).Applied
                && g.Lamp.Active
                && editor.Save() == null,
            "Second move keeps on"
        );
        var saved = NotNull(JObject.Parse(NotNull(store.Patch))["modifications"]).Children<JProperty>().Single().Value;
        Assert(saved["placement"] != null && saved["active"] == null, "No active key written");
        var reloaded = new Fixture();
        reloaded.Lamp.Switched = true;
        reloaded.Lamp.Active = false;
        Assert(
            reloaded.Engine.Apply(NotNull(store.Patch)).Outcomes.Values.Single().Applied
                && !reloaded.Lamp.Active
                && Near(reloaded.MapOf(reloaded.Lamp).Position, new[] { 1094.0, 12, 20 }),
            "Reload preserves culler state"
        );
    }

    static void EditOfAPartWithAChildLeavesTheInventoryCurrent()
    {
        foreach (var objectOnly in new[] { false, true })
        {
            var f = new Fixture { ObjectOnly = objectOnly };
            var (_, _, session) = Session(f);
            var inventory = new SceneInventory(f);
            inventory.Refresh();
            SceneObservation Entry(object handle) => inventory.Entries.Single(e => ReferenceEquals(e.Handle, handle));
            foreach (
                var (name, edit, handle) in new (string, Func<bool>, object)[]
                {
                    (
                        "moving jetty",
                        () => session.Edit(PartId("Jetty"), new Placement(JettyTarget, JettyTurn), null).Applied,
                        f.Jetty
                    ),
                    ("disabling jetty", () => session.Edit(PartId("Jetty"), null, false).Applied, f.Jetty),
                    (
                        "moving group",
                        () => session.Edit(GroupId, new Placement(GroupTarget, GroupTurn), null).Applied,
                        f.Group
                    ),
                }
            )
            {
                Assert(edit() && inventory.Reobserved(Entry(handle)) != null, name);
                inventory.CheckFreshness();
                if (objectOnly)
                {
                    Assert(inventory.IsStale, "ObjectOnly leaves Post stale");
                    break;
                }
                Assert(!inventory.IsStale, "Inventory stays current after " + name);
            }
        }
    }

    static void PartsTheGameAnimatesDoNotMakeTheInventoryStale()
    {
        var world = new Node(
            "World",
            Node.Scenery(
                new Node(
                    "Whittier",
                    new Node(
                        "Whittier Saw Mill",
                        new Node("Ramp").Solid(),
                        new Node(
                            "Clock",
                            new Node("Minutes", new Node("Hand", new Node("Tip").Solid()).Solid().Driven())
                        ).Solid()
                    )
                )
            )
        );
        var parts = SceneObjectRules.Parts(SceneObjectRules.Classify(world));
        PartVerdict? At(string name) => parts.SingleOrDefault(v => v.Path == Mill + "/" + name);
        Assert(
            At("Clock/Minutes/Hand")?.Disposition == PartDisposition.NotListed
                && At("Clock/Minutes/Hand")?.Rule == PartRule.Animated
                && At("Clock/Minutes/Hand/Tip")?.Rule == PartRule.Animated
                && At("Clock")?.Disposition == PartDisposition.Part
                && At("Ramp")?.Disposition == PartDisposition.Part,
            "Animated transform excluded"
        );

        var f = new Fixture();
        var (_, _, session) = Session(f);
        var hand = f.Group.Add(
            new FakePart
            {
                Id = "Clock/Minutes/Hand#7",
                Offset = new[] { 2.0, 3, 0 },
                Animated = true,
            }
        );
        var inventory = new SceneInventory(f);
        inventory.Refresh();
        Assert(!inventory.Entries.Any(e => ReferenceEquals(e.Handle, hand)), "Animated hand not listed");
        hand.Rotation = Turn.Yaw(90);
        inventory.CheckFreshness();
        Assert(!inventory.IsStale, "Animated rotation not stale");
        Assert(session.Edit(GroupId, new Placement(GroupTarget, GroupTurn), null).Applied, "Group moves");
        hand.Rotation = Turn.Yaw(180);
        Assert(
            session.Edit(GroupId, new Placement(Plus(GroupTarget, new[] { 1.0, 0, 0 }), GroupTurn), null).Applied
                && inventory.Reobserved(inventory.Entries.Single(e => ReferenceEquals(e.Handle, f.Group))) != null,
            "Group moves again"
        );
        inventory.CheckFreshness();
        Assert(!inventory.IsStale, "Inventory current");
        var groups = new SceneObjects(f.World, holds: f.Holds);
        var captured = groups.Capture(f.Group);
        hand.Rotation = Turn.Yaw(270);
        Assert(groups.Restore(f.Group, captured), "Restore ignores animated hand");
        f.Ramp.Offset = new[] { 4.0, 0, 2 };
        Assert(!groups.Restore(f.Group, captured), "Restore detects moved sibling");
        f.Ramp.Offset = new[] { 4.0, 0, 0 };
        inventory.CheckFreshness();
        Assert(!inventory.IsStale, "Current before edit");
        f.Ramp.Offset = new[] { 4.0, 0, 2 };
        inventory.CheckFreshness();
        Assert(inventory.IsStale, "Native edit makes stale");
    }
}
