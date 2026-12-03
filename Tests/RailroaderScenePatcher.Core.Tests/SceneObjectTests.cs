// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

// A controlled scene hierarchy: names, the components on each object, and whether it renders, collides or lights.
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
// Quaternions in x, y, z, w order for the controlled worlds.
static class Turn {
    public static double[] Multiply(double[] a, double[] b) => new[] {
        a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1], a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0],
        a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3], a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2] };
    public static double[] Inverse(double[] q) => new[] { -q[0], -q[1], -q[2], q[3] };
    public static double[] Rotate(double[] q, double[] v) { var r = Multiply(Multiply(q, new[] { v[0], v[1], v[2], 0 }), Inverse(q)); return new[] { r[0], r[1], r[2] }; }
    public static double[] Yaw(double degrees) { var half = degrees * Math.PI / 360; return new[] { 0, Math.Sin(half), 0, Math.Cos(half) }; }
}
// One part below a top scene object: its placement relative to the root, its own activity, whether a culler switches it,
// and the part it stands below. Switched: a game-object culler switches it by camera distance.
class FakePart {
    public string Id; public double[] Offset; public double[] Rotation = { 0, 0, 0, 1 }; public bool Active = true; public bool Culled, Switched;
    // The game turns or moves this part while it runs, as a gauge needle turns a clock hand.
    public bool Animated;
    // A rail bridge's construction controller switches this part on and off by the state of its track segments, or the
    // game switch Switch names does.
    public bool Constructed;
    public GameSwitch Switch = GameSwitch.Construction;
    // For a switched part: whether its culler shows it now. Off while its culler hides it, it counts as on.
    public bool Shown = true;
    public FakePart Parent; public FakeGroup Group;
    // The edge of the cube its renderer, collider and light bounds fill around its position.
    public double Size = 1;
    // What gives the part its presence, as the native world counts it: a renderer or a collider fills the cube; a light
    // counts as one point at the part, and only where no renderer stands at or below the object asked about.
    public bool Renders = true, Collides, Lights;
    // The bounds of its renderer or collider cannot be read, as of a renderer without a mesh on an inactive object: it
    // counts as one point at the part.
    public bool Unreadable;
    // An empty part has no renderer, collider or light of its own, as the outer object of a crossing mast.
    public bool Empty { get => !Renders && !Collides && !Lights; set { if (value) Renders = Collides = Lights = false; } }
    // The renderer on the part, for the renderer cullers that list it.
    public readonly FakeRenderer Renderer;
    public FakePart() { Renderer = new FakeRenderer { On = this }; }
}
class FakeRenderer { public FakePart On; public bool Enabled = true; }
// A collider in the group: its type and shape, whether it is enabled, and whether its physics bounds follow its transform.
class FakeGroupCollider { public string Id, Shape = "box"; public bool Enabled = true, Follows = true; }
// A culler in the group: where its culling sphere is registered, relative to the root, or null while it holds none.
// On names the part a culler stands on; without it the culler stands on the root. A culler is a simple culler on the
// root and a renderer culler on a part unless Simple says otherwise.
// Switcher: a game-object culler, which culls the parts it Lists rather than the parts below it.
class FakeCuller {
    public string Id; public double[] Offset = { 0, 0, 0 }; public double[] Registered; public bool OnRoot, Switcher; public FakePart On; public double Radius = 10, Authored = 10; public List<FakePart> Lists = new List<FakePart>();
    public bool? Simple;
    public CullerKind Kind => Switcher ? CullerKind.GameObject : (Simple ?? OnRoot) ? CullerKind.Simple : CullerKind.Renderer;
    // Whether the game's culler has started: a simple culler has its culling group, a renderer culler its renderer list.
    public bool Started = true;
    // A simple culler: whether its sphere is visible, and the handler its culling group calls when that changes. Null
    // stands for the game's own handler, which switches the culler's object.
    public bool Visible = true;
    public Action Handler;
    // A renderer or game-object culler: whether its state shows what it culls, and the renderers a renderer culler switches.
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
    // Whether the simple culler on the root switches the root; null without one.
    public bool? RootCulling = true;
    public List<FakeGroupCollider> Colliders = new List<FakeGroupCollider>();
    // A construction controller switches the root itself, or the game switch Switch names does.
    public bool Constructed;
    public GameSwitch Switch = GameSwitch.Construction;
    public bool RailBridge;
    // The separate track-owned scenery near the group.
    public string Scenery;
    public FakeGroup() { foreach (var part in Parts) part.Group = this; }
    public FakePart Add(FakePart part) { part.Group = this; Parts.Add(part); return part; }
}
// One sphere own culling registered with a culling manager of the controlled world.
class FakeRegistration { public FakeCuller Culler; public CullerKind Kind; public FakePart Owner; public double[] Centre; public double Radius; public Action<bool> Changed; public bool Removed; }
// Controlled world: map coordinates are scene coordinates plus Origin on X. A culling refresh moves every culler of an
// active group to where it stands; a disabled group holds no culling registration. The world runs the real own-culling
// controller over controlled cullers, culling managers, renderers and lists.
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
    // A group the group rule finds holding track markers takes no activity, as GroupWorld refuses it.
    public string GroupActivityRefusal(object group) => GroupVerdict(PathOf(group))?.HoldsTrackMarkers == true ? SceneObjectRules.MarkerActivityRefusal : null;
    // Why an explicit disable cannot hold, as GroupWorld refuses it while the game's switch members are unavailable.
    public string DisableRefused;
    public string DisableRefusal(object target) => DisableRefused;
    // The patcher's state for the world ends while the scene stays.
    public void Dispose() => Culling.ReleaseAll();
    // The construction controllers on top scene objects by root, with the segment ids each names; the loaded track segments by
    // id with how many carry it. SegmentWrites counts the controller writes; StickySegments lets only the first write
    // take effect, as a controller that no longer accepts a write.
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
    // DetachCollider: the next group placement leaves the first collider's physics bounds behind, until the placement
    // after it, unless KeepColliderDetached. ChangeColliderShape: the next part placement changes the first collider's
    // shape, until the part placement after it. ConstructionFlips: the next group placement lets the construction
    // controller switch off every part it switches.
    public bool DetachCollider, KeepColliderDetached, ChangeColliderShape, ConstructionFlips, DisturbScenery;
    bool detached; string shapeBefore;
    // The activity of the objects a construction controller switches, shared with that controller.
    public readonly GameSwitchActivity Constructions;
    // The controller's writes that the patcher diverted, by object: the stand-in's activity and what reports its
    // changes. Like a Unity object, the stand-in reports only a change of its activity.
    sealed class StandIn { internal bool Active; internal Action<bool> Changed; }
    readonly Dictionary<object, StandIn> diverted = new Dictionary<object, StandIn>();
    // The next culling refresh hides every own sphere before construction activity settles, as a culling manager that
    // reports the sphere out of view at once does, such as at a world load far from the bridge.
    public bool HideSpheresOnApply;
    // The construction controller sets the object's activity, as a construction-state change makes it do: into the
    // stand-in while the patcher diverts its writes, otherwise into the object itself.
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
    // The plan of the last culling refresh.
    public CullingPlan Plan;
    public readonly PartCullingController Culling;
    public readonly Host Native;
    public FakeGroupWorld() { Native = new Host(this); Culling = new PartCullingController(Native); Constructions = new GameSwitchActivity(new ConstructionHost(this), Culling); }
    double[] behind, sibling;
    // The group rule's verdicts by path, when set: a group path resolves and is refused as GroupWorld resolves and
    // refuses it (SceneObjectRules.ResolvesGroup, GroupRefusal), and so does a part path that names a top scene object.
    public Dictionary<string, SceneObjectVerdict> GroupVerdicts;
    SceneObjectVerdict GroupVerdict(string path) => GroupVerdicts != null && path != null && GroupVerdicts.TryGetValue(path, out var verdict) ? verdict : null;
    string PathOf(object handle) => Objects.FirstOrDefault(pair => pair.Value.Contains(handle)).Key;
    // The listed crossbucks at a hierarchy path, each with the marker ID of its crossing's pad, as GroupWorld.CrossbucksAt
    // reads them.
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
    // A part's position in the scene: the root's position and rotation applied to its place relative to the root.
    static double[] ScenePosition(FakePart part) => Add(part.Group.Position, Turn.Rotate(part.Group.Rotation, part.Offset));
    // A part is on as the scene authored it while it and every part above it is on, or off only because its culler
    // hides it.
    static bool Enabled(FakePart part) { for (var p = part; p != null; p = p.Parent) if (!(p.Active || (p.Switched && !p.Shown))) return false; return true; }
    static bool IsBelow(FakePart part, FakePart above) { for (var p = part.Parent; p != null; p = p.Parent) if (p == above) return true; return false; }
    double[] CullerAt(FakeGroup group, FakeCuller culler) => culler.On != null ? ScenePosition(culler.On) : Add(group.Position, culler.Offset);
    static FakeCuller SimpleOn(FakeGroup group, FakePart part) => group.Cullers.FirstOrDefault(c => c.Kind == CullerKind.Simple && c.On == part);
    // The parts a game-object culler switches: those in its list and those own culling took out of it.
    IReadOnlyList<object> Listed(FakeCuller culler) => ListedObjects.Union(culler.Lists, Culling.HandedOver(culler));
    bool ListedPart(FakePart part) => part.Group.Cullers.Any(c => c.Switcher && Listed(c).Contains(part));
    // A part's own activity as the scene or the modder set it: what own culling holds for a part it switches, and on
    // for a part that is off only because a culler of the game hides it.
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
    // Selective Disable suppresses member renderers. Camera culling and native switches still act on the hierarchy.
    public bool Renders(FakePart part) {
        if (!part.Renders || !part.Renderer.Enabled || !part.Group.Active || (selectivelyDisabled.Contains(part.Group) && !IsSeparatePart(part))) return false;
        for (var node = part; node != null; node = node.Parent) if (!node.Active) return false;
        return true;
    }
    // The game's renderer and game-object cullers hold a sphere only while their object is on in the scene.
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
        // Enabled again, the root takes the visibility its culling group holds.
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
        // A part left behind once follows the root again at the next placement, unless the injection keeps it behind.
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
    // The corners of the cube around the part and around every part below it, leaving out the named parts and what
    // stands below them, by the native contract of IGroupWorld.Presence: empty for an object without presence.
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
    // The part rule's verdicts by path, when set: a path resolves and is refused as GroupWorld resolves and refuses it
    // (SceneObjectRules.Resolves, SceneObjectRules.PartRefusal).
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
    // Why a placement of the top scene object or part cannot be set, by handle, as GroupWorld refuses the move of a lake surface
    // whose water mesh is part of a static batch.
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
    // Everything below the part keeps its place relative to it.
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
        // A sibling moved once returns at the next part placement, unless the injection keeps it moved.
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
    // The camera shows or hides a simple culler's sphere: its culling group calls the installed handler, or the game's
    // own, which switches the culler's object.
    public void See(FakeGroup group, FakeCuller culler, bool visible) {
        culler.Visible = visible;
        if (culler.Handler != null) culler.Handler(); else Native.Game(group, culler);
    }
    // The game's culler starts: it creates its culling group with its own handler.
    public void Start(FakeCuller culler) { culler.Started = true; culler.Handler = null; }
    // The camera shows or hides an own sphere; the culling manager tells its handler.
    public void Show(FakeRegistration registration, bool shows) => registration.Changed(shows);

    // The culling side of the controlled world, as own culling reaches it.
    public sealed class Host : ICullingHost {
        readonly FakeGroupWorld world;
        internal Host(FakeGroupWorld world) { this.world = world; }
        // Every sphere own culling registered and did not release.
        public readonly List<FakeRegistration> Registered = new List<FakeRegistration>();
        // Unloading: the map unloads. ManagersGone: the culling managers were destroyed. NoManager: none exists yet.
        public bool Unloading, ManagersGone, NoManager, FailWrites;
        // Calls that reach a culling manager, and writes of an object's activity or a renderer's state.
        public int ManagerCalls, Writes;
        sealed class HookToken { internal Action Before, Installed; }
        public bool Available => !Unloading;
        FakeGroup GroupOf(FakeCuller culler) => world.Objects.Values.SelectMany(list => list).OfType<FakeGroup>().FirstOrDefault(g => g.Cullers.Contains(culler));
        // Throws for the objects it names, as a game function that fails during an update.
        public Func<object, Exception> FailAlive;
        public bool Alive(object target) => FailAlive?.Invoke(target) is Exception failure ? throw failure :
            target is FakeCuller culler ? GroupOf(culler) != null && (culler.On == null || world.Alive(culler.On)) : target is FakeRenderer renderer ? world.Alive(renderer.On) : world.Alive(target);
        public bool Started(object culler) => ((FakeCuller)culler).Started;
        public bool Visible(object simpleCuller) => ((FakeCuller)simpleCuller).Visible;
        // The game's own handler of a simple culler: it switches the culler's object.
        internal void Game(FakeGroup group, FakeCuller culler) { if (culler.On != null) culler.On.Active = culler.Visible; else group.Active = culler.Visible; }
        public object Hook(object simpleCuller, bool replace, Func<bool> changed) {
            var culler = (FakeCuller)simpleCuller; var before = culler.Handler; var group = GroupOf(culler);
            var token = new HookToken { Before = before };
            void Before() { if (before != null) before(); else Game(group, culler); }
            // The game's handler runs first when own culling only listens, and in its place when own culling no longer owns the hook.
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
    static string Group(string id, double x = 1110, string path = HousePath, string extra = "", string rotation = "[0,0.130526,0,0.991445]") =>
        "\"" + id + "\":{\"target\":{\"scene\":\"" + Scene + "\",\"path\":\"" + path + "\",\"component\":\"UnityEngine.Transform\",\"structure\":\"scene-object-v1\"}," +
        "\"placement\":{\"mode\":\"fixed\",\"position\":[" + x.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",10,20],\"rotation\":" + rotation + "}" + extra + ",\"dependsOn\":[]}";
    static string Doc(string items, string map = "map") => "{\"formatVersion\":1,\"sourceMap\":{\"mapId\":\"" + map + "\"},\"modifications\":{" + items + "}}";
    static (FakeGroupWorld world, FakeGroup group, SceneObjects scene) Setup() {
        var world = new FakeGroupWorld(); var group = new FakeGroup();
        world.Objects[HousePath] = new List<object> { group };
        var scene = new SceneObjects(world);
        world.SetActive(group, true); world.Mutations = 0;
        return (world, group, scene);
    }
    static double[] Offsets(FakeGroup group) => group.Parts.SelectMany(p => p.Offset).ToArray();
    static bool[] Activity(FakeGroup group) => group.Parts.Select(p => p.Active).ToArray();
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    static SceneObjectVerdict At(IReadOnlyList<SceneObjectVerdict> verdicts, string path) => verdicts.SingleOrDefault(v => v.Path == path);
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
        Console.WriteLine("PASS: scene object with child objects rule, coverage rules, group placement and activity, refusal, restoration and scene patch editing");
    }
    static void GroupMembershipUsesMapPlacements() {
        const string span = "Track.TrackSpan";
        var cases = new[] {
            (Name: "largest set rather than the first set", X: new[] { -340.0, 0, 275, 290 }, Staying: -1, OtherRoot: -1, Members: new[] { 1, 2, 3 }),
            (Name: "first equal set in hierarchy order", X: new[] { 600.0, 300, 0 }, Staying: -1, OtherRoot: -1, Members: new[] { 0, 1 }),
            (Name: "exact group range", X: new[] { 0.0, 373, 800, 900 }, Staying: -1, OtherRoot: -1, Members: new[] { 0, 1 }),
            (Name: "a nearby object under another root", X: new[] { 0.0, 30, 600, 50 }, Staying: -1, OtherRoot: 3, Members: new[] { 0, 1 }),
            (Name: "a detection span stays at its track", X: new[] { 0.0, 300, 600, 660 }, Staying: 3, OtherRoot: -1, Members: new[] { 0, 1 }),
            (Name: "no pair is within the range", X: new[] { 0.0, 374, 750 }, Staying: -1, OtherRoot: -1, Members: new[] { 0 }),
        };
        foreach (var row in cases) {
            var parts = row.X.Select((_, i) => new Node("Part " + (row.X.Length - i)).Solid()).ToArray();
            if (row.Staying >= 0) parts[row.Staying].With(span).Family();
            var root = new Node("Root", parts.Where((_, i) => i != row.OtherRoot).ToArray()).Solid();
            var other = row.OtherRoot == -1 ? new Node("Other").Solid() : new Node("Other", parts[row.OtherRoot]).Solid();
            var world = new Node("World", new Node("Structures", root, other));
            var positions = parts.Select((p, i) => (p, at: new[] { row.X[i], 0, 0 })).ToDictionary(p => (IHierarchyNode)p.p, p => p.at);
            var listed = SceneObjectRules.Parts(SceneObjectRules.Classify(world), p => positions.TryGetValue(p, out var at) ? at : null);
            var members = listed.Where(v => v.GroupPath == "World/Structures/Root" && v.Disposition == PartDisposition.Part)
                .Select(v => Array.IndexOf(parts, v.Node)).ToArray();
            Assert(members.SequenceEqual(row.Members), row.Name + " selected " + String.Join(", ", members));
            Assert(parts.Where((_, i) => i != row.Staying).All(p => listed.Any(v => ReferenceEquals(v.Node, p) && v.Disposition == PartDisposition.Part)),
                row.Name + " must keep every separate child object listed");
        }
        Node Mesh(string name) => new Node(name).Solid().With("UnityEngine.MeshRenderer", "UnityEngine.MeshFilter", "UnityEngine.Transform");
        Node End(string name) => new Node(name, Enumerable.Range(0, 6).Select(i => Mesh("Model " + i)).ToArray()).With("UnityEngine.Transform");
        var deck = new Node("Unlabelled Deck", new[] { End("First End") }.Concat(Enumerable.Range(0, 5).Select(i => Mesh("Panel " + i))).Concat(new[] { End("Last End") }).ToArray())
            .Solid().With("UnityEngine.BoxCollider", "UnityEngine.Transform");
        var deckVerdicts = SceneObjectRules.Classify(new Node("World", Node.Scenery(deck)));
        var bridge = deckVerdicts.Single(v => ReferenceEquals(v.Node, deck));
        Assert(bridge.Bridge == BridgeKind.Rail && bridge.Disposition == GroupDisposition.Group, "The collider-bearing deck is one rail bridge");
        var bridgeParts = SceneObjectRules.Parts(deckVerdicts, n => new[] { 0.0, 0, deck.Kids.IndexOf((Node)n) * 2.0 });
        Assert(bridgeParts.Where(p => p.Disposition == PartDisposition.Part).Select(p => p.Node).SequenceEqual(deck.Kids), "Only the seven panels and ends are bridge parts");
        Assert(bridgeParts.Where(p => p.Disposition == PartDisposition.Part).All(p => SceneObjectRules.GroupRefusal(null, p) == SceneObjectRules.BridgePartIsGrouped),
            "Former standalone targets map to a part with a preflight refusal");
        var oldTarget = bridgeParts.First(p => p.FormerBridgeGroup);
        var (worldWithBridge, oldPart, scene) = Setup();
        worldWithBridge.Objects[oldTarget.Path] = new List<object> { oldPart };
        worldWithBridge.Refused = SceneObjectRules.GroupRefusal(null, oldTarget);
        var oldPatch = new PatchEngine(scene).Apply(Doc(Group("old-part", path: oldTarget.Path))).Outcomes["old-part"];
        Assert(!oldPatch.Applied && oldPatch.Error == SceneObjectRules.BridgePartIsGrouped && worldWithBridge.Mutations == 0,
            "The saved standalone edit fails before it changes the bridge: " + oldPatch.Error);
    }
    static void NativeObjectsStayOutRegardlessOfNames() {
        var rules = new (string Type, string Reason)[] {
            ("Game.MapObjectActivation", SceneObjectRules.NativeMapData),
            ("Track.TurntableController", SceneObjectRules.NativeMapData),
            ("Track.TrackObjectManager", SceneObjectRules.NativeMapData),
            ("Track.TrackRebuilder", SceneObjectRules.NativeMapData),
            ("Track.TrackLodController", SceneObjectRules.NativeMapData),
            ("Track.SwitchStand", SceneObjectRules.NativeMapData),
            ("Track.SwitchPointRails", SceneObjectRules.NativeMapData),
            ("Track.Signals.SignalStorage", SceneObjectRules.SystemObject),
            ("Track.Signals.CTCSwitchMonitor", SceneObjectRules.SystemObject),
            ("Track.Signals.CTCPanelController", SceneObjectRules.SystemObject),
            ("Track.Signals.CTCSignalModelController", SceneObjectRules.SystemObject),
            ("Cameras.StationaryCameraController", SceneObjectRules.SystemObject),
            ("Game.Progression.MapFeature", SceneObjectRules.SystemObject),
            ("Game.Progression.SetupDescriptor", SceneObjectRules.SystemObject),
            ("Model.Ops.OpsController", SceneObjectRules.SystemObject),
            ("Map.Runtime.MapManager", SceneObjectRules.SystemObject),
            ("RollingStock.BuilderPhotoController", SceneObjectRules.BuilderPhotoRig),
            ("UI.Map.MapLabel", SceneObjectRules.MapLabel),
        };
        foreach (var name in new[] { "CTC", "Renamed", "Depot" }) {
            foreach (var rule in rules) {
                var part = new Node("Part").Solid();
                var holder = new Node(name, part).With(rule.Type);
                var world = new Node("Renamed world", holder);
                var verdicts = SceneObjectRules.Classify(world);
                Assert(SceneObjectRules.ScopeExclusion(holder) == rule.Reason && SceneObjectRules.ScopeExclusion(part) == rule.Reason,
                    rule.Type + " keeps the object and its parts out under " + name);
                Assert(verdicts.Count == 1 && verdicts[0].Disposition == GroupDisposition.NotListed, "A kept-out part is not a group");
            }
        }
        var marker = new Node("Renamed placement").With(SceneObjectRules.Marker);
        var setup = new Node("Renamed setup", marker).With(SceneObjectRules.SetupDescriptor);
        _ = setup.Children;
        Assert(SceneObjectRules.ScopeExclusion(marker, starterPlacement: true) == null, "A placement reference admits the marker under a setup");
        Assert(SceneObjectRules.ScopeExclusion(marker) == SceneObjectRules.SystemObject, "A setup descendant without the reference stays out");
        var ordinary = new Node("CTC", new Node("MapManager").Solid());
        Assert(SceneObjectRules.Classify(new Node("Renamed world", ordinary)).Single().Disposition == GroupDisposition.Group, "Former root names do not exclude scenery");
        foreach (var directional in new[] { true, false }) {
            var light = new Node("Renamed light").With("UnityEngine.Light");
            light.DirectionalLight = directional;
            Assert(SceneObjectRules.ScopeExclusion(light) == (directional ? SceneObjectRules.SystemObject : null), "Only a directional light is a system light");
        }
        var model = new Node("Mesh").Solid();
        var milepost = new Node("Renamed milepost", model).With(SceneObjectRules.Milepost);
        _ = milepost.Children;
        Assert(SceneObjectRules.ScopeExclusion(milepost) == null && SceneObjectRules.ScopeExclusion(model) != null, "A milepost stays in scope as one object");
        var prop = new Node("Renamed prop").With(SceneObjectRules.MapObject).Solid();
        var shed = new Node("Shed", prop, new Node("Roof").Solid());
        var places = Node.Scenery(new Node("Renamed town", shed));
        places.Name = "Renamed scenery";
        var group = SceneObjectRules.Classify(new Node("Renamed world", places)).Single();
        Assert(group.Node == shed && group.Disposition == GroupDisposition.InspectionOnly
            && group.Reason == SceneObjectRules.GroupContainsNativeData, "A renamed group cannot move the native object it holds");
    }
    static void SpanScopeFollowsProvenance() {
        foreach (var row in new[] { (false, false, false, false), (true, false, false, true), (false, true, false, true), (false, false, true, true) })
            Assert(SceneObjectRules.SpanListed(row.Item1, row.Item2, row.Item3) == row.Item4, "A native runtime span stays out; crossings keep their spans");
    }
    static void BridgeScopeFollowsConstructionTargets() {
        foreach (var row in new (string Name, string Shape, bool Listed)[] {
            ("Bridge", "separate", true),
            ("Renamed", "separate", true),
            ("Bridge", "no-collider", false),
            ("Bridge", "no-culler", false),
            ("Bridge", "no-targets", false),
            ("Bridge", "unrelated-target", false),
            ("Bridge", "on-bridge", false),
        }) {
            var deck = new Node("Renamed deck") { Collider = row.Shape != "no-collider" };
            var root = new Node(row.Name, deck);
            if (row.Shape != "no-culler") root.With(SceneObjectRules.RendererCuller);
            var control = row.Shape == "on-bridge" ? root : new Node("Renamed controller");
            control.With(SceneObjectRules.ConstructionController);
            control.ConstructionTargets = row.Shape == "no-targets" ? Array.Empty<Node>() :
                row.Shape == "unrelated-target" ? new[] { deck, new Node("Unrelated") } : new[] { deck };
            _ = root.Children;
            Assert(ReferenceEquals(SceneObjectRules.ControlledBridge(control), row.Listed ? root : null), "Bridge scope for " + row.Shape);
        }
    }
    // A storage pile (Scenery.Pile) builds a "Pile Collider" child the scene does not save while its culling sphere is
    // near the camera and destroys it when the camera moves away, as at Sylva Paperboard and Connelly. The pile itself
    // gives the group physical presence, so the group's verdict is the same with and without that child and its
    // listing never follows the camera.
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
        Assert(Verdict(false).Disposition == GroupDisposition.Group, "Far away, the piles give the group physical presence: " + Verdict(false).Disposition + " " + Verdict(false).Reason);
        Assert(Verdict(true).Disposition == Verdict(false).Disposition && Verdict(true).Reason == Verdict(false).Reason, "Near the camera, the collider the pile builds does not change the group's verdict: " + Verdict(true).Disposition + " " + Verdict(true).Reason);
        // A runtime child with a component of a kind a later ticket covers does not change the reason of a listed group.
        var runtime = new Node("Spawned Marker").With("Track.TrackMarker").Solid(); runtime.Serialized = false;
        var shed = At(SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Town", new Node("Shed", new Node("Wall").Solid(), runtime))))), "World/Large Scenery/Town/Shed");
        Assert(shed.Disposition == GroupDisposition.Group, "A runtime child does not make a listed group inspection only: " + shed.Disposition);
    }
    // The components of World/Environment Effects/Fireflies * in the base-game map: a VFX Graph effect, whose VFXRenderer is a
    // renderer that nothing can run into. A particle system's renderer is the same; a mesh, collider or light is not.
    static void EffectsGiveNoPresence() {
        var fireflies = new[] { "UnityEngine.Transform", "UnityEngine.VFX.VisualEffect", "UnityEngine.VFX.VFXRenderer", "Effects.ClockDrivenVisualEffect" };
        Assert(!fireflies.Any(type => SceneObjectRules.GivesPresence(type, renderer: type == "UnityEngine.VFX.VFXRenderer", collider: false, light: false)), "A VFX Graph effect gives no physical presence");
        Assert(!SceneObjectRules.GivesPresence("UnityEngine.ParticleSystemRenderer", true, false, false), "A particle system's renderer gives no physical presence");
        Assert(SceneObjectRules.GivesPresence("UnityEngine.MeshRenderer", true, false, false) && SceneObjectRules.GivesPresence("UnityEngine.SkinnedMeshRenderer", true, false, false)
            && SceneObjectRules.GivesPresence("UnityEngine.BoxCollider", false, true, false) && SceneObjectRules.GivesPresence("UnityEngine.Light", false, false, true), "Meshes, colliders and lights give physical presence");
    }
    // A group modification needs the group capability whether or not this build offers it.
    static void VersionHoldsWithoutTheCapability() {
        var store = new Store { Patch = Doc(Group("move-house")) }; var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(new Scene { Maps = new[] { "map" } }), mapEditor, store); mapEditor.Session = session;
        Assert(session.MinimumPatcherVersion == SceneObjects.RequiredVersion, "A group scene patch file requires the group capability version: " + session.MinimumPatcherVersion);
    }
    static void AnotherMapContextFailsBeforeMutation() {
        var (world, group, scene) = Setup();
        var result = new PatchEngine(scene).Apply(Doc(Group("move-house"), "other-map"));
        Assert(result.Error != null && result.Outcomes.Count == 0 && world.Mutations == 0 && group.Position[0] == 100, "A scene patch file for another map context is rejected before mutation");
    }
    static void RepeatedApplicationAccumulatesNoOffset() {
        var (world, group, scene) = Setup();
        var offsets = Offsets(group); var engine = new PatchEngine(scene);
        engine.Apply(Doc(Group("move-house")));
        Assert(engine.Apply(Doc(Group("move-house"))).Outcomes["move-house"].Applied && group.Position.SequenceEqual(new[] { 110.0, 10, 20 }) && Offsets(group).SequenceEqual(offsets), "Repeated application keeps the absolute placement");
        world.Origin = 1010;
        Assert(new PatchEngine(scene).Apply(Doc(Group("move-house"))).Outcomes["move-house"].Applied && group.Position[0] == 100, "A load at another origin reaches the same map placement");
    }
    static void PreflightRefusalLeavesSceneAndScenePatchFileUnchanged() {
        var (world, group, scene) = Setup();
        world.Refused = "The group's scene is not loaded";
        var outcome = new PatchEngine(scene).Apply(Doc(Group("move-house"))).Outcomes["move-house"];
        Assert(!outcome.Applied && outcome.Error.Contains("not loaded") && world.Mutations == 0 && group.Position[0] == 100 && group.Active, "A refused group is not touched: " + outcome.Error);
        var store = new Store(); var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), mapEditor, store); mapEditor.Session = session;
        var before = session.ScenePatchFileText;
        Assert(!session.Edit(Identity, new Placement(new[] { 1110.0, 10, 20 }, new[] { 0.0, 0, 0, 1 }), null).Applied && session.ScenePatchFileText == before && world.Mutations == 0 && !mapEditor.CanUndo,
            "A scene patch editing refusal leaves the scene, the scene patch file and the history unchanged");
    }
    static void FailureAfterMutationRestoresTheGroup() {
        var cases = new (Action<FakeGroupWorld> inject, string extra)[] { (w => w.ThrowAfterPlacement = true, ",\"active\":false"), (w => w.SkipCullingRefresh = true, ""), (w => w.LeavePartBehind = true, ",\"active\":false") };
        foreach (var (inject, extra) in cases) {
            var (world, group, scene) = Setup();
            var offsets = Offsets(group); inject(world);
            var engine = new PatchEngine(scene);
            var outcome = engine.Apply(Doc(Group("move-house", extra: extra))).Outcomes["move-house"];
            Assert(!outcome.Applied && outcome.Error.StartsWith("The change failed. The object is back as it was. Reason:", StringComparison.Ordinal), "A failure after mutation is restored: " + outcome.Error);
            Assert(group.Position.SequenceEqual(new[] { 100.0, 10, 20 }) && group.Rotation[3] == 1 && group.Active && Offsets(group).SequenceEqual(offsets) && group.Cullers.All(c => c.Registered.SequenceEqual(new[] { 100.0, 10, 20 })),
                "The captured placement, activity, parts and culling are restored");
        }
    }
    static void IncompleteCleanupBlocksRetry() {
        var (world, group, scene) = Setup();
        world.LeavePartBehind = world.KeepPartBehind = true;
        var engine = new PatchEngine(scene);
        var outcome = engine.Apply(Doc(Group("move-house"))).Outcomes["move-house"];
        Assert(!outcome.Applied && outcome.Error.Contains("could not be verified"), "Incomplete cleanup is reported explicitly: " + outcome.Error);
        world.LeavePartBehind = world.KeepPartBehind = false;
        var mutations = world.Mutations;
        var retry = engine.Apply(Doc(Group("again", 1120))).Outcomes["again"];
        Assert(!retry.Applied && retry.Error.Contains("Cleanup") && world.Mutations == mutations, "A retry on the affected group is blocked until cleanup is verified or the world reloads");
    }
    static readonly TargetIdentity Identity = new TargetIdentity(Scene, HousePath, SceneObjects.ComponentType, SceneObjects.Structure);
    static void EditingHistoryRemovalAndSave() {
        var (world, group, scene) = Setup();
        var offsets = Offsets(group);
        var store = new Store(); var mapEditor = new NativeMapEditor();
        var session = new PatchEditingSession(new PatchEngine(scene), mapEditor, store); mapEditor.Session = session;
        var moved = new Placement(new[] { 1110.0, 10, 20 }, new[] { 0, 0.130526, 0, 0.991445 });
        Assert(session.Edit(Identity, moved, null).Applied && group.Position[0] == 110 && Offsets(group).SequenceEqual(offsets), "A scene patch editing group move moves the whole group");
        Assert(session.Edit(Identity, null, false).Applied && !group.Active, "A scene patch editing Enabled off deactivates the top scene object");
        var item = (Newtonsoft.Json.Linq.JObject)Newtonsoft.Json.Linq.JObject.Parse(session.ScenePatchFileText)["modifications"].First.First;
        Assert((string)item["target"]["structure"] == SceneObjects.Structure && (string)item["target"]["component"] == "UnityEngine.Transform" && item["placement"] != null && (bool)item["active"] == false,
            "The scene patch file records the group's placement and activity");
        // The native title indication and the Save button both read the native map editor's IsDirty, which the patcher answers from
        // the outstanding participants: every group edit, Undo and Redo must leave the two in agreement.
        var all = new[] { PatchEditingSession.NativeData, PatchEditingSession.PatchData, PatchEditingSession.Metadata };
        void Persistence(bool dirty, string[] outstanding, string step) {
            var now = session.Outstanding(mapEditor.NativeDirty);
            Assert(mapEditor.IsDirty == dirty && now.SequenceEqual(outstanding), step + ": title indication and Save availability read " + mapEditor.IsDirty + " for outstanding " + String.Join(", ", now));
        }
        Persistence(true, all, "After a group move and a disable");
        mapEditor.Undo(); Assert(group.Active && group.Position[0] == 110, "Undo re-enables the moved group");
        Persistence(true, all, "After Undo of the disable");
        mapEditor.Undo(); Assert(group.Position.SequenceEqual(new[] { 100.0, 10, 20 }) && Offsets(group).SequenceEqual(offsets), "Undo restores the prior placement");
        Persistence(false, new string[0], "After Undo back to the unedited group");
        mapEditor.Redo(); Assert(group.Position[0] == 110, "Redo reapplies the move");
        Persistence(true, all, "After Redo of the move");
        mapEditor.Redo(); Assert(!group.Active, "Redo reapplies the disable");
        Persistence(true, all, "After Redo of the disable");
        Assert(mapEditor.Save() == null && !mapEditor.IsDirty && store.Info.Contains("crankyant/scene-patcher >=0.5.0") && (int)Newtonsoft.Json.Linq.JObject.Parse(store.Patch)["formatVersion"] == 1,
            "Save keeps format version 1 and raises the minimum patcher dependency: " + store.Info);
        Persistence(false, new string[0], "After Save");
        mapEditor.Undo(); Assert(group.Active, "Undo after Save re-enables the group");
        Persistence(true, new[] { PatchEditingSession.NativeData, PatchEditingSession.PatchData }, "After Undo past the saved state");
        mapEditor.Redo(); Assert(!group.Active, "Redo returns to the saved state");
        Persistence(false, new string[0], "After Redo back to the saved state");
        var fresh = new FakeGroup(); var replay = new FakeGroupWorld(); replay.Objects[HousePath] = new List<object> { fresh };
        var reload = new PatchEngine(new SceneObjects(replay)).Apply(store.Patch);
        Assert(reload.Outcomes.Values.Single().Applied && fresh.Position[0] == 110 && !fresh.Active && fresh.Parts.Count == 3, "A reloaded world reproduces the group edits without duplicated state");
        Assert(session.Remove(Identity).Applied && group.Position[0] == 100 && group.Active && Offsets(group).SequenceEqual(offsets), "Remove modification returns the effective underlying state");
        mapEditor.Undo(); Assert(group.Position[0] == 110 && !group.Active, "Undo of the removal restores this mod's group edits");
        Assert(mapEditor.IsDirty == false, "Undo back to the saved scene patch file leaves nothing to save");
        var strict = new Store { Info = "{\"identifier\":\"author/pack\",\"version\":\"1.0.0\",\"dependencies\":{\"required\":[\"crankyant/scene-patcher >=0.9.0\"]}}" };
        var (_, other, otherScene) = Setup();
        var strictMapEditor = new NativeMapEditor(); var kept = new PatchEditingSession(new PatchEngine(otherScene), strictMapEditor, strict); strictMapEditor.Session = kept;
        Assert(kept.Edit(Identity, moved, null).Applied && strictMapEditor.Save() == null && strict.Info.Contains("crankyant/scene-patcher >=0.9.0") && !strict.Info.Contains(">=0.5.0"), "A stricter existing constraint is retained: " + strict.Info);
    }
    static void GroupMoveMovesTheWholeGroup() {
        var (world, group, scene) = Setup();
        var offsets = Offsets(group); var activity = Activity(group);
        var result = new PatchEngine(scene).Apply(Doc(Group("move-house")));
        Assert(result.Error == null && result.Outcomes["move-house"].Applied, "A group move applies: " + result.Error + result.Outcomes["move-house"].Error);
        Assert(group.Position.SequenceEqual(new[] { 110.0, 10, 20 }) && group.Rotation[1] == 0.130526, "The top scene object takes the map placement through the current origin");
        Assert(Offsets(group).SequenceEqual(offsets) && Activity(group).SequenceEqual(activity), "Every part keeps its place and activity relative to the root");
        Assert(group.Cullers.All(c => c.Registered.SequenceEqual(new[] { 110.0, 10, 20 })), "The culling sphere follows the group");
    }
    static void EnabledChangesOnlyTheRoot() {
        var (world, group, scene) = Setup();
        var activity = Activity(group);
        var outcome = new PatchEngine(scene).Apply(Doc(Group("disable-house", extra: ",\"active\":false"))).Outcomes["disable-house"];
        Assert(outcome.Applied && !group.Active && Activity(group).SequenceEqual(activity), "Disabling deactivates only the top scene object: " + outcome.Error);
        Assert(group.Cullers.All(c => c.Registered == null), "A disabled group holds no culling registration");
        outcome = new PatchEngine(scene).Apply(Doc(Group("enable-house", extra: ",\"active\":true"))).Outcomes["enable-house"];
        Assert(outcome.Applied && group.Active && Activity(group).SequenceEqual(activity) && group.Cullers.All(c => c.Registered != null), "Enabling activates the root and registers culling again: " + outcome.Error);
        // The simple culler on the root stops switching it while the group is disabled and resumes when it is enabled.
        new PatchEngine(scene).Apply(Doc(Group("off", extra: ",\"active\":false")));
        Assert(group.RootCulling == false, "A disabled group's root culler is paused");
        new PatchEngine(scene).Apply(Doc(Group("on", extra: ",\"active\":true")));
        Assert(group.RootCulling == true, "An enabled group's root culler resumes");
        // A root culler that keeps switching a disabled group fails the edit, which restores the captured state.
        world.KeepRootCulling = true;
        outcome = new PatchEngine(scene).Apply(Doc(Group("stuck", extra: ",\"active\":false"))).Outcomes["stuck"];
        Assert(!outcome.Applied && outcome.Error.Contains("root culler"), "A root culler that does not pause fails the disable: " + outcome.Error);
        Assert(group.Active && group.RootCulling == true, "The captured activity and root culler state are restored");
    }
    static void UnmatchedAndAmbiguousPathsFailBeforeMutation() {
        var (world, group, scene) = Setup();
        world.Objects["World/Large Scenery/Bryson/Twin"] = new List<object> { new FakeGroup(), new FakeGroup() };
        var result = new PatchEngine(scene).Apply(Doc(Group("missing", path: HousePath + "/Platform") + "," + Group("twin", path: "World/Large Scenery/Bryson/Twin") + "," + Group("move-house")));
        Assert(!result.Outcomes["missing"].Applied && !result.Outcomes["twin"].Applied && result.Outcomes["twin"].ResolvedTarget == null, "A path with no group or several groups fails that modification");
        Assert(result.Outcomes["move-house"].Applied && world.Mutations == 1 && group.Position[0] == 110, "The other modification still applies, and the failed ones mutate nothing");
        var other = Group("transform-elsewhere").Replace("scene-object-v1", "bridge-colliders-v1");
        Assert(!new PatchEngine(scene).Apply(Doc(other)).Outcomes["transform-elsewhere"].Applied, "Another structure does not resolve as a group");
    }
    static Node Pad() => new Node("Crossing Pad").With("Track.TrackMarker", "Track.TrackCurveMeshBuilder").Solid().Family();
    static Node Whistle(string side) => new Node("Whistle Sign " + side).With("Track.TrackMarker", "Track.TrackRelativePosition").Solid().Family();
    static Node Crossbuck(string name) => new Node(name, new Node("LOD0").Solid(), new Node("LOD1").Solid()).With("Helpers.Culling.RendererCuller");
    static Node Unprotected(string name) => new Node(name, Pad(), Whistle("E"), Whistle("W"), Crossbuck("Sign-Crossing0 (1)"), Crossbuck("Sign-Crossing0 (2)"));
    // A scene object whose children are crossings, or a crossing and a road bridge, is a holder; an unprotected crossing
    // is a holder too, and its children keep their families.
    static void CrossingContainersHoldTheirChildren() {
        var setup = new Node("Grade Crossing Setup", new Node("Mast").Solid()).With("Track.Crossings.GradeCrossingController").Family();
        var world = new Node("World",
            new Node("Roads Bryson",
                new Node("US19 Gov Island", setup, new Node("Concrete Road Bridge - 60m")
                    .With(SceneObjectRules.RendererCuller, "Map.Runtime.MaskComponents.RectangleMapMask").Solid()),
                new Node("Old River Rd", Unprotected("Crossing Unprotected"), Unprotected("Crossing Unprotected"), Unprotected("Crossing Unprotected")),
                Unprotected("Crossing Unprotected (1)")),
            Node.Scenery(new Node("Bryson", new Node("Station Yard", Pad(), new Node("Shed").Solid()))));
        var verdicts = SceneObjectRules.Classify(world);
        Assert(At(verdicts, "World/Roads Bryson/US19 Gov Island") == null, "A crossing and a road bridge make a scene object that only holds other groups, not a group");
        Assert(At(verdicts, "World/Roads Bryson/US19 Gov Island/Grade Crossing Setup")?.Disposition == GroupDisposition.ExistingFamily, "The crossing in the scene object that only holds other groups keeps its family");
        Assert(At(verdicts, "World/Roads Bryson/US19 Gov Island/Concrete Road Bridge - 60m") is SceneObjectVerdict island && island.Disposition == GroupDisposition.Group && island.Subcategory == SceneObjectCategories.RoadBridges, "The road bridge in the scene object that only holds other groups is a top scene object under Road bridges");
        var crossbucks = verdicts.Where(v => v.Path.StartsWith("World/Roads Bryson/Old River Rd/", StringComparison.Ordinal) && v.Path.EndsWith(")", StringComparison.Ordinal)).ToArray();
        Assert(At(verdicts, "World/Roads Bryson/Old River Rd") == null && crossbucks.Length == 6 && crossbucks.All(v => v.Disposition == GroupDisposition.Group && v.Crossbuck && v.Category == SceneObjectCategories.GradeCrossing),
            "Old River Rd is a scene object that only holds other groups of three unprotected crossings, whose six crossbucks are groups under Grade crossing");
        var single = verdicts.Where(v => v.Path.StartsWith("World/Roads Bryson/Crossing Unprotected (1)/", StringComparison.Ordinal)).ToArray();
        Assert(single.Count(v => v.Disposition == GroupDisposition.ExistingFamily) == 3 && single.Count(v => v.Crossbuck && v.Disposition == GroupDisposition.Group) == 2 && At(verdicts, "World/Roads Bryson/Crossing Unprotected (1)") == null,
            "The pad and whistle signs of an unprotected crossing keep their families and its crossbucks are groups of their own");
        var yard = At(verdicts, "World/Large Scenery/Bryson/Station Yard");
        Assert(yard?.Disposition == GroupDisposition.InspectionOnly, "A group that holds a pad among other parts is no crossing scene object that only holds other groups");
        Assert(yard.Reason == SceneObjectRules.CrossingPadReason && yard.ReasonIsSentence, "Its pad, which its track binding places, keeps it from moving as a whole: " + yard.Reason);
    }
    // Every candidate that is no group comes back with the coverage rule that keeps it out, so evidence can explain it.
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
        void Expect(string path, GroupDisposition disposition, string rule) {
            var verdict = At(verdicts, path);
            Assert(verdict != null && verdict.Disposition == disposition && (rule == null || verdict.Reason == rule), path + " is " + disposition + " under " + rule + ": " + verdict?.Disposition + " " + verdict?.Reason);
        }
        Expect("World/Signs/Loc: Sylva Int", GroupDisposition.ExistingFamily, null);
        Expect("World/Signs/USGS Comment", GroupDisposition.NotListed, SceneObjectRules.NoPhysicalPresence);
        Expect("World/Roads Bryson/Spawned Car", GroupDisposition.NotListed, SceneObjectRules.RuntimeObject);
        Expect("World/Roads Bryson/br-depot", GroupDisposition.NotListed, SceneObjectRules.NativeMapData);
        Expect("World/Map Labels/Bryson", GroupDisposition.NotListed, SceneObjectRules.MapLabel);
        // The Station Icons holder is no group: its station map icon keeps its family.
        Assert(At(verdicts, "World/Map Labels/Station Icons") == null && At(verdicts, "World/Map Labels/Station Icons/Icon")?.Disposition == GroupDisposition.ExistingFamily, "The station icon keeps its family");
        Expect("World/Builder Photo Setup/Backdrop", GroupDisposition.NotListed, SceneObjectRules.BuilderPhotoRig);
        Expect("World/Track/Segment Mesh", GroupDisposition.NotListed, SceneObjectRules.RuntimeObject);
        Expect("World/Telegraph Poles/Pole", GroupDisposition.NotListed, SceneObjectRules.RuntimeObject);
    }
    // Each excluded kind anywhere below the root keeps the group out of the family and lists it as inspection only,
    // with its reason.
    static void LeavesOutGroupsThatHoldAnExcludedKind() {
        var cases = new[] {
            new { Name = "Bryson Depot", Component = "Model.StationAgent", Kind = "station click spot" },
            new { Name = "Station Icons", Component = "UI.Map.MapIcon", Kind = "map icon" },
        };
        foreach (var item in cases) {
            // The excluded component sits on a part, not on the root, and the root has no renderer of its own.
            var world = new Node("World", Node.Scenery(new Node("Town", new Node(item.Name, new Node("Part").With(item.Component), new Node("Shell").Solid()))));
            var verdict = At(SceneObjectRules.Classify(world), "World/Large Scenery/Town/" + item.Name);
            Assert(verdict != null && verdict.Disposition == GroupDisposition.InspectionOnly, "A group that holds a " + item.Kind + " is inspection only");
            Assert(verdict.Reason.Contains(item.Kind), "The reason names the " + item.Kind + ": " + verdict.Reason);
        }
        // A group that holds track markers moves as a whole: each marker moves with it and keeps its track binding, and
        // stays an object of its own family.
        var signs = At(SceneObjectRules.Classify(new Node("World", Node.Scenery(new Node("Bryson", new Node("Bryson Signs", new Node("Yard Limit").With("Track.TrackMarker").Solid().Family()))))), "World/Large Scenery/Bryson/Bryson Signs");
        Assert(signs?.Disposition == GroupDisposition.Group && signs.Reason == null, "A group with track markers is a group of the family: " + signs?.Disposition + " " + signs?.Reason);
        ResearchHierarchy();
    }
    // The paths, components and physical presence recorded for the level4 scene of the base-game map
    // (the classified records of the top scene objects, buckets X1 to X3).
    static void ResearchHierarchy() {
        var verdicts = SceneObjectRules.Classify(new Node("World",
            Node.Scenery(
                new Node("Almond Bridge", new Node("Abutments", new Node("Abutment").Solid()), new Node("Steel", new Node("Girder").Solid())).With("Helpers.SimpleCuller", "Game.Mow.TrackConstructionScenery"),
                RailBridgeTests.PlateGirderBridge(),
                new Node("Bryson", new Node("Bridge 1", new Node("Deck").Solid()).With("Helpers.Culling.RendererCuller", "Game.Mow.TrackConstructionScenery")),
                new Node("Almond", new Node("Almond Road Bridge", new Node("Deck").Solid()).With("Map.Runtime.MaskComponents.RectangleMapMask", "Helpers.Culling.RendererCuller"))),
            new Node("Roads Sylva", new Node("Sylva Road Bridge 20m", new Node("Deck").Solid()).With("Map.Runtime.MaskComponents.RectangleMapMask", "Helpers.Culling.RendererCuller")),
            new Node("POIs", new Node("Alarka").With("Character.SpawnPoint"), new Node("Bryson").With("Character.SpawnPoint")),
            new Node("Map Labels", new Node("Station Icons", new Node("Bryson").With("UI.Map.MapIcon", "UnityEngine.Canvas", "UnityEngine.UI.Image", "UnityEngine.BoxCollider").Solid().Family()))).With(SceneObjectRules.WorldTransformer));
        // The rail bridges outside Ela are groups of the family: the Almond Bridge top scene object, which carries
        // the construction's controller and culler, Plate Girder Bridge and Bryson Bridge 1.
        foreach (var path in new[] { "World/Large Scenery/Almond Bridge", RailBridgeTests.Girder, "World/Large Scenery/Bryson/Bridge 1" }) {
            var verdict = At(verdicts, path);
            Assert(verdict?.Disposition == GroupDisposition.Group && verdict.Subcategory == SceneObjectCategories.RailBridges, path + " is a rail bridge outside Ela: " + verdict?.Disposition + " " + verdict?.Reason);
        }
        foreach (var path in new[] { "World/Large Scenery/Almond/Almond Road Bridge", "World/Roads Sylva/Sylva Road Bridge 20m" })
            Assert(At(verdicts, path)?.Disposition == GroupDisposition.Group && At(verdicts, path).Subcategory == SceneObjectCategories.RoadBridges, path + " is a road bridge: " + At(verdicts, path)?.Disposition);
        // Physical presence comes first: a spawn point root has no renderer, collider or light.
        foreach (var path in new[] { "World/POIs/Alarka", "World/POIs/Bryson" })
            Assert(At(verdicts, path)?.Disposition == GroupDisposition.NotListed && At(verdicts, path).Reason == SceneObjectRules.NoPhysicalPresence, path + " has no physical presence and is not listed");
        // The station icons stand in a holder, not a group: each keeps the Station map icon family.
        Assert(At(verdicts, "World/Map Labels/Station Icons") == null && At(verdicts, "World/Map Labels/Station Icons/Bryson")?.Disposition == GroupDisposition.ExistingFamily, "The station icons keep their family");
    }
    // A top scene object is one level below a World category holder, and below World/Large Scenery one level below a town.
    // A part copied from a group that stands directly below World/Large Scenery, such as Almond Bridge, stands beside
    // that group as a mod object. It is a top scene object of its own though its renderers stand on its children, never
    // a folder of a place whose children are listed instead.
    static void APartModObjectDirectlyBelowLargeSceneryIsATopObject() {
        var made = ModObjects.Path("World/Large Scenery/Deck", "author/pack", "mod-object-deck");
        var world = new Node("World", Node.Scenery(
            new Node("Almond Bridge", new Node("Deck", new Node("Mesh").Solid())).Solid(),
            new Node(ModObjects.NameOf(made), new Node("Mesh").Solid()) { PatcherOwned = true }));
        var verdicts = SceneObjectRules.Classify(world);
        Assert(At(verdicts, "World/Large Scenery/Almond Bridge")?.Disposition == GroupDisposition.Group, "Almond Bridge is a top scene object");
        Assert(At(verdicts, made)?.Disposition == GroupDisposition.Group, "The part's mod object is a top scene object: " + String.Join(", ", verdicts.Select(v => v.Path + "=" + v.Disposition)));
        Assert(At(verdicts, made + "/Mesh") == null, "Its child is a part of it, not a top scene object");
        // The place rule then lists it under the place at its position, not at Almond.
        var places = ScenePlaces.From(new[] { new PlaceSource(PlaceSourceKind.MapDataArea, "Almond", new double[] { 0, 0 }), new PlaceSource(PlaceSourceKind.MapDataArea, "Bryson", new double[] { 4000, 5000 }) });
        Assert(places.Of(made, new double[] { 4010, 5010 })?.Name == "Bryson", "The part's mod object is listed under the place at its position");
    }
    static void ListsSimpleTopObjects() {
        var world = new Node("World",
            Node.Scenery(new Node("Bryson", new Node("Bryson House Track", new Node("Platform").Solid()))),
            new Node("Roads Barkers", new Node("1932 Chevy Truck LP").Solid()));
        var verdicts = SceneObjectRules.Classify(world);
        var house = At(verdicts, "World/Large Scenery/Bryson/Bryson House Track");
        Assert(house != null && house.Disposition == GroupDisposition.Group, "A town child with a renderer below it is a top scene object");
        Assert(At(verdicts, "World/Roads Barkers/1932 Chevy Truck LP")?.Disposition == GroupDisposition.Group, "A child of another category is a top scene object");
        Assert(At(verdicts, "World/Large Scenery/Bryson") == null && At(verdicts, "World/Large Scenery/Bryson/Bryson House Track/Platform") == null && At(verdicts, "World/Large Scenery") == null,
            "Objects that only hold other scene objects and child objects below them are no top scene objects");
    }
}
