// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families {
    // Base contract for every scene target handler and composite scene capability router.
    // Subclasses implement the required core IScene members and override only the optional
    // capabilities their family actually supports.
    public abstract class SceneTargetHandler : IScene {
        protected SceneTargetHandler(GroundMasks masks = null) {
            Masks = new MaskFollowing(masks);
        }

        internal MaskFollowing Masks { get; }

        public void UseMasks(GroundMasks value) => Masks.Use(value);

        // Required core IScene contract.
        public abstract IEnumerable<string> MapIds { get; }
        public abstract Capability Capability { get; }
        public abstract IReadOnlyList<object> Resolve(TargetIdentity identity);
        public abstract void Preflight(object target);
        public abstract object Capture(object target);
        public abstract ObjectState Read(object target);
        public abstract void Apply(object target, ObjectState state);
        public abstract bool Restore(object target, object snapshot);

        // Optional mod object builder hosted by a composite or test scene.
        internal virtual IModObjectScene ModObjectBuilder => this as IModObjectScene;

        // Map patch context, liveness, and target keys (used by composite and test scenes).
        public virtual IEnumerable<string> MapPatchIds => Enumerable.Empty<string>();
        public virtual bool HasLiveness => false;
        public virtual bool IsLive(object target, TargetIdentity identity) => false;
        public virtual bool SupportsTargetKeys => false;
        public virtual TargetKey KeyOf(object target) => null;

        // Dependent output (e.g. terrain masks). Defaults to optional MaskFollowing.
        public virtual DependentOutput Output(object target) => Masks.Output(target);
        public virtual void RetryOutput(object target) => Masks.RetryOutput(target);

        // Minimum patcher version requirement for a target.
        public virtual string MinimumPatcherVersion(TargetIdentity target) => null;

        // Target confirmation, placement preflight, follow updates, and derived state checks.
        public virtual bool StillIdentifies(object target, TargetIdentity identity) => false;
        public virtual bool HasPlacementPreflight => false;
        public virtual void PreflightPlacement(object target) => Preflight(target);
        public virtual void ApplyFollowUpdate(object target, ObjectState state) => Apply(target, state);
        public virtual string DerivedProblem(object target, ObjectState desired) => null;

        // Moving-frame and recorded own-placement support.
        public virtual Placement FramePlacement(object target) => null;
        public virtual Placement Recorded(object target, Placement inMap) => inMap;
        public virtual Placement InMap(object target, Placement recorded) => recorded;

        // Retained-world state release and unsettled checks.
        public virtual bool Unsettled(object target) => false;
        public virtual void Release(object target) { }

        // Whole-document planning (e.g. starter placements).
        internal virtual bool UsesPlannedState => false;
        public virtual void Plan(IReadOnlyDictionary<object, ObjectState> desired) { }

        // Pad marker identity, crossing pads, and stored bindings.
        public virtual bool AcceptsPadMarkerId => false;
        public virtual string PadMarkerRefusal(TargetIdentity identity) =>
            identity?.PadMarkerId == null ? null : TargetIdentity.PadMarkerNotAccepted;
        public virtual bool SupportsPadLength => false;
        internal virtual bool IsCrossingPad(object target) => false;
        public virtual TrackLocation StoredBinding(object target, TrackLocation location) => location;

        // Separate-part membership and construction segments.
        public virtual bool SupportsSeparatePart => false;
        public virtual bool SupportsConstructionSegments => false;

        // Starter cuts and marker group lookups.
        public virtual IReadOnlyList<double[]> StarterCut(object target, TrackLocation location) => Array.Empty<double[]>();
        internal virtual object MarkerGroup(object target) => null;
        internal virtual void CheckEarlyRelationships(object target, ObjectState state, IReadOnlyDictionary<object, string> priorRenames) =>
            ValidateRelationships(target, state);

        // Existing crossing mast controller frame conversion.
        internal virtual bool HandlesMasts => false;
        internal virtual Placement RecordForController(object controller, Placement placement) =>
            throw new InvalidOperationException(ModObjects.Unavailable);
        internal virtual Placement MapForController(object controller, Placement placement) =>
            throw new InvalidOperationException(ModObjects.Unavailable);

        // Replacement marker IDs.
        public virtual bool SupportsMarkerId => false;
        public virtual IReadOnlyList<string> MarkerIdUsers(object target, string id) => Array.Empty<string>();
        public virtual bool RewritesRegistration(object target, ObjectState state) => false;
        public virtual string MarkerIdRefusal(object target, string id) => ReplacementMarkerIds.NotSupported;
        public virtual string NewMarkerIdRefusal(object source, string id) => ReplacementMarkerIds.NotSupported;
        internal virtual void PreflightMarkerId(object target, string id) => Preflight(target);
        internal virtual string MarkerIdRefusal(object target, string id, out string windowReason) {
            windowReason = null;
            return MarkerIdRefusal(target, id);
        }
        internal virtual string NewMarkerIdRefusal(object source, string id, out string windowReason) {
            windowReason = null;
            return NewMarkerIdRefusal(source, id);
        }

        // Crossing bell audio choice.
        public virtual bool SupportsCrossingBellChoice => false;
        public virtual IReadOnlyList<CrossingBellOption> BellOptions(object target) => Array.Empty<CrossingBellOption>();

        // Validates unsupported capability-gated fields first, then invokes family-specific relationship checks.
        internal virtual void ValidateRelationships(object target, ObjectState state) {
            if (state?.Placement?.SeparatePart != null && !SupportsSeparatePart)
                throw new InvalidPatchDefinitionException(OwnPlacement.MembershipUnsupported);
            if (state?.Segments != null && !SupportsConstructionSegments)
                throw new InvalidPatchDefinitionException(ConstructionSegmentRule.NoRelationship);
            if (state?.MarkerId != null && !SupportsMarkerId)
                throw new InvalidPatchDefinitionException(ReplacementMarkerIds.NotSupported, refusalCode: RefusalCode.Replacement);
            if (state?.PadLength != null && !SupportsPadLength)
                throw new InvalidPatchDefinitionException(CrossingPadScene.LengthOnlyForPads);
            if (state?.CrossingBell != null && !SupportsCrossingBellChoice)
                throw new InvalidPatchDefinitionException(CrossingBellChoice.Unavailable);
            CheckRelationships(target, state);
        }

        // Default relationship check rejects marker, coverage, and starter relationships.
        public virtual void CheckRelationships(object target, ObjectState state) {
            if (state?.Marker != null) throw new InvalidOperationException("This object has no supported track-marker relationship");
            if (state?.Coverage != null) throw new InvalidOperationException("This object has no supported crossing-coverage relationship");
            if (state?.Starter != null) throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
        }
    }
}
