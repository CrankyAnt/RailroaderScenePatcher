// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
    /// <summary>
    /// Shared lifecycle base for placement-and-activity families backed by <see cref="ITargetWorld{TObservation}"/>.
    /// Resolves targets by component and structure, enforces disable refusals, applies placement and activity
    /// with ground-mask tracking, verifies post-mutation invariants, and restores captured snapshots.
    /// </summary>
    public abstract class PlacementTargetHandler<TObservation> : SceneTargetHandler {
        protected PlacementTargetHandler(ITargetWorld<TObservation> world, Capability capability = Capability.Unchecked, GroundMasks masks = null) : base(masks) {
            World = world ?? throw new ArgumentNullException(nameof(world));
            Capability = capability;
        }

        protected ITargetWorld<TObservation> World { get; }
        protected abstract string ComponentType { get; }
        protected abstract string StructureId { get; }
        protected virtual string MinimumVersion => null;
        protected virtual string VerifyFailurePrefix => "Target did not verify: ";

        protected abstract ObjectState RootOf(TObservation observation);

        public override IEnumerable<string> MapIds => World.MapIds;
        public override Capability Capability { get; }

        public override IReadOnlyList<object> Resolve(TargetIdentity identity) {
            if (identity == null || identity.Component != ComponentType || (identity.Structure != null && identity.Structure != StructureId))
                return Array.Empty<object>();
            return World.Resolve(identity) ?? Array.Empty<object>();
        }

        public override void Preflight(object target) {
            World.Preflight(target);
            PreflightObserved(target, World.Observe(target));
        }

        protected virtual void PreflightObserved(object target, TObservation current) { }

        public override void CheckRelationships(object target, ObjectState state) {
            base.CheckRelationships(target, state);
            if (state?.Active == false && World.DisableRefusal(target) is string reason)
                throw new InvalidOperationException(reason);
        }

        public override object Capture(object target) => World.Observe(target);
        public override ObjectState Read(object target) => RootOf(World.Observe(target));
        public override void Apply(object target, ObjectState state) => Masks.Write(target, () => Change(target, state));

        void Change(object target, ObjectState state) {
            BeforeApply(target);
            var before = World.Observe(target);
            if (state.Placement != null) PlacementMath.Check(state.Placement);
            var beforeRoot = RootOf(before);
            var active = state.Active ?? beforeRoot.Active ?? true;
            Write(target, before, state.Placement, active);
            var after = World.Observe(target);
            var expectedPlacement = state.Placement ?? beforeRoot.Placement;
            VerifyAfterApply(target, before, expectedPlacement, active, after);
        }

        protected virtual void BeforeApply(object target) { }

        // Enabling comes first and disabling last so active-only side effects (such as map registration or culling)
        // never register at a stale placement.
        protected virtual void Write(object target, TObservation before, Placement placement, bool active) {
            var wasActive = RootOf(before).Active;
            if (active && wasActive != true) World.SetActive(target, true);
            if (placement != null) World.SetPlacement(target, placement);
            if (!active && wasActive != false) World.SetActive(target, false);
        }

        protected virtual void VerifyAfterApply(object target, TObservation before, Placement expectedPlacement, bool expectedActive, TObservation after) {
            var difference = VerifyRoot(RootOf(after), expectedPlacement, expectedActive)
                ?? VerifyExtra(target, before, after, restoring: false);
            if (difference != null) throw new InvalidOperationException(VerifyFailurePrefix + difference);
        }

        protected static string VerifyRoot(ObjectState afterRoot, Placement expectedPlacement, bool expectedActive) {
            if (!PlacementMath.SamePlacement(afterRoot.Placement, expectedPlacement))
                return "its placement does not match the requested placement";
            if (afterRoot.Active != expectedActive)
                return "its activity does not match the requested activity";
            return null;
        }

        /// <summary>Verifies family-specific invariants after apply or restore; returns a mismatch reason or null.</summary>
        protected virtual string VerifyExtra(object target, TObservation before, TObservation after, bool restoring) => null;
        /// <summary>Checks whether <paramref name="current"/> can still be safely restored to <paramref name="captured"/>.</summary>
        protected virtual bool CanRestore(TObservation current, TObservation captured) => true;

        public override bool Restore(object target, object snapshot) => Masks.Restore(target, () => Restored(target, (TObservation)snapshot));

        bool Restored(object target, TObservation captured) {
            try {
                var current = World.Observe(target);
                if (!CanRestore(current, captured)) return false;
                var root = RootOf(captured);
                var active = root.Active != false;
                Write(target, current, root.Placement, active);
                var after = World.Observe(target);
                return VerifyRoot(RootOf(after), root.Placement, active) == null
                    && VerifyExtra(target, captured, after, restoring: true) == null;
            } catch { return false; }
        }

        public override string MinimumPatcherVersion(TargetIdentity target) =>
            MinimumVersion == null ? null : VersionRequirement.For(target, StructureId, ComponentType, MinimumVersion);
    }
}
