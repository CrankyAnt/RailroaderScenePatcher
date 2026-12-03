// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core {
    public interface IInspectionScene {
        IEnumerable<string> MapIds { get; }
        IEnumerable<SceneObservation> Discover();
    }
    // A scene whose discovery can pause. The walk is the one Discover runs: it yields null wherever it can pause between
    // bounded units of work, and each observation as it is produced. Paused over several frames it reads the scene at
    // different times, so its result can show that the scene differs from a snapshot, never what the scene currently is.
    // A scene that can observe one object without discovering all of them. The observation reads the object itself now
    // and takes what other objects say about it, such as the references they hold, from the last discovery that ran.
    // It returns null when the object is gone or is no longer observed.
    public interface ITargetedInspectionScene : IInspectionScene {
        SceneObservation Observe(object handle, TargetIdentity identity);
    }
    // A scene that knows which observations belong with an object: the object itself, the observed parts of its
    // hierarchy and the objects this patcher keeps for it, such as the spans it owns for a crossing. An edit of the
    // object can change, add or remove those and no other observation.
    // A scene that names the object an observed object stands in directly: its parent in the hierarchy. It reads the
    // object behind the handle and nothing else; null when that object is gone.
    public interface IHolderScene {
        object HolderOf(object handle);
    }
    // A scene that checks scene objects for the inventory with a rule that can leave them out, as the scene object rule
    // checks the objects below World. It gives one value per checked object: null for an object it lists, otherwise the
    // reason it leaves the object out.
    public interface ICheckedObjectsScene {
        IEnumerable<string> CheckedObjects();
    }
    public interface IRelatedInspectionScene : ITargetedInspectionScene {
        // Every current observation that belongs with the object, the object's own included; null when it is gone.
        IEnumerable<SceneObservation> ObserveRelated(object handle, TargetIdentity identity);
        // Whether the object behind a handle still exists in the loaded scene. It reads nothing else.
        bool Present(object handle);
    }
    // The game keeps its world near a moving origin: it shifts the objects it registered for that by whole tiles and
    // subtracts the shift again to get a map position. An object it did not register stays where it is in the scene,
    // so the same subtraction would move its map position with every shift although nothing moved it.
    public static class MapOrigin {
        public static double ConvertCoordinate(double coordinate, double offset, bool toScene) =>
            toScene ? coordinate + offset : coordinate - offset;

        // The position that stays the same while the origin moves: the scene position less the origin's offset for an
        // object that moves with the origin, and the scene position itself for one that does not.
        public static double[] Position(IReadOnlyList<double> scenePosition, IReadOnlyList<double> originOffset, bool movesWithOrigin) {
            if (scenePosition == null) throw new ArgumentNullException(nameof(scenePosition));
            if (!movesWithOrigin) return scenePosition.ToArray();
            if (originOffset == null || originOffset.Count != scenePosition.Count) throw new ArgumentException("The origin offset does not fit the position", nameof(originOffset));
            return scenePosition.Select((value, index) => ConvertCoordinate(value, originOffset[index], toScene: false)).ToArray();
        }
        // The scene position that puts an object at a map position at the current origin: the inverse of Position.
        public static double[] ScenePosition(IReadOnlyList<double> mapPosition, IReadOnlyList<double> originOffset, bool movesWithOrigin) {
            if (mapPosition == null) throw new ArgumentNullException(nameof(mapPosition));
            if (!movesWithOrigin) return mapPosition.ToArray();
            if (originOffset == null || originOffset.Count != mapPosition.Count) throw new ArgumentException("The origin offset does not fit the position", nameof(originOffset));
            return mapPosition.Select((value, index) => ConvertCoordinate(value, originOffset[index], toScene: true)).ToArray();
        }
        // Where an object's marking stands in the scene: its map position at the current origin, as the world marking
        // and Focus place it, for any object. The transform gizmo stands there too and shifts with every origin change;
        // for an object the game does not move with the origin that is not the object's own scene position.
        public static double[] MarkPosition(IReadOnlyList<double> mapPosition, IReadOnlyList<double> originOffset) =>
            ScenePosition(mapPosition, originOffset, true);
    }
    // The map point Focus moves the camera to. A track span is its track locations, not its transform, which can stand
    // anywhere, such as the scene origin: Focus lands midway between the locations that resolve. Any other object lands
    // on its map position. A starter placement marker is its track point: a new-game car placement reads the marker's
    // track location, never its object position.
    public static class FocusTarget {
        public const string Span = "Track span";
        public static double[] Point(string family, IReadOnlyList<double> mapPosition, IReadOnlyList<double[]> trackPositions, out string refusal) {
            refusal = null;
            if (family != Span && family != StarterPlacements.Family) return mapPosition?.ToArray();
            var found = (trackPositions ?? new double[0][]).Where(p => p != null && p.Length == 3 && p.All(v => !Double.IsNaN(v) && !Double.IsInfinity(v))).ToArray();
            if (found.Length == 0) { refusal = family == Span ? "the span's track locations do not resolve" : StarterPlacements.NoTrackPoint; return null; }
            return Enumerable.Range(0, 3).Select(axis => found.Sum(p => p[axis]) / found.Length).ToArray();
        }
    }
    // Whether an object is active as the scene was authored. An object is active in the game when it and every object
    // above it is switched on. The game also switches objects on and off while it runs: a culler deactivates the objects
    // on its list when the camera is far away. Such a switch is runtime state and says nothing about the authored scene.
    public static class AuthoredActivity {
        // chain lists the object and every object above it: whether it is switched on, and whether the game switches it
        // at runtime. The object counts as active when every object the game does not switch is switched on.
        public static bool Of(IEnumerable<KeyValuePair<bool, bool>> chain) {
            if (chain == null) throw new ArgumentNullException(nameof(chain));
            return chain.All(link => link.Value || link.Key);
        }
        // Whether an object's own active flag counts as on. A culler switches the objects on its list off while the
        // camera is far away and on again when it is near. So an object that is off while its culler shows its objects
        // was switched off by someone: authored off, or disabled by a patch. Off while its culler hides them, it may be
        // off through the culler alone and counts as on. Without a culler the flag is what it says.
        public static bool Enabled(bool activeSelf, bool listedByCuller, bool cullerShows) => activeSelf || (listedByCuller && !cullerShows);
    }
    public interface ISteppedInspectionScene : IInspectionScene {
        IEnumerable<SceneObservation> DiscoverInSteps();
    }
    // The order of one discovery over the components of a scene, for a provider that implements DiscoverInSteps: search,
    // loaded check per component, field reads per owner, classification per component, then one observation per candidate.
    // Null is yielded after each of those units. A paused walk meets components that left the scene since the search. It
    // skips them, as a discovery that starts at that moment would not find them: the observations that depended on them
    // then differ, and a component no observation depends on changes nothing.
    public static class DiscoveryWalk {
        // read returns false when the owner walk stops. family returns null for a component without a candidate.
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
    // Observations contain copied values. The handle binds an observation to this load's object.
    public sealed class SceneObservation {
        public object Handle { get; }
        public TargetIdentity Identity { get; }
        // Presentation metadata only. The identity path remains unchanged and searchable.
        public string DisplayName { get; }
        public string Family { get; }
        public FamilyId FamilyId { get; }
        public bool Active { get; }
        public IReadOnlyList<double> Position { get; }
        public IReadOnlyList<double> Rotation { get; }
        public IReadOnlyList<string> Bindings { get; }
        // The serialized marker location, independent of the formatted binding and its segment length.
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
        // The pad's original marker ID keys its crossing and crossbucks after a replacement ID changes the live ID.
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
        // State the game switches while it runs, such as the enabled flag of a culled child behaviour. It is shown, and
        // it is no part of what an inspection pins: a change here alone does not mark a snapshot stale.
        public IReadOnlyList<string> RuntimeState { get; }
        // The object's own active flag, as the scene authored it. Active also needs every parent to be active; an object
        // can be enabled itself and inactive through a parent. Without a value it is the same as Active. It is shown and
        // filtered on, and it is no part of what an inspection pins: for an object on a culler's list its reading
        // depends on whether the culler shows its objects now, which changes with the camera.
        public bool Enabled { get; }
        // What the inspection could not read or check. The modder cannot repair these with the patcher, so they are no
        // problems: they are shown without the problem marker.
        public IReadOnlyList<string> Notes { get; }
        // What the inspection found that is neither a problem nor a note, such as a detection finding of a crossing
        // controller that fails its pattern check. Shown on the Object tab.
        public IReadOnlyList<string> Information { get; }
        // Why this object is inspection only, or null: the inventory finds it, no supported family covers its kind and
        // the native map editor does not edit it. Such an object is listed under its category, marked inspection only, shows no
        // problem and offers no edit; what would be a problem for a supported kind is a note here.
        public string InspectionOnly { get; }
        // For a child object, the hierarchy path of its top scene object; null for every other object.
        public string GroupPath { get; }
        public bool SeparatePart { get; }
        // For a top scene object, the category the outliner lists it under and its subgroup there; null for
        // every other object. Presentation metadata: the rule decides both from the identity path.
        public string Category { get; }
        public string Subcategory { get; }
        // For a top scene object, whether it is a rail bridge or a road bridge for its edits (SceneObjectVerdict.Bridge).
        public BridgeKind Bridge { get; }
        // Whether a scene object group holds a track marker, as the hierarchy rules found it.
        public bool HoldsTrackMarkers { get; }
        // For an object that another object holds through a game component, the hierarchy path of that holder: a
        // detection span, a track span that a crossing controller holds in a circuit, names its controller. Null for every other
        // object. Presentation metadata: the outliner lists the object under its holder.
        public string HolderPath { get; }
        public bool PatcherOwnedSpan { get; }
        public bool Crossbuck { get; }
        // For a storage pile, the storage it shows, named for the Object tab; null for every other object. Presentation
        // metadata: the industry and load names resolve once the game has read its operations data, so the name is no
        // part of what an inspection pins. The pile's bindings hold the ids its storage is read by.
        public string Storage { get; }
        // For an object whose hierarchy path and component another loaded object shares, its map x/z as the game placed
        // it, before this mod moved it; null for every other object. Presentation metadata: the outliner numbers the
        // objects of one path by it (SharedPathSequence), so a move does not renumber them.
        public IReadOnlyList<double> GamePosition { get; }
        // The binding line that holds a scene marker's marker ID, such as "Marker ID=Mlm1; type=Generic".
        public const string MarkerIdLine = "Marker ID=";
        // The binding line the inventory writes for a scene marker's marker ID and kind.
        public static string MarkerIdBinding(string id, string type) => MarkerIdLine + id + "; type=" + type;
        // The marker ID a scene marker's binding line holds, or null.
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
        public SceneObservation(object handle, TargetIdentity identity, string family, bool active, IEnumerable<double> position,
            IEnumerable<double> rotation, IEnumerable<string> bindings, IEnumerable<string> dependencies, IEnumerable<string> problems, string operations,
            IEnumerable<string> runtimeState = null, bool? enabled = null, IEnumerable<string> notes = null, string inspectionOnly = null, string displayName = null, string groupPath = null, string category = null, string subcategory = null, string holderPath = null, string storage = null, BridgeKind bridge = BridgeKind.None, IEnumerable<string> information = null, IEnumerable<double> gamePosition = null, TrackLocation markerLocation = null,
            string markerType = null, ReferenceStatus markerLocationStatus = ReferenceStatus.Unverified, IEnumerable<ObservedReference> connectionReferences = null,
            IEnumerable<ObservedReference> dependencyReferences = null, bool duplicateMarkerId = false, string markerId = null,
            IEnumerable<HierarchyReference> hierarchyDependencies = null, IEnumerable<HierarchyReference> runtimeReferences = null,
            IEnumerable<ObservedReference> coverageReferences = null, string markerIdNote = null, ReferenceStatus markerIdStatus = ReferenceStatus.Observed,
            IEnumerable<InspectionProblem> problemDetails = null, double? markerSegmentLength = null, double? padLength = null, string originalPadMarkerId = null,
            bool holdsTrackMarkers = false, bool patcherOwnedSpan = false, bool crossbuck = false, bool separatePart = false, Refusal refusal = null) {
            MarkerLocation = markerLocation;
            PadLength = padLength;
            OriginalPadMarkerId = originalPadMarkerId;
            MarkerType = markerType;
            MarkerLocationStatus = markerLocationStatus;
            MarkerSegmentLength = markerSegmentLength;
            ConnectionReferences = Array.AsReadOnly((connectionReferences ?? Enumerable.Empty<ObservedReference>()).ToArray());
            DependencyReferences = Array.AsReadOnly((dependencyReferences ?? Enumerable.Empty<ObservedReference>()).ToArray());
            HierarchyDependencies = Array.AsReadOnly((hierarchyDependencies ?? Enumerable.Empty<HierarchyReference>()).ToArray());
            RuntimeReferences = Array.AsReadOnly((runtimeReferences ?? Enumerable.Empty<HierarchyReference>()).ToArray());
            this.coverageReferences = Array.AsReadOnly((coverageReferences ?? Enumerable.Empty<ObservedReference>()).ToArray());
            MarkerIdNote = markerIdNote;
            DuplicateMarkerId = duplicateMarkerId;
            MarkerIdStatus = duplicateMarkerId ? ReferenceStatus.Ambiguous : markerIdStatus;
            this.markerId = markerId;
            GamePosition = gamePosition == null ? null : Array.AsReadOnly(gamePosition.ToArray());
            Enabled = enabled ?? active; HolderPath = holderPath; Storage = storage; GroupPath = groupPath; Category = category; Subcategory = subcategory; Bridge = bridge;
            HoldsTrackMarkers = holdsTrackMarkers;
            PatcherOwnedSpan = patcherOwnedSpan;
            Crossbuck = crossbuck;
            SeparatePart = separatePart;
            Information = Array.AsReadOnly((information ?? Array.Empty<string>()).ToArray());
            InspectionOnly = inspectionOnly;
            var noted = (notes ?? Array.Empty<string>()).ToArray();
            var findings = problems.Select(text => new InspectionProblem(text))
                .Concat((problemDetails ?? Enumerable.Empty<InspectionProblem>()).Where(problem => Enabled || problem.ReadsWhenDisabled)).ToArray();
            if (inspectionOnly != null) {
                noted = noted.Concat(findings.Select(problem => problem.Text)).ToArray();
                findings = Array.Empty<InspectionProblem>();
            }
            Notes = Array.AsReadOnly(noted);
            Handle = handle ?? throw new ArgumentNullException(nameof(handle));
            Identity = identity ?? throw new ArgumentNullException(nameof(identity)); Family = family; FamilyId = SceneFamilies.Parse(family); Active = active;
            DisplayName = displayName ?? identity.Path.Substring(identity.Path.LastIndexOf('/') + 1);
            Position = Array.AsReadOnly(position.ToArray()); Rotation = Array.AsReadOnly(rotation.ToArray());
            Bindings = Array.AsReadOnly(bindings.ToArray()); Dependencies = Array.AsReadOnly(dependencies.ToArray());
            ProblemDetails = Array.AsReadOnly(findings);
            Problems = Array.AsReadOnly(findings.Select(problem => problem.Text).ToArray()); Operations = operations; Refusal = refusal;
            RuntimeState = Array.AsReadOnly((runtimeState ?? Array.Empty<string>()).ToArray());
        }
        // The game keeps positions relative to a moving origin in single precision, so the same map position reads a few
        // millimetres differently after the origin moved. A position within this distance on every axis is the same.
        public const double PositionTolerance = 0.02;
        bool SamePosition(SceneObservation other) {
            if (Position.Count != other.Position.Count) return false;
            for (var i = 0; i < Position.Count; i++) if (Math.Abs(Position[i] - other.Position[i]) > PositionTolerance) return false;
            return true;
        }
        // What differs from another observation of the same object, for the stale reason: the first differing part, and
        // for a list the first line that only one of the two has.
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
            foreach (var part in new[] { new KeyValuePair<string, IReadOnlyList<string>[]>("bindings", new[] { Bindings, other.Bindings }),
                new KeyValuePair<string, IReadOnlyList<string>[]>("dependencies", new[] { Dependencies, other.Dependencies }),
                new KeyValuePair<string, IReadOnlyList<string>[]>("problems", new[] { Problems, other.Problems }),
                new KeyValuePair<string, IReadOnlyList<string>[]>("notes", new[] { Notes, other.Notes }),
                new KeyValuePair<string, IReadOnlyList<string>[]>("information", new[] { Information, other.Information }) }) {
                if (part.Value[0].SequenceEqual(part.Value[1])) continue;
                var line = part.Value[0].Except(part.Value[1]).Concat(part.Value[1].Except(part.Value[0])).FirstOrDefault() ?? "order";
                return part.Key + ": " + (line.Length > 160 ? line.Substring(0, 160) + "..." : line);
            }
            return JToken.DeepEquals(ReferenceFingerprint, other.ReferenceFingerprint) ? "identity" : "references";
        }
        JArray ReferenceFingerprint => new JArray(MarkerId, (int)MarkerIdStatus, MarkerLocation?.ToString(), (int)MarkerLocationStatus, MarkerSegmentLength,
            new JArray(ConnectionReferences.Select(r => r.Fingerprint)), new JArray(DependencyReferences.Select(r => r.Fingerprint)),
            new JArray(HierarchyDependencies.Select(r => r.Fingerprint)), new JArray(coverageReferences.Select(r => r.Fingerprint)),
            new JArray(ProblemDetails.Select(problem => (int)problem.Kind)));
        internal string Fingerprint => new JArray(Identity.Scene, Identity.Path, Identity.Component, Identity.Structure, Family, GroupPath, SeparatePart, Active,
            PadLength, new JArray(Rotation), new JArray(Bindings), new JArray(Dependencies), new JArray(Problems), Operations, new JArray(Notes), InspectionOnly, new JArray(Information), ReferenceFingerprint).ToString(Newtonsoft.Json.Formatting.None);
        public bool Matches(SceneObservation current) => current != null && ReferenceEquals(Handle, current.Handle) && Fingerprint == current.Fingerprint && SamePosition(current);
        // Whether a search text matches the object by what it says about itself. A top scene object names every component
        // below it among its dependencies, so a search for a part also finds its group: such a dependency line,
        // which names an object below this one, does not count here. An empty text matches every object.
        public bool MatchesItself(string text) {
            if (String.IsNullOrEmpty(text)) return true;
            var below = Identity.Path + "/";
            var own = String.Join(" ", new[] { DisplayName, Identity.Scene, Identity.Path, Identity.Component, Identity.Structure, Family, Category, Subcategory, Active ? "active" : "inactive", Operations, InspectionOnly, MarkerId, MarkerLocation?.Segment }
                .Concat(Bindings).Concat(ConnectionReferences.Select(r => r.SearchText)).Concat(Dependencies.Where(line => line.IndexOf(below, StringComparison.Ordinal) < 0))
                .Concat(HierarchyDependencies.Where(r => r.Target.Scene != Identity.Scene || !r.Target.Path.StartsWith(below, StringComparison.Ordinal)).Select(r => r.Target.Path))
                .Concat(Problems).Concat(Notes).Concat(Information));
            return own.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
        }
        // The visible name and the group-qualified part name are searchable as shown.
        internal string SearchText => String.Join(" ", new[] { DisplayName, Identity.Scene, Identity.Path, GroupPath == null ? null : SceneObjectRules.PartName(GroupPath, Identity.Path), Identity.Component, Identity.Structure, Family, Category, Subcategory,
            Active ? "active" : "inactive", Operations, InspectionOnly, MarkerId }.Concat(Bindings).Concat(ConnectionReferences.Select(r => r.SearchText))
            .Concat(Dependencies).Concat(HierarchyDependencies.Select(r => r.Target.Path)).Concat(Problems).Concat(Notes).Concat(Information));
    }
    public sealed class SceneInventory {
        readonly IInspectionScene scene;
        string[] maps = Array.Empty<string>();
        public IReadOnlyList<SceneObservation> Entries { get; private set; } = Array.Empty<SceneObservation>();
        public bool IsStale { get; private set; } = true;
        // How a refusal because the snapshot is stale begins.
        public const string StaleRefusal = "The inventory is stale";
        // Why the snapshot is stale: the first difference a check found, or its failure. Null while it is not stale.
        public string StaleReason { get; private set; } = "not yet scanned";
        public SceneInventory(IInspectionScene scene) { this.scene = scene ?? throw new ArgumentNullException(nameof(scene)); }
        // How many scene objects the scene checked at the last refresh, and the reason for each one it left out, so the
        // window can tell why a list is empty. Zero and none for a scene that does not report its checks.
        public int CheckedCount { get; private set; }
        public IReadOnlyList<string> UnlistedReasons { get; private set; } = Array.Empty<string>();
        // A stepped comparison of the scene with the snapshot.
        IEnumerator<SceneObservation> check;
        FreshnessComparison checkComparison;
        bool checkRetried;
        public bool CheckInProgress => check != null || checkRetried;
        // The number of stepped passes that ended without a difference.
        public int CompletedPasses { get; private set; }
        // A pin for an edit whose whole-scene comparison ran as a stepped pass, so that it does not block: it requires a
        // pass that completed without a difference after passesBefore was read. Such a pass read the scene over several
        // frames, so it can refuse and cannot vouch for the target at this moment: the edit's first validation is taken
        // as done, and its guard reads the scene in one piece immediately before the mutation.
        // With validateEvery the first validation is not taken as done: every validation observes the target. That costs
        // a scene that can observe one object next to nothing, and it is what a use with a single validation needs.
        public InspectedTarget PinAfterPass(SceneObservation entry, int passesBefore, bool validateEvery = false) {
            if (IsStale) throw new InvalidOperationException(StaleRefusal + " (" + StaleReason + "). " + WindowGuidance.RefreshAndInspect);
            if (CompletedPasses <= passesBefore) throw new InvalidOperationException("The scene comparison for this edit has not completed");
            if (!Entries.Contains(entry)) throw new InvalidOperationException("The inspected observation is not part of the current inventory. " + WindowGuidance.RefreshAndInspect);
            return new InspectedTarget(maps, entry) { ComparedNow = !validateEvery };
        }
        // A pin without a comparison of the whole scene, for a caller that knows the snapshot was compared after the last
        // change it cannot account for: a refresh or a completed pass since the native map editor's history last changed by another
        // hand. The snapshot must not be stale, and every validation observes the target now. A scene that cannot
        // observe one object compares the whole scene instead, as Pin does.
        internal static bool CanObserveSingle(IInspectionScene inspection) => inspection is ITargetedInspectionScene || inspection is SceneCapabilities;
        internal static SceneObservation ObserveSingle(IInspectionScene inspection, object handle, TargetIdentity identity) =>
            inspection is ITargetedInspectionScene targeted ? targeted.Observe(handle, identity)
            : inspection is SceneCapabilities capabilities ? capabilities.Observe(handle, identity) : null;
        public InspectedTarget PinCompared(SceneObservation entry) {
            if (!CanObserveSingle(scene)) return Pin(entry);
            if (IsStale) throw new InvalidOperationException(StaleRefusal + " (" + StaleReason + "). " + WindowGuidance.RefreshAndInspect);
            if (!Entries.Contains(entry)) throw new InvalidOperationException("The inspected observation is not part of the current inventory. " + WindowGuidance.RefreshAndInspect);
            return new InspectedTarget(maps, entry);
        }
        // The observations that are inventory: every one except those of the patcher's own runtime objects.
        IEnumerable<SceneObservation> Inventoried(IEnumerable<SceneObservation> observations) => observations.Where(o => o != null);
        public void Refresh() {
            // A pass belongs to the snapshot it started against.
            CancelFreshnessCheck();
            var observations = Inventoried(scene.Discover()).ToArray();
            maps = scene.MapIds.ToArray(); Entries = Array.AsReadOnly(observations); IsStale = false; StaleReason = null;
            var checks = (scene as ICheckedObjectsScene)?.CheckedObjects()?.ToArray() ?? Array.Empty<string>();
            CheckedCount = checks.Length; UnlistedReasons = Array.AsReadOnly(checks.Where(reason => reason != null).ToArray());
        }
        public IEnumerable<SceneObservation> Search(string text) => Entries.Where(e => e.SearchText.IndexOf(text ?? "", StringComparison.OrdinalIgnoreCase) >= 0);
        public IReadOnlyList<DefinitionInspection> InspectScenePatchFile(string json) {
            var scenePatchFile = ScenePatchFile.Load(json);
            if (!scenePatchFile.CanWrite) return new[] { new DefinitionInspection(null, 0, Array.Empty<string>(), new[] { scenePatchFile.Error }) };
            if (!maps.Contains((string)scenePatchFile.Root["sourceMap"]["mapId"], StringComparer.Ordinal))
                return new[] { new DefinitionInspection(null, 0, Array.Empty<string>(), new[] { "Map context mismatch; targets were not resolved" }) };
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
                    // A crossing object has no entry of its own: its crossbucks and pads in the snapshot show it.
                    matches = (string)target["structure"] == CrossingObjectScene.Structure ? CrossingObjects(target)
                        : Entries.Count(e => TargetIdentity.SameObject(target, e.Identity) && (target["structure"] == null || e.Identity.Structure == (string)target["structure"]));
                    if (matches != 1) problems.Add(matches == 0 ? "Target is missing or has no inspection adapter" : "Target is ambiguous");
                }
                results.Add(new DefinitionInspection(id, matches, dependencies, problems));
            }
            return results.AsReadOnly();
        }
        int CrossingObjects(JObject target) {
            try { return CrossingObjectScene.Observed(Entries, PatchEngine.ParseTarget(target), scene is IHolderScene holders ? holders.HolderOf : (Func<object, object>)null); } catch (InvalidOperationException) { return 0; }
        }
        // Replaces one entry by a new observation of the same object: the object an edit or a history step of this patcher
        // changed. Every other entry stays as it was compared. Returns the new entry, or null when the scene cannot
        // observe one object or the object is gone; the caller then refreshes the whole inventory.
        public SceneObservation Reobserve(SceneObservation entry) {
            if (entry == null || !CanObserveSingle(scene)) return null;
            var index = -1;
            for (var i = 0; i < Entries.Count; i++) if (ReferenceEquals(Entries[i], entry)) { index = i; break; }
            if (index < 0) return null;
            var observed = ObserveSingle(scene, entry.Handle, entry.Identity);
            if (observed == null) return null;
            // A pass belongs to the snapshot it started against.
            CancelFreshnessCheck();
            var entries = Entries.ToArray(); entries[index] = observed;
            Entries = Array.AsReadOnly(entries);
            return observed;
        }
        // Takes the new observations of everything that belongs with one object: the object an edit or a history step of
        // this patcher changed, the observed parts of its hierarchy and the objects the patcher keeps for it. Those are
        // replaced, the ones the change created are added, and entries whose object no longer exists are dropped. Every
        // other entry stays as it was compared. A scene that does not know what belongs with an object re-observes the
        // object alone. Returns the object's new entry, or null as Reobserve does.
        public SceneObservation ReobserveRelated(SceneObservation entry) {
            if (!(scene is IRelatedInspectionScene related)) return Reobserve(entry);
            if (entry == null || !Entries.Any(e => ReferenceEquals(e, entry))) return null;
            var observed0 = related.ObserveRelated(entry.Handle, entry.Identity);
            var current = observed0 == null ? null : Inventoried(observed0).ToArray();
            var observed = current?.FirstOrDefault(o => SameObject(entry, o));
            if (observed == null) return null;
            // A pass belongs to the snapshot it started against.
            CancelFreshnessCheck();
            var entries = new List<SceneObservation>(); var taken = new HashSet<SceneObservation>();
            foreach (var old in Entries) {
                var now = current.FirstOrDefault(o => SameObject(old, o));
                if (now != null) { if (taken.Add(now)) entries.Add(now); }
                else if (related.Present(old.Handle)) entries.Add(old);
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
        // A pin for an edit that runs in the same call. The pin has just compared the whole scene with the snapshot, so
        // the edit's first validation, at resolution, reuses that comparison. Every later validation, including the guard
        // immediately before the mutation, reads the scene again.
        public InspectedTarget PinForEdit(SceneObservation entry) {
            var pinned = Pin(entry);
            pinned.ComparedNow = true;
            return pinned;
        }
        public void CheckFreshness() {
            if (IsStale) return;
            try {
                for (var attempt = 0; attempt < 2; attempt++) {
                    var current = Inventoried(scene.Discover()).ToArray();
                    var comparison = new FreshnessComparison(current.Length, Entries.Select(e => current.Count(e.Matches)).ToArray(),
                        Entries.Select(e => current.FirstOrDefault(c => SameObject(e, c))).ToArray());
                    if (!Conclude(comparison, attempt == 0)) break;
                }
            } catch (Exception e) { MarkStale("the scene check failed: " + PatcherLog.Reason(e, useBaseException: true)); }
            if (IsStale) CancelFreshnessCheck();
        }
        // Stale when the map context changed, the number of observations differs, or an entry does not match exactly one
        // current observation.
        static bool SameObject(SceneObservation a, SceneObservation b) => ReferenceEquals(a.Handle, b.Handle) && a.Identity.Component == b.Identity.Component;
        sealed class FreshnessComparison {
            public int Seen;
            public readonly int[] Matches;
            public readonly SceneObservation[] SameObjectObservations;

            public FreshnessComparison(int seen, int[] matches, SceneObservation[] sameObjectObservations) {
                Seen = seen;
                Matches = matches;
                SameObjectObservations = sameObjectObservations;
            }
        }
        // Returns true when the whole comparison needs one fresh discovery.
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
        // Continues the stepped comparison, or starts one: at least one unit of the scan, then further units while more()
        // holds. A pass marks the snapshot stale on the difference CheckFreshness would find, or on a failure. It replaces
        // no observation, and a pass that finds no difference concludes nothing: the scene was read at different times.
        public void AdvanceFreshnessCheck(Func<bool> more) {
            if (more == null) throw new ArgumentNullException(nameof(more));
            if (IsStale) { CancelFreshnessCheck(); return; }
            try {
                do {
                    if (check == null) {
                        if (!maps.SequenceEqual(scene.MapIds)) { MarkStale("the map context changed"); break; }
                        checkComparison = new FreshnessComparison(0, new int[Entries.Count], new SceneObservation[Entries.Count]);
                        check = (scene is ISteppedInspectionScene stepped ? stepped.DiscoverInSteps() : scene.Discover()).GetEnumerator();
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
                    // More observations than entries, or a second match of one entry, cannot become equal again.
                    if (++checkComparison.Seen > Entries.Count) MarkStale("more than the " + Entries.Count + " observations of the snapshot; first extra " + current.Identity.Label);
                    for (var i = 0; i < Entries.Count; i++) if (SameObject(Entries[i], current)) checkComparison.SameObjectObservations[i] = current;
                    for (var i = 0; i < Entries.Count; i++) if (Entries[i].Matches(current) && ++checkComparison.Matches[i] > 1) MarkStale(Entries[i].Identity.Label + " is observed " + checkComparison.Matches[i] + " times");
                } while (!IsStale && more());
            } catch (Exception e) { MarkStale("the scene check failed: " + PatcherLog.Reason(e, useBaseException: true)); }
            if (IsStale) CancelFreshnessCheck();
        }
        // Ends an unfinished pass without a conclusion.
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
        // Set by PinForEdit and consumed by the first validation.
        internal bool ComparedNow;
        public void Validate(IScene scene, TargetIdentity identity, object resolved) {
            // A capability that failed its game checks resolves to a placeholder; name that cause instead of a changed context.
            (scene as SceneCapabilities)?.CheckAvailable(resolved);
            if (!maps.SequenceEqual(scene.MapIds) || !ReferenceEquals(resolved, observed.Handle) ||
                !TargetIdentity.SameObject(identity, observed.Identity) || (identity.Structure != null && identity.Structure != observed.Identity.Structure) || !(scene is IInspectionScene inspection))
                throw new InvalidOperationException("Inspected target context changed. " + WindowGuidance.RefreshAndInspect);
            if (ComparedNow) { ComparedNow = false; return; }
            // A scene that can observe one object reads the target now and compares it with the inspection. The engine's
            // guard checks beside this that the identity still resolves to this one object.
            if (SceneInventory.CanObserveSingle(inspection)) {
                var current = SceneInventory.ObserveSingle(inspection, observed.Handle, identity);
                if (!observed.Matches(current)) throw new InvalidOperationException(Changed(observed, current));
                return;
            }
            var matches = inspection.Discover().Where(e => TargetIdentity.SameObject(e.Identity, identity)).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException(Changed(matches.Length == 0 ? "missing" : matches.Length + " objects match its identity"));
            if (!observed.Matches(matches[0])) throw new InvalidOperationException(Changed(observed, matches[0]));
        }
        // The refusal of a target that no longer reads as it was inspected. It names what differs, as a stale reason
        // does: that the object is gone, that another object has its place, or the first differing part of the
        // observation. One path for every caller.
        public static string Changed(SceneObservation observed, SceneObservation now) =>
            Changed(now == null ? "missing" : !ReferenceEquals(now.Handle, observed.Handle) ? "another object" : observed.Difference(now));
        static string Changed(string difference) => "Inspected target changed (" + difference + "). " + WindowGuidance.RefreshAndInspect;
    }
}
