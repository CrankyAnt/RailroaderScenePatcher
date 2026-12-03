// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Collections;
using System.Globalization;
using System.Linq;
using System;
using Game.Mow;
using Helpers.Culling;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.World;
using Track.Crossings;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Reads serialized bindings and direct references, never binding/cache getters or TryApply.
    internal sealed class NativeInventory : IInspectionScene {
        public bool CanObserveSingle => true;
        public bool CanObserveRelated => true;
        public bool SupportsHolders => true;
        // The scene object rule's checks, for the window's reason on a map where it lists nothing. A failed read reports
        // no checks, so the window keeps its list.
        public IEnumerable<string> CheckedObjects() {
            try { return NativeSceneObjects.Checks(); }
            catch (Exception e) when (!(e is OutOfMemoryException)) { PatcherLog.Debug("The patcher couldn't read the scene object checks for the inventory: " + PatcherLog.Reason(e, useBaseException: true)); return Array.Empty<string>(); }
        }
        // Observes one component with what the last discovery learned about the rest of the scene: who references what,
        // the graph's segments and the setup holders. A discovery sets it when that knowledge is complete.
        static Func<Component, string, SceneObservation> observer;
        // The marker reference scan of the last discovery whose walk over the fields completed, or null.
        internal static ReferenceScan LastReferrers { get; private set; }
        // The object itself is read now: its components, placement, activity, bindings and problems. Without a discovery so
        // far, or when the object or its component is gone, there is no observation.
        public SceneObservation Observe(object handle, TargetIdentity identity) {
            var target = handle as GameObject;
            if (target == null || observer == null || identity == null) return null;
            var component = target.GetComponents<Component>().FirstOrDefault(c => c != null && TypeName(c) == identity.Component);
            var family = component == null ? null : NativeSceneObjects.FamilyOf(component);
            return family == null ? null : observer(component, family);
        }
        // The object an observed object stands in: its parent, which holds a crossing pad as its crossing object.
        public object HolderOf(object handle) => handle is GameObject go && go != null && go.transform.parent != null ? go.transform.parent.gameObject : null;
        public bool Present(object handle) => handle is GameObject target && target != null && target.scene.IsValid() && target.scene.isLoaded;
        // The observed components of the object's hierarchy, which holds the lights, gates and bells of a crossing, and
        // for a crossing the spans this patcher owns in its scene: a coverage edit creates and removes those.
        public IEnumerable<SceneObservation> ObserveRelated(object handle, TargetIdentity identity) {
            var target = handle as GameObject;
            if (target == null || observer == null) return null;
            // An edit of a crossing can have added or removed detection spans in this frame.
            CrossingDeviceWorld.InvalidateHolders();
            // A part's placement can change its membership and the activity of its group and siblings.
            var root = NativeSceneObjects.MembershipRoot(target) ?? target;
            var roots = new List<GameObject> { root };
            var found = new List<SceneObservation>();
            foreach (var (transform, family) in NativeSceneObjects.RelatedTransforms(root)) found.Add(observer(transform, family));
            if (Get(target, Crossing) != null && CrossingCoverageWorld.OwnedRoot(target.scene) is GameObject coverage) roots.Add(coverage);
            foreach (var hierarchy in roots)
                foreach (var component in hierarchy.GetComponentsInChildren<MonoBehaviour>(true)) {
                    if (!Loaded(component)) continue;
                    var family = NativeSceneObjects.FamilyOf(component);
                    if (family != null) found.Add(observer(component, family));
                }
            return found;
        }
        // Whether the game shifts the object with its moving origin: it shifts the transforms registered as origin
        // targets, with everything below them. A holder of data outside them, such as an equipment setup with its
        // markers, stays where it is in the scene. When no target is registered at all the registration cannot be read,
        // and every object counts as shifted, as the game's own conversion assumes.
        internal static bool MovesWithOrigin(Transform transform) {
            var targets = Helpers.WorldTransformerTargetList.Targets;
            if (targets == null || targets.Count == 0) return true;
            for (var t = transform; t != null; t = t.parent) if (targets.Contains(t)) return true;
            return false;
        }
        // The inventory shows the object's map position and Focus moves the camera to it.
        internal static Vector3 MapPosition(Transform transform) => MapPosition(transform.position, MovesWithOrigin(transform));
        internal static Vector3 MapPosition(Vector3 scene, bool movesWithOrigin) =>
            SceneCoordinates.ToMap(scene, movesWithOrigin);
        internal static Vector3 ScenePosition(Vector3 map, bool movesWithOrigin) =>
            SceneCoordinates.ToScene(map, movesWithOrigin);
        internal static Vector3 MarkPosition(Vector3 map) => SceneCoordinates.ToScene(map);
        const string Crossing = "Track.Crossings.GradeCrossingController";
        public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();
        // Whether the location sign capability is available in this load.
        readonly Func<bool> locationSignAvailable;
        internal NativeInventory(Func<bool> locationSignAvailable = null) { this.locationSignAvailable = locationSignAvailable; }
        static bool Loaded(Component c) => SceneHierarchy.Loaded(c);
        static string TypeName(Component c) => c == null ? "missing component" : c.GetType().FullName;
        static Component Get(GameObject go, string type) => SceneHierarchy.Get(go, type);
        internal static Component Parent(Component c, string type) {
            for (var t = c.transform; t != null; t = t.parent) { var found = Get(t.gameObject, type); if (found != null) return found; }
            return null;
        }
        static T Parent<T>(Component c) where T : Component {
            for (var t = c.transform; t != null; t = t.parent) { var found = t.GetComponent<T>(); if (found != null) return found; }
            return null;
        }
        static TargetIdentity ReferenceIdentity(Component c) =>
            c == null ? null : new TargetIdentity(c.gameObject.scene.name, SceneHierarchy.PathOf(c.transform), TypeName(c));
        static string Label(Component c) => c == null ? "missing" : ReferenceReadout.Target(ReferenceIdentity(c), ReferenceStatus.Observed);
        static string Text(object value) => Convert.ToString(value, CultureInfo.InvariantCulture);
        static IEnumerable<UnityEngine.Object> References(object value) {
            if (value is UnityEngine.Object obj) { if (obj != null) yield return obj; }
            else if (value is IList list) foreach (var item in list) if (item is UnityEngine.Object element && element != null) yield return element;
        }
        // The discovery in one piece: the stepped walk without its pauses, so both read the scene in the same order.
        public IEnumerable<SceneObservation> Discover() => Steps(locationSignAvailable, true).Where(observation => observation != null);
        public IEnumerable<SceneObservation> DiscoverInSteps() => Steps(locationSignAvailable, false);
        // The order and the pauses are DiscoveryWalk's: after the search for loaded components, after each component's
        // loaded check, after each owner's fields, after each component's classification and after the graph lookup. Every
        // observation is one further unit. A caller that pauses reads the scene at different times; a component destroyed
        // since the search, such as a widget of a rebuilt panel, is skipped instead of failing the walk.
        // whole is a discovery in one piece, which a snapshot is read from: single-object observation always follows it.
        // A stepped pass reads the fields over many frames, during which components come and go; when that leaves its
        // reference scan incomplete, every marker would read as unsupported. Such a pass still marks the snapshot stale
        // by its own observations, and single-object observation keeps the last complete scan, so an object observed
        // alone meanwhile is not classified by the incomplete one.
        static IEnumerable<SceneObservation> Steps(Func<bool> locationSignAvailable, bool whole) {
            // A whole discovery reads the top scene objects again; a stepped pass reuses them while the hierarchy above them stays.
            if (whole) NativeSceneObjects.Invalidate();
            // A whole discovery measures the crossing detection routes afresh; a changed track node clears them anyway.
            if (whole) CrossingDetectionTrack.Invalidate();
            CrossingDeviceWorld.InvalidateHolders();
            var incoming = new Dictionary<UnityEngine.Object, List<HierarchyReference>>(); var scanErrors = 0;
            // A reference in a field Unity does not serialize is working state of a running manager, such as a culling or
            // audio list: it appears and disappears when the camera moves or an object is inspected. It is runtime state.
            var working = new Dictionary<UnityEngine.Object, List<HierarchyReference>>();
            // One walk over the fields serves the dependency strings and the marker reference scan. Every field of every
            // owner is read once; a failed read or enumeration counts as one unreadable field for the dependencies, and
            // the marker scan applies its own relevance and fail-closed rules to the same reads.
            ReferenceScan markerReferrers = null;
            string referrerError = null;
            var culled = new Dictionary<GameObject, string>();
            // The listed objects of cullers that hide their objects now, or whose state is not known yet.
            var hidden = new HashSet<GameObject>();
            var walk = TrackMarkerWorld.ReferrerWalk((owner, field, value, error) => {
                if (error != null) { scanErrors++; return; }
                // What this patcher's own components hold, such as the object the panel revealed last, is working state
                // of the patcher and says nothing about the scene.
                if (owner.GetType().Assembly == typeof(NativeInventory).Assembly) return;
                // The objects a culler switches on and off by camera distance, read from the same walk over the fields.
                if (field.Name == "gameObjects" && owner is GameObjectCuller switcher && value is IList switched)
                {
                    var shows = false;
                    try { shows = CullingAccess.IsVisible(switcher); } catch { }
                    foreach (var item in switched) if (item is GameObject listed && listed != null) { culled[listed] = Label(switcher); if (!shows) hidden.Add(listed); }
                }
                try {
                    foreach (var reference in References(value)) {
                        // A stand-in of the shared activity holds a switch's entries for an object while an explicit
                        // disable holds it: the switch still names that object, so its dependencies stay as they were.
                        var target = (UnityEngine.Object)GroupWorld.HeldThrough(reference) ?? reference;
                        var held = field.Authored ? incoming : working;
                        if (!held.TryGetValue(target, out var refs)) held.Add(target, refs = new List<HierarchyReference>());
                        refs.Add(new HierarchyReference(ReferenceIdentity((Component)owner), field.Authored ? "Referenced by " : "Referenced at runtime by ", field: field.Name));
                    }
                } catch { scanErrors++; }
            });
            HolderIndex setups = null;
            // The loaded marker components by id, read once per discovery at the first marker that needs them. A failed
            // read is not repeated: it is logged once and each marker shows it as an inspection note.
            Func<Dictionary<string, List<Component>>> markerIds = null;
            HashSet<string> segmentIds = null;
            NativeSceneObjects.RefreshPhotoMarkers();
            string graphError = null;
            // The components of the scene, and the transforms of the top scene objects and parts, which may carry no behaviour at all.
            var steps = DiscoveryWalk.Steps<Component>(() => Resources.FindObjectsOfTypeAll<MonoBehaviour>().Cast<Component>().Concat(NativeSceneObjects.ListedTransforms()), Loaded,
                owner => {
                    if (!(owner is MonoBehaviour)) return true;
                    try { walk.Add(owner); return true; }
                    catch (Exception e) {
                        // The walk stopped early: the dependency strings are incomplete as well.
                        referrerError = PatcherLog.Reason(e, useBaseException: true); scanErrors++; walk = null;
                        return false;
                    }
                },
                () => {
                    if (walk != null) markerReferrers = walk.Finish();
                    // An object own culling took out of a culler's list for a moved part is still one that culler
                    // switches: the walk no longer finds it in the list, so the registry adds it.
                    foreach (var item in GroupWorld.HandedOver()) { culled[item.Item1] = Label(item.Item2); if (!item.Item3) hidden.Add(item.Item1); }
                    // The setups first, so the classification below never uses those of an earlier discovery.
                    NativeSceneObjects.ReadStarters();
                    LastReferrers = referrerError == null ? markerReferrers : null;
                    setups = TrackMarkerWorld.SetupHolders();
                    // The index is the discovery's until the patcher writes a marker ID; an observation after that reads
                    // it again, so the other holders of an edited marker's old and new ID are named by their IDs now.
                    Dictionary<string, List<Component>> ids = null; string idsError = null; var idsAt = -1;
                    markerIds = () => {
                        // TrackMarkerWorld.IdWrites counts every SetMarkerId, by an edit, Undo, Redo or restoration, so
                        // the cached index lives only until the next marker ID write.
                        if (ids != null && idsAt == TrackMarkerWorld.IdWrites) return ids;
                        if (idsError == null) {
                            try { idsAt = TrackMarkerWorld.IdWrites; return ids = TrackMarkerWorld.MarkerIds(); }
                            catch (Exception e) { idsError = "The scene's marker IDs couldn't be read: " + PatcherLog.Reason(e, useBaseException: true); PatcherLog.Warning(idsError + ". " + PatcherLog.ReportToAuthor); }
                        }
                        throw new InvalidOperationException(idsError);
                    };
                },
                NativeSceneObjects.FamilyOf,
                () => {
                    try {
                        var lookup = TrackGraphAccess.SegmentsLookup();
                        if (lookup == null) throw new InvalidOperationException("Track segment lookup unavailable");
                        segmentIds = new HashSet<string>(lookup.Keys.Cast<object>().Select(Text), StringComparer.Ordinal);
                    } catch (Exception e) { graphError = PatcherLog.Reason(e, useBaseException: true); }
                    if (whole || observer == null || (referrerError == null && scanErrors == 0)) observer = (component, family) => Observe(component, family, incoming, working, scanErrors, segmentIds, graphError, locationSignAvailable, markerReferrers, referrerError, setups, culled, hidden, markerIds);
                },
                (component, family) => Observe(component, family, incoming, working, scanErrors, segmentIds, graphError, locationSignAvailable, markerReferrers, referrerError, setups, culled, hidden, markerIds));
            foreach (var step in steps) yield return step;
        }
        static SceneObservation Observe(Component c, string family, Dictionary<UnityEngine.Object, List<HierarchyReference>> incoming, Dictionary<UnityEngine.Object, List<HierarchyReference>> working, int scanErrors, HashSet<string> segmentIds, string graphError, Func<bool> locationSignAvailable,
            ReferenceScan markerReferrers, string referrerError, HolderIndex setups, Dictionary<GameObject, string> culled, HashSet<GameObject> hidden, Func<Dictionary<string, List<Component>>> markerIds) {
            var go = c.gameObject; var problems = new List<InspectionProblem>(); var notes = new List<string>(); var bindings = new List<string>(); var dependencies = new List<string>();
            // The segment ids of the construction controller this entry names, for its construction segment problems.
            string[] constructionIds = null;
            ModFamilyRegistry.TryGet(SceneFamilies.Parse(family), out var modFamily);
            // The object's own active flag. What a culler switches off by camera distance is no disabling; an object
            // that is off while its culler shows its objects was switched off by the scene or by a patch.
            var enabled = AuthoredActivity.Enabled(GroupWorld.OwnActivity(go), culled.ContainsKey(go), !hidden.Contains(go));
            // What the game reads whatever the object's activity: listed as a problem also for a disabled object.
            // The circuits of the inspected crossing controller itself, by place, key and spans, for its detection checks.
            var detection = new List<Tuple<int, string, DetectionSpan[]>>();
            // The game enables and disables child behaviours while it runs, for example a crossing bell's audio player
            // by distance. Which components exist is a dependency; whether each is enabled is runtime state.
            var runtime = new List<string>();
            var components = go.GetComponentsInChildren<Component>(true);
            var hierarchyDependencies = new List<HierarchyReference>();
            var runtimeReferences = new List<HierarchyReference>();
            // A crossing pad's builder generates its mesh into a container and destroys whatever is there first. The
            // containers of every pad at or below the object count: a crossing object or a crossing controller holds pads.
            var containers = new List<Transform>();
            foreach (var held in go.GetComponentsInChildren<TrackCurveMeshBuilder>(true))
                try { var filled = CrossingAccess.MeshContainer(held); if (filled != null) containers.Add(filled); } catch { }
            foreach (var child in components) {
                if (child == null) { notes.Add("Missing script in inspected hierarchy"); continue; }
                if (child is Transform) continue;
                // An object the game created while running is not saved with the scene: the audio pool parents its
                // sources under a crossing bell while it is audible and takes them back when it is not, and pad
                // generation replaces a crossing pad's mesh objects. Such a child and everything on it is runtime state.
                var below = HierarchyDependencies.BelowContainer(child.transform, containers, t => t.parent);
                if (HierarchyDependencies.IsOutput(NativeSceneObjects.Transient(child.transform, go.transform), below)) {
                    var kind = below ? "Generated pad object" : "Runtime object";
                    runtimeReferences.Add(new HierarchyReference(ReferenceIdentity(child), kind + " ", componentState: " (" + kind.ToLowerInvariant() + ")"));
                    continue;
                }
                if (HierarchyDependencies.IsRuntimeComponent(TypeName(child))) {
                    runtimeReferences.Add(new HierarchyReference(ReferenceIdentity(child), "Runtime component ", componentState: " (runtime component)"));
                    continue;
                }
                // Which components exist, and who references them from an authored field, is a dependency; whether a
                // behaviour is enabled is runtime state, so the component carries no enabled value.
                var target = ReferenceIdentity(child);
                hierarchyDependencies.Add(new HierarchyReference(target, "Component ", componentState: ""));
                if (incoming.TryGetValue(child, out var refs)) hierarchyDependencies.AddRange(refs);
                if (child is Behaviour behaviour) {
                    var state = behaviour.enabled ? " enabled" : " disabled";
                    runtimeReferences.Add(new HierarchyReference(target, after: state, componentState: state));
                }
                if (working.TryGetValue(child, out var held)) runtimeReferences.AddRange(held);
            }
            if (incoming.TryGetValue(go, out var rootRefs)) hierarchyDependencies.AddRange(rootRefs);
            if (working.TryGetValue(go, out var rootHeld)) runtimeReferences.AddRange(rootHeld);
            if (scanErrors != 0) notes.Add("Direct-reference scan incomplete: " + scanErrors + " unreadable fields");
            void Read(Action action) { try { action(); } catch (Exception e) { notes.Add("Inspection unavailable: " + (ReferenceReadout.WindowReason(e) ?? PatcherLog.Reason(e, useBaseException: true))); } }
            var marker = c as TrackMarker ?? go.GetComponent<TrackMarker>();
            TrackLocation markerLocation = null;
            double? markerSegmentLength = null;
            string markerId = null, markerType = null;
            var connectionReferences = new List<ObservedReference>();
            var dependencyReferences = new List<ObservedReference>();
            string markerIdNote = null;
            IReadOnlyList<MarkerRegistration> registrations = null;
            // The holders of a duplicate marker ID; their lines and problem follow once the object's capability is known.
            MarkerIdHolders markerHolders = null;
            if (marker != null) Read(() => {
                var kind = markerType = Text(marker.type);
                markerId = marker.id;
                bindings.Add(SceneObservation.MarkerIdBinding(markerId, kind));
                // What the game needs from this kind's binding decides whether its state is a problem; the setups say
                // whether a new-game car placement reads it whatever its activity, and which ones do.
                var isPad = modFamily?.IsCrossingPad == true;
                var reading = NativeSceneObjects.StarterReading(marker, kind, isPad);
                // A milepost or Generic track marker that a mod placed needs the binding it got at placement.
                var need = BindingRules.NeedAt(reading.Need, SceneHierarchy.PathOf(go.transform));
                if (reading.Note != null) notes.Add(reading.Note);
                var follower = go.GetComponent<TrackRelativePosition>();
                var follows = follower != null && TrackMarkerAccess.FollowsTrackGroup(follower);
                var storedLocation = TrackMarkerAccess.SerializedLocation(marker);
                markerLocation = StoredLocation(storedLocation);
                markerSegmentLength = MarkerLocation(storedLocation, need, enabled, follows, bindings, problems, notes, segmentIds, graphError, isPad);
                // Every setup and car placement that reads a starter placement marker, with its cars and wreck setting.
                bindings.AddRange(reading.Readers);
                registrations = TrackMarkerWorld.RegistrationsOf(marker);
                // A duplicate marker ID: every holder with its activity, and the owner of each registration under the
                // marker ID, with the guard's holder set. Which components hold the marker ID is the discovery's; the rest
                // is read now. These lines lead the dependencies: the first one says why the holders are listed.
                if (markerIds != null) {
                    markerIds().TryGetValue(markerId, out var holders);
                    markerHolders = TrackMarkerWorld.HoldersOf(markerId, (holders ?? new List<Component>()).Where(Loaded)).With(registrations);
                }
            });
            var markerStatus = ReferenceReadout.Membership(markerLocation?.Segment, segmentIds);
            if (marker != null) {
                var storedRow = ObservedReference.StoredMarkerBinding(markerLocation, segmentIds);
                connectionReferences.AddRange(ObservedReference.MarkerRegistrations(registrations, segmentIds));
                dependencyReferences.Add(storedRow);
                dependencyReferences.AddRange(connectionReferences);
            }
            if (c is TrackSpan spanComponent) Read(() => {
                connectionReferences.Add(ObservedReference.ForId("Span ID", ReferenceKind.Span, spanComponent.id, ReferenceStatus.Observed));
                foreach (var pair in new[] { ("Lower", TrackMarkerAccess.SpanLower(spanComponent)), ("Upper", TrackMarkerAccess.SpanUpper(spanComponent)) }) {
                    Location(pair.Item2, pair.Item1, problems, notes, segmentIds, graphError);
                    var at = StoredLocation(pair.Item2);
                    connectionReferences.Add(ObservedReference.ForLocation(pair.Item1 + " endpoint", at, ReferenceReadout.Membership(at.Segment, segmentIds), isBinding: true));
                }
                dependencies.Add("Track graph span registration and occupancy consumers.");
            });
            var relative = c as TrackRelativePosition ?? go.GetComponent<TrackRelativePosition>();
            if (relative != null) Read(() => {
                bindings.Add("Track-relative targetTransform=" + Describe(TrackMarkerAccess.TargetTransform(relative)));
                bindings.Add("Track-relative targetOffset=" + Describe(TrackMarkerAccess.TargetOffset(relative)));
                bindings.Add("Track-relative targetAngle=" + Describe(TrackMarkerAccess.TargetAngle(relative)));
                bindings.Add("Track-relative snapToTerrain=" + Describe(TrackMarkerAccess.SnapToTerrain(relative)));
                bindings.Add("Track-relative targetActiveFollowsTrackGroup=" + Describe(TrackMarkerAccess.FollowsTrackGroup(relative)));
                bindings.Add("Track-relative _observedGroupId=" + Describe(TrackMarkerAccess.ObservedGroupId(relative)));
                dependencies.Add("Track-relative placement and track-group subscription.");
            });
            if (c is MilePost milepostComponent) Read(() => {
                bindings.Add("Milepost prefix=" + Describe(milepostComponent.prefix));
                bindings.Add("Milepost origin=" + Describe(milepostComponent.origin));
                bindings.Add("Milepost mileage=" + Describe(milepostComponent.mileage));
                dependencies.Add("Milepost origin cache and rendered display.");
            });
            if (c is TrackConstructionScenery constructionComponent) Read(() => {
                var ids = constructionComponent.segmentIds;
                if (ids == null) throw new InvalidOperationException("Construction segment IDs unavailable");
                constructionIds = ids;
                var entries = constructionComponent.entries;
                if (entries == null) throw new InvalidOperationException("Construction scenery entries unavailable");
                foreach (var entry in entries) {
                    var targets = entry.targets;
                    if (targets == null) throw new InvalidOperationException("Construction scenery targets unavailable");
                    var condition = "state=" + Text(entry.trackConstructionState) + "; condition=" + Text(entry.condition);
                    foreach (var target in targets) {
                        if (target != null) hierarchyDependencies.Add(new HierarchyReference(ReferenceIdentity(target.transform), "Construction target ", " (" + condition + ")."));
                        if (target == null) problems.Add(new InspectionProblem("Missing construction-scenery target"));
                    }
                }
                dependencies.Add("Native construction and track-group visibility control. Target placement is separate from controller placement.");
            });
            var controller = Parent<GradeCrossingController>(c);
            if (controller != null) Read(() => {
                dependencyReferences.Add(ObservedReference.ForTarget("Controller", ReferenceIdentity(controller), ReferenceStatus.Observed));
                var sets = controller.circuitSets;
                if (sets == null) throw new InvalidOperationException("Crossing circuit sets unavailable");
                int index = 0;
                // The controller itself reads the spans of its circuits, under the circuit's name on its Connections tab;
                // they are judged below (CircuitSpanChecks), once it is known whether a repair route applies. An object
                // below the controller lists the circuits and their missing roles as before. Without the track graph the
                // controller has one note.
                var own = ReferenceEquals(controller, c);
                if (own && segmentIds == null) notes.Add(CircuitSpanProblems.Unknown(graphError));
                // A duplicated crossing starts without a circuit, and no train triggers it until detection is added.
                if (own && ModObjectWorld.IsModObject(go) && sets.Count == 0) problems.Add(CircuitSpanProblems.NoDetectionProblem());
                foreach (var set in sets) {
                    string circuit = null;
                    if (own) try {
                        var island = set?.island;
                        circuit = island == null ? null : CircuitSpanProblems.CircuitKey(island.id, CrossingCoverageWorld.AdditionOf(set));
                    } catch (Exception e) { notes.Add("Inspection unavailable: " + PatcherLog.Reason(e, useBaseException: true)); }
                    var read = new DetectionSpan[CircuitCoverage.Roles.Length];
                    for (var role = 0; role < read.Length; role++) {
                        var roleName = CircuitCoverage.Roles[role];
                        TrackSpan span = set == null ? null
                            : roleName == "approachA" ? set.approachA
                            : roleName == "island" ? set.island
                            : roleName == "approachB" ? set.approachB : null;
                        connectionReferences.Add(ObservedReference.ForTarget("Circuit " + index + " " + CircuitCoverage.RoleCaption(roleName),
                            ReferenceIdentity(span), span == null ? ReferenceStatus.Missing : ReferenceStatus.Observed, "None"));
                        if (!own) { if (span == null) problems.Add(new InspectionProblem("Missing circuit " + index + " " + roleName, InspectionProblemKind.CrossingDetection)); continue; }
                        if (span == null) continue;
                        // A span that cannot be read is a note of its own, so the other spans and circuits stay listed.
                        try { read[role] = new DetectionSpan(span.id, StoredLocation(TrackMarkerAccess.SpanLower(span)), StoredLocation(TrackMarkerAccess.SpanUpper(span))); }
                        catch (Exception e) { read[role] = DetectionSpan.Unreadable(null, PatcherLog.Reason(e, useBaseException: true)); }
                    }
                    if (own) detection.Add(Tuple.Create(index, circuit, read));
                    index++;
                }
            });
            if (Get(go, CullerTypes.RendererCuller) != null) dependencies.Add("Culling registration and origin-dependent position.");
            if (Get(go, SceneObjectRules.CircleMask) != null) dependencies.Add("Terrain mask registration and generated terrain/vegetation output.");
            // A scene ground mask shapes the terrain where its object stands: families that move ground masks name their holders.
            if (modFamily != null && modFamily.MovesGroundMasks) Read(() => {
                var holders = GroundMaskWorld.Holders(go, out var flattens);
                if (holders.Count != 0) dependencies.Add(CommandBand.GroundMaskDependency(holders.Count == 1 && holders[0] == go, holders.Select(holder => holder.name), flattens, modFamily.UsesGroupEnabled, modFamily.IsTopSceneObject));
            });
            // The listed object's key, before any edit in the window can move it: where the map placed it.
            Read(() => TargetKeyCache.Of(go));
            FamilyObservationDetails details = null;
            if (modFamily != null) {
                details = new FamilyObservationDetails();
                modFamily.Observe(c, new FamilyObservationContext {
                    Read = Read,
                    MarkerReferrers = markerReferrers,
                    ReferrerError = referrerError,
                    Setups = setups,
                    LocationSignAvailable = locationSignAvailable,
                    Components = components,
                    Incoming = incoming,
                    Controller = controller,
                    Family = family,
                }, details);
                bindings.AddRange(details.Bindings);
                dependencies.AddRange(details.Dependencies);
                runtime.AddRange(details.RuntimeNotes);
                runtimeReferences.AddRange(details.RuntimeReferences);
                if (details.ConstructionIds != null) constructionIds = details.ConstructionIds;
            }
            // Crossing equipment and grouped objects sit under cullers that switch them off when the camera is far away.
            // Their activity is what the scene authored; what the cullers do now is runtime state.
            var active = go.activeInHierarchy;
            if (modFamily?.UsesGroupEnabled == true) enabled = GroupWorld.Enabled(go);
            if (modFamily?.UsesCulledActivity == true) {
                var chain = new List<KeyValuePair<bool, bool>>();
                for (var t = go.transform; t != null; t = t.parent) {
                    var switched = culled.TryGetValue(t.gameObject, out var by);
                    if (!switched && GroupWorld.SwitchesItself(t.gameObject)) { switched = true; by = GroupWorld.SimpleCullerType; }
                    // An object that own culling switches for a moved part counts as the scene or the modder set it.
                    chain.Add(new KeyValuePair<bool, bool>(GroupWorld.OwnActivity(t.gameObject), switched));
                    if (switched) runtime.Add("Culled by " + by + ": " + SceneHierarchy.PathOf(t) + " active=" + t.gameObject.activeSelf);
                }
                active = AuthoredActivity.Of(chain);
            }
            var position = go.transform.position;
            var coordinatesAvailable = false;
            Read(() => {
                // The map position is the scene position less the origin's offset. For an object the game does not shift
                // with its origin that difference changes with every origin move although nothing moved the object: its
                // position is the scene position, which is its map position at the first origin.
                position = MapPosition(go.transform);
                if (!MovesWithOrigin(go.transform)) runtime.Add("Position does not move with the world origin; it is the position in the scene.");
                coordinatesAvailable = !Single.IsNaN(position.x) && !Single.IsNaN(position.y) && !Single.IsNaN(position.z) && !Single.IsInfinity(position.x) && !Single.IsInfinity(position.y) && !Single.IsInfinity(position.z);
                if (!coordinatesAvailable) throw new InvalidOperationException("Map coordinates unavailable");
            });
            var rotation = go.transform.rotation;
            string groupPath = null;
            PartVerdict partVerdict = null;
            Read(() => partVerdict = NativeSceneObjects.PartVerdictOf(go));
            var separatePart = NativeSceneObjects.IsSeparatePart(go);
            if (!separatePart && (modFamily?.IsChildPart == true || partVerdict?.Disposition == PartDisposition.ExistingFamily)) {
                groupPath = partVerdict?.GroupPath;
                if (groupPath == null && NativeSceneObjects.MembershipRoot(go) is GameObject root) groupPath = SceneHierarchy.PathOf(root.transform);
            }
            Refusal onlyRefusal;
            string structure, operations;
            Refusal observationRefusal;
            if (details != null) {
                onlyRefusal = details.InspectionOnly;
                structure = onlyRefusal != null ? null : details.Structure;
                observationRefusal = onlyRefusal ?? details.Refusal;
                operations = onlyRefusal != null ? onlyRefusal.Detail : details.Operations;
            } else {
                onlyRefusal = CommandBand.InspectionOnlyRefusal(family, false);
                structure = null;
                observationRefusal = onlyRefusal;
                operations = onlyRefusal?.Detail;
            }
            var only = onlyRefusal?.Detail;
            var displayName = details?.DisplayName;
            var padMarkerId = details?.PadMarkerId;
            string sharedPath = null;
            // A patch names its target by scene, path and component. Where another loaded object holds those too, the
            // target adds a key (TargetKeys): the marker ID where the object holds a track marker, else its map position,
            // both as the game gave them (TargetKeyCache). The outliner numbers such objects by that position. Where the
            // key names more than one of them too, an edit would be refused as not resolving uniquely: the object says
            // so under Supported edits and offers none.
            TargetIdentity keyed = null;
            double[] gamePosition = null;
            if (details?.SkipStandardSharedPathCheck != true) Read(() => {
                var path = SceneHierarchy.PathOf(go.transform);
                // A crossbuck that a pad marker ID identifies counts the crossbucks at its path that hold that id.
                if (padMarkerId != null) {
                    if (only == null && structure != null) {
                        var crossbucks = NativeSceneObjects.Crossbucks(go.scene.name, path).Count(pair => pair.Value == padMarkerId);
                        var refused = CommandBand.SharedPathRefusal(crossbucks);
                        if (refused != null) { structure = null; operations = CommandBand.NotEditable(refused.Detail); observationRefusal = refused; sharedPath = refused.Detail; }
                    }
                    var own = TargetKeyCache.Of(go);
                    if (own?.MapPosition != null) gamePosition = own.MapPosition;
                    return;
                }
                var holders = SceneHierarchy.LoadedAt(go.scene.name, path).Where(held => held != null && Get(held, TypeName(c)) != null).ToArray();
                if (holders.Length < 2) return;
                var key = TargetKeyCache.Of(go);
                if (key?.MapPosition != null) gamePosition = key.MapPosition;
                if (only != null || structure == null) return;
                keyed = TargetKeys.For(go.scene.name, path, TypeName(c), key?.MarkerId, key?.MapPosition, holders.Length, structure);
                var named = key == null ? holders.Length : holders.Count(held => TargetKeys.Matches(keyed, TargetKeyCache.Of(held)));
                var shared = CommandBand.SharedPathRefusal(named);
                if (shared != null) { structure = null; operations = CommandBand.NotEditable(shared.Detail); observationRefusal = shared; sharedPath = shared.Detail; keyed = null; }
            });
            // What the inspection could not read or check is a note, whatever the object's activity. Of the rest, a
            // disabled object keeps only what the game reads anyway.
            if (markerHolders != null) {
                var repairable = CommandBand.SupportsMarkerId(structure);
                if (markerHolders.Duplicate) {
                    markerIdNote = markerHolders.DependencySummary(repairable);
                    dependencyReferences.AddRange(markerHolders.Ordered(go).Select(holder => ObservedReference.ForTarget(
                        holder.Registers ? "Active marker ID holder" : "Inactive marker ID holder", holder.Identity, ReferenceStatus.Observed, "Unknown")));
                }
                if (markerHolders.Problem(go, repairable, enabled: enabled && ((Behaviour)marker).enabled) is string shared) problems.Add(new InspectionProblem(shared));
            }
            // A missing construction segment is a problem where the patcher can repair it: on the top scene object of an
            // editable rail bridge group and on the editable Ela controller. Elsewhere its remark on the Connections tab
            // stays, without a problem. Like any problem it is hidden while the object is switched off itself: the game's
            // controller (a GameBehaviour) runs only while its object is active, so a disabled construction does not fail.
            if (constructionIds != null)
                connectionReferences.AddRange(constructionIds.Select(id => ObservedReference.ForId("Construction segment", ReferenceKind.Segment, id, ReferenceReadout.Membership(id, segmentIds), isBinding: true)));
            var construction = CommandBand.RepairableConstructionFindings(structure, constructionIds, segmentIds, graphError);
            problems.AddRange(construction.Problems);
            if (construction.Note != null) notes.Add(construction.Note);
            // A crossing controller's detection findings are problems where Edit circuit or Edit detection addition can
            // repair them: on a controller whose crossing coverage is editable. Any other controller lists them as
            // information with the reason. The checks read the current scene only.
            var information = new List<string>();
            if (detection.Count != 0 && CircuitSpanChecks.Judges(ReferenceEquals(controller, c), structure, details?.Refusal?.Detail ?? (onlyRefusal == null ? null : EditReasons.Short(onlyRefusal)), sharedPath, out var detectionRefusal)) Read(() => {
                IDetectionTrack track = null;
                if (segmentIds != null) try { track = CrossingDetectionTrack.Current(); } catch (Exception e) { notes.Add("Inspection unavailable: " + PatcherLog.Reason(e, useBaseException: true)); }
                foreach (var circuit in detection) {
                    var findings = CircuitSpanChecks.Findings(circuit.Item1, circuit.Item2, circuit.Item3, segmentIds, track, detectionRefusal);
                    problems.AddRange(findings.ProblemDetails);
                    notes.AddRange(findings.Notes);
                    information.AddRange(findings.Information);
                }
            });
            if (modFamily != null) modFamily.ObserveAfterSharedPath(go, structure, Read, details);
            return new SceneObservation(go, keyed ?? new TargetIdentity(go.scene.name, SceneHierarchy.PathOf(go.transform), TypeName(c), structure, padMarkerId), family,
                active, coordinatesAvailable ? new double[] { position.x, position.y, position.z } : Array.Empty<double>(), new double[] { rotation.x, rotation.y, rotation.z, rotation.w },
                bindings, dependencies.Distinct().OrderBy(x => x, StringComparer.Ordinal), Array.Empty<string>(), operations, runtime.Distinct().OrderBy(x => x, StringComparer.Ordinal), enabled, notes, only, displayName: displayName, groupPath: groupPath,
                category: details?.Category, subcategory: details?.Subcategory, bridge: details?.Bridge ?? BridgeKind.None,
                holderPath: details?.HolderPath, storage: details?.StorageName, information: information, gamePosition: gamePosition, markerLocation: markerLocation,
                markerId: markerId, markerType: markerType, markerLocationStatus: markerStatus, connectionReferences: connectionReferences, dependencyReferences: dependencyReferences,
                duplicateMarkerId: markerHolders?.Duplicate == true,
                hierarchyDependencies: OrderedReferences(hierarchyDependencies), runtimeReferences: OrderedReferences(runtimeReferences),
                coverageReferences: CoverageReferences(detection.SelectMany(circuit => circuit.Item3), segmentIds), markerIdNote: markerIdNote,
                markerIdStatus: markerHolders == null ? ReferenceStatus.Unverified : ReferenceStatus.Observed,
                problemDetails: problems, markerSegmentLength: markerSegmentLength, padLength: details?.PadLength,
                originalPadMarkerId: details?.OriginalPadMarkerId,
                holdsTrackMarkers: details?.HoldsTrackMarkers == true, patcherOwnedSpan: details?.PatcherOwnedSpan == true, crossbuck: details?.Crossbuck == true,
                separatePart: separatePart, refusal: observationRefusal);
        }
        static IEnumerable<ObservedReference> CoverageReferences(IEnumerable<DetectionSpan> spans, ISet<string> segmentIds) {
            var read = spans.Where(span => span != null).ToArray();
            foreach (var id in read.Select(span => span.Id).Where(id => id != null).Distinct(StringComparer.Ordinal))
                yield return ObservedReference.ForId("Span ID", ReferenceKind.Span, id, ReferenceStatus.Observed);
            foreach (var id in read.SelectMany(span => new[] { span.Lower?.Segment, span.Upper?.Segment }).Where(id => id != null).Distinct(StringComparer.Ordinal))
                yield return ObservedReference.ForId("Track segment", ReferenceKind.Segment, id, ReferenceReadout.Membership(id, segmentIds));
        }
        static IEnumerable<HierarchyReference> OrderedReferences(IEnumerable<HierarchyReference> references) => references
            .GroupBy(line => new { line.Target.Scene, line.Target.Path, line.Target.Component, line.Before, line.After, line.Field, line.ComponentState })
            .OrderBy(group => group.Key.Path, StringComparer.Ordinal).ThenBy(group => group.Key.Scene, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Component, StringComparer.Ordinal).ThenBy(group => group.Key.Before, StringComparer.Ordinal)
            .ThenBy(group => group.Key.Field, StringComparer.Ordinal).ThenBy(group => group.Key.After, StringComparer.Ordinal)
            .Select(group => group.First());
        // A marker's binding, judged by what the game needs from its kind. A span's two locations keep Location below.
        // A crossing pad's line also holds the length of its bound segment, which its distance counts along.
        static double? MarkerLocation(SerializableLocation location, BindingNeed need, bool enabled, bool followsGroup, List<string> bindings, List<InspectionProblem> problems, List<string> notes, HashSet<string> segmentIds, string graphError, bool pad) {
            var segment = location.segmentId ?? "";
            var resolves = String.IsNullOrWhiteSpace(segment) ? false : segmentIds == null ? (bool?)null : segmentIds.Contains(segment);
            var length = pad && resolves == true ? SegmentLength(segment) : null;
            bindings.Add("Marker segment=" + segment + "; end=" + Text(location.end) + "; distance=" + Text(location.distance)
                + (length == null ? "" : "; " + CommandBand.SegmentLengthKey + "=" + Text(length.Value)));
            var problem = BindingRules.MarkerProblem(need, enabled, segment, resolves);
            if (problem != null) problems.Add(problem);
            var unavailable = BindingRules.Unknown(need, enabled, "Marker", segment, resolves, graphError);
            if (unavailable != null) notes.Add(unavailable);
            var note = BindingRules.Note(need, enabled, segment, resolves, followsGroup);
            if (note != null) bindings.Add("Marker binding note: " + note);
            return length;
        }
        // The length of the loaded track segment with the ID, or null when the graph doesn't give it.
        static double? SegmentLength(string id) {
            try {
                var lookup = TrackGraphAccess.SegmentsLookup();
                var segment = lookup != null && lookup.Contains(id) ? lookup[id] as TrackSegment : null;
                return segment == null ? (double?)null : segment.GetLength();
            } catch (Exception e) { PatcherLog.Debug("The length of track segment " + id + " is unavailable: " + PatcherLog.Reason(e)); return null; }
        }
        // A span end as the scene stores it: segment, end and distance, without resolving it on the graph.
        static TrackLocation StoredLocation(SerializableLocation location) =>
            new TrackLocation(location.segmentId ?? "", Text(location.end).ToLowerInvariant(), location.distance);
        static void Location(SerializableLocation location, string role, List<InspectionProblem> problems, List<string> notes, HashSet<string> segmentIds, string graphError) {
            var segment = location.segmentId ?? "";
            var resolves = segmentIds == null ? (bool?)null : segmentIds.Contains(segment);
            var problem = BindingRules.Problem(BindingNeed.Required, true, role, segment, resolves);
            if (problem != null) problems.Add(new InspectionProblem(problem, InspectionProblemKind.SpanBinding));
            var unavailable = BindingRules.Unknown(BindingNeed.Required, true, role, segment, resolves, graphError);
            if (unavailable != null) notes.Add(unavailable);
            // Existence is not proof that the binding names the intended track.
        }
        static string Describe(object value) => value is Component c ? Label(c) : value is GameObject go ? Label(go.transform) : Text(value);
    }
}
