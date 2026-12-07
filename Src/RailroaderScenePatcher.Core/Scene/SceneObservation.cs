// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // Value-copied snapshot of a scene object; Handle binds it to the current load.
    public sealed class SceneObservation {
        public const string MarkerIdLine = "Marker ID=";
        // Floating origin stores positions in single precision, causing a few mm drift across tile shifts.
        public const double PositionTolerance = 0.02;
        // The longest differing list line that Difference shows in full.
        const int ShownLineLength = 160;

        readonly IReadOnlyList<ObservedReference> coverageReferences;
        // The marker ID the details named; empty means none, null means read it from the bindings.
        readonly string markerId;
        string fingerprint;
        string searchText;

        public SceneObservation(
            object handle,
            TargetIdentity identity,
            string family,
            bool active,
            IEnumerable<double> position,
            IEnumerable<double> rotation,
            IEnumerable<string> bindings,
            IEnumerable<string> dependencies,
            IEnumerable<string> problems,
            string operations,
            SceneObservationDetails details = null) {
            var d = details ?? new SceneObservationDetails();
            MarkerLocation = d.MarkerLocation;
            PadLength = d.PadLength;
            OriginalPadMarkerId = d.OriginalPadMarkerId;
            MarkerType = d.MarkerType;
            MarkerLocationStatus = d.MarkerLocationStatus;
            MarkerSegmentLength = d.MarkerSegmentLength;
            ConnectionReferences = ReadOnlyOrEmpty(d.ConnectionReferences);
            DependencyReferences = ReadOnlyOrEmpty(d.DependencyReferences);
            HierarchyDependencies = ReadOnlyOrEmpty(d.HierarchyDependencies);
            RuntimeReferences = ReadOnlyOrEmpty(d.RuntimeReferences);
            coverageReferences = ReadOnlyOrEmpty(d.CoverageReferences);
            MarkerIdNote = d.MarkerIdNote;
            DuplicateMarkerId = d.DuplicateMarkerId;
            MarkerIdStatus = d.DuplicateMarkerId ? ReferenceStatus.Ambiguous : d.MarkerIdStatus;
            markerId = d.MarkerId;
            GamePosition = d.GamePosition == null ? null : ReadOnly(d.GamePosition);
            Enabled = d.Enabled ?? active;
            HolderPath = d.HolderPath;
            Storage = d.Storage;
            GroupPath = d.GroupPath;
            Category = d.Category;
            Kind = d.Kind;
            Bridge = d.Bridge;
            HoldsTrackMarkers = d.HoldsTrackMarkers;
            PatcherOwnedSpan = d.PatcherOwnedSpan;
            Crossbuck = d.Crossbuck;
            SeparatePart = d.SeparatePart;
            SeparateFrom = d.SeparatePart ? d.SeparateFrom : null;
            Information = ReadOnlyOrEmpty(d.Information);
            InspectionOnly = d.InspectionOnly;
            var noted = (d.Notes ?? Array.Empty<string>()).ToArray();
            var shownDetails = (d.ProblemDetails ?? Enumerable.Empty<InspectionProblem>())
                .Where(problem => Enabled || problem.ReadsWhenDisabled);
            var findings = problems
                .Select(text => new InspectionProblem(text))
                .Concat(shownDetails)
                .ToArray();
            // Inspection-only objects show their problems as notes.
            if (d.InspectionOnly != null) {
                noted = noted.Concat(findings.Select(problem => problem.Text)).ToArray();
                findings = Array.Empty<InspectionProblem>();
            }
            Notes = Array.AsReadOnly(noted);
            Handle = handle ?? throw new ArgumentNullException(nameof(handle));
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            Family = family;
            FamilyId = SceneFamilies.Parse(family);
            Active = active;
            DisplayName = d.DisplayName ?? identity.Path.Substring(identity.Path.LastIndexOf('/') + 1);
            Position = ReadOnly(position);
            Rotation = ReadOnly(rotation);
            Bindings = ReadOnly(bindings);
            Dependencies = ReadOnly(dependencies);
            ProblemDetails = Array.AsReadOnly(findings);
            Problems = ReadOnly(findings.Select(problem => problem.Text));
            Operations = operations;
            Refusal = d.Refusal;
            RuntimeState = ReadOnlyOrEmpty(d.RuntimeState);
        }

        public object Handle { get; }
        public TargetIdentity Identity { get; }
        // Presentation-only; Identity.Path remains unmodified and searchable.
        public string DisplayName { get; }
        public string Family { get; }
        public FamilyId FamilyId { get; }
        public bool Active { get; }
        public IReadOnlyList<double> Position { get; }
        public IReadOnlyList<double> Rotation { get; }
        public IReadOnlyList<string> Bindings { get; }
        // Serialized location independent of formatted binding text or segment length.
        public TrackLocation MarkerLocation { get; }
        public double? PadLength { get; }
        public string MarkerType { get; }
        public ReferenceStatus MarkerLocationStatus { get; }
        public double? MarkerSegmentLength { get; }
        public IReadOnlyList<ObservedReference> ConnectionReferences { get; }
        public IReadOnlyList<ObservedReference> DependencyReferences { get; }
        public IReadOnlyList<HierarchyReference> HierarchyDependencies { get; }
        public IReadOnlyList<HierarchyReference> RuntimeReferences { get; }
        public string MarkerIdNote { get; }
        public bool DuplicateMarkerId { get; }
        public ReferenceStatus MarkerIdStatus { get; }
        // Preserved after a marker ID edit so crossings and crossbucks stay linked.
        public string OriginalPadMarkerId { get; }
        public IReadOnlyList<string> Dependencies { get; }
        public IReadOnlyList<string> Problems { get; }
        public IReadOnlyList<InspectionProblem> ProblemDetails { get; }
        public string Operations { get; }
        public Refusal Refusal { get; }
        // Runtime-toggled state; shown in UI but excluded from the staleness fingerprint.
        public IReadOnlyList<string> RuntimeState { get; }
        // Serialized activeSelf; excluded from staleness fingerprint because culler-listed objects toggle with camera distance.
        public bool Enabled { get; }
        // Unfixable read/check limits shown without a problem badge.
        public IReadOnlyList<string> Notes { get; }
        // Informational findings (e.g., crossing pattern checks) shown on Object tab without problem status.
        public IReadOnlyList<string> Information { get; }
        // Unsupported non-editor objects: problems downgrade to notes and edits are disabled.
        public string InspectionOnly { get; }
        public string GroupPath { get; }
        public bool SeparatePart { get; }
        public string SeparateFrom { get; }
        public string Category { get; }
        public string Kind { get; }
        public BridgeKind Bridge { get; }
        public bool HoldsTrackMarkers { get; }
        public string HolderPath { get; }
        public bool PatcherOwnedSpan { get; }
        public bool Crossbuck { get; }
        // Excluded from fingerprint because industry/load names resolve lazily after ops data loads.
        public string Storage { get; }
        // Map x/z in the unpatched state for shared-path objects so moves do not renumber them.
        public IReadOnlyList<double> GamePosition { get; }

        public string MarkerId {
            get {
                if (markerId != null) return markerId.Length == 0 ? null : markerId;
                var line = Bindings.FirstOrDefault(binding => binding.StartsWith(MarkerIdLine, StringComparison.Ordinal));
                if (line == null) return null;
                var id = MarkerIdIn(line);
                return id.Length == 0 ? null : id;
            }
        }

        public IEnumerable<string> MissingConstructionSegments => ConnectionReferences
            .Where(IsMissingConstructionSegment)
            .Select(reference => reference.Id);

        public IEnumerable<string> BoundSegmentIds {
            get {
                var connected = ConnectionReferences
                    .Where(reference => reference.IsBinding)
                    .Select(reference => reference.Location?.Segment ?? reference.Id);
                return new[] { MarkerLocation?.Segment }
                    .Concat(connected)
                    .Where(id => !String.IsNullOrWhiteSpace(id));
            }
        }

        public static string MarkerIdBinding(string id, string type) => $"{MarkerIdLine}{id}; type={type}";

        public ReferenceStatus CoverageStatus(ReferenceKind kind, string id, bool stale) {
            if (stale) return ReferenceStatus.Unverified;
            var reference = coverageReferences.FirstOrDefault(candidate => candidate.Kind == kind && candidate.Id == id);
            return reference?.Status ?? ReferenceStatus.Unverified;
        }

        // Reports the first differing field or list line for staleness diagnostics.
        public string Difference(SceneObservation other) {
            if (other == null) return "missing";
            if (Active != other.Active) return "activity";
            if (!SamePosition(other)) return "position";
            if (!Rotation.SequenceEqual(other.Rotation)) return "rotation";
            if (Family != other.Family) return "family";
            if (SeparatePart != other.SeparatePart || GroupPath != other.GroupPath) return "group membership";
            if (PadLength != other.PadLength) return "pad length";
            if (Operations != other.Operations) return "supported edits";
            if (InspectionOnly != other.InspectionOnly) return "inspection only";
            var shownLocation = ReferenceReadout.Location(MarkerLocation, MarkerLocationStatus);
            if (MarkerLocation?.ToString() != other.MarkerLocation?.ToString()) return $"binding: {shownLocation}";
            var eitherNamesMarkerId = markerId != null || other.markerId != null;
            if (MarkerId != other.MarkerId && eitherNamesMarkerId)
                return $"marker ID: {ReferenceReadout.Id(ReferenceKind.Marker, MarkerId, MarkerIdStatus, captionNamesKind: true)}";
            if (MarkerSegmentLength != other.MarkerSegmentLength) {
                var length = MarkerSegmentLength.HasValue ? ReferenceReadout.Metres(MarkerSegmentLength.Value) : "Unknown";
                return $"binding: {shownLocation}. Segment length {length}";
            }
            return ListDifference("bindings", Bindings, other.Bindings)
                ?? ListDifference("dependencies", Dependencies, other.Dependencies)
                ?? ListDifference("problems", Problems, other.Problems)
                ?? ListDifference("notes", Notes, other.Notes)
                ?? ListDifference("information", Information, other.Information)
                ?? (JToken.DeepEquals(ReferenceFingerprint, other.ReferenceFingerprint) ? "identity" : "references");
        }

        public bool Matches(SceneObservation current) =>
            current != null && ReferenceEquals(Handle, current.Handle) && SamePosition(current) && SameFingerprint(current);

        // Search matches what the outliner row shows and the object's own identity, like a hierarchy search: the name its row
        // shows, its category and kind folders, its own scene and path, its own marker ID and the inspection-only mark. Text that
        // names other objects, such as bindings, dependencies, connections, problems and notes, doesn't match; the outliner adds
        // the folders it derives (crossing and place) and the shown number (OutlinerSearch.Matches).
        public bool MatchesItself(string text) =>
            String.IsNullOrEmpty(text) || SearchText.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;

        // Includes both DisplayName and group-qualified PartName so either form matches.
        internal string SearchText => searchText ??= JoinSearchText();

        // The staleness fingerprint as text; SameFingerprint compares the same fields without building it.
        internal string Fingerprint => fingerprint ??= BuildFingerprint().ToString(Newtonsoft.Json.Formatting.None);

        JArray ReferenceFingerprint => new JArray(
            MarkerId,
            (int)MarkerIdStatus,
            MarkerLocation?.ToString(),
            (int)MarkerLocationStatus,
            MarkerSegmentLength,
            new JArray(ConnectionReferences.Select(reference => reference.Fingerprint)),
            new JArray(DependencyReferences.Select(reference => reference.Fingerprint)),
            new JArray(HierarchyDependencies.Select(reference => reference.Fingerprint)),
            new JArray(coverageReferences.Select(reference => reference.Fingerprint)),
            new JArray(ProblemDetails.Select(problem => (int)problem.Kind)));

        JArray BuildFingerprint() => new JArray(
            Identity.Scene,
            Identity.Path,
            Identity.Component,
            Identity.Structure,
            Family,
            GroupPath,
            SeparatePart,
            Active,
            PadLength,
            new JArray(Rotation),
            new JArray(Bindings),
            new JArray(Dependencies),
            new JArray(Problems),
            Operations,
            new JArray(Notes),
            InspectionOnly,
            new JArray(Information),
            ReferenceFingerprint);

        string JoinSearchText() {
            var partName = GroupPath == null ? null : SceneObjectParts.PartName(GroupPath, Identity.Path);
            var parts = new[] {
                DisplayName, Identity.Scene, Identity.Path, partName, Category, Kind, MarkerId, InventoryPresentationState.RowMark(this)
            };
            return String.Join(" ", parts.Where(part => !String.IsNullOrEmpty(part)));
        }

        bool SamePosition(SceneObservation other) {
            if (Position.Count != other.Position.Count) return false;
            for (var i = 0; i < Position.Count; i++) {
                if (Math.Abs(Position[i] - other.Position[i]) > PositionTolerance) return false;
            }
            return true;
        }

        // The same fields as Fingerprint, compared field by field.
        bool SameFingerprint(SceneObservation other) =>
            SameIdentity(other)
            && SameState(other)
            && SameMarker(other)
            && SameItems(Rotation, other.Rotation, SameNumber)
            && SameItems(Bindings, other.Bindings, SameText)
            && SameItems(Dependencies, other.Dependencies, SameText)
            && SameItems(Problems, other.Problems, SameText)
            && SameItems(Notes, other.Notes, SameText)
            && SameItems(Information, other.Information, SameText)
            && SameItems(ConnectionReferences, other.ConnectionReferences, SameObservedReference)
            && SameItems(DependencyReferences, other.DependencyReferences, SameObservedReference)
            && SameItems(HierarchyDependencies, other.HierarchyDependencies, SameHierarchyReference)
            && SameItems(coverageReferences, other.coverageReferences, SameObservedReference)
            && SameItems(ProblemDetails, other.ProblemDetails, SameProblemKind);

        bool SameIdentity(SceneObservation other) =>
            Identity.Scene == other.Identity.Scene
            && Identity.Path == other.Identity.Path
            && Identity.Component == other.Identity.Component
            && Identity.Structure == other.Identity.Structure;

        bool SameState(SceneObservation other) =>
            Family == other.Family
            && GroupPath == other.GroupPath
            && SeparatePart == other.SeparatePart
            && Active == other.Active
            && SameNumber(PadLength, other.PadLength)
            && Operations == other.Operations
            && InspectionOnly == other.InspectionOnly;

        bool SameMarker(SceneObservation other) =>
            MarkerId == other.MarkerId
            && MarkerIdStatus == other.MarkerIdStatus
            && MarkerLocationStatus == other.MarkerLocationStatus
            && SameNumber(MarkerSegmentLength, other.MarkerSegmentLength)
            && ObservedReference.SameLocation(MarkerLocation, other.MarkerLocation);

        static bool IsMissingConstructionSegment(ObservedReference reference) =>
            reference.IsBinding && reference.Kind == ReferenceKind.Segment && reference.Status == ReferenceStatus.Missing;

        static string MarkerIdIn(string line) {
            var end = line.IndexOf(';');
            var length = (end < 0 ? line.Length : end) - MarkerIdLine.Length;
            return line.Substring(MarkerIdLine.Length, length).Trim();
        }

        // Null when both lists are equal; otherwise the first line only one of them holds, or "order".
        static string ListDifference(string name, IReadOnlyList<string> mine, IReadOnlyList<string> theirs) {
            if (mine.SequenceEqual(theirs)) return null;
            var line = mine
                .Except(theirs)
                .Concat(theirs.Except(mine))
                .FirstOrDefault() ?? "order";
            var shown = line.Length > ShownLineLength ? line.Substring(0, ShownLineLength) + "..." : line;
            return $"{name}: {shown}";
        }

        static IReadOnlyList<T> ReadOnly<T>(IEnumerable<T> items) => Array.AsReadOnly(items.ToArray());

        static IReadOnlyList<T> ReadOnlyOrEmpty<T>(IEnumerable<T> items) => ReadOnly(items ?? Enumerable.Empty<T>());

        static bool SameItems<T>(IReadOnlyList<T> a, IReadOnlyList<T> b, Func<T, T, bool> same) {
            if (a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++) {
                if (!same(a[i], b[i])) return false;
            }
            return true;
        }

        static bool SameNumber(double a, double b) => a.Equals(b);

        static bool SameNumber(double? a, double? b) => a.HasValue == b.HasValue && (!a.HasValue || a.Value.Equals(b.Value));

        static bool SameText(string a, string b) => String.Equals(a, b, StringComparison.Ordinal);

        static bool SameObservedReference(ObservedReference a, ObservedReference b) => a.SameFingerprint(b);

        static bool SameHierarchyReference(HierarchyReference a, HierarchyReference b) => a.SameFingerprint(b);

        static bool SameProblemKind(InspectionProblem a, InspectionProblem b) => a.Kind == b.Kind;
    }
}
