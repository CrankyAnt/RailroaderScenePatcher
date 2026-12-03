// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Game;
using Game.Diagnostics;
using Game.Progression;
using Helpers;
using Helpers.Culling;
using RailroaderScenePatcher.Core;
using Track;
using UI.Map;
using UnityEngine;

namespace RailroaderScenePatcher {
    // Shared native adapter and Mod family registration for Generic track markers (and base for MilepostFamily,
    // StarterPlacementFamily, and CrossingPadWorld). Owns track-marker bindings, graph registrations,
    // group-driven activity holds, referrer scanning, replacement marker IDs, and diagnostic reconciliation.
    internal class TrackMarkerWorld : ModFamily, ITrackMarkerWorld {
        readonly NativeMarkerWarnings warningHistory = new NativeMarkerWarnings();
        readonly NativeCurrentWarnings currentWarnings = new NativeCurrentWarnings();
        internal const string MarkerType = "Track.TrackMarker";
        internal const string Relative = "Track.TrackRelativePosition", Milepost = "Helpers.MilePost";
        internal const string PadBuilder = "Track.TrackCurveMeshBuilder";
        readonly ConditionalWeakTable<TrackRelativePosition, Action<bool>> holds = new ConditionalWeakTable<TrackRelativePosition, Action<bool>>();
        ReferenceScan referrers;
        int referrersFrame = -1;
        static GameObject enablingTarget;
        static int markerCheck;
        int referrersCheck = -1;

        protected static bool InMarkerCheck => enablingTarget != null;
        protected virtual bool AllowStarterScope => false;

        public override FamilyId FamilyId => FamilyId.TrackMarker;
        public override string Structure => TrackMarkerScene.Structure;
        public override bool RegisterEarly => true;
        public override bool MovesGroundMasks => true;

        internal TrackMarkerWorld() : this(checkPrerequisites: true) { }

        protected TrackMarkerWorld(bool checkPrerequisites) {
            if (!checkPrerequisites) return;
            if (!SceneCoordinates.Available) throw new InvalidOperationException("Track-marker prerequisites unavailable");
            TrackMarkerAccess.RequireTrackMarkerMembers();
            TrackGraphAccess.RequireTrackMarkerMembers();
            SceneCoordinates.CheckHooks();
            CullingAccess.RequireRendererCuller();
            UiAccess.RequireMapLabels();
        }

        internal static TrackMarkerWorld Descriptor() => new TrackMarkerWorld(checkPrerequisites: false);

        public override SceneTargetHandler CreateHandler(FamilyRegistrationContext context) {
            var world = new TrackMarkerWorld { KnownReferrers = context.KnownReferrers };
            var handler = new TrackMarkerScene(world, Capability.Unchecked, context.GroundMasks, context.TrackPlaced);
            context.MarkerWorld = world;
            context.MarkerScene = handler;
            return handler;
        }

        public override void Observe(Component target, FamilyObservationContext context, FamilyObservationDetails details) {
            var go = target.gameObject;
            Refusal onlyRefusal = null;
            var marker = target as TrackMarker ?? go.GetComponent<TrackMarker>();
            context.Read(() => {
                var type = NativeSceneObjects.MarkerKind(marker);
                if (type != "Generic")
                    onlyRefusal = new Refusal(RefusalCode.Family, CommandBand.NotYetSupported(type == null ? "track markers of an unknown type" : "track markers of type " + type));
            });
            if (onlyRefusal != null) {
                details.InspectionOnly = onlyRefusal;
                return;
            }
            ObserveMarkerRefusal(go, context, details,
                "Generic track marker editing is unavailable",
                CommandBand.MarkerOperations,
                (g, refs, setups) => ProblemRefusal(g, refs, setups));
        }

        protected void ObserveMarkerRefusal(GameObject go, FamilyObservationContext context, FamilyObservationDetails details,
            string unavailableDetail, string operationsText, Func<GameObject, ReferenceScan, HolderIndex, Refusal> check) {
            Refusal refusal = new Refusal(RefusalCode.State, unavailableDetail);
            context.Read(() => refusal = context.ReferrerError != null
                ? new Refusal(RefusalCode.References, "the marker reference scan failed: " + context.ReferrerError)
                : check(go, context.MarkerReferrers, context.Setups));
            details.Refusal = refusal;
            details.Structure = refusal == null ? Structure : null;
            details.Operations = refusal == null ? operationsText : CommandBand.NotEditable(refusal.Detail);
        }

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
            var relative = target.GetComponent<TrackRelativePosition>();
            if (relative != null && TrackMarkerAccess.FollowsTrackGroup(relative) && TrackMarkerAccess.RelativeMarker(relative) == null)
                return "The marker isn't ready to follow its track group's activity.";
            return null;
        }

        public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();
        protected static bool Loaded(GameObject g) => SceneHierarchy.Loaded(g);
        protected static Graph Graph() => Track.Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        public bool IsModObject(object target) => ModObjectWorld.Within(target as GameObject);
        internal TrackMarker MarkerOf(object target) => ((GameObject)target).GetComponent<TrackMarker>() ?? throw new InvalidOperationException("The object no longer has a track marker");

        public virtual IReadOnlyList<object> Resolve(TargetIdentity identity) => Markers(identity, Belongs);
        protected virtual bool Belongs(GameObject g) => g.GetComponent<TrackCurveMeshBuilder>() == null;

        public virtual bool StillIdentifies(object target, TargetIdentity identity) {
            var g = target as GameObject;
            return g != null && identity.Component == MarkerType && Loaded(g) && g.scene.name == identity.Scene && g.GetComponent<TrackMarker>() != null && Belongs(g)
                && SceneHierarchy.PathOf(g.transform) == identity.Path;
        }

        protected IReadOnlyList<object> Markers(TargetIdentity identity, Func<GameObject, bool> belongs, string component = MarkerType) {
            if (identity.Component != component) return Array.Empty<object>();
            bool InScope(GameObject go) => NativeSceneObjects.ScopeExclusion(go, AllowStarterScope) == null;
            if (enablingTarget == null) return SceneHierarchy.LoadedAt(identity.Scene, identity.Path)
                .Where(g => Loaded(g) && g.GetComponent<TrackMarker>() != null && InScope(g) && belongs(g)).Cast<object>().ToArray();
            return Resources.FindObjectsOfTypeAll<TrackMarker>().Where(c => c != null).Select(c => c.gameObject).Distinct()
                .Where(g => VisibleForCheck(g) && g.scene.name == identity.Scene && SceneHierarchy.PathOf(g.transform) == identity.Path
                    && InScope(g) && belongs(g)).Cast<object>().ToArray();
        }

        internal Func<ReferenceScan> KnownReferrers;

        public virtual string PatternProblem(object target) =>
            MarkerCheckReadiness(target as GameObject) ??
            Problem(target as GameObject, CurrentReferrers(), HolderIndex.Lazy(() => SetupPlacementMarkers(VisibleForCheck)), VisibleForCheck(target as GameObject));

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

        internal static ReferenceScan Referrers(IEnumerable<MonoBehaviour> owners, Action<object, ReferenceField, object, Exception> observe = null) {
            var walk = ReferrerWalk(observe);
            foreach (var owner in owners) walk.Add(owner);
            return walk.Finish();
        }

        internal static ReferenceScan.Walk ReferrerWalk(Action<object, ReferenceField, object, Exception> observe = null) =>
            ReferenceScan.Begin(TrackMarkerAccess.ReferenceFields, item => item is TrackMarker m && m != null, Describe, observe);

        internal static HolderIndex SetupHolders() => HolderIndex.Lazy(() => SetupPlacementMarkers(Loaded));

        static IEnumerable<object> SetupPlacementMarkers(Func<GameObject, bool> include) {
            foreach (var setup in Resources.FindObjectsOfTypeAll<SetupDescriptor>().Where(c => c != null && include(c.gameObject)))
                if (setup.placements != null)
                    foreach (var placement in setup.placements)
                        if (placement != null) yield return placement.marker;
        }

        internal static StarterSetups StarterSetups() => ReadStarterSetups(Loaded);

        protected static StarterSetups ReadStarterSetups(Func<GameObject, bool> include) {
            var found = new List<StarterCarPlacement>();
            foreach (var setup in Resources.FindObjectsOfTypeAll<SetupDescriptor>().Where(c => c != null && include(c.gameObject))) {
                var name = setup.identifier;
                var active = setup.gameObject.activeInHierarchy;
                var placements = setup.placements ?? Array.Empty<SetupDescriptor.CarPlacement>();
                for (var i = 0; i < placements.Length; i++) {
                    var placement = placements[i];
                    if (placement == null) continue;
                    found.Add(new StarterCarPlacement(String.IsNullOrEmpty(name) ? setup.gameObject.name : name, active, i, placements.Length, placement.marker, placement.carIdentifier, placement.wreck, placement,
                        () => placement.wreck));
                }
            }
            return new StarterSetups(found);
        }

        protected static string Describe(object owner) =>
            owner is Component c && c != null ? c.GetType().FullName + " on " + SceneHierarchy.PathOf(c.transform) : Convert.ToString(owner);

        public virtual string PlacementProblem(object target) => Problem(target as GameObject, null, null, ReferenceEquals(target, enablingTarget), true);

        internal static Refusal ProblemRefusal(GameObject go, ReferenceScan references, HolderIndex setups, bool enabling = false, bool placementOnly = false) {
            if (!Loaded(go) && !(enabling && go != null && go.scene.IsValid())) return new Refusal(RefusalCode.Scene, "The track marker's scene isn't loaded");
            var markers = go.GetComponents<TrackMarker>();
            var m = markers.Length == 1 ? markers[0] : null;
            var shape = new MarkerShape(markers.Length, go.GetComponents<Component>().Any(c => c == null), go.GetComponent<MilePost>() != null, go.GetComponent<TrackCurveMeshBuilder>() != null,
                m == null ? null : m.type.ToString());
            var refusal = MarkerPattern.RefusalDetail(shape);
            if (refusal != null) return refusal;
            return ConsumersRefusal(go, m, references, setups, (owner, field) => owner is TrackRelativePosition c && c.gameObject == go && field == "_marker", placementOnly);
        }

        internal static string Problem(GameObject go, ReferenceScan references, HolderIndex setups, bool enabling = false, bool placementOnly = false) =>
            ProblemRefusal(go, references, setups, enabling, placementOnly)?.Detail;

        internal static Refusal ConsumersRefusal(GameObject go, Component markerComponent, ReferenceScan references, HolderIndex setups, Func<object, string, bool> allowed, bool placementOnly = false, Func<Delegate, bool> allowedListener = null) {
            var m = markerComponent as TrackMarker ?? throw new InvalidOperationException("The object has no track marker");
            if (String.IsNullOrWhiteSpace(m.id)) return new Refusal(RefusalCode.Structure, "The marker has no ID, so the patcher cannot find its track location");
            if (TrackMarkerAccess.LocationChangedHandlers(m) is Delegate listeners && listeners.GetInvocationList().Any(l => allowedListener == null || !allowedListener(l))) return new Refusal(RefusalCode.Structure, "Another component consumes this marker's location changes; its dependent state is not supported");
            var relative = go.GetComponent<TrackRelativePosition>();
            if (relative != null && TrackMarkerAccess.FollowsTrackGroup(relative)) {
                if (!ReferenceEquals(TrackMarkerAccess.TargetTransform(relative), go.transform)) return new Refusal(RefusalCode.TrackGroupActivity, "The object's activity follows a track group through another object; only a follower that activates itself is supported");
                if (TrackMarkerAccess.SetTargetActiveCallback(relative) is Delegate callback && !(callback.Target is HoldTarget)) return new Refusal(RefusalCode.Structure, "Another component replaced the track-group activation of this object; that consumer is not supported");
            }
            if (placementOnly) return null;
            if ((setups ?? SetupHolders()).Holds(m)) return new Refusal(RefusalCode.Structure, StarterPlacements.MarkerCapabilityRefusal);
            if (references == null) return new Refusal(RefusalCode.References, "The direct-reference scan is unavailable; other holders of this marker are unknown");
            return references.RefusalDetail(m, allowed, Describe);
        }

        internal static string Consumers(GameObject go, Component m, ReferenceScan references, HolderIndex setups, Func<object, string, bool> allowed, bool placementOnly = false, Func<Delegate, bool> allowedListener = null) =>
            ConsumersRefusal(go, m, references, setups, allowed, placementOnly, allowedListener)?.Detail;

        protected Location? ResolvedLocation(object target) => MarkerOf(target).Location;

        public TrackLocation Location(object target) {
            var serialized = TrackMarkerAccess.SerializedLocation(MarkerOf(target));
            var id = serialized.segmentId;
            if (String.IsNullOrEmpty(id)) return null;
            return new TrackLocation(id, End(serialized.end), serialized.distance);
        }

        static string End(TrackSegment.End value) => value == TrackSegment.End.A ? "a" : "b";
        TrackSegment Segment(string id) => Graph().GetSegment(id);

        public IReadOnlyList<double> SegmentLengths(string id) {
            var found = Segment(id);
            return found == null ? Array.Empty<double>() : new double[] { found.GetLength() };
        }

        public IReadOnlyList<MarkerRegistration> Registrations(object target) => RegistrationsOf(MarkerOf(target));

        internal static IReadOnlyList<MarkerRegistration> RegistrationsOf(Component markerComponent) {
            var m = markerComponent as TrackMarker ?? throw new InvalidOperationException("The object has no track marker");
            var id = m.id;
            var result = new List<MarkerRegistration>();
            foreach (var bucket in TrackGraphAccess.NamedLocationsBySegmentId(Graph())) {
                var entries = bucket.Value;
                if (!entries.TryGetValue(id, out var named)) continue;
                var at = named.Location;
                var owner = named.ObjectValue;
                var seg = at.segment;
                var holder = owner as TrackMarker;
                var ownerObject = holder != null && holder.id == id ? holder.gameObject : null;
                result.Add(new MarkerRegistration(bucket.Key, new TrackLocation(seg == null ? null : seg.id, End(at.end), at.distance), ReferenceEquals(owner, m),
                    ownerObject, ownerObject == null ? null : Name(ownerObject),
                    ownerObject == null ? null : new TargetIdentity(ownerObject.scene.name, SceneHierarchy.PathOf(ownerObject.transform), MarkerType)));
            }
            return result;
        }

        public MarkerIdHolders IdHolders(object target) =>
            HoldersOf(MarkerOf(target).id, Resources.FindObjectsOfTypeAll<TrackMarker>().Where(c => c != null && VisibleForCheck(c.gameObject)));

        static string Name(GameObject g) => SceneHierarchy.Label(g);

        internal static MarkerIdHolders HoldersOf(string id, IEnumerable<Component> markers) =>
            new MarkerIdHolders(id, markers.OfType<TrackMarker>().Where(c => c != null && c.id == id).GroupBy(c => c.gameObject)
                .Select(g => new MarkerIdHolder(g.Key, Name(g.Key), g.Any(c => c.isActiveAndEnabled),
                    new TargetIdentity(g.Key.scene.name, SceneHierarchy.PathOf(g.Key.transform), MarkerType))));

        internal static MarkerIdHolders HolderSet(Component markerComponent, IEnumerable<Component> markers) {
            var m = markerComponent as TrackMarker ?? throw new InvalidOperationException("The object has no track marker");
            return HoldersOf(m.id, markers).With(RegistrationsOf(m));
        }

        internal static Dictionary<string, List<Component>> MarkerIds() {
            var ids = new Dictionary<string, List<Component>>(StringComparer.Ordinal);
            foreach (var c in Resources.FindObjectsOfTypeAll<TrackMarker>()) {
                if (c == null || !Loaded(c.gameObject) || String.IsNullOrEmpty(c.id)) continue;
                if (!ids.TryGetValue(c.id, out var holders)) ids.Add(c.id, holders = new List<Component>());
                holders.Add(c);
            }
            return ids;
        }

        public bool Registers(object target) {
            var m = MarkerOf(target);
            return m.isActiveAndEnabled && (enablingTarget == null || NativeRepairHooks.HasChecked(m) ||
                Registrations(target).Any(entry => entry.HoldsMarker));
        }

        public void SetLocation(object target, TrackLocation value) =>
            NativeMarkerLocation.Write(MarkerOf(target), value, value == null ? null : Segment(value.Segment));

        public void AfterVerifiedState(object target) {
            if (enablingTarget != null) return;
            string markerId = null;
            try {
                var m = MarkerOf(target);
                var id = markerId = m.id;
                if (String.IsNullOrEmpty(id) || Resources.FindObjectsOfTypeAll<TrackMarker>().Count(c => c != null && c.gameObject.scene.IsValid() && c.id == id) != 1) return;
                var resolved = m.Location;
                var valid = resolved.HasValue && resolved.Value.IsValid;
                var serializedReference = Location(target);
                warningHistory.Verified(target, valid, Registers(target) && serializedReference != null, currentWarnings, () => {
                    var collector = MessageCollector.Shared;
                    if (collector == null) return null;
                    var serialized = TrackMarkerAccess.SerializedLocation(m);
                    var description = "Track marker " + m.id + " is not on the track at " + serialized.segmentId + " + " + serialized.distance.ToString("F1", CultureInfo.CurrentCulture) + "m and will have no effect.";
                    var emitted = new List<CurrentWarning>();
                    Action<DiagnosticMessage> observe = message => {
                        if (message.Severity == MessageSeverity.Warning && message.Source == "System" && message.DeduplicationKey == m.id && message.Originator == m.name && message.Description == description)
                            emitted.Add(NativeCurrentWarnings.Snapshot(message));
                    };
                    collector.OnMessageAdded += observe; collector.OnMessageUpdated += observe;
                    try { NativeRepairHooks.CheckRestoredBinding(m, () => TrackMarkerAccess.InvokeOnEnable(m)); }
                    finally { collector.OnMessageAdded -= observe; collector.OnMessageUpdated -= observe; }
                    return emitted.Count == 1 ? emitted[0] : null;
                });
            } catch (Exception e) { PatcherLog.Debug("Restored marker " + (markerId ?? "with an unreadable ID") + " Log window row update failed: " + PatcherLog.Reason(e, useBaseException: true)); }
        }

        IEnumerable<MapLabel> Labels(object target) {
            var builder = MapBuilder.Shared;
            if (builder == null) return Enumerable.Empty<MapLabel>();
            var registered = UiAccess.MapLabels(builder);
            return ((GameObject)target).GetComponentsInChildren<MapLabel>(true).Where(l => l != null && registered.ContainsKey(l));
        }

        public void RefreshDependents(object target) {
            var builder = MapBuilder.Shared;
            foreach (var label in Labels(target).ToArray()) { builder.Remove(label); builder.Add(label); }
        }

        internal string DependentProblem(object target) => DependentProblem(target, out _);

        public string DependentProblem(object target, out string windowReason) {
            windowReason = null;
            var builder = MapBuilder.Shared;
            if (builder == null) return null;
            var registered = UiAccess.MapLabels(builder);
            foreach (var label in Labels(target)) {
                registered.TryGetValue(label, out var cached);
                var current = UiAccess.TrackGroupIdFor(label);
                if (cached != current) {
                    var details = " is dimmed by track group " + (cached ?? "none") + " instead of " + (current ?? "none");
                    windowReason = "the map label " + ReferenceReadout.TargetPath(Name(label.gameObject), "UI.Map.MapLabel", ReferenceStatus.Observed) + details;
                    return "the map label " + SceneHierarchy.PathOf(label.transform) + details;
                }
            }
            return null;
        }

        public void Unregister(object target) => Graph().RemoveNamedLocation(MarkerOf(target).id);

        public void Register(object target) {
            var m = MarkerOf(target);
            var current = m.Location ?? throw new InvalidOperationException("The marker location does not resolve");
            Graph().AddNamedLocation(m.id, current, (int)m.type, m);
        }

        sealed class HoldTarget { internal GameObject Target; internal void Keep(bool requested) { if (Target != null && Target.activeSelf) Target.SetActive(false); } }

        TrackRelativePosition Follower(object target) {
            var relative = ((GameObject)target).GetComponent<TrackRelativePosition>();
            return relative != null && TrackMarkerAccess.FollowsTrackGroup(relative) ? relative : null;
        }

        public GroupActivity GroupActivity(object target) {
            var relative = Follower(target);
            if (relative == null) return null;
            var held = TrackMarkerAccess.SetTargetActiveCallback(relative) is Delegate callback && callback.Target is HoldTarget;
            var handlers = TrackGraphAccess.GroupEnabledHandlers(Graph());
            var subscriptions = handlers == null ? 0 : handlers.GetInvocationList().Count(d => ReferenceEquals(d.Target, relative) && d.Method.Name == "OnGraphGroupEnabledDidChange");
            var current = MarkerOf(target).Location;
            var seg = current?.segment;
            var group = seg?.groupId;
            var enabled = String.IsNullOrEmpty(group) || Graph().enabledGroupIds.Contains(group);
            return new GroupActivity(held, TrackMarkerAccess.Observing(relative), TrackMarkerAccess.ObservedGroupId(relative), subscriptions, seg != null, group, enabled);
        }

        public void ObserveGroup(object target) {
            var relative = Follower(target) ?? throw new InvalidOperationException("The object's activity does not follow a track group");
            TrackMarkerAccess.ObserveGroup(relative);
        }

        public void HoldDisabled(object target, bool hold) {
            var relative = Follower(target) ?? throw new InvalidOperationException("The object's activity does not follow a track group");
            if (!hold) { TrackMarkerAccess.SetTargetActiveCallback(relative, null); holds.Remove(relative); GroupWorld.HoldFollower((GameObject)target, false); return; }
            if (!holds.TryGetValue(relative, out var callback)) { callback = new HoldTarget { Target = (GameObject)target }.Keep; holds.Add(relative, callback); }
            TrackMarkerAccess.SetTargetActiveCallback(relative, callback);
            GroupWorld.HoldFollower((GameObject)target, true);
        }

        public string DisableRefusal(object target) => GroupWorld.DisableProblem(target as GameObject);

        public double[] Position(object target) {
            var transform = ((GameObject)target).transform;
            var p = SceneCoordinates.Finite(NativeInventory.MapPosition(transform.position, MovesWithOrigin(transform)));
            return new double[] { p.x, p.y, p.z };
        }

        public double[] Rotation(object target) { var r = ((GameObject)target).transform.rotation; return new double[] { r.x, r.y, r.z, r.w }; }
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
            foreach (var c in go.GetComponentsInChildren<RendererCuller>(true).Where(c => c != null && c.isActiveAndEnabled))
                CullingAccess.RefreshRenderer(c);
            Physics.SyncTransforms();
        }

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

        public string MarkerId(object target) => MarkerOf(target).id;
        internal static int IdWrites { get; private set; }
        public void SetMarkerId(object target, string id) { MarkerOf(target).id = id; IdWrites++; }

        public void UnregisterOwn(object target) {
            var m = MarkerOf(target);
            var id = m.id;
            foreach (var bucket in TrackGraphAccess.NamedLocationsBySegmentId(Graph())) {
                var entries = bucket.Value;
                if (entries.TryGetValue(id, out var named) && ReferenceEquals(named.ObjectValue, m)) entries.Remove(id);
            }
        }

        public IReadOnlyList<string> IdUsers(string id, object except) {
            var excluded = (except as GameObject)?.GetComponent<TrackMarker>();
            var users = Resources.FindObjectsOfTypeAll<TrackMarker>()
                .Where(c => c != null && VisibleForCheck(c.gameObject) && !ReferenceEquals(c, excluded) && c.id == id)
                .Select(c => c.gameObject).Distinct().Select(Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
            foreach (var bucket in TrackGraphAccess.NamedLocationsBySegmentId(Graph())) {
                var entries = bucket.Value;
                if (!entries.TryGetValue(id, out var named)) continue;
                var holder = named.ObjectValue as Component;
                if (holder != null && ReferenceEquals(holder, excluded)) continue;
                var name = holder is TrackMarker ? Name(holder.gameObject) : ReplacementMarkerIds.ForeignOwner;
                if (!users.Contains(name)) users.Add(name);
            }
            return users;
        }

        public IEnumerable<string> MapObjectIds {
            get {
                if (InMarkerCheck) {
                    if (!TrackMarkerAccess.HasMapLoaderGraph) return null;
                    var currentGraph = Graph();
                    var owners = Resources.FindObjectsOfTypeAll<MapLoader>()
                        .Where(c => c != null && VisibleForCheck(c.gameObject) && ReferenceEquals(TrackMarkerAccess.MapLoaderGraph(c), currentGraph)).ToArray();
                    return owners.Length == 1 && owners[0].MapObjects != null ? owners[0].MapObjects.Keys.ToArray() : null;
                }
                var manager = MapObjectManager.Shared;
                return manager?.Objects?.Keys.ToArray();
            }
        }
    }
}
