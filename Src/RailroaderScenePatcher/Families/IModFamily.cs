// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core;
using UnityEngine;

namespace RailroaderScenePatcher {
    // Observation details contributed by a registered Mod family for NativeInventory.Observe.
    internal sealed class FamilyObservationDetails {
        internal string Structure { get; set; }
        internal string Operations { get; set; }
        internal Refusal Refusal { get; set; }
        internal List<string> Dependencies { get; } = new List<string>();
        internal List<string> RuntimeNotes { get; } = new List<string>();
    }

    // Registration contract for a Mod-side family module: supplies observation metadata
    // to NativeInventory and constructs its Core SceneTargetHandler for EntryPoint.
    internal interface IModFamily {
        FamilyId FamilyId { get; }
        string Structure { get; }
        string UnavailableLogPrefix { get; }
        bool MovesGroundMasks { get; }
        void Observe(GameObject target, Action<Action> read, FamilyObservationDetails details);
        SceneTargetHandler CreateHandler(GroundMasks groundMasks);
    }
}
