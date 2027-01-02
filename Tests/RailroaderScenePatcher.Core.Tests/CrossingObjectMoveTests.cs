// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

static class CrossingObjectMoveTests
{
    const string Scene = "BushnellWhittier",
        AlarkaPath = "World/Large Scenery/Alarka Jct/Crossing Unprotected (1)",
        OldRiverPath = "World/Roads Bryson/Old River Rd/Crossing Unprotected";
    const string Nw = "Sign-Crossing0 (1)",
        Se = "Sign-Crossing0 (2)";

    static string N(IEnumerable<double> values) =>
        String.Join(",", values.Select(v => Math.Round(v, 3).ToString("R", CultureInfo.InvariantCulture)));

    static readonly double[] Identity =  { 0, 0, 0, 1 },
        Quarter = Turn.Yaw(90),
        Home =  { 1620, 9, 1211 },
        Shifted =  { 1630, 9, 1216 },
        AtNewSiding =  { 5200, 14, 5900 },
        OldRiverHome =  { 5350, 10, 5747 },
        Aside =  { 1700, 9, 1290 },
        AtDepot =  { 7400, 11, 2100 };
    static readonly string[] PatcherDependency = { "crankyant/scene-patcher" };

    static bool SameTurn(IReadOnlyList<double> a, IReadOnlyList<double> b) =>
        Math.Abs(Math.Abs(a.Zip(b, (x, y) => x * y).Sum()) - 1) < 1e-6;

    static double[] Plus(double[] a, double[] b) => new[] { a[0] + b[0], a[1] + b[1], a[2] + b[2] };

    static double[] Minus(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };

    static double[] At(double[] position, double[] turn, double[] offset) => Plus(position, Turn.Rotate(turn, offset));

    internal sealed class Node
    {
        public required string Name;
        public string? PadId,
            Binding;
        public Node? Parent;
        public readonly List<Node> Kids = new List<Node>();
        public double[] Position =  { 0, 0, 0 },
            Rotation =  { 0, 0, 0, 1 };
        public bool Active = true,
            Crossbuck,
            Pad,
            ModObject,
            BuiltApart;

        public Node Add(Node kid)
        {
            kid.Parent = this;
            Kids.Add(kid);
            return kid;
        }

        public string Path => Parent == null ? Name : Parent.Path + "/" + Name;

        public IEnumerable<Node> Below()
        {
            foreach (var kid in Kids)
            {
                yield return kid;
                foreach (var deeper in kid.Below())
                    yield return deeper;
            }
        }

        public bool IsBelow(Node above)
        {
            for (var p = Parent; p != null; p = p.Parent)
                if (p == above)
                    return true;
            return false;
        }

        public bool IsCrossing => Kids.Any(k => k.Pad || k.Crossbuck);
        public Node? Top => Crossbuck ? this : Parent?.Top;
    }

    internal sealed class Tree : IGroupWorld
    {
        public readonly List<Node> Roots = new List<Node>();
        public readonly Dictionary<Node, double[]> Homes = new Dictionary<Node, double[]>();
        public int Mutations;
        public bool ThrowAfterMove,
            BlockRestore,
            KeepRestoreBlocked,
            SupportsMembership;
        readonly Dictionary<object, bool> membership = new Dictionary<object, bool>();
        public Refusal? GroupRefusal;
        public IEnumerable<Node> All => Roots.SelectMany(r => new[] { r }.Concat(r.Below()));

        public static Placement World(Node node)
        {
            if (node.Parent == null)
                return new Placement((double[])node.Position.Clone(), (double[])node.Rotation.Clone());
            var above = World(node.Parent);
            return new Placement(
                At(above.Position, above.Rotation, node.Position),
                Turn.Multiply(above.Rotation, node.Rotation)
            );
        }

        public static void SetWorld(Node node, Placement placement)
        {
            if (node.Parent == null)
            {
                node.Position = (double[])placement.Position.Clone();
                node.Rotation = (double[])placement.Rotation.Clone();
                return;
            }
            var above = World(node.Parent);
            var inverse = Turn.Inverse(above.Rotation);
            node.Position = Turn.Rotate(inverse, Minus(placement.Position, above.Position));
            node.Rotation = Turn.Multiply(inverse, placement.Rotation);
        }

        public IEnumerable<string> MapIds => new[] { "map" };

        public IReadOnlyList<object> Find(string scene, string path) =>
            All.Where(n => n.Crossbuck && n.Path == path).Cast<object>().ToList();

        public IReadOnlyList<CrossbuckPadIdentity> CrossbucksAt(string scene, string path) =>
            All.Where(n => n.Crossbuck && n.Path == path)
                .Select(n =>
                {
                    var id = n.Parent?.Kids.FirstOrDefault(k => k.Pad)?.PadId;
                    return new CrossbuckPadIdentity(n, id, NotNull(id));
                })
                .ToList();

        public Refusal? Refusal(object group) => GroupRefusal;

        public Refusal? DisableRefusal(object target) => null;

        public GroupObservation Observe(object group)
        {
            var root = (Node)group;
            var at = World(root);
            var inverse = Turn.Inverse(at.Rotation);
            var parts = root.Below()
                .Select(
                    (n, i) =>
                    {
                        var w = World(n);
                        return new GroupPart(
                            n.Path.Substring(root.Path.Length) + "#" + i,
                            Turn.Rotate(inverse, Minus(w.Position, at.Position)),
                            Turn.Multiply(inverse, w.Rotation),
                            n.Active,
                            false,
                            n,
                            n.Parent == root ? null : n.Parent,
                            separate: !IsSeparatePart(root) && IsSeparatePart(n)
                        );
                    }
                );
            return new GroupObservation(
                new ObjectState(at, root.Active),
                parts.ToList(),
                Array.Empty<GroupCuller>(),
                root.Parent
            );
        }

        public void SetActive(object group, bool active)
        {
            Mutations++;
            ((Node)group).Active = active;
        }

        public void SetPlacement(object group, Placement placement)
        {
            Mutations++;
            var apart = ((Node)group).Kids.Where(IsSeparatePart).Select(kid => (kid, World(kid))).ToList();
            SetWorld((Node)group, placement);
            foreach (var (kid, at) in apart)
                SetWorld(kid, at);
        }

        public IReadOnlyList<object> FindParts(string scene, string path) =>
            All.Where(n => !n.Crossbuck && n.Top != null && n.Path == path).Cast<object>().ToList();

        public Refusal? PartRefusal(object part) => null;

        public Refusal? ActivityRefusal(object part) => null;

        public Refusal? PlacementRefusal(object target) => null;

        public PartObservation ObservePart(object part)
        {
            var n = (Node)part;
            var g = NotNull(n.Top);
            return new PartObservation(
                new ObjectState(World(n), n.Active),
                g,
                Observe(g),
                n.Parent,
                World(NotNull(n.Parent))
            );
        }

        public void SetPartActive(object part, bool active)
        {
            Mutations++;
            ((Node)part).Active = active;
        }

        public void SetPartPlacement(object part, Placement placement)
        {
            Mutations++;
            SetWorld((Node)part, placement);
        }

        public void RefreshCulling(object group, CullingPlan plan) { }

        public IReadOnlyList<IReadOnlyList<double>> Presence(object part, IReadOnlyList<object> without) =>
            Array.Empty<IReadOnlyList<double>>();

        public IReadOnlyList<double> Anchor(object part) => World((Node)part).Position;

        public bool Below(object part, object above) => part is Node n && above is Node a && n.IsBelow(a);

        public bool Alive(object handle) => handle is Node n && All.Contains(n);

        static Node? CrossingOf(object handle) =>
            handle is Node n && n.Crossbuck && n.Parent != null && n.Parent.IsCrossing ? n.Parent : null;

        public object? FrameAbove(object handle) => IsSeparatePart(handle) ? null : CrossingOf(handle);

        public object? ModObjectOf(object handle)
        {
            for (var n = handle as Node; n != null; n = n.Parent)
                if (n.ModObject)
                    return n;
            return null;
        }

        public Placement PlacementOf(object handle) => World((Node)handle);

        public object? PartGroup(object part) => SupportsMembership ? CrossingOf(part) : null;

        public bool IsSeparatePart(object part) =>
            PartMembership(part)
            ?? (
                part is Node node
                && (SupportsMembership && node.BuiltApart || node.Parent != null && IsSeparatePart(node.Parent))
            );

        public bool? SeparateAt(object part, Placement inMap, Func<object, bool> held) =>
            ((Node?)PartGroup(part))?.Kids.Any(other =>
                other != part
                && other.Crossbuck
                && !IsSeparatePart(other)
                && !SceneObjectRules.WithinGroupRange(inMap.Position, World(other).Position)
            );

        public bool? PartMembership(object part) => membership.TryGetValue(part, out var separate) ? separate : null;

        public void SetPartMembership(object part, bool? separate)
        {
            if (separate.HasValue)
                membership[part] = separate.Value;
            else
                membership.Remove(part);
        }

        public Refusal? GroupActivityRefusal(object group) => null;

        public object? MarkerGroup(object target) => null;

        public Placement? MarkerParentPlacement(object target) => null;

        public IReadOnlyList<object> Stays(object group) =>
            ((Node)group).Below().Where(n => n.Pad).Cast<object>().ToList();

        public void SetPlacementKeeping(object group, Placement placement, IReadOnlyList<object> kept)
        {
            if (BlockRestore)
                throw new InvalidOperationException("injected restore failure");
            var standing = kept.Cast<Node>().Select(n => (n, World(n))).ToList();
            SetPlacement(group, placement);
            if (ThrowAfterMove)
            {
                ThrowAfterMove = false;
                if (KeepRestoreBlocked)
                    BlockRestore = true;
                throw new InvalidOperationException("injected after the crossing moved");
            }
            foreach (var (node, at) in standing)
                SetWorld(node, at);
        }
    }

    sealed class Crossings : ICrossingObjectWorld
    {
        readonly Tree tree;

        public Crossings(Tree tree)
        {
            this.tree = tree;
        }

        public IEnumerable<string> MapIds => tree.MapIds;

        public IReadOnlyList<object> Find(string scene, string path) =>
            tree.All.Where(n => n.IsCrossing && n.Path == path).Cast<object>().ToList();

        public IReadOnlyList<string> PadMarkerIds(object crossing) =>
            ((Node)crossing).Kids.Where(k => k.Pad && k.PadId != null).Select(k => NotNull(k.PadId)).ToList();

        public double[] Position(object crossing) => Tree.World((Node)crossing).Position;

        public double[] Rotation(object crossing) => Tree.World((Node)crossing).Rotation;

        public bool Active(object crossing) => ((Node)crossing).Active;
    }

    internal sealed class Builder : ModObjectHost, ITrackPoseScene
    {
        readonly Tree tree;

        public Builder(Tree tree)
        {
            this.tree = tree;
        }

        public override bool SupportsPads => true;

        public TrackPose? Pose;

        public bool HasTrackGraph => true;

        public IReadOnlyList<double> SegmentLengths(string segment) => new[] { 1000.0 };

        public bool HasNode(string node) => true;

        public TrackPose TrackPose(FollowAnchor anchor) => Pose ?? throw new NotSupportedException();

        public TrackLocation TrackAt(double[] position) => new TrackLocation("Nnew", "a", 20);

        public SegmentBuild? BuildOf(string segment) => null;

        public override double[] PlacedPadPosition(object crossing, object pad, Placement placement) =>
            At(placement.Position, placement.Rotation, ((Node)pad).Position);

        public override object BuildPad(
            TargetIdentity identity,
            object source,
            Placement placement,
            string id,
            TrackLocation location
        ) => throw new NotSupportedException();

        public override object BuildCrossing(
            TargetIdentity identity,
            object source,
            Placement placement,
            IReadOnlyList<string> ids,
            IReadOnlyList<TrackLocation> locations
        )
        {
            var copy = (Node)Build(identity, source, placement, null, ids);
            var pads = copy.Kids.Where(k => k.Pad).ToList();
            for (var i = 0; i < pads.Count; i++)
                pads[i].Binding = $"{locations[i].Segment}/{locations[i].End}/{locations[i].Distance}";
            return copy;
        }

        public override string? BuildOf(object source) => "v1:" + ((Node)source).Below().Count();

        public override IReadOnlyList<object> PartMarkers(object source) =>
            source is Node n && n.IsCrossing ? n.Kids.Where(k => k.Pad).Cast<object>().ToList() : new List<object>();

        public override object Build(TargetIdentity identity, object source, Placement placement, string? markerId) =>
            Build(identity, source, placement, markerId, Array.Empty<string>());

        public override object Build(
            TargetIdentity identity,
            object source,
            Placement placement,
            string? markerId,
            IReadOnlyList<string> partMarkerIds
        )
        {
            var from = (Node)source;
            if (tree.All.Any(n => n.Path == identity.Path))
                throw new InvalidOperationException(ModObjects.Taken);
            Node Copy(Node n)
            {
                var made = new Node
                {
                    Name = n.Name,
                    Position = (double[])n.Position.Clone(),
                    Rotation = (double[])n.Rotation.Clone(),
                    Active = n.Active,
                    Crossbuck = n.Crossbuck,
                    Pad = n.Pad,
                    PadId = n.PadId,
                    Binding = n.Binding,
                };
                foreach (var kid in n.Kids.Where(kid => !kid.ModObject))
                    made.Add(Copy(kid));
                return made;
            }
            var copy = Copy(from);
            var above = tree.All.SingleOrDefault(n =>
                n.IsCrossing && n == from.Parent && n.Path == ModObjects.ParentOf(identity.Path)
            );
            copy.Name = above == null ? identity.Path : ModObjects.NameOf(identity.Path);
            copy.ModObject = true;
            above?.Add(copy);
            copy.BuiltApart =
                above != null
                && !above.Kids.All(kid =>
                    !kid.Crossbuck
                    || kid.ModObject
                    || SceneObjectRules.WithinGroupRange(
                        placement.Position,
                        Plus(tree.Homes.GetValueOrDefault(above, Tree.World(above).Position), kid.Position)
                    )
                );
            Tree.SetWorld(copy, placement);
            var pads = copy.Kids.Where(k => k.Pad).ToList();
            for (var i = 0; i < pads.Count; i++)
            {
                pads[i].PadId = partMarkerIds[i];
                pads[i].Binding = null;
            }
            if (above == null)
                tree.Roots.Add(copy);
            return copy;
        }

        public override void Remove(object modObject) =>
            (((Node)modObject).Parent?.Kids ?? tree.Roots).Remove((Node)modObject);
    }

    sealed class PadIds : SceneTargetHandler
    {
        readonly Tree tree;

        public PadIds(Tree tree)
        {
            this.tree = tree;
        }

        public override bool SupportsMarkerId => true;
        public override IEnumerable<string> MapIds => tree.MapIds;
        public override Capability Capability => Capability.Unchecked;

        public override IReadOnlyList<object> Resolve(TargetIdentity identity) => Array.Empty<object>();

        public override void Preflight(object target) { }

        public override object Capture(object target) => target;

        public override ObjectState Read(object target) => new ObjectState(null, null);

        public override void Apply(object target, ObjectState state) { }

        public override bool Restore(object target, object snapshot) => true;

        public override IReadOnlyList<MarkerIdUser> MarkerIdUsers(object target, string id) =>
            tree.All.Where(n => n.PadId == id).Select(n => new MarkerIdUser(n.Path)).ToList();

        public override bool RewritesRegistration(object target, ObjectState state) => false;

        public override MarkerIdProblem? MarkerIdRefusal(object target, string id) => null;

        public override MarkerIdProblem? NewMarkerIdRefusal(object source, string id) =>
            tree.All.Any(n => n.PadId == id)
                ? new MarkerIdProblem(MarkerIdProblemKind.Taken, "The marker ID is taken")
                : null;
    }

    internal sealed class Inspection : FakeInspectionScene
    {
        readonly Tree tree;

        public Inspection(Tree tree)
        {
            this.tree = tree;
        }

        public override IEnumerable<string> MapIds => tree.MapIds;

        string? Shared(Node crossing) =>
            tree.All.Count(n => n.IsCrossing && n.Path == crossing.Path) > 1
                ? crossing.Kids.FirstOrDefault(k => k.Pad)?.PadId
                : null;

        public SceneObservation Of(Node n)
        {
            var at = Tree.World(n);
            if (n.IsCrossing)
                return new SceneObservation(
                    n,
                    CrossingObjectScene.Identity(Scene, n.Path, Shared(n)),
                    FamilyId.CrossingObject,
                    n.Active,
                    at.Position,
                    at.Rotation,
                    Array.Empty<ObservedBinding>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    "Move the whole crossing",
                    new SceneObservationDetails { Category = SceneCategory.GradeCrossing }
                );
            if (n.Crossbuck)
                return new SceneObservation(
                    n,
                    new TargetIdentity(
                        Scene,
                        n.Path,
                        SceneObjects.ComponentType,
                        SceneObjects.Structure,
                        Shared(NotNull(n.Parent))
                    ),
                    FamilyId.SceneObject,
                    n.Active,
                    at.Position,
                    at.Rotation,
                    Array.Empty<ObservedBinding>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    "Move this crossbuck",
                    new SceneObservationDetails { Category = SceneCategory.GradeCrossing, Crossbuck = true }
                );
            return new SceneObservation(
                n,
                new TargetIdentity(Scene, n.Path, "Track.TrackMarker", CrossingPadScene.Structure),
                FamilyId.CrossingPad,
                n.Active,
                at.Position,
                at.Rotation,
                Array.Empty<ObservedBinding>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                "Bind this pad",
                new SceneObservationDetails
                {
                    MarkerBindings = new[]
                    {
                        SceneObservation.MarkerIdBinding(n.PadId, "Generic"),
                        ObservedBinding.Sentence("Marker segment=" + n.Binding),
                    },
                    MarkerId = n.PadId,
                }
            );
        }

        public override IEnumerable<SceneObservation> Discover() =>
            tree.All.Where(n => n.IsCrossing || n.Crossbuck || n.Pad).Select(Of).ToList();

        public override SceneObservation? Observe(object handle, TargetIdentity identity) =>
            handle is Node n && tree.All.Contains(n) ? Of(n) : null;
    }

    internal sealed class Fixture : IDisposable
    {
        public readonly Tree Tree = new Tree();
        public readonly Node Alarka,
            NwSign,
            SeSign,
            NwPost,
            Pad;
        public readonly Node[] OldRiver;
        public readonly PartHolds Holds = new PartHolds();
        public readonly SceneCapabilities Scene;
        public readonly CrossingObjectScene Crossing;
        public readonly PatchEngine Engine;
        internal readonly Builder Tracks;

        public Fixture(bool wholeMove = true)
        {
            Alarka = new Node { Name = AlarkaPath, Position = (double[])Home.Clone() };
            NwSign = Alarka.Add(
                new Node
                {
                    Name = Nw,
                    Crossbuck = true,
                    Position = new[] { -8.0, 0, 8 },
                    Rotation = Turn.Yaw(45),
                }
            );
            NwPost = NwSign.Add(new Node { Name = "Post", Position = new[] { 0.0, 0, 0.5 } });
            SeSign = Alarka.Add(
                new Node
                {
                    Name = Se,
                    Crossbuck = true,
                    Position = new[] { 8.0, 0, -8 },
                    Rotation = Turn.Yaw(225),
                }
            );
            SeSign.Add(new Node { Name = "Post", Position = new[] { 0.0, 0, 0.5 } });
            Pad = Alarka.Add(
                new Node
                {
                    Name = "Crossing Pad",
                    Pad = true,
                    PadId = "Malk",
                    Binding = "Nnew/a/5",
                }
            );
            Tree.Roots.Add(Alarka);
            OldRiver = Enumerable
                .Range(0, 3)
                .Select(i =>
                {
                    var crossing = new Node
                    {
                        Name = OldRiverPath,
                        Position = new double[] { 5350 + 700 * i, 10, 5747 },
                    };
                    crossing.Add(
                        new Node
                        {
                            Name = Nw,
                            Crossbuck = true,
                            Position = new[] { -6.0, 0, 6 },
                        }
                    );
                    crossing.Add(
                        new Node
                        {
                            Name = Se,
                            Crossbuck = true,
                            Position = new[] { 6.0, 0, -6 },
                        }
                    );
                    crossing.Add(
                        new Node
                        {
                            Name = "Crossing Pad",
                            Pad = true,
                            PadId = "Mold" + (i + 1),
                            Binding = "Sold/a/" + (20 + 10 * i),
                        }
                    );
                    Tree.Roots.Add(crossing);
                    return crossing;
                })
                .ToArray();
            foreach (var crossing in Tree.Roots)
                Tree.Homes[crossing] = Fixture.Where(crossing);
            var builder = Tracks = new Builder(Tree);
            Scene = new SceneCapabilities(() => Tree.MapIds, new Inspection(Tree))
            {
                ModObjectWorld = builder,
                Tracks = builder,
            };
            Scene.Add(
                Crossing = new CrossingObjectScene(
                    new Crossings(Tree),
                    Capability.Unchecked,
                    wholeMove ? new WholeMove(Tree, Holds) : null
                )
            );
            Scene.Add(new SceneObjects(Tree, Capability.Unchecked, Holds));
            Scene.Add(new ChildObjects(Tree, Holds));
            Scene.Add(new PadIds(Tree));
            Engine = new PatchEngine(Scene);
        }

        public void Dispose() => Scene.Dispose();

        public PatchEditingSession Session(out Store store, out NativeMapEditor editor)
        {
            store = new Store();
            editor = new NativeMapEditor();
            var session = new PatchEditingSession(Engine, editor, store, LoadedMod.PatcherId, "author/pack");
            editor.Session = session;
            return session;
        }

        public static double[] Where(Node n) => Tree.World(n).Position;

        public static double[] Facing(Node n) => Tree.World(n).Rotation;

        public string Layout() =>
            String.Join("; ", new[] { Alarka, NwSign, NwPost, SeSign, Pad }.Select(n => n.Name + "=" + N(Where(n))));

        public bool Together(Node crossing, double[] position, double[] turn) =>
            crossing
                .Below()
                .Where(n => !n.Pad)
                .All(n =>
                    Near(Where(n), At(position, turn, Serialized[n].Item1))
                    && SameTurn(Facing(n), Turn.Multiply(turn, Serialized[n].Item2))
                );

        public readonly Dictionary<Node, Tuple<double[], double[]>> Serialized =
            new Dictionary<Node, Tuple<double[], double[]>>();

        public void Remember()
        {
            foreach (var crossing in Tree.Roots)
            {
                var at = Tree.World(crossing);
                var inverse = Turn.Inverse(at.Rotation);
                foreach (var n in crossing.Below())
                {
                    var w = Tree.World(n);
                    Serialized[n] = Tuple.Create(
                        Turn.Rotate(inverse, Minus(w.Position, at.Position)),
                        Turn.Multiply(inverse, w.Rotation)
                    );
                }
            }
        }
    }

    static TargetIdentity CrossingId(string path = AlarkaPath, string? padMarkerId = null) =>
        CrossingObjectScene.Identity(Scene, path, padMarkerId);

    static TargetIdentity CrossbuckId(string crossing, string name, string? padMarkerId = null) =>
        new TargetIdentity(
            Scene,
            crossing + "/" + name,
            SceneObjects.ComponentType,
            SceneObjects.Structure,
            padMarkerId
        );

    static TargetIdentity PostId(string crossing, string name) =>
        new TargetIdentity(Scene, crossing + "/" + name + "/Post", ChildObjects.ComponentType, ChildObjects.Structure);

    static string MoveCrossing(
        string id,
        double[] position,
        double[]? rotation = null,
        string path = AlarkaPath,
        string? padMarkerId = null,
        string extra = ""
    ) =>
        $"\"{id}\":{{\"target\":{{\"scene\":\"{Scene}\",\"path\":\"{path}\",\"component\":\"{CrossingObjectScene.ComponentType}\",\"structure\":\"{CrossingObjectScene.Structure}\""
        + (padMarkerId == null ? "" : ",\"padMarkerId\":\"" + padMarkerId + "\"")
        + "},"
        + FixedPlacement(position, rotation)
        + extra
        + ",\"dependsOn\":[]}";

    static string MoveCrossbuck(string id, string name, double[] position, double[]? rotation = null) =>
        $"\"{id}\":{{\"target\":{{\"scene\":\"{Scene}\",\"path\":\"{AlarkaPath}/{name}\",\"component\":\"UnityEngine.Transform\",\"structure\":\"{SceneObjects.Structure}\"}},{FixedPlacement(position, rotation)},\"dependsOn\":[]}}";

    static Outcome ApplyOne(Fixture f, string items) => f.Engine.Apply(Doc(items)).Outcomes.Values.Single();

    public static void Run()
    {
        AWholeMoveCarriesTheCrossbucksAboutTheCrossing();
        PadsStayAndKeepTheirTrackBinding();
        ACrossbuckWithItsOwnPlacementMovesWithTheCrossing();
        OwnPlacementsReachTheSamePlaceInEitherKeyOrderAndInTwoFiles();
        RemovalReturnsACrossbuckToItsPlaceInTheMovedCrossing();
        CrossingsAtASharedPathMoveOneAtATime();
        ADuplicatedCrossingMovesAndRotatesAsAWhole();
        RefusalsAndAFailureLeaveTheCrossingAsItWas();
        AFollowingCrossingMovesOnceWhenTheTrackMoves();
        AnAddedCrossbuckStandsWithItsCrossing(AlarkaPath, null, Home, Shifted, Aside);
        AnAddedCrossbuckStandsWithItsCrossing(AlarkaPath, null, Home, AtNewSiding, AtDepot);
        AnAddedCrossbuckStandsWithItsCrossing(OldRiverPath, "Mold1", OldRiverHome, Shifted, AtDepot);
        HistorySaveAndReload();
        TheNodeEditIsPinnedToTheInventory();
        TheGizmoMovesTheWholeCrossing();
        Console.WriteLine("PASS: crossing object moves");
    }

    static void AWholeMoveCarriesTheCrossbucksAboutTheCrossing()
    {
        foreach (
            var (name, place, turn, nwSign, seSign) in new[]
            {
                ("move", Shifted, Identity, new[] { 1622.0, 9, 1224 }, new[] { 1638.0, 9, 1208 }),
                ("rotation", Home, Quarter, new[] { 1628.0, 9, 1219 }, new[] { 1612.0, 9, 1203 }),
            }
        )
        {
            var f = new Fixture();
            f.Remember();
            Assert(
                ApplyOne(f, MoveCrossing("whole-" + name, place, turn)).Applied
                    && Near(Fixture.Where(f.Alarka), place)
                    && f.Together(f.Alarka, place, turn)
                    && Near(Fixture.Where(f.NwSign), nwSign)
                    && Near(Fixture.Where(f.SeSign), seSign)
                    && SameTurn(Fixture.Facing(f.NwSign), Turn.Multiply(turn, Turn.Yaw(45))),
                "A whole " + name + " carries the crossbucks about the crossing"
            );
        }
    }

    static void PadsStayAndKeepTheirTrackBinding()
    {
        var f = new Fixture();
        var pad = Tree.World(f.Pad);
        Assert(
            ApplyOne(f, MoveCrossing("move-crossing", Shifted, Quarter)).Applied
                && Near(Tree.World(f.Pad).Position, pad.Position)
                && SameTurn(Tree.World(f.Pad).Rotation, pad.Rotation)
                && f.Pad.Binding == "Nnew/a/5"
                && f.Pad.PadId == "Malk"
                && f.OldRiver.All(c =>
                    Near(Tree.World(c).Position, new double[] { 5350 + 700 * Array.IndexOf(f.OldRiver, c), 10, 5747 })
                ),
            "Pad keeps track binding while other crossings stay"
        );
    }

    static void ACrossbuckWithItsOwnPlacementMovesWithTheCrossing()
    {
        var f = new Fixture();
        var session = f.Session(out _, out _);
        var held = new[] { 1610.0, 9, 1222 };
        var post = new[] { 1611.0, 9, 1222 };
        Assert(
            session.Edit(CrossbuckId(AlarkaPath, Nw), new Placement(held, Identity), null).Applied
                && Near(Fixture.Where(f.NwSign), held)
                && session.Edit(PostId(AlarkaPath, Se), new Placement(post, Identity), null).Applied
                && session.Edit(CrossingId(), new Placement(Shifted, Quarter), null).Applied,
            "Crossbuck, post, and crossing moves apply"
        );
        Assert(
            Near(Fixture.Where(f.NwSign), new[] { 1641.0, 9, 1226 })
                && SameTurn(Fixture.Facing(f.NwSign), Quarter)
                && Near(
                    Fixture.Where(f.NwPost),
                    Plus(Fixture.Where(f.NwSign), Turn.Rotate(Quarter, new[] { 0.0, 0, 0.5 }))
                )
                && Near(Fixture.Where(f.SeSign.Kids.Single()), At(Shifted, Quarter, Minus(post, Home))),
            "Held crossbuck and posts move and turn with crossing"
        );
        var crossbuck = NotNull(JObject.Parse(NotNull(session.ScenePatchFileText))["modifications"])
            .Children<JProperty>()
            .Select(p => (JObject)p.Value)
            .Single(m => NotNull((string?)NotNull(m["target"])["path"]).EndsWith("/" + Nw, StringComparison.Ordinal));
        Assert(
            Near(NotNull(NotNull(crossbuck["placement"])["position"]).Select(v => (double)v).ToArray(), held)
                && session
                    .Edit(CrossbuckId(AlarkaPath, Nw), new Placement(new[] { 1645.0, 9, 1226 }, Quarter), null)
                    .Applied
                && Near(Fixture.Where(f.NwSign), new[] { 1645.0, 9, 1226 }),
            "File stores relative crossbuck placement and subsequent edit uses map placement"
        );
    }

    static void OwnPlacementsReachTheSamePlaceInEitherKeyOrderAndInTwoFiles()
    {
        var held = new[] { 1610.0, 9, 1222 };
        var finals = new[]
        {
            Doc(MoveCrossing("a-crossing", Shifted, Quarter), MoveCrossbuck("b-crossbuck", Nw, held)),
            Doc(MoveCrossbuck("a-crossbuck", Nw, held), MoveCrossing("b-crossing", Shifted, Quarter)),
        }
            .Select(doc =>
            {
                var f = new Fixture();
                Assert(f.Engine.Apply(doc).Outcomes.Values.All(o => o.Applied), "Both apply");
                return f.Layout();
            })
            .ToList();
        Assert(finals[0] == finals[1], "Single-file key order independent");
        var crossbucks = Doc(MoveCrossbuck("move-crossbuck", Nw, held));
        var crossings = Doc(MoveCrossing("move-crossing", Shifted, Quarter));
        string Loaded(params (string id, string text)[] mods)
        {
            var f = new Fixture();
            new PatchRuntime(f.Engine, new TestDiagnostics(), "0.5.0", "test").ApplyLoaded(
                mods.Select(m => new LoadedMod(new PatchSource(m.id, m.id, "1.0.0"), m.text, PatcherDependency))
                    .ToArray(),
                null
            );
            return f.Layout();
        }
        var first = Loaded(("author/crossbucks", crossbucks), ("author/crossings", crossings));
        var second = Loaded(("author/crossings", crossings), ("author/crossbucks", crossbucks));
        Assert(
            first == second && first == finals[0] && first.Contains(Nw + "=1641,9,1226"),
            "Two-mod load order independent and matches single file"
        );
    }

    static void RemovalReturnsACrossbuckToItsPlaceInTheMovedCrossing()
    {
        var f = new Fixture();
        f.Remember();
        var session = f.Session(out _, out var editor);
        Assert(
            session.Edit(CrossbuckId(AlarkaPath, Nw), new Placement(new[] { 1610.0, 9, 1222 }, Identity), null).Applied
                && session.Edit(CrossingId(), new Placement(Shifted, Quarter), null).Applied,
            "Crossbuck and crossing move"
        );
        Assert(
            session.Remove(CrossbuckId(AlarkaPath, Nw)).Applied && f.Together(f.Alarka, Shifted, Quarter),
            "Remove restores crossbuck relative to moved crossing"
        );
        editor.Undo();
        Assert(Near(Fixture.Where(f.NwSign), new[] { 1641.0, 9, 1226 }), "Undo restores held crossbuck placement");
    }

    static (Fixture, FakeEditorTools) CrossbucksInEditorTools()
    {
        var f = new Fixture();
        var tools = new FakeEditorTools(LayeredMap.Edited);
        f.Engine.EditorTools = new EditorToolsEdits(tools, (_, message) =>
            throw new InvalidOperationException(message.Shown)
        );
        foreach (var (id, sign) in new[] { ("nw", f.NwSign), ("se", f.SeSign) })
            tools.Finds(
                id,
                sign,
                () => new EditorToolsEntry(id, Tree.World(sign)),
                (placement, _) => Tree.SetWorld(sign, placement),
                () =>
                {
                    var (position, rotation) = (sign.Position, sign.Rotation);
                    return () =>
                    {
                        var above = Tree.World(NotNull(sign.Parent));
                        return new Placement(
                            At(above.Position, above.Rotation, position),
                            Turn.Multiply(above.Rotation, rotation)
                        );
                    };
                },
                new object[] { f.Alarka }
            );
        return (f, tools);
    }

    internal static void BesideEditorTools()
    {
        var place = new[] { 1605.0, 9, 1230 };
        var held = new[] { 1610.0, 9, 1222 };
        foreach (var own in new[] { false, true })
        {
            var (f, tools) = CrossbucksInEditorTools();
            var editor = new NativeMapEditor();
            var session = new PatchEditingSession(f.Engine, editor, new Store(), scenePatchFileKey: LayeredMap.Edited);
            editor.Session = session;
            var what = own ? "a crossbuck with a place of its own: " : "a crossbuck: ";
            void Acts(params EditorToolsEntry[] edits)
            {
                tools.Files[LayeredMap.Edited] = FakeEditorTools.Edits(edits);
                tools.PlaceAll();
                session.EditorToolsActed(tools.Kind);
            }
            void Stands(double[] nw, string when)
            {
                Assert(Near(Fixture.Where(f.NwSign), nw), what + when + ": " + N(Fixture.Where(f.NwSign)));
                Assert(
                    Near(
                        Fixture.Where(f.SeSign),
                        At(Fixture.Where(f.Alarka), Fixture.Facing(f.Alarka), new[] { 8.0, 0, -8 })
                    ),
                    "The other crossbuck stays with its crossing " + when + ": " + N(Fixture.Where(f.SeSign))
                );
            }
            if (own)
                Assert(
                    session.Edit(CrossbuckId(AlarkaPath, Nw), new Placement(held, Identity), null).Applied,
                    "The crossbuck gets a place of its own"
                );
            Acts(new EditorToolsEntry("nw", new Placement(place, Identity)));
            Stands(place, "is placed by the edit");
            foreach (var (to, turn) in new[] { (Shifted, Quarter), (Home, Identity), (Shifted, Identity) })
            {
                var moved = session.Edit(CrossingId(), new Placement(to, turn), null);
                Assert(moved.Applied, "The crossing moves: " + moved.Error);
                Stands(place, "after moving the crossing to " + N(to));
            }
            editor.Undo();
            Stands(place, "after Undo of a move");
            editor.Redo();
            Stands(place, "after Redo of a move");
            Acts();
            Stands(
                own ? Plus(held, Minus(Shifted, Home)) : At(Shifted, Identity, new[] { -8.0, 0, 8 }),
                "after a restore"
            );
            Acts(new EditorToolsEntry("nw", new Placement(place, Identity)));
            Stands(place, "after Redo of the edit");
            editor.Undo();
            Stands(place, "after Undo of another move");
            tools.Registers = editor.Register;
            tools.Acted = kind => session.EditorToolsActed(kind);
            var takenOver = session.TakeOver(CrossbuckId(AlarkaPath, Nw));
            Assert(takenOver.Applied, "The crossbuck is taken over: " + takenOver.Error);
            Stands(place, "after taking over");
            var before = Fixture.Where(f.Alarka);
            var further = Plus(before, new[] { 5.0, 0, 0 });
            Assert(session.Edit(CrossingId(), new Placement(further, Identity), null).Applied, "The crossing moves");
            Stands(Plus(place, new[] { 5.0, 0, 0 }), "moves with its crossing after taking over");
            editor.Undo();
            editor.Undo();
            Stands(place, "after Undo of taking over");
            Assert(session.IsManaged(CrossbuckId(AlarkaPath, Nw)), "The crossbuck is managed again");

            var saved = session.ScenePatchFileText;
            (f, var reopened) = CrossbucksInEditorTools();
            reopened.Files[LayeredMap.Edited] = tools.Files[LayeredMap.Edited];
            Assert(f.Engine.Apply(saved, LayeredMap.Edited).Outcomes.Values.All(o => o.Applied), "The file applies");
            reopened.LoadWorld();
            reopened.PlaceAll();
            var store = new Store { Patch = saved };
            session = new PatchEditingSession(
                f.Engine,
                new NativeMapEditor(),
                store,
                scenePatchFileKey: LayeredMap.Edited
            );
            session.EditorToolsActed(tools.Kind);
            Stands(place, "after reopening");
            Assert(session.Edit(CrossingId(), new Placement(Shifted, Quarter), null).Applied, "The crossing moves");
            Stands(place, "after reopening and moving the crossing");

            foreach (var import in new[] { false, true })
            {
                store.Patch = Doc(MoveCrossing("file", import ? Home : Shifted, Quarter));
                session.CheckFileVersion();
                Outcome taken;
                if (import)
                {
                    Assert(session.OpenImport().Applied, "The import opens");
                    for (var i = 0; i < session.Import?.Conflicts.Count; i++)
                        session.ChooseImportVersion(i, useFile: true);
                    taken = session.ApplyImport();
                }
                else
                    taken = session.UseFileVersion(session.ObservedVersion);
                Assert(taken.Applied, "The file version applies: " + taken.Error);
                Stands(place, import ? "after Import" : "after Use file version");
            }
        }
    }

    static void CrossingsAtASharedPathMoveOneAtATime()
    {
        var f = new Fixture();
        f.Remember();
        var second = f.OldRiver[1];
        var before = f.OldRiver.Select(c => Tree.World(c).Position).ToList();
        Assert(
            ApplyOne(f, MoveCrossing("move-old-river-2", AtNewSiding, Quarter, OldRiverPath, "Mold2")).Applied
                && Near(Tree.World(second).Position, AtNewSiding)
                && f.Together(second, AtNewSiding, Quarter)
                && Near(Tree.World(f.OldRiver[0]).Position, before[0])
                && Near(Tree.World(f.OldRiver[2]).Position, before[2])
                && f.Together(f.OldRiver[0], before[0], Identity)
                && f.Together(f.OldRiver[2], before[2], Identity),
            "Targeted crossing moves with its crossbucks; siblings stay"
        );
        Assert(
            Near(Tree.World(second.Kids.Single(k => k.Pad)).Position, before[1])
                && second.Kids.Single(k => k.Pad).Binding == "Sold/a/30",
            "Pad stays at track binding"
        );
        var held = new Fixture();
        var missingId = ApplyOne(held, MoveCrossing("move-old-river", AtNewSiding, null, OldRiverPath));
        Assert(
            !missingId.Applied
                && missingId.Failure == FailureKind.Refused
                && held.OldRiver.All(c => Near(Tree.World(c).Position, before[Array.IndexOf(held.OldRiver, c)])),
            "Shared path without padMarkerId refused"
        );
    }

    static void ADuplicatedCrossingMovesAndRotatesAsAWhole()
    {
        var f = new Fixture();
        var session = f.Session(out var store, out var editor);
        var placed = session.PlaceModObject(CrossingId(), new Placement(AtNewSiding, Identity), null, null, n => 0);
        Assert(placed.Applied && ModObjects.IsRootPath(NotNull(placed.Target).Path), "Crossing duplicated");
        var copy = (Node)NotNull(placed.ResolvedTarget);
        var copyPad = copy.Kids.Single(k => k.Pad);
        var copySign = copy.Kids.Single(k => k.Name == Nw);
        Assert(
            copyPad.Binding == "Nnew/a/20" && copyPad.PadId != "Malk",
            "Duplicate pad gets own marker ID and binding"
        );
        var held = Plus(AtNewSiding, new[] { -10.0, 0, 11 });
        var target = Plus(AtNewSiding, new[] { 30.0, 0, 0 });
        Assert(
            session
                .Edit(
                    new TargetIdentity(
                        Scene,
                        NotNull(placed.Target).Path + "/" + Nw,
                        SceneObjects.ComponentType,
                        SceneObjects.Structure
                    ),
                    new Placement(held, Identity),
                    null
                )
                .Applied,
            "Duplicate crossbuck takes own placement"
        );
        Assert(
            session.Edit(NotNull(placed.Target), new Placement(target, Quarter), null).Applied
                && Near(Tree.World(copy).Position, target)
                && Near(
                    Tree.World(copy.Kids.Single(k => k.Name == Se)).Position,
                    At(target, Quarter, new[] { 8.0, 0, -8 })
                )
                && Near(Tree.World(copySign).Position, At(target, Quarter, new[] { -10.0, 0, 11 }))
                && Near(Tree.World(copyPad).Position, AtNewSiding)
                && copyPad.Binding == "Nnew/a/20"
                && Near(Tree.World(f.Alarka).Position, Home)
                && Near(Fixture.Where(f.NwSign), At(Home, Turn.Yaw(0), new[] { -8.0, 0, 8 })),
            "Duplicate moves and turns while pad and source stay"
        );
        editor.Undo();
        Assert(
            Near(Tree.World(copy).Position, AtNewSiding) && Near(Tree.World(copySign).Position, held),
            "Undo restores duplicate"
        );
        editor.Redo();
        Assert(
            Near(Tree.World(copy).Position, target)
                && Near(Tree.World(copySign).Position, At(target, Quarter, new[] { -10.0, 0, 11 }))
                && editor.Save() == null,
            "Redo moves duplicate and saves"
        );
        var item = (JObject)
            NotNull(JObject.Parse(NotNull(store.Patch))["modifications"])
                .Children<JProperty>()
                .Single(p => (string?)NotNull(p.Value["target"])["path"] == NotNull(placed.Target).Path)
                .Value;
        Assert(
            Near(NotNull(NotNull(item["placement"])["position"]).Select(v => (double)v).ToArray(), target),
            "File records duplicate placement"
        );
        var fresh = new Fixture();
        Assert(
            fresh.Engine.Apply(NotNull(store.Patch), "author/pack").Outcomes.Values.All(o => o.Applied),
            "Reload applies duplicate"
        );
        var rebuilt = fresh.Tree.Roots.Single(r => r.ModObject);
        Assert(
            Near(Tree.World(rebuilt).Position, target)
                && Near(
                    Tree.World(rebuilt.Kids.Single(k => k.Name == Nw)).Position,
                    At(target, Quarter, new[] { -10.0, 0, 11 })
                )
                && Near(
                    Tree.World(rebuilt.Kids.Single(k => k.Name == Se)).Position,
                    At(target, Quarter, new[] { 8.0, 0, -8 })
                )
                && Near(Tree.World(fresh.Alarka).Position, Home),
            "Reloaded duplicate matches edits without moving source"
        );
    }

    static void AFollowingCrossingMovesOnceWhenTheTrackMoves()
    {
        var f = new Fixture();
        f.Remember();
        var session = f.Session(out _, out _);
        f.Tracks.Pose = new TrackPose(Home, Identity);
        Assert(
            session.Follow(CrossingId(), FollowAnchor.At(new TrackLocation("Nnew", "a", 5))).Applied,
            "The crossing follows a track it can read"
        );
        Assert(
            session.ReconcileFollowingAndPads().Count == 0 && Near(Fixture.Where(f.Alarka), Home),
            "The new following crossing already sits at the track"
        );
        var padBefore = Tree.World(f.Pad).Position;
        var mutations = f.Tree.Mutations;
        var moved = new[] { 1645.0, 9, 1226 };
        f.Tracks.Pose = new TrackPose(moved, Identity);
        var reconciled = session.ReconcileFollowingAndPads();
        Assert(
            reconciled.Count == 1
                && reconciled[0].Value.Applied
                && Near(Fixture.Where(f.Alarka), moved)
                && f.Together(f.Alarka, moved, Identity),
            "Moving the track moves the crossing and its crossbucks once"
        );
        Assert(
            Near(Tree.World(f.Pad).Position, padBefore) && f.Pad.Binding == "Nnew/a/5" && f.Pad.PadId == "Malk",
            "The pad and its track binding stay"
        );
        var mutationsAfterMove = f.Tree.Mutations;
        Assert(
            session.ReconcileFollowingAndPads().Count == 0 && f.Tree.Mutations == mutationsAfterMove,
            "A second reconciliation with the same track moves nothing"
        );
        Assert(mutationsAfterMove > mutations, "The track move wrote the crossing");
    }

    static void AnAddedCrossbuckStandsWithItsCrossing(
        string path,
        string? pad,
        double[] home,
        double[] atYard,
        double[] atDepot
    )
    {
        ModFeature yard = new("yard"),
            depot = new("depot");
        double[] shared =  { -12, 0, 4 },
            forYard =  { 11, 0, 6 },
            forDepot =  { 3, 0, 14 },
            apart =  { 600, 0, 50 },
            apartForYard =  { 650, 0, 50 },
            atNeighbour =  { 6050, 10, 5760 };
        var crossing = CrossingId(path, pad);
        using var f = new Fixture { Tree = { SupportsMembership = true } };
        var session = f.Session(out _, out _);
        void Do(Outcome outcome, string what) => Assert(outcome.Applied, what + ": " + outcome.Error);
        Do(session.AddModFeature(crossing, yard), "First mod feature");
        Do(session.AddModFeature(crossing, depot), "Second mod feature");
        Do(session.Edit(crossing, new Placement(atDepot, Quarter), null), "Place for the depot");
        Do(session.ChooseModFeatures(crossing, new[] { yard }), "Choose the yard");
        Do(session.Edit(crossing, new Placement(atYard, Identity), null), "Place for the yard");
        string Add(TargetIdentity source, double[] at, double[] turn, params ModFeature[] features)
        {
            var placed = session.PlaceModObject(source, new Placement(at, turn));
            Do(placed, "Duplicate a crossbuck");
            var target = NotNull(placed.Target);
            var added = f.Tree.All.Single(n => n.Path == target.Path);
            Assert(
                Near(Fixture.Where(added), at) && SameTurn(Fixture.Facing(added), turn),
                "A duplicated crossbuck stands where it was placed, not at " + N(Fixture.Where(added))
            );
            foreach (var feature in features)
                Do(session.AddModFeature(target, feature), "Tie the crossbuck");
            return target.Path;
        }
        var source = CrossbuckId(path, Nw, pad);
        var sharedPath = Add(source, At(atYard, Identity, shared), Identity);
        Add(source, At(atYard, Identity, forYard), Identity, yard);
        Add(source, At(atYard, Identity, apart), Identity);
        Add(source, At(atYard, Identity, apartForYard), Identity, yard);
        if (pad != null)
            Add(CrossbuckId(path, Nw, "Mold2"), atNeighbour, Identity);
        Do(session.ChooseModFeatures(crossing, new[] { depot }), "Choose the depot");
        Add(source, At(atDepot, Quarter, forDepot), Quarter, depot);
        var file = JObject.Parse(NotNull(session.ScenePatchFileText));
        JObject Changed(Action<JProperty> change)
        {
            var changed = (JObject)file.DeepClone();
            foreach (var item in ((JObject)NotNull(changed["modifications"])).Properties().ToArray())
                change(item);
            return changed;
        }
        var crossingFirst = Changed(item =>
        {
            if (item.Value["source"] == null)
                item.Replace(new JProperty("a-" + item.Name, item.Value));
        });
        var fromEarlierVersion = Changed(item =>
        {
            if (item.Value["source"] != null)
                ((JObject)NotNull(item.Value["placement"])).Remove("separatePart");
        });
        foreach (var text in new[] { file, crossingFirst, fromEarlierVersion }.Select(one => one.ToString()))
        foreach (
            var (on, places) in new (ModFeature[], (double[] Place, double[] Turn, double[][] Added)[])[]
            {
                (Array.Empty<ModFeature>(), new[] { (home, Identity, new[] { shared }) }),
                (new[] { yard }, new[] { (atYard, Identity, new[] { shared, forYard }) }),
                (new[] { depot }, new[] { (atDepot, Quarter, new[] { shared, forDepot }) }),
                (
                    new[] { yard, depot },
                    new[]
                    {
                        (atYard, Identity, new[] { shared, forYard }),
                        (atDepot, Quarter, new[] { shared, forDepot }),
                    }
                ),
            }
        )
        {
            using var next = new Fixture { Tree = { SupportsMembership = true } };
            var played = RuntimeRuns.InPlay(next.Engine, text, on);
            Assert(
                played.Outcomes.Values.All(outcome => outcome.Applied),
                "The crossing and its crossbucks apply: "
                    + String.Join(" ", played.Outcomes.Values.Select(outcome => outcome.Error))
            );
            var added = next.Tree.All.Where(n => n.Crossbuck && n.ModObject).ToList();
            var wanted = places
                .SelectMany(place =>
                    place.Added.Select(offset => (At: At(place.Place, place.Turn, offset), place.Turn))
                )
                .Append((At: At(atYard, Identity, apart), Turn: Identity))
                .ToList();
            if (on.Contains(yard))
                wanted.Add((At(atYard, Identity, apartForYard), Identity));
            if (pad != null)
                wanted.Add((atNeighbour, Identity));
            Assert(
                added.Count == wanted.Count
                    && wanted.All(one =>
                        added.Count(n => Near(Fixture.Where(n), one.At) && SameTurn(Fixture.Facing(n), one.Turn)) == 1
                    ),
                "An added crossbuck stands at each place of its crossing with its mod features on, not "
                    + String.Join(" and ", added.Select(n => N(Fixture.Where(n))))
            );
        }
        var malformed = Changed(item =>
        {
            if ((string?)item.Value["target"]?["path"] == sharedPath)
                item.Value["placement"] = new JArray();
        });
        using var refusing = new Fixture { Tree = { SupportsMembership = true } };
        var refused = RuntimeRuns
            .InPlay(refusing.Engine, malformed.ToString(), yard, depot)
            .Outcomes.Values.Count(outcome => !outcome.Applied);
        Assert(
            refused == 1 && refusing.Tree.All.Any(n => n.IsCrossing && Near(Fixture.Where(n), atYard)),
            "A malformed placement refuses only its own crossbuck, not " + refused
        );
    }

    static void RefusalsAndAFailureLeaveTheCrossingAsItWas()
    {
        var f = new Fixture();
        f.Remember();
        var follow =
            $"\"follow\":{{\"target\":{{\"scene\":\"{Scene}\",\"path\":\"{AlarkaPath}\",\"component\":\"UnityEngine.Transform\",\"structure\":\"crossing-object-v1\"}},{FollowingPlacementJson(TrackLocationAnchor("Nnew", distance: 5))},\"dependsOn\":[]}}";
        foreach (var item in new[] { MoveCrossing("off", Home, null, AlarkaPath, null, ",\"active\":false"), follow })
        {
            var outcome = ApplyOne(f, item);
            Assert(
                !outcome.Applied && outcome.Failure == FailureKind.Refused && f.Tree.Mutations == 0 && f.Alarka.Active,
                "Unsupported setting refused without mutation"
            );
        }
        foreach (var refusal in new[] { Refusal.Custom("nonconforming crossing"), new Refusal(RefusalCode.Members) })
        {
            var refused = new Fixture();
            refused.Tree.GroupRefusal = refusal;
            var outcome = ApplyOne(refused, MoveCrossing("move-crossing", Shifted));
            Assert(
                !outcome.Applied
                    && outcome.Failure == FailureKind.Refused
                    && outcome.RefusalCode == refusal?.Code
                    && refused.Tree.Mutations == 0
                    && Near(Tree.World(refused.Alarka).Position, Home),
                "A group refusal with code "
                    + refusal?.Code
                    + " refuses the move without mutation and keeps its code: "
                    + outcome.RefusalCode
            );
        }
        f.Tree.ThrowAfterMove = true;
        var failed = ApplyOne(f, MoveCrossing("move-crossing", Shifted));
        Assert(
            !failed.Applied
                && failed.Failure == FailureKind.Restored
                && Near(Tree.World(f.Alarka).Position, Home)
                && f.Together(f.Alarka, Home, Identity)
                && Near(Tree.World(f.Pad).Position, Home),
            "Failure restores crossing, crossbucks, and pad"
        );
        var without = new Fixture(false);
        var old = ApplyOne(without, MoveCrossing("move-crossing", Shifted));
        Assert(
            !old.Applied
                && old.Failure == FailureKind.Refused
                && Near(Tree.World(without.Alarka).Position, Home)
                && !without.Crossing.MovesCrossing
                && f.Crossing.MovesCrossing,
            "Missing whole-move capability refuses move"
        );
    }

    static void HistorySaveAndReload()
    {
        var f = new Fixture();
        f.Remember();
        var session = f.Session(out var store, out var editor);
        Assert(
            session.Edit(CrossingId(), new Placement(Shifted, Quarter), null).Applied
                && f.Together(f.Alarka, Shifted, Quarter),
            "Session moves crossing"
        );
        editor.Undo();
        Assert(
            f.Together(f.Alarka, Home, Identity) && Near(Tree.World(f.Alarka).Position, Home),
            "Undo returns crossing"
        );
        editor.Redo();
        Assert(f.Together(f.Alarka, Shifted, Quarter) && editor.Save() == null, "Redo moves crossing and saves");
        var item = (JObject)
            NotNull(JObject.Parse(NotNull(store.Patch))["modifications"]).Children<JProperty>().Single().Value;
        Assert(
            (string?)NotNull(item["target"])["structure"] == CrossingObjectScene.Structure
                && item["active"] == null
                && Near(NotNull(NotNull(item["placement"])["position"]).Select(v => (double)v).ToArray(), Shifted),
            "File stores crossing placement only"
        );
        var fresh = new Fixture();
        fresh.Remember();
        Assert(
            fresh.Engine.Apply(NotNull(store.Patch)).Outcomes.Values.All(o => o.Applied)
                && fresh.Together(fresh.Alarka, Shifted, Quarter)
                && Near(Tree.World(fresh.Pad).Position, Home),
            "Reload reproduces move with pad in place"
        );
        Assert(
            fresh.Engine.Apply(NotNull(store.Patch)).Outcomes.Values.All(o => o.Applied)
                && fresh.Together(fresh.Alarka, Shifted, Quarter),
            "Repeat apply adds no offset"
        );
        Assert(
            session.Remove(CrossingId()).Applied && f.Together(f.Alarka, Home, Identity),
            "Remove returns scene placement"
        );
    }

    static void TheNodeEditIsPinnedToTheInventory()
    {
        var f = new Fixture();
        f.Remember();
        var session = f.Session(out _, out _);
        var inventory = new SceneInventory(f.Scene);
        inventory.Refresh();
        var entry = inventory.Entries.Single(e => ReferenceEquals(e.Handle, f.Alarka));
        Assert(
            session.Edit(entry.Identity, new Placement(Shifted, Quarter), null, inventory.Pin(entry)).Applied
                && f.Together(f.Alarka, Shifted, Quarter),
            "Pinned edit moves crossing"
        );
        var g = new Fixture();
        var edits = g.Session(out _, out _);
        var current = new SceneInventory(g.Scene);
        current.Refresh();
        var seen = current.Entries.Single(e => ReferenceEquals(e.Handle, g.Alarka));
        var pin = current.Pin(seen);
        Tree.SetWorld(g.Alarka, new Placement(new[] { 1625.0, 9, 1211 }, Identity));
        var refused = edits.Edit(seen.Identity, new Placement(Shifted, Quarter), null, pin);
        Assert(
            !refused.Applied
                && refused.Failure == FailureKind.Refused
                && Near(Tree.World(g.Alarka).Position, new[] { 1625.0, 9, 1211 }),
            "External move refuses pinned edit"
        );
        string? stale = null;
        try
        {
            current.Pin(seen);
        }
        catch (InvalidOperationException e)
        {
            stale = e.Message;
        }
        Assert(stale != null && current.IsStale, "Stale inventory refuses pin");
    }

    static void TheGizmoMovesTheWholeCrossing()
    {
        foreach (var complete in new[] { true, false })
        {
            var f = new Fixture();
            f.Remember();
            var session = f.Session(out _, out var editor);
            var inventory = new SceneInventory(f.Scene);
            inventory.Refresh();
            var entry = inventory.Entries.Single(e => ReferenceEquals(e.Handle, f.Alarka));
            var gesture = OneObjectGesture.Begin(f.Engine, session, entry.Identity, inventory.Pin(entry));
            Assert(Near(gesture.Starts[0].Position, Home), "Gizmo starts on crossing");
            foreach (var x in new[] { 1625.0, 1630.0 })
            {
                var at = new[] { x, 9, 1216 };
                Assert(
                    gesture.Preview(new Placement(at, Quarter)).Applied
                        && f.Together(f.Alarka, at, Quarter)
                        && Near(Tree.World(f.Pad).Position, Home),
                    "Preview moves crossbucks without pad"
                );
            }
            Assert(
                (complete ? gesture.Complete() : gesture.Cancel()).Applied
                    && (complete ? f.Together(f.Alarka, Shifted, Quarter) : f.Together(f.Alarka, Home, Identity))
                    && editor.CanUndo == complete,
                "Gesture completion/cancel leaves expected state and history"
            );
        }
    }
}
