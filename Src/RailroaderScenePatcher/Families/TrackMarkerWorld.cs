// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Game;
using Helpers.Culling;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.World;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Shared adapter for Generic track markers; the base for Milepost, StarterPlacement and CrossingPad.
    internal class TrackMarkerWorld : ModFamily, ITrackMarkerWorld {
        internal const string MarkerType = "Track.TrackMarker";
        internal const string Milepost = "Helpers.MilePost";
        const string NotFollowingGroup = "The object's activity does not follow a track group";

        readonly NativeMarkerWarnings warningHistory = new NativeMarkerWarnings();
        readonly NativeCurrentWarnings currentWarnings = new NativeCurrentWarnings();
        readonly MarkerGroupHolds holds = new MarkerGroupHolds();
        ReferenceScan referrers;
        int referrersFrame = -1;
        int referrersCheck = -1;

        internal Func<ReferenceScan> KnownReferrers;
        internal static int IdWrites { get; private set; }

        protected virtual bool AllowStarterScope => false;

        public override FamilyId FamilyId => FamilyId.TrackMarker;
        public override bool RegisterEarly => true;
        public override bool MovesGroundMasks => true;

        internal TrackMarkerWorld() : this(checkPrerequisites: true) { }

        protected TrackMarkerWorld(bool checkPrerequisites) {
            if (!checkPrerequisites) return;
            if (!SceneCoordinates.Available) throw new InvalidOperationException("The patcher couldn't prepare track marker editing");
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
            Refusal kindRefusal = null;
            var marker = target as TrackMarker ?? go.GetComponent<TrackMarker>();
            context.Read(() => kindRefusal = MarkerRefusals.Kind(NativeSceneObjects.MarkerKind(marker)));
            if (kindRefusal != null) {
                details.InspectionOnly = kindRefusal;
                return;
            }
            ObserveMarkerRefusal(go, context, details,
                "Generic track marker editing is unavailable",
                CommandBand.MarkerOperations,
                (g, refs, setups) => MarkerRefusals.GenericMarker(g, refs, setups));
        }

        protected void ObserveMarkerRefusal(GameObject go, FamilyObservationContext context, FamilyObservationDetails details,
            string unavailableDetail, string operationsText, Func<GameObject, ReferenceScan, HolderIndex, Refusal> check) {
            var refusal = new Refusal(RefusalCode.State, unavailableDetail);
            context.Read(() => {
                refusal = context.ReferrerError != null
                    ? MarkerRefusals.ReferrerError(context.ReferrerError)
                    : check(go, context.MarkerReferrers, context.Setups);
            });
            details.Refusal = refusal;
            details.Structure = refusal == null ? Structure : null;
            details.Operations = refusal == null ? operationsText : CommandBand.NotEditable(refusal.Detail);
        }

        // PatcherBehaviour runs the check that enabling a marker needs through the registered world.
        internal T DuringEnable<T>(GameObject target, Func<T> action) => MarkerCheckScope.During(target, action);

        public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();
        protected static bool Loaded(GameObject g) => SceneHierarchy.Loaded(g);
        internal static Graph Graph() => Track.Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        internal static string End(TrackSegment.End value) => value == TrackSegment.End.A ? "a" : "b";
        internal static TrackSegment.End NativeEnd(string end) => end == "a" ? TrackSegment.End.A : TrackSegment.End.B;
        static TrackSegment Segment(string id) => Graph().GetSegment(id);
        public bool IsModObject(object target) => ModObjectWorld.Within(target as GameObject);

        internal TrackMarker MarkerOf(object target) {
            var marker = ((GameObject)target).GetComponent<TrackMarker>();
            return marker ?? throw new InvalidOperationException("The object no longer has a track marker");
        }

        public virtual IReadOnlyList<object> Resolve(TargetIdentity identity) => Markers(identity, Belongs);
        protected virtual bool Belongs(GameObject g) => g.GetComponent<TrackCurveMeshBuilder>() == null;

        public virtual bool StillIdentifies(object target, TargetIdentity identity) {
            var g = target as GameObject;
            if (g == null || identity.Component != MarkerType) return false;
            var inScene = Loaded(g) && g.scene.name == identity.Scene;
            if (!inScene || g.GetComponent<TrackMarker>() == null || !Belongs(g)) return false;
            return SceneHierarchy.PathOf(g.transform) == identity.Path;
        }

        protected IReadOnlyList<object> Markers(TargetIdentity identity, Func<GameObject, bool> belongs, string component = MarkerType) {
            if (identity.Component != component) return Array.Empty<object>();
            bool Wanted(GameObject g) => InScope(g) && belongs(g);
            if (!MarkerCheckScope.Active) {
                return SceneHierarchy.LoadedAt(identity.Scene, identity.Path)
                    .Where(g => Loaded(g) && g.GetComponent<TrackMarker>() != null && Wanted(g))
                    .Cast<object>()
                    .ToArray();
            }
            return Resources.FindObjectsOfTypeAll<TrackMarker>()
                .Where(c => c != null)
                .Select(c => c.gameObject)
                .Distinct()
                .Where(g => VisibleAt(g, identity) && Wanted(g))
                .Cast<object>()
                .ToArray();
        }

        bool InScope(GameObject go) => NativeSceneObjects.ScopeExclusion(go, AllowStarterScope) == null;

        static bool VisibleAt(GameObject g, TargetIdentity identity) =>
            MarkerCheckScope.Visible(g) && g.scene.name == identity.Scene && SceneHierarchy.PathOf(g.transform) == identity.Path;

        public virtual string PatternProblem(object target) {
            var go = target as GameObject;
            var readiness = MarkerCheckScope.Readiness(go);
            if (readiness != null) return readiness;
            var references = CurrentReferrers();
            var setups = StarterSetupReader.Holders(MarkerCheckScope.Visible);
            return MarkerRefusals.GenericMarker(go, references, setups, MarkerCheckScope.Visible(go))?.Detail;
        }

        public virtual string PlacementProblem(object target) {
            var enabling = ReferenceEquals(target, MarkerCheckScope.Target);
            return MarkerRefusals.GenericMarker(target as GameObject, null, null, enabling, placementOnly: true)?.Detail;
        }

        // The scan of known referrers when the inventory supplies one, else a scan cached for this frame and marker check.
        protected ReferenceScan CurrentReferrers() {
            var known = MarkerCheckScope.Active ? null : KnownReferrers?.Invoke();
            if (known != null) return known;
            var check = MarkerCheckScope.Active ? MarkerCheckScope.CheckNumber : -1;
            var cached = referrersFrame == Time.frameCount && referrersCheck == check;
            if (!cached) {
                referrers = MarkerReferrers.Scan(Visible<MonoBehaviour>());
                referrersFrame = Time.frameCount;
                referrersCheck = check;
            }
            return referrers;
        }

        // The loaded components of type T; during a marker check also those in a valid scene that isn't loaded yet.
        static IEnumerable<T> Visible<T>() where T : Component =>
            Resources.FindObjectsOfTypeAll<T>().Where(c => c != null && MarkerCheckScope.Visible(c.gameObject));

        protected Location? ResolvedLocation(object target) => MarkerOf(target).Location;

        public TrackLocation Location(object target) {
            var serialized = TrackMarkerAccess.SerializedLocation(MarkerOf(target));
            if (String.IsNullOrEmpty(serialized.segmentId)) return null;
            return new TrackLocation(serialized.segmentId, End(serialized.end), serialized.distance);
        }

        public IReadOnlyList<double> SegmentLengths(string id) {
            var found = Segment(id);
            return found == null ? Array.Empty<double>() : new double[] { found.GetLength() };
        }

        public IReadOnlyList<MarkerRegistration> Registrations(object target) => MarkerIdRegistry.RegistrationsOf(MarkerOf(target));

        public MarkerIdHolders IdHolders(object target) => MarkerIdRegistry.HoldersOf(MarkerOf(target).id, Visible<TrackMarker>());

        public bool Registers(object target) {
            var m = MarkerOf(target);
            if (!m.isActiveAndEnabled) return false;
            if (!MarkerCheckScope.Active || NativeRepairHooks.HasChecked(m)) return true;
            return Registrations(target).Any(entry => entry.HoldsMarker);
        }

        public void SetLocation(object target, TrackLocation value) {
            var marker = MarkerOf(target);
            var segment = value == null ? null : Segment(value.Segment);
            NativeMarkerLocation.Write(marker, value, segment);
        }

        public void AfterVerifiedState(object target) {
            if (MarkerCheckScope.Active) return;
            string markerId = null;
            try {
                var m = MarkerOf(target);
                markerId = m.id;
                if (!OnlyHolderInScenes(markerId)) return;
                var resolved = m.Location;
                var valid = resolved.HasValue && resolved.Value.IsValid;
                var serializedReference = Location(target);
                var registers = Registers(target) && serializedReference != null;
                warningHistory.Verified(target, valid, registers, currentWarnings, () => RestoredMarkerWarning.Capture(m));
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true);
                PatcherLog.Debug($"Restored marker {markerId ?? "with an unreadable ID"} Log window row couldn't be updated: {reason}");
            }
        }

        static bool OnlyHolderInScenes(string id) {
            if (String.IsNullOrEmpty(id)) return false;
            var holders = Resources.FindObjectsOfTypeAll<TrackMarker>()
                .Count(c => c != null && c.gameObject.scene.IsValid() && c.id == id);
            return holders == 1;
        }

        public void RefreshDependents(object target) => MarkerMapLabels.Refresh(target);
        public string DependentProblem(object target) => MarkerMapLabels.Problem(target);

        public void Unregister(object target) => Graph().RemoveNamedLocation(MarkerOf(target).id);

        public void Register(object target) {
            var m = MarkerOf(target);
            var current = m.Location ?? throw new InvalidOperationException("The marker location does not resolve");
            Graph().AddNamedLocation(m.id, current, (int)m.type, m);
        }

        TrackRelativePosition Follower(object target) {
            var relative = ((GameObject)target).GetComponent<TrackRelativePosition>();
            return relative != null && TrackMarkerAccess.FollowsTrackGroup(relative) ? relative : null;
        }

        public GroupActivity GroupActivity(object target) {
            var relative = Follower(target);
            if (relative == null) return null;
            var held = MarkerGroupHolds.IsHold(TrackMarkerAccess.SetTargetActiveCallback(relative));
            var subscriptions = GroupSubscriptions(relative);
            var current = MarkerOf(target).Location;
            var segment = current?.segment;
            var group = segment?.groupId;
            var enabled = String.IsNullOrEmpty(group) || Graph().enabledGroupIds.Contains(group);
            var observing = TrackMarkerAccess.Observing(relative);
            var observedGroup = TrackMarkerAccess.ObservedGroupId(relative);
            return new GroupActivity(held, observing, observedGroup, subscriptions, segment != null, group, enabled);
        }

        // How often the follower is subscribed to the graph's group switch event.
        static int GroupSubscriptions(TrackRelativePosition relative) {
            var handlers = TrackGraphAccess.GroupEnabledHandlers(Graph());
            if (handlers == null) return 0;
            return handlers
                .GetInvocationList()
                .Count(d => ReferenceEquals(d.Target, relative) && d.Method.Name == "OnGraphGroupEnabledDidChange");
        }

        // The game's observer warns about a marker without a track location, and the native editor never calls it on one,
        // so an unbound marker only stops following its old group.
        public void ObserveGroup(object target) {
            var relative = Follower(target) ?? throw new InvalidOperationException(NotFollowingGroup);
            var unbound = MarkerOf(target).Location?.segment == null;
            if (unbound) TrackMarkerAccess.StopObservingGroup(relative);
            else TrackMarkerAccess.ObserveGroup(relative);
        }

        public void HoldDisabled(object target, bool hold) {
            var relative = Follower(target) ?? throw new InvalidOperationException(NotFollowingGroup);
            var go = (GameObject)target;
            if (hold) {
                holds.Hold(relative, go);
            } else {
                holds.Release(relative);
            }
            WorldActivity.HoldFollower(go, hold);
        }

        public string DisableRefusal(object target) => GroupRefusals.DisablingDetail(target as GameObject);

        public double[] Position(object target) {
            var transform = ((GameObject)target).transform;
            var mapPosition = NativeInventory.MapPosition(transform.position, MovesWithOrigin(transform));
            return SceneHierarchy.Coordinates(SceneCoordinates.Finite(mapPosition));
        }

        public double[] Rotation(object target) => SceneHierarchy.Coordinates(((GameObject)target).transform.rotation);
        public bool Active(object target) => WorldActivity.ReadActivity((GameObject)target, Follower(target) != null);

        public void SetPlacement(object target, double[] position, double[] rotation) {
            var go = (GameObject)target;
            SceneHierarchy.WritePlacement(go.transform, position, rotation, floatingOriginOnly: false, requireSharedWhenMoving: true);
            var cullers = go.GetComponentsInChildren<RendererCuller>(true).Where(c => c != null && c.isActiveAndEnabled);
            foreach (var culler in cullers) CullingAccess.RefreshRenderer(culler);
            Physics.SyncTransforms();
        }

        public void SetActive(object target, bool active) {
            var go = (GameObject)target;
            if (WorldActivity.SetActivity(go, active, Follower(target) != null)) return;
            go.SetActive(active);
        }

        static bool MovesWithOrigin(Transform transform) {
            var moves = NativeInventory.MovesWithOrigin(transform);
            if (moves) SceneCoordinates.RequireShared();
            return moves;
        }

        public string MarkerId(object target) => MarkerOf(target).id;

        public void SetMarkerId(object target, string id) {
            MarkerOf(target).id = id;
            IdWrites++;
        }

        public void UnregisterOwn(object target) => MarkerIdRegistry.RemoveOwn(MarkerOf(target));

        public IReadOnlyList<string> IdUsers(string id, object except) {
            var excluded = (except as GameObject)?.GetComponent<TrackMarker>();
            return MarkerIdRegistry.Users(id, excluded);
        }

        public IEnumerable<string> MapObjectIds {
            get {
                if (MarkerCheckScope.Active) return LoaderMapObjectIds();
                var manager = MapObjectManager.Shared;
                return manager?.Objects?.Keys.ToArray();
            }
        }

        // During a marker check, the IDs come from the one visible map loader that owns the current track graph.
        static IEnumerable<string> LoaderMapObjectIds() {
            if (!TrackMarkerAccess.HasMapLoaderGraph) return null;
            var currentGraph = Graph();
            bool OwnsGraph(MapLoader c) =>
                c != null && MarkerCheckScope.Visible(c.gameObject) && ReferenceEquals(TrackMarkerAccess.MapLoaderGraph(c), currentGraph);
            var owners = Resources.FindObjectsOfTypeAll<MapLoader>().Where(OwnsGraph).ToArray();
            var single = owners.Length == 1 && owners[0].MapObjects != null;
            return single ? owners[0].MapObjects.Keys.ToArray() : null;
        }
    }
}
