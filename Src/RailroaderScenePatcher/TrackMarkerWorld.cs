// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RailroaderScenePatcher.Core;
using UnityEngine;

namespace RailroaderScenePatcher {
    // The Generic track-marker pattern: a scene object whose TrackMarker location names a segment, end and distance.
    // The serialized location is the relationship; the track graph's named-location bucket for that segment is its
    // registration, which the native marker adds when it is enabled and removes when it is disabled. Setting the
    // location does not change that registration, so this adapter performs the matching remove and add steps.
    // Crossing pads use CrossingPadWorld; mileposts use MilepostWorld; Crossing-type and signal markers are outside
    // this pattern. A Generic marker inside a crossing setup, such as a whistle sign, is an ordinary Generic marker.
    // A colocated TrackRelativePosition whose activity follows the track group subscribes to the graph's group event for
    // the bound segment's group. This adapter observes the group again after a rebinding and holds an explicitly disabled
    // object inactive by replacing the relative position's activation callback, so a group activation cannot reach it.
    internal class TrackMarkerWorld : ITrackMarkerWorld, IDisableRefusal, ITrackMarkerDiagnostics, IMarkerDependentReadouts, ITargetConfirmation, IPlacementPattern, IMarkerIdWorld, IModObjectMarkers {
        readonly NativeMarkerWarnings warningHistory = new NativeMarkerWarnings();
        readonly NativeCurrentWarnings currentWarnings = new NativeCurrentWarnings();
        internal const string MarkerType = "Track.TrackMarker";
        const string GraphType = "Track.Graph", SegmentType = "Track.TrackSegment", LocationType = "Track.Location";
        internal const string Relative = "Track.TrackRelativePosition", Milepost = "Helpers.MilePost";
        internal const string PadBuilder = "Track.TrackCurveMeshBuilder";
        const string MapBuilderType = "UI.Map.MapBuilder", MapLabelType = "UI.Map.MapLabel", SetupType = "Game.Progression.SetupDescriptor";
        readonly Type marker, graph, segment, location, end, culler, mapBuilder, mapLabel;
        readonly PropertyInfo markerLocation;
        readonly FieldInfo cullingToken;
        readonly MethodInfo addLabel, removeLabel, labelGroup, unsubscribe, observe;
        readonly FieldInfo groupEvent, setTargetActive;
        // The explicit-disable hold installed per relative position, so a hold can be recognised and released.
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<Component, Action<bool>> holds = new System.Runtime.CompilerServices.ConditionalWeakTable<Component, Action<bool>>();
        // Direct references to marker components, scanned at most once per frame.
        ReferenceScan referrers;
        int referrersFrame = -1;
        static GameObject enablingTarget;
        static int markerCheck;
        int referrersCheck = -1;
        protected static bool InMarkerCheck => enablingTarget != null;
        // Unity can invoke Awake and OnEnable before scene.isLoaded becomes true. All marker adapters share this scope.
        internal T DuringEnable<T>(GameObject target, Func<T> action) {
            var previous = enablingTarget;
            enablingTarget = target; markerCheck++;
            try { return action(); }
            finally { enablingTarget = previous; }
        }
        protected static bool VisibleForCheck(GameObject target) => Loaded(target) || enablingTarget != null && target != null && target.scene.IsValid();
        protected static string MarkerCheckReadiness(GameObject target) {
            if (enablingTarget == null || target == null) return null;
            if (GroundMaskWorld.Holds(target)) return "The marker's ground masks must be handled when the world loads.";
            var relative = Get(target, Relative);
            if (relative != null && Field(relative, "targetActiveFollowsTrackGroup") is bool follows && follows &&
                !(Field(relative, "_marker") is Component marker && marker != null))
                return "The marker isn't ready to follow its track group's activity.";
            return null;
        }
        internal TrackMarkerWorld() {
            marker = Native.Type(MarkerType); graph = Native.Type(GraphType); segment = Native.Type(SegmentType); location = Native.Type(LocationType);
            culler = Native.Type(BoardScene.CullerType);
            if (marker == null || graph == null || segment == null || location == null || !SceneCoordinates.Available || culler == null) throw new InvalidOperationException("Track-marker prerequisites unavailable");
            end = segment.GetNestedType("End", Native.Flags) ?? throw new MissingMemberException(SegmentType, "End");
            markerLocation = marker.GetProperty("Location", Native.Flags) ?? throw new MissingMemberException(MarkerType, "Location");
            if (markerLocation.GetSetMethod(true) == null) throw new MissingMethodException(MarkerType, "set_Location");
            foreach (var field in new[] { "id", "type", "_location", "OnLocationChanged" }) if (FieldOf(marker, field) == null) throw new MissingFieldException(MarkerType, field);
            var serializedLocation = FieldOf(marker, "_location").FieldType;
            if (FieldOf(serializedLocation, "segmentId")?.FieldType != typeof(string) || FieldOf(serializedLocation, "distance")?.FieldType != typeof(float) || FieldOf(serializedLocation, "end")?.FieldType != end)
                throw new MissingMemberException(MarkerType, "serialized location fields");
            if (marker.GetMethod("InvalidateCache", Native.Flags, null, Type.EmptyTypes, null)?.ReturnType != typeof(void)) throw new MissingMethodException(MarkerType, "InvalidateCache");
            if (marker.GetMethod("OnEnable", Native.Flags, null, Type.EmptyTypes, null)?.ReturnType != typeof(void)) throw new MissingMethodException(MarkerType, "OnEnable");
            if (FieldOf(graph, "_namedLocationsBySegmentId") == null) throw new MissingFieldException(GraphType, "_namedLocationsBySegmentId");
            foreach (var method in new[] { "GetSegment", "AddNamedLocation", "RemoveNamedLocation" }) if (graph.GetMethods(Native.Flags).Count(m => m.Name == method) != 1) throw new MissingMethodException(GraphType, method);
            if (segment.GetMethod("GetLength", Native.Flags, null, Type.EmptyTypes, null) == null || FieldOf(segment, "id") == null) throw new MissingMemberException(SegmentType, "GetLength or id");
            if (location.GetConstructor(Native.Flags, null, new[] { segment, typeof(float), end }, null) == null) throw new MissingMethodException(LocationType, ".ctor");
            SceneCoordinates.CheckHooks();
            if (culler.GetMethod("RequestUpdateCullingPosition", Native.Flags) == null) throw new MissingMethodException("Culling refresh unavailable");
            cullingToken = NativeCulling.RendererToken(culler);
            // Map labels below a marker are dimmed by the track group of that marker's location; the map builder caches that group when a label registers.
            mapBuilder = Native.Type(MapBuilderType); mapLabel = Native.Type(MapLabelType);
            if (mapBuilder == null || mapLabel == null) throw new InvalidOperationException("Map-label prerequisites unavailable");
            addLabel = mapBuilder.GetMethod("Add", Native.Flags, null, new[] { mapLabel }, null) ?? throw new MissingMethodException(MapBuilderType, "Add(MapLabel)");
            removeLabel = mapBuilder.GetMethod("Remove", Native.Flags, null, new[] { mapLabel }, null) ?? throw new MissingMethodException(MapBuilderType, "Remove(MapLabel)");
            labelGroup = mapBuilder.GetMethod("TrackGroupIdFor", Native.Flags, null, new[] { mapLabel }, null) ?? throw new MissingMethodException(MapBuilderType, "TrackGroupIdFor");
            if (FieldOf(mapBuilder, "_mapLabels") == null || mapBuilder.GetProperty("Shared", Native.Flags) == null) throw new MissingMemberException(MapBuilderType, "_mapLabels or Shared");
            // The steps for group-driven activity of the relative position and the graph's group event.
            var relative = Native.Type(Relative) ?? throw new InvalidOperationException("Track-relative position unavailable");
            foreach (var field in new[] { "targetTransform", "targetActiveFollowsTrackGroup", "_observing", "_observedGroupId" }) if (FieldOf(relative, field) == null) throw new MissingFieldException(Relative, field);
            setTargetActive = FieldOf(relative, "_setTargetActive");
            if (setTargetActive == null || setTargetActive.FieldType != typeof(Action<bool>)) throw new MissingFieldException(Relative, "_setTargetActive");
            unsubscribe = relative.GetMethod("UnsubscribeFromGroupEvents", Native.Flags, null, Type.EmptyTypes, null) ?? throw new MissingMethodException(Relative, "UnsubscribeFromGroupEvents");
            observe = relative.GetMethod("ObserveTrackGroup", Native.Flags, null, Type.EmptyTypes, null) ?? throw new MissingMethodException(Relative, "ObserveTrackGroup");
            if (relative.GetMethod("OnGraphGroupEnabledDidChange", Native.Flags) == null) throw new MissingMethodException(Relative, "OnGraphGroupEnabledDidChange");
            groupEvent = FieldOf(graph, "GroupEnabledDidChange");
            if (groupEvent == null || !typeof(Delegate).IsAssignableFrom(groupEvent.FieldType)) throw new MissingFieldException(GraphType, "GroupEnabledDidChange");
            if (FieldOf(graph, "enabledGroupIds") == null || FieldOf(segment, "groupId") == null) throw new MissingFieldException(GraphType, "enabledGroupIds or groupId");
            var setup = Native.Type(SetupType);
            if (setup == null || FieldOf(setup, "placements") == null) throw new MissingMemberException(SetupType, "placements");
        }
        public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();
        static FieldInfo FieldOf(Type type, string name) {
            for (var t = type; t != null; t = t.BaseType) { var f = t.GetField(name, Native.Flags | BindingFlags.DeclaredOnly); if (f != null) return f; }
            return null;
        }
        internal static object Field(object owner, string name) => (FieldOf(owner.GetType(), name) ?? throw new MissingFieldException(owner.GetType().FullName, name)).GetValue(owner);
        internal static bool Loaded(GameObject g) => g != null && g.scene.IsValid() && g.scene.isLoaded;
        internal static Component Get(GameObject go, string type) => go.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().FullName == type);
        static object Graph() => Native.Read(Native.Type(GraphType), "Shared") ?? throw new InvalidOperationException("The track graph is unavailable");
        // A mod object this patcher built holds a marker ID of its own, which a replacement ID changes whatever its family;
        // so does a marker in a mod object, such as a pad of a duplicated crossing.
        public bool IsModObject(object target) => ModObjectWorld.Within(target as GameObject);
        internal Component MarkerOf(object target) => ((GameObject)target).GetComponent(marker) ?? throw new InvalidOperationException("The object no longer has a track marker");
        // The loaded objects at the path that hold a marker. Starting from the marker components avoids building the path of
        // every loaded object; an object with several markers is one match, as before.
        // Crossing pads belong to the crossing-pad capability, so the two capabilities never claim the same object.
        public virtual IReadOnlyList<object> Resolve(TargetIdentity identity) => Markers(identity, Belongs);
        protected virtual bool Belongs(GameObject g) => Get(g, PadBuilder) == null;
        // The held object still exists in its loaded scene at the identity's path and still belongs to this capability.
        // This reads one object, never the scene; uniqueness is checked again by the next resolution.
        public virtual bool StillIdentifies(object target, TargetIdentity identity) {
            var g = target as GameObject;
            return g != null && identity.Component == MarkerType && Loaded(g) && g.scene.name == identity.Scene && g.GetComponent(marker) != null && Belongs(g)
                && BoardScene.PathOf(g.transform) == identity.Path;
        }
        protected IReadOnlyList<object> Markers(TargetIdentity identity, Func<GameObject, bool> belongs, string component = MarkerType) {
            if (identity.Component != component) return Array.Empty<object>();
            // The walk goes down the identity's path. While a marker is being enabled its scene is not loaded yet and the
            // scene manager does not list it: then every marker component is searched.
            bool InScope(GameObject go) => NativeSceneObjects.ScopeExclusion(go, this is StarterPlacementWorld) == null;
            if (enablingTarget == null) return BoardScene.LoadedAt(identity.Scene, identity.Path)
                .Where(g => Loaded(g) && g.GetComponent(marker) != null && InScope(g) && belongs(g)).Cast<object>().ToArray();
            return Resources.FindObjectsOfTypeAll(marker).OfType<Component>().Where(c => c != null).Select(c => c.gameObject).Distinct()
                .Where(g => VisibleForCheck(g) && g.scene.name == identity.Scene && BoardScene.PathOf(g.transform) == identity.Path
                    && InScope(g) && belongs(g)).Cast<object>().ToArray();
        }
        // The reference scan of a discovery the owner vouches for, or null. The check of a marker reads every field of
        // every loaded component, which is most of a discovery; the Scene Patcher window supplies the scan of the discovery its
        // snapshot was compared with instead. Runtime application and the check while a marker is enabled never use it.
        internal Func<ReferenceScan> KnownReferrers;
        public virtual string PatternProblem(object target) =>
            MarkerCheckReadiness(target as GameObject) ??
            Problem(target as GameObject, CurrentReferrers(), HolderIndex.Lazy(() => SetupPlacementMarkers(VisibleForCheck)), VisibleForCheck(target as GameObject));
        // Direct references to marker components from the objects the current check may see: the scan the owner vouches
        // for, or one of the scene, made at most once per frame.
        protected ReferenceScan CurrentReferrers() {
            var known = InMarkerCheck ? null : KnownReferrers?.Invoke();
            if (known != null) return known;
            var check = InMarkerCheck ? markerCheck : -1;
            if (referrersFrame != Time.frameCount || referrersCheck != check) {
                referrers = Referrers(Resources.FindObjectsOfTypeAll<MonoBehaviour>().Where(c => c != null && VisibleForCheck(c.gameObject)));
                referrersFrame = Time.frameCount; referrersCheck = check;
            }
            return referrers;
        }
        // Every direct field or list reference from a loaded component to a marker component. A relevant field that
        // cannot be read leaves the scan incomplete, which refuses every marker. An observer receives every field read of
        // the same pass, so the inventory's dependency scan needs no second walk over the fields.
        internal static ReferenceScan Referrers(IEnumerable<MonoBehaviour> owners, Action<object, ReferenceField, object, Exception> observe = null) {
            var walk = ReferrerWalk(observe);
            foreach (var owner in owners) walk.Add(owner);
            return walk.Finish();
        }
        // The same scan taken one owner at a time, for a discovery that pauses between owners.
        internal static ReferenceScan.Walk ReferrerWalk(Action<object, ReferenceField, object, Exception> observe = null) =>
            ReferenceScan.Begin(owner => Fields(owner), item => item is Component c && c != null && c.GetType().FullName == MarkerType, Describe, observe);
        // Field descriptors and their relevance per type, in declaration order from the most derived type. Type metadata
        // does not change during a load; every scan still reads each field of each owner afresh.
        static readonly Dictionary<Type, KeyValuePair<FieldInfo, bool>[]> descriptors = new Dictionary<Type, KeyValuePair<FieldInfo, bool>[]>();
        static KeyValuePair<FieldInfo, bool>[] Descriptors(Type owner) {
            if (descriptors.TryGetValue(owner, out var known)) return known;
            var found = new List<KeyValuePair<FieldInfo, bool>>();
            for (var type = owner; type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    found.Add(new KeyValuePair<FieldInfo, bool>(field, ReferenceScan.CanHold(field.FieldType, typeof(Component))));
            descriptors[owner] = known = found.ToArray();
            return known;
        }
        static IEnumerable<ReferenceField> Fields(object owner) {
            foreach (var descriptor in Descriptors(owner.GetType())) {
                var f = descriptor.Key;
                yield return new ReferenceField(f.Name, descriptor.Value, () => f.GetValue(owner), ReferenceScan.IsSerialized(f));
            }
        }
        // The markers that new-game setup car placements hold, walked in the order the per-marker check walked them: each
        // setup's placements, then each placement's marker. The walk runs once, at the first marker that reaches the check.
        internal static HolderIndex SetupHolders() => HolderIndex.Lazy(() => SetupPlacementMarkers(Loaded));
        static IEnumerable<object> SetupPlacementMarkers(Func<GameObject, bool> include) {
            foreach (var setup in Resources.FindObjectsOfTypeAll<MonoBehaviour>().Where(c => c != null && include(c.gameObject) && c.GetType().FullName == SetupType))
                if (Field(setup, "placements") is IEnumerable placements)
                    foreach (var placement in placements)
                        if (placement != null) yield return Field(placement, "marker");
        }
        // Every car placement of every loaded setup, with the setup's identifier and activity, the cars of the cut and
        // the wreck setting, in the order the setups and their placements are read. An unreadable setup throws, so a
        // discovery never classifies markers by part of the setups.
        internal static StarterSetups StarterSetups() => ReadStarterSetups(Loaded);
        protected static StarterSetups ReadStarterSetups(Func<GameObject, bool> include) {
            var found = new List<StarterCarPlacement>();
            foreach (var setup in Resources.FindObjectsOfTypeAll<MonoBehaviour>().Where(c => c != null && include(c.gameObject) && c.GetType().FullName == SetupType)) {
                var name = Field(setup, "identifier") as string;
                var active = setup.gameObject.activeInHierarchy;
                var placements = (Field(setup, "placements") as IEnumerable)?.Cast<object>().ToArray() ?? new object[0];
                for (var i = 0; i < placements.Length; i++) {
                    var placement = placements[i];
                    if (placement == null) continue;
                    var cars = Field(placement, "carIdentifier") as string[];
                    found.Add(new StarterCarPlacement(String.IsNullOrEmpty(name) ? setup.gameObject.name : name, active, i, placements.Length, Field(placement, "marker"), cars, Field(placement, "wreck") is bool wreck && wreck, placement,
                        () => Field(placement, "wreck") is bool current && current));
                }
            }
            return new StarterSetups(found);
        }
        static string Describe(object owner) => owner is Component c && c != null ? c.GetType().FullName + " on " + BoardScene.PathOf(c.transform) : System.Convert.ToString(owner);
        // Why the object does not conform to the supported Generic-marker pattern, or null. Shared with the inventory,
        // which supplies the reference scan and setup index of its discovery.
        // The pattern without the consumer scans, for an update that changes only the placement of a held object.
        public virtual string PlacementProblem(object target) => Problem(target as GameObject, null, null, ReferenceEquals(target, enablingTarget), true);
        internal static Refusal ProblemRefusal(GameObject go, ReferenceScan references, HolderIndex setups, bool enabling = false, bool placementOnly = false) {
            if (!Loaded(go) && !(enabling && go != null && go.scene.IsValid())) return new Refusal(RefusalCode.Scene, "The track marker's scene isn't loaded");
            var markers = go.GetComponents<Component>().Where(c => c != null && c.GetType().FullName == MarkerType).ToArray();
            var m = markers.Length == 1 ? markers[0] : null;
            var shape = new MarkerShape(markers.Length, go.GetComponents<Component>().Any(c => c == null), Get(go, Milepost) != null, Get(go, PadBuilder) != null,
                m == null ? null : System.Convert.ToString(Field(m, "type")));
            var refusal = MarkerPattern.RefusalDetail(shape);
            if (refusal != null) return refusal;
            return ConsumersRefusal(go, m, references, setups, (owner, field) => owner is Component c && c.gameObject == go && c.GetType().FullName == Relative && field == "_marker", placementOnly);
        }
        internal static string Problem(GameObject go, ReferenceScan references, HolderIndex setups, bool enabling = false, bool placementOnly = false) =>
            ProblemRefusal(go, references, setups, enabling, placementOnly)?.Detail;
        // The consumer checks shared by the Generic-marker and crossing-pad patterns: the marker's ID, location listeners,
        // group-driven activity, new-game car placements and direct holders other than the allowed colocated ones.
        // A placement-only check reads this object alone: the setup placements and the direct-reference scan concern
        // consumers of the marker's location, which a placement update does not change.
        internal static Refusal ConsumersRefusal(GameObject go, Component m, ReferenceScan references, HolderIndex setups, Func<object, string, bool> allowed, bool placementOnly = false, Func<Delegate, bool> allowedListener = null) {
            if (String.IsNullOrWhiteSpace(Field(m, "id") as string)) return new Refusal(RefusalCode.Structure, "The marker has no ID, so the patcher cannot find its track location");
            // A listener of location changes is a dependent consumer this adapter does not refresh, unless the pattern owns it.
            if (Field(m, "OnLocationChanged") is Delegate listeners && listeners.GetInvocationList().Any(l => allowedListener == null || !allowedListener(l))) return new Refusal(RefusalCode.Structure, "Another component consumes this marker's location changes; its dependent state is not supported");
            var relative = Get(go, Relative);
            if (relative != null && Field(relative, "targetActiveFollowsTrackGroup") is bool follows && follows) {
                // The adapter supports a follower whose relative position activates this object itself, through the native step or the hold.
                if (!ReferenceEquals(Field(relative, "targetTransform"), go.transform)) return new Refusal(RefusalCode.TrackGroupActivity, "The object's activity follows a track group through another object; only a follower that activates itself is supported");
                if (Field(relative, "_setTargetActive") is Delegate callback && !(callback.Target is HoldTarget)) return new Refusal(RefusalCode.Structure, "Another component replaced the track-group activation of this object; that consumer is not supported");
            }
            // A new-game setup car placement reads its marker's location when the setup runs: the starter placement
            // workflow edits that location with the whole car cut, so this capability leaves the marker alone.
            if (placementOnly) return null;
            if ((setups ?? SetupHolders()).Holds(m)) return new Refusal(RefusalCode.Structure, StarterPlacements.MarkerCapabilityRefusal);
            // The colocated relative position holds its marker; any other holder of the component may cache what it read.
            if (references == null) return new Refusal(RefusalCode.References, "The direct-reference scan is unavailable; other holders of this marker are unknown");
            return references.RefusalDetail(m, allowed, Describe);
        }
        internal static string Consumers(GameObject go, Component m, ReferenceScan references, HolderIndex setups, Func<object, string, bool> allowed, bool placementOnly = false, Func<Delegate, bool> allowedListener = null) =>
            ConsumersRefusal(go, m, references, setups, allowed, placementOnly, allowedListener)?.Detail;
        // The native marker location (a boxed Track.Location), or null when it does not resolve.
        protected object ResolvedLocation(object target) => markerLocation.GetValue(MarkerOf(target));
        public TrackLocation Location(object target) {
            var serialized = Field(MarkerOf(target), "_location");
            var id = Field(serialized, "segmentId") as string;
            if (String.IsNullOrEmpty(id)) return null;
            return new TrackLocation(id, End(Field(serialized, "end")), (float)Field(serialized, "distance"));
        }
        static string End(object value) => System.Convert.ToString(value) == "A" ? "a" : "b";
        object Segment(string id) => Native.Call(Graph(), "GetSegment", id);
        // Segment IDs are the keys of the graph's segment lookup, so a loaded segment is either unique or missing.
        public IReadOnlyList<double> SegmentLengths(string id) {
            var found = Segment(id);
            return found == null ? Array.Empty<double>() : new double[] { (float)Native.Call(found, "GetLength") };
        }
        public IReadOnlyList<MarkerRegistration> Registrations(object target) => RegistrationsOf(MarkerOf(target));
        // Every graph entry under the marker's ID. An entry that a scene marker holding the ID registered names that
        // marker's object as its owner, in a loaded scene or not, so the entry of another holder of a duplicate marker ID
        // is told apart from this marker's.
        internal static IReadOnlyList<MarkerRegistration> RegistrationsOf(Component m) {
            var id = (string)Field(m, "id");
            var result = new List<MarkerRegistration>();
            foreach (DictionaryEntry bucket in (IDictionary)Field(Graph(), "_namedLocationsBySegmentId")) {
                var entries = (IDictionary)bucket.Value;
                if (!entries.Contains(id)) continue;
                var named = entries[id];
                var at = Field(named, "Location");
                var owner = Field(named, "ObjectValue");
                var seg = Field(at, "segment");
                var holder = owner as Component;
                var ownerObject = holder != null && holder.GetType().FullName == MarkerType && Field(holder, "id") as string == id ? holder.gameObject : null;
                result.Add(new MarkerRegistration((string)bucket.Key, new TrackLocation(seg == null ? null : (string)Field(seg, "id"), End(Field(at, "end")), (float)Field(at, "distance")), ReferenceEquals(owner, m),
                    ownerObject, ownerObject == null ? null : Name(ownerObject),
                    ownerObject == null ? null : new TargetIdentity(ownerObject.scene.name, BoardScene.PathOf(ownerObject.transform), MarkerType)));
            }
            return result;
        }
        // Every scene marker the current check may see that holds the marker's ID: the game removes a registration by ID
        // from all of them. Outside the check of a marker being enabled, these are the loaded markers, as the inventory
        // sees them. The relationship completes the set with the owners of the registrations under the ID.
        public MarkerIdHolders IdHolders(object target) =>
            HoldersOf((string)Field(MarkerOf(target), "id"), Resources.FindObjectsOfTypeAll(marker).OfType<Component>().Where(c => c != null && VisibleForCheck(c.gameObject)));
        static string Name(GameObject g) => g.scene.name + "/" + BoardScene.PathOf(g.transform);
        // The holders of an ID among these marker components: one holder per object, however many of its markers hold
        // the ID, each named by its scene and path.
        internal static MarkerIdHolders HoldersOf(string id, IEnumerable<Component> markers) =>
            new MarkerIdHolders(id, markers.Where(c => c != null && Field(c, "id") as string == id).GroupBy(c => c.gameObject)
                .Select(g => new MarkerIdHolder(g.Key, Name(g.Key), g.Any(c => ((Behaviour)c).isActiveAndEnabled),
                    new TargetIdentity(g.Key.scene.name, BoardScene.PathOf(g.Key.transform), MarkerType))));
        // The holder set of the guard for the inventory: the holders of the marker's ID among the discovery's loaded
        // markers, completed by the owners of its registrations, as the relationship completes IdHolders.
        internal static MarkerIdHolders HolderSet(Component m, IEnumerable<Component> markers) => HoldersOf((string)Field(m, "id"), markers).With(RegistrationsOf(m));
        // The loaded marker components by ID, read once per discovery.
        internal static Dictionary<string, List<Component>> MarkerIds() {
            var ids = new Dictionary<string, List<Component>>(StringComparer.Ordinal);
            var type = Native.Type(MarkerType);
            if (type == null) return ids;
            foreach (var c in Resources.FindObjectsOfTypeAll(type).OfType<Component>()) {
                if (c == null || !Loaded(c.gameObject) || !(Field(c, "id") is string id) || String.IsNullOrEmpty(id)) continue;
                if (!ids.TryGetValue(id, out var holders)) ids.Add(id, holders = new List<Component>());
                holders.Add(c);
            }
            return ids;
        }
        public bool Registers(object target) {
            var m = MarkerOf(target);
            // An enabled component can still be waiting for its first OnEnable. The original check owns that registration.
            return ((Behaviour)m).isActiveAndEnabled && (enablingTarget == null || NativeRepairHooks.HasChecked(m) ||
                Registrations(target).Any(entry => entry.HoldsMarker));
        }
        public void SetLocation(object target, TrackLocation value) {
            // Preserve captured missing references; resolved locations use the native setter and its cache notifications.
            NativeMarkerLocation.Write(MarkerOf(target), value, value == null ? null : Segment(value.Segment), location, end);
        }
        // Crossing pads share this: a pad marker emits the same native warning for a binding that is not on the track.
        public void AfterVerifiedState(object target) {
            if (enablingTarget != null) return;
            string markerId = null;
            try {
                var m = MarkerOf(target);
                var id = markerId = (string)Field(m, "id");
                if (String.IsNullOrEmpty(id) || Resources.FindObjectsOfTypeAll(marker).OfType<Component>().Count(c => c != null && c.gameObject.scene.IsValid() && (string)Field(c, "id") == id) != 1) return;
                var resolved = markerLocation.GetValue(m);
                var valid = resolved != null && (bool)Native.Read(resolved, "IsValid");
                // A missing segment still has a serialized reference; an explicit detach does not.
                var serializedReference = Location(target);
                warningHistory.Verified(target, valid, Registers(target) && serializedReference != null, currentWarnings, () => {
                    var collector = Game.Diagnostics.MessageCollector.Shared;
                    if (collector == null) return null;
                    var serialized = Field(m, "_location");
                    var description = "Track marker " + Field(m, "id") + " is not on the track at " + Field(serialized, "segmentId") + " + " + ((float)Field(serialized, "distance")).ToString("F1", System.Globalization.CultureInfo.CurrentCulture) + "m and will have no effect.";
                    var emitted = new List<CurrentWarning>();
                    Action<Game.Diagnostics.DiagnosticMessage> observe = message => {
                        if (message.Severity == Game.Diagnostics.MessageSeverity.Warning && message.Source == "System" && message.DeduplicationKey == (string)Field(m, "id") && message.Originator == m.name && message.Description == description)
                            emitted.Add(NativeCurrentWarnings.Snapshot(message));
                    };
                    collector.OnMessageAdded += observe; collector.OnMessageUpdated += observe;
                    try { NativeRepairHooks.CheckRestoredBinding(m, () => Native.Call(m, "OnEnable")); }
                    finally { collector.OnMessageAdded -= observe; collector.OnMessageUpdated -= observe; }
                    return emitted.Count == 1 ? emitted[0] : null;
                });
            } catch (Exception e) { PatcherLog.Debug("Restored marker " + (markerId ?? "with an unreadable ID") + " Log window row update failed: " + PatcherLog.Reason(e, useBaseException: true)); }
        }
        object Builder() => Native.Read(mapBuilder, "Shared");
        // The registered map labels in this object's hierarchy; the map builder caches the track group of the nearest marker location above each.
        IEnumerable<Component> Labels(object target) {
            var builder = Builder() as UnityEngine.Object;
            if (builder == null) return Enumerable.Empty<Component>();
            var registered = (IDictionary)Field(builder, "_mapLabels");
            return ((GameObject)target).GetComponentsInChildren(mapLabel, true).Where(l => l != null && registered.Contains(l));
        }
        // Re-registers each label so the map builder recomputes its track group and dimming from the new location.
        public void RefreshDependents(object target) {
            var builder = Builder();
            foreach (var label in Labels(target).ToArray()) { removeLabel.Invoke(builder, new object[] { label }); addLabel.Invoke(builder, new object[] { label }); }
        }
        public string DependentProblem(object target) => DependentProblem(target, out _);
        public string DependentProblem(object target, out string windowReason) {
            windowReason = null;
            var builder = Builder() as UnityEngine.Object;
            if (builder == null) return null;
            var registered = (IDictionary)Field(builder, "_mapLabels");
            foreach (var label in Labels(target)) {
                var cached = registered[label] as string;
                var current = labelGroup.Invoke(null, new object[] { label }) as string;
                if (cached != current) {
                    var details = " is dimmed by track group " + (cached ?? "none") + " instead of " + (current ?? "none");
                    windowReason = "the map label " + ReferenceReadout.TargetPath(Name(label.gameObject), MapLabelType, ReferenceStatus.Observed) + details;
                    return "the map label " + BoardScene.PathOf(label.transform) + details;
                }
            }
            return null;
        }
        public void Unregister(object target) => Native.Call(Graph(), "RemoveNamedLocation", (string)Field(MarkerOf(target), "id"));
        // The registration step of the native marker's OnEnable, for a location the adapter has verified.
        public void Register(object target) {
            var m = MarkerOf(target);
            var current = markerLocation.GetValue(m) ?? throw new InvalidOperationException("The marker location does not resolve");
            Native.Call(Graph(), "AddNamedLocation", (string)Field(m, "id"), current, System.Convert.ToInt32(Field(m, "type")), m);
        }
        sealed class HoldTarget { internal GameObject Target; internal void Keep(bool requested) { if (Target != null && Target.activeSelf) Target.SetActive(false); } }
        Component Follower(object target) {
            var relative = Get((GameObject)target, Relative);
            return relative != null && Field(relative, "targetActiveFollowsTrackGroup") is bool follows && follows ? relative : null;
        }
        public GroupActivity GroupActivity(object target) {
            var relative = Follower(target);
            if (relative == null) return null;
            var held = setTargetActive.GetValue(relative) is Delegate callback && callback.Target is HoldTarget;
            var handlers = groupEvent.GetValue(Graph()) as Delegate;
            var subscriptions = handlers == null ? 0 : handlers.GetInvocationList().Count(d => ReferenceEquals(d.Target, relative) && d.Method.Name == "OnGraphGroupEnabledDidChange");
            var current = markerLocation.GetValue(MarkerOf(target));
            var seg = current == null ? null : Field(current, "segment");
            var group = seg == null ? null : Field(seg, "groupId") as string;
            var enabled = String.IsNullOrEmpty(group) || ((IList)Field(Graph(), "enabledGroupIds")).Contains(group);
            return new GroupActivity(held, (bool)Field(relative, "_observing"), Field(relative, "_observedGroupId") as string, subscriptions, seg != null, group, enabled);
        }
        // The native UnsubscribeFromGroupEvents and ObserveTrackGroup of the relative position.
        public void ObserveGroup(object target) {
            var relative = Follower(target) ?? throw new InvalidOperationException("The object's activity does not follow a track group");
            unsubscribe.Invoke(relative, null);
            observe.Invoke(relative, null);
        }
        public void HoldDisabled(object target, bool hold) {
            var relative = Follower(target) ?? throw new InvalidOperationException("The object's activity does not follow a track group");
            // A follower that a progression controller or a map feature also switches holds against them too.
            if (!hold) { setTargetActive.SetValue(relative, null); holds.Remove(relative); GroupWorld.HoldFollower((GameObject)target, false); return; }
            if (!holds.TryGetValue(relative, out var callback)) { callback = new HoldTarget { Target = (GameObject)target }.Keep; holds.Add(relative, callback); }
            setTargetActive.SetValue(relative, callback);
            GroupWorld.HoldFollower((GameObject)target, true);
        }
        // A disable of a marker that progression or a map feature switches is refused while it cannot hold against them.
        public string DisableRefusal(object target) => GroupWorld.DisableProblem(target as GameObject);
        // A marker the game does not shift with its origin, such as an unused starter marker under Setups, has its scene
        // position as its map position (MapOrigin); converting it would carry the origin's offset into the placement.
        public double[] Position(object target) {
            var transform = ((GameObject)target).transform;
            var p = SceneCoordinates.Finite(NativeInventory.MapPosition(transform.position, MovesWithOrigin(transform)));
            return new double[] { p.x, p.y, p.z };
        }
        public double[] Rotation(object target) { var r = ((GameObject)target).transform.rotation; return new double[] { r.x, r.y, r.z, r.w }; }
        // A marker a progression controller or a map feature switches reads the patch's activity: whether no explicit
        // disable holds it off. A track-group follower reads its own activity, which its group sets.
        public bool Active(object target) => GroupWorld.ReadActivity((GameObject)target, Follower(target) != null);
        public void SetPlacement(object target, double[] position, double[] rotation) {
            var go = (GameObject)target;
            var p = new Vector3(Checked(position[0]), Checked(position[1]), Checked(position[2]));
            var q = new Quaternion(Checked(rotation[0]), Checked(rotation[1]), Checked(rotation[2]), Checked(rotation[3]));
            if (Math.Abs(Quaternion.Dot(q, q) - 1f) > 0.001f) throw new InvalidOperationException("Rotation must be a unit quaternion");
            var moves = MovesWithOrigin(go.transform);
            var local = SceneCoordinates.Finite(NativeInventory.ScenePosition(p, moves));
            if ((NativeInventory.MapPosition(local, moves) - p).sqrMagnitude > 0.0001f) throw new InvalidOperationException("Map/origin conversion failed its round trip");
            go.transform.SetPositionAndRotation(local, q);
            foreach (var c in go.GetComponentsInChildren(culler, true).OfType<Behaviour>().Where(c => c.isActiveAndEnabled))
                NativeCulling.RefreshRenderer(c, cullingToken);
            Physics.SyncTransforms();
        }
        // The native marker lifecycle registers or removes the marker when the object's activity changes. A marker a
        // progression controller or a map feature switches: a disable holds it off against them, and Enable returns it to
        // their current choice. A track-group follower's hold is installed by HoldDisabled.
        public void SetActive(object target, bool active) {
            var go = (GameObject)target;
            if (GroupWorld.SetActivity(go, active, Follower(target) != null)) return;
            go.SetActive(active);
        }
        bool MovesWithOrigin(Transform transform) {
            var moves = NativeInventory.MovesWithOrigin(transform);
            if (moves) SceneCoordinates.RequireShared();
            return moves;
        }
        static float Checked(double value) { var f = (float)value; if (Single.IsNaN(f) || Single.IsInfinity(f)) throw new InvalidOperationException("Coordinate exceeds native precision"); return f; }
        // A replacement ID: the marker's id field, a removal of this marker's own graph entries only, the users of
        // an id and the map-object ids of the map context. The native Graph.RemoveNamedLocation removes an id from every
        // segment, so it would remove the registration of every other holder of the old id.
        public string MarkerId(object target) => Field(MarkerOf(target), "id") as string;
        // Every write of a marker ID, by an edit, its Undo, Redo or a restoration, counts here, so that the inventory's
        // marker ID index of a discovery (NativeInventory) is read again instead of naming holders by their old IDs.
        internal static int IdWrites { get; private set; }
        public void SetMarkerId(object target, string id) { FieldOf(marker, "id").SetValue(MarkerOf(target), id); IdWrites++; }
        public void UnregisterOwn(object target) {
            var m = MarkerOf(target);
            var id = (string)Field(m, "id");
            foreach (DictionaryEntry bucket in (IDictionary)Field(Graph(), "_namedLocationsBySegmentId")) {
                var entries = (IDictionary)bucket.Value;
                if (entries.Contains(id) && ReferenceEquals(Field(entries[id], "ObjectValue"), m)) entries.Remove(id);
            }
        }
        // The scene markers the current check may see that hold the id, then the owners of graph entries under the id
        // that are not among them, such as a marker in a scene that is not loaded or a passenger stop.
        public IReadOnlyList<string> IdUsers(string id, object except) {
            var excluded = (except as GameObject)?.GetComponent(marker);
            var users = Resources.FindObjectsOfTypeAll(marker).OfType<Component>()
                .Where(c => c != null && VisibleForCheck(c.gameObject) && !ReferenceEquals(c, excluded) && Field(c, "id") as string == id)
                .Select(c => c.gameObject).Distinct().Select(Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
            foreach (DictionaryEntry bucket in (IDictionary)Field(Graph(), "_namedLocationsBySegmentId")) {
                var entries = (IDictionary)bucket.Value;
                if (!entries.Contains(id)) continue;
                var holder = Field(entries[id], "ObjectValue") as Component;
                if (holder != null && ReferenceEquals(holder, excluded)) continue;
                var name = holder != null && holder.GetType().FullName == MarkerType ? Name(holder.gameObject) : ReplacementMarkerIds.ForeignOwner;
                if (!users.Contains(name)) users.Add(name);
            }
            return users;
        }
        // The finalized map data already owns these IDs when the map loader publishes its graph.
        public IEnumerable<string> MapObjectIds {
            get {
                if (InMarkerCheck) {
                    var loader = Native.Type("Game.MapLoader");
                    var ownerGraph = loader?.GetField("_graph", Native.Flags);
                    var mapObjects = loader?.GetProperty("MapObjects", Native.Flags);
                    if (ownerGraph?.FieldType != graph || mapObjects?.GetGetMethod() == null) return null;
                    var currentGraph = Graph();
                    var owners = Resources.FindObjectsOfTypeAll(loader).OfType<Component>()
                        .Where(c => c != null && VisibleForCheck(c.gameObject) && ReferenceEquals(ownerGraph.GetValue(c), currentGraph)).ToArray();
                    return owners.Length == 1 && mapObjects.GetValue(owners[0]) is IEnumerable definitions ? ObjectKeys(definitions) : null;
                }
                var type = Native.Type("Game.MapObjectManager");
                var manager = type == null ? null : Native.Read(type, "Shared");
                if (manager == null || !(Native.Read(manager, "Objects") is IEnumerable objects)) return null;
                return ObjectKeys(objects);
            }
        }
        static string[] ObjectKeys(IEnumerable objects) {
            var keys = objects.Cast<object>().Select(entry => entry.GetType().GetProperty("Key")?.GetValue(entry) as string).ToArray();
            return keys.Any(key => key == null) ? null : keys;
        }
    }
}
