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
    // Reads serialized bindings and direct references, never runtime getters or TryApply.
    internal sealed class NativeInventory : IInspectionScene {
        // Swallow failures here so the window keeps its list on maps with unreadable scene checks.
        public IEnumerable<string?> CheckedObjects() {
            try { return NativeSceneObjects.Checks(); }
            catch (Exception e) when (!(e is OutOfMemoryException)) { PatcherLog.Debug("The patcher couldn't read the scene object checks for the inventory: " + PatcherLog.Reason(e, useBaseException: true)); return Array.Empty<string>(); }
        }
        // Set when a full discovery finishes with referrer, segment, and setup-holder knowledge.
        static Func<Component, string, SceneObservation> observer;
        // Marker referrer scan from the last discovery whose field walk completed.
        internal static ReferenceScan LastReferrers { get; private set; }
        // Live-reads the object now; returns null before any discovery or if the object/component is gone.
        public SceneObservation Observe(object handle, TargetIdentity identity) {
            var target = handle as GameObject;
            if (target == null || observer == null || identity == null) return null;
            var component = target.GetComponents<Component>().FirstOrDefault(c => c != null && TypeName(c) == identity.Component);
            var family = component == null ? null : NativeSceneObjects.FamilyOf(component);
            return family == null ? null : observer(component, family);
        }
        public object? HolderOf(object handle) => handle is GameObject go && go != null && go.transform.parent != null ? go.transform.parent.gameObject : null;
        public bool Present(object handle) => handle is GameObject target && target != null && target.scene.IsValid() && target.scene.isLoaded;
        // Includes child components (crossing lights/gates/bells) and patcher-owned crossing spans.
        public IEnumerable<SceneObservation> ObserveRelated(object handle, TargetIdentity identity) {
            var target = handle as GameObject;
            if (target == null || observer == null) return null;
            // Crossing edits may have added or removed detection spans this frame.
            CrossingDeviceWorld.InvalidateHolders();
            // Part placement changes group/sibling membership and activity.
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
        // Transforms registered as WorldTransformerTarget move with the floating origin; when none are registered, assume all move.
        internal static bool MovesWithOrigin(Transform transform) {
            var targets = Helpers.WorldTransformerTargetList.Targets;
            if (targets == null || targets.Count == 0) return true;
            for (var t = transform; t != null; t = t.parent) if (targets.Contains(t)) return true;
            return false;
        }
        internal static Vector3 MapPosition(Transform transform) => MapPosition(transform.position, MovesWithOrigin(transform));
        internal static Vector3 MapPosition(Vector3 scene, bool movesWithOrigin) =>
            SceneCoordinates.ToMap(scene, movesWithOrigin);
        internal static Vector3 ScenePosition(Vector3 map, bool movesWithOrigin) =>
            SceneCoordinates.ToScene(map, movesWithOrigin);
        internal static Vector3 MarkPosition(Vector3 map) => SceneCoordinates.ToScene(map);
        const string Crossing = "Track.Crossings.GradeCrossingController";
        public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();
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
            if (value is GameObject go) { if (go != null) yield return go; }
            else if (value is Component comp) { if (comp != null) yield return comp; }
            else if (value is IList list)
                for (var i = 0; i < list.Count; i++) {
                    var item = list[i];
                    if (item is GameObject elementGo) { if (elementGo != null) yield return elementGo; }
                    else if (item is Component elementComp) { if (elementComp != null) yield return elementComp; }
                }
        }
        // DiscoveryWalk pauses across frames, skipping components destroyed mid-walk.
        // whole=true runs in one pass for snapshot/single-object baseline; stepped passes keep LastReferrers intact if the walk aborts.
        public IEnumerable<SceneObservation> Discover() => Steps(locationSignAvailable, true).Where(observation => observation != null);
        public IEnumerable<SceneObservation> DiscoverInSteps() => Steps(locationSignAvailable, false);
        static IEnumerable<SceneObservation> Steps(Func<bool> locationSignAvailable, bool whole) {
            // Whole discovery invalidates top-object verdicts; stepped discovery reuses them while hierarchy holds.
            if (whole) NativeSceneObjects.Invalidate();
            // Whole discovery clears cached detection routes; track node changes clear them independently.
            if (whole) CrossingDetectionTrack.Invalidate();
            CrossingDeviceWorld.InvalidateHolders();
            SceneObjectFamily.InvalidateStorage();
            SpawnPointFamily.InvalidateSetups();
            var incoming = new Dictionary<UnityEngine.Object, List<HierarchyReference>>(); var scanErrors = 0;
            // Non-serialized fields hold transient runtime manager state (culling/audio lists).
            var working = new Dictionary<UnityEngine.Object, List<HierarchyReference>>();
            // Single field walk feeds both dependency strings and marker referrer scan.
            ReferenceScan markerReferrers = null;
            string referrerError = null;
            var culled = new Dictionary<GameObject, string>();
            // Objects listed by cullers that are currently hidden or uninitialized.
            var hidden = new HashSet<GameObject>();
            var crossingControllers = new Dictionary<Transform, GradeCrossingController>();
            Component lastOwner = null;
            TargetIdentity lastOwnerIdentity = null;
            var walk = TrackMarkerWorld.ReferrerWalk((owner, field, value, error) => {
                if (error != null) { scanErrors++; return; }
                // Ignore references held by this patcher's own assemblies.
                if (owner.GetType().Assembly == typeof(NativeInventory).Assembly) return;
                if (field.Name == "gameObjects" && owner is GameObjectCuller switcher && value is IList switched)
                {
                    var shows = false;
                    try { shows = CullingAccess.IsVisible(switcher); } catch { }
                    foreach (var item in switched) if (item is GameObject listed && listed != null) { culled[listed] = Label(switcher); if (!shows) hidden.Add(listed); }
                }
                if (value == null) return;
                try {
                    foreach (var reference in References(value)) {
                        // Unwrap switch stand-ins back to the real target object so dependencies remain unchanged.
                        var target = (UnityEngine.Object)GroupWorld.HeldThrough(reference) ?? reference;
                        var held = field.Serialized ? incoming : working;
                        if (!held.TryGetValue(target, out var refs)) held.Add(target, refs = new List<HierarchyReference>());
                        var ownerComponent = (Component)owner;
                        if (!ReferenceEquals(ownerComponent, lastOwner)) {
                            lastOwner = ownerComponent;
                            lastOwnerIdentity = ReferenceIdentity(ownerComponent);
                        }
                        refs.Add(new HierarchyReference(lastOwnerIdentity, field.Serialized ? "Referenced by " : "Referenced at runtime by ", field: field.Name));
                    }
                } catch { scanErrors++; }
            });
            HolderIndex setups = null;
            // Marker ID index built lazily once per discovery; errors logged once.
            Func<Dictionary<string, List<Component>>> markerIds = null;
            HashSet<string> segmentIds = null;
            NativeSceneObjects.RefreshPhotoMarkers();
            NativeSceneObjects.RefreshSeparateConstruction();
            string graphError = null;
            var groupRefusals = new Dictionary<GameObject, Refusal>();
            Func<GameObject, Refusal> cachedGroupRefusal = root => {
                if (root == null) return GroupWorld.ProblemRefusal(null);
                if (!groupRefusals.TryGetValue(root, out var refusal)) groupRefusals[root] = refusal = GroupWorld.ProblemRefusal(root);
                return refusal;
            };
            // Include ListedTransforms because top scene objects and parts may carry no MonoBehaviour.
            var steps = DiscoveryWalk.Steps<Component>(() => Resources.FindObjectsOfTypeAll<MonoBehaviour>().Cast<Component>().Concat(NativeSceneObjects.ListedTransforms()), Loaded,
                owner => {
                    if (owner is GradeCrossingController crossingController) crossingControllers[crossingController.transform] = crossingController;
                    if (!(owner is MonoBehaviour) || owner.GetType().Assembly == typeof(NativeInventory).Assembly) return true;
                    try { walk.Add(owner); return true; }
                    catch (Exception e) {
                        // Incomplete field walk also makes dependency strings partial.
                        referrerError = PatcherLog.Reason(e, useBaseException: true); scanErrors++; walk = null;
                        return false;
                    }
                },
                () => {
                    if (walk != null) markerReferrers = walk.Finish();
                    // Re-include objects moved out of GameObjectCuller lists by own culling.
                    foreach (var item in GroupWorld.HandedOver()) { culled[item.Item1] = Label(item.Item2); if (!item.Item3) hidden.Add(item.Item1); }
                    // Refresh starter setups before classifying markers below.
                    NativeSceneObjects.ReadStarters();
                    LastReferrers = referrerError == null ? markerReferrers : null;
                    setups = TrackMarkerWorld.SetupHolders();
                    Dictionary<string, List<Component>> ids = null; string idsError = null; var idsAt = -1;
                    markerIds = () => {
                        // Cached marker ID index invalidates whenever TrackMarkerWorld.IdWrites increments.
                        if (ids != null && idsAt == TrackMarkerWorld.IdWrites) return ids;
                        if (idsError == null) {
                            try { idsAt = TrackMarkerWorld.IdWrites; return ids = TrackMarkerWorld.MarkerIds(); }
                            catch (Exception e) { idsError = "The patcher couldn't read the scene's marker IDs: " + PatcherLog.Reason(e, useBaseException: true); PatcherLog.Warning(idsError + ". " + PatcherLog.ReportToAuthor); }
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
                (component, family) => {
                    activeGroupRefusal = cachedGroupRefusal;
                    activeCrossingControllers = crossingControllers;
                    try { return Observe(component, family, incoming, working, scanErrors, segmentIds, graphError, locationSignAvailable, markerReferrers, referrerError, setups, culled, hidden, markerIds); }
                    finally { activeGroupRefusal = null; activeCrossingControllers = null; }
                });
            if (!whole) {
                // The first stepped scan after an invalidation reads the classification evidence and classifies the scene in steps
                // of their own, so the frame that finds the components doesn't also read the track and classify every object.
                foreach (var step in NativeSceneObjects.PrepareEvidence()) yield return null;
                if (!NativeSceneObjects.VerdictsRead) { NativeSceneObjects.Verdicts(); yield return null; }
            }
            foreach (var step in steps) yield return step;
        }
        // Scoped only to a single discovery Observe call; standalone Observe(handle, id) and ObserveRelated leave these null.
        static Func<GameObject, Refusal> activeGroupRefusal;
        static Dictionary<Transform, GradeCrossingController> activeCrossingControllers;
        static string RelativeChildPath(Transform root, string rootPath, Transform child) {
            if (child == root) return rootPath;
            var stack = new Stack<string>();
            for (var t = child; t != null && t != root; t = t.parent) stack.Push(ModObjectWorld.PathName(t));
            if (stack.Count == 0) return SceneHierarchy.PathOf(child);
            var sb = new System.Text.StringBuilder(rootPath.Length + stack.Count * 16);
            sb.Append(rootPath);
            while (stack.Count != 0) sb.Append('/').Append(stack.Pop());
            return sb.ToString();
        }
        static GradeCrossingController FindCrossingController(Component c) {
            var map = activeCrossingControllers;
            if (map == null) return Parent<GradeCrossingController>(c);
            if (map.Count == 0) return null;
            for (var t = c.transform; t != null; t = t.parent)
                if (map.TryGetValue(t, out var found) && found != null) return found;
            return null;
        }
        static SceneObservation Observe(Component c, string family, Dictionary<UnityEngine.Object, List<HierarchyReference>> incoming, Dictionary<UnityEngine.Object, List<HierarchyReference>> working, int scanErrors, HashSet<string> segmentIds, string graphError, Func<bool> locationSignAvailable,
            ReferenceScan markerReferrers, string referrerError, HolderIndex setups, Dictionary<GameObject, string> culled, HashSet<GameObject> hidden, Func<Dictionary<string, List<Component>>> markerIds) {
            var go = c.gameObject; var goTransform = go.transform; var goScene = go.scene.name; var goPath = SceneHierarchy.PathOf(goTransform);
            var problems = new List<InspectionProblem>(); var notes = new List<string>(); var bindings = new List<ObservedBinding>(); var dependencies = new List<string>();
            string[] constructionIds = null;
            ModFamilyRegistry.TryGet(SceneFamilies.Parse(family), out var modFamily);
            // Culler-hidden objects still count as enabled unless serialized or patched off.
            var enabled = SerializedActivity.Enabled(GroupWorld.OwnActivity(go), culled.ContainsKey(go), !hidden.Contains(go));
            // Circuit spans read from the inspected crossing controller for detection checks.
            var detection = new List<Tuple<int, string, DetectionSpan[]>>();
            // Child behaviour existence is a dependency; enabled state is runtime-driven (e.g. audio distance).
            var runtime = new List<string>();
            var components = go.GetComponentsInChildren<Component>(true);
            var hierarchyDependencies = new List<HierarchyReference>();
            var runtimeReferences = new List<HierarchyReference>();
            // Pad builders replace children inside their mesh containers; extract common components in one scan.
            List<Transform> containers = null;
            var hasOwnRendererCuller = false;
            var hasOwnCircleMask = false;
            var hasGroundMask = false;
            TrackMarker ownMarker = c as TrackMarker;
            TrackRelativePosition ownRelative = c as TrackRelativePosition;
            for (var i = 0; i < components.Length; i++) {
                var comp = components[i];
                if (comp == null) continue;
                if (comp is TrackCurveMeshBuilder held) {
                    try { var filled = CrossingAccess.MeshContainer(held); if (filled != null) { if (containers == null) containers = new List<Transform>(); containers.Add(filled); } } catch { }
                }
                if (!hasGroundMask && comp is Map.Runtime.MaskComponents.MaskComponentBase) hasGroundMask = true;
                if (comp.gameObject == go) {
                    if (ownMarker == null && comp is TrackMarker tm) ownMarker = tm;
                    if (ownRelative == null && comp is TrackRelativePosition trp) ownRelative = trp;
                    if (!hasOwnRendererCuller && comp is RendererCuller) hasOwnRendererCuller = true;
                    if (!hasOwnCircleMask && comp.GetType().FullName == SceneObjectRules.CircleMask) hasOwnCircleMask = true;
                }
            }
            Transform lastChildTransform = goTransform;
            string lastChildPath = goPath;
            for (var i = 0; i < components.Length; i++) {
                var child = components[i];
                if (child == null) { notes.Add("Missing script in inspected hierarchy"); continue; }
                if (child is Transform) continue;
                var childTransform = child.transform;
                if (childTransform != lastChildTransform) {
                    lastChildTransform = childTransform;
                    lastChildPath = RelativeChildPath(goTransform, goPath, childTransform);
                }
                // Exclude runtime-created objects (pooled audio sources, generated pad meshes) from dependencies.
                var below = containers != null && HierarchyDependencies.BelowContainer(childTransform, containers, t => t.parent);
                if (HierarchyDependencies.IsOutput(NativeSceneObjects.Transient(childTransform, goTransform), below)) {
                    var kind = below ? "Generated pad object" : "Runtime object";
                    runtimeReferences.Add(new HierarchyReference(new TargetIdentity(goScene, lastChildPath, TypeName(child)), kind + " ", componentState: " (" + kind.ToLowerInvariant() + ")"));
                    continue;
                }
                var childTypeName = TypeName(child);
                if (HierarchyDependencies.IsRuntimeComponent(childTypeName)) {
                    runtimeReferences.Add(new HierarchyReference(new TargetIdentity(goScene, lastChildPath, childTypeName), "Runtime component ", componentState: " (runtime component)"));
                    continue;
                }
                // Serialized component refs are dependencies; behaviour enabled flags are omitted as runtime state.
                var target = new TargetIdentity(goScene, lastChildPath, childTypeName);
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
            void Read(Action action) { try { action(); } catch (Exception e) { notes.Add("Inspection unavailable: " + PatcherLog.Reason(e, useBaseException: true)); } }
            var marker = ownMarker;
            TrackLocation markerLocation = null;
            double? markerSegmentLength = null;
            string markerId = null, markerType = null;
            var connectionReferences = new List<ObservedReference>();
            var markerBindings = new List<ObservedBinding>(); var setupReaders = new List<string>();
            string markerNote = null;
            var dependencyReferences = new List<ObservedReference>();
            string markerIdNote = null;
            IReadOnlyList<MarkerRegistration> registrations = null;
            MarkerIdHolders markerHolders = null;
            if (marker != null) Read(() => {
                var kind = markerType = Text(marker.type);
                markerId = marker.id;
                markerBindings.Add(SceneObservation.MarkerIdBinding(markerId, kind));
                var isPad = modFamily?.IsCrossingPad == true;
                // Starter setups determine whether inactive markers are still read by new-game car placements.
                var reading = NativeSceneObjects.StarterReading(marker, kind, isPad);
                // Mod-placed mileposts and generic markers require their placement binding.
                var need = BindingRules.NeedAt(reading.Need, goPath);
                if (reading.Note != null) notes.Add(reading.Note);
                var follows = ownRelative != null && TrackMarkerAccess.FollowsTrackGroup(ownRelative);
                var storedLocation = TrackMarkerAccess.SerializedLocation(marker);
                markerLocation = StoredLocation(storedLocation);
                markerSegmentLength = MarkerLocation(storedLocation, need, enabled, follows, markerBindings, problems, notes, segmentIds, graphError, isPad, out markerNote);
                setupReaders.AddRange(reading.Readers);
                registrations = TrackMarkerWorld.RegistrationsOf(marker);
                // Lead dependencies with duplicate marker ID holders and registration owners.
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
            var relative = ownRelative;
            if (relative != null) Read(() => {
                bindings.Add(ObservedBinding.Of("Track-relative", ("targetTransform", Describe(TrackMarkerAccess.TargetTransform(relative)))));
                bindings.Add(ObservedBinding.Of("Track-relative", ("targetOffset", Describe(TrackMarkerAccess.TargetOffset(relative)))));
                bindings.Add(ObservedBinding.Of("Track-relative", ("targetAngle", Describe(TrackMarkerAccess.TargetAngle(relative)))));
                bindings.Add(ObservedBinding.Of("Track-relative", ("snapToTerrain", Describe(TrackMarkerAccess.SnapToTerrain(relative)))));
                bindings.Add(ObservedBinding.Of("Track-relative", ("targetActiveFollowsTrackGroup", Describe(TrackMarkerAccess.FollowsTrackGroup(relative)))));
                bindings.Add(ObservedBinding.Of("Track-relative", ("_observedGroupId", Describe(TrackMarkerAccess.ObservedGroupId(relative)))));
                dependencies.Add("Track-relative placement and track-group subscription.");
            });
            if (c is MilePost milepostComponent) Read(() => {
                bindings.Add(ObservedBinding.Of("Milepost", ("prefix", Describe(milepostComponent.prefix))));
                bindings.Add(ObservedBinding.Of("Milepost", ("origin", Describe(milepostComponent.origin))));
                bindings.Add(ObservedBinding.Of("Milepost", ("mileage", Describe(milepostComponent.mileage))));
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
                        if (target == null) problems.Add(new InspectionProblem("Missing object controlled by track construction"));
                    }
                }
                dependencies.Add("Construction state and track groups control which of these objects appear. Moving the controller doesn't move its objects.");
            });
            var controller = FindCrossingController(c);
            if (controller != null) Read(() => {
                dependencyReferences.Add(ObservedReference.ForTarget("Controller", ReferenceIdentity(controller), ReferenceStatus.Observed));
                var sets = controller.circuitSets;
                if (sets == null) throw new InvalidOperationException("Crossing circuit sets unavailable");
                int index = 0;
                // Controller entries check circuit spans below via CircuitSpanChecks; child entries only list circuits.
                var own = ReferenceEquals(controller, c);
                if (own && segmentIds == null) notes.Add(CircuitSpanProblems.Unknown(graphError));
                // Duplicated crossings start without circuits and will not trigger until detection is added.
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
                        if (!own) { if (span == null) problems.Add(new InspectionProblem("Missing span for circuit " + index + ": " + CircuitCoverage.RoleCaption(roleName), InspectionProblemKind.CrossingDetection)); continue; }
                        if (span == null) continue;
                        // Keep listing remaining spans/circuits if one span fails to read.
                        try { read[role] = new DetectionSpan(span.id, StoredLocation(TrackMarkerAccess.SpanLower(span)), StoredLocation(TrackMarkerAccess.SpanUpper(span))); }
                        catch (Exception e) { read[role] = DetectionSpan.Unreadable(null, PatcherLog.Reason(e, useBaseException: true)); }
                    }
                    if (own) detection.Add(Tuple.Create(index, circuit, read));
                    index++;
                }
            });
            if (hasOwnRendererCuller) dependencies.Add("The game uses the object's scene position for culling. That position depends on the world origin.");
            if (hasOwnCircleMask) dependencies.Add("The game registers this ground mask and uses it to update terrain and vegetation.");
            // Families that move ground masks report their mask holders.
            GroundMaskHolders groundMask = null;
            if (hasGroundMask && modFamily != null && modFamily.MovesGroundMasks) Read(() => {
                var holders = GroundMaskWorld.Holders(go, out var flattens);
                if (holders.Count == 0) return;
                groundMask = new GroundMaskHolders(holders.Count == 1 && holders[0] == go, holders.Select(holder => holder.name), flattens, modFamily.UsesGroupEnabled, modFamily.IsTopSceneObject);
                dependencies.Add(groundMask.Dependency);
            });
            // Capture initial target key before window edits move the object.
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
                    GroupRefusal = activeGroupRefusal,
                }, details);
                bindings.AddRange(details.Bindings);
                dependencies.AddRange(details.Dependencies);
                runtime.AddRange(details.RuntimeNotes);
                runtimeReferences.AddRange(details.RuntimeReferences);
                if (details.ConstructionIds != null) constructionIds = details.ConstructionIds;
            }
            // Culling hides objects at range; report serialized/group activity rather than current activeInHierarchy.
            var active = go.activeInHierarchy;
            if (modFamily?.UsesGroupEnabled == true) enabled = GroupWorld.Enabled(go);
            if (modFamily?.UsesCulledActivity == true) {
                var chain = new List<KeyValuePair<bool, bool>>();
                for (var t = goTransform; t != null; t = t.parent) {
                    var switched = culled.TryGetValue(t.gameObject, out var by);
                    if (!switched && GroupWorld.SwitchesItself(t.gameObject)) { switched = true; by = GroupWorld.SimpleCullerType; }
                    // Objects switched by own culling count as serialized-active.
                    chain.Add(new KeyValuePair<bool, bool>(GroupWorld.OwnActivity(t.gameObject), switched));
                    if (switched) runtime.Add("Culled by " + by + ": " + SceneHierarchy.PathOf(t) + " active=" + t.gameObject.activeSelf);
                }
                active = SerializedActivity.Of(chain);
            }
            var position = goTransform.position;
            var coordinatesAvailable = false;
            Read(() => {
                // Non-origin-shifted objects report scene position directly so origin moves do not look like displacement.
                var movesWithOrigin = MovesWithOrigin(goTransform);
                position = MapPosition(goTransform.position, movesWithOrigin);
                if (!movesWithOrigin) runtime.Add("Position does not move with the world origin; it is the position in the scene.");
                coordinatesAvailable = !Single.IsNaN(position.x) && !Single.IsNaN(position.y) && !Single.IsNaN(position.z) && !Single.IsInfinity(position.x) && !Single.IsInfinity(position.y) && !Single.IsInfinity(position.z);
                if (!coordinatesAvailable) throw new InvalidOperationException("Map coordinates unavailable");
            });
            var rotation = go.transform.rotation;
            string groupPath = null;
            PartVerdict partVerdict = null;
            Read(() => partVerdict = NativeSceneObjects.PartVerdictOf(go));
            var separatePart = NativeSceneObjects.IsSeparatePart(go);
            var separateFrom = separatePart && NativeSceneObjects.MembershipRoot(go) is GameObject membershipRoot ? SceneHierarchy.PathOf(membershipRoot.transform) : null;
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
                onlyRefusal = ObjectOperations.InspectionOnlyRefusal(family, false);
                structure = null;
                observationRefusal = onlyRefusal;
                operations = onlyRefusal?.Detail;
            }
            var only = onlyRefusal?.Detail;
            var displayName = details?.DisplayName;
            var padMarkerId = details?.PadMarkerId;
            string sharedPath = null;
            // Disambiguate shared-path objects via TargetKeys (marker ID or initial map position from TargetKeyCache).
            TargetIdentity keyed = null;
            double[] gamePosition = null;
            if (details?.SkipStandardSharedPathCheck != true) Read(() => {
                if (padMarkerId != null) {
                    if (only == null && structure != null) {
                        var crossbucks = NativeSceneObjects.Crossbucks(go.scene.name, goPath).Count(pair => pair.Value == padMarkerId);
                        var refused = ObjectOperations.SharedPathRefusal(crossbucks);
                        if (refused != null) { structure = null; operations = ObjectOperations.NotEditable(refused.Detail); observationRefusal = refused; sharedPath = refused.Detail; }
                    }
                    var own = TargetKeyCache.Of(go);
                    if (own?.MapPosition != null) gamePosition = own.MapPosition;
                    return;
                }
                if (SceneHierarchy.HasUniquePath(go.transform)) return;
                var holders = SceneHierarchy.LoadedAt(go.scene.name, goPath).Where(held => held != null && Get(held, TypeName(c)) != null).ToArray();
                if (holders.Length < 2) return;
                var key = TargetKeyCache.Of(go);
                if (key?.MapPosition != null) gamePosition = key.MapPosition;
                if (only != null || structure == null) return;
                keyed = TargetKeys.For(go.scene.name, goPath, TypeName(c), key?.MarkerId, key?.MapPosition, holders.Length, structure);
                var named = key == null ? holders.Length : holders.Count(held => TargetKeys.Matches(keyed, TargetKeyCache.Of(held)));
                var shared = ObjectOperations.SharedPathRefusal(named);
                if (shared != null) { structure = null; operations = ObjectOperations.NotEditable(shared.Detail); observationRefusal = shared; sharedPath = shared.Detail; keyed = null; }
            });
            // Notes always appear; disabled objects keep only problems the game reads regardless of activity.
            if (markerHolders != null) {
                var repairable = ObjectOperations.SupportsMarkerId(structure);
                if (markerHolders.Duplicate) {
                    markerIdNote = markerHolders.DependencySummary(repairable);
                    dependencyReferences.AddRange(markerHolders.Ordered(go).Select(holder => ObservedReference.ForTarget(
                        holder.Registers ? "Active marker ID holder" : "Inactive marker ID holder", holder.Identity, ReferenceStatus.Observed, "Unknown")));
                }
                if (markerHolders.Problem(go, repairable, enabled: enabled && ((Behaviour)marker).enabled) is string shared) problems.Add(new InspectionProblem(shared));
            }
            // Missing construction segments are problems only where repairable (editable rail bridges/Ela); disabled GameBehaviours do not fail.
            if (constructionIds != null)
                connectionReferences.AddRange(constructionIds.Select(id => ObservedReference.ForId("Construction segment", ReferenceKind.Segment, id, ReferenceReadout.Membership(id, segmentIds), isBinding: true)));
            var construction = ConstructionSegmentEditing.RepairableConstructionFindings(structure, constructionIds, segmentIds, graphError);
            problems.AddRange(construction.Problems);
            if (construction.Note != null) notes.Add(construction.Note);
            // Crossing detection findings are problems only on coverage-editable controllers; others show them as info.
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
            var observationIdentity = keyed ?? new TargetIdentity(
                go.scene.name, goPath, TypeName(c), structure, padMarkerId);
            return new SceneObservation(
                go,
                observationIdentity,
                family,
                active,
                coordinatesAvailable ? new double[] { position.x, position.y, position.z } : Array.Empty<double>(),
                new double[] { rotation.x, rotation.y, rotation.z, rotation.w },
                bindings,
                dependencies.Distinct().OrderBy(x => x, StringComparer.Ordinal),
                Array.Empty<string>(),
                operations,
                new SceneObservationDetails {
                    MarkerBindings = markerBindings,
                    MarkerNote = markerNote,
                    SetupReaders = setupReaders,
                    RuntimeState = runtime.Distinct().OrderBy(x => x, StringComparer.Ordinal),
                    Enabled = enabled,
                    Notes = notes,
                    InspectionOnly = only,
                    GroupMoveRefusal = details?.GroupMoveRefusal,
                    DisplayName = displayName,
                    GroupPath = groupPath,
                    Category = details?.Category,
                    Kind = details?.Kind,
                    Bridge = details?.Bridge ?? BridgeKind.None,
                    HolderPath = details?.HolderPath,
                    Storage = details?.StorageName,
                    Interactive = details?.Interactive,
                    IndustryStorage = details?.IndustryStorage,
                    GroundMask = groundMask,
                    Information = information,
                    GamePosition = gamePosition,
                    MarkerLocation = markerLocation,
                    MarkerId = markerId,
                    MarkerType = markerType,
                    MarkerLocationStatus = markerStatus,
                    ConnectionReferences = connectionReferences,
                    DependencyReferences = dependencyReferences,
                    DuplicateMarkerId = markerHolders?.Duplicate == true,
                    HierarchyDependencies = OrderedReferences(hierarchyDependencies),
                    RuntimeReferences = OrderedReferences(runtimeReferences),
                    CoverageReferences = CoverageReferences(detection.SelectMany(circuit => circuit.Item3), segmentIds),
                    MarkerIdNote = markerIdNote,
                    MarkerIdStatus = markerHolders == null ? ReferenceStatus.Unverified : ReferenceStatus.Observed,
                    ProblemDetails = problems,
                    MarkerSegmentLength = markerSegmentLength,
                    PadLength = details?.PadLength,
                    OriginalPadMarkerId = details?.OriginalPadMarkerId,
                    HoldsTrackMarkers = details?.HoldsTrackMarkers == true,
                    PatcherOwnedSpan = details?.PatcherOwnedSpan == true,
                    Crossbuck = details?.Crossbuck == true,
                    SeparatePart = separatePart,
                    SeparateFrom = separateFrom,
                    Refusal = observationRefusal
                });
        }
        static IEnumerable<ObservedReference> CoverageReferences(IEnumerable<DetectionSpan> spans, ISet<string> segmentIds) {
            var read = spans.Where(span => span != null).ToArray();
            foreach (var id in read.Select(span => span.Id).Where(id => id != null).Distinct(StringComparer.Ordinal))
                yield return ObservedReference.ForId("Span ID", ReferenceKind.Span, id, ReferenceStatus.Observed);
            foreach (var id in read.SelectMany(span => new[] { span.Lower?.Segment, span.Upper?.Segment }).Where(id => id != null).Distinct(StringComparer.Ordinal))
                yield return ObservedReference.ForId("Track segment", ReferenceKind.Segment, id, ReferenceReadout.Membership(id, segmentIds));
        }
        static IEnumerable<HierarchyReference> OrderedReferences(IEnumerable<HierarchyReference> references) {
            if (references is ICollection<HierarchyReference> collection && collection.Count <= 1) return references;
            return references
                .GroupBy(line => new { line.Target.Scene, line.Target.Path, line.Target.Component, line.Before, line.After, line.Field, line.ComponentState })
                .OrderBy(group => group.Key.Path, StringComparer.Ordinal).ThenBy(group => group.Key.Scene, StringComparer.Ordinal)
                .ThenBy(group => group.Key.Component, StringComparer.Ordinal).ThenBy(group => group.Key.Before, StringComparer.Ordinal)
                .ThenBy(group => group.Key.Field, StringComparer.Ordinal).ThenBy(group => group.Key.After, StringComparer.Ordinal)
                .Select(group => group.First());
        }
        // Crossing pads include bound segment length alongside distance.
        static double? MarkerLocation(SerializableLocation location, BindingNeed need, bool enabled, bool followsGroup, List<ObservedBinding> bindings, List<InspectionProblem> problems, List<string> notes, HashSet<string> segmentIds, string graphError, bool pad, out string note) {
            var segment = location.segmentId ?? "";
            var resolves = String.IsNullOrWhiteSpace(segment) ? false : segmentIds == null ? (bool?)null : segmentIds.Contains(segment);
            var length = pad && resolves == true ? SegmentLength(segment) : null;
            var values = new List<(string, string)> { ("segment", segment), ("end", Text(location.end)), ("distance", Text(location.distance)) };
            if (length != null) values.Add((EnteredEditValues.SegmentLengthKey, Text(length.Value)));
            bindings.Add(ObservedBinding.Of("Marker", values.ToArray()));
            var problem = BindingRules.MarkerProblem(need, enabled, segment, resolves);
            if (problem != null) problems.Add(problem);
            var unavailable = BindingRules.Unknown(need, enabled, "Marker", segment, resolves, graphError);
            if (unavailable != null) notes.Add(unavailable);
            note = BindingRules.Note(need, enabled, segment, resolves, followsGroup);
            return length;
        }
        static double? SegmentLength(string id) {
            try {
                var lookup = TrackGraphAccess.SegmentsLookup();
                var segment = lookup != null && lookup.Contains(id) ? lookup[id] as TrackSegment : null;
                return segment == null ? (double?)null : segment.GetLength();
            } catch (Exception e) { PatcherLog.Debug("The length of track segment " + id + " is unavailable: " + PatcherLog.Reason(e)); return null; }
        }
        static TrackLocation StoredLocation(SerializableLocation location) =>
            new TrackLocation(location.segmentId ?? "", Text(location.end).ToLowerInvariant(), location.distance);
        static void Location(SerializableLocation location, string role, List<InspectionProblem> problems, List<string> notes, HashSet<string> segmentIds, string graphError) {
            var segment = location.segmentId ?? "";
            var resolves = segmentIds == null ? (bool?)null : segmentIds.Contains(segment);
            var problem = BindingRules.Problem(BindingNeed.Required, true, role, segment, resolves);
            if (problem != null) problems.Add(new InspectionProblem(problem, InspectionProblemKind.SpanBinding));
            var unavailable = BindingRules.Unknown(BindingNeed.Required, true, role, segment, resolves, graphError);
            if (unavailable != null) notes.Add(unavailable);
        }
        static string Describe(object value) => value is Component c ? Label(c) : value is GameObject go ? Label(go.transform) : Text(value);
    }
}
