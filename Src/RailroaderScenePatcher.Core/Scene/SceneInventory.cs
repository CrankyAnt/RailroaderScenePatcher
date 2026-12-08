// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    public interface IInspectionScene {
        IEnumerable<string> MapIds { get; }
        IEnumerable<SceneObservation> Discover();
        IEnumerable<SceneObservation> DiscoverInSteps();
        SceneObservation Observe(object handle, TargetIdentity identity);
        IEnumerable<SceneObservation> ObserveRelated(object handle, TargetIdentity identity);
        bool Present(object handle);
        // Null when listed; otherwise the exclusion reason.
        IEnumerable<string> CheckedObjects();
        object HolderOf(object handle);
    }
    // Non-registered objects do not shift with the floating origin, so subtracting originOffset would drift their map position.
    public static class MapOrigin {
        public static double ConvertCoordinate(double coordinate, double offset, bool toScene) =>
            toScene ? coordinate + offset : coordinate - offset;

        public static double[] Position(IReadOnlyList<double> scenePosition, IReadOnlyList<double> originOffset, bool movesWithOrigin) {
            if (scenePosition == null) throw new ArgumentNullException(nameof(scenePosition));
            if (!movesWithOrigin) return scenePosition.ToArray();
            if (originOffset == null || originOffset.Count != scenePosition.Count) throw new ArgumentException("The origin offset does not fit the position", nameof(originOffset));
            return scenePosition.Select((value, index) => ConvertCoordinate(value, originOffset[index], toScene: false)).ToArray();
        }
        public static double[] ScenePosition(IReadOnlyList<double> mapPosition, IReadOnlyList<double> originOffset, bool movesWithOrigin) {
            if (mapPosition == null) throw new ArgumentNullException(nameof(mapPosition));
            if (!movesWithOrigin) return mapPosition.ToArray();
            if (originOffset == null || originOffset.Count != mapPosition.Count) throw new ArgumentException("The origin offset does not fit the position", nameof(originOffset));
            return mapPosition.Select((value, index) => ConvertCoordinate(value, originOffset[index], toScene: true)).ToArray();
        }
        // Gizmos and world markings always use the origin-shifted map position, even for objects that do not move with the origin.
        public static double[] MarkPosition(IReadOnlyList<double> mapPosition, IReadOnlyList<double> originOffset) =>
            ScenePosition(mapPosition, originOffset, true);
    }
    // Starter placements focus on their resolved track location because their transforms can sit at origin.
    public static class FocusTarget {
        public static double[] Point(string family, IReadOnlyList<double> mapPosition, IReadOnlyList<double[]> trackPositions, out string refusal) {
            refusal = null;
            if (family != StarterPlacements.Family) return mapPosition?.ToArray();
            var found = (trackPositions ?? new double[0][]).Where(p => p != null && p.Length == 3 && p.All(v => !Double.IsNaN(v) && !Double.IsInfinity(v))).ToArray();
            if (found.Length == 0) { refusal = StarterPlacements.NoTrackPoint; return null; }
            return Enumerable.Range(0, 3).Select(axis => found.Sum(p => p[axis]) / found.Length).ToArray();
        }
    }
    // Evaluates serialized active state while ignoring runtime culler deactivation.
    public static class SerializedActivity {
        public static bool Of(IEnumerable<KeyValuePair<bool, bool>> chain) {
            if (chain == null) throw new ArgumentNullException(nameof(chain));
            return chain.All(link => link.Value || link.Key);
        }
        // Off only while a culler hides its targets counts as enabled; off while the culler shows them means serialized/patched off.
        public static bool Enabled(bool activeSelf, bool listedByCuller, bool cullerShows) => activeSelf || (listedByCuller && !cullerShows);
    }
    // Yields null between bounded work units; skips components unloaded mid-walk so results match a fresh scan.
    public static class DiscoveryWalk {
        public static IEnumerable<SceneObservation> Steps<T>(Func<IEnumerable<T>> find, Func<T, bool> loaded, Func<T, bool> read, Action afterReads,
            Func<T, string> family, Action beforeObservations, Func<T, string, SceneObservation> observe) {
            var found = find();
            yield return null;
            var all = new List<T>();
            foreach (var component in found) { if (loaded(component)) all.Add(component); yield return null; }
            foreach (var owner in all) {
                if (loaded(owner) && !read(owner)) break;
                yield return null;
            }
            afterReads();
            var candidates = new List<KeyValuePair<T, string>>();
            foreach (var component in all) {
                if (loaded(component)) { var name = family(component); if (name != null) candidates.Add(new KeyValuePair<T, string>(component, name)); }
                yield return null;
            }
            beforeObservations();
            yield return null;
            foreach (var candidate in candidates) if (loaded(candidate.Key)) yield return observe(candidate.Key, candidate.Value);
        }
    }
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
        internal InteractiveBindings? Interactive { get; set; }
        internal IndustryStorage? IndustryStorage { get; set; }
        internal GroundMaskHolders? GroundMask { get; set; }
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

    public sealed class SceneObservation {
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
        internal InteractiveBindings Interactive { get; }
        internal IndustryStorage IndustryStorage { get; }
        internal GroundMaskHolders? GroundMask { get; }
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
        readonly IReadOnlyList<ObservedReference> coverageReferences;
        public ReferenceStatus CoverageStatus(ReferenceKind kind, string id, bool stale) =>
            stale ? ReferenceStatus.Unverified : coverageReferences.FirstOrDefault(reference => reference.Kind == kind && reference.Id == id)?.Status ?? ReferenceStatus.Unverified;
        public string MarkerIdNote { get; }
        public bool DuplicateMarkerId { get; }
        public ReferenceStatus MarkerIdStatus { get; }
        // Preserved after a marker ID edit so crossings and crossbucks stay linked.
        public string OriginalPadMarkerId { get; }
        public IEnumerable<string> MissingConstructionSegments => ConnectionReferences
            .Where(reference => reference.IsBinding && reference.Kind == ReferenceKind.Segment && reference.Status == ReferenceStatus.Missing)
            .Select(reference => reference.Id);
        public IEnumerable<string> BoundSegmentIds => new[] { MarkerLocation?.Segment }
            .Concat(ConnectionReferences.Where(reference => reference.IsBinding).Select(reference => reference.Location?.Segment ?? reference.Id))
            .Where(id => !String.IsNullOrWhiteSpace(id));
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
        public const string MarkerIdLine = "Marker ID=";
        public static string MarkerIdBinding(string id, string type) => MarkerIdLine + id + "; type=" + type;
        readonly string markerId;
        public string MarkerId {
            get {
                if (markerId != null) return markerId.Length == 0 ? null : markerId;
                var line = Bindings.FirstOrDefault(b => b.StartsWith(MarkerIdLine, StringComparison.Ordinal));
                if (line == null) return null;
                var end = line.IndexOf(';');
                var id = (end < 0 ? line.Substring(MarkerIdLine.Length) : line.Substring(MarkerIdLine.Length, end - MarkerIdLine.Length)).Trim();
                return id.Length == 0 ? null : id;
            }
        }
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
            ConnectionReferences = Array.AsReadOnly((d.ConnectionReferences ?? Enumerable.Empty<ObservedReference>()).ToArray());
            DependencyReferences = Array.AsReadOnly((d.DependencyReferences ?? Enumerable.Empty<ObservedReference>()).ToArray());
            HierarchyDependencies = Array.AsReadOnly((d.HierarchyDependencies ?? Enumerable.Empty<HierarchyReference>()).ToArray());
            RuntimeReferences = Array.AsReadOnly((d.RuntimeReferences ?? Enumerable.Empty<HierarchyReference>()).ToArray());
            coverageReferences = Array.AsReadOnly((d.CoverageReferences ?? Enumerable.Empty<ObservedReference>()).ToArray());
            MarkerIdNote = d.MarkerIdNote;
            DuplicateMarkerId = d.DuplicateMarkerId;
            MarkerIdStatus = d.DuplicateMarkerId ? ReferenceStatus.Ambiguous : d.MarkerIdStatus;
            markerId = d.MarkerId;
            GamePosition = d.GamePosition == null ? null : Array.AsReadOnly(d.GamePosition.ToArray());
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
            Information = Array.AsReadOnly((d.Information ?? Array.Empty<string>()).ToArray());
            InspectionOnly = d.InspectionOnly;
            var noted = (d.Notes ?? Array.Empty<string>()).ToArray();
            var findings = problems.Select(text => new InspectionProblem(text))
                .Concat((d.ProblemDetails ?? Enumerable.Empty<InspectionProblem>()).Where(problem => Enabled || problem.ReadsWhenDisabled)).ToArray();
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
            Position = Array.AsReadOnly(position.ToArray());
            Rotation = Array.AsReadOnly(rotation.ToArray());
            Bindings = Array.AsReadOnly(bindings.ToArray());
            Interactive = d.Interactive ?? InteractiveBindings.None;
            IndustryStorage = d.IndustryStorage ?? IndustryStorage.None;
            GroundMask = d.GroundMask;
            Dependencies = Array.AsReadOnly(dependencies.ToArray());
            ProblemDetails = Array.AsReadOnly(findings);
            Problems = Array.AsReadOnly(findings.Select(problem => problem.Text).ToArray());
            Operations = operations;
            Refusal = d.Refusal;
            RuntimeState = Array.AsReadOnly((d.RuntimeState ?? Array.Empty<string>()).ToArray());
        }
        // Floating origin stores positions in single precision, causing a few mm drift across tile shifts.
        public const double PositionTolerance = 0.02;
        bool SamePosition(SceneObservation other) {
            if (Position.Count != other.Position.Count) return false;
            for (var i = 0; i < Position.Count; i++) if (Math.Abs(Position[i] - other.Position[i]) > PositionTolerance) return false;
            return true;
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
            if (MarkerLocation?.ToString() != other.MarkerLocation?.ToString())
                return "binding: " + ReferenceReadout.Location(MarkerLocation, MarkerLocationStatus);
            if (MarkerId != other.MarkerId && (markerId != null || other.markerId != null))
                return "marker ID: " + ReferenceReadout.Id(ReferenceKind.Marker, MarkerId, MarkerIdStatus, captionNamesKind: true);
            if (MarkerSegmentLength != other.MarkerSegmentLength)
                return "binding: " + ReferenceReadout.Location(MarkerLocation, MarkerLocationStatus) + ". Segment length "
                    + (MarkerSegmentLength.HasValue ? ReferenceReadout.Metres(MarkerSegmentLength.Value) : "Unknown");
            if (!SameStrings(Bindings, other.Bindings) || !Interactive.SameFingerprint(other.Interactive))
                return ChangedLine("bindings", ShownBindings, other.ShownBindings);
            foreach (var part in new[] { new KeyValuePair<string, IReadOnlyList<string>[]>("dependencies", new[] { Dependencies, other.Dependencies }),
                new KeyValuePair<string, IReadOnlyList<string>[]>("problems", new[] { Problems, other.Problems }),
                new KeyValuePair<string, IReadOnlyList<string>[]>("notes", new[] { Notes, other.Notes }),
                new KeyValuePair<string, IReadOnlyList<string>[]>("information", new[] { Information, other.Information }) }) {
                if (!part.Value[0].SequenceEqual(part.Value[1])) return ChangedLine(part.Key, part.Value[0], part.Value[1]);
            }
            return JToken.DeepEquals(ReferenceFingerprint, other.ReferenceFingerprint) ? "identity" : "references";
        }
        static string ChangedLine(string part, IReadOnlyList<string> before, IReadOnlyList<string> after) {
            var line = before.Except(after).Concat(after.Except(before)).FirstOrDefault() ?? "order";
            return part + ": " + (line.Length > 160 ? line.Substring(0, 160) + "..." : line);
        }
        JArray ReferenceFingerprint => new JArray(MarkerId, (int)MarkerIdStatus, MarkerLocation?.ToString(), (int)MarkerLocationStatus, MarkerSegmentLength,
            new JArray(ConnectionReferences.Select(r => r.Fingerprint)), new JArray(DependencyReferences.Select(r => r.Fingerprint)),
            new JArray(HierarchyDependencies.Select(r => r.Fingerprint)), new JArray(coverageReferences.Select(r => r.Fingerprint)),
            new JArray(ProblemDetails.Select(problem => (int)problem.Kind)));
        IReadOnlyList<string> ShownBindings => Bindings.Concat(Interactive.Lines).ToArray();
        string fingerprint;
        internal string Fingerprint => fingerprint ?? (fingerprint = new JArray(Identity.Scene, Identity.Path, Identity.Component, Identity.Structure, Family, GroupPath, SeparatePart, Active,
            PadLength, new JArray(Rotation), new JArray(Bindings), Interactive.Fingerprint, new JArray(Dependencies), new JArray(Problems), Operations, new JArray(Notes), InspectionOnly, new JArray(Information), ReferenceFingerprint).ToString(Newtonsoft.Json.Formatting.None));
        static bool SameNullableDouble(double? a, double? b) => a.HasValue == b.HasValue && (!a.HasValue || a.Value.Equals(b.Value));
        static bool SameDoubles(IReadOnlyList<double> a, IReadOnlyList<double> b) {
            if (a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++) if (!a[i].Equals(b[i])) return false;
            return true;
        }
        static bool SameStrings(IReadOnlyList<string> a, IReadOnlyList<string> b) {
            if (a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++) if (!String.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
            return true;
        }
        static bool SameObservedReferences(IReadOnlyList<ObservedReference> a, IReadOnlyList<ObservedReference> b) {
            if (a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++) if (!a[i].SameFingerprint(b[i])) return false;
            return true;
        }
        static bool SameHierarchyReferences(IReadOnlyList<HierarchyReference> a, IReadOnlyList<HierarchyReference> b) {
            if (a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++) if (!a[i].SameFingerprint(b[i])) return false;
            return true;
        }
        static bool SameProblemKinds(IReadOnlyList<InspectionProblem> a, IReadOnlyList<InspectionProblem> b) {
            if (a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++) if (a[i].Kind != b[i].Kind) return false;
            return true;
        }
        bool SameFingerprint(SceneObservation other) =>
            Identity.Scene == other.Identity.Scene && Identity.Path == other.Identity.Path
            && Identity.Component == other.Identity.Component && Identity.Structure == other.Identity.Structure
            && Family == other.Family && GroupPath == other.GroupPath && SeparatePart == other.SeparatePart
            && Active == other.Active && SameNullableDouble(PadLength, other.PadLength)
            && Operations == other.Operations && InspectionOnly == other.InspectionOnly
            && MarkerId == other.MarkerId && MarkerIdStatus == other.MarkerIdStatus
            && MarkerLocationStatus == other.MarkerLocationStatus && SameNullableDouble(MarkerSegmentLength, other.MarkerSegmentLength)
            && ObservedReference.SameLocation(MarkerLocation, other.MarkerLocation)
            && SameDoubles(Rotation, other.Rotation) && SameStrings(Bindings, other.Bindings) && Interactive.SameFingerprint(other.Interactive)
            && SameStrings(Dependencies, other.Dependencies) && SameStrings(Problems, other.Problems)
            && SameStrings(Notes, other.Notes) && SameStrings(Information, other.Information)
            && SameObservedReferences(ConnectionReferences, other.ConnectionReferences)
            && SameObservedReferences(DependencyReferences, other.DependencyReferences)
            && SameHierarchyReferences(HierarchyDependencies, other.HierarchyDependencies)
            && SameObservedReferences(coverageReferences, other.coverageReferences)
            && SameProblemKinds(ProblemDetails, other.ProblemDetails);
        public bool Matches(SceneObservation current) => current != null && ReferenceEquals(Handle, current.Handle) && SamePosition(current) && SameFingerprint(current);
        // Search matches what the outliner row shows and the object's own identity, like a hierarchy search: the name its row
        // shows, its category and kind folders, its own scene and path, its own marker ID and the inspection-only mark. Text that
        // names other objects, such as bindings, dependencies, connections, problems and notes, doesn't match; the outliner adds
        // the folders it derives (crossing and place) and the shown number (OutlinerGrouping.MatchesGrouping).
        public bool MatchesItself(string text) => String.IsNullOrEmpty(text) || SearchText.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
        // Includes both DisplayName and group-qualified PartName so either form matches.
        string searchText;
        internal string SearchText => searchText ?? (searchText = String.Join(" ", new[] { DisplayName, Identity.Scene, Identity.Path,
            GroupPath == null ? null : SceneObjectRules.PartName(GroupPath, Identity.Path), Category, Kind, MarkerId, InventoryPresentationState.RowMark(this) }.Where(s => !String.IsNullOrEmpty(s))));
    }
    public sealed class SceneInventory {
        readonly IInspectionScene scene;
        string[] maps = Array.Empty<string>();
        public IReadOnlyList<SceneObservation> Entries { get; private set; } = Array.Empty<SceneObservation>();
        public bool IsStale { get; private set; } = true;
        public const string StaleRefusal = "The inventory is stale";
        public string StaleReason { get; private set; } = "not yet scanned";
        // beforeCommit gets a stepped scan's entries before they replace the current ones; each of its steps runs as a step of
        // the scan, so work that would otherwise wait for the first frame that shows the entries is spread over frames.
        readonly Func<IReadOnlyList<SceneObservation>, IEnumerable<object>> beforeCommit;
        public SceneInventory(IInspectionScene scene, Func<IReadOnlyList<SceneObservation>, IEnumerable<object>> beforeCommit = null) {
            this.scene = scene ?? throw new ArgumentNullException(nameof(scene));
            this.beforeCommit = beforeCommit;
        }
        public int CheckedCount { get; private set; }
        public IReadOnlyList<string> UnlistedReasons { get; private set; } = Array.Empty<string>();
        IEnumerator<SceneObservation> check;
        FreshnessComparison checkComparison;
        bool checkRetried;
        public bool CheckInProgress => check != null || checkRetried;
        IEnumerator<SceneObservation> refresh;
        IReadOnlyList<SceneObservation> refreshed;
        public bool RefreshInProgress => refresh != null;
        public int CompletedPasses { get; private set; }
        // Stepped passes span frames, so PinAfterPass still runs a single-frame guard before mutating (validateEvery forces all checks).
        public InspectedTarget PinAfterPass(SceneObservation entry, int passesBefore, bool validateEvery = false) {
            if (IsStale) throw new InvalidOperationException(StaleRefusal + " (" + StaleReason + "). " + WindowGuidance.RefreshAndInspect);
            if (CompletedPasses <= passesBefore) throw new InvalidOperationException("The patcher hasn't finished checking the scene for this edit");
            if (!Entries.Contains(entry)) throw new InvalidOperationException("The object you inspected is no longer in the current inventory. " + WindowGuidance.RefreshAndInspect);
            return new InspectedTarget(maps, entry) { ComparedNow = !validateEvery };
        }
        // Pin without a whole-scene scan when already compared.
        public InspectedTarget PinCompared(SceneObservation entry) {
            if (IsStale) throw new InvalidOperationException(StaleRefusal + " (" + StaleReason + "). " + WindowGuidance.RefreshAndInspect);
            if (!Entries.Contains(entry)) throw new InvalidOperationException("The object you inspected is no longer in the current inventory. " + WindowGuidance.RefreshAndInspect);
            return new InspectedTarget(maps, entry);
        }
        IEnumerable<SceneObservation> Inventoried(IEnumerable<SceneObservation> observations) => observations.Where(o => o != null);
        void CommitRefresh(IReadOnlyList<SceneObservation> observations) {
            maps = scene.MapIds.ToArray(); Entries = observations; IsStale = false; StaleReason = null;
            var checks = scene.CheckedObjects()?.ToArray() ?? Array.Empty<string>();
            CheckedCount = checks.Length; UnlistedReasons = Array.AsReadOnly(checks.Where(reason => reason != null).ToArray());
        }
        public void Refresh() {
            // Invalidate any in-flight check or stepped refresh tied to the previous snapshot.
            CancelFreshnessCheck();
            CancelRefresh();
            CommitRefresh(Array.AsReadOnly(Inventoried(scene.Discover()).ToArray()));
        }
        public void BeginSteppedRefresh() {
            CancelFreshnessCheck();
            CancelRefresh();
            refresh = SteppedRefresh().GetEnumerator();
        }
        // One step per discovery step, then the steps of beforeCommit on the entries that the commit keeps.
        IEnumerable<SceneObservation> SteppedRefresh() {
            var found = new List<SceneObservation>();
            foreach (var observation in scene.DiscoverInSteps()) {
                if (observation != null) found.Add(observation);
                yield return null;
            }
            var entries = Array.AsReadOnly(found.ToArray());
            if (beforeCommit != null) foreach (var step in beforeCommit(entries)) yield return null;
            refreshed = entries;
        }
        public bool AdvanceRefresh(Func<bool> more) {
            if (more == null) throw new ArgumentNullException(nameof(more));
            if (refresh == null) return true;
            try {
                do {
                    if (!refresh.MoveNext()) {
                        var observations = refreshed;
                        CancelRefresh();
                        CommitRefresh(observations);
                        return true;
                    }
                } while (more());
                return false;
            } catch {
                CancelRefresh();
                throw;
            }
        }
        public void FinishSteppedRefresh() {
            if (refresh == null) return;
            AdvanceRefresh(() => true);
        }
        public void CancelRefresh() {
            var ended = refresh; refresh = null; refreshed = null;
            try { ended?.Dispose(); } catch { }
        }
        public IEnumerable<SceneObservation> Search(string text) => Entries.Where(e => e.SearchText.IndexOf(text ?? "", StringComparison.OrdinalIgnoreCase) >= 0);
        public IReadOnlyList<DefinitionInspection> InspectScenePatchFile(string json) {
            var scenePatchFile = ScenePatchFile.Load(json);
            if (!scenePatchFile.CanWrite) return new[] { new DefinitionInspection(null, 0, Array.Empty<string>(), new[] { scenePatchFile.Error }) };
            if (!maps.Contains((string)scenePatchFile.Root["sourceMap"]["mapId"], StringComparer.Ordinal))
                return new[] { new DefinitionInspection(null, 0, Array.Empty<string>(), new[] { "This file is for a different map. The patcher skipped its targets" }) };
            var entries = PatchEngine.Entries(scenePatchFile.Modifications);
            var results = new List<DefinitionInspection>();
            foreach (var entry in entries) {
                var problems = new List<string>(); var matches = 0; var id = entry.Key; var item = entry.Value;
                var deps = item["dependsOn"] as JArray;
                if (deps == null || deps.Any(d => d.Type != JTokenType.String || String.IsNullOrWhiteSpace((string)d))) problems.Add("Invalid modification dependencies");
                var dependencies = deps == null ? Array.Empty<string>() : deps.Where(d => d.Type == JTokenType.String).Select(d => (string)d).ToArray();
                foreach (var dependency in dependencies) if (!entries.ContainsKey(dependency)) problems.Add("Missing dependency " + dependency);
                var target = item["target"] as JObject;
                if (target == null || new[] { "scene", "path", "component" }.Any(k => target[k]?.Type != JTokenType.String || String.IsNullOrWhiteSpace((string)target[k])) ||
                    (target["structure"] != null && target["structure"].Type != JTokenType.String)) problems.Add("Invalid target identity");
                else {
                    // Crossing objects have no entry of their own; resolve via observed crossbucks and pads.
                    matches = (string)target["structure"] == CrossingObjectScene.Structure ? CrossingObjects(target)
                        : Entries.Count(e => TargetIdentity.SameObject(target, e.Identity) && (target["structure"] == null || e.Identity.Structure == (string)target["structure"]));
                    if (matches != 1) problems.Add(matches == 0 ? "The target is missing or the patcher can't inspect it" : "More than one object matches the target");
                }
                results.Add(new DefinitionInspection(id, matches, dependencies, problems));
            }
            return results.AsReadOnly();
        }
        int CrossingObjects(JObject target) {
            try { return CrossingObjectScene.Observed(Entries, PatchEngine.ParseTarget(target), scene.HolderOf); } catch (InvalidOperationException) { return 0; }
        }
        // Refreshes one edited entry in place; returns null so callers fall back to full Refresh if missing.
        public SceneObservation Reobserve(SceneObservation entry) {
            if (entry == null) return null;
            var index = -1;
            for (var i = 0; i < Entries.Count; i++) if (ReferenceEquals(Entries[i], entry)) { index = i; break; }
            if (index < 0) return null;
            var observed = scene.Observe(entry.Handle, entry.Identity);
            if (observed == null) return null;
            CancelFreshnessCheck();
            CancelRefresh();
            var entries = Entries.ToArray(); entries[index] = observed;
            Entries = Array.AsReadOnly(entries);
            return observed;
        }
        // Updates an edited object plus its hierarchy/owned objects, dropping removed entries and adding created ones.
        public SceneObservation ReobserveRelated(SceneObservation entry) {
            if (entry == null || !Entries.Any(e => ReferenceEquals(e, entry))) return null;
            var observed0 = scene.ObserveRelated(entry.Handle, entry.Identity);
            if (observed0 == null) return Reobserve(entry);
            var current = Inventoried(observed0).ToArray();
            var observed = current?.FirstOrDefault(o => SameObject(entry, o));
            if (observed == null) return null;
            CancelFreshnessCheck();
            CancelRefresh();
            var entries = new List<SceneObservation>(); var taken = new HashSet<SceneObservation>();
            foreach (var old in Entries) {
                var now = current.FirstOrDefault(o => SameObject(old, o));
                if (now != null) { if (taken.Add(now)) entries.Add(now); }
                else if (scene.Present(old.Handle)) entries.Add(old);
            }
            entries.AddRange(current.Where(o => !taken.Contains(o)));
            Entries = entries.AsReadOnly();
            return observed;
        }
        public InspectedTarget Pin(SceneObservation entry) {
            CheckFreshness();
            if (IsStale) throw new InvalidOperationException(StaleRefusal + " (" + StaleReason + "). " + WindowGuidance.RefreshAndInspect);
            if (!Entries.Contains(entry)) throw new InvalidOperationException("The inspected observation is not part of the current inventory. " + WindowGuidance.RefreshAndInspect);
            return new InspectedTarget(maps, entry);
        }
        // Reuses the fresh Pin comparison for initial resolution; later mutation guard still re-reads.
        public InspectedTarget PinForEdit(SceneObservation entry) {
            var pinned = Pin(entry);
            pinned.ComparedNow = true;
            return pinned;
        }
        public void CheckFreshness() {
            if (IsStale) return;
            try {
                var byHandle = IndexByHandle();
                for (var attempt = 0; attempt < 2; attempt++) {
                    var current = Inventoried(scene.Discover()).ToArray();
                    var comparison = new FreshnessComparison(0, new int[Entries.Count], new SceneObservation[Entries.Count], byHandle);
                    for (var c = 0; c < current.Length; c++) {
                        comparison.Seen++;
                        RecordObservation(comparison, current[c], stopOnDuplicate: false);
                    }
                    if (!Conclude(comparison, attempt == 0)) break;
                }
            } catch (Exception e) { MarkStale("the scene check failed: " + PatcherLog.Reason(e, useBaseException: true)); }
            if (IsStale) CancelFreshnessCheck();
        }
        static bool SameObject(SceneObservation a, SceneObservation b) => ReferenceEquals(a.Handle, b.Handle) && a.Identity.Component == b.Identity.Component;
        Dictionary<object, List<int>> IndexByHandle() {
            var index = new Dictionary<object, List<int>>(Entries.Count, ByIdentity.Instance);
            for (var i = 0; i < Entries.Count; i++) {
                var handle = Entries[i].Handle;
                if (!index.TryGetValue(handle, out var list)) index[handle] = list = new List<int>(1);
                list.Add(i);
            }
            return index;
        }
        void RecordObservation(FreshnessComparison comparison, SceneObservation current, bool stopOnDuplicate) {
            if (!comparison.ByHandle.TryGetValue(current.Handle, out var indices)) return;
            for (var k = 0; k < indices.Count; k++) {
                var i = indices[k];
                var entry = Entries[i];
                if (SameObject(entry, current)) comparison.SameObjectObservations[i] = current;
                if (entry.Matches(current) && ++comparison.Matches[i] > 1 && stopOnDuplicate)
                    MarkStale(entry.Identity.Label + " matches " + comparison.Matches[i] + " objects");
            }
        }
        sealed class FreshnessComparison {
            public int Seen;
            public readonly int[] Matches;
            public readonly SceneObservation[] SameObjectObservations;
            public readonly Dictionary<object, List<int>> ByHandle;

            public FreshnessComparison(int seen, int[] matches, SceneObservation[] sameObjectObservations, Dictionary<object, List<int>> byHandle) {
                Seen = seen;
                Matches = matches;
                SameObjectObservations = sameObjectObservations;
                ByHandle = byHandle;
            }
        }
        // Stale if map context changed, observation count changed, or any entry matches != 1 current object.
        bool Conclude(FreshnessComparison comparison, bool allowRetry) {
            if (!maps.SequenceEqual(scene.MapIds)) { MarkStale("the map context changed"); return false; }
            if (comparison.Seen != Entries.Count) { MarkStale(comparison.Seen + " observations instead of " + Entries.Count); return false; }
            for (var i = 0; i < comparison.Matches.Length; i++) {
                var matches = comparison.Matches[i];
                if (matches == 1) continue;
                var expected = Entries[i];
                if (matches > 1) { MarkStale(expected.Identity.Label + " is observed " + matches + " times"); return false; }
                var current = comparison.SameObjectObservations[i];
                // Confirm a different serialized pad binding with one new discovery.
                var padBindingChanged = current != null && expected.Family == SceneFamilies.CrossingPad
                    && !TrackLocation.Same(expected.MarkerLocation, current.MarkerLocation);
                if (allowRetry && padBindingChanged) return true;
                var change = current == null ? " changed or is missing"
                    : " changed (" + (padBindingChanged ? current.Difference(expected) : expected.Difference(current)) + ")";
                MarkStale(expected.Identity.Label + change);
                return false;
            }
            return false;
        }
        void MarkStale(string reason) { if (!IsStale) StaleReason = reason; IsStale = true; }
        // Advances stepped scan; replaces nothing and stays inconclusive on pass completion because reads span frames.
        public void AdvanceFreshnessCheck(Func<bool> more) {
            if (more == null) throw new ArgumentNullException(nameof(more));
            if (IsStale) { CancelFreshnessCheck(); return; }
            try {
                do {
                    if (check == null) {
                        if (!maps.SequenceEqual(scene.MapIds)) { MarkStale("the map context changed"); break; }
                        checkComparison = new FreshnessComparison(0, new int[Entries.Count], new SceneObservation[Entries.Count], IndexByHandle());
                        check = scene.DiscoverInSteps().GetEnumerator();
                    }
                    if (!check.MoveNext()) {
                        var retry = Conclude(checkComparison, !checkRetried);
                        CancelFreshnessCheck();
                        if (retry) { checkRetried = true; continue; }
                        if (!IsStale) CompletedPasses++;
                        return;
                    }
                    var current = check.Current;
                    if (current == null) continue;
                    if (++checkComparison.Seen > Entries.Count) MarkStale("more than the " + Entries.Count + " observations of the snapshot; first extra " + current.Identity.Label);
                    RecordObservation(checkComparison, current, stopOnDuplicate: true);
                } while (!IsStale && more());
            } catch (Exception e) { MarkStale("the scene check failed: " + PatcherLog.Reason(e, useBaseException: true)); }
            if (IsStale) CancelFreshnessCheck();
        }
        public void CancelFreshnessCheck() {
            var ended = check; check = null; checkComparison = null; checkRetried = false;
            try { ended?.Dispose(); } catch { }
        }
    }
    public sealed class DefinitionInspection {
        public string Id { get; }
        public int MatchCount { get; }
        public IReadOnlyList<string> Dependencies { get; }
        public IReadOnlyList<string> Problems { get; }
        internal DefinitionInspection(string id, int matches, IEnumerable<string> dependencies, IEnumerable<string> problems) {
            Id = id; MatchCount = matches; Dependencies = Array.AsReadOnly(dependencies.ToArray()); Problems = Array.AsReadOnly(problems.ToArray());
        }
    }
    public sealed class InspectedTarget {
        readonly string[] maps;
        readonly SceneObservation observed;
        internal InspectedTarget(string[] maps, SceneObservation observed) { this.maps = (string[])maps.Clone(); this.observed = observed; }
        internal bool ComparedNow;
        public void Validate(SceneTargetHandler scene, TargetIdentity identity, object resolved) {
            // Surface capability-check failure reasons instead of reporting a generic changed context.
            (scene as SceneCapabilities)?.CheckAvailable(resolved);
            if (!maps.SequenceEqual(scene.MapIds) || !ReferenceEquals(resolved, observed.Handle) ||
                !TargetIdentity.SameObject(identity, observed.Identity) || (identity.Structure != null && identity.Structure != observed.Identity.Structure) || !(scene is IInspectionScene inspection))
                throw new InvalidOperationException("The map context for this object changed. " + WindowGuidance.RefreshAndInspect);
            if (ComparedNow) { ComparedNow = false; return; }
            // Re-observe target immediately before mutating (unless ComparedNow already did).
            var current = inspection.Observe(observed.Handle, identity);
            if (!observed.Matches(current)) throw new InvalidOperationException(Changed(observed, current));
        }
        // Unified mismatch message formatting for missing, replaced, or mutated targets.
        public static string Changed(SceneObservation observed, SceneObservation now) =>
            Changed(now == null ? "missing" : !ReferenceEquals(now.Handle, observed.Handle) ? "another object" : observed.Difference(now));
        static string Changed(string difference) => "Inspected target changed (" + difference + "). " + WindowGuidance.RefreshAndInspect;
    }

    public enum InspectionProblemKind { Other, MarkerBinding, SpanBinding, ConstructionSegments, CrossingDetection }

    public sealed class InspectionProblem {
        public InspectionProblem(string text, InspectionProblemKind kind = InspectionProblemKind.Other, bool readsWhenDisabled = false) {
            Text = text;
            Kind = kind;
            ReadsWhenDisabled = readsWhenDisabled;
        }

        public string Text { get; }
        public InspectionProblemKind Kind { get; }
        public bool ReadsWhenDisabled { get; }
        public override string ToString() => Text;
    }
}
