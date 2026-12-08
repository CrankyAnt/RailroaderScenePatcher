// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families {
    // Game-facing seam for scene objects, their parts and frames, with the observations it reports.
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
    public sealed class GroupPart {
        public GroupPart(string id, IEnumerable<double> rootPosition, IEnumerable<double> rootRotation, bool activeSelf,
            bool cullerSwitched, object handle = null, object parent = null, bool animated = false, bool separate = false) {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            RootPosition = rootPosition.ToArray();
            RootRotation = rootRotation.ToArray();
            ActiveSelf = activeSelf;
            CullerSwitched = cullerSwitched;
            Handle = handle;
            Parent = parent;
            Animated = animated;
            Separate = separate;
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
        public GroupCuller(string id, IEnumerable<double> registered, IEnumerable<double> expected, double? radius = null,
            double? serialized = null, object handle = null, IEnumerable<object> listed = null, CullerKind kind = CullerKind.Simple,
            object culler = null, IEnumerable<ObservedRegion> regions = null) {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            Registered = registered?.ToArray();
            Expected = expected.ToArray();
            Radius = radius;
            Serialized = serialized;
            Handle = handle;
            Listed = (listed ?? Enumerable.Empty<object>()).ToArray();
            Kind = kind;
            Culler = culler;
            Regions = (regions ?? Enumerable.Empty<ObservedRegion>()).ToArray();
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
        public GroupObservation(ObjectState root, IEnumerable<GroupPart> parts, IEnumerable<GroupCuller> cullers, object parent,
            bool? rootCulling = null, IEnumerable<ColliderState> colliders = null, string separateScenery = null,
            bool selectiveActivity = false) {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            Parts = parts.ToArray();
            Cullers = cullers.ToArray();
            Parent = parent;
            RootCulling = rootCulling;
            Colliders = (colliders ?? Enumerable.Empty<ColliderState>()).ToArray();
            SeparateScenery = separateScenery;
            SelectiveActivity = selectiveActivity;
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
        public PartObservation(ObjectState part, object group, GroupObservation groupState, object parent, Placement parentPlacement,
            bool separate = false) {
            Part = part ?? throw new ArgumentNullException(nameof(part));
            Group = group ?? throw new ArgumentNullException(nameof(group));
            GroupState = groupState ?? throw new ArgumentNullException(nameof(groupState));
            Parent = parent;
            ParentPlacement = parentPlacement;
            Separate = separate;
        }
        internal bool Separate { get; }
        public Placement ParentPlacement { get; }
        public ObjectState Part { get; }
        public object Group { get; }
        public GroupObservation GroupState { get; }
        public object Parent { get; }
    }
    public readonly struct CrossbuckPadIdentity {
        public object Crossbuck { get; }
        public string OriginalId { get; }
        public IReadOnlyList<string> CurrentIds { get; }
        public CrossbuckPadIdentity(object crossbuck, string originalId, params string[] currentIds) {
            Crossbuck = crossbuck;
            OriginalId = originalId;
            CurrentIds = currentIds;
        }
    }
}
