// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using Track.Crossings;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // What a family's observation reads from the inventory pass that observes one target.
    internal sealed class FamilyObservationContext {
        internal Action<Action> Read { get; set; }
        internal ReferenceScan MarkerReferrers { get; set; }
        internal string ReferrerError { get; set; }
        internal HolderIndex Setups { get; set; }
        internal Func<bool> LocationSignAvailable { get; set; }
        internal Component[] Components { get; set; }
        internal Dictionary<UnityEngine.Object, List<HierarchyReference>> Incoming { get; set; }
        internal GradeCrossingController Controller { get; set; }
        internal string Family { get; set; }
        internal Func<GameObject, Refusal> GroupRefusal { get; set; }
    }
}
