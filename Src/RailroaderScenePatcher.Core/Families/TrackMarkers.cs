// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core {
    // Repairs, replaces and detaches the location relationship of a Generic track marker together with its graph
    // registration, and places or enables the marker object. A relationship edit never moves the object:
    // placement stays a separate, independently set value.
    public sealed class TrackMarkerScene : MarkerTargetHandler {
        public const string Structure = "track-marker-v1", RequiredVersion = "0.5.0";
        static readonly Placement Origin = new Placement(new double[3], new double[] { 0, 0, 0, 1 });

        readonly TrackPlacedObjects placed;
        ITrackMarkerGroupWorld groups;
        PartHolds holds;

        public TrackMarkerScene(ITrackMarkerWorld world, Capability capability, GroundMasks masks = null, TrackPlacedObjects placed = null)
            : base(world, Structure, null, capability, masks) {
            this.placed = placed;
        }

        protected override string ComponentType => "Track.TrackMarker";
        protected override string StructureId => Structure;
        protected override string MinimumVersion => RequiredVersion;

        // Groups are prepared at world load. Early marker checks can run before the group world exists.
        public void UseGroups(ITrackMarkerGroupWorld world, PartHolds partHolds) {
            groups = world;
            holds = partHolds;
        }

        internal object GroupOf(object target) => groups?.MarkerGroup(target);
        internal override object MarkerGroup(object target) => GroupOf(target);
        public override bool SupportsSeparatePart => true;
        IPartMembershipWorld Membership => groups as IPartMembershipWorld;
        object PartGroupOf(object target) => Membership?.PartGroup(target) ?? GroupOf(target);

        public override Placement FramePlacement(object target) => PartGroupOf(target) == null ? null : groups.MarkerParentPlacement(target);

        public override Placement Recorded(object target, Placement inMap) {
            var group = PartGroupOf(target);
            return group == null ? inMap : OwnPlacement.Recorded(groups, holds, target, group, inMap, Membership?.IsSeparatePart(target) == true);
        }

        public override Placement InMap(object target, Placement recorded) {
            var group = recorded?.SeparatePart == false ? PartGroupOf(target) : GroupOf(target);
            return group == null || placed?.Contains(target) == true ? recorded : OwnPlacement.InMap(groups, holds, group, recorded);
        }

        public override void CheckRelationships(object target, ObjectState state) {
            base.CheckRelationships(target, state);
            OwnPlacement.CheckMembership(groups, target, state?.Placement);
        }

        internal override void CheckEarlyRelationships(object target, ObjectState state, IReadOnlyDictionary<object, string> priorRenames) =>
            Relationship.CheckRelationships(target, state, priorRenames);

        sealed class Taken { internal object Inner, Group; internal bool Placed; internal Placement Held, Authored; internal bool? Membership; }

        public override object Capture(object target) => new Taken {
            Inner = Relationship.Capture(target), Placed = placed?.Contains(target) == true,
            Group = holds?.GroupOf(target), Held = holds?.Of(target), Authored = holds?.AuthoredOf(target), Membership = Membership?.PartMembership(target)
        };

        public override ObjectState Read(object target) {
            var state = Relationship.Read(target);
            var group = GroupOf(target);
            if (placed?.Contains(target) == true) return state;
            var placement = group == null ? state.Placement : OwnPlacement.Read(groups, holds, target, group, state.Placement, groups.MarkerParentPlacement(target));
            return state.At(OwnPlacement.WithMembership(groups, holds, target, placement, Membership?.IsSeparatePart(target) == true));
        }

        public override void Apply(object target, ObjectState state) {
            var desired = state.Placement;
            OwnPlacement.ApplyMembership(groups, target, desired);
            var group = desired == null ? null : PartGroupOf(target);
            var separate = Membership?.IsSeparatePart(target) == true;
            Placement authored = null;
            if (group != null && desired.Frame == null && desired.Following == null && !desired.AuthoredPart) {
                var parent = groups.MarkerParentPlacement(target);
                authored = holds.AuthoredOf(target) ?? GroupChecks.Carried(parent, Origin, groups.PlacementOf(target));
                if (!separate) state = state.At(OwnPlacement.InMap(groups, holds, group, desired));
            }
            Masks.Write(target, () => Relationship.Apply(target, state));
            if (desired == null) return;
            holds?.Set(target, authored == null ? null : desired, group, authored, separatePart: separate);
            placed?.Set(target, World, desired.Following != null);
        }

        public override void ApplyFollowUpdate(object target, ObjectState state) {
            base.ApplyFollowUpdate(target, state);
            placed?.Set(target, World, state?.Placement?.Following != null);
        }

        public override bool Restore(object target, object snapshot) {
            var taken = (Taken)snapshot;
            Membership?.SetPartMembership(target, taken.Membership);
            var restored = Masks.Restore(target, () => Relationship.Restore(target, taken.Inner));
            holds?.Set(target, taken.Held, taken.Group, taken.Authored, separatePart: Membership?.IsSeparatePart(target) == true);
            placed?.Set(target, World, taken.Placed);
            return restored;
        }

        public override void Release(object target) {
            Membership?.SetPartMembership(target, null);
            holds?.Set(target, null);
            placed?.Set(target, World, false);
        }
    }
}
