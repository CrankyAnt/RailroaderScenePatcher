// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Railroader;

namespace RailroaderScenePatcher.Families {
    // The world-load state the families share while they build their handlers, and the capabilities they could not prepare.
    internal sealed class FamilyRegistrationContext {
        bool crossingEquipmentPrepared;
        string crossingEquipmentError;
        readonly Dictionary<string, string> unavailableReasons = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly HashSet<string> loggedUnavailable = new HashSet<string>(StringComparer.Ordinal);

        internal FamilyRegistrationContext(
            SceneCapabilities capabilities, Func<ReferenceScan> knownReferrers, TrackPlacedObjects trackPlaced) {
            Capabilities = capabilities;
            KnownReferrers = knownReferrers;
            TrackPlaced = trackPlaced;
        }

        // What every registration gets from the world runtime.
        internal SceneCapabilities Capabilities { get; }
        internal Func<ReferenceScan> KnownReferrers { get; }
        internal TrackPlacedObjects TrackPlaced { get; }

        // What the world runtime adds for the registration that needs the loaded world.
        internal List<SceneTargetHandler> MaskHandlers { get; set; }
        internal Action<string, string> Report { get; set; }
        internal Action<string> SetStatus { get; set; }

        // What the families prepare as they register, for the families after them and for the world runtime. The
        // world runtime hands the ground masks and the marker scene of an earlier registration to the next one.
        internal NativeTerrainWorld TerrainWorld { get; set; }
        internal GroundMaskWorld GroundMaskWorld { get; set; }
        internal GroundMasks GroundMasks { get; set; }
        internal LocationSigns LocationSigns { get; set; }
        internal TrackMarkerWorld MarkerWorld { get; set; }
        internal TrackMarkerScene MarkerScene { get; set; }
        internal GroupWorld GroupWorld { get; set; }
        internal PartHolds GroupHolds { get; set; }
        internal SceneObjects SceneObjects { get; set; }
        internal CrossingBellChoiceWorld BellChoiceWorld { get; set; }
        internal PartHolds CrossingHolds { get; set; }
        internal CrossingDeviceWorld MastWorld { get; set; }
        internal CrossingCoverageScene CrossingCoverageScene { get; set; }
        internal CrossingObjectScene CrossingObjectScene { get; set; }

        internal string UnavailableReason(string key) => unavailableReasons.TryGetValue(key, out var reason) ? reason : null;

        internal void RecordUnavailable(string structure, string key, string reason) {
            if (structure != null) {
                Capabilities.AddUnavailable(structure, reason);
                unavailableReasons[structure] = reason;
            }
            if (loggedUnavailable.Add(key ?? structure ?? ""))
                PatcherLog.Debug($"The patcher couldn't prepare {key ?? structure}: {reason}");
        }

        internal void EnsureCrossingEquipment() {
            if (crossingEquipmentPrepared) return;
            crossingEquipmentPrepared = true;
            try {
                BellChoiceWorld = new CrossingBellChoiceWorld();
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true);
                PatcherLog.Debug($"The patcher couldn't prepare crossing bell sounds: {reason}");
            }
            CrossingHolds = new PartHolds();
            try {
                if (GroupWorld == null)
                    throw new InvalidOperationException("the patcher couldn't prepare to control when moved parts are shown");
                MastWorld = new CrossingDeviceWorld(GroupWorld, false);
            } catch (Exception e) {
                crossingEquipmentError = PatcherLog.Reason(e, useBaseException: true);
            }
        }

        internal CrossingDeviceWorld RequireMastWorld() {
            EnsureCrossingEquipment();
            return MastWorld ?? throw new InvalidOperationException(crossingEquipmentError ?? "crossing equipment is unavailable");
        }
    }
}
