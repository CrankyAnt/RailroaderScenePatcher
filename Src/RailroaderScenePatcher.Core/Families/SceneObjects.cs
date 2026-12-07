// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
    public sealed class GroupPart {
        public GroupPart(string id, IEnumerable<double> rootPosition, IEnumerable<double> rootRotation, bool activeSelf, bool cullerSwitched, object handle = null, object parent = null, bool animated = false, bool separate = false) {
            Id = id ?? throw new ArgumentNullException(nameof(id)); RootPosition = rootPosition.ToArray(); RootRotation = rootRotation.ToArray();
            ActiveSelf = activeSelf; CullerSwitched = cullerSwitched; Handle = handle; Parent = parent; Animated = animated; Separate = separate;
        }
        public bool Separate { get; }
        // Animated parts are excluded from layout placement invariants.
        public bool Animated { get; }
        public string Id { get; }
        public IReadOnlyList<double> RootPosition { get; }
        public IReadOnlyList<double> RootRotation { get; }
        // Logical activity from own culling, not camera-driven state.
        public bool ActiveSelf { get; }
        // Culler-switched parts are excluded from layout activity invariants.
        public bool CullerSwitched { get; }
        public object Handle { get; }
        public object Parent { get; }
    }
    public sealed class GroupCuller {
        public GroupCuller(string id, IEnumerable<double> registered, IEnumerable<double> expected, double? radius = null, double? serialized = null, object handle = null, IEnumerable<object> listed = null,
            CullerKind kind = CullerKind.Simple, object culler = null, IEnumerable<ObservedRegion> regions = null) {
            Id = id ?? throw new ArgumentNullException(nameof(id)); Registered = registered?.ToArray(); Expected = expected.ToArray(); Radius = radius; Serialized = serialized;
            Handle = handle; Listed = (listed ?? Enumerable.Empty<object>()).ToArray(); Kind = kind; Culler = culler; Regions = (regions ?? Enumerable.Empty<ObservedRegion>()).ToArray();
        }
        public object Handle { get; }
        // Includes objects currently in the culler and ones extracted by own culling.
        public IReadOnlyList<object> Listed { get; }
        public CullerKind Kind { get; }
        public object Culler { get; }
        public IReadOnlyList<ObservedRegion> Regions { get; }
        public string Id { get; }
        public IReadOnlyList<double> Registered { get; }
        public IReadOnlyList<double> Expected { get; }
        // Edits must preserve the serialized radius.
        public double? Radius { get; }
        public double? Serialized { get; }
    }
    public sealed class GroupObservation {
        public GroupObservation(ObjectState root, IEnumerable<GroupPart> parts, IEnumerable<GroupCuller> cullers, object parent, bool? rootCulling = null, IEnumerable<ColliderState> colliders = null, string separateScenery = null, bool selectiveActivity = false) {
            Root = root ?? throw new ArgumentNullException(nameof(root)); Parts = parts.ToArray(); Cullers = cullers.ToArray(); Parent = parent; RootCulling = rootCulling;
            Colliders = (colliders ?? Enumerable.Empty<ColliderState>()).ToArray(); SeparateScenery = separateScenery; SelectiveActivity = selectiveActivity;
        }
        internal bool SelectiveActivity { get; }
        // Track-owned scenery beside rail bridges (trestles); must remain unchanged on edit.
        public string SeparateScenery { get; }
        public IReadOnlyList<ColliderState> Colliders { get; }
        // Simple root culler switches by camera distance and pauses while the group is disabled.
        public bool? RootCulling { get; }
        public ObjectState Root { get; }
        public IReadOnlyList<GroupPart> Parts { get; }
        public IReadOnlyList<GroupCuller> Cullers { get; }
        public object Parent { get; }
    }
    public sealed class PartObservation {
        public PartObservation(ObjectState part, object group, GroupObservation groupState, object parent, Placement parentPlacement, bool separate = false) {
            Part = part ?? throw new ArgumentNullException(nameof(part)); Group = group ?? throw new ArgumentNullException(nameof(group));
            GroupState = groupState ?? throw new ArgumentNullException(nameof(groupState)); Parent = parent; ParentPlacement = parentPlacement; Separate = separate;
        }
        internal bool Separate { get; }
        public Placement ParentPlacement { get; }
        public ObjectState Part { get; }
        public object Group { get; }
        public GroupObservation GroupState { get; }
        public object Parent { get; }
    }
    public interface IGroupWorld : IDisableRefusal {
        IEnumerable<string> MapIds { get; }
        IReadOnlyList<object> Find(string scene, string path);
        string Refusal(object group);
        GroupObservation Observe(object group);
        void SetActive(object group, bool active);
        void SetPlacement(object group, Placement placement);
        IReadOnlyList<object> FindParts(string scene, string path);
        string PartRefusal(object part);
        // Game-object cullers override active state by camera distance, so activity is refused there.
        string ActivityRefusal(object part);
        string FollowingRefusal(object target);
        // Refuse placement when a static-batched lake surface below would stay drawn at its old position.
        string PlacementRefusal(object target);
        PartObservation ObservePart(object part);
        void SetPartActive(object part, bool active);
        void SetPartPlacement(object part, Placement placement);
        void RefreshCulling(object group, CullingPlan plan);
        // Empty Presence marks a moved part with no renderer/collider/light/pile bounds; own culling places a sphere at Anchor.
        IReadOnlyList<IReadOnlyList<double>> Presence(object part, IReadOnlyList<object> without);
        IReadOnlyList<double> Anchor(object part);
        bool Below(object part, object above);
        bool Alive(object handle);
        object FrameAbove(object handle);
        object ModObjectOf(object handle);
        Placement PlacementOf(object handle);
        object PartGroup(object part);
        bool IsSeparatePart(object part);
        bool? SeparateAt(object part, Placement inMap, Func<object, bool> held);
        bool? PartMembership(object part);
        void SetPartMembership(object part, bool? separate);
        IReadOnlyList<CrossbuckPadIdentity> CrossbucksAt(string scene, string path);
        string GroupActivityRefusal(object group);
        object MarkerGroup(object target);
        Placement MarkerParentPlacement(object target);
        IReadOnlyList<object> Stays(object group);
        void SetPlacementKeeping(object group, Placement placement, IReadOnlyList<object> kept);
    }
    // Shared held-part state: held parts record placement relative to their frame's initial pose so frame moves carry them.
    public sealed class PartHolds {
        readonly Dictionary<object, Placement> held = new Dictionary<object, Placement>(ByIdentity.Instance);
        readonly Dictionary<object, object> groups = new Dictionary<object, object>(ByIdentity.Instance);
        readonly Dictionary<object, Placement> serialized = new Dictionary<object, Placement>(ByIdentity.Instance);
        readonly HashSet<object> tops = new HashSet<object>(ByIdentity.Instance);
        // Track followers keep map placement via reconciliation rather than relative frame carries.
        readonly HashSet<object> followers = new HashSet<object>(ByIdentity.Instance);
        readonly HashSet<object> separate = new HashSet<object>(ByIdentity.Instance);
        readonly Dictionary<object, Placement> references = new Dictionary<object, Placement>(ByIdentity.Instance);
        internal Placement Of(object part) => held.TryGetValue(part, out var placement) ? placement : null;
        internal object GroupOf(object part) => groups.TryGetValue(part, out var group) ? group : null;
        internal Placement SerializedOf(object part) => serialized.TryGetValue(part, out var placement) ? placement : null;
        internal bool Follows(object part) => part != null && followers.Contains(part);
        // placement is frame-relative (or map coords for separate parts/followers); top marks a top scene object in a frame.
        internal void Set(object part, Placement placement, object group = null, Placement scene = null, bool top = false, bool separatePart = false) {
            if (placement == null) { held.Remove(part); groups.Remove(part); serialized.Remove(part); tops.Remove(part); followers.Remove(part); separate.Remove(part); return; }
            held[part] = new Placement((double[])placement.Position.Clone(), (double[])placement.Rotation.Clone());
            if (group != null) groups[part] = group;
            if (scene != null) serialized[part] = scene; else serialized.Remove(part);
            if (top) tops.Add(part); else tops.Remove(part);
            if (placement.Following != null) followers.Add(part); else followers.Remove(part);
            if (separatePart) separate.Add(part); else separate.Remove(part);
        }
        static readonly double[] Still = { 0, 0, 0, 1 };
        static Placement Placed(IGroupWorld world, object handle) => world.PlacementOf(handle) ?? world.Observe(handle).Root.Placement;
        internal void Remember(IGroupWorld world, object frame) { if (frame != null) Reference(world, frame); }
        // Mod-object frames originate at zero; nested frames compose relative to their parent frame's reference.
        internal Placement Reference(IGroupWorld world, object frame) {
            if (references.TryGetValue(frame, out var known)) return known;
            var modObject = world.ModObjectOf(frame);
            Placement reference;
            if (modObject != null && ReferenceEquals(modObject, frame)) reference = new Placement(new double[3], (double[])Still.Clone());
            else {
                var above = world.FrameAbove(frame) ?? modObject;
                var now = Placed(world, frame);
                reference = above == null ? now : GroupChecks.Carried(Placed(world, above), Reference(world, above), now);
            }
            return references[frame] = new Placement((double[])reference.Position.Clone(), (double[])reference.Rotation.Clone());
        }
        internal Placement InMap(IGroupWorld world, object frame, Placement recorded) => GroupChecks.Carried(Reference(world, frame), Placed(world, frame), recorded);
        internal Placement Recorded(IGroupWorld world, object frame, Placement inMap) => GroupChecks.Carried(Placed(world, frame), Reference(world, frame), inMap);
        // Parts without a known serialized placement are treated as moved so they receive own culling spheres.
        internal IReadOnlyList<object> Moved(IGroupWorld world, object group, GroupObservation observed, object except = null) {
            var moved = new List<object>();
            foreach (var pair in Below(world, group)) {
                if (ReferenceEquals(pair.Key, except)) continue;
                var scene = SerializedOf(pair.Key); var now = GroupChecks.InParent(observed, pair.Key);
                if (scene == null || now == null || !GroupChecks.SamePlacement(scene, now)) moved.Add(pair.Key);
            }
            return moved;
        }
        internal bool Contains(object part) => part != null && held.ContainsKey(part);
        internal void Prune(IGroupWorld world) {
            foreach (var gone in held.Keys.Where(part => !world.Alive(part)).ToList()) Set(gone, null);
            foreach (var gone in references.Keys.Where(frame => !world.Alive(frame)).ToList()) references.Remove(gone);
        }
        // Ordered parent-before-child so outer holds apply before inner ones.
        internal IReadOnlyList<KeyValuePair<object, Placement>> Below(IGroupWorld world, object above) {
            Prune(world);
            var below = held.Where(pair => world.Below(pair.Key, above)).ToList();
            var ordered = new List<KeyValuePair<object, Placement>>();
            while (below.Count != 0) {
                var next = below.First(pair => !below.Any(other => !ReferenceEquals(other.Key, pair.Key) && world.Below(pair.Key, other.Key)));
                ordered.Add(next); below.Remove(next);
            }
            return ordered;
        }
        internal void Reassert(IGroupWorld world, object above) {
            foreach (var pair in Below(world, above)) {
                var placement = followers.Contains(pair.Key) || separate.Contains(pair.Key) ? pair.Value : InMap(world, groups.TryGetValue(pair.Key, out var frame) ? frame : above, pair.Value);
                if (tops.Contains(pair.Key)) world.SetPlacement(pair.Key, placement); else world.SetPartPlacement(pair.Key, placement);
            }
        }
    }
    static class OwnPlacement {
        internal const string MembershipUnsupported = "This part can't have a placement separate from its group";
        internal static Placement Read(IGroupWorld world, PartHolds holds, object target, PartObservation observed) {
            var read = observed.Separate ? observed.Part.Placement : Read(world, holds, target, observed.Group, observed.Part.Placement, observed.ParentPlacement);
            return WithMembership(world, holds, target, read, observed.Separate);
        }
        internal static Placement WithMembership(IGroupWorld world, PartHolds holds, object target, Placement read, bool separate) {
            if (read == null || world?.PartGroup(target) == null) return read;
            return new Placement(read.Position, read.Rotation) { Frame = read.Frame, SeparatePart = separate, SerializedPart = !holds.Contains(target) };
        }
        // Serialized parts clear membership overrides (null) instead of writing SeparatePart.
        internal static void ApplyMembership(IGroupWorld world, object target, Placement desired) {
            if (desired == null || world == null) return;
            var separate = desired.SerializedPart ? null : desired.SeparatePart;
            if (world.PartMembership(target) != separate) world.SetPartMembership(target, separate);
            if (desired.SeparatePart.HasValue && world.IsSeparatePart(target) != desired.SeparatePart.Value)
                throw new InvalidOperationException("The part's group membership didn't match the edit");
        }
        internal static void CheckMembership(IGroupWorld world, object target, Placement placement) {
            if (placement?.SeparatePart != null && world?.PartGroup(target) == null)
                throw new InvalidPatchDefinitionException(MembershipUnsupported);
        }
        internal static Placement Frame(PartObservation part) => part.ParentPlacement;
        // Evaluates SeparateAt against inMap so placements moved out of culler range auto-promote to separatePart.
        internal static Placement Recorded(IGroupWorld world, PartHolds holds, object target, object group, Placement inMap, bool separate) {
            if (inMap == null) return null;
            var membership = world.SeparateAt(target, inMap, holds.Contains);
            var recorded = (membership ?? separate) ? inMap : holds.Recorded(world, group, inMap);
            return membership.HasValue ? new Placement(recorded.Position, recorded.Rotation) { SeparatePart = membership } : recorded;
        }
        internal static Placement Recorded(IGroupWorld world, PartHolds holds, object target, Placement inMap) {
            if (inMap == null) return null;
            var part = world.ObservePart(target);
            return Recorded(world, holds, target, part.Group, inMap, part.Separate);
        }
        internal static Placement Current(IGroupWorld world, PartHolds holds, object target, Placement recorded) =>
            recorded == null || recorded.Frame != null || holds.Follows(target) ? recorded : InGroup(world, holds, world.ObservePart(target), recorded);
        internal static Placement InGroup(IGroupWorld world, PartHolds holds, PartObservation part, Placement recorded) =>
            (recorded?.SeparatePart ?? part.Separate) ? recorded : InMap(world, holds, part.Group, recorded);
        // Unheld parts read map placement with parent Frame so removal returns them to their parent-relative spot.
        internal static Placement Read(IGroupWorld world, PartHolds holds, object target, object frame, Placement inMap, Placement parent) {
            if (inMap == null) return null;
            if (holds.Follows(target)) return inMap;
            if (holds.Contains(target)) return holds.Recorded(world, holds.GroupOf(target) ?? frame, inMap);
            return parent == null ? inMap : new Placement(inMap.Position, inMap.Rotation) { Frame = parent };
        }
        internal static Placement InMap(IGroupWorld world, PartHolds holds, object frame, Placement desired) =>
            desired == null || desired.Frame != null || desired.Following != null || desired.SeparatePart == true ? desired : holds.InMap(world, frame, desired);
    }
    static class GroupChecks {
        internal const double PositionTolerance = 0.01, AngleToleranceDegrees = 0.01, RegistrationTolerance = 0.1;
        // An object belongs to its group's move, middle and frame only when nothing between it and the group's top object
        // is a separate part: whatever lies under a separate part moves with that part, even where its own reading,
        // taken before the part left the group range, still says it is in range. chain holds each object's own
        // reading from the object up to the top object (excluded): true separate, false in the group, null none.
        internal static bool SeparateFromGroup(IEnumerable<bool?> chain) => chain != null && chain.Any(separate => separate == true);
        // Frames resolve to nearest framed ancestor; separate parts keep map placement on group moves.
        internal static string Layout(GroupObservation expected, GroupObservation current, Func<object, bool> framed, object skip = null, bool groupMove = false) {
            if (!expected.Parts.Select(p => p.Id).SequenceEqual(current.Parts.Select(p => p.Id))) return "group parts changed";
            var index = new Dictionary<object, int>(ByIdentity.Instance);
            for (var i = 0; i < current.Parts.Count; i++) if (current.Parts[i].Handle != null) index[current.Parts[i].Handle] = i;
            for (var i = 0; i < expected.Parts.Count; i++) {
                var a = expected.Parts[i]; var b = current.Parts[i];
                if (skip != null && ReferenceEquals(b.Handle, skip)) continue;
                if (a.Separate != b.Separate) return b.Id + " group membership changed";
                var frame = -1;
                if (a.Animated || b.Animated) {
                    if (!a.CullerSwitched && !b.CullerSwitched && a.ActiveSelf != b.ActiveSelf) return b.Id + " activity changed";
                    continue;
                }
                for (var at = i; at >= 0; at = current.Parts[at].Parent != null && index.TryGetValue(current.Parts[at].Parent, out var up) ? up : -1) {
                    var part = current.Parts[at];
                    if (groupMove && part.Separate != b.Separate) break;
                    if (part.Handle != null && framed(part.Handle)) { frame = at; break; }
                }
                double[] wasPosition, wasRotation, nowPosition, nowRotation;
                if (frame == i || groupMove && b.Separate && frame == -1) {
                    (wasPosition, wasRotation) = InMap(expected.Root.Placement, a); (nowPosition, nowRotation) = InMap(current.Root.Placement, b);
                } else if (frame >= 0) {
                    (wasPosition, wasRotation) = Relative(expected.Parts[frame], a); (nowPosition, nowRotation) = Relative(current.Parts[frame], b);
                } else { wasPosition = a.RootPosition.ToArray(); wasRotation = a.RootRotation.ToArray(); nowPosition = b.RootPosition.ToArray(); nowRotation = b.RootRotation.ToArray(); }
                if (!Near(wasPosition, nowPosition, PositionTolerance) || !SameRotation(wasRotation, nowRotation))
                    return b.Id + (frame == i ? " left fixed placement" : frame >= 0 ? " moved relative to " + current.Parts[frame].Id : " stayed behind");
                if (!a.CullerSwitched && !b.CullerSwitched && a.ActiveSelf != b.ActiveSelf) return b.Id + " activity changed";
            }
            return null;
        }
        // Frame transport: to * from^-1 * placement.
        internal static Placement Carried(Placement from, Placement to, Placement placement) {
            var inverse = QuaternionMath.Conjugate(QuaternionMath.Normalize(from.Rotation));
            var local = QuaternionMath.Rotate(inverse, new[] { placement.Position[0] - from.Position[0], placement.Position[1] - from.Position[1], placement.Position[2] - from.Position[2] });
            var turn = QuaternionMath.Normalize(to.Rotation); var moved = QuaternionMath.Rotate(turn, local);
            return new Placement(new[] { to.Position[0] + moved[0], to.Position[1] + moved[1], to.Position[2] + moved[2] }, QuaternionMath.Normalize(QuaternionMath.Multiply(turn, QuaternionMath.Multiply(inverse, placement.Rotation))));
        }
        internal static (double[], double[]) InMap(Placement root, GroupPart part) {
            var turn = QuaternionMath.Normalize(root.Rotation); var offset = QuaternionMath.Rotate(turn, part.RootPosition);
            return (new[] { root.Position[0] + offset[0], root.Position[1] + offset[1], root.Position[2] + offset[2] }, QuaternionMath.Multiply(turn, part.RootRotation));
        }
        static (double[], double[]) Relative(GroupPart frame, GroupPart part) {
            var inverse = QuaternionMath.Conjugate(QuaternionMath.Normalize(frame.RootRotation));
            return (QuaternionMath.Rotate(inverse, new[] { part.RootPosition[0] - frame.RootPosition[0], part.RootPosition[1] - frame.RootPosition[1], part.RootPosition[2] - frame.RootPosition[2] }), QuaternionMath.Multiply(inverse, part.RootRotation));
        }
        internal static Placement InParent(GroupObservation observed, object handle) {
            var part = observed.Parts.FirstOrDefault(p => ReferenceEquals(p.Handle, handle));
            if (part == null) return null;
            var above = part.Parent == null ? null : observed.Parts.FirstOrDefault(p => ReferenceEquals(p.Handle, part.Parent));
            if (above == null) return new Placement(part.RootPosition.ToArray(), part.RootRotation.ToArray());
            var (position, rotation) = Relative(above, part);
            return new Placement(position, rotation);
        }
        // Excludes parts whose hold is being released so their own culling spheres are cleaned up.
        internal static CullingPlan Plan(IGroupWorld world, PartHolds holds, object group, object except = null) {
            var observed = world.Observe(group);
            var separate = new HashSet<object>(observed.Parts.Where(p => p.Separate && p.Handle != null).Select(p => p.Handle), ByIdentity.Instance);
            var branches = observed.Parts.Where(p => p.Handle != null && separate.Contains(p.Handle) && !separate.Contains(p.Parent) && !ReferenceEquals(p.Handle, except)).Select(p => p.Handle);
            return CullingPlan.Compute(group, observed, holds.Moved(world, group, observed, except).Concat(branches), world.Presence, world.Anchor);
        }
        // Verifies serialized radii, group sphere positions, and own culling spheres for moved/separate parts.
        internal static string Culling(GroupObservation current, bool active, CullingPlan plan) {
            active |= current.SelectiveActivity;
            foreach (var culler in current.Cullers) {
                if (culler.Radius != null && culler.Serialized != null && Math.Abs(culler.Radius.Value - culler.Serialized.Value) > PositionTolerance) return culler.Id + " culling radius changed";
                foreach (var region in culler.Regions) {
                    var planned = !active ? null : plan?.Regions.FirstOrDefault(r => r.Id == region.Id);
                    if (planned == null) return region.Id + " still has own culling sphere";
                    // Pending spheres register on the game's next update.
                    if (region.Pending) continue;
                    if (region.Centre == null || !Near(region.Centre, planned.Centre, RegistrationTolerance) || region.Radius + PositionTolerance < planned.Radius) return "own culling sphere " + region.Id + " mismatch";
                }
                if (culler.Registered == null) continue;
                if (!active) return culler.Id + " still has culling sphere";
                if (!Near(culler.Registered, culler.Expected, RegistrationTolerance)) return culler.Id + " culling sphere did not follow";
            }
            if (active && plan != null)
                foreach (var planned in plan.Regions)
                    if (!current.Cullers.Any(c => c.Regions.Any(r => r.Id == planned.Id))) return "missing own culling sphere: " + planned.Id;
            return null;
        }
        // Verifies collider identities, shapes, enabled flags, physics bounds sync, and untouched separate scenery.
        internal static string Colliders(GroupObservation expected, GroupObservation current) {
            if (expected.SeparateScenery != current.SeparateScenery) return "separate track scenery changed";
            if (!expected.Colliders.Select(c => c.Id).SequenceEqual(current.Colliders.Select(c => c.Id))) return "group colliders changed";
            for (var i = 0; i < current.Colliders.Count; i++) {
                var a = expected.Colliders[i]; var b = current.Colliders[i];
                if (a.Shape != b.Shape) return "collider " + b.Id + " shape changed";
                if (a.Enabled != b.Enabled) return "collider " + b.Id + " enabled state changed";
                if (!b.BoundsFollow) return "collider " + b.Id + " physics bounds don't match its position and shape";
            }
            return null;
        }
        internal static string RootCuller(GroupObservation current, bool active) =>
            current.SelectiveActivity || current.RootCulling == null || current.RootCulling == active ? null : "root culler " + (active ? "did not resume" : "still switches disabled group");
        internal static bool Near(IReadOnlyList<double> a, IReadOnlyList<double> b, double tolerance) => PlacementMath.Near(a, b, tolerance);
        internal static bool SameRotation(IReadOnlyList<double> a, IReadOnlyList<double> b) => PlacementMath.SameRotation(a, b, AngleToleranceDegrees);
        internal static bool SamePlacement(Placement a, Placement b) => PlacementMath.SamePlacement(a, b, PositionTolerance, AngleToleranceDegrees);
        internal static bool Finite(Placement placement) => PlacementMath.IsFinitePosition(placement);
    }
    public readonly struct CrossbuckPadIdentity {
        public object Crossbuck { get; }
        public string OriginalId { get; }
        public IReadOnlyList<string> CurrentIds { get; }
        public CrossbuckPadIdentity(object crossbuck, string originalId, params string[] currentIds) {
            Crossbuck = crossbuck; OriginalId = originalId; CurrentIds = currentIds;
        }
    }
    public sealed class SceneObjects : SceneTargetHandler, IDisposable {
        public const string Structure = "scene-object-v1", ComponentType = "UnityEngine.Transform", RequiredVersion = "0.5.0";
        readonly IGroupWorld world;
        readonly PartHolds holds;
        IConstructionSegmentWorld Segments => world as IConstructionSegmentWorld;
        readonly GroundMasks masks;
        // Markers below the group whose track sets their place stay fixed during group moves.
        readonly TrackPlacedObjects placed;
        public SceneObjects(IGroupWorld world, Capability capability = Capability.Unchecked, PartHolds holds = null, GroundMasks masks = null, TrackPlacedObjects placed = null) {
            this.world = world ?? throw new ArgumentNullException(nameof(world)); Capability = capability; this.holds = holds ?? new PartHolds(); this.masks = masks; this.placed = placed;
        }
        public override bool SupportsSeparatePart => true;
        public override bool SupportsConstructionSegments => true;
        public override bool AcceptsPadMarkerId => true;
        public override DependentOutput Output(object target) => masks?.Output(target) ?? DependentOutput.None;
        public override void RetryOutput(object target) => masks?.RetryOutput(target);
        public void Dispose() => (world as IDisposable)?.Dispose();
        public override IEnumerable<string> MapIds => world.MapIds;
        public override Capability Capability { get; }
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (identity.Component != ComponentType || (identity.Structure != null && identity.Structure != Structure)) return Array.Empty<object>();
            if (identity.PadMarkerId == null) return world.Find(identity.Scene, identity.Path) ?? Array.Empty<object>();
            // Existing targets keep their original mapping even when a replacement ID reuses a released ID.
            var crossbucks = Crossbucks(identity);
            if (crossbucks.Count < 2) return Array.Empty<object>();
            var original = crossbucks.Where(pad => pad.OriginalId == identity.PadMarkerId).Select(pad => pad.Crossbuck).ToArray();
            return original.Length != 0 ? original : crossbucks.Where(pad => pad.CurrentIds.Contains(identity.PadMarkerId, StringComparer.Ordinal)).Select(pad => pad.Crossbuck).ToArray();
        }
        IReadOnlyList<CrossbuckPadIdentity> Crossbucks(TargetIdentity identity) =>
            world.CrossbucksAt(identity.Scene, identity.Path) ?? Array.Empty<CrossbuckPadIdentity>();
        public override string PadMarkerRefusal(TargetIdentity identity) {
            if (identity.PadMarkerId == null) return null;
            if (identity.Component != ComponentType || (identity.Structure != null && identity.Structure != Structure)) return TargetIdentity.PadMarkerNotAccepted;
            return CrossbuckIdentity.PadMarkerRefusal(Crossbucks(identity).Count);
        }
        // Converts group-holder and grouped-bridge exclusions to InvalidPatchDefinitionException for definition-level reporting.
        public override void Preflight(object target) {
            var refusal = world.Refusal(target);
            if (refusal == SceneObjectRefusals.GroupHolderRefusal || refusal == SceneObjectRefusals.BridgePartIsGrouped) throw new InvalidPatchDefinitionException(refusal);
            if (refusal != null) throw new InvalidOperationException(refusal);
            if (!GroupChecks.Finite(world.Observe(target).Root.Placement)) throw new InvalidOperationException("The group's map coordinates are unavailable");
        }
        // Validates membership, construction segments, and group-level activity/placement/disable refusals before mutating.
        public override void CheckRelationships(object target, ObjectState state) {
            OwnPlacement.CheckMembership(world, target, state?.Placement);
            ConstructionSegmentRule.Check(Segments, target, state?.Segments);
            if (state?.Marker != null) throw new InvalidOperationException("This object has no supported track-marker relationship.");
            if (state?.Coverage != null) throw new InvalidOperationException("This object has no supported crossing-coverage relationship.");
            if (state?.Starter != null) throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
            if (state?.Placement?.Following != null && world.FollowingRefusal(target) is string following) throw new InvalidOperationException(following);
            var refusal = (state?.Active == null ? null : world.GroupActivityRefusal(target))
                ?? (state?.Placement == null ? null : world.PlacementRefusal(target))
                ?? (state?.Active == false ? world.DisableRefusal(target) : null);
            if (refusal != null) throw new InvalidOperationException(refusal);
        }
        sealed class Snapshot { internal GroupObservation Observed; internal ConstructionSegments Segments; internal Placement Held, Scene; internal bool? Membership; }
        object FrameOf(object target) => world.FrameAbove(target);
        object PartFrameOf(object target) => world.PartGroup(target) ?? FrameOf(target);
        static Placement PlacementOf(IGroupWorld world, object handle) => world.PlacementOf(handle) ?? world.Observe(handle).Root.Placement;
        public override object Capture(object target) {
            holds.Remember(world, target);
            return new Snapshot { Observed = world.Observe(target), Segments = ConstructionSegmentRule.Read(Segments, target), Held = holds.Of(target), Scene = holds.SerializedOf(target), Membership = world.PartMembership(target) };
        }
        // Framed root objects read frame-relative when held, or map-coords with Frame when unheld so removal restores them.
        public override ObjectState Read(object target) {
            holds.Remember(world, target);
            var root = world.Observe(target).Root;
            var frame = FrameOf(target);
            var placement = root.Placement;
            if (frame != null && placement != null)
                placement = holds.Follows(target) ? placement : holds.Contains(target) ? holds.Recorded(world, frame, placement) : new Placement(placement.Position, placement.Rotation) { Frame = PlacementOf(world, frame) };
            placement = OwnPlacement.WithMembership(world, holds, target, placement, world.IsSeparatePart(target));
            return new ObjectState(placement, root.Active).WithSegments(ConstructionSegmentRule.Read(Segments, target));
        }
        public override Placement FramePlacement(object target) { var frame = PartFrameOf(target); return frame == null ? null : PlacementOf(world, frame); }
        public override Placement Recorded(object target, Placement inMap) {
            var frame = PartFrameOf(target);
            return frame == null ? inMap : OwnPlacement.Recorded(world, holds, target, frame, inMap, FrameOf(target) == null);
        }
        public override Placement InMap(object target, Placement recorded) {
            var frame = recorded?.SeparatePart == false ? PartFrameOf(target) : FrameOf(target);
            return frame == null || holds.Follows(target) ? recorded : OwnPlacement.InMap(world, holds, frame, recorded);
        }
        public override void Release(object target) {
            world.SetPartMembership(target, null);
            holds.Set(target, null);
        }
        public override bool Unsettled(object target) => false;
        // Recorded placements hold the object in its frame; Frame-tagged placements release the hold.
        Placement Hold(object target, Placement desired) {
            var frame = desired == null ? null : PartFrameOf(target);
            if (frame == null) return desired;
            if (desired.Frame != null || desired.SerializedPart) { holds.Set(target, null); return desired; }
            var separate = world.IsSeparatePart(target);
            var scene = holds.Contains(target) ? holds.SerializedOf(target) : GroupChecks.Carried(PlacementOf(world, frame), Origin, PlacementOf(world, target));
            var inMap = separate ? desired : OwnPlacement.InMap(world, holds, frame, desired);
            holds.Set(target, desired, frame, scene, true, separate);
            return inMap;
        }
        static readonly Placement Origin = new Placement(new double[3], new double[] { 0, 0, 0, 1 });
        // Sets root placement first, reasserts held parts, then restores track-placed markers below.
        IReadOnlyList<TrackPlacedObjects.Kept> Place(object target, Placement placement) {
            var kept = placed?.Below(world, target) ?? Array.Empty<TrackPlacedObjects.Kept>();
            world.SetPlacement(target, placement);
            holds.Reassert(world, target);
            TrackPlacedObjects.PutBack(kept);
            return kept;
        }
        CullingPlan Refresh(object target) {
            var plan = GroupChecks.Plan(world, holds, target);
            world.RefreshCulling(target, plan);
            return plan;
        }
        // Apply construction segments first so the controller switches parts before layout verification observes them.
        public override void Apply(object target, ObjectState state) {
            if (state.Placement != null) PlacementMath.Check(state.Placement);
            holds.Remember(world, target);
            ConstructionSegmentRule.Apply(Segments, target, state.Segments);
            var segments = ConstructionSegmentRule.Verify(Segments, target, state.Segments);
            if (segments != null) throw new InvalidOperationException("The construction segments didn't match the edit: " + segments);
            var before = world.Observe(target);
            var masked = masks?.Observe(target);
            OwnPlacement.ApplyMembership(world, target, state.Placement);
            var active = state.Active ?? before.Root.Active ?? true;
            var placement = Hold(target, state.Placement);
            if (active && before.Root.Active != true) world.SetActive(target, true);
            var kept = placement != null ? Place(target, placement) : null;
            if (!active && before.Root.Active != false) world.SetActive(target, false);
            var plan = Refresh(target);
            var after = world.Observe(target);
            if (!GroupChecks.SamePlacement(after.Root.Placement, placement ?? before.Root.Placement) || after.Root.Active != active) throw new InvalidOperationException("The group's placement or activity didn't match the edit");
            // Separate parts and track followers retain map placement; other members keep root-relative placement.
            var difference = GroupChecks.Layout(before, after, Fixed(kept), groupMove: true) ?? GroupChecks.Colliders(before, after) ?? GroupChecks.Culling(after, active, plan) ?? GroupChecks.RootCuller(after, active) ?? TrackPlacedObjects.Moved(kept);
            if (difference != null) throw new InvalidOperationException("The group did not move as one: " + difference);
            // Re-register ground masks at and below the root after the move completes.
            masks?.Follow(target, target, masked);
        }
        // Restores construction segments and membership first, then verifies layout, colliders, culling, and root culler.
        public override bool Restore(object target, object snapshot) {
            var taken = (Snapshot)snapshot; var captured = taken.Observed;
            try {
                if (!ReferenceEquals(world.Observe(target).Parent, captured.Parent)) return false;
                ConstructionSegmentRule.Apply(Segments, target, taken.Segments);
                if (ConstructionSegmentRule.Verify(Segments, target, taken.Segments) != null) return false;
                var masked = masks?.Observe(target);
                var root = captured.Root;
                world.SetPartMembership(target, taken.Membership);
                var frame = PartFrameOf(target);
                if (frame != null) holds.Set(target, taken.Held, frame, taken.Scene, true, world.IsSeparatePart(target));
                if (root.Active == true) world.SetActive(target, true);
                var kept = root.Placement != null ? Place(target, root.Placement) : null;
                if (root.Active == false) world.SetActive(target, false);
                var plan = Refresh(target);
                var current = world.Observe(target);
                masks?.Follow(target, target, masked);
                return TrackPlacedObjects.Moved(kept) == null && GroupChecks.SamePlacement(current.Root.Placement, root.Placement) && current.Root.Active == root.Active && GroupChecks.Layout(captured, current, Fixed(kept), groupMove: true) == null
                    && GroupChecks.Colliders(captured, current) == null && GroupChecks.Culling(current, root.Active != false, plan) == null && current.RootCulling == captured.RootCulling;
            } catch { return false; }
        }
        // Track-placed markers and parts with a following placement keep their map placement while the group moves.
        Func<object, bool> Fixed(IReadOnlyList<TrackPlacedObjects.Kept> kept) => part => holds.Follows(part) || kept != null && kept.Any(one => ReferenceEquals(one.Target, part));
        public override FamilyId FamilyId => FamilyId.SceneObject;
        public override string MinimumPatcherVersion(TargetIdentity target) => VersionRequirement.For(target, Structure, ComponentType, RequiredVersion);
    }
    public sealed class ChildObjects : PartTargetHandler {
        public const string Structure = "child-object-v1", ComponentType = SceneObjects.ComponentType, RequiredVersion = "0.5.0";
        public ChildObjects(IGroupWorld world, PartHolds holds, Capability capability = Capability.Unchecked, GroundMasks masks = null)
            : base(world, holds, capability, masks) { }
        public override FamilyId FamilyId => FamilyId.ChildObject;
        protected override string PartNoun => "part";
        protected override string GroupNoun => "group";
        protected override bool VerifyColliders => true;
        protected override bool CanRefreshOnRelease(object group) => World.Refusal(group) == null;
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (identity.Component != ComponentType || (identity.Structure != null && identity.Structure != Structure)) return Array.Empty<object>();
            var found = World.FindParts(identity.Scene, identity.Path) ?? Array.Empty<object>();
            // Unstructured targets matching top-object or grouped-bridge exclusions stay owned by SceneObjects.
            return identity.Structure != null ? found : found.Where(part => World.PartRefusal(part) != SceneObjectRefusals.TopObjectRefusal
                && World.Refusal(part) != SceneObjectRefusals.BridgePartIsGrouped).ToArray();
        }
        // Validates membership, unsupported relationships, and part activity/placement/disable refusals before mutating.
        public override void CheckRelationships(object target, ObjectState state) {
            if (state?.Marker != null) throw new InvalidOperationException("Parts do not support track-marker relationships");
            OwnPlacement.CheckMembership(World, target, state?.Placement);
            if (state?.Coverage != null) throw new InvalidOperationException("Parts do not support crossing-coverage relationships");
            if (state?.Starter != null) throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
            if (state?.Placement?.Following != null && World.FollowingRefusal(target) is string following) throw new InvalidOperationException(following);
            var refusal = (state?.Active == null ? null : World.ActivityRefusal(target)) ?? (state?.Placement == null ? null : World.PlacementRefusal(target))
                ?? (state?.Active == false ? World.DisableRefusal(target) : null);
            if (refusal != null) throw new InvalidOperationException(refusal);
        }
        public override string MinimumPatcherVersion(TargetIdentity target) => VersionRequirement.For(target, Structure, ComponentType, RequiredVersion);
    }
}
