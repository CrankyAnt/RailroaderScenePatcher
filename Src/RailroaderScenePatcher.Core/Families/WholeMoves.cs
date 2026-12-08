// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
    // Moves non-SceneObject groups (crossings) while keeping Staying objects fixed in map coords and sharing PartHolds culling.
    public sealed class WholeMove {
        readonly IGroupWorld world;
        readonly PartHolds holds;
        readonly MaskFollowing masks;
        public WholeMove(IGroupWorld world, PartHolds holds, GroundMasks masks = null) {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            this.holds = holds ?? throw new ArgumentNullException(nameof(holds));
            this.masks = new MaskFollowing(masks);
        }
        internal DependentOutput Output(object group) => masks.Output(group);
        internal void RetryOutput(object group) => masks.RetryOutput(group);
        internal string Refusal(object group) => world.Refusal(group) ?? world.PlacementRefusal(group);
        internal object Capture(object group) {
            holds.Remember(world, group);
            return world.Observe(group);
        }
        internal Placement PartInMap(object group, Placement recorded) => holds.InMap(world, group, recorded);
        internal Placement RecordPart(object group, Placement inMap) => holds.Recorded(world, group, inMap);
        internal bool At(object group, Placement placement) => GroupChecks.SamePlacement(world.Observe(group).Root.Placement, placement);
        // Topmost staying objects only; descendants move relative to their staying ancestor.
        IReadOnlyList<object> Staying(object group) {
            var named = (world.Stays(group) ?? Array.Empty<object>()).Where(handle => handle != null).ToList();
            return named.Where(handle => !named.Any(other => !ReferenceEquals(other, handle) && world.Below(handle, other))).ToArray();
        }
        void Place(object group, Placement placement, IReadOnlyList<object> staying) {
            world.SetPlacementKeeping(group, placement, staying);
            holds.Reassert(world, group);
        }
        CullingPlan Refresh(object group) {
            var plan = GroupChecks.Plan(world, holds, group);
            world.RefreshCulling(group, plan);
            return plan;
        }
        static GroupPart Part(GroupObservation observation, object handle) =>
            observation.Parts.FirstOrDefault(part => ReferenceEquals(part.Handle, handle));
        // Staying objects and parts with a following placement keep their map placement while the setup moves.
        string Layout(GroupObservation before, GroupObservation after, IReadOnlyList<object> staying) =>
            GroupChecks.Layout(before, after, handle => holds.Follows(handle) || staying.Any(kept => ReferenceEquals(kept, handle)),
                groupMove: true);
        internal void Move(object group, Placement placement) {
            PlacementMath.Check(placement);
            holds.Remember(world, group);
            var before = world.Observe(group);
            if (!GroupChecks.Finite(before.Root.Placement))
                throw new InvalidOperationException("The group's map coordinates are unavailable");
            var staying = Staying(group);
            if (staying.Any(handle => Part(before, handle) == null))
                throw new InvalidOperationException("The patcher couldn't find a part that should stay in place under this group");
            masks.Write(group, () => {
                Place(group, placement, staying);
                var plan = Refresh(group);
                var after = world.Observe(group);
                if (!GroupChecks.SamePlacement(after.Root.Placement, placement))
                    throw new InvalidOperationException("The group's placement didn't match the edit");
                var difference = Layout(before, after, staying) ?? GroupChecks.Culling(after, after.Root.Active != false, plan);
                if (difference != null) throw new InvalidOperationException("The group did not move as one: " + difference);
            });
        }
        // Restore re-places any staying object that drifted away during an interrupted move.
        internal bool Restore(object group, object snapshot) {
            var captured = (GroupObservation)snapshot;
            try {
                var live = world.Observe(group);
                if (!ReferenceEquals(live.Parent, captured.Parent)) return false;
                var staying = Staying(group);
                if (GroupChecks.SamePlacement(live.Root.Placement, captured.Root.Placement) && Layout(captured, live, staying) == null)
                    return true;
                return masks.Restore(group, () => {
                    Place(group, captured.Root.Placement, staying);
                    var placed = world.Observe(group);
                    foreach (var handle in staying) {
                        var was = Part(captured, handle);
                        var now = Part(placed, handle);
                        if (was == null || now == null) return false;
                        var (position, rotation) = GroupChecks.InMap(captured.Root.Placement, was);
                        var (nowPosition, nowRotation) = GroupChecks.InMap(placed.Root.Placement, now);
                        if (!GroupChecks.Near(position, nowPosition, GroupChecks.PositionTolerance)
                            || !GroupChecks.SameRotation(rotation, nowRotation))
                            world.SetPartPlacement(handle, new Placement(position, rotation));
                    }
                    var plan = Refresh(group);
                    var restored = world.Observe(group);
                    return GroupChecks.SamePlacement(restored.Root.Placement, captured.Root.Placement)
                        && Layout(captured, restored, staying) == null
                        && GroupChecks.Culling(restored, restored.Root.Active != false, plan) == null;
                });
            } catch { return false; }
        }
    }
}
