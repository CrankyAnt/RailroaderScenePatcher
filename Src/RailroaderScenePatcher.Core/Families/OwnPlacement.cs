// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families {
    // A part's own placement: how it reads, records and returns to the map, and its membership of its group.
    static class OwnPlacement {
        internal const string MembershipUnsupported = "This part can't have a placement separate from its group";
        internal static Placement Read(IGroupWorld world, PartHolds holds, object target, PartObservation observed) {
            var read = observed.Separate
                ? observed.Part.Placement
                : Read(world, holds, target, observed.Group, observed.Part.Placement, observed.ParentPlacement);
            return WithMembership(world, holds, target, read, observed.Separate);
        }
        internal static Placement WithMembership(IGroupWorld world, PartHolds holds, object target, Placement read, bool separate) {
            if (read == null || world?.PartGroup(target) == null) return read;
            return new Placement(read.Position, read.Rotation) {
                Frame = read.Frame, SeparatePart = separate, SerializedPart = !holds.Contains(target)
            };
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
        // Evaluates SeparateAt against inMap so placements moved out of culler range auto-promote to separatePart.
        internal static Placement Recorded(IGroupWorld world, PartHolds holds, object target, object group, Placement inMap,
            bool separate) {
            if (inMap == null) return null;
            var membership = world.SeparateAt(target, inMap, holds.Contains);
            var recorded = (membership ?? separate) ? inMap : holds.Recorded(world, group, inMap);
            if (!membership.HasValue) return recorded;
            return new Placement(recorded.Position, recorded.Rotation) { SeparatePart = membership };
        }
        internal static Placement Recorded(IGroupWorld world, PartHolds holds, object target, Placement inMap) {
            if (inMap == null) return null;
            var part = world.ObservePart(target);
            return Recorded(world, holds, target, part.Group, inMap, part.Separate);
        }
        internal static Placement Current(IGroupWorld world, PartHolds holds, object target, Placement recorded) {
            if (recorded == null || recorded.Frame != null || holds.Follows(target)) return recorded;
            return InGroup(world, holds, world.ObservePart(target), recorded);
        }
        internal static Placement InGroup(IGroupWorld world, PartHolds holds, PartObservation part, Placement recorded) =>
            (recorded?.SeparatePart ?? part.Separate) ? recorded : InMap(world, holds, part.Group, recorded);
        // Unheld parts read map placement with parent Frame so removal returns them to their parent-relative spot.
        internal static Placement Read(IGroupWorld world, PartHolds holds, object target, object frame, Placement inMap, Placement parent) {
            if (inMap == null) return null;
            if (holds.Follows(target)) return inMap;
            if (holds.Contains(target)) return holds.Recorded(world, holds.GroupOf(target) ?? frame, inMap);
            return parent == null ? inMap : new Placement(inMap.Position, inMap.Rotation) { Frame = parent };
        }
        internal static Placement InMap(IGroupWorld world, PartHolds holds, object frame, Placement desired) {
            if (desired == null || desired.Frame != null || desired.Following != null || desired.SeparatePart == true) return desired;
            return holds.InMap(world, frame, desired);
        }
    }
}
