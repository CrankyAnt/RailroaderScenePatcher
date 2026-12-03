// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core;
using UnityEngine;

namespace RailroaderScenePatcher {
    // Per-discovery context supplied by NativeInventory.Observe to registered Mod families.
    internal sealed class FamilyObservationContext {
        internal Action<Action> Read { get; set; }
        internal ReferenceScan MarkerReferrers { get; set; }
        internal string ReferrerError { get; set; }
        internal HolderIndex Setups { get; set; }
        internal Func<bool> LocationSignAvailable { get; set; }
    }

    // Observation details contributed by a registered Mod family for NativeInventory.Observe.
    internal sealed class FamilyObservationDetails {
        internal string Structure { get; set; }
        internal string Operations { get; set; }
        internal Refusal Refusal { get; set; }
        internal Refusal InspectionOnly { get; set; }
        internal List<string> Bindings { get; } = new List<string>();
        internal List<string> Dependencies { get; } = new List<string>();
        internal List<string> RuntimeNotes { get; } = new List<string>();
    }

    // Shared runtime wiring supplied by EntryPoint when registering Mod families.
    internal sealed class FamilyRegistrationContext {
        internal SceneCapabilities Capabilities { get; set; }
        internal GroundMasks GroundMasks { get; set; }
        internal Func<ReferenceScan> KnownReferrers { get; set; }
        internal TrackPlacedObjects TrackPlaced { get; set; }
        internal Func<IEnumerable<SceneObservation>> Discover { get; set; }
        internal Action<string, string> Report { get; set; }
        internal Action<string> SetStatus { get; set; }
        internal LocationSignFamily LocationSignWorld { get; set; }
        internal LocationSigns LocationSigns { get; set; }
        internal TrackMarkerWorld MarkerWorld { get; set; }
        internal TrackMarkerScene MarkerScene { get; set; }
    }

    // Registration base for a Mod-side family module: supplies observation metadata to
    // NativeInventory and constructs its Core SceneTargetHandler for EntryPoint.
    internal abstract class ModFamily {
        public abstract FamilyId FamilyId { get; }
        public abstract string Structure { get; }
        public virtual string UnavailableLogPrefix => null;
        public virtual bool RegisterEarly => false;
        public virtual bool MovesGroundMasks => true;

        public virtual void OnUnavailable(FamilyRegistrationContext context, string reason) {
            context.Capabilities.AddUnavailable(Structure, reason);
            if (UnavailableLogPrefix != null) PatcherLog.Debug(UnavailableLogPrefix + reason);
        }

        public abstract void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details);
        public abstract SceneTargetHandler CreateHandler(FamilyRegistrationContext context);
    }
}
