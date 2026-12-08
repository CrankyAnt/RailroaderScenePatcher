// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
    // What must hold for a group after an edit: its layout, culling and colliders, and the frame math they are measured in.
    static class GroupChecks {
        internal const double PositionTolerance = 0.01, AngleToleranceDegrees = 0.01, RegistrationTolerance = 0.1;
        // An object belongs to its group's move, middle and frame only when nothing between it and the group's top object
        // is a separate part: whatever lies under a separate part moves with that part, even where its own reading,
        // taken before the part left the group range, still says it is in range. chain holds each object's own
        // reading from the object up to the top object (excluded): true separate, false in the group, null none.
        internal static bool SeparateFromGroup(IEnumerable<bool?> chain) => chain != null && chain.Any(separate => separate == true);

        // Frames resolve to nearest framed ancestor; separate parts keep map placement on group moves.
        internal static string Layout(GroupObservation expected, GroupObservation current, Func<object, bool> framed, object skip = null,
            bool groupMove = false) {
            if (!expected.Parts.Select(p => p.Id).SequenceEqual(current.Parts.Select(p => p.Id))) return "group parts changed";
            var index = new Dictionary<object, int>(ByIdentity.Instance);
            for (var i = 0; i < current.Parts.Count; i++) if (current.Parts[i].Handle != null) index[current.Parts[i].Handle] = i;
            for (var i = 0; i < expected.Parts.Count; i++) {
                var a = expected.Parts[i];
                var b = current.Parts[i];
                if (skip != null && ReferenceEquals(b.Handle, skip)) continue;
                if (a.Separate != b.Separate) return $"{b.Id} group membership changed";
                if (!a.Animated && !b.Animated) {
                    var frame = FrameIndex(current, index, i, framed, groupMove);
                    var inMap = frame == i || groupMove && b.Separate && frame == -1;
                    var (wasPosition, wasRotation) = Pose(expected, i, frame, inMap);
                    var (nowPosition, nowRotation) = Pose(current, i, frame, inMap);
                    if (!Near(wasPosition, nowPosition, PositionTolerance) || !SameRotation(wasRotation, nowRotation))
                        return Moved(current, i, frame);
                }
                if (!a.CullerSwitched && !b.CullerSwitched && a.ActiveSelf != b.ActiveSelf) return $"{b.Id} activity changed";
            }
            return null;
        }
        // The nearest framed part at or above part i, or -1; a group move stops where group membership changes.
        static int FrameIndex(GroupObservation current, Dictionary<object, int> index, int i, Func<object, bool> framed, bool groupMove) {
            var at = i;
            while (at >= 0) {
                var part = current.Parts[at];
                if (groupMove && part.Separate != current.Parts[i].Separate) return -1;
                if (part.Handle != null && framed(part.Handle)) return at;
                at = part.Parent != null && index.TryGetValue(part.Parent, out var up) ? up : -1;
            }
            return -1;
        }
        static (double[], double[]) Pose(GroupObservation observation, int i, int frame, bool inMap) {
            var part = observation.Parts[i];
            if (inMap) return InMap(observation.Root.Placement, part);
            if (frame >= 0) return Relative(observation.Parts[frame], part);
            return (part.RootPosition.ToArray(), part.RootRotation.ToArray());
        }
        static string Moved(GroupObservation current, int i, int frame) {
            var id = current.Parts[i].Id;
            if (frame == i) return $"{id} left fixed placement";
            return frame >= 0 ? $"{id} moved relative to {current.Parts[frame].Id}" : $"{id} stayed behind";
        }

        // Frame transport: to * from^-1 * placement.
        internal static Placement Carried(Placement from, Placement to, Placement placement) {
            var inverse = QuaternionMath.Conjugate(QuaternionMath.Normalize(from.Rotation));
            var local = QuaternionMath.Rotate(inverse, Difference(placement.Position, from.Position));
            var turn = QuaternionMath.Normalize(to.Rotation);
            var moved = QuaternionMath.Rotate(turn, local);
            var rotation = QuaternionMath.Normalize(QuaternionMath.Multiply(turn, QuaternionMath.Multiply(inverse, placement.Rotation)));
            return new Placement(Sum(to.Position, moved), rotation);
        }
        internal static (double[], double[]) InMap(Placement root, GroupPart part) {
            var turn = QuaternionMath.Normalize(root.Rotation);
            var offset = QuaternionMath.Rotate(turn, part.RootPosition);
            return (Sum(root.Position, offset), QuaternionMath.Multiply(turn, part.RootRotation));
        }
        static (double[], double[]) Relative(GroupPart frame, GroupPart part) {
            var inverse = QuaternionMath.Conjugate(QuaternionMath.Normalize(frame.RootRotation));
            var offset = Difference(part.RootPosition, frame.RootPosition);
            return (QuaternionMath.Rotate(inverse, offset), QuaternionMath.Multiply(inverse, part.RootRotation));
        }
        static double[] Difference(IReadOnlyList<double> a, IReadOnlyList<double> b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
        static double[] Sum(IReadOnlyList<double> a, IReadOnlyList<double> b) => new[] { a[0] + b[0], a[1] + b[1], a[2] + b[2] };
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
            var separateParts = observed.Parts
                .Where(p => p.Separate && p.Handle != null)
                .Select(p => p.Handle);
            var separate = new HashSet<object>(separateParts, ByIdentity.Instance);
            var branches = observed.Parts
                .Where(p => p.Handle != null && separate.Contains(p.Handle) && !separate.Contains(p.Parent))
                .Where(p => !ReferenceEquals(p.Handle, except))
                .Select(p => p.Handle);
            var moved = holds.Moved(world, group, observed, except).Concat(branches);
            return CullingPlan.Compute(group, observed, moved, world.Presence, world.Anchor);
        }
        // Verifies serialized radii, group sphere positions, and own culling spheres for moved/separate parts.
        internal static string Culling(GroupObservation current, bool active, CullingPlan plan) {
            active |= current.SelectiveActivity;
            foreach (var culler in current.Cullers) {
                var radiusChanged = culler.Radius != null && culler.Serialized != null
                    && Math.Abs(culler.Radius.Value - culler.Serialized.Value) > PositionTolerance;
                if (radiusChanged) return $"{culler.Id} culling radius changed";
                foreach (var region in culler.Regions) {
                    var planned = !active ? null : plan?.Regions.FirstOrDefault(r => r.Id == region.Id);
                    if (planned == null) return $"{region.Id} still has own culling sphere";
                    // Pending spheres register on the game's next update.
                    if (region.Pending) continue;
                    var misplaced = region.Centre == null || !Near(region.Centre, planned.Centre, RegistrationTolerance);
                    if (misplaced || region.Radius + PositionTolerance < planned.Radius) return $"own culling sphere {region.Id} mismatch";
                }
                if (culler.Registered == null) continue;
                if (!active) return $"{culler.Id} still has culling sphere";
                if (!Near(culler.Registered, culler.Expected, RegistrationTolerance)) return $"{culler.Id} culling sphere did not follow";
            }
            if (active && plan != null)
                foreach (var planned in plan.Regions)
                    if (!current.Cullers.Any(c => c.Regions.Any(r => r.Id == planned.Id)))
                        return $"missing own culling sphere: {planned.Id}";
            return null;
        }
        // Verifies collider identities, shapes, enabled flags, physics bounds sync, and untouched separate scenery.
        internal static string Colliders(GroupObservation expected, GroupObservation current) {
            if (expected.SeparateScenery != current.SeparateScenery) return "separate track scenery changed";
            if (!expected.Colliders.Select(c => c.Id).SequenceEqual(current.Colliders.Select(c => c.Id))) return "group colliders changed";
            for (var i = 0; i < current.Colliders.Count; i++) {
                var a = expected.Colliders[i];
                var b = current.Colliders[i];
                if (a.Shape != b.Shape) return $"collider {b.Id} shape changed";
                if (a.Enabled != b.Enabled) return $"collider {b.Id} enabled state changed";
                if (!b.BoundsFollow) return $"collider {b.Id} physics bounds don't match its position and shape";
            }
            return null;
        }
        internal static string RootCuller(GroupObservation current, bool active) {
            if (current.SelectiveActivity || current.RootCulling == null || current.RootCulling == active) return null;
            return active ? "root culler did not resume" : "root culler still switches disabled group";
        }
        internal static bool Near(IReadOnlyList<double> a, IReadOnlyList<double> b, double tolerance) =>
            PlacementMath.Near(a, b, tolerance);
        internal static bool SameRotation(IReadOnlyList<double> a, IReadOnlyList<double> b) =>
            PlacementMath.SameRotation(a, b, AngleToleranceDegrees);
        internal static bool SamePlacement(Placement a, Placement b) =>
            PlacementMath.SamePlacement(a, b, PositionTolerance, AngleToleranceDegrees);
        internal static bool Finite(Placement placement) => PlacementMath.IsFinitePosition(placement);
    }
}
