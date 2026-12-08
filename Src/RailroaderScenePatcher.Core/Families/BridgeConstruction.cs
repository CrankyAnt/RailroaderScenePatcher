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
    public sealed class ConstructionSegments {
        ConstructionSegments(IReadOnlyList<string> ids, bool detached) {
            Ids = ids;
            IsDetached = detached;
        }
        public static readonly ConstructionSegments Detached = new ConstructionSegments(Array.Empty<string>(), true);
        public static ConstructionSegments Of(IEnumerable<string> ids) =>
            new ConstructionSegments((ids ?? throw new ArgumentNullException(nameof(ids))).ToArray(), false);
        public IReadOnlyList<string> Ids { get; }
        public bool IsDetached { get; }
        public IReadOnlyList<string> Sorted => Ids.OrderBy(id => id, StringComparer.Ordinal).ToArray();
        public string Display => IsDetached ? "detached" : Ids.Count == 0 ? "none" : String.Join(", ", Sorted);
        public static bool Same(ConstructionSegments a, ConstructionSegments b) {
            if (a == null || b == null) return a == b;
            if (a.IsDetached || b.IsDetached) return a.IsDetached == b.IsDetached;
            return new HashSet<string>(a.Ids, StringComparer.Ordinal).SetEquals(b.Ids);
        }
        public static ConstructionSegments Overlay(ConstructionSegments under, ConstructionSegments mod) => mod ?? under;
    }

    public interface IConstructionSegmentWorld {
        IReadOnlyList<string> ConstructionSegments(object target);
        IReadOnlyList<string> NativeConstructionSegments(object target);
        int SegmentMatches(string id);
        void SetConstructionSegments(object target, IReadOnlyList<string> ids);
    }

    public static class ConstructionSegmentRule {
        public const string RequiredVersion = "0.5.0";
        public const string NoDetach = "A rail bridge needs construction segments."
            + " Select segments on its track, or clear this mod's value to restore the underlying segments.";
        public const string NoRelationship = "The patcher can't edit construction segments on this object.";
        // Game shows construction parts when all track is complete under these condition/state pairs.
        public static bool ShownWhenComplete(string condition, int state) =>
            condition == "NoOverlap" || (condition == "Equal" && state == 0);
        internal static string Missing(string id) => $"Construction segment {id} is missing on the loaded track. No other segment is used.";
        internal static string Ambiguous(string id) =>
            $"Construction segment {id} matches more than one segment on the loaded track. No other segment is used.";

        // Accepts native segment sets without graph checks so broken native maps can still be inspected and reverted.
        public static void Check(IConstructionSegmentWorld world, object target, ConstructionSegments desired) {
            if (desired == null) return;
            if (world?.ConstructionSegments(target) == null) throw new InvalidPatchDefinitionException(NoRelationship);
            if (desired.IsDetached) throw new InvalidPatchDefinitionException(NoDetach);
            var native = world.NativeConstructionSegments(target);
            if (native != null && ConstructionSegments.Same(desired, ConstructionSegments.Of(native))) return;
            foreach (var id in desired.Sorted) {
                var matches = world.SegmentMatches(id);
                if (matches == 0) throw new InvalidPatchDefinitionException(Missing(id));
                if (matches > 1) throw new InvalidPatchDefinitionException(Ambiguous(id));
            }
        }

        public static ConstructionSegments Read(IConstructionSegmentWorld world, object target) {
            var ids = world?.ConstructionSegments(target);
            return ids == null ? null : ConstructionSegments.Of(ids);
        }

        public static void Apply(IConstructionSegmentWorld world, object target, ConstructionSegments desired) {
            if (desired == null || world == null) return;
            if (desired.IsDetached) throw new InvalidOperationException(NoDetach);
            if (ConstructionSegments.Same(Read(world, target), desired)) return;
            world.SetConstructionSegments(target, desired.Sorted);
        }

        public static string Verify(IConstructionSegmentWorld world, object target, ConstructionSegments desired) {
            if (desired == null || world == null) return null;
            var now = Read(world, target);
            if (ConstructionSegments.Same(now, desired)) return null;
            return $"the construction segments read {now?.Display ?? "none"} instead of {desired.Display}";
        }
    }

    public sealed class ConstructionSceneryScene : SceneTargetHandler {
        public const string Structure = "bridge-construction-scenery-v1", ComponentType = "Game.Mow.TrackConstructionScenery";
        public const string NoActivity = "Disabling this controller would stop the objects it controls from following construction state."
            + " To hide the bridge, disable the bridge or its parts.";

        readonly ITargetWorld<ObjectState> world;
        readonly IConstructionSegmentWorld segments;

        public ConstructionSceneryScene(
            ITargetWorld<ObjectState> world, IConstructionSegmentWorld segments = null, Capability capability = Capability.Unchecked) {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            this.segments = segments ?? world as IConstructionSegmentWorld
                ?? throw new ArgumentException("Construction scenery world must implement IConstructionSegmentWorld.", nameof(world));
            Capability = capability;
        }

        public override bool SupportsConstructionSegments => true;
        public override IEnumerable<string> MapIds => world.MapIds;
        public override Capability Capability { get; }

        public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (identity == null || identity.Component != ComponentType || (identity.Structure != null && identity.Structure != Structure))
                return Array.Empty<object>();
            return world.Resolve(identity) ?? Array.Empty<object>();
        }

        public override void Preflight(object target) {
            world.Preflight(target);
            if (segments.ConstructionSegments(target) == null)
                throw new InvalidOperationException("The object no longer has a construction controller.");
        }

        public override void CheckRelationships(object target, ObjectState state) {
            base.CheckRelationships(target, state);
            if (state?.Active != null)
                throw new InvalidPatchDefinitionException(NoActivity, refusalCode: RefusalCode.ControllerNoActivity);
            ConstructionSegmentRule.Check(segments, target, state?.Segments);
        }

        public override object Capture(object target) => Read(target);
        public override ObjectState Read(object target) =>
            world.Observe(target).WithSegments(ConstructionSegmentRule.Read(segments, target));

        // Verifies segments after write because the controller updates construction visibility immediately.
        public override void Apply(object target, ObjectState state) {
            var placement = state?.Placement;
            if (placement != null) {
                PlacementMath.Check(placement);
                if (!PlacementMath.SamePlacement(world.Observe(target).Placement, placement))
                    world.SetPlacement(target, placement);
            }
            ConstructionSegmentRule.Apply(segments, target, state?.Segments);
            if (placement != null && !PlacementMath.SamePlacement(world.Observe(target).Placement, placement))
                throw new InvalidOperationException("The construction controller's placement didn't match the edit.");
            var problem = ConstructionSegmentRule.Verify(segments, target, state?.Segments);
            if (problem != null) throw new InvalidOperationException("The construction segments didn't match the edit: " + problem);
        }

        public override bool Restore(object target, object snapshot) {
            try {
                Apply(target, (ObjectState)snapshot);
                return true;
            } catch { return false; }
        }

        public override FamilyId FamilyId => FamilyId.BridgeConstruction;
    }
}
