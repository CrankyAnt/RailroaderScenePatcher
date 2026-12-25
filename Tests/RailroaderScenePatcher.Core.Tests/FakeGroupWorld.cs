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

sealed class Node : IHierarchyNode
{
    public string Name { get; set; }
    public IHierarchyNode? Parent { get; set; }
    public bool DirectionalLight { get; set; }
    public bool Collider { get; set; }
    public bool PatcherOwned { get; set; }
    public IHierarchyNode? Source { get; set; }
    public IReadOnlyList<IHierarchyNode> ConstructionTargets { get; set; } = Array.Empty<IHierarchyNode>();
    public List<string> Own = new List<string>();
    public List<Node> Kids = new List<Node>();
    public bool Physical { get; set; }
    public bool Serialized { get; set; } = true;
    public bool HasFamily { get; set; }
    public bool LodLevel { get; set; }
    public bool Animated { get; set; }
    public string? MarkerId { get; set; }
    public string? MarkerType { get; set; }
    public string? SynchronizedText { get; set; }
    public string? ShownText { get; set; }
    public int? Layer { get; set; }
    public IReadOnlyList<string> Components => Own;
    public IReadOnlyList<IHierarchyNode> Children
    {
        get
        {
            foreach (var child in Kids)
                child.Parent = this;
            return Kids;
        }
    }

    public Node(string name, params Node[] children)
    {
        Name = name;
        Kids.AddRange(children);
    }

    public static Node Scenery(params Node[] children) =>
        new Node(
            "Large Scenery",
            children.Concat(new[] { new Node("Area progression").With(SceneObjectRules.AreaProgression) }).ToArray()
        );

    public Node With(params string[] components)
    {
        Own.AddRange(components);
        return this;
    }

    public Node Solid()
    {
        Physical = true;
        return this;
    }

    public Node Family()
    {
        HasFamily = true;
        return this;
    }

    public Node Lod()
    {
        LodLevel = true;
        return this;
    }

    public Node Driven()
    {
        Animated = true;
        return this;
    }

    public Node Id(string id)
    {
        MarkerId = id;
        return this;
    }

    public Node CopyOf(Node source)
    {
        PatcherOwned = true;
        Source = source;
        return this;
    }
}

static class Turn
{
    public static double[] Multiply(double[] a, double[] b) =>
        new[]
        {
            a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1],
            a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0],
            a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3],
            a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2],
        };

    public static double[] Inverse(double[] q) => new[] { -q[0], -q[1], -q[2], q[3] };

    public static double[] Rotate(double[] q, double[] v)
    {
        var r = Multiply(Multiply(q, new[] { v[0], v[1], v[2], 0 }), Inverse(q));
        return new[] { r[0], r[1], r[2] };
    }

    public static double[] Yaw(double degrees)
    {
        var half = degrees * Math.PI / 360;
        return new[] { 0, Math.Sin(half), 0, Math.Cos(half) };
    }
}

sealed class FakePart
{
    public required string Id;
    public required double[] Offset;
    public double[] Rotation = { 0, 0, 0, 1 };
    public bool Active = true;
    public bool Culled,
        Switched;
    public bool Animated;
    public bool Constructed;
    public GameSwitch Switch = GameSwitch.Construction;
    public bool Shown = true;
    public FakePart? Parent;
    FakeGroup? group;
    public FakeGroup Group
    {
        get => group ?? throw new MissingValueException("The part is not in a group");
        set => group = value;
    }
    public double Size = 1;
    public bool Renders = true,
        Collides,
        Lights;
    public bool Unreadable;
    public bool Empty
    {
        get => !Renders && !Collides && !Lights;
        set
        {
            if (value)
                Renders = Collides = Lights = false;
        }
    }
    public readonly FakeRenderer Renderer;

    public FakePart()
    {
        Renderer = new FakeRenderer { On = this };
    }
}

sealed class FakeRenderer
{
    public required FakePart On;
    public bool Enabled = true;
}

sealed class FakeGroupCollider
{
    public required string Id;
    public ColliderShape Shape = FakeScenery.Box();
    public bool Enabled = true,
        Follows = true;
}

sealed class FakeCuller
{
    public required string Id;
    public double[] Offset = { 0, 0, 0 };
    public double[]? Registered;
    public bool OnRoot,
        Switcher;
    public FakePart? On;
    public double Radius = 10,
        Serialized = 10;
    public List<FakePart> Lists = new List<FakePart>();
    public bool? Simple;
    public CullerKind Kind =>
        Switcher ? CullerKind.GameObject
        : (Simple ?? OnRoot) ? CullerKind.Simple
        : CullerKind.Renderer;
    public bool Started = true;
    public bool Visible = true;
    public Action? Handler;
    public bool Shows = true;
    public List<FakeRenderer> Renders = new List<FakeRenderer>();
}

sealed class FakeGroup
{
    public double[] Position =  { 100, 10, 20 },
        Rotation =  { 0, 0, 0, 1 };
    public bool Active = true;
    public object Parent = new object();
    public List<FakePart> Parts = new List<FakePart>
    {
        new FakePart { Id = "Platform#1", Offset = new[] { 0.0, 0, 5 } },
        new FakePart { Id = "Ramp#2", Offset = new[] { 4.0, 0, 0 } },
        new FakePart
        {
            Id = "Lamp#3",
            Offset = new[] { -3.0, 2, 0 },
            Culled = true,
        },
    };
    public List<FakeCuller> Cullers = new List<FakeCuller>
    {
        new FakeCuller { Id = "SimpleCuller#9", OnRoot = true },
    };
    public bool? RootCulling = true;
    public List<FakeGroupCollider> Colliders = new List<FakeGroupCollider>();
    public bool Constructed;
    public GameSwitch Switch = GameSwitch.Construction;
    public bool RailBridge;
    public SeparateScenery? Scenery;

    public FakeGroup()
    {
        foreach (var part in Parts)
            part.Group = this;
    }

    public FakePart Add(FakePart part)
    {
        part.Group = this;
        Parts.Add(part);
        return part;
    }
}

sealed class FakeRegistration
{
    public required FakeCuller Culler;
    public CullerKind Kind;
    public required FakePart Owner;
    public required double[] Centre;
    public double Radius;
    public required Action<bool> Changed;
    public bool Removed;
}

class FakeGroupWorld : IGroupWorld, IConstructionSegmentWorld, IDisposable
{
    public readonly HashSet<object> ModObjects = new HashSet<object>();
    public readonly HashSet<object> Staying = new HashSet<object>();

    public virtual object? FrameAbove(object handle) => null;

    public virtual object? ModObjectOf(object handle) => ModObjects.Contains(handle) ? handle : null;

    public virtual Placement PlacementOf(object handle) => NotNull(Observe(handle).Root.Placement);

    public virtual object? MarkerGroup(object target) => null;

    public virtual Placement? MarkerParentPlacement(object target) => null;

    public virtual IReadOnlyList<object> Stays(object group) =>
        ((FakeGroup)group).Parts.Where(Staying.Contains).Cast<object>().ToArray();

    public virtual void SetPlacementKeeping(object group, Placement placement, IReadOnlyList<object> kept)
    {
        var standing = kept.Select(part => new KeyValuePair<object, Placement>(
                part,
                NotNull(ObservePart(part).Part.Placement)
            ))
            .ToArray();
        SetPlacement(group, placement);
        foreach (var pair in standing)
            SetPartPlacement(pair.Key, pair.Value);
    }

    public bool SupportsMembership;
    public readonly HashSet<object> MapSeparate = new HashSet<object>();
    readonly Dictionary<object, bool> membership = new Dictionary<object, bool>();
    readonly HashSet<FakeGroup> selectivelyDisabled = new HashSet<FakeGroup>();

    public object? PartGroup(object part) => SupportsMembership && part is FakePart child ? child.Group : null;

    public bool? PartMembership(object part) => membership.TryGetValue(part, out var separate) ? separate : (bool?)null;

    public bool IsSeparatePart(object part) =>
        PartMembership(part)
        ?? (
            MapSeparate.Contains(part) || part is FakePart child && child.Parent != null && IsSeparatePart(child.Parent)
        );

    public void SetPartMembership(object part, bool? separate)
    {
        if (separate.HasValue)
            membership[part] = separate.Value;
        else
            membership.Remove(part);
    }

    public bool? SeparateAt(object part, Placement inMap, Func<object, bool> held)
    {
        if (PartGroup(part) is not FakeGroup group)
            return null;
        return group.Parts.Any(peer =>
            !ReferenceEquals(part, peer)
            && (!Below(peer, part) || held(peer))
            && !IsSeparatePart(peer)
            && !SceneObjectRules.WithinGroupRange(inMap.Position, Map(ScenePosition(peer)))
        );
    }

    public Refusal? GroupActivityRefusal(object group) =>
        GroupVerdict(PathOf(group))?.HoldsTrackMarkers == true
            ? new Refusal(RefusalCode.MarkerActivity, SceneObjectRules.MarkerActivityRefusal)
            : null;

    public Refusal? DisableRefused;

    public Refusal? DisableRefusal(object target) => DisableRefused;

    public void Dispose() => Culling.ReleaseAll();

    public readonly Dictionary<object, string[]> SegmentsOf = new Dictionary<object, string[]>();
    public readonly Dictionary<string, int> Graph = new Dictionary<string, int>(StringComparer.Ordinal);
    readonly Dictionary<object, string[]> nativeSegments = new Dictionary<object, string[]>();
    public int SegmentWrites;
    public bool StickySegments;

    public IReadOnlyList<string>? ConstructionSegments(object target) =>
        SegmentsOf.TryGetValue(target, out var ids) ? ids.ToArray() : null;

    public IReadOnlyList<string>? NativeConstructionSegments(object target)
    {
        if (!nativeSegments.ContainsKey(target) && SegmentsOf.TryGetValue(target, out var ids))
            nativeSegments[target] = ids.ToArray();
        return nativeSegments.TryGetValue(target, out var native) ? native : null;
    }

    public int SegmentMatches(string id) => Graph.TryGetValue(id, out var count) ? count : 0;

    public void SetConstructionSegments(object target, IReadOnlyList<string> ids)
    {
        NativeConstructionSegments(target);
        Mutations++;
        SegmentWrites++;
        if (StickySegments && SegmentWrites > 1)
            return;
        SegmentsOf[target] = ids.ToArray();
    }

    public string[] Maps = { "map" };
    public IEnumerable<string> MapIds => Maps;
    public Dictionary<string, List<object>> Objects = new Dictionary<string, List<object>>();
    public Dictionary<string, List<object>> PartsAt = new Dictionary<string, List<object>>();
    public double Origin = 1000;
    public Refusal? Refused,
        PartRefused;
    public int Mutations;
    public bool ThrowAfterPlacement,
        SkipCullingRefresh,
        LeavePartBehind,
        KeepPartBehind,
        KeepRootCulling,
        ThrowAfterPartPlacement,
        MoveSibling,
        KeepSiblingMoved;
    public bool DetachCollider,
        KeepColliderDetached,
        ChangeColliderShape,
        ConstructionFlips,
        DisturbScenery;
    bool detached;
    ColliderShape? shapeBefore;
    public readonly GameSwitchActivity Constructions;

    sealed class StandIn
    {
        internal bool Active;
        internal required Action<bool> Changed;
    }

    readonly Dictionary<object, StandIn> diverted = new Dictionary<object, StandIn>();
    public bool HideSpheresOnApply;

    public void Controller(object node, bool shows)
    {
        if (diverted.TryGetValue(node, out var standIn))
        {
            if (standIn.Active != shows)
            {
                standIn.Active = shows;
                standIn.Changed(shows);
            }
            return;
        }
        if (node is FakeGroup group)
        {
            group.Active = shows;
            Registrations(group);
        }
        else
        {
            var part = (FakePart)node;
            part.Active = shows;
            Registrations(part.Group);
        }
    }

    public bool Diverted(object node) => diverted.ContainsKey(node);

    sealed class ConstructionHost : IGameSwitchHost
    {
        readonly FakeGroupWorld world;

        internal ConstructionHost(FakeGroupWorld world)
        {
            this.world = world;
        }

        public GameSwitch Switches(object node) =>
            node is FakeGroup group ? (group.Constructed ? group.Switch : GameSwitch.None)
            : node is FakePart part && part.Constructed ? part.Switch
            : GameSwitch.None;

        public bool Active(object node) => node is FakeGroup group ? group.Active : ((FakePart)node).Active;

        public void Divert(object node, bool choice, Action<bool> changed) =>
            world.diverted[node] = new StandIn { Active = choice, Changed = changed };

        public void Restore(object node) => world.diverted.Remove(node);

        public void SetActive(object node, bool active) => world.Native.SetActive(node, active);

        public bool Alive(object node) => world.Alive(node);
    }

    public CullingPlan? Plan;
    public readonly PartCullingController Culling;
    public readonly Host Native;

    public FakeGroupWorld()
    {
        Native = new Host(this);
        Culling = new PartCullingController(Native);
        Constructions = new GameSwitchActivity(new ConstructionHost(this), Culling);
    }

    double[]? behind,
        sibling;
    public Dictionary<string, SceneObjectVerdict>? GroupVerdicts;

    SceneObjectVerdict? GroupVerdict(string? path) =>
        GroupVerdicts != null && path != null && GroupVerdicts.TryGetValue(path, out var verdict) ? verdict : null;

    string? PathOf(object handle) => Objects.FirstOrDefault(pair => pair.Value.Contains(handle)).Key;

    public Dictionary<string, List<CrossbuckPadIdentity>> CrossbuckIds =
        new Dictionary<string, List<CrossbuckPadIdentity>>();

    public virtual IReadOnlyList<CrossbuckPadIdentity> CrossbucksAt(string scene, string path) =>
        CrossbuckIds.TryGetValue(path, out var found) ? found : new List<CrossbuckPadIdentity>();

    public IReadOnlyList<object> Find(string scene, string path)
    {
        if (GroupVerdicts != null && !SceneObjectRules.ResolvesGroup(GroupVerdict(path)))
            return new List<object>();
        return Objects.TryGetValue(path, out var found) ? found : new List<object>();
    }

    public Refusal? Refusal(object group) =>
        (GroupVerdicts == null ? null : SceneObjectRules.GroupRefusalDetail(GroupVerdict(PathOf(group)))) ?? Refused;

    static double[] Add(double[] a, double[] b) => a.Zip(b, (x, y) => x + y).ToArray();

    static double[] Sub(double[] a, double[] b) => a.Zip(b, (x, y) => x - y).ToArray();

    double[] Map(double[] scene) => new[] { scene[0] + Origin, scene[1], scene[2] };

    double[] SceneOf(double[] map) => new[] { map[0] - Origin, map[1], map[2] };

    static double[] ScenePosition(FakePart part) =>
        Add(part.Group.Position, Turn.Rotate(part.Group.Rotation, part.Offset));

    static bool Enabled(FakePart? part)
    {
        for (var p = part; p != null; p = p.Parent)
            if (!(p.Active || (p.Switched && !p.Shown)))
                return false;
        return true;
    }

    static bool IsBelow(FakePart part, FakePart above)
    {
        for (var p = part.Parent; p != null; p = p.Parent)
            if (p == above)
                return true;
        return false;
    }

    static double[] CullerAt(FakeGroup group, FakeCuller culler) =>
        culler.On != null ? ScenePosition(culler.On) : Add(group.Position, culler.Offset);

    static FakeCuller? SimpleOn(FakeGroup group, FakePart? part) =>
        group.Cullers.FirstOrDefault(c => c.Kind == CullerKind.Simple && c.On == part);

    IReadOnlyList<object> Listed(FakeCuller culler) => ListedObjects.Union(culler.Lists, Culling.HandedOver(culler));

    bool ListedPart(FakePart part) => part.Group.Cullers.Any(c => c.Switcher && Listed(c).Contains(part));

    bool EnabledApartFromCulling(FakePart part)
    {
        var shared = Constructions.Effective(part);
        if (shared != null)
            return shared.Value;
        var own = SimpleOn(part.Group, part);
        var hidden = part.Group.Cullers.Any(c => c.Switcher && !c.Shows && Listed(c).Contains(part));
        return CullingActivity.Desired(
            part.Active || (part.Switched && !part.Shown) || (own != null && !own.Visible) || hidden,
            Culling.Desired(part)
        );
    }

    bool EnabledApartFromCulling(FakeGroup group)
    {
        var own = SimpleOn(group, null);
        return CullingActivity.Desired(
            group.Active || (own != null && group.RootCulling == true && !own.Visible),
            Culling.Desired(group)
        );
    }

    public GroupObservation Observe(object target)
    {
        var group = (FakeGroup)target;
        var regions = Culling.Regions(group);
        var selective = selectivelyDisabled.Contains(group);
        return new GroupObservation(
            new ObjectState(
                new Placement(Map(group.Position), (double[])group.Rotation.Clone()),
                !selective && (Constructions.Enabled(group) ?? EnabledApartFromCulling(group))
            ),
            group.Parts.Select(p => new GroupPart(
                p.Id,
                p.Offset,
                p.Rotation,
                EnabledApartFromCulling(p),
                SimpleOn(group, p) != null || p.Culled || ListedPart(p) || p.Constructed,
                p,
                p.Parent,
                p.Animated,
                IsSeparatePart(p)
            )),
            group.Cullers.Select(c => new GroupCuller(
                c.Id,
                c.Registered == null ? null : Map(c.Registered),
                Map(CullerAt(group, c)),
                c.Radius,
                c.Serialized,
                (object?)c.On ?? group,
                Listed(c),
                c.Kind,
                c,
                regions.Where(r => ReferenceEquals(r.Culler, c))
            )),
            group.Parent,
            group.RootCulling,
            group.Colliders.Select(c => new ColliderState(
                c.Id,
                c.Shape,
                c.Enabled,
                true,
                group.Active,
                new double[] { 0, 0, 0 },
                new double[] { 0, 0, 0, 1 },
                c.Follows
            )),
            group.Scenery,
            selective
        );
    }

    public bool Renders(FakePart part)
    {
        if (
            !part.Renders
            || !part.Renderer.Enabled
            || !part.Group.Active
            || (selectivelyDisabled.Contains(part.Group) && !IsSeparatePart(part))
        )
            return false;
        for (var node = part; node != null; node = node.Parent)
            if (!node.Active)
                return false;
        return true;
    }

    static void Registrations(FakeGroup group)
    {
        foreach (var culler in group.Cullers.Where(c => c.Kind != CullerKind.Simple))
        {
            var on = group.Active && (culler.On == null || Enabled(culler.On));
            culler.Registered = on ? culler.Registered ?? CullerAt(group, culler) : null;
        }
    }

    public void SetActive(object target, bool active)
    {
        Mutations++;
        var group = (FakeGroup)target;
        if (active && selectivelyDisabled.Remove(group))
            return;
        if (!active && group.Parts.Any(IsSeparatePart))
        {
            selectivelyDisabled.Add(group);
            return;
        }
        if (Constructions.Set(group, active))
            return;
        var own = SimpleOn(group, null);
        if (!Culling.SetDesired(group, active))
            group.Active = active && (own == null || own.Visible);
        if (group.RootCulling != null && !KeepRootCulling)
            group.RootCulling = active;
        foreach (var culler in group.Cullers)
            culler.Registered =
                active && group.Active && (culler.On == null || Enabled(culler.On)) ? CullerAt(group, culler) : null;
    }

    public virtual void SetPlacement(object target, Placement placement)
    {
        Mutations++;
        var group = (FakeGroup)target;
        var kept = group
            .Parts.Where(IsSeparatePart)
            .Select(part => (part, NotNull(ObservePart(part).Part.Placement)))
            .ToArray();
        group.Position = SceneOf(placement.Position);
        group.Rotation = (double[])placement.Rotation.Clone();
        foreach (var (part, previous) in kept)
            SetPartPlacement(part, previous);
        if (behind != null && !KeepPartBehind)
        {
            group.Parts[0].Offset = behind;
            behind = null;
        }
        else if (LeavePartBehind && behind == null)
        {
            behind = group.Parts[0].Offset;
            group.Parts[0].Offset = new[] { 9.0, 9, 9 };
            LeavePartBehind = false;
        }
        if (detached && !KeepColliderDetached)
        {
            group.Colliders[0].Follows = true;
            detached = false;
        }
        else if (DetachCollider && !detached)
        {
            group.Colliders[0].Follows = false;
            detached = true;
            DetachCollider = false;
        }
        if (ConstructionFlips)
        {
            ConstructionFlips = false;
            foreach (var part in group.Parts.Where(p => p.Constructed))
                Controller(part, false);
        }
        if (DisturbScenery)
        {
            DisturbScenery = false;
            group.Scenery = FakeScenery.Trestle(7, 5, 0, 0);
        }
        if (ThrowAfterPlacement)
        {
            ThrowAfterPlacement = false;
            throw new InjectedFailureException("injected after placement");
        }
    }

    public void RefreshCulling(object target, CullingPlan plan)
    {
        var group = (FakeGroup)target;
        Plan = plan;
        if (SkipCullingRefresh)
        {
            SkipCullingRefresh = false;
            return;
        }
        foreach (var culler in group.Cullers)
            if (group.Active && (culler.On == null || Enabled(culler.On)))
                culler.Registered = CullerAt(group, culler);
        Culling.Apply(group, plan);
        if (HideSpheresOnApply)
        {
            HideSpheresOnApply = false;
            foreach (var registration in Native.Registered.ToList())
                Show(registration, false);
        }
        Constructions.Settle(
            group
                .Parts.Where(p => p.Constructed)
                .Cast<object>()
                .Concat(group.Constructed ? new object[] { group } : Array.Empty<object>())
        );
    }

    public IReadOnlyList<IReadOnlyList<double>> Presence(object target, IReadOnlyList<object>? without)
    {
        var part = (FakePart)target;
        var corners = new List<IReadOnlyList<double>>();
        var counted = part
            .Group.Parts.Where(p =>
                (p == part || IsBelow(p, part))
                && (without == null || !without.Any(w => w == p || (w is FakePart above && IsBelow(p, above))))
            )
            .ToList();
        foreach (var p in counted.Where(p => p.Renders || p.Collides))
        {
            var at = Map(ScenePosition(p));
            if (p.Unreadable)
            {
                corners.Add(at);
                continue;
            }
            for (var i = 0; i < 8; i++)
                corners.Add(
                    new[]
                    {
                        at[0] + ((i & 1) == 0 ? -1 : 1) * p.Size / 2,
                        at[1] + ((i & 2) == 0 ? -1 : 1) * p.Size / 2,
                        at[2] + ((i & 4) == 0 ? -1 : 1) * p.Size / 2,
                    }
                );
        }
        if (!counted.Any(p => p.Renders))
            foreach (var p in counted.Where(p => p.Lights))
                corners.Add(Map(ScenePosition(p)));
        return corners;
    }

    public virtual IReadOnlyList<double> Anchor(object target) => Map(ScenePosition((FakePart)target));

    public Dictionary<string, PartVerdict>? Verdicts;

    public IReadOnlyList<object> FindParts(string scene, string path)
    {
        if (
            GroupVerdicts != null
            && SceneObjectRules.Resolves(null, GroupVerdict(path))
            && Objects.TryGetValue(path, out var root)
        )
            return root;
        if (
            Verdicts != null
            && Verdicts.TryGetValue(path, out var verdict)
            && !SceneObjectRules.Resolves(verdict, null)
        )
            return new List<object>();
        return PartsAt.TryGetValue(path, out var found) ? found : new List<object>();
    }

    public Refusal? PartRefusal(object part)
    {
        if (part is FakeGroup)
            return SceneObjectRules.PartRefusalDetail(null, GroupVerdict(PathOf(part)))
                ?? new Refusal(RefusalCode.Structure, "This object is not listed as a part");
        if (Verdicts != null)
        {
            var path = PartsAt.FirstOrDefault(pair => pair.Value.Contains(part)).Key;
            if (
                path != null
                && Verdicts.TryGetValue(path, out var verdict)
                && SceneObjectRules.PartRefusalDetail(verdict) is { } refusal
            )
                return refusal;
        }
        return PartRefused;
    }

    public Dictionary<object, Refusal> PlacementRefused = new Dictionary<object, Refusal>();
    public Dictionary<object, List<StaticBatchedRenderer>> StaticBatched =
        new Dictionary<object, List<StaticBatchedRenderer>>();

    public Refusal? PlacementRefusal(object target) =>
        PlacementRefused.TryGetValue(target, out var refusal)
            ? refusal
            : SceneObjectRules.StaticBatchRefusal(
                StaticBatched.TryGetValue(target, out var batched) ? batched : new List<StaticBatchedRenderer>()
            );

    public Refusal? ActivityRefusal(object part) =>
        ((FakePart)part).Switched || ListedPart((FakePart)part)
            ? new Refusal(RefusalCode.Camera, "A culler of the game switches this part by camera distance")
            : null;

    public PartObservation ObservePart(object target)
    {
        var part = (FakePart)target;
        var group = part.Group;
        var parent =
            part.Parent == null
                ? new Placement(Map(group.Position), (double[])group.Rotation.Clone())
                : new Placement(Map(ScenePosition(part.Parent)), Turn.Multiply(group.Rotation, part.Parent.Rotation));
        return new PartObservation(
            new ObjectState(
                new Placement(Map(ScenePosition(part)), Turn.Multiply(group.Rotation, part.Rotation)),
                Constructions.Enabled(part) ?? EnabledApartFromCulling(part)
            ),
            group,
            Observe(group),
            (object?)part.Parent ?? group,
            parent,
            IsSeparatePart(part)
        );
    }

    public void SetPartActive(object target, bool active)
    {
        Mutations++;
        var part = (FakePart)target;
        if (Constructions.Set(part, active))
            return;
        if (!Culling.SetDesired(part, active))
            part.Active = active;
        foreach (var culler in part.Group.Cullers.Where(c => c.On != null && (c.On == part || Below(c.On, part))))
            culler.Registered = active && part.Group.Active && Enabled(culler.On) ? CullerAt(part.Group, culler) : null;
    }

    public virtual void SetPartPlacement(object target, Placement placement)
    {
        Mutations++;
        var part = (FakePart)target;
        var group = part.Group;
        var inverse = Turn.Inverse(group.Rotation);
        var offset = Turn.Rotate(inverse, Sub(SceneOf(placement.Position), group.Position));
        var rotation = Turn.Multiply(inverse, placement.Rotation);
        var undo = Turn.Inverse(part.Rotation);
        foreach (var child in group.Parts.Where(p => Below(p, part)))
        {
            var local = Turn.Rotate(undo, Sub(child.Offset, part.Offset));
            child.Offset = Add(offset, Turn.Rotate(rotation, local));
            child.Rotation = Turn.Multiply(rotation, Turn.Multiply(undo, child.Rotation));
        }
        part.Offset = offset;
        part.Rotation = rotation;
        var other = group.Parts.First(p => p != part && p.Parent == null && !Below(part, p));
        if (sibling != null && !KeepSiblingMoved)
        {
            other.Offset = sibling;
            sibling = null;
        }
        else if (MoveSibling && sibling == null)
        {
            sibling = other.Offset;
            other.Offset = new[] { 7.0, 7, 7 };
            MoveSibling = false;
        }
        if (shapeBefore != null)
        {
            group.Colliders[0].Shape = shapeBefore;
            shapeBefore = null;
        }
        else if (ChangeColliderShape && group.Colliders.Count != 0)
        {
            shapeBefore = group.Colliders[0].Shape;
            group.Colliders[0].Shape = FakeScenery.Box(1, 1, 1);
            ChangeColliderShape = false;
        }
        if (ThrowAfterPartPlacement)
        {
            ThrowAfterPartPlacement = false;
            throw new InjectedFailureException("injected after part placement");
        }
    }

    public virtual bool Alive(object handle) =>
        handle is FakeGroup group
            ? Objects.Values.Any(list => list.Contains(group))
            : handle is FakePart part && part.Group.Parts.Contains(part);

    public virtual bool Below(object? target, object above)
    {
        if (!(target is FakePart part) || !part.Group.Parts.Contains(part))
            return false;
        if (above is FakeGroup group)
            return part.Group == group;
        for (var p = part.Parent; p != null; p = p.Parent)
            if (p == above)
                return true;
        return false;
    }

    public static void See(FakeGroup group, FakeCuller culler, bool visible)
    {
        culler.Visible = visible;
        if (culler.Handler != null)
            culler.Handler();
        else
            Host.Game(group, culler);
    }

    public static void Start(FakeCuller culler)
    {
        culler.Started = true;
        culler.Handler = null;
    }

    public static void Show(FakeRegistration registration, bool shows) => registration.Changed(shows);

    public sealed class Host : ICullingHost
    {
        readonly FakeGroupWorld world;

        internal Host(FakeGroupWorld world)
        {
            this.world = world;
        }

        public readonly List<FakeRegistration> Registered = new List<FakeRegistration>();
        public bool Unloading,
            ManagersGone,
            NoManager,
            FailWrites;
        public int ManagerCalls,
            Writes;

        sealed class HookToken
        {
            internal Action? Before,
                Installed;
        }

        public bool Available => !Unloading;

        FakeGroup? GroupOf(FakeCuller culler) =>
            world
                .Objects.Values.SelectMany(list => list)
                .OfType<FakeGroup>()
                .FirstOrDefault(g => g.Cullers.Contains(culler));

        public Func<object, Exception?>? FailAlive;

        public bool Alive(object target) =>
            FailAlive?.Invoke(target) is Exception failure ? throw failure
            : target is FakeCuller culler ? GroupOf(culler) != null && (culler.On == null || world.Alive(culler.On))
            : target is FakeRenderer renderer ? world.Alive(renderer.On)
            : world.Alive(target);

        public bool Started(object culler) => ((FakeCuller)culler).Started;

        public bool Visible(object simpleCuller) => ((FakeCuller)simpleCuller).Visible;

        internal static void Game(FakeGroup? group, FakeCuller culler)
        {
            if (culler.On != null)
                culler.On.Active = culler.Visible;
            else
                NotNull(group).Active = culler.Visible;
        }

        public object Hook(object simpleCuller, bool replace, Func<bool> changed)
        {
            var culler = (FakeCuller)simpleCuller;
            var before = culler.Handler;
            var group = GroupOf(culler);
            var token = new HookToken { Before = before };
            void Before()
            {
                if (before != null)
                    before();
                else
                    Game(group, culler);
            }
            token.Installed = () =>
            {
                if (!replace)
                    Before();
                if (!changed() && replace)
                    Before();
            };
            culler.Handler = token.Installed;
            return token;
        }

        public bool Unhook(object simpleCuller, object hook)
        {
            var culler = (FakeCuller)simpleCuller;
            var token = (HookToken)hook;
            if (culler.Handler != token.Installed)
                return false;
            culler.Handler = token.Before;
            return true;
        }

        public object? Register(
            object culler,
            CullerKind kind,
            object owner,
            IReadOnlyList<double> centre,
            double radius,
            Action<bool> changed
        )
        {
            if (NoManager)
                return null;
            ManagerCalls++;
            var registration = new FakeRegistration
            {
                Culler = (FakeCuller)culler,
                Kind = kind,
                Owner = (FakePart)owner,
                Centre = world.SceneOf(centre.ToArray()),
                Radius = radius,
                Changed = changed,
            };
            Registered.Add(registration);
            return registration;
        }

        public bool Live(object registration) => !((FakeRegistration)registration).Removed && !ManagersGone;

        public void Move(object registration, IReadOnlyList<double> centre, double radius)
        {
            ManagerCalls++;
            var r = (FakeRegistration)registration;
            r.Centre = world.SceneOf(centre.ToArray());
            r.Radius = radius;
        }

        public void Release(object registration)
        {
            ManagerCalls++;
            var r = (FakeRegistration)registration;
            r.Removed = true;
            Registered.Remove(r);
        }

        public IReadOnlyList<double> Sphere(object registration)
        {
            ManagerCalls++;
            var r = (FakeRegistration)registration;
            var map = world.Map(r.Centre);
            return new[] { map[0], map[1], map[2], r.Radius };
        }

        public void SetActive(object node, bool active)
        {
            if (FailWrites)
                throw new InjectedFailureException("injected write failure");
            Writes++;
            if (node is FakeGroup group)
            {
                group.Active = active;
                Registrations(group);
            }
            else
            {
                var part = (FakePart)node;
                part.Active = active;
                Registrations(part.Group);
            }
        }

        public IReadOnlyList<object> Renderers(object rendererCuller) => ((FakeCuller)rendererCuller).Renders.ToArray();

        public void SetRenderers(object rendererCuller, IReadOnlyList<object> renderers) =>
            ((FakeCuller)rendererCuller).Renders = renderers.Cast<FakeRenderer>().ToList();

        public bool Shows(object culler) => ((FakeCuller)culler).Shows;

        public void SetEnabled(object renderer, bool enabled)
        {
            Writes++;
            ((FakeRenderer)renderer).Enabled = enabled;
        }

        public bool Under(object renderer, object node)
        {
            var on = ((FakeRenderer)renderer).On;
            return on == node || (node is FakePart above && IsBelow(on, above));
        }

        public int Unlist(object gameObjectCuller, object node)
        {
            var list = ((FakeCuller)gameObjectCuller).Lists;
            var index = list.IndexOf((FakePart)node);
            if (index >= 0)
                list.RemoveAt(index);
            return index;
        }

        public void Relist(object gameObjectCuller, object node, int index)
        {
            var list = ((FakeCuller)gameObjectCuller).Lists;
            if (!list.Contains((FakePart)node))
                list.Insert(Math.Min(index, list.Count), (FakePart)node);
        }
    }
}
