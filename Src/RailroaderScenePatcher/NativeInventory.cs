// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using RailroaderScenePatcher.Core;
using UnityEngine;

namespace RailroaderScenePatcher {
    // Reads serialized bindings and direct references, never binding/cache getters or TryApply.
    internal sealed class NativeInventory : ISteppedInspectionScene, IRelatedInspectionScene, ICheckedObjectsScene, IHolderScene {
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
        const string GameObjectCuller = CullerTypes.GameObjectCuller;
        // The equipment of a crossing whose activity the game switches by camera distance through a culler.
        static readonly HashSet<FamilyId> CulledFamilies = new HashSet<FamilyId> { FamilyId.CrossingMast, FamilyId.CrossingBell };
        const string Marker = "Track.TrackMarker", Span = "Track.TrackSpan", Relative = "Track.TrackRelativePosition";
        const string Crossing = "Track.Crossings.GradeCrossingController", Milepost = "Helpers.MilePost";
        const string StorageSynchronizer = "Scenery.BulkIndustryStorageSynchronizer";
        const string ConstructionScenery = "Game.Mow.TrackConstructionScenery", Pile = "Scenery.Pile", LogPond = SceneObjectRules.LogPond, LakeSurface = SceneObjectRules.LakeSurface;
        public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();
        // Why a board candidate cannot be edited, from the board capability; null when that capability is unavailable.
        readonly Func<GameObject, Refusal> boardRefusal;
        internal NativeInventory(Func<GameObject, Refusal> boardRefusal = null) { this.boardRefusal = boardRefusal; }
        static bool Loaded(Component c) => c != null && c.gameObject.scene.IsValid() && c.gameObject.scene.isLoaded;
        static string TypeName(Component c) => c == null ? "missing component" : c.GetType().FullName;
        static Component Get(GameObject go, string type) => TrackMarkerWorld.Get(go, type);
        internal static Component Parent(Component c, string type) {
            for (var t = c.transform; t != null; t = t.parent) { var found = Get(t.gameObject, type); if (found != null) return found; }
            return null;
        }
        static TargetIdentity ReferenceIdentity(Component c) =>
            c == null ? null : new TargetIdentity(c.gameObject.scene.name, BoardScene.PathOf(c.transform), TypeName(c));
        static string Label(Component c) => c == null ? "missing" : ReferenceReadout.Target(ReferenceIdentity(c), ReferenceStatus.Observed);
        static IEnumerable<FieldInfo> Fields(Type type) {
            for (; type != null && type != typeof(MonoBehaviour) && type != typeof(Behaviour) && type != typeof(Component); type = type.BaseType)
                foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)) yield return field;
        }
        internal static object Field(object owner, string name) {
            if (owner == null) throw new InvalidOperationException("Missing owner for " + name);
            var field = Fields(owner.GetType()).FirstOrDefault(f => f.Name == name);
            if (field == null) throw new MissingFieldException(owner.GetType().FullName, name);
            return field.GetValue(owner);
        }
        static string Text(object value) => Convert.ToString(value, CultureInfo.InvariantCulture);
        // The game logic a top scene object or part of a building with pickable toggles owns, as bindings in the order the
        // scene lists it: its own object and the objects below it down to the next part. A toggle in a part below is
        // only counted, and so is a key-value object there. A group without a toggle adds nothing.
        static void InteractiveBindings(GameObject go, GameObject root, List<string> bindings, List<string> dependencies) {
            if (!NativeSceneObjects.HoldsToggles(root)) return;
            var owned = new List<GameObject>();
            void Own(Transform t) {
                if ((t.gameObject.hideFlags & HideFlags.DontSave) != 0) return;
                owned.Add(t.gameObject);
                foreach (Transform child in t) if (!NativeSceneObjects.IsPart(child.gameObject)) Own(child);
            }
            Own(go.transform);
            int toggles = 0, holders = 0;
            foreach (var at in owned) {
                var components = at.GetComponents<Component>().Where(c => c != null).ToArray();
                var types = components.Select(TypeName).ToArray();
                foreach (var toggle in components.Where(c => TypeName(c) == CommandBand.PickableToggle)) {
                    bindings.Add(CommandBand.ToggleBinding(CommandBand.ToggleKind(types), NativeInteractiveFields.ToggleKeyOf(toggle)));
                    toggles++;
                }
                if (types.Contains(CommandBand.KeyValueObject)) {
                    var global = components.FirstOrDefault(c => TypeName(c) == CommandBand.GlobalKeyValueObject);
                    bindings.Add(CommandBand.KeyObjectBinding(global == null ? null : NativeInteractiveFields.GlobalIdOf(global)));
                    holders++;
                }
                foreach (var text in components.Where(c => TypeName(c) == CommandBand.NameTextType)) {
                    var value = text.GetType().GetProperty("text", BindingFlags.Instance | BindingFlags.Public)?.GetValue(text) as string;
                    if (!String.IsNullOrWhiteSpace(value)) bindings.Add(CommandBand.NameTextBinding(String.Join(" ", value.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)).Trim()));
                }
            }
            if (toggles != 0) dependencies.Add("Pickable toggle: clicks reach it through its collider at its current position. The game reads its state by key from the key-value object above it.");
            // What the parts below hold: disabling this object disables a key-value object there too.
            var saved = go.GetComponentsInChildren<Component>(true).Where(c => c != null && (c.gameObject.hideFlags & HideFlags.DontSave) == 0).Select(TypeName).ToArray();
            var holdersBelow = saved.Count(type => type == CommandBand.KeyValueObject) - holders;
            if (holdersBelow > 0) bindings.Add(CommandBand.KeyObjectsBelowBinding(holdersBelow));
            var below = saved.Count(type => type == CommandBand.PickableToggle) - toggles;
            if (below > 0) bindings.Add(CommandBand.TogglesBelowBinding(below));
        }
        // The storage a pile shows: the binding of the ids the synchronizer naming the pile reads it by, and its name for
        // the Object tab, by the names the game shows or by those ids while the industry or load is not known. Null for
        // a pile that no loaded synchronizer names. A log pond's logs show their storage the same way.
        internal static Tuple<string, string> PileStorage(GameObject pile) {
            var scenery = pile == null ? null : Get(pile, Pile) ?? Get(pile, LogPond);
            var type = Native.Type(StorageSynchronizer);
            if (scenery == null || type == null) return null;
            foreach (var storage in Resources.FindObjectsOfTypeAll(type).OfType<Component>().Where(c => c != null && Loaded(c)).OrderBy(c => c.GetInstanceID())) {
                if (!(Field(storage, "bulkScenery") is IEnumerable filled) || !filled.Cast<object>().Any(item => ReferenceEquals(item, scenery))) continue;
                var componentId = Text(Field(storage, "industryComponentId")); var loadId = Text(Field(storage, "loadId"));
                string industry = null, load = null;
                try {
                    var ops = Native.Read(Native.Type("Model.Ops.OpsController"), "Shared"); var dot = componentId?.IndexOf('.') ?? -1;
                    var found = ops == null || dot <= 0 ? null : Native.Call(ops, "IndustryForId", componentId.Substring(0, dot));
                    industry = found == null ? null : Text(Native.Read(found, "name"));
                } catch { }
                try { var known = Native.Call(Native.Type("Model.Ops.Definition.CarLoadLibrary"), "GetLoad", loadId); load = known == null ? null : Text(Native.Read(known, "description")); } catch { }
                return Tuple.Create(CommandBand.StorageBinding(componentId, loadId), CommandBand.StorageName(industry, load, componentId, loadId));
            }
            return null;
        }
        static IEnumerable<UnityEngine.Object> References(object value) {
            if (value is UnityEngine.Object obj) { if (obj != null) yield return obj; }
            else if (value is IList list) foreach (var item in list) if (item is UnityEngine.Object element && element != null) yield return element;
        }
        // The families other than the scene object with child objects family whose capability moves the scene ground masks at and
        // below its object.
        static bool MovesGroundMasks(FamilyId family) => family == FamilyId.TrackMarker || family == FamilyId.Bridge || family == FamilyId.Milepost || family == FamilyId.CrossingPad
            || family == FamilyId.StationMapIcon || family == FamilyId.SpawnPoint;
        // The discovery in one piece: the stepped walk without its pauses, so both read the scene in the same order.
        public IEnumerable<SceneObservation> Discover() => Steps(boardRefusal, true).Where(observation => observation != null);
        public IEnumerable<SceneObservation> DiscoverInSteps() => Steps(boardRefusal, false);
        // The order and the pauses are DiscoveryWalk's: after the search for loaded components, after each component's
        // loaded check, after each owner's fields, after each component's classification and after the graph lookup. Every
        // observation is one further unit. A caller that pauses reads the scene at different times; a component destroyed
        // since the search, such as a widget of a rebuilt panel, is skipped instead of failing the walk.
        // whole is a discovery in one piece, which a snapshot is read from: single-object observation always follows it.
        // A stepped pass reads the fields over many frames, during which components come and go; when that leaves its
        // reference scan incomplete, every marker would read as unsupported. Such a pass still marks the snapshot stale
        // by its own observations, and single-object observation keeps the last complete scan, so an object observed
        // alone meanwhile is not classified by the incomplete one.
        static IEnumerable<SceneObservation> Steps(Func<GameObject, Refusal> boardRefusal, bool whole) {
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
                if (field.Name == "gameObjects" && owner.GetType().FullName == GameObjectCuller && value is IList switched)
                {
                    var shows = false;
                    try { shows = Text(Field(owner, "_cullingState")) == "Visible"; } catch { }
                    foreach (var item in switched) if (item is GameObject listed && listed != null) { culled[listed] = Label((Component)owner); if (!shows) hidden.Add(listed); }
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
                        var graph = Native.Read(Native.Type("Track.Graph"), "Shared");
                        var lookup = Field(graph, "_segmentsLookup") as IDictionary;
                        if (lookup == null) throw new InvalidOperationException("Track segment lookup unavailable");
                        segmentIds = new HashSet<string>(lookup.Keys.Cast<object>().Select(Text), StringComparer.Ordinal);
                    } catch (Exception e) { graphError = PatcherLog.Reason(e, useBaseException: true); }
                    if (whole || observer == null || (referrerError == null && scanErrors == 0)) observer = (component, family) => Observe(component, family, incoming, working, scanErrors, segmentIds, graphError, boardRefusal, markerReferrers, referrerError, setups, culled, hidden, markerIds);
                },
                (component, family) => Observe(component, family, incoming, working, scanErrors, segmentIds, graphError, boardRefusal, markerReferrers, referrerError, setups, culled, hidden, markerIds));
            foreach (var step in steps) yield return step;
        }
        static SceneObservation Observe(Component c, string family, Dictionary<UnityEngine.Object, List<HierarchyReference>> incoming, Dictionary<UnityEngine.Object, List<HierarchyReference>> working, int scanErrors, HashSet<string> segmentIds, string graphError, Func<GameObject, Refusal> boardRefusal,
            ReferenceScan markerReferrers, string referrerError, HolderIndex setups, Dictionary<GameObject, string> culled, HashSet<GameObject> hidden, Func<Dictionary<string, List<Component>>> markerIds) {
            var go = c.gameObject; var problems = new List<InspectionProblem>(); var notes = new List<string>(); var bindings = new List<string>(); var dependencies = new List<string>();
            // The segment ids of the construction controller this entry names, for its construction segment problems.
            string[] constructionIds = null;
            var familyId = SceneFamilies.Parse(family);
            // A transform stands for a top scene object or a part of a listed group, or for the crossing object of a crossing
            // without signals.
            var crossingObject = c is Transform && familyId == FamilyId.CrossingObject;
            var part = c is Transform && !crossingObject && NativeSceneObjects.IsPart(go);
            var topObject = c is Transform && !part && !crossingObject;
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
            var builder = Native.Type("Track.TrackCurveMeshBuilder");
            if (builder != null)
                foreach (var held in go.GetComponentsInChildren(builder, true))
                    try { if (held != null && Field(held, "meshContainer") is Transform filled && filled != null) containers.Add(filled); } catch { }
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
            if (familyId == FamilyId.CrossingPad) dependencies.Add(HierarchyDependencies.GeneratedPad);
            if (incoming.TryGetValue(go, out var rootRefs)) hierarchyDependencies.AddRange(rootRefs);
            if (working.TryGetValue(go, out var rootHeld)) runtimeReferences.AddRange(rootHeld);
            if (scanErrors != 0) notes.Add("Direct-reference scan incomplete: " + scanErrors + " unreadable fields");
            void Read(Action action) { try { action(); } catch (Exception e) { notes.Add("Inspection unavailable: " + (ReferenceReadout.WindowReason(e) ?? PatcherLog.Reason(e, useBaseException: true))); } }
            var marker = TypeName(c) == Marker ? c : Get(go, Marker);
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
                var kind = markerType = Text(Field(marker, "type"));
                markerId = Text(Field(marker, "id"));
                bindings.Add(SceneObservation.MarkerIdBinding(markerId, kind));
                // What the game needs from this kind's binding decides whether its state is a problem; the setups say
                // whether a new-game car placement reads it whatever its activity, and which ones do.
                var reading = NativeSceneObjects.StarterReading(marker, kind, familyId == FamilyId.CrossingPad);
                // A milepost or Generic track marker that a mod placed needs the binding it got at placement.
                var need = BindingRules.NeedAt(reading.Need, BoardScene.PathOf(go.transform));
                if (reading.Note != null) notes.Add(reading.Note);
                var follower = Get(go, Relative);
                var follows = follower != null && Field(follower, "targetActiveFollowsTrackGroup") is bool flag && flag;
                var storedLocation = Field(marker, "_location");
                markerLocation = StoredLocation(storedLocation);
                markerSegmentLength = MarkerLocation(storedLocation, need, enabled, follows, bindings, problems, notes, segmentIds, graphError, familyId == FamilyId.CrossingPad);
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
            if (TypeName(c) == Span) Read(() => {
                connectionReferences.Add(ObservedReference.ForId("Span ID", ReferenceKind.Span, Text(Field(c, "id")), ReferenceStatus.Observed));
                foreach (var end in new[] { "Lower", "Upper" }) {
                    var location = Field(c, "_" + end.ToLowerInvariant());
                    Location(location, end, problems, notes, segmentIds, graphError);
                    var at = StoredLocation(location);
                    connectionReferences.Add(ObservedReference.ForLocation(end + " endpoint", at, ReferenceReadout.Membership(at.Segment, segmentIds), isBinding: true));
                }
                dependencies.Add("Track graph span registration and occupancy consumers.");
            });
            var relative = TypeName(c) == Relative ? c : Get(go, Relative);
            if (relative != null) Read(() => {
                foreach (var name in new[] { "targetTransform", "targetOffset", "targetAngle", "snapToTerrain", "targetActiveFollowsTrackGroup", "_observedGroupId" })
                    bindings.Add("Track-relative " + name + "=" + Describe(Field(relative, name)));
                dependencies.Add("Track-relative placement and track-group subscription.");
            });
            if (TypeName(c) == Milepost) Read(() => {
                foreach (var name in new[] { "prefix", "origin", "mileage" }) bindings.Add("Milepost " + name + "=" + Describe(Field(c, name)));
                dependencies.Add("Milepost origin cache and rendered display.");
            });
            // A spawn point names what teleport offers, its priority and the start setups that name it.
            if (TypeName(c) == SpawnPoints.Component) Read(() => {
                bindings.AddRange(SpawnPointWorld.Bindings(c));
                dependencies.Add(SpawnPoints.Dependency);
            });
            if (TypeName(c) == ConstructionScenery) Read(() => {
                var ids = Field(c, "segmentIds") as string[];
                if (ids == null) throw new InvalidOperationException("Construction segment IDs unavailable");
                constructionIds = ids;
                var entries = Field(c, "entries") as IEnumerable;
                if (entries == null) throw new InvalidOperationException("Construction scenery entries unavailable");
                foreach (var entry in entries) {
                    var targets = Field(entry, "targets") as GameObject[];
                    if (targets == null) throw new InvalidOperationException("Construction scenery targets unavailable");
                    var condition = "state=" + Text(Field(entry, "trackConstructionState")) + "; condition=" + Text(Field(entry, "condition"));
                    foreach (var target in targets) {
                        if (target != null) hierarchyDependencies.Add(new HierarchyReference(ReferenceIdentity(target.transform), "Construction target ", " (" + condition + ")."));
                        if (target == null) problems.Add(new InspectionProblem("Missing construction-scenery target"));
                    }
                }
                dependencies.Add("Native construction and track-group visibility control. Target placement is separate from controller placement.");
            });
            var controller = Parent(c, Crossing);
            if (controller != null) Read(() => {
                dependencyReferences.Add(ObservedReference.ForTarget("Controller", ReferenceIdentity(controller), ReferenceStatus.Observed));
                var sets = Field(controller, "circuitSets") as IEnumerable;
                if (sets == null) throw new InvalidOperationException("Crossing circuit sets unavailable");
                int index = 0;
                // The controller itself reads the spans of its circuits, under the circuit's name on its Connections tab;
                // they are judged below (CircuitSpanChecks), once it is known whether a repair route applies. An object
                // below the controller lists the circuits and their missing roles as before. Without the track graph the
                // controller has one note.
                var own = ReferenceEquals(controller, c);
                if (own && segmentIds == null) notes.Add(CircuitSpanProblems.Unknown(graphError));
                // A duplicated crossing starts without a circuit, and no train triggers it until detection is added.
                if (own && ModObjectWorld.IsModObject(go) && !sets.Cast<object>().Any()) problems.Add(CircuitSpanProblems.NoDetectionProblem());
                foreach (var set in sets) {
                    string circuit = null;
                    if (own) try {
                        var island = Field(set, "island") as Component;
                        circuit = island == null ? null : CircuitSpanProblems.CircuitKey(Text(Field(island, "id")), CrossingCoverageWorld.AdditionOf(set));
                    } catch (Exception e) { notes.Add("Inspection unavailable: " + PatcherLog.Reason(e, useBaseException: true)); }
                    var read = new DetectionSpan[CircuitCoverage.Roles.Length];
                    for (var role = 0; role < read.Length; role++) {
                        var span = Field(set, CircuitCoverage.Roles[role]) as Component;
                        connectionReferences.Add(ObservedReference.ForTarget("Circuit " + index + " " + CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]),
                            ReferenceIdentity(span), span == null ? ReferenceStatus.Missing : ReferenceStatus.Observed, "None"));
                        if (!own) { if (span == null) problems.Add(new InspectionProblem("Missing circuit " + index + " " + CircuitCoverage.Roles[role], InspectionProblemKind.CrossingDetection)); continue; }
                        if (span == null) continue;
                        // A span that cannot be read is a note of its own, so the other spans and circuits stay listed.
                        try { read[role] = new DetectionSpan(Text(Field(span, "id")), StoredLocation(Field(span, "_lower")), StoredLocation(Field(span, "_upper"))); }
                        catch (Exception e) { read[role] = DetectionSpan.Unreadable(null, PatcherLog.Reason(e, useBaseException: true)); }
                    }
                    if (own) detection.Add(Tuple.Create(index, circuit, read));
                    index++;
                }
            });
            if (Get(go, BoardScene.CullerType) != null) dependencies.Add("Culling registration and origin-dependent position.");
            if (Get(go, BoardScene.MaskType) != null) dependencies.Add("Terrain mask registration and generated terrain/vegetation output.");
            if (topObject) dependencies.Add("Culling and colliders of every part follow the group.");
            if (part) dependencies.Add(SceneObjectRules.PartCullingDependency);
            // A storage pile shows its industry's storage by the ids its synchronizer reads, wherever the pile stands. The
            // ids are a binding; the storage's name is presentation only.
            string storageName = null;
            if (part && Get(go, Pile) != null) Read(() => {
                var storage = PileStorage(go);
                if (storage != null) { bindings.Add(storage.Item1); storageName = storage.Item2; dependencies.Add("Industry storage display: the pile rebuilds its logs and collider at its current position."); }
            });
            // A log pond's logs show their storage as a pile does; a top scene object or part that holds them names that
            // storage for the Object tab, as presentation only.
            if ((topObject || part) && Get(go, Pile) == null) Read(() => {
                var ponds = components.Where(component => component != null && TypeName(component) == LogPond).ToArray();
                if (ponds.Length == 0) return;
                var self = ponds[0].gameObject == go;
                var storage = PileStorage(ponds[0].gameObject);
                storageName = storage?.Item2;
                bindings.AddRange(CommandBand.LogPondBindings(self, self ? 0 : ponds.Length, storage?.Item1));
                if (self) dependencies.Add("Industry storage display: the log pond lays out its logs at its current position.");
            });
            // The water mesh of a lake surface moves with its object, unless the game draws it from a static batch; the
            // native lake masks and rivers do not move.
            if ((topObject || part) && components.Any(component => component != null && TypeName(component) == LakeSurface))
                dependencies.Add(CommandBand.LakeSurfaceDependency(GroupWorld.BatchedLake(go) != null));
            // A top scene object or part that holds storage piles below it says so, for the Object tab.
            if ((topObject || part) && Get(go, Pile) == null) Read(() => {
                var piles = components.Count(component => component != null && TypeName(component) == Pile);
                if (piles != 0) bindings.Add(CommandBand.PilesBinding(piles));
            });
            // A rail bridge construction shows or hides its parts by the construction state of the track segments its
            // controller names, wherever it stands: each segment is a binding of the top scene object and of every part below the
            // controller. A segment that no longer exists keeps its id with a remark. On the top scene object, whose Connections
            // tab repairs the construction segments, it is also a problem, once the group is known to be editable below.
            if (topObject || part) Read(() => {
                var ids = GroupWorld.ConstructionSegmentsOf(go);
                if (ids == null) return;
                dependencies.Add(CommandBand.ConstructionDependency);
                constructionIds = ids;
            });
            // A scene ground mask shapes the terrain where its object stands: the part that holds it says so, and the
            // top scene object, a part above it and a marker object above it name that part. A bridge, milepost, crossing pad,
            // station map icon or spawn point moves its masks too.
            if (topObject || part || MovesGroundMasks(familyId)) Read(() => {
                var holders = GroundMaskWorld.Holders(go, out var flattens);
                if (holders.Count != 0) dependencies.Add(CommandBand.GroundMaskDependency(holders.Count == 1 && holders[0] == go, holders.Select(holder => holder.name), flattens, topObject || part, topObject));
            });
            // A building with pickable toggles: each entry names the toggles, the key-value object and the name text it
            // owns, its own object and those below it outside its parts, and counts the toggles in its parts. Other
            // groups read none of this, so their bindings stay as they were.
            if (topObject || part) Read(() => InteractiveBindings(go, topObject ? go : NativeSceneObjects.TopObjectOf(go), bindings, dependencies));
            if (familyId == FamilyId.Bridge || familyId == FamilyId.BridgeConstruction) dependencies.Add("Colliders and culling. Separate construction scenery has its own placement.");
            var icon = familyId == FamilyId.StationMapIcon;
            if (icon) dependencies.Add(StationMapIconRules.Dependency);
            // Crossing equipment sits under objects that a culler switches off when the camera is far away, so whether it
            // is active in the game changes with every camera jump. Its activity is what the scene authored: every
            // object from it upward that no culler switches is switched on. What the cullers do now is runtime state.
            var active = go.activeInHierarchy;
            // A simple culler on a top scene object switches the root itself by camera distance: what it switches is runtime
            // state, as for the cullers of crossing equipment.
            if (topObject || part) enabled = GroupWorld.Enabled(go);
            if (CulledFamilies.Contains(familyId) || topObject || part) {
                var chain = new List<KeyValuePair<bool, bool>>();
                for (var t = go.transform; t != null; t = t.parent) {
                    var switched = culled.TryGetValue(t.gameObject, out var by);
                    if (!switched && GroupWorld.SwitchesItself(t.gameObject)) { switched = true; by = GroupWorld.SimpleCullerType; }
                    // An object that own culling switches for a moved part counts as the scene or the modder set it.
                    chain.Add(new KeyValuePair<bool, bool>(GroupWorld.OwnActivity(t.gameObject), switched));
                    if (switched) runtime.Add("Culled by " + by + ": " + BoardScene.PathOf(t) + " active=" + t.gameObject.activeSelf);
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
            var board = familyId == FamilyId.LocationSign;
            Refusal refusal = board ? new Refusal(RefusalCode.State, "Board editing is unavailable") : null;
            if (board && boardRefusal != null) Read(() => refusal = boardRefusal(go));
            // Why an object of a supported family cannot be edited is no detected problem: it stands under Supported
            // edits.
            var bridge = familyId == FamilyId.Bridge;
            Refusal bridgeRefusal = null;
            if (bridge) Read(() => bridgeRefusal = BridgeWorld.PatternRefusal(go));
            var marked = familyId == FamilyId.TrackMarker;
            Refusal markerRefusal = marked ? new Refusal(RefusalCode.State, "Generic track marker editing is unavailable") : null;
            if (marked) Read(() => markerRefusal = referrerError != null ? new Refusal(RefusalCode.References, "the marker reference scan failed: " + referrerError)
                : TrackMarkerWorld.ProblemRefusal(go, markerReferrers, setups));
            var markerEditable = marked && markerRefusal == null;
            var pad = familyId == FamilyId.CrossingPad;
            Refusal padRefusal = pad ? new Refusal(RefusalCode.State, "Crossing pad editing is unavailable") : null;
            if (pad) Read(() => padRefusal = referrerError != null ? new Refusal(RefusalCode.References, "the marker reference scan failed: " + referrerError)
                : CrossingPadWorld.PadRefusal(go, markerReferrers, setups));
            var padEditable = pad && padRefusal == null;
            var milepost = familyId == FamilyId.Milepost;
            Refusal milepostRefusal = milepost ? new Refusal(RefusalCode.State, "Milepost editing is unavailable") : null;
            if (milepost) Read(() => milepostRefusal = referrerError != null ? new Refusal(RefusalCode.References, "the marker reference scan failed: " + referrerError)
                : MilepostWorld.MilepostRefusal(go, markerReferrers, setups));
            var milepostEditable = milepost && milepostRefusal == null;
            var spawnPoint = familyId == FamilyId.SpawnPoint;
            Refusal spawnRefusal = spawnPoint ? new Refusal(RefusalCode.State, "Scene spawn point editing is unavailable.") : null;
            if (spawnPoint) Read(() => spawnRefusal = SpawnPointWorld.ProblemRefusal(go));
            Refusal iconRefusal = null;
            if (icon) Read(() => iconRefusal = MapIconWorld.ProblemRefusal(go));
            Refusal groupRefusal = null; SceneObjectVerdict verdict = null;
            if (topObject) Read(() => { verdict = NativeSceneObjects.VerdictOf(go); groupRefusal = GroupWorld.ProblemRefusal(go); });
            Refusal partRefusal = null; string groupPath = null;
            PartVerdict partVerdict = null;
            Read(() => partVerdict = NativeSceneObjects.PartVerdictOf(go));
            if (part) Read(() => partRefusal = GroupWorld.PartProblemRefusal(go));
            var separatePart = NativeSceneObjects.IsSeparatePart(go);
            if (!separatePart && (part || partVerdict?.Disposition == PartDisposition.ExistingFamily)) {
                groupPath = partVerdict?.GroupPath;
                if (groupPath == null && NativeSceneObjects.MembershipRoot(go) is GameObject root) groupPath = BoardScene.PathOf(root.transform);
            }
            // An existing mast or bell that conforms to its pattern takes placement, rotation and Enabled; one that
            // does not stays listed with its reason under Supported edits.
            var mast = familyId == FamilyId.CrossingMast; var ownBell = familyId == FamilyId.CrossingBell;
            Refusal equipmentRefusal = mast || ownBell ? new Refusal(RefusalCode.State, "Existing crossing equipment editing is unavailable") : null;
            if (mast) Read(() => equipmentRefusal = CrossingDeviceWorld.MastRefusal(go));
            if (ownBell) Read(() => equipmentRefusal = CrossingDeviceWorld.BellRefusal(go));
            // A gate that stands on no light object is named by another component than a mast's target.
            if (mast && equipmentRefusal == null && TypeName(c) != ExistingEquipmentScene.MastComponent) equipmentRefusal = new Refusal(RefusalCode.Structure, "this gate does not stand on a light object, so it is not part of a mast");
            if (mast) Read(() => bindings.AddRange(CrossingDeviceWorld.Describe(go)));
            // Which culler shows the equipment is runtime state: it changes with the camera and with a move.
            if (mast || ownBell) Read(() => runtime.AddRange(CrossingDeviceWorld.CullingState(go)));
            // Who names an object above the equipment in an authored field, such as a culler's list or a map feature's
            // or a progression's switch list: those can switch the equipment with the object above it.
            // Every object up to the scene root counts: a progression list on a place's scene object can name the crossing.
            if (mast || ownBell)
                for (var t = go.transform.parent; t != null; t = t.parent)
                    if (incoming.TryGetValue(t.gameObject, out var above)) runtimeReferences.AddRange(above.Select(line =>
                        new HierarchyReference(line.Target, "Above this object, " + line.Before.ToLowerInvariant(), line.After, line.Field)));
            // A detection span, which a crossing controller holds in a circuit, belongs to that controller: crossing
            // coverage, on the controller's Connections tab, is its supported edit, and it has no placement of its own.
            GameObject spanHolder = null;
            if (familyId == FamilyId.TrackSpan) Read(() => spanHolder = CrossingDeviceWorld.HolderOf(c));
            var crossing = familyId == FamilyId.CrossingController;
            Refusal coverageRefusal = crossing ? new Refusal(RefusalCode.State, "Crossing coverage editing is unavailable") : null;
            if (crossing) Read(() => coverageRefusal = CrossingCoverageWorld.ProblemRefusal(go));
            var coverageEditable = crossing && coverageRefusal == null;
            // A construction controller on an object of its own: its construction segments are its only edit.
            var scenery = familyId == FamilyId.BridgeConstruction;
            Refusal sceneryRefusal = scenery ? ConstructionSegmentNative.RefusalDetail : null;
            // A kind no supported family covers is inspection only, which is another state than an object of a supported
            // family that cannot be edited: a Generic track marker whose type could not be read, and every family without
            // an edit. A starter placement marker is a supported kind with its own workflow.
            var starter = familyId == FamilyId.StarterPlacement;
            Refusal onlyRefusal = null;
            if (marked) Read(() => {
                var type = NativeSceneObjects.MarkerKind(marker);
                if (type != "Generic") onlyRefusal = new Refusal(RefusalCode.Family, CommandBand.NotYetSupported(type == null ? "track markers of an unknown type" : "track markers of type " + type));
            });
            else if (part || crossingObject) { }
            else if (topObject) onlyRefusal = CommandBand.GroupInspectionOnlyRefusal(verdict, family);
            else if (familyId == FamilyId.TrackSpan) onlyRefusal = CommandBand.SpanInspectionOnlyRefusal(spanHolder != null);
            else onlyRefusal = CommandBand.InspectionOnlyRefusal(family, board || bridge || pad || crossing || starter || milepost || mast || ownBell || icon || spawnPoint);
            var only = onlyRefusal?.Detail;
            if (only != null) markerEditable = false;
            var structure = only != null ? null : crossingObject ? CrossingObjectScene.Structure : part ? (partRefusal == null ? ChildObjects.Structure : null) : topObject ? (groupRefusal == null ? SceneObjects.Structure : null) : starter ? StarterPlacementScene.Structure : board ? BoardScene.Structure : bridge ? BridgeScene.Structure : markerEditable ? TrackMarkerScene.Structure : padEditable ? CrossingPadScene.Structure : milepostEditable ? MilepostScene.Structure : coverageEditable ? CrossingCoverageScene.Structure : mast && equipmentRefusal == null ? ExistingEquipmentScene.MastStructure : ownBell && equipmentRefusal == null ? ExistingEquipmentScene.BellStructure : icon && iconRefusal == null ? StationMapIconRules.Structure : spawnPoint && spawnRefusal == null ? SpawnPoints.Structure : scenery && sceneryRefusal == null ? ConstructionSceneryScene.Structure : null;
            var observationRefusal = onlyRefusal != null ? onlyRefusal
                : crossingObject ? null
                : part ? partRefusal
                : topObject ? groupRefusal
                : starter ? new Refusal(RefusalCode.Starter, StarterPlacements.ObjectSettings)
                : board ? refusal
                : bridge ? bridgeRefusal
                : marked ? markerRefusal
                : pad ? padRefusal
                : milepost ? milepostRefusal
                : mast || ownBell ? equipmentRefusal
                : spawnPoint ? spawnRefusal
                : icon ? iconRefusal
                : scenery ? sceneryRefusal
                : spanHolder != null ? new Refusal(RefusalCode.Crossing, CommandBand.DetectionSpanOperations)
                : coverageRefusal;
            var operations = only != null ? only : crossingObject ? CommandBand.CrossingObjectOperations : part ? (partRefusal == null ? CommandBand.PartOperations : CommandBand.NotEditable(partRefusal.Detail)) : topObject ? (groupRefusal == null ? (verdict?.Crossbuck == true ? CommandBand.CrossbuckOperations : CommandBand.GroupOperations) : CommandBand.NotEditable(groupRefusal.Detail)) : starter ? StarterPlacements.Operations : board ? (refusal == null ? "Move, rotate, enable, or disable this board." : CommandBand.NotEditable(refusal.Detail))
                : bridge ? (bridgeRefusal == null ? "Move, rotate, enable, or disable the bridge. Track scenery stays in place." : CommandBand.NotEditable(bridgeRefusal.Detail))
                : markerEditable ? CommandBand.MarkerOperations
                : marked ? CommandBand.NotEditable(markerRefusal.Detail)
                : padEditable ? CommandBand.PadOperations
                : pad ? CommandBand.NotEditable(padRefusal.Detail)
                : milepostEditable ? CommandBand.MilepostOperations
                : milepost ? CommandBand.NotEditable(milepostRefusal.Detail)
                : mast ? (equipmentRefusal == null ? CommandBand.MastOperations : CommandBand.NotEditable(equipmentRefusal.Detail))
                : ownBell ? (equipmentRefusal == null ? CommandBand.BellOperations : CommandBand.NotEditable(equipmentRefusal.Detail))
                : spawnPoint ? (spawnRefusal == null ? SpawnPoints.Operations : CommandBand.NotEditable(spawnRefusal.Detail))
                : icon ? (iconRefusal == null ? StationMapIconRules.Operations : CommandBand.NotEditable(iconRefusal.Detail))
                : scenery ? (sceneryRefusal == null ? CommandBand.ConstructionSceneryOperations : CommandBand.NotEditable(sceneryRefusal.Detail))
                : spanHolder != null ? CommandBand.DetectionSpanOperations
                : coverageEditable ? CommandBand.CrossingControllerOperations
                : CommandBand.NotEditable(coverageRefusal.Detail);
            string displayName = null;
            // A mast and a bell are named with their crossing, which tells the masts of several crossings apart.
            // A crossbuck is named with its crossing, and its place where crossings share a name, which tells the 52
            // crossbucks of the base map apart.
            string padMarkerId = null;
            if (topObject && verdict?.Crossbuck == true) Read(() => { padMarkerId = NativeSceneObjects.TargetPadMarkerId(go); displayName = SceneObjectRules.CrossbuckName(verdict.Path, padMarkerId, NativeSceneObjects.SharedCrossingNames()); });
            if ((mast || ownBell) && controller != null) Read(() => displayName = go.name + " at " + ExistingEquipmentPattern.CrossingPlace(controller.gameObject.name, Ancestors(controller.transform)));
            string sharedPath = null;
            // A patch names its target by scene, path and component. Where another loaded object holds those too, the
            // target adds a key (TargetKeys): the marker ID where the object holds a track marker, else its map position,
            // both as the game gave them (TargetKeyCache). The outliner numbers such objects by that position. Where the
            // key names more than one of them too, an edit would be refused as not resolving uniquely: the object says
            // so under Supported edits and offers none.
            TargetIdentity keyed = null;
            double[] gamePosition = null;
            // The listed object's key, before any edit in the window can move it: where the map placed it.
            Read(() => TargetKeyCache.Of(go));
            Read(() => {
                var path = BoardScene.PathOf(go.transform);
                // Crossing objects that share a path, as the three below Old River Rd do, are named by their pad's marker ID.
                if (crossingObject) {
                    if (CrossingObjectWorld.SharesPath(go)) padMarkerId = CrossingObjectWorld.PadMarkerId(go);
                    return;
                }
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
                var holders = BoardScene.LoadedAt(go.scene.name, path).Where(held => held != null && Get(held, TypeName(c)) != null).ToArray();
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
            if (detection.Count != 0 && CircuitSpanChecks.Judges(ReferenceEquals(controller, c), structure, coverageRefusal?.Detail ?? (onlyRefusal == null ? null : EditReasons.Short(onlyRefusal)), sharedPath, out var detectionRefusal)) Read(() => {
                IDetectionTrack track = null;
                if (segmentIds != null) try { track = CrossingDetectionTrack.Current(); } catch (Exception e) { notes.Add("Inspection unavailable: " + PatcherLog.Reason(e, useBaseException: true)); }
                foreach (var circuit in detection) {
                    var findings = CircuitSpanChecks.Findings(circuit.Item1, circuit.Item2, circuit.Item3, segmentIds, track, detectionRefusal);
                    problems.AddRange(findings.ProblemDetails);
                    notes.AddRange(findings.Notes);
                    information.AddRange(findings.Information);
                }
            });
            double? padLength = null;
            if (structure == CrossingPadScene.Structure) Read(() => {
                var builder = TrackMarkerWorld.Get(go, TrackMarkerWorld.PadBuilder);
                if (Native.Read(builder, "width") is float length && length > 0 && !Single.IsInfinity(length)) padLength = length;
            });
            return new SceneObservation(go, keyed ?? new TargetIdentity(go.scene.name, BoardScene.PathOf(go.transform), TypeName(c), structure, padMarkerId), family,
                active, coordinatesAvailable ? new double[] { position.x, position.y, position.z } : Array.Empty<double>(), new double[] { rotation.x, rotation.y, rotation.z, rotation.w },
                bindings, dependencies.Distinct().OrderBy(x => x, StringComparer.Ordinal), Array.Empty<string>(), operations, runtime.Distinct().OrderBy(x => x, StringComparer.Ordinal), enabled, notes, only, displayName: displayName, groupPath: groupPath,
                category: topObject ? verdict?.Category : crossingObject ? SceneObjectCategories.GradeCrossing : null, subcategory: topObject ? verdict?.Subcategory : null, bridge: topObject && verdict != null ? verdict.Bridge : BridgeKind.None,
                holderPath: spanHolder == null ? null : BoardScene.PathOf(spanHolder.transform), storage: storageName, information: information, gamePosition: gamePosition, markerLocation: markerLocation,
                markerId: markerId, markerType: markerType, markerLocationStatus: markerStatus, connectionReferences: connectionReferences, dependencyReferences: dependencyReferences,
                duplicateMarkerId: markerHolders?.Duplicate == true,
                hierarchyDependencies: OrderedReferences(hierarchyDependencies), runtimeReferences: OrderedReferences(runtimeReferences),
                coverageReferences: CoverageReferences(detection.SelectMany(circuit => circuit.Item3), segmentIds), markerIdNote: markerIdNote,
                markerIdStatus: markerHolders == null ? ReferenceStatus.Unverified : ReferenceStatus.Observed,
                problemDetails: problems, markerSegmentLength: markerSegmentLength, padLength: padLength,
                originalPadMarkerId: familyId == FamilyId.CrossingPad ? TargetKeyCache.Known(go)?.MarkerId : null,
                holdsTrackMarkers: verdict?.HoldsTrackMarkers == true, patcherOwnedSpan: familyId == FamilyId.TrackSpan && CrossingCoverageWorld.Owns(c), crossbuck: verdict?.Crossbuck == true,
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
        // The names of the objects that enclose a transform, from its parent upwards.
        static IReadOnlyList<string> Ancestors(Transform t) { var names = new List<string>(); for (var p = t.parent; p != null; p = p.parent) names.Add(p.name); return names; }
        // A marker's binding, judged by what the game needs from its kind. A span's two locations keep Location below.
        // A crossing pad's line also holds the length of its bound segment, which its distance counts along.
        static double? MarkerLocation(object location, BindingNeed need, bool enabled, bool followsGroup, List<string> bindings, List<InspectionProblem> problems, List<string> notes, HashSet<string> segmentIds, string graphError, bool pad) {
            var segment = Text(Field(location, "segmentId"));
            var resolves = String.IsNullOrWhiteSpace(segment) ? false : segmentIds == null ? (bool?)null : segmentIds.Contains(segment);
            var length = pad && resolves == true ? SegmentLength(segment) : null;
            bindings.Add("Marker segment=" + segment + "; end=" + Text(Field(location, "end")) + "; distance=" + Text(Field(location, "distance"))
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
                var lookup = Field(Native.Read(Native.Type("Track.Graph"), "Shared"), "_segmentsLookup") as IDictionary;
                var segment = lookup != null && lookup.Contains(id) ? lookup[id] : null;
                var length = segment?.GetType().GetMethod("GetLength", BindingFlags.Instance | BindingFlags.Public, null, Type.EmptyTypes, null)?.Invoke(segment, null);
                return length == null ? (double?)null : Convert.ToDouble(length, CultureInfo.InvariantCulture);
            } catch (Exception e) { PatcherLog.Debug("The length of track segment " + id + " is unavailable: " + PatcherLog.Reason(e)); return null; }
        }
        // A span end as the scene stores it: segment, end and distance, without resolving it on the graph.
        static TrackLocation StoredLocation(object location) =>
            new TrackLocation(Text(Field(location, "segmentId")), Text(Field(location, "end")).ToLowerInvariant(), Convert.ToDouble(Field(location, "distance"), CultureInfo.InvariantCulture));
        static void Location(object location, string role, List<InspectionProblem> problems, List<string> notes, HashSet<string> segmentIds, string graphError) {
            var segment = Text(Field(location, "segmentId"));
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
