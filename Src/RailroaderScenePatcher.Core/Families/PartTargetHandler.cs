// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
    /// <summary>
    /// Shared lifecycle, own-placement, culling refresh, and verification base for part handlers
    /// (child objects of a group and existing crossing masts or bells).
    /// </summary>
    public abstract class PartTargetHandler : SceneTargetHandler {
        protected readonly IGroupWorld World;
        protected readonly PartHolds Holds;
        readonly GroundMasks masks;

        protected PartTargetHandler(IGroupWorld world, PartHolds holds, Capability capability = Capability.Unchecked,
            GroundMasks masks = null) {
            World = world ?? throw new ArgumentNullException(nameof(world));
            Holds = holds ?? throw new ArgumentNullException(nameof(holds));
            Capability = capability;
            this.masks = masks;
        }

        protected abstract string PartNoun { get; }
        protected abstract string GroupNoun { get; }
        protected virtual bool VerifyColliders => false;
        protected virtual bool CanRefreshOnRelease(object group) => true;
        protected virtual bool HasSerializedLocation(object target) => true;

        public override bool SupportsSeparatePart => true;
        public override DependentOutput Output(object target) => masks?.Output(target) ?? DependentOutput.None;
        public override void RetryOutput(object target) => masks?.RetryOutput(target);
        public override IEnumerable<string> MapIds => World.MapIds;
        public override Capability Capability { get; }

        public override void Preflight(object target) {
            var refusal = World.PartRefusal(target);
            if (refusal != null) throw new InvalidOperationException(refusal);
            var observed = World.ObservePart(target);
            if (!GroupChecks.Finite(observed.Part.Placement) || !GroupChecks.Finite(observed.GroupState.Root.Placement))
                throw new InvalidOperationException($"Map coordinates are unavailable for the {PartNoun} or its {GroupNoun}");
        }

        public override ObjectState Read(object target) {
            var observed = World.ObservePart(target);
            var placement = OwnPlacement.Read(World, Holds, target, observed);
            return new ObjectState(placement, World.ActivityRefusal(target) != null ? null : observed.Part.Active);
        }

        public override Placement FramePlacement(object target) => World.ObservePart(target).ParentPlacement;
        public override Placement Recorded(object target, Placement inMap) => OwnPlacement.Recorded(World, Holds, target, inMap);
        public override Placement InMap(object target, Placement recorded) => OwnPlacement.Current(World, Holds, target, recorded);

        sealed class Snapshot {
            internal PartObservation Observed;
            internal Placement Held;
            internal Placement Scene;
            internal bool? Membership;
        }

        public override object Capture(object target) => new Snapshot {
            Observed = World.ObservePart(target),
            Held = Holds.Of(target),
            Scene = Holds.SerializedOf(target),
            Membership = World.PartMembership(target)
        };

        void Place(object target, PartObservation observed, Placement placement, Placement held, Placement scene) {
            Holds.Set(target, held, observed.Group, scene, separatePart: observed.Separate);
            World.SetPartPlacement(target, placement);
            Holds.Reassert(World, target);
        }

        CullingPlan Refresh(object group, object except = null) {
            var plan = GroupChecks.Plan(World, Holds, group, except);
            World.RefreshCulling(group, plan);
            return plan;
        }

        public override void Apply(object target, ObjectState state) {
            var desired = state.Placement;
            if (desired != null) PlacementMath.Check(desired);
            OwnPlacement.ApplyMembership(World, target, desired);
            var before = World.ObservePart(target);
            var masked = masks?.Observe(before.Group);
            var switched = World.ActivityRefusal(target) != null;
            var active = state.Active ?? before.Part.Active ?? true;
            if (!switched && active && before.Part.Active != true) World.SetPartActive(target, true);
            var inMap = OwnPlacement.InGroup(World, Holds, before, desired);
            if (desired != null) {
                var serialized = !HasSerializedLocation(target) ? null
                    : Holds.Contains(target) ? Holds.SerializedOf(target)
                    : GroupChecks.InParent(before.GroupState, target);
                Place(target, before, inMap, desired.Frame == null && !desired.SerializedPart ? desired : null, serialized);
            }
            if (!switched && !active && before.Part.Active != false) World.SetPartActive(target, false);
            Verify(target, before, inMap ?? before.Part.Placement, switched ? (bool?)null : active, Refresh(before.Group));
            masks?.Follow(target, before.Group, masked);
        }

        void Verify(object target, PartObservation before, Placement placement, bool? active, CullingPlan plan) {
            var after = World.ObservePart(target);
            if (!GroupChecks.SamePlacement(after.Part.Placement, placement) || (active != null && after.Part.Active != active))
                throw new InvalidOperationException($"{PartNoun} placement or activity didn't match the edit");
            var group = before.GroupState.Root;
            var now = after.GroupState.Root;
            var groupKept = ReferenceEquals(after.Group, before.Group) && GroupChecks.SamePlacement(now.Placement, group.Placement)
                && now.Active == group.Active;
            if (!groupKept) throw new InvalidOperationException($"Editing {PartNoun} changed its {GroupNoun}");
            Func<object, bool> framed = h => ReferenceEquals(h, target) || Holds.Contains(h);
            var difference = GroupChecks.Layout(before.GroupState, after.GroupState, framed, target)
                ?? (VerifyColliders ? GroupChecks.Colliders(before.GroupState, after.GroupState) : null)
                ?? GroupChecks.Culling(after.GroupState, now.Active != false, plan);
            if (difference != null) throw new InvalidOperationException($"Editing {PartNoun} affected other state: {difference}");
        }

        public override bool Restore(object target, object snapshot) {
            var captured = (Snapshot)snapshot;
            try {
                var observed = captured.Observed;
                var current = World.ObservePart(target);
                if (!ReferenceEquals(current.Parent, observed.Parent) || !ReferenceEquals(current.Group, observed.Group)) return false;
                World.SetPartMembership(target, captured.Membership);
                var part = observed.Part;
                var masked = masks?.Observe(observed.Group);
                var switched = World.ActivityRefusal(target) != null;
                if (!switched && part.Active == true) World.SetPartActive(target, true);
                if (part.Placement != null) Place(target, observed, part.Placement, captured.Held, captured.Scene);
                if (!switched && part.Active == false) World.SetPartActive(target, false);
                Verify(target, observed, part.Placement, switched ? (bool?)null : part.Active != false, Refresh(observed.Group));
                masks?.Follow(target, observed.Group, masked);
                return true;
            } catch { return false; }
        }

        public override void Release(object target) {
            var group = Holds.GroupOf(target);
            if (group != null && World.Alive(group) && CanRefreshOnRelease(group)) Refresh(group, target);
            World.SetPartMembership(target, null);
            Holds.Set(target, null);
        }

        public override bool Unsettled(object target) => false;
    }
}
