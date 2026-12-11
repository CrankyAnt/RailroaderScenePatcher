// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Railroader;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    internal sealed class FamilyObservationContext {
        internal Action<Action> Read { get; set; }
        internal ReferenceScan? MarkerReferrers { get; set; }
        internal string? ReferrerError { get; set; }
        internal HolderIndex? Setups { get; set; }
        internal Func<bool>? LocationSignAvailable { get; set; }
        internal Component[] Components { get; set; }
        internal Dictionary<UnityEngine.Object, List<HierarchyReference>> Incoming { get; set; }
        internal GradeCrossingController? Controller { get; set; }
        internal string Family { get; set; }
        internal Func<GameObject, Refusal?>? GroupRefusal { get; set; }
    }

    internal sealed class FamilyObservationDetails {
        internal string? Structure, Operations, Category, Kind, StorageName, GroupMoveRefusal;
        internal string? PadMarkerId;
        internal string DisplayName, OriginalPadMarkerId, HolderPath;
        internal Refusal? Refusal, InspectionOnly;
        internal double? PadLength;
        internal BridgeKind Bridge;
        internal MastParts MastParts;
        internal bool HoldsTrackMarkers, Crossbuck, PatcherOwnedSpan, SkipStandardSharedPathCheck;
        internal string[] ConstructionIds;
        internal List<ObservedBinding> Bindings { get; } = new List<ObservedBinding>();
        internal InteractiveBindings Interactive { get; set; } = InteractiveBindings.None;
        internal IndustryStorage IndustryStorage { get; set; } = IndustryStorage.None;
        internal List<string> Dependencies { get; } = new List<string>();
        internal List<string> RuntimeNotes { get; } = new List<string>();
        internal List<HierarchyReference> RuntimeReferences { get; } = new List<HierarchyReference>();
    }

    internal sealed class FamilyRegistrationContext {
        bool crossingEquipmentPrepared;
        string? crossingEquipmentError;
        readonly Dictionary<string, string> unavailableReasons = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly HashSet<string> loggedUnavailable = new HashSet<string>(StringComparer.Ordinal);
        internal SceneCapabilities Capabilities { get; set; }
        internal NativeTerrainWorld TerrainWorld { get; set; }
        internal GroundMaskWorld GroundMaskWorld { get; set; }
        internal GroundMasks? GroundMasks { get; set; }
        internal List<SceneTargetHandler> MaskHandlers { get; set; }
        internal Func<ReferenceScan?>? KnownReferrers { get; set; }
        internal TrackPlacedObjects TrackPlaced { get; set; }
        internal Action<string, string> Report { get; set; }
        internal Action<string> SetStatus { get; set; }
        internal LocationSigns LocationSigns { get; set; }
        internal TrackMarkerWorld MarkerWorld { get; set; }
        internal TrackMarkerScene? MarkerScene { get; set; }
        internal GroupWorld GroupWorld { get; set; }
        internal PartHolds GroupHolds { get; set; }
        internal SceneObjects SceneObjects { get; set; }
        internal CrossingBellChoiceWorld BellChoiceWorld { get; set; }
        internal PartHolds CrossingHolds { get; set; }
        internal CrossingDeviceWorld MastWorld { get; set; }
        internal CrossingCoverageScene CrossingCoverageScene { get; set; }
        internal CrossingObjectScene CrossingObjectScene { get; set; }

        internal string UnavailableReason(string key) => unavailableReasons.TryGetValue(key, out var reason) ? reason : null;
        internal void RecordUnavailable(string? structure, string key, string reason) {
            if (structure != null) {
                Capabilities.AddUnavailable(structure, reason);
                unavailableReasons[structure] = reason;
            }
            if (loggedUnavailable.Add(key ?? structure ?? ""))
                PatcherLog.Debug("The patcher couldn't prepare " + (key ?? structure) + ": " + reason);
        }

        internal void EnsureCrossingEquipment() {
            if (crossingEquipmentPrepared) return;
            crossingEquipmentPrepared = true;
            try { BellChoiceWorld = new CrossingBellChoiceWorld(); }
            catch (Exception e) { PatcherLog.Debug("The patcher couldn't prepare crossing bell sounds: " + PatcherLog.Reason(e, useBaseException: true)); }
            CrossingHolds = new PartHolds();
            try {
                if (GroupWorld == null) throw new InvalidOperationException("the patcher couldn't prepare to control when moved parts are shown");
                MastWorld = new CrossingDeviceWorld(GroupWorld, false);
            } catch (Exception e) { crossingEquipmentError = PatcherLog.Reason(e, useBaseException: true); }
        }
        internal CrossingDeviceWorld RequireMastWorld() {
            EnsureCrossingEquipment();
            return MastWorld ?? throw new InvalidOperationException(crossingEquipmentError ?? "crossing equipment is unavailable");
        }
    }

    /// <summary>
    /// Descriptor and native factory for one Mod scene-object family.
    /// Supplies inventory observation metadata and builds the family's <see cref="SceneTargetHandler"/> during world load.
    /// </summary>
    internal abstract class ModFamily {
        /// <summary>Stable family identifier used by <see cref="ModFamilyRegistry"/>.</summary>
        public abstract FamilyId FamilyId { get; }
        /// <summary>Serialized patch structure identifier, or null for inspection-only families.</summary>
        public virtual string? Structure => FamilyId.Descriptor()?.Structure;
        /// <summary>Shared capability-unavailable log key for within-load deduplication.</summary>
        protected virtual string UnavailableLogKey => FamilyDescriptors.Of(FamilyId).Name;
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
        public virtual void ObserveAfterSharedPath(GameObject target, string structure, Action<Action> read, FamilyObservationDetails details) { }
        /// <summary>Creates the family's <see cref="SceneTargetHandler"/>, or returns null for inspection-only families.</summary>
        public abstract SceneTargetHandler CreateHandler(FamilyRegistrationContext context);
    }
}
