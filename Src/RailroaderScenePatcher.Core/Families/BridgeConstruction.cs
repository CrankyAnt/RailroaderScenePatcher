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
    // The construction-segment relationship of a rail bridge construction: the track segments whose construction state
    // its construction controller (Game.Mow.TrackConstructionScenery) reads to show or hide the construction's parts.
    public sealed class ConstructionSegments {
        ConstructionSegments(IReadOnlyList<string> ids, bool detached) { Ids = ids; IsDetached = detached; }
        public static readonly ConstructionSegments Detached = new ConstructionSegments(Array.Empty<string>(), true);
        public static ConstructionSegments Of(IEnumerable<string> ids) => new ConstructionSegments((ids ?? throw new ArgumentNullException(nameof(ids))).ToArray(), false);
        public IReadOnlyList<string> Ids { get; }
        public bool IsDetached { get; }
        // The ids in ordinal order, the order a scene patch file writes them in.
        public IReadOnlyList<string> Sorted => Ids.OrderBy(id => id, StringComparer.Ordinal).ToArray();
        public string Display => IsDetached ? "detached" : Ids.Count == 0 ? "none" : String.Join(", ", Sorted);
        // Two settings are the same when both are omitted, both detach, or both name the same set of segments.
        public static bool Same(ConstructionSegments a, ConstructionSegments b) {
            if (a == null || b == null) return a == b;
            if (a.IsDetached || b.IsDetached) return a.IsDetached == b.IsDetached;
            return new HashSet<string>(a.Ids, StringComparer.Ordinal).SetEquals(b.Ids);
        }
        // A modification's setting replaces the set below it; an omitted setting keeps it.
        public static ConstructionSegments Overlay(ConstructionSegments under, ConstructionSegments mod) => mod ?? under;
    }

    // The game-facing operations of the construction-segment relationship.
    public interface IConstructionSegmentWorld {
        IReadOnlyList<string> ConstructionSegments(object target);
        IReadOnlyList<string> NativeConstructionSegments(object target);
        int SegmentMatches(string id);
        void SetConstructionSegments(object target, IReadOnlyList<string> ids);
    }

    // The checks and the write of the construction-segment relationship, which the rail bridge construction root and the
    // separate construction controller at Ela share.
    public static class ConstructionSegmentRule {
        public const string RequiredVersion = "0.5.0";
        public const string NoDetach = "The rail bridge's construction segments can't be detached because the bridge needs them. " + WindowGuidance.SelectBridgeTrackSegments;
        public const string NoRelationship = "This object has no supported construction-segment relationship.";
        // Whether the game's construction controller shows an entry's objects while all its track is complete.
        public static bool ShownWhenComplete(string condition, int state) => condition == "NoOverlap" || (condition == "Equal" && state == 0);
        internal static string Missing(string id) => "Construction segment " + id + " is missing on the loaded track. No other segment is used.";
        internal static string Ambiguous(string id) => "Construction segment " + id + " matches more than one segment on the loaded track. No other segment is used.";

        public static void Check(IConstructionSegmentWorld world, object target, ConstructionSegments desired) {
            if (desired == null) return;
            if (world?.ConstructionSegments(target) == null) throw new InvalidPatchDefinitionException(NoRelationship);
            if (desired.IsDetached) throw new InvalidPatchDefinitionException(NoDetach);
            var native = world.NativeConstructionSegments(target);
            if (native != null && ConstructionSegments.Same(desired, ConstructionSegments.Of(native))) return;
            foreach (var id in desired.Sorted) {
                var matches = world.SegmentMatches(id);
                if (matches == 0) throw new InvalidPatchDefinitionException(Missing(id), ReferenceReadout.Id(ReferenceKind.Segment, id, ReferenceStatus.Missing));
                if (matches > 1) throw new InvalidPatchDefinitionException(Ambiguous(id), ReferenceReadout.Id(ReferenceKind.Segment, id, ReferenceStatus.Ambiguous));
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
            return ConstructionSegments.Same(now, desired) ? null : "the construction segments read " + (now?.Display ?? "none") + " instead of " + desired.Display;
        }
    }

    // A construction controller on an object of its own: its construction segments are its only supported edit. Its
    // position has no effect in the game, and its activity runs the construction's visibility control, so a placement or
    // an Enabled setting that differs from the object's own is refused before any mutation.
    public sealed class ConstructionSceneryScene : SceneTargetHandler {
        public const string Structure = "bridge-construction-scenery-v1", ComponentType = "Game.Mow.TrackConstructionScenery";
        public const string NoPlacement = "A construction controller switches the bridge's parts on or off regardless of its own position. Moving it has no effect in the game. Move the bridge or its parts instead.";
        public const string NoActivity = "This controller switches the bridge's parts on or off as construction progresses. Disabling it would stop the game from doing this. Disable the bridge or its parts instead.";

        readonly ITargetWorld<ObjectState> world;
        readonly IConstructionSegmentWorld segments;

        public ConstructionSceneryScene(ITargetWorld<ObjectState> world, IConstructionSegmentWorld segments = null, Capability capability = Capability.Unchecked) {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            this.segments = segments ?? world as IConstructionSegmentWorld ?? throw new ArgumentException("Construction scenery world must implement IConstructionSegmentWorld.", nameof(world));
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
            if (segments.ConstructionSegments(target) == null) throw new InvalidOperationException("The object no longer has a construction controller.");
        }

        public override void CheckRelationships(object target, ObjectState state) {
            base.CheckRelationships(target, state);
            // The object's own placement and activity, which a complete desired state carries, change nothing.
            var current = world.Observe(target);
            var placement = state?.Placement;
            if (placement != null && (placement.Following != null || !PlacementMath.SamePlacement(placement, current.Placement)))
                throw new InvalidPatchDefinitionException(NoPlacement, refusalCode: RefusalCode.ControllerNoPlacement);
            if (state?.Active != null && state.Active != current.Active)
                throw new InvalidPatchDefinitionException(NoActivity, refusalCode: RefusalCode.ControllerNoActivity);
            ConstructionSegmentRule.Check(segments, target, state?.Segments);
        }

        public override object Capture(object target) => ConstructionSegmentRule.Read(segments, target);
        public override ObjectState Read(object target) => world.Observe(target).WithSegments(ConstructionSegmentRule.Read(segments, target));

        public override void Apply(object target, ObjectState state) {
            ConstructionSegmentRule.Apply(segments, target, state?.Segments);
            var problem = ConstructionSegmentRule.Verify(segments, target, state?.Segments);
            if (problem != null) throw new InvalidOperationException("Applied construction segments did not verify: " + problem);
        }

        public override bool Restore(object target, object snapshot) {
            try {
                var captured = (ConstructionSegments)snapshot;
                ConstructionSegmentRule.Apply(segments, target, captured);
                return ConstructionSegmentRule.Verify(segments, target, captured) == null;
            } catch { return false; }
        }

        public override string MinimumPatcherVersion(TargetIdentity target) =>
            VersionRequirement.For(target, Structure, ComponentType, ConstructionSegmentRule.RequiredVersion);
    }
}
