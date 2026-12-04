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

// Controlled scene hierarchy for rule tests.
class Node : IHierarchyNode {
    public string Name { get; set; }
    public IHierarchyNode Parent { get; set; }
    public bool DirectionalLight { get; set; }
    public bool Collider { get; set; }
    public bool PatcherOwned { get; set; }
    public IReadOnlyList<IHierarchyNode> ConstructionTargets { get; set; } = Array.Empty<IHierarchyNode>();
    public List<string> Own = new List<string>();
    public List<Node> Kids = new List<Node>();
    public bool Physical { get; set; }
    public bool Serialized { get; set; } = true;
    public bool HasFamily { get; set; }
    public bool LodLevel { get; set; }
    public bool Animated { get; set; }
    public string MarkerId { get; set; }
    public string MarkerType { get; set; }
    public string SynchronizedText { get; set; }
    public int? Layer { get; set; }
    public IReadOnlyList<string> Components => Own;
    public IReadOnlyList<IHierarchyNode> Children {
        get { foreach (var child in Kids) child.Parent = this; return Kids; }
    }
    public Node(string name, params Node[] children) { Name = name; Kids.AddRange(children); }
    public static Node Scenery(params Node[] children) => new Node("Large Scenery",
        children.Concat(new[] { new Node("Area progression").With(SceneObjectRules.AreaProgression) }).ToArray());
    public Node With(params string[] components) { Own.AddRange(components); return this; }
    public Node Solid() { Physical = true; return this; }
    public Node Family() { HasFamily = true; return this; }
    public Node Lod() { LodLevel = true; return this; }
    public Node Driven() { Animated = true; return this; }
    public Node Id(string id) { MarkerId = id; return this; }
}
// Quaternions in x, y, z, w order.
static class Turn {
    public static double[] Multiply(double[] a, double[] b) => new[] {
        a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1], a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0],
        a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3], a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2] };
    public static double[] Inverse(double[] q) => new[] { -q[0], -q[1], -q[2], q[3] };
    public static double[] Rotate(double[] q, double[] v) { var r = Multiply(Multiply(q, new[] { v[0], v[1], v[2], 0 }), Inverse(q)); return new[] { r[0], r[1], r[2] }; }
    public static double[] Yaw(double degrees) { var half = degrees * Math.PI / 360; return new[] { 0, Math.Sin(half), 0, Math.Cos(half) }; }
}
class FakePart {
    public string Id; public double[] Offset; public double[] Rotation = { 0, 0, 0, 1 }; public bool Active = true; public bool Culled, Switched;
    public bool Animated;
    public bool Constructed;
    public GameSwitch Switch = GameSwitch.Construction;
    public bool Shown = true;
    public FakePart Parent; public FakeGroup Group;
    public double Size = 1;
    public bool Renders = true, Collides, Lights;
    public bool Unreadable;
    public bool Empty { get => !Renders && !Collides && !Lights; set { if (value) Renders = Collides = Lights = false; } }
    public readonly FakeRenderer Renderer;
    public FakePart() { Renderer = new FakeRenderer { On = this }; }
}
class FakeRenderer { public FakePart On; public bool Enabled = true; }
class FakeGroupCollider { public string Id, Shape = "box"; public bool Enabled = true, Follows = true; }
class FakeCuller {
    public string Id; public double[] Offset = { 0, 0, 0 }; public double[] Registered; public bool OnRoot, Switcher; public FakePart On; public double Radius = 10, Authored = 10; public List<FakePart> Lists = new List<FakePart>();
    public bool? Simple;
    public CullerKind Kind => Switcher ? CullerKind.GameObject : (Simple ?? OnRoot) ? CullerKind.Simple : CullerKind.Renderer;
    public bool Started = true;
    public bool Visible = true;
    public Action Handler;
    public bool Shows = true;
    public List<FakeRenderer> Renders = new List<FakeRenderer>();
}
class FakeGroup {
    public double[] Position = { 100, 10, 20 }, Rotation = { 0, 0, 0, 1 };
    public bool Active = true;
    public object Parent = new object();
    public List<FakePart> Parts = new List<FakePart> {
        new FakePart { Id = "Platform#1", Offset = new[] { 0.0, 0, 5 } },
        new FakePart { Id = "Ramp#2", Offset = new[] { 4.0, 0, 0 } },
        new FakePart { Id = "Lamp#3", Offset = new[] { -3.0, 2, 0 }, Culled = true }
    };
    public List<FakeCuller> Cullers = new List<FakeCuller> { new FakeCuller { Id = "SimpleCuller#9", OnRoot = true } };
    public bool? RootCulling = true;
    public List<FakeGroupCollider> Colliders = new List<FakeGroupCollider>();
    public bool Constructed;
    public GameSwitch Switch = GameSwitch.Construction;
    public bool RailBridge;
    public string Scenery;
    public FakeGroup() { foreach (var part in Parts) part.Group = this; }
    public FakePart Add(FakePart part) { part.Group = this; Parts.Add(part); return part; }
}
class FakeRegistration { public FakeCuller Culler; public CullerKind Kind; public FakePart Owner; public double[] Centre; public double Radius; public Action<bool> Changed; public bool Removed; }
class FakeGroupWorld : IGroupWorld, IConstructionSegmentWorld, IDisposable {
    public readonly HashSet<object> ModObjects = new HashSet<object>();
    public readonly HashSet<object> Staying = new HashSet<object>();
    public virtual object FrameAbove(object handle) => null;
    public virtual object ModObjectOf(object handle) => ModObjects.Contains(handle) ? handle : null;
    public virtual Placement PlacementOf(object handle) => Observe(handle).Root.Placement;
    public virtual object MarkerGroup(object target) => null;
    public virtual Placement MarkerParentPlacement(object target) => null;
    public virtual IReadOnlyList<object> Stays(object group) => ((FakeGroup)group).Parts.Where(Staying.Contains).Cast<object>().ToArray();
    public virtual void SetPlacementKeeping(object group, Placement placement, IReadOnlyList<object> kept) {
        var standing = kept.Select(part => new KeyValuePair<object, Placement>(part, ObservePart(part).Part.Placement)).ToArray();
        SetPlacement(group, placement);
        foreach (var pair in standing) SetPartPlacement(pair.Key, pair.Value);
    }
    public bool SupportsMembership;
    public readonly HashSet<object> MapSeparate = new HashSet<object>();
    readonly Dictionary<object, bool> membership = new Dictionary<object, bool>();
    readonly HashSet<FakeGroup> selectivelyDisabled = new HashSet<FakeGroup>();
    public object PartGroup(object part) => SupportsMembership && part is FakePart child ? child.Group : null;
    public bool? PartMembership(object part) => membership.TryGetValue(part, out var separate) ? separate : (bool?)null;
    public bool IsSeparatePart(object part) => PartMembership(part) ?? (MapSeparate.Contains(part) || part is FakePart child && child.Parent != null && IsSeparatePart(child.Parent));
    public void SetPartMembership(object part, bool? separate) {
        if (separate.HasValue) membership[part] = separate.Value;
        else membership.Remove(part);
    }
    public bool? SeparateAt(object part, Placement inMap, Func<object, bool> held) {
        if (PartGroup(part) is not FakeGroup group) return null;
        return group.Parts.Any(peer => !ReferenceEquals(part, peer) && (!Below(peer, part) || held(peer)) && !IsSeparatePart(peer) &&
            !SceneObjectRules.WithinGroupRange(inMap.Position, Map(ScenePosition(peer))));
    }
    public string GroupActivityRefusal(object group) => GroupVerdict(PathOf(group))?.HoldsTrackMarkers == true ? SceneObjectRules.MarkerActivityRefusal : null;
    public string DisableRefused;
    public string DisableRefusal(object target) => DisableRefused;
    public void Dispose() => Culling.ReleaseAll();
    public readonly Dictionary<object, string[]> SegmentsOf = new Dictionary<object, string[]>();
    public readonly Dictionary<string, int> Graph = new Dictionary<string, int>(StringComparer.Ordinal);
    readonly Dictionary<object, string[]> nativeSegments = new Dictionary<object, string[]>();
    public int SegmentWrites;
    public bool StickySegments;
    public IReadOnlyList<string> ConstructionSegments(object target) => SegmentsOf.TryGetValue(target, out var ids) ? ids.ToArray() : null;
    public IReadOnlyList<string> NativeConstructionSegments(object target) {
        if (!nativeSegments.ContainsKey(target) && SegmentsOf.TryGetValue(target, out var ids)) nativeSegments[target] = ids.ToArray();
        return nativeSegments.TryGetValue(target, out var native) ? native : null;
    }
    public int SegmentMatches(string id) => Graph.TryGetValue(id, out var count) ? count : 0;
    public void SetConstructionSegments(object target, IReadOnlyList<string> ids) {
        NativeConstructionSegments(target);
        Mutations++; SegmentWrites++;
        if (StickySegments && SegmentWrites > 1) return;
        SegmentsOf[target] = ids.ToArray();
    }
    public string[] Maps = { "map" };
    public IEnumerable<string> MapIds => Maps;
    public Dictionary<string, List<object>> Objects = new Dictionary<string, List<object>>();
    public Dictionary<string, List<object>> PartsAt = new Dictionary<string, List<object>>();
    public double Origin = 1000;
    public string Refused, PartRefused;
    public int Mutations;
    public bool ThrowAfterPlacement, SkipCullingRefresh, LeavePartBehind, KeepPartBehind, KeepRootCulling, ThrowAfterPartPlacement, MoveSibling, KeepSiblingMoved;
    public bool DetachCollider, KeepColliderDetached, ChangeColliderShape, ConstructionFlips, DisturbScenery;
    bool detached; string shapeBefore;
    public readonly GameSwitchActivity Constructions;
    sealed class StandIn { internal bool Active; internal Action<bool> Changed; }
    readonly Dictionary<object, StandIn> diverted = new Dictionary<object, StandIn>();
    public bool HideSpheresOnApply;
    public void Controller(object node, bool shows) {
        if (diverted.TryGetValue(node, out var standIn)) { if (standIn.Active != shows) { standIn.Active = shows; standIn.Changed(shows); } return; }
        if (node is FakeGroup group) { group.Active = shows; Registrations(group); } else { var part = (FakePart)node; part.Active = shows; Registrations(part.Group); }
    }
    public bool Diverted(object node) => diverted.ContainsKey(node);
    sealed class ConstructionHost : IGameSwitchHost {
        readonly FakeGroupWorld world;
        internal ConstructionHost(FakeGroupWorld world) { this.world = world; }
        public GameSwitch Switches(object node) => node is FakeGroup group ? (group.Constructed ? group.Switch : GameSwitch.None) : node is FakePart part && part.Constructed ? part.Switch : GameSwitch.None;
        public bool Active(object node) => node is FakeGroup group ? group.Active : ((FakePart)node).Active;
        public void Divert(object node, bool choice, Action<bool> changed) => world.diverted[node] = new StandIn { Active = choice, Changed = changed };
        public void Restore(object node) => world.diverted.Remove(node);
        public void SetActive(object node, bool active) => world.Native.SetActive(node, active);
        public bool Alive(object node) => world.Alive(node);
    }
    public CullingPlan Plan;
    public readonly PartCullingController Culling;
    public readonly Host Native;
    public FakeGroupWorld() { Native = new Host(this); Culling = new PartCullingController(Native); Constructions = new GameSwitchActivity(new ConstructionHost(this), Culling); }
    double[] behind, sibling;
    public Dictionary<string, SceneObjectVerdict> GroupVerdicts;
    SceneObjectVerdict GroupVerdict(string path) => GroupVerdicts != null && path != null && GroupVerdicts.TryGetValue(path, out var verdict) ? verdict : null;
    string PathOf(object handle) => Objects.FirstOrDefault(pair => pair.Value.Contains(handle)).Key;
    public Dictionary<string, List<CrossbuckPadIdentity>> CrossbuckIds = new Dictionary<string, List<CrossbuckPadIdentity>>();
    public virtual IReadOnlyList<CrossbuckPadIdentity> CrossbucksAt(string scene, string path) =>
        CrossbuckIds.TryGetValue(path, out var found) ? found : new List<CrossbuckPadIdentity>();
    public IReadOnlyList<object> Find(string scene, string path) {
        if (GroupVerdicts != null && !SceneObjectRules.ResolvesGroup(GroupVerdict(path))) return new List<object>();
        return Objects.TryGetValue(path, out var found) ? found : new List<object>();
    }
    public string Refusal(object group) => (GroupVerdicts == null ? null : SceneObjectRules.GroupRefusal(GroupVerdict(PathOf(group)))) ?? Refused;
    static double[] Add(double[] a, double[] b) => a.Zip(b, (x, y) => x + y).ToArray();
    static double[] Sub(double[] a, double[] b) => a.Zip(b, (x, y) => x - y).ToArray();
    double[] Map(double[] scene) => new[] { scene[0] + Origin, scene[1], scene[2] };
    double[] SceneOf(IReadOnlyList<double> map) => new[] { map[0] - Origin, map[1], map[2] };
    static double[] ScenePosition(FakePart part) => Add(part.Group.Position, Turn.Rotate(part.Group.Rotation, part.Offset));
    static bool Enabled(FakePart part) { for (var p = part; p != null; p = p.Parent) if (!(p.Active || (p.Switched && !p.Shown))) return false; return true; }
    static bool IsBelow(FakePart part, FakePart above) { for (var p = part.Parent; p != null; p = p.Parent) if (p == above) return true; return false; }
    double[] CullerAt(FakeGroup group, FakeCuller culler) => culler.On != null ? ScenePosition(culler.On) : Add(group.Position, culler.Offset);
    static FakeCuller SimpleOn(FakeGroup group, FakePart part) => group.Cullers.FirstOrDefault(c => c.Kind == CullerKind.Simple && c.On == part);
    IReadOnlyList<object> Listed(FakeCuller culler) => ListedObjects.Union(culler.Lists, Culling.HandedOver(culler));
    bool ListedPart(FakePart part) => part.Group.Cullers.Any(c => c.Switcher && Listed(c).Contains(part));
    bool Authored(FakePart part) {
        var shared = Constructions.Effective(part);
        if (shared != null) return shared.Value;
        var own = SimpleOn(part.Group, part);
        var hidden = part.Group.Cullers.Any(c => c.Switcher && !c.Shows && Listed(c).Contains(part));
        return CullingActivity.Desired(part.Active || (part.Switched && !part.Shown) || (own != null && !own.Visible) || hidden, Culling.Desired(part));
    }
    bool Authored(FakeGroup group) {
        var own = SimpleOn(group, null);
        return CullingActivity.Desired(group.Active || (own != null && group.RootCulling == true && !own.Visible), Culling.Desired(group));
    }
    public GroupObservation Observe(object target) {
        var group = (FakeGroup)target;
        var regions = Culling.Regions(group);
        var selective = selectivelyDisabled.Contains(group);
        return new GroupObservation(new ObjectState(new Placement(Map(group.Position), (double[])group.Rotation.Clone()), !selective && (Constructions.Enabled(group) ?? Authored(group))),
            group.Parts.Select(p => new GroupPart(p.Id, p.Offset, p.Rotation, Authored(p), SimpleOn(group, p) != null || p.Culled || ListedPart(p) || p.Constructed, p, p.Parent, p.Animated, IsSeparatePart(p))),
            group.Cullers.Select(c => new GroupCuller(c.Id, c.Registered == null ? null : Map(c.Registered), Map(CullerAt(group, c)), c.Radius, c.Authored, (object)c.On ?? group, Listed(c), c.Kind, c, regions.Where(r => ReferenceEquals(r.Culler, c)))), group.Parent, group.RootCulling,
            group.Colliders.Select(c => new ColliderState(c.Id, c.Shape, c.Enabled, true, group.Active, new double[] { 0, 0, 0 }, new double[] { 0, 0, 0, 1 }, c.Follows)), group.Scenery, selective);
    }
    public bool Renders(FakePart part) {
        if (!part.Renders || !part.Renderer.Enabled || !part.Group.Active || (selectivelyDisabled.Contains(part.Group) && !IsSeparatePart(part))) return false;
        for (var node = part; node != null; node = node.Parent) if (!node.Active) return false;
        return true;
    }
    void Registrations(FakeGroup group) {
        foreach (var culler in group.Cullers.Where(c => c.Kind != CullerKind.Simple)) {
            var on = group.Active && (culler.On == null || Enabled(culler.On));
            culler.Registered = on ? culler.Registered ?? CullerAt(group, culler) : null;
        }
    }
    public void SetActive(object target, bool active) {
        Mutations++; var group = (FakeGroup)target;
        if (active && selectivelyDisabled.Remove(group)) return;
        if (!active && group.Parts.Any(IsSeparatePart)) { selectivelyDisabled.Add(group); return; }
        if (Constructions.Set(group, active)) return;
        var own = SimpleOn(group, null);
        if (!Culling.SetDesired(group, active)) group.Active = active && (own == null || own.Visible);
        if (group.RootCulling != null && !KeepRootCulling) group.RootCulling = active;
        foreach (var culler in group.Cullers) culler.Registered = active && group.Active && (culler.On == null || Enabled(culler.On)) ? CullerAt(group, culler) : null;
    }
    public virtual void SetPlacement(object target, Placement placement) {
        Mutations++; var group = (FakeGroup)target;
        var kept = group.Parts.Where(IsSeparatePart).Select(part => (part, ObservePart(part).Part.Placement)).ToArray();
        group.Position = SceneOf(placement.Position);
        group.Rotation = (double[])placement.Rotation.Clone();
        foreach (var (part, previous) in kept) SetPartPlacement(part, previous);
        if (behind != null && !KeepPartBehind) { group.Parts[0].Offset = behind; behind = null; }
        else if (LeavePartBehind && behind == null) { behind = group.Parts[0].Offset; group.Parts[0].Offset = new[] { 9.0, 9, 9 }; LeavePartBehind = false; }
        if (detached && !KeepColliderDetached) { group.Colliders[0].Follows = true; detached = false; }
        else if (DetachCollider && !detached) { group.Colliders[0].Follows = false; detached = true; DetachCollider = false; }
        if (ConstructionFlips) { ConstructionFlips = false; foreach (var part in group.Parts.Where(p => p.Constructed)) Controller(part, false); }
        if (DisturbScenery) { DisturbScenery = false; group.Scenery += " trestle moved"; }
        if (ThrowAfterPlacement) { ThrowAfterPlacement = false; throw new Exception("injected after placement"); }
    }
    public void RefreshCulling(object target, CullingPlan plan) {
        var group = (FakeGroup)target;
        Plan = plan;
        if (SkipCullingRefresh) { SkipCullingRefresh = false; return; }
        foreach (var culler in group.Cullers)
            if (group.Active && (culler.On == null || Enabled(culler.On))) culler.Registered = CullerAt(group, culler);
        Culling.Apply(group, plan);
        if (HideSpheresOnApply) { HideSpheresOnApply = false; foreach (var registration in Native.Registered.ToList()) Show(registration, false); }
        Constructions.Settle(group.Parts.Where(p => p.Constructed).Cast<object>().Concat(group.Constructed ? new object[] { group } : new object[0]));
    }
    public IReadOnlyList<IReadOnlyList<double>> Presence(object target, IReadOnlyList<object> without) {
        var part = (FakePart)target; var corners = new List<IReadOnlyList<double>>();
        var counted = part.Group.Parts.Where(p => (p == part || IsBelow(p, part)) && (without == null || !without.Any(w => w == p || (w is FakePart above && IsBelow(p, above))))).ToList();
        foreach (var p in counted.Where(p => p.Renders || p.Collides)) {
            var at = Map(ScenePosition(p));
            if (p.Unreadable) { corners.Add(at); continue; }
            for (var i = 0; i < 8; i++) corners.Add(new[] { at[0] + ((i & 1) == 0 ? -1 : 1) * p.Size / 2, at[1] + ((i & 2) == 0 ? -1 : 1) * p.Size / 2, at[2] + ((i & 4) == 0 ? -1 : 1) * p.Size / 2 });
        }
        if (!counted.Any(p => p.Renders)) foreach (var p in counted.Where(p => p.Lights)) corners.Add(Map(ScenePosition(p)));
        return corners;
    }
    public virtual IReadOnlyList<double> Anchor(object target) => Map(ScenePosition((FakePart)target));
    public Dictionary<string, PartVerdict> Verdicts;
    public IReadOnlyList<object> FindParts(string scene, string path) {
        if (GroupVerdicts != null && SceneObjectRules.Resolves(null, GroupVerdict(path)) && Objects.TryGetValue(path, out var root)) return root;
        if (Verdicts != null && Verdicts.TryGetValue(path, out var verdict) && !SceneObjectRules.Resolves(verdict)) return new List<object>();
        return PartsAt.TryGetValue(path, out var found) ? found : new List<object>();
    }
    public string PartRefusal(object part) {
        if (part is FakeGroup) return SceneObjectRules.PartRefusal(null, GroupVerdict(PathOf(part))) ?? "This object is not listed as a part";
        if (Verdicts != null) {
            var path = PartsAt.FirstOrDefault(pair => pair.Value.Contains(part)).Key;
            if (path != null && Verdicts.TryGetValue(path, out var verdict) && SceneObjectRules.PartRefusal(verdict) != null) return SceneObjectRules.PartRefusal(verdict);
        }
        return PartRefused;
    }
    public Dictionary<object, string> PlacementRefused = new Dictionary<object, string>();
    public string PlacementRefusal(object target) => PlacementRefused.TryGetValue(target, out var reason) ? reason : null;
    public string ActivityRefusal(object part) => ((FakePart)part).Switched || ListedPart((FakePart)part) ? "A culler of the game switches this part by camera distance" : null;
    public string FollowingRefusal(object target) {
        var group = target is FakeGroup root ? root : ((FakePart)target).Group;
        return SceneObjectRules.FollowingRefusal(GroupVerdict(PathOf(group))?.Bridge ?? BridgeKind.None);
    }
    public PartObservation ObservePart(object target) {
        var part = (FakePart)target; var group = part.Group;
        var parent = part.Parent == null ? new Placement(Map(group.Position), (double[])group.Rotation.Clone()) : new Placement(Map(ScenePosition(part.Parent)), Turn.Multiply(group.Rotation, part.Parent.Rotation));
        return new PartObservation(new ObjectState(new Placement(Map(ScenePosition(part)), Turn.Multiply(group.Rotation, part.Rotation)), Constructions.Enabled(part) ?? Authored(part)), group, Observe(group), (object)part.Parent ?? group, parent, IsSeparatePart(part));
    }
    public void SetPartActive(object target, bool active) {
        Mutations++; var part = (FakePart)target;
        if (Constructions.Set(part, active)) return;
        if (!Culling.SetDesired(part, active)) part.Active = active;
        foreach (var culler in part.Group.Cullers.Where(c => c.On != null && (c.On == part || Below(c.On, part)))) culler.Registered = active && part.Group.Active && Enabled(culler.On) ? CullerAt(part.Group, culler) : null;
    }
    public virtual void SetPartPlacement(object target, Placement placement) {
        Mutations++; var part = (FakePart)target; var group = part.Group;
        var inverse = Turn.Inverse(group.Rotation);
        var offset = Turn.Rotate(inverse, Sub(SceneOf(placement.Position), group.Position)); var rotation = Turn.Multiply(inverse, placement.Rotation);
        var undo = Turn.Inverse(part.Rotation);
        foreach (var child in group.Parts.Where(p => Below(p, part))) {
            var local = Turn.Rotate(undo, Sub(child.Offset, part.Offset));
            child.Offset = Add(offset, Turn.Rotate(rotation, local)); child.Rotation = Turn.Multiply(rotation, Turn.Multiply(undo, child.Rotation));
        }
        part.Offset = offset; part.Rotation = rotation;
        var other = group.Parts.First(p => p != part && p.Parent == null && !Below(part, p));
        if (sibling != null && !KeepSiblingMoved) { other.Offset = sibling; sibling = null; }
        else if (MoveSibling && sibling == null) { sibling = other.Offset; other.Offset = new[] { 7.0, 7, 7 }; MoveSibling = false; }
        if (shapeBefore != null) { group.Colliders[0].Shape = shapeBefore; shapeBefore = null; }
        else if (ChangeColliderShape && group.Colliders.Count != 0) { shapeBefore = group.Colliders[0].Shape; group.Colliders[0].Shape = "box size=1,1,1"; ChangeColliderShape = false; }
        if (ThrowAfterPartPlacement) { ThrowAfterPartPlacement = false; throw new Exception("injected after part placement"); }
    }
    public virtual bool Alive(object handle) => handle is FakeGroup group ? Objects.Values.Any(list => list.Contains(group)) : handle is FakePart part && part.Group.Parts.Contains(part);
    public virtual bool Below(object target, object above) {
        if (!(target is FakePart part) || !part.Group.Parts.Contains(part)) return false;
        if (above is FakeGroup group) return part.Group == group;
        for (var p = part.Parent; p != null; p = p.Parent) if (p == above) return true;
        return false;
    }
    public void See(FakeGroup group, FakeCuller culler, bool visible) {
        culler.Visible = visible;
        if (culler.Handler != null) culler.Handler(); else Native.Game(group, culler);
    }
    public void Start(FakeCuller culler) { culler.Started = true; culler.Handler = null; }
    public void Show(FakeRegistration registration, bool shows) => registration.Changed(shows);

    public sealed class Host : ICullingHost {
        readonly FakeGroupWorld world;
        internal Host(FakeGroupWorld world) { this.world = world; }
        public readonly List<FakeRegistration> Registered = new List<FakeRegistration>();
        public bool Unloading, ManagersGone, NoManager, FailWrites;
        public int ManagerCalls, Writes;
        sealed class HookToken { internal Action Before, Installed; }
        public bool Available => !Unloading;
        FakeGroup GroupOf(FakeCuller culler) => world.Objects.Values.SelectMany(list => list).OfType<FakeGroup>().FirstOrDefault(g => g.Cullers.Contains(culler));
        public Func<object, Exception> FailAlive;
        public bool Alive(object target) => FailAlive?.Invoke(target) is Exception failure ? throw failure :
            target is FakeCuller culler ? GroupOf(culler) != null && (culler.On == null || world.Alive(culler.On)) : target is FakeRenderer renderer ? world.Alive(renderer.On) : world.Alive(target);
        public bool Started(object culler) => ((FakeCuller)culler).Started;
        public bool Visible(object simpleCuller) => ((FakeCuller)simpleCuller).Visible;
        internal void Game(FakeGroup group, FakeCuller culler) { if (culler.On != null) culler.On.Active = culler.Visible; else group.Active = culler.Visible; }
        public object Hook(object simpleCuller, bool replace, Func<bool> changed) {
            var culler = (FakeCuller)simpleCuller; var before = culler.Handler; var group = GroupOf(culler);
            var token = new HookToken { Before = before };
            void Before() { if (before != null) before(); else Game(group, culler); }
            token.Installed = () => { if (!replace) Before(); if (!changed() && replace) Before(); };
            culler.Handler = token.Installed;
            return token;
        }
        public bool Unhook(object simpleCuller, object hook) {
            var culler = (FakeCuller)simpleCuller; var token = (HookToken)hook;
            if (culler.Handler != token.Installed) return false;
            culler.Handler = token.Before;
            return true;
        }
        public object Register(object culler, CullerKind kind, object owner, IReadOnlyList<double> centre, double radius, Action<bool> changed) {
            if (NoManager) return null;
            ManagerCalls++;
            var registration = new FakeRegistration { Culler = (FakeCuller)culler, Kind = kind, Owner = (FakePart)owner, Centre = world.SceneOf(centre), Radius = radius, Changed = changed };
            Registered.Add(registration);
            return registration;
        }
        public bool Live(object registration) => !((FakeRegistration)registration).Removed && !ManagersGone;
        public void Move(object registration, IReadOnlyList<double> centre, double radius) { ManagerCalls++; var r = (FakeRegistration)registration; r.Centre = world.SceneOf(centre); r.Radius = radius; }
        public void Release(object registration) { ManagerCalls++; var r = (FakeRegistration)registration; r.Removed = true; Registered.Remove(r); }
        public IReadOnlyList<double> Sphere(object registration) { ManagerCalls++; var r = (FakeRegistration)registration; var map = world.Map(r.Centre); return new[] { map[0], map[1], map[2], r.Radius }; }
        public void SetActive(object node, bool active) {
            if (FailWrites) throw new Exception("injected write failure");
            Writes++;
            if (node is FakeGroup group) { group.Active = active; world.Registrations(group); }
            else { var part = (FakePart)node; part.Active = active; world.Registrations(part.Group); }
        }
        public IReadOnlyList<object> Renderers(object rendererCuller) => ((FakeCuller)rendererCuller).Renders.ToArray();
        public void SetRenderers(object rendererCuller, IReadOnlyList<object> renderers) => ((FakeCuller)rendererCuller).Renders = renderers.Cast<FakeRenderer>().ToList();
        public bool Shows(object culler) => ((FakeCuller)culler).Shows;
        public void SetEnabled(object renderer, bool enabled) { Writes++; ((FakeRenderer)renderer).Enabled = enabled; }
        public bool Under(object renderer, object node) { var on = ((FakeRenderer)renderer).On; return on == node || (node is FakePart above && IsBelow(on, above)); }
        public int Unlist(object gameObjectCuller, object node) { var list = ((FakeCuller)gameObjectCuller).Lists; var index = list.IndexOf((FakePart)node); if (index >= 0) list.RemoveAt(index); return index; }
        public void Relist(object gameObjectCuller, object node, int index) { var list = ((FakeCuller)gameObjectCuller).Lists; if (!list.Contains((FakePart)node)) list.Insert(Math.Min(index, list.Count), (FakePart)node); }
    }
}

static class SceneObjectTests {
    const string Scene = "BushnellWhittier-MapManager", HousePath = "World/Large Scenery/Bryson/Bryson House Track";
    static readonly double[] DefaultTurn = { 0, 0.130526, 0, 0.991445 };
    static string Group(string id, double x = 1110, string path = HousePath, string extra = "") =>
        SceneMod(id, Scene, path, "UnityEngine.Transform", SceneObjects.Structure, new[] { x, 10, 20 }, DefaultTurn, extra: extra);
    static (FakeGroupWorld world, FakeGroup group, SceneObjects scene) Setup() {
        var world = new FakeGroupWorld(); var group = new FakeGroup();
        world.Objects[HousePath] = new List<object> { group };
        var scene = new SceneObjects(world);
        world.SetActive(group, true); world.Mutations = 0;
        return (world, group, scene);
    }
    static double[] Offsets(FakeGroup group) => group.Parts.SelectMany(p => p.Offset).ToArray();
    static bool[] Activity(FakeGroup group) => group.Parts.Select(p => p.Active).ToArray();
    static SceneObjectVerdict At(IReadOnlyList<SceneObjectVerdict> verdicts, string path) => verdicts.SingleOrDefault(v => v.Path == path);
    static readonly TargetIdentity Identity = new TargetIdentity(Scene, HousePath, SceneObjects.ComponentType, SceneObjects.Structure);

    public static void Run() {
        ListsSimpleTopObjects();
        GroupMembershipUsesMapPlacements();
        APartModObjectDirectlyBelowLargeSceneryIsATopObject();
        LeavesOutGroupsThatHoldAnExcludedKind();
        CoverageRulesKeepObjectsOut();
        NativeObjectsStayOutRegardlessOfNames();
        BridgeScopeFollowsConstructionTargets();
        CrossingContainersHoldTheirChildren();
        GroupMoveMovesTheWholeGroup();
        EnabledChangesOnlyTheRoot();
        UnmatchedAndAmbiguousPathsFailBeforeMutation();
        AnotherMapContextFailsBeforeMutation();
        RepeatedApplicationAccumulatesNoOffset();
        PreflightRefusalLeavesSceneAndScenePatchFileUnchanged();
        FailureAfterMutationRestoresTheGroup();
        IncompleteCleanupBlocksRetry();
        EditingHistoryRemovalAndSave();
        VersionHoldsWithoutTheCapability();
        SpanScopeFollowsProvenance();
        EffectsGiveNoPresence();
        ListingDoesNotFollowTheCamera();
        AnimatedDrivenAndPileExclusionRulesHold();
        Console.WriteLine("PASS: scene object with child objects rule, coverage rules, group placement and activity, refusal, restoration and scene patch editing");
    }

    static void GroupMembershipUsesMapPlacements() {
        const string span = "Track.TrackSpan";
        foreach (var row in new[] {
            (Name: "largest set rather than first", X: new[] { -340.0, 0, 275, 290 }, Staying: -1, OtherRoot: -1, Members: new[] { 1, 2, 3 }),
            (Name: "first equal set in hierarchy order", X: new[] { 600.0, 300, 0 }, Staying: -1, OtherRoot: -1, Members: new[] { 0, 1 }),
            (Name: "exact group range", X: new[] { 0.0, 373, 800, 900 }, Staying: -1, OtherRoot: -1, Members: new[] { 0, 1 }),
            (Name: "nearby object under another root", X: new[] { 0.0, 30, 600, 50 }, Staying: -1, OtherRoot: 3, Members: new[] { 0, 1 }),
            (Name: "detection span stays at track", X: new[] { 0.0, 300, 600, 660 }, Staying: 3, OtherRoot: -1, Members: new[] { 0, 1 }),
            (Name: "no pair within range", X: new[] { 0.0, 374, 750 }, Staying: -1, OtherRoot: -1, Members: new[] { 0 }),
        }) {
            var parts = row.X.Select((_, i) => new Node("Part " + (row.X.Length - i)).Solid()).ToArray();
            if (row.Staying >= 0) parts[row.Staying].With(span).Family();
            var root = new Node("Root", parts.Where((_, i) => i != row.OtherRoot).ToArray()).Solid();
            var other = row.OtherRoot == -1 ? new Node("Other").Solid() : new Node("Other", parts[row.OtherRoot]).Solid();
            var positions = parts.Select((p, i) => (p, at: new[] { row.X[i], 0, 0 })).ToDictionary(p => (IHierarchyNode)p.p, p => p.at);
            var listed = SceneObjectRules.Parts(SceneObjectRules.Classify(new Node("World", new Node("Structures", root, other))), p => positions.TryGetValue(p, out var at) ? at : null);
            var members = listed.Where(v => v.GroupPath == "World/Structures/Root" && v.Disposition == PartDisposition.Part).Select(v => Array.IndexOf(parts, v.Node)).ToArray();
            Assert(members.SequenceEqual(row.Members) && parts.Where((_, i) => i != row.Staying).All(p => listed.Any(v => ReferenceEquals(v.Node, p) && v.Disposition == PartDisposition.Part)), row.Name);
        }
        Node Mesh(string name) => new Node(name).Solid().With("UnityEngine.MeshRenderer", "UnityEngine.MeshFilter", "UnityEngine.Transform");
        Node End(string name) => new Node(name, Enumerable.Range(0, 6).Select(i => Mesh("Model " + i)).ToArray()).With("UnityEngine.Transform");
        var deck = new Node("Unlabelled Deck", new[] { End("First End") }.Concat(Enumerable.Range(0, 5).Select(i => Mesh("Panel " + i))).Concat(new[] { End("Last End") }).ToArray())
            .Solid().With("UnityEngine.BoxCollider", "UnityEngine.Transform");
        var deckVerdicts = SceneObjectRules.Classify(new Node("World", Node.Scenery(deck)));
        var bridge = deckVerdicts.Single(v => ReferenceEquals(v.Node, deck));
        var bridgeParts = SceneObjectRules.Parts(deckVerdicts, n => new[] { 0.0, 0, deck.Kids.IndexOf((Node)n) * 2.0 });
        Assert(bridge.Bridge == BridgeKind.Rail && bridge.Disposition == GroupDisposition.Group
            && bridgeParts.Where(p => p.Disposition == PartDisposition.Part).Select(p => p.Node).SequenceEqual(deck.Kids)
            && bridgeParts.Where(p => p.Disposition == PartDisposition.Part).All(p => SceneObjectRules.GroupRefusal(null, p) == SceneObjectRules.BridgePartIsGrouped), "Collider deck is one rail bridge with 7 parts");
        var oldTarget = bridgeParts.First(p => p.FormerBridgeGroup);
        var (worldWithBridge, oldPart, scene) = Setup();
        worldWithBridge.Objects[oldTarget.Path] = new List<object> { oldPart };
        worldWithBridge.Refused = SceneObjectRules.GroupRefusal(null, oldTarget);
        var oldPatch = new PatchEngine(scene).Apply(Doc(Group("old-part", path: oldTarget.Path))).Outcomes["old-part"];
        Assert(!oldPatch.Applied && oldPatch.Error == SceneObjectRules.BridgePartIsGrouped && worldWithBridge.Mutations == 0, "Standalone edit fails before mutation");
    }

    static void NativeObjectsStayOutRegardlessOfNames() {
        var rules = new (string Type, string Reason)[] {
            ("Game.MapObjectActivation", SceneObjectRules.NativeMapData), ("Track.TurntableController", SceneObjectRules.NativeMapData), ("Track.TrackObjectManager", SceneObjectRules.NativeMapData),
            ("Track.TrackRebuilder", SceneObjectRules.NativeMapData), ("Track.TrackLodController", SceneObjectRules.NativeMapData), ("Track.SwitchStand", SceneObjectRules.NativeMapData),
            ("Track.SwitchPointRails", SceneObjectRules.NativeMapData), ("Track.Signals.SignalStorage", SceneObjectRules.SystemObject), ("Track.Signals.CTCSwitchMonitor", SceneObjectRules.SystemObject),
            ("Track.Signals.CTCPanelController", SceneObjectRules.SystemObject), ("Track.Signals.CTCSignalModelController", SceneObjectRules.SystemObject), ("Cameras.StationaryCameraController", SceneObjectRules.SystemObject),
            ("Game.Progression.MapFeature", SceneObjectRules.SystemObject), ("Game.Progression.SetupDescriptor", SceneObjectRules.SystemObject), ("Model.Ops.OpsController", SceneObjectRules.SystemObject),
            ("Map.Runtime.MapManager", SceneObjectRules.SystemObject), ("RollingStock.BuilderPhotoController", SceneObjectRules.BuilderPhotoRig), ("UI.Map.MapLabel", SceneObjectRules.MapLabel),
        };
        foreach (var name in new[] { "CTC", "Renamed", "Depot" }) foreach (var rule in rules) {
            var part = new Node("Part").Solid();
            var holder = new Node(name, part).With(rule.Type);
            var verdicts = SceneObjectRules.Classify(new Node("Renamed world", holder));
            Assert(SceneObjectRules.ScopeExclusion(holder) == rule.Reason && SceneObjectRules.ScopeExclusion(part) == rule.Reason && verdicts.Count == 1 && verdicts[0].Disposition == GroupDisposition.NotListed, rule.Type);
        }
        var marker = new Node("Renamed placement").With(SceneObjectRules.Marker);
        _ = new Node("Renamed setup", marker).With(SceneObjectRules.SetupDescriptor).Children;
        Assert(SceneObjectRules.ScopeExclusion(marker, starterPlacement: true) == null && SceneObjectRules.ScopeExclusion(marker) == SceneObjectRules.SystemObject, "Setup marker scope");
        Assert(SceneObjectRules.Classify(new Node("Renamed world", new Node("CTC", new Node("MapManager").Solid()))).Single().Disposition == GroupDisposition.Group, "Former root names do not exclude scenery");
        foreach (var directional in new[] { true, false }) {
            var light = new Node("Renamed light") { DirectionalLight = directional }.With("UnityEngine.Light");
            Assert(SceneObjectRules.ScopeExclusion(light) == (directional ? SceneObjectRules.SystemObject : null), "Directional light only");
        }
        var model = new Node("Mesh").Solid();
        var milepost = new Node("Renamed milepost", model).With(SceneObjectRules.Milepost);
        _ = milepost.Children;
        Assert(SceneObjectRules.ScopeExclusion(milepost) == null && SceneObjectRules.ScopeExclusion(model) != null, "Milepost stays one object");
        var shed = new Node("Shed", new Node("Renamed prop").With(SceneObjectRules.MapObject).Solid(), new Node("Roof").Solid());
        var places = Node.Scenery(new Node("Renamed town", shed)); places.Name = "Renamed scenery";
        var group = SceneObjectRules.Classify(new Node("Renamed world", places)).Single();
        Assert(group.Node == shed && group.Disposition == GroupDisposition.InspectionOnly && group.Reason == SceneObjectRules.GroupContainsNativeData, "Group with native object is inspection only");
    }

    static void SpanScopeFollowsProvenance() {
        foreach (var (a, b, c, listed) in new[] { (false, false, false, false), (true, false, false, true), (false, true, false, true), (false, false, true, true) })
            Assert(SceneObjectRules.SpanListed(a, b, c) == listed, "Runtime span stays out; crossings keep spans");
    }

    static void BridgeScopeFollowsConstructionTargets() {
        foreach (var (name, shape, listed) in new[] {
            ("Bridge", "separate", true), ("Renamed", "separate", true), ("Bridge", "no-collider", false),
            ("Bridge", "no-culler", false), ("Bridge", "no-targets", false), ("Bridge", "unrelated-target", false), ("Bridge", "on-bridge", false),
        }) {
            var deck = new Node("Renamed deck") { Collider = shape != "no-collider" };
            var root = new Node(name, deck);
            if (shape != "no-culler") root.With(SceneObjectRules.RendererCuller);
            var control = shape == "on-bridge" ? root : new Node("Renamed controller");
            control.With(SceneObjectRules.ConstructionController);
            control.ConstructionTargets = shape == "no-targets" ? Array.Empty<Node>() : shape == "unrelated-target" ? new[] { deck, new Node("Unrelated") } : new[] { deck };
            _ = root.Children;
            Assert(ReferenceEquals(SceneObjectRules.ControlledBridge(control), listed ? root : null), "Bridge scope for " + shape);
        }
    }

    static void ListingDoesNotFollowTheCamera() {
        Node Paperboard(bool near) {
            Node Pile(string name) {
                var pile = new Node(name).With("Scenery.Pile");
                if (near) { var collider = new Node("Pile Collider").With("UnityEngine.MeshCollider").Solid(); collider.Serialized = false; pile.Kids.Add(collider); }
                return pile;
            }
            return new Node("World", Node.Scenery(new Node("Sylva", new Node("Sylva Paperboard", Pile("Pile"), Pile("Pile (1)")).With("Scenery.BulkIndustryStorageSynchronizer"))));
        }
        SceneObjectVerdict Verdict(bool near) => At(SceneObjectRules.Classify(Paperboard(near)), "World/Large Scenery/Sylva/Sylva Paperboard");
        Assert(Verdict(false).Disposition == GroupDisposition.Group && Verdict(true).Disposition == Verdict(false).Disposition && Verdict(true).Reason == Verdict(false).Reason,
            "Pile collider created near camera does not alter verdict");
        var runtime = new Node("Spawned Marker").With("Track.TrackMarker").Solid(); runtime.Serialized = false;
        var shed = At(SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Town", new Node("Shed", new Node("Wall").Solid(), runtime))))), "World/Large Scenery/Town/Shed");
        Assert(shed.Disposition == GroupDisposition.Group, "Runtime child does not make group inspection only");
    }

    static void EffectsGiveNoPresence() {
        foreach (var (type, r, c, l, expected) in new[] {
            ("UnityEngine.Transform", false, false, false, false), ("UnityEngine.VFX.VisualEffect", false, false, false, false),
            ("UnityEngine.VFX.VFXRenderer", true, false, false, false), ("Effects.ClockDrivenVisualEffect", false, false, false, false),
            ("UnityEngine.ParticleSystemRenderer", true, false, false, false),
            ("UnityEngine.MeshRenderer", true, false, false, true), ("UnityEngine.SkinnedMeshRenderer", true, false, false, true),
            ("UnityEngine.BoxCollider", false, true, false, true), ("UnityEngine.Light", false, false, true, true),
        }) Assert(SceneObjectRules.GivesPresence(type, r, c, l) == expected, type);
    }

    static (Store, NativeMapEditor, PatchEditingSession) Session(SceneTargetHandler scene, Store store = null) {
        store = store ?? new Store(); var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), mapEditor, store); mapEditor.Session = session;
        return (store, mapEditor, session);
    }

    static void VersionHoldsWithoutTheCapability() {
        var (_, _, session) = Session(new Scene { Maps = new[] { "map" } }, new Store { Patch = Doc(Group("move-house")) });
        Assert(session.MinimumPatcherVersion == SceneObjects.RequiredVersion, "Requires group capability version");
    }

    static void AnotherMapContextFailsBeforeMutation() {
        var (world, group, scene) = Setup();
        var result = new PatchEngine(scene).Apply(DocFor("other-map", Group("move-house")));
        Assert(result.Error != null && result.Outcomes.Count == 0 && world.Mutations == 0 && group.Position[0] == 100, "Wrong map context rejected");
    }

    static void RepeatedApplicationAccumulatesNoOffset() {
        var (world, group, scene) = Setup();
        var offsets = Offsets(group); var engine = new PatchEngine(scene);
        engine.Apply(Doc(Group("move-house")));
        Assert(engine.Apply(Doc(Group("move-house"))).Outcomes["move-house"].Applied && group.Position.SequenceEqual(new[] { 110.0, 10, 20 }) && Offsets(group).SequenceEqual(offsets), "Repeated apply keeps placement");
        world.Origin = 1010;
        Assert(new PatchEngine(scene).Apply(Doc(Group("move-house"))).Outcomes["move-house"].Applied && group.Position[0] == 100, "Changed origin reaches same map placement");
    }

    static void PreflightRefusalLeavesSceneAndScenePatchFileUnchanged() {
        var (world, group, scene) = Setup();
        world.Refused = "The group's scene is not loaded";
        var outcome = new PatchEngine(scene).Apply(Doc(Group("move-house"))).Outcomes["move-house"];
        Assert(!outcome.Applied && outcome.Failure == FailureKind.Refused && world.Mutations == 0 && group.Position[0] == 100 && group.Active, "Refused group untouched");
        var (_, mapEditor, session) = Session(scene);
        var before = session.ScenePatchFileText;
        Assert(!session.Edit(Identity, new Placement(new[] { 1110.0, 10, 20 }, new[] { 0.0, 0, 0, 1 }), null).Applied && session.ScenePatchFileText == before && world.Mutations == 0 && !mapEditor.CanUndo, "Editing refusal unchanged");
    }

    static void FailureAfterMutationRestoresTheGroup() {
        foreach (var (inject, extra) in new (Action<FakeGroupWorld>, string)[] {
            (w => w.ThrowAfterPlacement = true, ",\"active\":false"), (w => w.SkipCullingRefresh = true, ""), (w => w.LeavePartBehind = true, ",\"active\":false"),
        }) {
            var (world, group, scene) = Setup();
            var offsets = Offsets(group); inject(world);
            var outcome = new PatchEngine(scene).Apply(Doc(Group("move-house", extra: extra))).Outcomes["move-house"];
            Assert(!outcome.Applied && outcome.Failure == FailureKind.Restored
                && group.Position.SequenceEqual(new[] { 100.0, 10, 20 }) && group.Rotation[3] == 1 && group.Active
                && Offsets(group).SequenceEqual(offsets) && group.Cullers.All(c => c.Registered.SequenceEqual(new[] { 100.0, 10, 20 })), "Failure restores group");
        }
    }

    static void IncompleteCleanupBlocksRetry() {
        var (world, _, scene) = Setup();
        world.LeavePartBehind = world.KeepPartBehind = true;
        var engine = new PatchEngine(scene);
        Assert(engine.Apply(Doc(Group("move-house"))).Outcomes["move-house"].Failure == FailureKind.IncompleteCleanup, "Incomplete cleanup reported");
        world.LeavePartBehind = world.KeepPartBehind = false; var mutations = world.Mutations;
        var retry = engine.Apply(Doc(Group("again", 1120))).Outcomes["again"];
        Assert(!retry.Applied && retry.Failure == FailureKind.Blocked && world.Mutations == mutations, "Retry blocked");
    }

    static void EditingHistoryRemovalAndSave() {
        var (_, group, scene) = Setup(); var offsets = Offsets(group);
        var (store, mapEditor, session) = Session(scene);
        var moved = new Placement(new[] { 1110.0, 10, 20 }, DefaultTurn);
        Assert(session.Edit(Identity, moved, null).Applied && group.Position[0] == 110 && Offsets(group).SequenceEqual(offsets), "Group move applies");
        Assert(session.Edit(Identity, null, false).Applied && !group.Active, "Disable deactivates root");
        var item = (JObject)JObject.Parse(session.ScenePatchFileText)["modifications"].First.First;
        Assert((string)item["target"]["structure"] == SceneObjects.Structure && (string)item["target"]["component"] == "UnityEngine.Transform" && item["placement"] != null && (bool)item["active"] == false, "File records group edits");
        var all = new[] { PatchEditingSession.NativeData, PatchEditingSession.PatchData, PatchEditingSession.Metadata };
        var none = Array.Empty<string>();
        void Persistence(bool dirty, string[] outstanding, string step) => Assert(mapEditor.IsDirty == dirty && session.Outstanding(mapEditor.NativeDirty).SequenceEqual(outstanding), step);
        void Step(Action act, bool dirty, string[] outstanding, bool active, double x, string step) {
            act(); Assert(group.Active == active && group.Position[0] == x, step); Persistence(dirty, outstanding, step);
        }
        Persistence(true, all, "Move + disable");
        Step(mapEditor.Undo, true, all, true, 110, "Undo disable");
        Step(mapEditor.Undo, false, none, true, 100, "Undo move");
        Assert(Offsets(group).SequenceEqual(offsets), "Offsets preserved on undo");
        Step(mapEditor.Redo, true, all, true, 110, "Redo move");
        Step(mapEditor.Redo, true, all, false, 110, "Redo disable");
        Assert(mapEditor.Save() == null && store.Info.Contains("crankyant/scene-patcher >=0.5.0") && (int)JObject.Parse(store.Patch)["formatVersion"] == 1, "Save succeeds");
        Persistence(false, none, "After Save");
        Step(mapEditor.Undo, true, new[] { PatchEditingSession.NativeData, PatchEditingSession.PatchData }, true, 110, "Undo after Save");
        Step(mapEditor.Redo, false, none, false, 110, "Redo back to saved");
        var fresh = new FakeGroup(); var replay = new FakeGroupWorld(); replay.Objects[HousePath] = new List<object> { fresh };
        Assert(new PatchEngine(new SceneObjects(replay)).Apply(store.Patch).Outcomes.Values.Single().Applied && fresh.Position[0] == 110 && !fresh.Active && fresh.Parts.Count == 3, "Reload reproduces");
        Assert(session.Remove(Identity).Applied && group.Position[0] == 100 && group.Active && Offsets(group).SequenceEqual(offsets), "Remove restores");
        mapEditor.Undo(); Assert(group.Position[0] == 110 && !group.Active && !mapEditor.IsDirty, "Undo removal restores saved edits");
        var strict = new Store { Info = "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.9.0\"]}}" };
        var (_, _, otherScene) = Setup();
        var (_, strictEditor, kept) = Session(otherScene, strict);
        Assert(kept.Edit(Identity, moved, null).Applied && strictEditor.Save() == null && strict.Info.Contains("crankyant/scene-patcher >=0.9.0") && !strict.Info.Contains(">=0.5.0"), "Stricter version retained");
    }

    static void GroupMoveMovesTheWholeGroup() {
        var (_, group, scene) = Setup(); var offsets = Offsets(group); var activity = Activity(group);
        var result = new PatchEngine(scene).Apply(Doc(Group("move-house")));
        Assert(result.Error == null && result.Outcomes["move-house"].Applied && group.Position.SequenceEqual(new[] { 110.0, 10, 20 }) && group.Rotation[1] == 0.130526
            && Offsets(group).SequenceEqual(offsets) && Activity(group).SequenceEqual(activity) && group.Cullers.All(c => c.Registered.SequenceEqual(new[] { 110.0, 10, 20 })), "Group, parts, and culling move");
    }

    static void EnabledChangesOnlyTheRoot() {
        var (world, group, scene) = Setup(); var activity = Activity(group);
        Assert(new PatchEngine(scene).Apply(Doc(Group("disable-house", extra: ",\"active\":false"))).Outcomes["disable-house"].Applied
            && !group.Active && Activity(group).SequenceEqual(activity) && group.Cullers.All(c => c.Registered == null) && group.RootCulling == false, "Disable affects root");
        Assert(new PatchEngine(scene).Apply(Doc(Group("enable-house", extra: ",\"active\":true"))).Outcomes["enable-house"].Applied
            && group.Active && Activity(group).SequenceEqual(activity) && group.Cullers.All(c => c.Registered != null) && group.RootCulling == true, "Enable restores root");
        world.KeepRootCulling = true;
        var stuck = new PatchEngine(scene).Apply(Doc(Group("stuck", extra: ",\"active\":false"))).Outcomes["stuck"];
        Assert(!stuck.Applied && stuck.Failure == FailureKind.Restored && group.Active && group.RootCulling == true, "Unpaused root culler restores");
    }

    static void UnmatchedAndAmbiguousPathsFailBeforeMutation() {
        var (world, group, scene) = Setup();
        world.Objects["World/Large Scenery/Bryson/Twin"] = new List<object> { new FakeGroup(), new FakeGroup() };
        var result = new PatchEngine(scene).Apply(Doc(Group("missing", path: HousePath + "/Platform"), Group("twin", path: "World/Large Scenery/Bryson/Twin"), Group("move-house")));
        Assert(!result.Outcomes["missing"].Applied && !result.Outcomes["twin"].Applied && result.Outcomes["twin"].ResolvedTarget == null
            && result.Outcomes["move-house"].Applied && world.Mutations == 1 && group.Position[0] == 110, "Bad paths fail without blocking sibling");
        Assert(!new PatchEngine(scene).Apply(Doc(Group("transform-elsewhere").Replace("scene-object-v1", "bridge-colliders-v1"))).Outcomes["transform-elsewhere"].Applied, "Other structure not resolved");
    }

    static Node Pad() => new Node("Crossing Pad").With("Track.TrackMarker", "Track.TrackCurveMeshBuilder").Solid().Family();
    static Node Whistle(string side) => new Node("Whistle Sign " + side).With("Track.TrackMarker", "Track.TrackRelativePosition").Solid().Family();
    static Node Crossbuck(string name) => new Node(name, new Node("LOD0").Solid(), new Node("LOD1").Solid()).With("Helpers.Culling.RendererCuller");
    static Node Unprotected(string name) => new Node(name, Pad(), Whistle("E"), Whistle("W"), Crossbuck("Sign-Crossing0 (1)"), Crossbuck("Sign-Crossing0 (2)"));

    static void CrossingContainersHoldTheirChildren() {
        var setup = new Node("Grade Crossing Setup", new Node("Mast").Solid()).With("Track.Crossings.GradeCrossingController").Family();
        var world = new Node("World",
            new Node("Roads Bryson",
                new Node("US19 Gov Island", setup, new Node("Concrete Road Bridge - 60m").With(SceneObjectRules.RendererCuller, "Map.Runtime.MaskComponents.RectangleMapMask").Solid()),
                new Node("Old River Rd", Unprotected("Crossing Unprotected"), Unprotected("Crossing Unprotected"), Unprotected("Crossing Unprotected")),
                Unprotected("Crossing Unprotected (1)")),
            Node.Scenery(new Node("Bryson", new Node("Station Yard", Pad(), new Node("Shed").Solid()))));
        var verdicts = SceneObjectRules.Classify(world);
        Assert(At(verdicts, "World/Roads Bryson/US19 Gov Island") == null && At(verdicts, "World/Roads Bryson/US19 Gov Island/Grade Crossing Setup")?.Disposition == GroupDisposition.ExistingFamily, "Crossing container holds children");
        Assert(At(verdicts, "World/Roads Bryson/US19 Gov Island/Concrete Road Bridge - 60m") is SceneObjectVerdict island && island.Disposition == GroupDisposition.Group && island.Subcategory == SceneObjectCategories.RoadBridges, "Road bridge in container listed");
        var crossbucks = verdicts.Where(v => v.Path.StartsWith("World/Roads Bryson/Old River Rd/", StringComparison.Ordinal) && v.Path.EndsWith(")", StringComparison.Ordinal)).ToArray();
        Assert(At(verdicts, "World/Roads Bryson/Old River Rd") == null && crossbucks.Length == 6 && crossbucks.All(v => v.Disposition == GroupDisposition.Group && v.Crossbuck && v.Category == SceneObjectCategories.GradeCrossing), "Unprotected containers expose crossbucks");
        var single = verdicts.Where(v => v.Path.StartsWith("World/Roads Bryson/Crossing Unprotected (1)/", StringComparison.Ordinal)).ToArray();
        Assert(single.Count(v => v.Disposition == GroupDisposition.ExistingFamily) == 3 && single.Count(v => v.Crossbuck && v.Disposition == GroupDisposition.Group) == 2 && At(verdicts, "World/Roads Bryson/Crossing Unprotected (1)") == null, "Pad/whistles keep families");
        var yard = At(verdicts, "World/Large Scenery/Bryson/Station Yard");
        Assert(yard?.Disposition == GroupDisposition.InspectionOnly && yard.Reason == SceneObjectRules.CrossingPadReason && yard.ReasonIsSentence, "Group holding pad is inspection only");
    }

    static void CoverageRulesKeepObjectsOut() {
        var runtime = new Node("Spawned Car").Solid(); runtime.Serialized = false;
        var world = new Node("World",
            new Node("Signs", new Node("Loc: Sylva Int").Solid().Family(), new Node("USGS Comment").With("Helpers.Comment")),
            new Node("Roads Bryson", runtime, new Node("br-depot").With("Game.MapObjectActivation").Solid()),
            new Node("Map Labels", new Node("Bryson").With("UI.Map.MapLabel").Solid(), new Node("Station Icons", new Node("Icon").With("UI.Map.MapIcon", "UnityEngine.Canvas").Solid().Family())),
            new Node("Builder Photo Setup", new Node("Backdrop").Solid()).With(SceneObjectRules.PhotoController),
            new Node("Track", new Node("Segment Mesh").Solid()).With("Track.TrackObjectManager", "Game.MapLoader"),
            new Node("Telegraph Poles", new Node("Pole").Solid()).With("TelegraphPoles.TelegraphPoleManager")).With(SceneObjectRules.WorldTransformer);
        var verdicts = SceneObjectRules.Classify(world);
        foreach (var (path, disposition, rule) in new[] {
            ("World/Signs/Loc: Sylva Int", GroupDisposition.ExistingFamily, (string)null), ("World/Signs/USGS Comment", GroupDisposition.NotListed, SceneObjectRules.NoPhysicalPresence),
            ("World/Roads Bryson/Spawned Car", GroupDisposition.NotListed, SceneObjectRules.RuntimeObject), ("World/Roads Bryson/br-depot", GroupDisposition.NotListed, SceneObjectRules.NativeMapData),
            ("World/Map Labels/Bryson", GroupDisposition.NotListed, SceneObjectRules.MapLabel), ("World/Builder Photo Setup/Backdrop", GroupDisposition.NotListed, SceneObjectRules.BuilderPhotoRig),
            ("World/Track/Segment Mesh", GroupDisposition.NotListed, SceneObjectRules.RuntimeObject), ("World/Telegraph Poles/Pole", GroupDisposition.NotListed, SceneObjectRules.RuntimeObject),
        }) Assert(At(verdicts, path) is SceneObjectVerdict v && v.Disposition == disposition && (rule == null || v.Reason == rule), path);
        Assert(At(verdicts, "World/Map Labels/Station Icons") == null && At(verdicts, "World/Map Labels/Station Icons/Icon")?.Disposition == GroupDisposition.ExistingFamily, "Station icon keeps family");
    }

    static void LeavesOutGroupsThatHoldAnExcludedKind() {
        foreach (var (name, component, reason) in new[] { ("Bryson Depot", "Model.StationAgent", SceneObjectRules.StationAgentReason), ("Station Icons", "UI.Map.MapIcon", SceneObjectRules.MapIconReason) }) {
            var world = new Node("World", Node.Scenery(new Node("Town", new Node(name, new Node("Part").With(component), new Node("Shell").Solid()))));
            var verdict = At(SceneObjectRules.Classify(world), "World/Large Scenery/Town/" + name);
            Assert(verdict?.Disposition == GroupDisposition.InspectionOnly && verdict.Reason == reason, name);
        }
        var signs = At(SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Bryson", new Node("Bryson Signs", new Node("Yard Limit").With("Track.TrackMarker").Solid().Family()))))), "World/Large Scenery/Bryson/Bryson Signs");
        Assert(signs?.Disposition == GroupDisposition.Group && signs.Reason == null, "Group with track markers stays Group");
        var verdicts = SceneObjectRules.Classify(new Node("World",
            Node.Scenery(
                new Node("Almond Bridge", new Node("Abutments", new Node("Abutment").Solid()), new Node("Steel", new Node("Girder").Solid())).With("Helpers.SimpleCuller", "Game.Mow.TrackConstructionScenery"),
                RailBridgeTests.PlateGirderBridge(),
                new Node("Bryson", new Node("Bridge 1", new Node("Deck").Solid()).With("Helpers.Culling.RendererCuller", "Game.Mow.TrackConstructionScenery")),
                new Node("Almond", new Node("Almond Road Bridge", new Node("Deck").Solid()).With("Map.Runtime.MaskComponents.RectangleMapMask", "Helpers.Culling.RendererCuller"))),
            new Node("Roads Sylva", new Node("Sylva Road Bridge 20m", new Node("Deck").Solid()).With("Map.Runtime.MaskComponents.RectangleMapMask", "Helpers.Culling.RendererCuller")),
            new Node("POIs", new Node("Alarka").With("Character.SpawnPoint"), new Node("Bryson").With("Character.SpawnPoint")),
            new Node("Map Labels", new Node("Station Icons", new Node("Bryson").With("UI.Map.MapIcon", "UnityEngine.Canvas", "UnityEngine.UI.Image", "UnityEngine.BoxCollider").Solid().Family()))).With(SceneObjectRules.WorldTransformer));
        foreach (var path in new[] { "World/Large Scenery/Almond Bridge", RailBridgeTests.Girder, "World/Large Scenery/Bryson/Bridge 1" })
            Assert(At(verdicts, path)?.Disposition == GroupDisposition.Group && At(verdicts, path).Subcategory == SceneObjectCategories.RailBridges, path);
        foreach (var path in new[] { "World/Large Scenery/Almond/Almond Road Bridge", "World/Roads Sylva/Sylva Road Bridge 20m" })
            Assert(At(verdicts, path)?.Disposition == GroupDisposition.Group && At(verdicts, path).Subcategory == SceneObjectCategories.RoadBridges, path);
        foreach (var path in new[] { "World/POIs/Alarka", "World/POIs/Bryson" })
            Assert(At(verdicts, path)?.Disposition == GroupDisposition.NotListed && At(verdicts, path).Reason == SceneObjectRules.NoPhysicalPresence, path);
        Assert(At(verdicts, "World/Map Labels/Station Icons") == null && At(verdicts, "World/Map Labels/Station Icons/Bryson")?.Disposition == GroupDisposition.ExistingFamily, "Station icons keep family");
    }

    static void APartModObjectDirectlyBelowLargeSceneryIsATopObject() {
        var made = ModObjects.Path("World/Large Scenery/Deck", "author/pack", "mod-object-deck");
        var verdicts = SceneObjectRules.Classify(new Node("World", Node.Scenery(
            new Node("Almond Bridge", new Node("Deck", new Node("Mesh").Solid())).Solid(),
            new Node(ModObjects.NameOf(made), new Node("Mesh").Solid()) { PatcherOwned = true })));
        Assert(At(verdicts, "World/Large Scenery/Almond Bridge")?.Disposition == GroupDisposition.Group && At(verdicts, made)?.Disposition == GroupDisposition.Group && At(verdicts, made + "/Mesh") == null, "Mod object is top group");
        var places = ScenePlaces.From(new[] { new PlaceSource(PlaceSourceKind.MapDataArea, "Almond", new double[] { 0, 0 }), new PlaceSource(PlaceSourceKind.MapDataArea, "Bryson", new double[] { 4000, 5000 }) });
        Assert(places.Of(made, new double[] { 4010, 5010 })?.Name == "Bryson", "Mod object listed at its position");
    }

    static void ListsSimpleTopObjects() {
        var verdicts = SceneObjectRules.Classify(new Node("World",
            Node.Scenery(new Node("Bryson", new Node("Bryson House Track", new Node("Platform").Solid()))),
            new Node("Roads Barkers", new Node("1932 Chevy Truck LP").Solid())));
        Assert(At(verdicts, "World/Large Scenery/Bryson/Bryson House Track")?.Disposition == GroupDisposition.Group
            && At(verdicts, "World/Roads Barkers/1932 Chevy Truck LP")?.Disposition == GroupDisposition.Group
            && At(verdicts, "World/Large Scenery/Bryson") == null && At(verdicts, "World/Large Scenery/Bryson/Bryson House Track/Platform") == null && At(verdicts, "World/Large Scenery") == null, "Only top scene objects listed");
    }

    static void AnimatedDrivenAndPileExclusionRulesHold() {
        const string animator = "RollingStock.Controls.KeyValueBoolAnimator", toggle = "RollingStock.Controls.KeyValuePickableToggle",
            lantern = "Effects.LanternController", sync = "Scenery.BulkIndustryStorageSynchronizer";
        Assert(SceneObjectRules.Animates(new[] { "UnityEngine.Animator", animator }) && !SceneObjectRules.Animates(new[] { "UnityEngine.Animator" })
            && !SceneObjectRules.Animates(new[] { "UnityEngine.Light" }) && !SceneObjectRules.Animates(null), "KeyValueBoolAnimator marks object animated");
        Assert(!SceneObjectRules.Exclusions.Any(e => e.Component == "RollingStock.CarContentSwapper" || e.Component == toggle),
            "Car loader and pickable toggle are not inspection-only exclusions");
        Assert(SceneObjectRules.DrivenFields.Any(d => d.Component == lantern && d.Field == "filamentRenderer")
            && SceneObjectRules.DrivenFields.Any(d => d.Component == "RollingStock.GaugeNeedle" && d.Field == "needle"), "DrivenFields names lantern filament and gauge needle");

        var pileCollider = new Node("Pile Collider").With("UnityEngine.MeshCollider").Solid(); pileCollider.Serialized = false;
        var world = new Node("World", Node.Scenery(
            new Node("Robinson Gap Mine", new Node("Coal Loader",
                new Node("Model",
                    new Node("MineLoader", new Node("Chute").Solid()).With("UnityEngine.Animator", animator),
                    new Node("Spotlight Outdoor").With("UnityEngine.Light").Solid()).With(SceneObjectRules.SimpleCuller))
                .With("RollingStock.CarContentSwapper")),
            new Node("Whittier", new Node("Connelly", new Node("Log Pile L1a", pileCollider).With("Scenery.Pile")).With(sync)),
            new Node("Dillsboro Turntable", new Node("Roundhouse 3",
                new Node("Stall (1)", new Node("Roundhouse Modular A Floor").Solid(),
                    new Node("Roundhouse Modular A Stall", new Node("Door").Solid()).With("UnityEngine.Animator", animator, toggle)),
                new Node("TrainmanLantern", new Node("Flame").Solid().Driven(), new Node("Globe").Solid()).With(toggle, lantern))
                .With(SceneObjectRules.RendererCuller))));
        var verdicts = SceneObjectRules.Classify(world);
        var parts = SceneObjectRules.Parts(verdicts).ToDictionary(p => p.Path, p => p);
        const string loader = "World/Large Scenery/Robinson Gap Mine/Coal Loader", connelly = "World/Large Scenery/Whittier/Connelly",
            roundhouse = "World/Large Scenery/Dillsboro Turntable/Roundhouse 3";
        foreach (var (path, category) in new[] {
            (loader, SceneObjectCategories.IndustryBuilding), (connelly, SceneObjectCategories.StorageDisplay), (roundhouse, SceneObjectCategories.RailroadServiceBuilding)
        }) Assert(At(verdicts, path)?.Disposition == GroupDisposition.Group && At(verdicts, path).Category == category, "Group category: " + path);
        foreach (var (path, disp, reason) in new[] {
            (loader + "/Model", PartDisposition.NotListed, SceneObjectRules.CullerOnlyChildren),
            (loader + "/Model/MineLoader", PartDisposition.NotListed, SceneObjectRules.AnimatedParts),
            (loader + "/Model/MineLoader/Chute", PartDisposition.NotListed, SceneObjectRules.AnimatedParts),
            (loader + "/Model/Spotlight Outdoor", PartDisposition.Part, (string)null),
            (connelly + "/Log Pile L1a", PartDisposition.Part, (string)null),
            (roundhouse + "/Stall (1)", PartDisposition.Part, (string)null),
            (roundhouse + "/Stall (1)/Roundhouse Modular A Floor", PartDisposition.Part, (string)null),
            (roundhouse + "/Stall (1)/Roundhouse Modular A Stall", PartDisposition.NotListed, SceneObjectRules.AnimatedParts),
            (roundhouse + "/Stall (1)/Roundhouse Modular A Stall/Door", PartDisposition.NotListed, SceneObjectRules.AnimatedParts),
            (roundhouse + "/TrainmanLantern", PartDisposition.Part, (string)null),
            (roundhouse + "/TrainmanLantern/Flame", PartDisposition.NotListed, SceneObjectRules.AnimatedParts),
            (roundhouse + "/TrainmanLantern/Globe", PartDisposition.Part, (string)null),
        }) Assert(parts[path].Disposition == disp && (reason == null || parts[path].Reason == reason), "Part verdict: " + path);
        Assert(!parts.Values.Any(p => p.Disposition == PartDisposition.Part && p.Path.EndsWith("Pile Collider", StringComparison.Ordinal)), "Runtime Pile Collider is excluded");

        var gw = new FakeGroupWorld { GroupVerdicts = verdicts.ToDictionary(v => v.Path, v => v), Verdicts = parts };
        var group = new FakeGroup { Parts = new List<FakePart>(), Cullers = new List<FakeCuller>(), RootCulling = null };
        var mine = group.Add(new FakePart { Id = "MineLoader#1", Offset = new[] { 1.5, 4, -2 }, Animated = true, Empty = true, Active = false });
        var light = group.Add(new FakePart { Id = "Spotlight Outdoor#2", Offset = new[] { 2.0, 8, 0 } });
        gw.Objects[loader] = new List<object> { group }; gw.PartsAt[loader + "/Model/MineLoader"] = new List<object> { mine }; gw.PartsAt[loader + "/Model/Spotlight Outdoor"] = new List<object> { light };
        gw.SetActive(group, true);
        var holds = new PartHolds(); var cap = new SceneCapabilities(() => gw.Maps, null);
        cap.Add(new SceneObjects(gw, holds: holds)); cap.Add(new ChildObjects(gw, holds));
        var engine = new PatchEngine(cap);
        var refused = engine.Apply(Doc(SceneMod("mine", Scene, loader + "/Model/MineLoader", "UnityEngine.Transform", ChildObjects.Structure, new[] { 1337.0, 10, 20 }))).Outcomes["mine"];
        Assert(!refused.Applied && refused.Failure == FailureKind.Refused && gw.FindParts(Scene, loader + "/Model/MineLoader").Count == 0, "Animated MineLoader refuses direct part edits");
        var session = new PatchEditingSession(engine, new NativeMapEditor(), new Store());
        var loaderId = new TargetIdentity(Scene, loader, SceneObjects.ComponentType, SceneObjects.Structure);
        Assert(session.Edit(loaderId, new Placement(new[] { 1337.0, 10, 20 }, Turn.Yaw(90)), null).Applied && !mine.Active && Near(mine.Offset, new[] { 1.5, 4, -2 }), "Group move leaves dormant MineLoader inactive");
        Assert(session.Edit(loaderId, null, false).Applied && session.Edit(loaderId, null, true).Applied && !mine.Active && Near(mine.Offset, new[] { 1.5, 4, -2 }), "Group disable/enable never switches dormant MineLoader on");
    }
}
