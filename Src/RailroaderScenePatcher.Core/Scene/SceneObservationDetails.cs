// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Scene {
    // Value-copied snapshot of a scene object; Handle binds it to the current load.
    public sealed class SceneObservationDetails {
        public IEnumerable<string> RuntimeState { get; set; }
        public bool? Enabled { get; set; }
        public IEnumerable<string> Notes { get; set; }
        public string InspectionOnly { get; set; }
        public string DisplayName { get; set; }
        public string GroupPath { get; set; }
        public string Category { get; set; }
        public string Kind { get; set; }
        public string HolderPath { get; set; }
        public string Storage { get; set; }
        public BridgeKind Bridge { get; set; }
        public IEnumerable<string> Information { get; set; }
        public IEnumerable<double> GamePosition { get; set; }
        public TrackLocation MarkerLocation { get; set; }
        public string MarkerType { get; set; }
        public ReferenceStatus MarkerLocationStatus { get; set; } = ReferenceStatus.Unverified;
        public IEnumerable<ObservedReference> ConnectionReferences { get; set; }
        public IEnumerable<ObservedReference> DependencyReferences { get; set; }
        public bool DuplicateMarkerId { get; set; }
        public string MarkerId { get; set; }
        public IEnumerable<HierarchyReference> HierarchyDependencies { get; set; }
        public IEnumerable<HierarchyReference> RuntimeReferences { get; set; }
        public IEnumerable<ObservedReference> CoverageReferences { get; set; }
        public string MarkerIdNote { get; set; }
        public ReferenceStatus MarkerIdStatus { get; set; } = ReferenceStatus.Observed;
        public IEnumerable<InspectionProblem> ProblemDetails { get; set; }
        public double? MarkerSegmentLength { get; set; }
        public double? PadLength { get; set; }
        public string OriginalPadMarkerId { get; set; }
        public bool HoldsTrackMarkers { get; set; }
        public bool PatcherOwnedSpan { get; set; }
        public bool Crossbuck { get; set; }
        public bool SeparatePart { get; set; }
        // Hierarchy path of the group a separate part was split from, by the game's membership.
        public string SeparateFrom { get; set; }
        public Refusal Refusal { get; set; }
    }
}
