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
    public sealed class SceneObjects : SceneTargetHandler, IDisposable {
        public const string Structure = "scene-object-v1", ComponentType = "UnityEngine.Transform", RequiredVersion = "0.5.0";
        static readonly Placement Origin = new Placement(new double[3], new double[] { 0, 0, 0, 1 });
        readonly IGroupWorld world;
        readonly PartHolds holds;
        IConstructionSegmentWorld Segments => world as IConstructionSegmentWorld;
        readonly GroundMasks masks;
        // Markers below the group whose track sets their place stay fixed during group moves.
        readonly TrackPlacedObjects placed;
        public SceneObjects(IGroupWorld world, Capability capability = Capability.Unchecked, PartHolds holds = null,
            GroundMasks masks = null, TrackPlacedObjects placed = null) {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            Capability = capability;
            this.holds = holds ?? new PartHolds();
            this.masks = masks;
            this.placed = placed;
        }
        public override bool SupportsSeparatePart => true;
        public override bool SupportsConstructionSegments => true;
        public override bool AcceptsPadMarkerId => true;
        public override DependentOutput Output(object target) => masks?.Output(target) ?? DependentOutput.None;
        public override void RetryOutput(object target) => masks?.RetryOutput(target);
        public void Dispose() => (world as IDisposable)?.Dispose();
        public override IEnumerable<string> MapIds => world.MapIds;
        public override Capability Capability { get; }
        public override FamilyId FamilyId => FamilyId.SceneObject;
        public override string MinimumPatcherVersion(TargetIdentity target) =>
            VersionRequirement.For(target, Structure, ComponentType, RequiredVersion);
        static bool Identifies(TargetIdentity identity) =>
            identity.Component == ComponentType && (identity.Structure == null || identity.Structure == Structure);

        public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (!Identifies(identity)) return Array.Empty<object>();
            if (identity.PadMarkerId == null) return world.Find(identity.Scene, identity.Path) ?? Array.Empty<object>();
            // Existing targets keep their original mapping even when a replacement ID reuses a released ID.
            var crossbucks = Crossbucks(identity);
            if (crossbucks.Count < 2) return Array.Empty<object>();
            var original = crossbucks.Where(pad => pad.OriginalId == identity.PadMarkerId).Select(pad => pad.Crossbuck).ToArray();
            if (original.Length != 0) return original;
            return crossbucks
                .Where(pad => pad.CurrentIds.Contains(identity.PadMarkerId, StringComparer.Ordinal))
                .Select(pad => pad.Crossbuck)
                .ToArray();
        }
        IReadOnlyList<CrossbuckPadIdentity> Crossbucks(TargetIdentity identity) =>
            world.CrossbucksAt(identity.Scene, identity.Path) ?? Array.Empty<CrossbuckPadIdentity>();
        public override string PadMarkerRefusal(TargetIdentity identity) {
            if (identity.PadMarkerId == null) return null;
            if (!Identifies(identity)) return TargetIdentity.PadMarkerNotAccepted;
            return CrossbuckIdentity.PadMarkerRefusal(Crossbucks(identity).Count);
        }

        // Converts group-holder and grouped-bridge exclusions to InvalidPatchDefinitionException for definition-level reporting.
        public override void Preflight(object target) {
            var refusal = world.Refusal(target);
            if (refusal == SceneObjectRefusals.GroupHolderRefusal || refusal == SceneObjectRefusals.BridgePartIsGrouped)
                throw new InvalidPatchDefinitionException(refusal);
            if (refusal != null) throw new InvalidOperationException(refusal);
            if (!GroupChecks.Finite(world.Observe(target).Root.Placement))
                throw new InvalidOperationException("The group's map coordinates are unavailable");
        }
        // Validates membership, construction segments, and group-level activity/placement/disable refusals before mutating.
        public override void CheckRelationships(object target, ObjectState state) {
            OwnPlacement.CheckMembership(world, target, state?.Placement);
            ConstructionSegmentRule.Check(Segments, target, state?.Segments);
            if (state?.Marker != null) throw new InvalidOperationException("This object has no supported track-marker relationship.");
            if (state?.Coverage != null)
                throw new InvalidOperationException("This object has no supported crossing-coverage relationship.");
            if (state?.Starter != null) throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
            CheckRefusals(world, target, state, world.GroupActivityRefusal);
        }
        // The game's refusals of a scene object or part edit; activityRefusal is the one for the target's kind.
        internal static void CheckRefusals(IGroupWorld world, object target, ObjectState state, Func<object, string> activityRefusal) {
            if (state?.Placement?.Following != null && world.FollowingRefusal(target) is string following)
                throw new InvalidOperationException(following);
            var refusal = (state?.Active == null ? null : activityRefusal(target))
                ?? (state?.Placement == null ? null : world.PlacementRefusal(target))
                ?? (state?.Active == false ? world.DisableRefusal(target) : null);
            if (refusal != null) throw new InvalidOperationException(refusal);
        }

        sealed class Snapshot {
            internal GroupObservation Observed;
            internal ConstructionSegments Segments;
            internal Placement Held, Scene;
            internal bool? Membership;
        }
        object FrameOf(object target) => world.FrameAbove(target);
        object PartFrameOf(object target) => world.PartGroup(target) ?? FrameOf(target);
        public override object Capture(object target) {
            holds.Remember(world, target);
            return new Snapshot {
                Observed = world.Observe(target),
                Segments = ConstructionSegmentRule.Read(Segments, target),
                Held = holds.Of(target),
                Scene = holds.SerializedOf(target),
                Membership = world.PartMembership(target)
            };
        }
        // Framed root objects read frame-relative when held, or map-coords with Frame when unheld so removal restores them.
        public override ObjectState Read(object target) {
            holds.Remember(world, target);
            var root = world.Observe(target).Root;
            var frame = FrameOf(target);
            var placement = root.Placement;
            if (frame != null && placement != null && !holds.Follows(target))
                placement = holds.Contains(target)
                    ? holds.Recorded(world, frame, placement)
                    : new Placement(placement.Position, placement.Rotation) { Frame = PartHolds.PlacementOf(world, frame) };
            placement = OwnPlacement.WithMembership(world, holds, target, placement, world.IsSeparatePart(target));
            return new ObjectState(placement, root.Active).WithSegments(ConstructionSegmentRule.Read(Segments, target));
        }
        public override Placement FramePlacement(object target) {
            var frame = PartFrameOf(target);
            return frame == null ? null : PartHolds.PlacementOf(world, frame);
        }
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
            if (desired.Frame != null || desired.SerializedPart) {
                holds.Set(target, null);
                return desired;
            }
            var separate = world.IsSeparatePart(target);
            var scene = holds.Contains(target)
                ? holds.SerializedOf(target)
                : GroupChecks.Carried(PartHolds.PlacementOf(world, frame), Origin, PartHolds.PlacementOf(world, target));
            var inMap = separate ? desired : OwnPlacement.InMap(world, holds, frame, desired);
            holds.Set(target, desired, frame, scene, true, separate);
            return inMap;
        }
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
            if (segments != null) throw new InvalidOperationException($"The construction segments didn't match the edit: {segments}");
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
            if (!GroupChecks.SamePlacement(after.Root.Placement, placement ?? before.Root.Placement) || after.Root.Active != active)
                throw new InvalidOperationException("The group's placement or activity didn't match the edit");
            // Separate parts and track followers retain map placement; other members keep root-relative placement.
            var difference = GroupChecks.Layout(before, after, Fixed(kept), groupMove: true)
                ?? GroupChecks.Colliders(before, after)
                ?? GroupChecks.Culling(after, active, plan)
                ?? GroupChecks.RootCuller(after, active)
                ?? TrackPlacedObjects.Moved(kept);
            if (difference != null) throw new InvalidOperationException($"The group did not move as one: {difference}");
            // Re-register ground masks at and below the root after the move completes.
            masks?.Follow(target, target, masked);
        }
        // Restores construction segments and membership first, then verifies layout, colliders, culling, and root culler.
        public override bool Restore(object target, object snapshot) {
            var taken = (Snapshot)snapshot;
            var captured = taken.Observed;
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
                return TrackPlacedObjects.Moved(kept) == null
                    && GroupChecks.SamePlacement(current.Root.Placement, root.Placement)
                    && current.Root.Active == root.Active
                    && GroupChecks.Layout(captured, current, Fixed(kept), groupMove: true) == null
                    && GroupChecks.Colliders(captured, current) == null
                    && GroupChecks.Culling(current, root.Active != false, plan) == null
                    && current.RootCulling == captured.RootCulling;
            } catch { return false; }
        }
        // Track-placed markers and parts with a following placement keep their map placement while the group moves.
        Func<object, bool> Fixed(IReadOnlyList<TrackPlacedObjects.Kept> kept) =>
            part => holds.Follows(part) || kept != null && kept.Any(one => ReferenceEquals(one.Target, part));
    }
}
