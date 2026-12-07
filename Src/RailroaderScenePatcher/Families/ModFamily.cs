// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    /// <summary>
    /// Descriptor and native factory for one Mod scene-object family.
    /// Supplies inventory observation metadata and builds the family's <see cref="SceneTargetHandler"/> during world load.
    /// </summary>
    internal abstract class ModFamily {
        /// <summary>Stable family identifier used by <see cref="ModFamilyRegistry"/>.</summary>
        public abstract FamilyId FamilyId { get; }
        /// <summary>Serialized patch structure identifier, or null for inspection-only families.</summary>
        public virtual string Structure => FamilyId.Descriptor()?.Structure;
        /// <summary>Shared capability-unavailable log key for within-load deduplication.</summary>
        protected virtual string UnavailableLogKey => FamilyId.ToFamilyName();
        /// <summary>When true, registered before world-level terrain and ground-mask setup.</summary>
        public virtual bool RegisterEarly => false;
        /// <summary>When true, attaches ground-mask tracking to the created handler.</summary>
        public virtual bool MovesGroundMasks => true;
        public virtual bool IsCrossingPad => false;
        public virtual bool IsTopSceneObject => false;
        public virtual bool IsChildPart => false;
        public virtual bool UsesGroupEnabled => false;
        public virtual bool UsesCulledActivity => false;

        /// <summary>Records capability unavailability when <see cref="CreateHandler"/> throws.</summary>
        public virtual void OnUnavailable(FamilyRegistrationContext context, string reason) =>
            context.RecordUnavailable(Structure, UnavailableLogKey, reason);

        /// <summary>Populates inspection metadata, bindings, and refusals for <paramref name="target"/>.</summary>
        public abstract void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details);
        /// <summary>Runs additional observation steps after shared-path key resolution completes.</summary>
        public virtual void ObserveAfterSharedPath(
            GameObject target, string structure, Action<Action> read, FamilyObservationDetails details) { }
        /// <summary>Creates the family's <see cref="SceneTargetHandler"/>, or returns null for inspection-only families.</summary>
        public abstract SceneTargetHandler CreateHandler(FamilyRegistrationContext context);
    }
}
