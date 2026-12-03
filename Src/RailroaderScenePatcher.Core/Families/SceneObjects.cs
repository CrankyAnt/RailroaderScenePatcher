// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core {
    // One scene object below a top scene object, observed with copied values.
    public sealed class GroupPart {
        public GroupPart(string id, IEnumerable<double> rootPosition, IEnumerable<double> rootRotation, bool activeSelf, bool cullerSwitched, object handle = null, object parent = null, bool animated = false, bool separate = false) {
            Id = id ?? throw new ArgumentNullException(nameof(id)); RootPosition = rootPosition.ToArray(); RootRotation = rootRotation.ToArray();
            ActiveSelf = activeSelf; CullerSwitched = cullerSwitched; Handle = handle; Parent = parent; Animated = animated; Separate = separate;
        }
        public bool Separate { get; }
        // The game animates this object or one above it below the root, so its placement is no part of the invariant.
        public bool Animated { get; }
        // Stable for the loaded object: hierarchy path below the root and instance.
        public string Id { get; }
        // Placement relative to the top scene object.
        public IReadOnlyList<double> RootPosition { get; }
        public IReadOnlyList<double> RootRotation { get; }
        // The part's own activity as the scene or the modder set it: for a part that own culling switches, the value
        // own culling holds for it, never what the camera made of it.
        public bool ActiveSelf { get; }
        // A culler of the game switches this part by camera distance, so its own activity is no part of the invariant.
        public bool CullerSwitched { get; }
        // The object, as the part capability resolves it, and the handle of the part it stands below, or null directly
        // below the top scene object.
        public object Handle { get; }
        public object Parent { get; }
    }
    // One culler in a group: the culling sphere it holds now and where the culler stands, both in map coordinates.
    public sealed class GroupCuller {
        public GroupCuller(string id, IEnumerable<double> registered, IEnumerable<double> expected, double? radius = null, double? authored = null, object handle = null, IEnumerable<object> listed = null,
            CullerKind kind = CullerKind.Simple, object culler = null, IEnumerable<ObservedRegion> regions = null) {
            Id = id ?? throw new ArgumentNullException(nameof(id)); Registered = registered?.ToArray(); Expected = expected.ToArray(); Radius = radius; Authored = authored;
            Handle = handle; Listed = (listed ?? Enumerable.Empty<object>()).ToArray(); Kind = kind; Culler = culler; Regions = (regions ?? Enumerable.Empty<ObservedRegion>()).ToArray();
        }
        // The object the culler stands on: the top scene object or a part. Listed holds the objects a game-object culler
        // switches: those in its list and those own culling took out of it.
        public object Handle { get; }
        public IReadOnlyList<object> Listed { get; }
        public CullerKind Kind { get; }
        // The culler itself, as own culling addresses it.
        public object Culler { get; }
        // The own spheres of moved parts that left this culler's sphere.
        public IReadOnlyList<ObservedRegion> Regions { get; }
        public string Id { get; }
        // The centre of the culling sphere the game holds for it, or null while it holds none.
        public IReadOnlyList<double> Registered { get; }
        public IReadOnlyList<double> Expected { get; }
        // The radius of its culling sphere now, and the radius the scene gives the culler. They are equal: no edit
        // changes a culler's radius. Null when the culler holds no radius.
        public double? Radius { get; }
        public double? Authored { get; }
    }
    public sealed class GroupObservation {
        public GroupObservation(ObjectState root, IEnumerable<GroupPart> parts, IEnumerable<GroupCuller> cullers, object parent, bool? rootCulling = null, IEnumerable<ColliderState> colliders = null, string separateScenery = null, bool selectiveActivity = false) {
            Root = root ?? throw new ArgumentNullException(nameof(root)); Parts = parts.ToArray(); Cullers = cullers.ToArray(); Parent = parent; RootCulling = rootCulling;
            Colliders = (colliders ?? Enumerable.Empty<ColliderState>()).ToArray(); SeparateScenery = separateScenery; SelectiveActivity = selectiveActivity;
        }
        internal bool SelectiveActivity { get; }
        // For a rail bridge, a description of the separate track-owned scenery beside it, such as the
        // generated trestles of its track, which no edit may change; null for any other group.
        public string SeparateScenery { get; }
        // The colliders the scene saves at and below the root, for a group whose collider state every edit verifies: a
        // rail or road bridge. Empty for any other group. Their placement is the parts' placement.
        public IReadOnlyList<ColliderState> Colliders { get; }
        // Whether the simple culler on the root switches the root by camera distance; null without one. It pauses while
        // the group is disabled.
        public bool? RootCulling { get; }
        // The root's placement in map coordinates and its own activity as the scene authored it.
        public ObjectState Root { get; }
        public IReadOnlyList<GroupPart> Parts { get; }
        public IReadOnlyList<GroupCuller> Cullers { get; }
        public object Parent { get; }
    }
    // One part with its group, observed with copied values.
    public sealed class PartObservation {
        public PartObservation(ObjectState part, object group, GroupObservation groupState, object parent, Placement parentPlacement, bool separate = false) {
            Part = part ?? throw new ArgumentNullException(nameof(part)); Group = group ?? throw new ArgumentNullException(nameof(group));
            GroupState = groupState ?? throw new ArgumentNullException(nameof(groupState)); Parent = parent; ParentPlacement = parentPlacement; Separate = separate;
        }
        internal bool Separate { get; }
        // The map placement of the object the part stands directly below: its top scene object or the part above it. A part
        // without a placement of its own keeps its place relative to this object.
        public Placement ParentPlacement { get; }
        // The part's placement in map coordinates and its own activity as the scene authored it.
        public ObjectState Part { get; }
        // The top scene object the part stands in, as the group capability resolves it.
        public object Group { get; }
        public GroupObservation GroupState { get; }
        // The object the part stands directly below.
        public object Parent { get; }
    }
    // The game-facing operations of the scene object with child objects and part capabilities. Positions are map coordinates.
    // IDisableRefusal: why `active: false` cannot hold against a switch of the game that names the top scene object or part, or
    // null.
    public interface IGroupWorld : IDisableRefusal {
        IEnumerable<string> MapIds { get; }
        // The loaded top scene objects of the Scene object family at the scene and path.
        IReadOnlyList<object> Find(string scene, string path);
        // Why the group cannot be edited now, or null.
        string Refusal(object group);
        GroupObservation Observe(object group);
        // Sets the root's own activity; the game's cullers register and release through their own lifecycle.
        void SetActive(object group, bool active);
        // Sets the root's placement and synchronises the physics state; the cullers follow through RefreshCulling.
        void SetPlacement(object group, Placement placement);
        // The loaded parts of listed groups at the scene and path.
        IReadOnlyList<object> FindParts(string scene, string path);
        // Why the part cannot be edited now, or null.
        string PartRefusal(object part);
        // Why the part's activity cannot be set, or null: a game-object culler switches it by camera distance and would
        // override a stored setting. The patcher then never sets that part's activity.
        string ActivityRefusal(object part);
        // Why the top scene object or part refuses track following before mutation, or null.
        string FollowingRefusal(object target);
        // Why the placement of the top scene object or part cannot be set, or null: a lake surface at or below it whose water
        // mesh is part of a static batch would stay drawn at its old place while every transform check passes. A
        // placement is then refused before any mutation; activity stays editable.
        string PlacementRefusal(object target);
        PartObservation ObservePart(object part);
        // Sets the part's own activity; its cullers register and release through their own lifecycle.
        void SetPartActive(object part, bool active);
        // Sets the part's placement and synchronises the physics state; everything below the part moves with it.
        void SetPartPlacement(object part, Placement placement);
        // Moves the culling sphere of every culler in the group to its culler, each at the radius the scene gives it,
        // and brings the own culling of moved parts to the plan.
        void RefreshCulling(object group, CullingPlan plan);
        // The corners, in map coordinates, of the renderer, collider, light and storage pile bounds at and below a part,
        // leaving out the named parts and what stands below them. A renderer or collider whose bounds cannot be read, such
        // as a renderer without a mesh on an inactive object, counts as one point at its object. Empty when none of these
        // is there: the object has no presence of its own, which own culling reads from the empty list.
        IReadOnlyList<IReadOnlyList<double>> Presence(object part, IReadOnlyList<object> without);
        // The part's position in map coordinates: own culling places the sphere of a moved part without presence there.
        IReadOnlyList<double> Anchor(object part);
        // Whether the part stands below the object, a top scene object or another part, and still exists.
        bool Below(object part, object above);
        // Whether the object, a top scene object or a part, still exists.
        bool Alive(object handle);
        // Frame and mod-object placement context.
        object FrameAbove(object handle);
        object ModObjectOf(object handle);
        Placement PlacementOf(object handle);
        // Separate-part membership overrides.
        object PartGroup(object part);
        bool IsSeparatePart(object part);
        bool? SeparateAt(object part, Placement inMap, Func<object, bool> held);
        bool? PartMembership(object part);
        void SetPartMembership(object part, bool? separate);
        // Crossbuck shared-path lookup, group-level activity refusal, marker group framing, and whole-move stays.
        IReadOnlyList<CrossbuckPadIdentity> CrossbucksAt(string scene, string path);
        string GroupActivityRefusal(object group);
        object MarkerGroup(object target);
        Placement MarkerParentPlacement(object target);
        IReadOnlyList<object> Stays(object group);
        void SetPlacementKeeping(object group, Placement placement, IReadOnlyList<object> kept);
    }
    // The own placements of parts, by part: a part that a modification gives a placement of its own. The rule that every
    // capability with own placements shares: the recorded placement says where the part stands while the object above it,
    // its frame, stands at its map placement. So a part with its own placement moves with its frame and keeps its
    // placement relative to it, whatever moves the frame and in whatever order the scene patch files and their
    // modifications apply. The frame is the top scene object of a part, the controller of crossing equipment, or the
    // crossing object of a crossbuck. A frame's map placement is where it stood before the patcher moved it; a frame in
    // a mod object counts from that mod object, which stands at the origin. Without an own placement a part moves with
    // the object directly above it. The capabilities of one scene that move a frame or its parts share one instance;
    // each captures the frame's reference (Remember) before it moves the frame.
    public sealed class PartHolds {
        sealed class ByReference : IEqualityComparer<object> {
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object value) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
        }
        // The recorded placement of each held part.
        readonly Dictionary<object, Placement> held = new Dictionary<object, Placement>(new ByReference());
        // The frame of each held part, so a released part's group can let go of the part's own culling.
        readonly Dictionary<object, object> groups = new Dictionary<object, object>(new ByReference());
        // Where each held part stood in the object above it before it was held: the placement the scene gives it.
        readonly Dictionary<object, Placement> authored = new Dictionary<object, Placement>(new ByReference());
        // The held objects that are top scene objects, such as a crossbuck in its crossing object: placed as a group root.
        readonly HashSet<object> tops = new HashSet<object>(new ByReference());
        // The held parts that follow a track: their placement is the map placement the track gives them, which the
        // reconciliation of track following evaluates, so they keep it when their frame moves.
        readonly HashSet<object> followers = new HashSet<object>(new ByReference());
        readonly HashSet<object> separate = new HashSet<object>(new ByReference());
        // The reference placement of each frame, captured before the patcher moved it.
        readonly Dictionary<object, Placement> references = new Dictionary<object, Placement>(new ByReference());
        internal Placement Of(object part) => held.TryGetValue(part, out var placement) ? placement : null;
        internal object GroupOf(object part) => groups.TryGetValue(part, out var group) ? group : null;
        internal Placement AuthoredOf(object part) => authored.TryGetValue(part, out var placement) ? placement : null;
        internal bool Follows(object part) => part != null && followers.Contains(part);
        // placement is recorded in the group frame, or in map coordinates for a separate part or track follower;
        // top marks a top scene object held in its frame.
        internal void Set(object part, Placement placement, object group = null, Placement scene = null, bool top = false, bool separatePart = false) {
            if (placement == null) { held.Remove(part); groups.Remove(part); authored.Remove(part); tops.Remove(part); followers.Remove(part); separate.Remove(part); return; }
            held[part] = new Placement((double[])placement.Position.Clone(), (double[])placement.Rotation.Clone());
            if (group != null) groups[part] = group;
            if (scene != null) authored[part] = scene; else authored.Remove(part);
            if (top) tops.Add(part); else tops.Remove(part);
            if (placement.Following != null) followers.Add(part); else followers.Remove(part);
            if (separatePart) separate.Add(part); else separate.Remove(part);
        }
        static readonly double[] Still = { 0, 0, 0, 1 };
        static Placement Placed(IGroupWorld world, object handle) => world.PlacementOf(handle) ?? world.Observe(handle).Root.Placement;
        // Captures the frame's reference placement, once, before the frame moves.
        internal void Remember(IGroupWorld world, object frame) { if (frame != null) Reference(world, frame); }
        // The placement the frame counts from: its map placement before the patcher moved it. A mod object stands at the
        // origin, and a frame in another frame or in a mod object takes its place there as it stood at its first reading.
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
        // The map placement now of a placement recorded in the frame.
        internal Placement InMap(IGroupWorld world, object frame, Placement recorded) => GroupChecks.Carried(Reference(world, frame), Placed(world, frame), recorded);
        // The recorded placement in the frame of a map placement now.
        internal Placement Recorded(IGroupWorld world, object frame, Placement inMap) => GroupChecks.Carried(Placed(world, frame), Reference(world, frame), inMap);
        // The held parts of the group whose placement differs from the placement the scene gives them.
        // A held part whose scene placement is not known counts as moved.
        internal IReadOnlyList<object> Moved(IGroupWorld world, object group, GroupObservation observed, object except = null) {
            var moved = new List<object>();
            foreach (var pair in Below(world, group)) {
                if (ReferenceEquals(pair.Key, except)) continue;
                var scene = AuthoredOf(pair.Key); var now = GroupChecks.InParent(observed, pair.Key);
                if (scene == null || now == null || !GroupChecks.SamePlacement(scene, now)) moved.Add(pair.Key);
            }
            return moved;
        }
        internal bool Contains(object part) => part != null && held.ContainsKey(part);
        // Drops the holds of parts and the references of frames that no longer exist, such as those of a world that was unloaded.
        internal void Prune(IGroupWorld world) {
            foreach (var gone in held.Keys.Where(part => !world.Alive(part)).ToList()) Set(gone, null);
            foreach (var gone in references.Keys.Where(frame => !world.Alive(frame)).ToList()) references.Remove(gone);
        }
        // The held parts below the object, each after every held part above it, so a part above sets its place first.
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
        // Puts every held part below the object at its own placement in its frame as the frame stands now: outer parts first.
        internal void Reassert(IGroupWorld world, object above) {
            foreach (var pair in Below(world, above)) {
                var placement = followers.Contains(pair.Key) || separate.Contains(pair.Key) ? pair.Value : InMap(world, groups.TryGetValue(pair.Key, out var frame) ? frame : above, pair.Value);
                if (tops.Contains(pair.Key)) world.SetPlacement(pair.Key, placement); else world.SetPartPlacement(pair.Key, placement);
            }
        }
    }
    // The own-placement rule of PartHolds as the part capabilities read and apply a part's placement: the child objects of
    // a group and the existing equipment of a crossing.
    static class OwnPlacement {
        internal const string MembershipUnsupported = "This object does not support a separate part placement";
        internal static Placement Read(IGroupWorld world, PartHolds holds, object target, PartObservation observed) {
            var read = observed.Separate ? observed.Part.Placement : Read(world, holds, target, observed.Group, observed.Part.Placement, observed.ParentPlacement);
            return WithMembership(world, holds, target, read, observed.Separate);
        }
        internal static Placement WithMembership(IGroupWorld world, PartHolds holds, object target, Placement read, bool separate) {
            if (read == null || world?.PartGroup(target) == null) return read;
            return new Placement(read.Position, read.Rotation) { Frame = read.Frame, SeparatePart = separate, AuthoredPart = !holds.Contains(target) };
        }
        internal static void ApplyMembership(IGroupWorld world, object target, Placement desired) {
            if (desired == null || world == null) return;
            var separate = desired.AuthoredPart ? null : desired.SeparatePart;
            if (world.PartMembership(target) != separate) world.SetPartMembership(target, separate);
            if (desired.SeparatePart.HasValue && world.IsSeparatePart(target) != desired.SeparatePart.Value)
                throw new InvalidOperationException("The part's group membership did not verify");
        }
        internal static void CheckMembership(IGroupWorld world, object target, Placement placement) {
            if (placement?.SeparatePart != null && world?.PartGroup(target) == null)
                throw new InvalidPatchDefinitionException(MembershipUnsupported);
        }
        internal static Placement Frame(PartObservation part) => part.ParentPlacement;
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
        // A held part reads its own placement as recorded in its frame; any other part its map placement in the object
        // directly above it (parent), so a removal returns it to its place there.
        internal static Placement Read(IGroupWorld world, PartHolds holds, object target, object frame, Placement inMap, Placement parent) {
            if (inMap == null) return null;
            if (holds.Follows(target)) return inMap;
            if (holds.Contains(target)) return holds.Recorded(world, holds.GroupOf(target) ?? frame, inMap);
            return parent == null ? inMap : new Placement(inMap.Position, inMap.Rotation) { Frame = parent };
        }
        // The map placement a desired placement puts the part at now: a recorded one through its frame as the frame stands
        // now; a placement read in the parent is one already.
        internal static Placement InMap(IGroupWorld world, PartHolds holds, object frame, Placement desired) =>
            desired == null || desired.Frame != null || desired.Following != null || desired.SeparatePart == true ? desired : holds.InMap(world, frame, desired);
    }
    // The checks that the group and part capabilities share.
    static class GroupChecks {
        internal const double PositionTolerance = 0.01, AngleToleranceDegrees = 0.01, RegistrationTolerance = 0.1;
        // Every part keeps its identity and its place in its frame, and, unless a culler switches it, its activity; a part the
        // game animates keeps only its identity and activity. The frame of a part is the nearest part at or above it that
        // framed names; a framed part keeps its map placement, a part below one keeps its place relative to it, and every
        // other part keeps its place relative to the root. skip names a part that the edit changes itself.
        internal static string Layout(GroupObservation expected, GroupObservation current, Func<object, bool> framed, object skip = null, bool groupMove = false) {
            if (!expected.Parts.Select(p => p.Id).SequenceEqual(current.Parts.Select(p => p.Id))) return "the parts of the group changed";
            var index = new Dictionary<object, int>(new Identity());
            for (var i = 0; i < current.Parts.Count; i++) if (current.Parts[i].Handle != null) index[current.Parts[i].Handle] = i;
            for (var i = 0; i < expected.Parts.Count; i++) {
                var a = expected.Parts[i]; var b = current.Parts[i];
                if (skip != null && ReferenceEquals(b.Handle, skip)) continue;
                if (a.Separate != b.Separate) return "the group membership of " + b.Id + " changed";
                var frame = -1;
                if (a.Animated || b.Animated) {
                    if (!a.CullerSwitched && !b.CullerSwitched && a.ActiveSelf != b.ActiveSelf) return "the activity of " + b.Id + " changed";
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
                    return b.Id + (frame == i ? " left its fixed placement" : frame >= 0 ? " left its place below " + current.Parts[frame].Id : " stayed behind");
                if (!a.CullerSwitched && !b.CullerSwitched && a.ActiveSelf != b.ActiveSelf) return "the activity of " + b.Id + " changed";
            }
            return null;
        }
        sealed class Identity : IEqualityComparer<object> {
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object value) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
        }
        // The placement that stands in the frame now as the placement stood in the frame at from: to ∘ from⁻¹ ∘ placement.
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
        // A part's placement in the object directly above it, the top scene object or another part; null for an unknown part.
        internal static Placement InParent(GroupObservation observed, object handle) {
            var part = observed.Parts.FirstOrDefault(p => ReferenceEquals(p.Handle, handle));
            if (part == null) return null;
            var above = part.Parent == null ? null : observed.Parts.FirstOrDefault(p => ReferenceEquals(p.Handle, part.Parent));
            if (above == null) return new Placement(part.RootPosition.ToArray(), part.RootRotation.ToArray());
            var (position, rotation) = Relative(above, part);
            return new Placement(position, rotation);
        }
        // Moved parts and separate branches outside a culler's sphere can need spheres of their own.
        // Leave out a part whose hold is being released.
        internal static CullingPlan Plan(IGroupWorld world, PartHolds holds, object group, object except = null) {
            var observed = world.Observe(group);
            var separate = new HashSet<object>(observed.Parts.Where(p => p.Separate && p.Handle != null).Select(p => p.Handle), new Identity());
            var branches = observed.Parts.Where(p => p.Handle != null && separate.Contains(p.Handle) && !separate.Contains(p.Parent) && !ReferenceEquals(p.Handle, except)).Select(p => p.Handle);
            return CullingPlan.Compute(group, observed, holds.Moved(world, group, observed, except).Concat(branches), world.Presence, world.Anchor);
        }
        // Each live culling sphere stands at its culler with its authored radius or at the part the plan names.
        // A group disabled at its top object holds no sphere.
        internal static string Culling(GroupObservation current, bool active, CullingPlan plan) {
            active |= current.SelectiveActivity;
            foreach (var culler in current.Cullers) {
                if (culler.Radius != null && culler.Authored != null && Math.Abs(culler.Radius.Value - culler.Authored.Value) > PositionTolerance) return "the culling sphere of " + culler.Id + " left the radius the scene gives it";
                foreach (var region in culler.Regions) {
                    var planned = !active ? null : plan?.Regions.FirstOrDefault(r => r.Id == region.Id);
                    if (planned == null) return region.Id + " still has a culling sphere of its own";
                    // A sphere that waits for the game's culler to start is registered at the next update.
                    if (region.Pending) continue;
                    if (region.Centre == null || !Near(region.Centre, planned.Centre, RegistrationTolerance) || region.Radius + PositionTolerance < planned.Radius) return "the own culling sphere " + region.Id + " does not stand at its part";
                }
                if (culler.Registered == null) continue;
                if (!active) return culler.Id + " still has a culling sphere";
                if (!Near(culler.Registered, culler.Expected, RegistrationTolerance)) return "the culling sphere of " + culler.Id + " did not follow the group";
            }
            if (active && plan != null)
                foreach (var planned in plan.Regions)
                    if (!current.Cullers.Any(c => c.Regions.Any(r => r.Id == planned.Id))) return "the moved part has no culling sphere of its own: " + planned.Id;
            return null;
        }
        // Every collider keeps its identity, shape and enabled state, and its physics bounds follow its transform. The
        // separate track-owned scenery beside a rail bridge stays unchanged.
        internal static string Colliders(GroupObservation expected, GroupObservation current) {
            if (expected.SeparateScenery != current.SeparateScenery) return "the separate track-owned scenery beside the bridge changed";
            if (!expected.Colliders.Select(c => c.Id).SequenceEqual(current.Colliders.Select(c => c.Id))) return "the colliders of the group changed";
            for (var i = 0; i < current.Colliders.Count; i++) {
                var a = expected.Colliders[i]; var b = current.Colliders[i];
                if (a.Shape != b.Shape) return "the shape of the collider " + b.Id + " changed";
                if (a.Enabled != b.Enabled) return "the enabled state of the collider " + b.Id + " changed";
                if (!b.BoundsFollow) return "the physics shape of the collider " + b.Id + " does not follow its transform";
            }
            return null;
        }
        // A simple culler on the root switches an enabled group and pauses for a disabled one.
        internal static string RootCuller(GroupObservation current, bool active) =>
            current.SelectiveActivity || current.RootCulling == null || current.RootCulling == active ? null : "the root culler " + (active ? "did not resume" : "still switches the disabled group");
        internal static bool Near(IReadOnlyList<double> a, IReadOnlyList<double> b, double tolerance) {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++) if (Math.Abs(a[i] - b[i]) > tolerance) return false;
            return true;
        }
        internal static bool SameRotation(IReadOnlyList<double> a, IReadOnlyList<double> b) {
            if (a == null || b == null || a.Count != 4 || b.Count != 4) return false;
            double dot = 0, la = 0, lb = 0;
            for (var i = 0; i < 4; i++) { dot += a[i] * b[i]; la += a[i] * a[i]; lb += b[i] * b[i]; }
            if (la <= 0 || lb <= 0) return false;
            return 2 * Math.Acos(Math.Min(1, Math.Abs(dot) / Math.Sqrt(la * lb))) * 180 / Math.PI <= AngleToleranceDegrees;
        }
        internal static bool SamePlacement(Placement a, Placement b) => a != null && b != null && Near(a.Position, b.Position, PositionTolerance) && SameRotation(a.Rotation, b.Rotation);
        internal static void CheckPlacement(Placement placement) {
            var position = placement.Position; var rotation = placement.Rotation;
            if (position == null || rotation == null || position.Length != 3 || rotation.Length != 4) throw new InvalidOperationException("Invalid placement coordinates");
            if (position.Concat(rotation).Any(v => Double.IsNaN(v) || Double.IsInfinity(v) || Math.Abs(v) > Single.MaxValue)) throw new InvalidOperationException("Coordinate exceeds native precision");
            if (Math.Abs(rotation.Sum(x => x * x) - 1) > 0.001) throw new InvalidOperationException("Rotation must be a unit quaternion");
        }
        internal static bool Finite(Placement placement) => placement?.Position != null && !placement.Position.Any(v => Double.IsNaN(v) || Double.IsInfinity(v));
    }
    // Scene objects with child objects: places and enables or disables a top scene object with everything below it. A group move is
    // physical placement only: the activity of the parts stays theirs, and a part with its own placement keeps it relative
    // to the group (PartHolds).
    // The root of a rail bridge construction that carries its construction controller, such as Bryson Bridge 1 and the
    // Almond Bridge, also holds the construction-segment relationship.
    // The original pad key and live pad IDs of one crossbuck at a shared hierarchy path.
    public readonly struct CrossbuckPadIdentity {
        public object Crossbuck { get; }
        public string OriginalId { get; }
        public IReadOnlyList<string> CurrentIds { get; }
        public CrossbuckPadIdentity(object crossbuck, string originalId, params string[] currentIds) {
            Crossbuck = crossbuck; OriginalId = originalId; CurrentIds = currentIds;
        }
    }
    // A top scene object that stands in a frame of its own, a crossbuck in its crossing object (IGroupWorld.FrameAbove),
    // follows the own-placement rule of PartHolds: with a placement of its own it moves with its crossing object and keeps
    // its placement relative to it; without one it keeps its place in the crossing object.
    public sealed class SceneObjects : SceneTargetHandler, IDisposable {
        public const string Structure = "scene-object-v1", ComponentType = "UnityEngine.Transform", RequiredVersion = "0.5.0";
        readonly IGroupWorld world;
        readonly PartHolds holds;
        // The construction controllers on top scene objects; null in a world without them.
        IConstructionSegmentWorld Segments => world as IConstructionSegmentWorld;
        // The scene ground masks of the groups, or null in a world without them.
        readonly GroundMasks masks;
        // The markers below a group whose track sets their place: a group move leaves them where they stand.
        readonly TrackPlacedObjects placed;
        public SceneObjects(IGroupWorld world, Capability capability = Capability.Unchecked, PartHolds holds = null, GroundMasks masks = null, TrackPlacedObjects placed = null) {
            this.world = world ?? throw new ArgumentNullException(nameof(world)); Capability = capability; this.holds = holds ?? new PartHolds(); this.masks = masks; this.placed = placed;
        }
        public override bool SupportsSeparatePart => true;
        public override bool SupportsConstructionSegments => true;
        public override bool AcceptsPadMarkerId => true;
        // The terrain output that follows a ground mask of the group, by the edited top scene object.
        public override DependentOutput Output(object target) => masks?.Output(target) ?? DependentOutput.None;
        public override void RetryOutput(object target) => masks?.RetryOutput(target);
        // The capability ends: the world gives back what its own culling of moved parts took over from the game.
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
            return SceneObjectRules.PadMarkerRefusal(Crossbucks(identity).Count);
        }
        public override void Preflight(object target) {
            var refusal = world.Refusal(target);
            if (refusal == SceneObjectRules.GroupHolderRefusal || refusal == SceneObjectRules.BridgePartIsGrouped) throw new InvalidPatchDefinitionException(refusal);
            if (refusal != null) throw new InvalidOperationException(refusal);
            if (!GroupChecks.Finite(world.Observe(target).Root.Placement)) throw new InvalidOperationException("The group's map coordinates are unavailable");
        }
        // A group has no relationships but the construction segments of a construction controller on its root; a
        // placement the world refuses, such as the move of a lake surface whose water is part of a static batch, is
        // refused here, before any mutation.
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
        // The frame the top scene object stands in, such as a crossbuck's crossing object, or null.
        object FrameOf(object target) => world.FrameAbove(target);
        object PartFrameOf(object target) => world.PartGroup(target) ?? FrameOf(target);
        static Placement PlacementOf(IGroupWorld world, object handle) => world.PlacementOf(handle) ?? world.Observe(handle).Root.Placement;
        public override object Capture(object target) {
            holds.Remember(world, target);
            return new Snapshot { Observed = world.Observe(target), Segments = ConstructionSegmentRule.Read(Segments, target), Held = holds.Of(target), Scene = holds.AuthoredOf(target), Membership = world.PartMembership(target) };
        }
        // A top scene object in a frame reads its own placement as recorded in that frame, and without one its map
        // placement in that frame, so a removal returns it to its place in the frame wherever the frame stands.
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
        // A top scene object in a frame that no longer stands under its identity holds nothing any more.
        public override void Release(object target) {
            world.SetPartMembership(target, null);
            holds.Set(target, null);
        }
        public override bool Unsettled(object target) => false;
        // The map placement a desired placement puts the top scene object at. In a frame, a recorded placement holds the
        // object in its frame and a placement read in the frame lets it go.
        Placement Hold(object target, Placement desired) {
            var frame = desired == null ? null : PartFrameOf(target);
            if (frame == null) return desired;
            if (desired.Frame != null || desired.AuthoredPart) { holds.Set(target, null); return desired; }
            var separate = world.IsSeparatePart(target);
            var scene = holds.Contains(target) ? holds.AuthoredOf(target) : GroupChecks.Carried(PlacementOf(world, frame), Origin, PlacementOf(world, target));
            var inMap = separate ? desired : OwnPlacement.InMap(world, holds, frame, desired);
            holds.Set(target, desired, frame, scene, true, separate);
            return inMap;
        }
        static readonly Placement Origin = new Placement(new double[3], new double[] { 0, 0, 0, 1 });
        // The top scene object's placement applies first; every part with its own placement below it then takes its place in
        // it, and every marker below it whose track sets its place is put back where it stood. Returns those markers with
        // where they stood.
        IReadOnlyList<TrackPlacedObjects.Kept> Place(object target, Placement placement) {
            var kept = placed?.Below(world, target) ?? Array.Empty<TrackPlacedObjects.Kept>();
            world.SetPlacement(target, placement);
            holds.Reassert(world, target);
            TrackPlacedObjects.PutBack(kept);
            return kept;
        }
        // The cullers follow the group, and each moved part outside its culler's sphere keeps a sphere of its own.
        CullingPlan Refresh(object target) {
            var plan = GroupChecks.Plan(world, holds, target);
            world.RefreshCulling(target, plan);
            return plan;
        }
        // The construction segments apply first: the controller then shows the construction's parts by their state, and
        // the layout that every later check compares with is the one after that.
        public override void Apply(object target, ObjectState state) {
            if (state.Placement != null) GroupChecks.CheckPlacement(state.Placement);
            holds.Remember(world, target);
            ConstructionSegmentRule.Apply(Segments, target, state.Segments);
            var segments = ConstructionSegmentRule.Verify(Segments, target, state.Segments);
            if (segments != null) throw new InvalidOperationException("Applied construction segments did not verify: " + segments);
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
            if (!GroupChecks.SamePlacement(after.Root.Placement, placement ?? before.Root.Placement) || after.Root.Active != active) throw new InvalidOperationException("Applied group placement or activity did not verify");
            // Members retain their placement relative to the root. Separate parts and track followers retain their map placement.
            var difference = GroupChecks.Layout(before, after, Fixed(kept), groupMove: true) ?? GroupChecks.Colliders(before, after) ?? GroupChecks.Culling(after, active, plan) ?? GroupChecks.RootCuller(after, active) ?? TrackPlacedObjects.Moved(kept);
            if (difference != null) throw new InvalidOperationException("The group did not move as one: " + difference);
            // The ground masks at and below the root register again where their holders stand now.
            masks?.Follow(target, target, masked);
        }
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
        // The parts that keep their map placement when the top scene object moves: only the markers whose track sets their
        // place. A part with its own placement moves with it too.
        static Func<object, bool> Fixed(IReadOnlyList<TrackPlacedObjects.Kept> kept) => part => kept != null && kept.Any(one => ReferenceEquals(one.Target, part));
        public override string MinimumPatcherVersion(TargetIdentity target) => VersionRequirement.For(target, Structure, ComponentType, RequiredVersion);
    }
    // Parts of scene objects with child objects: places and enables or disables one scene object inside a listed group. A part edit
    // is an ordinary scene-object edit; the top scene object and the other parts keep their placement and activity. The
    // part's own placement is recorded relative to its group and moves with the group when the group moves later
    // (PartHolds); the placement the part has without any modification stays relative to the object above it.
    public sealed class ChildObjects : PartTargetHandler {
        public const string Structure = "child-object-v1", ComponentType = SceneObjects.ComponentType, RequiredVersion = "0.5.0";
        public ChildObjects(IGroupWorld world, PartHolds holds, Capability capability = Capability.Unchecked, GroundMasks masks = null)
            : base(world, holds, capability, masks) { }
        protected override string PartNoun => "part";
        protected override string GroupNoun => "group";
        protected override bool VerifyColliders => true;
        protected override bool CanRefreshOnRelease(object group) => World.Refusal(group) == null;
        public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (identity.Component != ComponentType || (identity.Structure != null && identity.Structure != Structure)) return Array.Empty<object>();
            var found = World.FindParts(identity.Scene, identity.Path) ?? Array.Empty<object>();
            // The group capability owns unstructured targets that used to resolve to a standalone group.
            return identity.Structure != null ? found : found.Where(part => World.PartRefusal(part) != SceneObjectRules.TopObjectRefusal
                && World.Refusal(part) != SceneObjectRules.BridgePartIsGrouped).ToArray();
        }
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
