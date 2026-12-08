// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
    /// <summary>
    /// Base contract for scene target handlers and the composite capability router.
    /// Subclasses implement the required target lifecycle and override only
    /// the optional capability hooks supported by their family.
    /// </summary>
    public abstract class SceneTargetHandler {
        protected SceneTargetHandler(GroundMasks masks = null) {
            Masks = new MaskFollowing(masks);
        }

        internal MaskFollowing Masks { get; }

        /// <summary>Attaches ground-mask tracking so edits move and verify terrain masks under the target.</summary>
        public void UseMasks(GroundMasks value) => Masks.Use(value);

        public abstract IEnumerable<string> MapIds { get; }
        public abstract Capability Capability { get; }
        public abstract IReadOnlyList<object> Resolve(TargetIdentity identity);
        public abstract void Preflight(object target);
        public abstract object Capture(object target);
        // Complete state in map coordinates, independent of current origin.
        public abstract ObjectState Read(object target);
        public abstract void Apply(object target, ObjectState state);
        public abstract bool Restore(object target, object snapshot);

        internal virtual IModObjectScene ModObjectBuilder => this as IModObjectScene;

        public virtual IEnumerable<string> MapPatchIds => Enumerable.Empty<string>();
        public virtual bool HasLiveness => false;
        public virtual bool IsLive(object target, TargetIdentity identity) => false;
        public virtual bool SupportsTargetKeys => false;
        public virtual TargetKey KeyOf(object target) => null;
        // Objects that match the identity, its marker ID or map position included: a keyed identity singles out one of
        // the objects that share its path. Keyed targets match strictly, never nearest.
        public IReadOnlyList<object> Matching(TargetIdentity identity) {
            if (!identity.Keyed) return Resolve(identity) ?? Array.Empty<object>();
            if (!SupportsTargetKeys) return Array.Empty<object>();
            var sharingPath = Resolve(identity.Unkeyed()) ?? Array.Empty<object>();
            return sharingPath
                .Where(o => o != null && TargetKeys.Matches(identity, KeyOf(o)))
                .ToArray();
        }

        /// <summary>
        /// Returns asynchronous dependent-output state (such as terrain mask regeneration) for <paramref name="target"/>.
        /// </summary>
        public virtual DependentOutput Output(object target) => Masks.Output(target);
        /// <summary>Retries stalled dependent output regeneration for <paramref name="target"/>.</summary>
        public virtual void RetryOutput(object target) => Masks.RetryOutput(target);

        /// <summary>Stable family identifier when this handler serves one family, or <see cref="FamilyId.None"/>.</summary>
        public virtual FamilyId FamilyId => FamilyId.None;

        /// <summary>Returns the minimum patcher version required to apply <paramref name="target"/>, or null when unrestricted.</summary>
        public virtual string MinimumPatcherVersion(TargetIdentity target) => FamilyDescriptors.MinimumVersionFor(FamilyId, target);

        public virtual bool StillIdentifies(object target, TargetIdentity identity) => false;
        public virtual bool HasPlacementPreflight => false;
        public virtual void PreflightPlacement(object target) => Preflight(target);
        public virtual void ApplyFollowUpdate(object target, ObjectState state) => Apply(target, state);
        public virtual string DerivedProblem(object target, ObjectState desired) => null;

        public virtual Placement FramePlacement(object target) => null;
        public virtual Placement Recorded(object target, Placement inMap) => inMap;
        public virtual Placement InMap(object target, Placement recorded) => recorded;

        public virtual bool Unsettled(object target) => false;
        /// <summary>
        /// Releases patcher-owned runtime state held for <paramref name="target"/> during world reconciliation or unload.
        /// </summary>
        public virtual void Release(object target) { }

        internal virtual bool UsesPlannedState => false;
        public virtual void Plan(IReadOnlyDictionary<object, ObjectState> desired) { }

        public virtual bool AcceptsPadMarkerId => false;
        public virtual string PadMarkerRefusal(TargetIdentity identity) =>
            identity?.PadMarkerId == null ? null : TargetIdentity.PadMarkerNotAccepted;
        public virtual bool SupportsPadLength => false;
        internal virtual bool IsCrossingPad(object target) => false;
        public virtual TrackLocation StoredBinding(object target, TrackLocation location) => location;

        public virtual bool SupportsSeparatePart => false;
        public virtual bool SupportsConstructionSegments => false;

        public virtual IReadOnlyList<double[]> StarterCut(object target, TrackLocation location) => Array.Empty<double[]>();
        internal virtual object MarkerGroup(object target) => null;
        internal virtual void CheckEarlyRelationships(object target, ObjectState state, IReadOnlyDictionary<object, string> priorRenames) =>
            ValidateRelationships(target, state);

        internal virtual bool HandlesMasts => false;
        internal virtual Placement RecordForController(object controller, Placement placement) =>
            throw new InvalidOperationException(ModObjects.Unavailable);
        internal virtual Placement MapForController(object controller, Placement placement) =>
            throw new InvalidOperationException(ModObjects.Unavailable);

        public virtual bool SupportsMarkerId => false;
        public virtual IReadOnlyList<string> MarkerIdUsers(object target, string id) => Array.Empty<string>();
        public virtual bool RewritesRegistration(object target, ObjectState state) => false;
        public virtual string MarkerIdRefusal(object target, string id) => ReplacementMarkerIds.NotSupported;
        public virtual string NewMarkerIdRefusal(object source, string id) => ReplacementMarkerIds.NotSupported;
        internal virtual void PreflightMarkerId(object target, string id) => Preflight(target);

        public virtual bool SupportsCrossingBellChoice => false;
        public virtual IReadOnlyList<CrossingBellOption> BellOptions(object target) => Array.Empty<CrossingBellOption>();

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

        /// <summary>Validates family-specific relationship fields before any target mutation occurs.</summary>
        public virtual void CheckRelationships(object target, ObjectState state) {
            if (state?.Marker != null) throw new InvalidOperationException("This object has no supported track-marker relationship");
            if (state?.Coverage != null) throw new InvalidOperationException("This object has no supported crossing-coverage relationship");
            if (state?.Starter != null) throw new InvalidPatchDefinitionException(StarterPlacements.NotAStarter);
        }
    }
}
