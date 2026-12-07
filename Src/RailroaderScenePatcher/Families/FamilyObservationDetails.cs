// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Families {
    // What a family's observation found out about one target, for its inventory row.
    internal sealed class FamilyObservationDetails {
        internal string Structure;
        internal string Operations;
        internal string DisplayName;
        internal string PadMarkerId;
        internal string OriginalPadMarkerId;
        internal string Category;
        internal string Kind;
        internal string HolderPath;
        internal string StorageName;
        internal Refusal Refusal;
        internal Refusal InspectionOnly;
        internal double? PadLength;
        internal BridgeKind Bridge;
        internal bool HoldsTrackMarkers;
        internal bool Crossbuck;
        internal bool PatcherOwnedSpan;
        internal bool SkipStandardSharedPathCheck;
        internal string[] ConstructionIds;
        internal List<string> Bindings { get; } = new List<string>();
        internal List<string> Dependencies { get; } = new List<string>();
        internal List<string> RuntimeNotes { get; } = new List<string>();
        internal List<HierarchyReference> RuntimeReferences { get; } = new List<HierarchyReference>();
    }
}
