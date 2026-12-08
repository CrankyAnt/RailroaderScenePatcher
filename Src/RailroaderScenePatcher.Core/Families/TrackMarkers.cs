// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
    // Edits track-marker binding/registration independently of physical object placement.
    public sealed class TrackMarkerScene : MarkerTargetHandler {
        public const string Structure = "track-marker-v1", RequiredVersion = "0.5.0";
        static readonly Placement Origin = new Placement(new double[3], new double[] { 0, 0, 0, 1 });

        readonly TrackPlacedObjects placed;
        IGroupWorld groups;
        PartHolds holds;

        public TrackMarkerScene(ITrackMarkerWorld world, Capability capability, GroundMasks masks = null, TrackPlacedObjects placed = null)
            : base(world, Structure, null, capability, masks) {
            this.placed = placed;
        }

        public override FamilyId FamilyId => FamilyId.TrackMarker;

        // Groups are wired at world load, after early marker checks may run.
        public void UseGroups(IGroupWorld world, PartHolds partHolds) {
            groups = world;
            holds = partHolds;
        }

        internal override object MarkerGroup(object target) => groups?.MarkerGroup(target);
        public override bool SupportsSeparatePart => true;
        object PartGroupOf(object target) => groups?.PartGroup(target) ?? MarkerGroup(target);

        public override Placement FramePlacement(object target) =>
            PartGroupOf(target) == null ? null : groups.MarkerParentPlacement(target);

        public override Placement Recorded(object target, Placement inMap) {
            var group = PartGroupOf(target);
            return group == null ? inMap : OwnPlacement.Recorded(groups, holds, target, group, inMap, groups.IsSeparatePart(target));
        }

        public override Placement InMap(object target, Placement recorded) {
            var group = recorded?.SeparatePart == false ? PartGroupOf(target) : MarkerGroup(target);
            return group == null || placed?.Contains(target) == true ? recorded : OwnPlacement.InMap(groups, holds, group, recorded);
        }

        public override void CheckRelationships(object target, ObjectState state) {
            base.CheckRelationships(target, state);
            OwnPlacement.CheckMembership(groups, target, state?.Placement);
        }

        internal override void CheckEarlyRelationships(
            object target, ObjectState state, IReadOnlyDictionary<object, string> priorRenames) =>
            Relationship.CheckRelationships(target, state, priorRenames);

        sealed class Taken {
            internal object Inner, Group;
            internal bool Placed;
            internal Placement Held, Serialized;
            internal bool? Membership;
        }

        public override object Capture(object target) => new Taken {
            Inner = Relationship.Capture(target), Placed = placed?.Contains(target) == true, Group = holds?.GroupOf(target),
            Held = holds?.Of(target), Serialized = holds?.SerializedOf(target), Membership = groups?.PartMembership(target)
        };

        public override ObjectState Read(object target) {
            var state = Relationship.Read(target);
            var group = MarkerGroup(target);
            if (placed?.Contains(target) == true) return state;
            var placement = group == null ? state.Placement
                : OwnPlacement.Read(groups, holds, target, group, state.Placement, groups.MarkerParentPlacement(target));
            return state.At(OwnPlacement.WithMembership(groups, holds, target, placement, groups?.IsSeparatePart(target) == true));
        }

        public override void Apply(object target, ObjectState state) {
            var desired = state.Placement;
            OwnPlacement.ApplyMembership(groups, target, desired);
            var group = desired == null ? null : PartGroupOf(target);
            var separate = groups?.IsSeparatePart(target) == true;
            Placement serialized = null;
            // A marker without a parent has no frame to carry it, so it is placed in map coordinates.
            var unframed = group != null && desired.Frame == null && desired.Following == null && !desired.SerializedPart;
            var parent = unframed && holds != null ? groups.MarkerParentPlacement(target) : null;
            if (parent != null) {
                serialized = holds.SerializedOf(target) ?? GroupChecks.Carried(parent, Origin, groups.PlacementOf(target));
                if (!separate) state = state.At(OwnPlacement.InMap(groups, holds, group, desired));
            }
            Masks.Write(target, () => Relationship.Apply(target, state));
            if (desired == null) return;
            holds?.Set(target, serialized == null ? null : desired, group, serialized, separatePart: separate);
            placed?.Set(target, World, desired.Following != null);
        }

        public override void ApplyFollowUpdate(object target, ObjectState state) {
            base.ApplyFollowUpdate(target, state);
            placed?.Set(target, World, state?.Placement?.Following != null);
        }

        public override bool Restore(object target, object snapshot) {
            var taken = (Taken)snapshot;
            groups?.SetPartMembership(target, taken.Membership);
            var restored = Masks.Restore(target, () => Relationship.Restore(target, taken.Inner));
            holds?.Set(target, taken.Held, taken.Group, taken.Serialized, separatePart: groups?.IsSeparatePart(target) == true);
            placed?.Set(target, World, taken.Placed);
            return restored;
        }

        public override void Release(object target) {
            groups?.SetPartMembership(target, null);
            holds?.Set(target, null);
            placed?.Set(target, World, false);
        }
    }
}
