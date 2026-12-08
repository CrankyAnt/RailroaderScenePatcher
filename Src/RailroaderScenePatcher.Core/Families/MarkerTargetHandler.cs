// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families {
    /// <summary>
    /// Shared lifecycle, preflight, verification, and marker-ID handler base for track-marker families.
    /// </summary>
    public abstract class MarkerTargetHandler : SceneTargetHandler {
        internal readonly MarkerRelationship Relationship;
        protected readonly ITrackMarkerWorld World;

        internal MarkerTargetHandler(ITrackMarkerWorld world, string structure, MarkerConsumer consumer, Capability capability,
            GroundMasks masks = null)
            : base(masks) {
            World = world ?? throw new ArgumentNullException(nameof(world));
            Relationship = new MarkerRelationship(world, structure, consumer);
            Capability = capability;
        }

        protected virtual string ComponentType {
            get {
                var descriptor = FamilyDescriptors.ById(FamilyId);
                return descriptor != null && descriptor.MatchesComponentWithoutStructure ? descriptor.Component : null;
            }
        }

        protected string StructureId => FamilyDescriptors.ById(FamilyId).Structure;

        public override bool SupportsMarkerId => true;
        public override bool HasPlacementPreflight => true;
        public override IEnumerable<string> MapIds => Relationship.MapIds;
        public override Capability Capability { get; }

        public override IReadOnlyList<string> MarkerIdUsers(object target, string id) => Relationship.IdUsers(target, id);
        public override bool RewritesRegistration(object target, ObjectState state) => Relationship.RewritesRegistration(target, state);
        public override string MarkerIdRefusal(object target, string id) => Relationship.MarkerIdRefusal(target, id);
        public override string NewMarkerIdRefusal(object source, string id) => Relationship.NewMarkerIdRefusal(source, id);
        internal override void PreflightMarkerId(object target, string id) => Relationship.Preflight(target, id);

        public override IReadOnlyList<object> Resolve(TargetIdentity identity) =>
            ComponentType != null && identity.Component != ComponentType ? Array.Empty<object>() : Relationship.Resolve(identity);

        public override bool StillIdentifies(object target, TargetIdentity identity) =>
            (ComponentType == null || identity.Component == ComponentType) && Relationship.StillIdentifies(target, identity);

        public override void Preflight(object target) => Relationship.Preflight(target);
        public override void PreflightPlacement(object target) => Relationship.PreflightPlacement(target);
        public override void CheckRelationships(object target, ObjectState state) => Relationship.CheckRelationships(target, state);
        public override object Capture(object target) => Relationship.Capture(target);
        public override ObjectState Read(object target) => Relationship.Read(target);

        public override void Apply(object target, ObjectState state) =>
            Masks.Write(target, () => Relationship.Apply(target, state));

        public override void ApplyFollowUpdate(object target, ObjectState state) =>
            Masks.Write(target, () => Relationship.Apply(target, state, true));

        public override bool Restore(object target, object snapshot) =>
            Masks.Restore(target, () => Relationship.Restore(target, snapshot));

        public override string DerivedProblem(object target, ObjectState desired) => Relationship.DerivedProblem(target, desired);
    }
}
