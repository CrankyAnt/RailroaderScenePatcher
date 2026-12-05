// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Collections;
using System.Linq;
using System;
using Game.Mow;
using Game.Progression;
using Helpers.Culling;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.World;
using Scenery;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    internal sealed class GroupWorld : IGroupWorld, IConstructionSegmentWorld, IDisposable {
        internal const string SimpleCullerType = CullerTypes.SimpleCuller, GameObjectCullerType = CullerTypes.GameObjectCuller;
        // BulkScenery (Pile/LogPond) lays out in map space and registers a culling sphere at its transform; read lazily.
        static Refusal PileRefusal(GameObject root) => PileRefusal(root.GetComponentsInChildren<BulkScenery>(true));
        static Refusal PileRefusal(Component[] components) {
            var hasPile = false;
            var hasPond = false;
            for (var i = 0; i < components.Length; i++) {
                if (!(components[i] is BulkScenery bulk)) continue;
                if (bulk is LogPond) hasPond = true; else hasPile = true;
            }
            if (!hasPile && !hasPond) return null;
            if (CullingAccess.HasBulkMembers) return null;
            return new Refusal(RefusalCode.Members, SceneObjectRules.BulkMembersRefusal(hasPile, hasPond));
        }
        // Static-batched LakePolygon water meshes render at their original scene position regardless of transform moves.
        internal static string BatchedLake(GameObject go) {
            if (go == null) return null;
            foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
                if (renderer != null && renderer.isPartOfStaticBatch && renderer.GetComponents<Component>().Any(c => c != null && c.GetType().FullName == SceneObjectRules.LakeSurface)) return renderer.name;
            return null;
        }
        // Objects holding static-batched LakePolygon water cannot be moved; activity remains editable.
        public string PlacementRefusal(object target) {
            var water = BatchedLake(target as GameObject);
            return water == null ? null : SceneObjectRules.StaticBatchRefusal(water);
        }
        // Pile rebuilds allocate a new collider mesh without destroying the old one; LogPond builds no collider.
        static Mesh ColliderMesh(BulkScenery bulk) {
            var holder = bulk is Pile pile ? CullingAccess.PileColliderObject(pile) : null;
            var collider = holder == null ? null : holder.GetComponent<MeshCollider>();
            return collider == null ? null : collider.sharedMesh;
        }
        // Track last-laid-out placement per BulkScenery so gizmo drags only rebuild moved piles.
        static readonly Dictionary<BulkScenery, Placement> laidOut = new Dictionary<BulkScenery, Placement>();
        static Placement PileAt(BulkScenery pile) => new Placement(Coordinates(NativeInventory.MapPosition(pile.transform)), Coordinates(pile.transform.rotation));
        // Comparison tolerances (1 cm / 0.01 deg for placements, 10 cm for spheres).
        const double SameDistance = 0.01, SameAngle = 0.01, SphereDistance = 0.1;
        static double Distance(double[] a, double[] b) => Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]) + (a[2] - b[2]) * (a[2] - b[2]));
        static bool SamePile(Placement a, Placement b) =>
            Distance(a.Position, b.Position) <= SameDistance && Quaternion.Angle(new Quaternion((float)a.Rotation[0], (float)a.Rotation[1], (float)a.Rotation[2], (float)a.Rotation[3]),
                new Quaternion((float)b.Rotation[0], (float)b.Rotation[1], (float)b.Rotation[2], (float)b.Rotation[3])) <= SameAngle;
        // Per-world own-culling controller so inventory and inspector share one view.
        static PartCullingHost host;
        static PartCullingController culling;
        readonly TrackPlacedObjects trackPlaced;
        internal GroupWorld(TrackPlacedObjects trackPlaced = null) {
            this.trackPlaced = trackPlaced;
            CullingAccess.RequireGroupCullers();
            if (!SceneCoordinates.Available) throw new InvalidOperationException("Floating origin unavailable");
            // Release previous world's own culling before initializing the next.
            var next = new PartCullingHost();
            culling?.ReleaseAll(); switches?.ReleaseAll(); host?.Dispose();
            host = next; culling = new PartCullingController(host);
            switchHost = new SwitchHost();
            switches = new GameSwitchActivity(switchHost, culling);
            own = culling; ownHost = host; ownSwitches = switches;
            var current = culling; var shared = switches; var stands = switchHost;
            host.Unloaded = () => { current.Unload(); shared.Unload(); stands.Unload(); trestles.Clear(); };
            culling.Fault = PatcherLog.Warning;
            culling.GroupName = group => group is GameObject root && root != null ? root.scene.name + "/" + SceneHierarchy.PathOf(root.transform) : null;
            // Without progression/feature list members, explicit disables cannot hold against game switches.
            if (SwitchMembersProblem != null) PatcherLog.Warning(SwitchMembersProblem);
        }
        readonly PartCullingController own;
        readonly PartCullingHost ownHost;
        readonly GameSwitchActivity ownSwitches;
        // Per-world shared activity state for construction, progression, and map-feature switches.
        static GameSwitchActivity switches;
        static SwitchHost switchHost;
        // Tracks whether world state was disposed so late calls do not re-acquire culling.
        bool disposed;
        readonly HashSet<GameObject> membershipEdits = new HashSet<GameObject>();
        readonly HashSet<GameObject> fullDisables = new HashSet<GameObject>();
        readonly HashSet<GameObject> disabledGroups = new HashSet<GameObject>();
        static readonly Dictionary<GameObject, Dictionary<Component, Action>> partialDisables = new Dictionary<GameObject, Dictionary<Component, Action>>();
        public void Dispose() {
            if (disposed) return;
            disposed = true;
            foreach (var group in disabledGroups.ToArray())
                try { EnableMembers(group); } catch (Exception e) { PatcherLog.Warning("The patcher couldn't restore the activity of a scene object group. " + PatcherLog.ReportToAuthor, e); }
            foreach (var part in membershipEdits) NativeSceneObjects.RecordPartMembership(part, null);
            membershipEdits.Clear();
            fullDisables.Clear();
            try { own.ReleaseAll(); } catch (Exception e) { PatcherLog.Warning("The patcher couldn't restore visibility checks for moved parts. " + PatcherLog.ReportToAuthor, e); }
            try { ownSwitches.ReleaseAll(); } catch (Exception e) { PatcherLog.Warning("The patcher couldn't restore control of these objects to progression, map features and track construction. The objects may stop turning on or off as the game progresses. " + PatcherLog.ReportToAuthor, e); }
            if (ReferenceEquals(switches, ownSwitches)) { switches = null; switchHost = null; }
            ownHost.Dispose();
            if (ReferenceEquals(culling, own)) { culling = null; host = null; }
        }
        // Installs deferred own-culling hooks once native cullers start; logs failures once.
        internal static void Tick() { try { culling?.Tick(); } catch (Exception e) { tickFailures.Warning(e.GetBaseException().Message, SceneObjectRules.CullingUpdateFailure(null), e); } }
        static readonly LogOnce tickFailures = new LogOnce();
        internal static void WorldLoaded() => host?.WorldLoaded();
        internal static void ReportCulling() => culling?.Report();
        // Objects removed from GameObjectCuller lists by own culling, paired with culler and sphere visibility.
        internal static IEnumerable<Tuple<GameObject, Component, bool>> HandedOver() =>
            culling == null ? new Tuple<GameObject, Component, bool>[0] : culling.HandedOver().Where(item => item.Item1 as GameObject != null && item.Item2 as Component != null).Select(item => Tuple.Create((GameObject)item.Item1, (Component)item.Item2, item.Item3)).ToArray();
        internal static IReadOnlyList<ObservedRegion> OwnSpheres(GameObject root) => culling == null || root == null ? new ObservedRegion[0] : culling.Regions(root);
        // Authored/desired activity preserved across own-culling hides.
        internal static bool OwnActivity(GameObject go) => SharedEnabled(go) ?? CullingActivity.Desired(go.activeSelf, culling?.Desired(go));
        // Inventory Enabled readout: false if partially disabled, else game-switch or authored activity.
        internal static bool Enabled(GameObject go) => !partialDisables.ContainsKey(go) && (SharedEnabled(go) ?? Authored(go));
        // Game-switch Enabled applies to rail bridge roots/parts and any progression/feature-switched object.
        static bool? SharedEnabled(GameObject go) =>
            go != null && switches != null && (RailBridgeRoot(go) || RailBridgeRoot(NativeSceneObjects.TopObjectOf(go))) ? switches.Enabled(go) : ProgressionEnabled(go);
        internal static bool? ProgressionEnabled(GameObject go) => go == null ? null : switches?.ProgressionEnabled(go);
        // Routes marker/icon activity through GameSwitchActivity; SetActivity returns false if caller should switch directly.
        internal static bool ReadActivity(GameObject go, bool follower) => switches?.ReadActivity(go, go.activeSelf, follower) ?? go.activeSelf;
        internal static bool SetActivity(GameObject go, bool active, bool follower) => go != null && switches != null && switches.SetActivity(go, active, follower);
        internal static void HoldFollower(GameObject go, bool hold) { if (go != null) switches?.HoldFollower(go, hold); }
        // True when object is off solely due to progression/feature switch (excludes own-culled top objects).
        internal static bool OffThroughProgression(GameObject go) => ProgressionEnabled(go) == true && !Authored(go);
        // Amber warning when explicit disable holds against a game switch (clearOnly if Enable is refused).
        internal static string HoldWarning(GameObject go, bool clearOnly = false) => go == null || switches == null ? null : GameSwitchActivity.HoldWarning(switches.HeldAgainst(go), clearOnly);
        public string DisableRefusal(object target) => DisableProblem(target as GameObject);
        // Refuse explicit disable if shared activity or progression/feature list members are unavailable.
        internal static Refusal DisableProblemRefusal(GameObject go) {
            if (go == null) return null;
            if ((SwitchKinds(go) & GameSwitchActivity.Progressions) != 0 && switches == null) return GameSwitchActivity.UnsharedRefusalDetail;
            if (!SceneryAccess.HasProgressionLists && SceneryAccess.NamedInAnyListField(LoadedOf<ProgressionEntityObjectController>(), go)) return GameSwitchActivity.ProgressionMembersRefusalDetail;
            return null;
        }
        internal static string DisableProblem(GameObject go) => DisableProblemRefusal(go)?.Detail;
        // Resolves switch stand-in back to its target object so dependency scans keep real referrers.
        internal static GameObject HeldThrough(UnityEngine.Object standIn) => standIn is GameObject go && go != null ? switchHost?.HeldBy(go) : null;
        public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();

        public IReadOnlyList<CrossbuckPadIdentity> CrossbucksAt(string scene, string path) =>
            NativeSceneObjects.Crossbucks(scene, path).Select(pair => {
                var parent = ((GameObject)pair.Key).transform.parent;
                return new CrossbuckPadIdentity(pair.Key, pair.Value, parent == null ? Array.Empty<string>() : CrossingObjectWorld.CurrentPadMarkerIds(parent.gameObject));
            }).ToArray();
        static GameObject Root(object group) => group as GameObject ?? throw new InvalidOperationException("The group no longer exists");
        static GameObject PartObject(object part) => part as GameObject ?? throw new InvalidOperationException("The part no longer exists");
        static GameObject MembershipObject(object part) => part is Component component && component != null ? component.gameObject : part as GameObject;
        public object PartGroup(object part) => NativeSceneObjects.MembershipRoot(MembershipObject(part));
        public bool IsSeparatePart(object part) => NativeSceneObjects.IsSeparatePart(MembershipObject(part));
        public bool? PartMembership(object part) => NativeSceneObjects.PartMembership(MembershipObject(part));
        public bool? SeparateAt(object part, Placement inMap, Func<object, bool> held) {
            var go = MembershipObject(part);
            var root = NativeSceneObjects.MembershipRoot(go);
            if (root == null || inMap?.Position == null || inMap.Position.Length != 3 || inMap.Position.Any(value => Double.IsNaN(value) || Double.IsInfinity(value))) return null;
            return NativeSceneObjects.RangeParts(root).Any(other => other != null && other != go &&
                !NativeSceneObjects.IsSeparatePart(other) && trackPlaced?.Contains(other) != true &&
                (!other.transform.IsChildOf(go.transform) || held?.Invoke(other) == true) &&
                !SceneObjectRules.WithinGroupRange(inMap.Position, Coordinates(NativeInventory.MapPosition(other.transform))));
        }
        public void SetPartMembership(object part, bool? separate) {
            var go = MembershipObject(part);
            if (go == null || NativeSceneObjects.PartMembership(go) == separate) return;
            var root = NativeSceneObjects.MembershipRoot(go);
            if (separate.HasValue && root == null) throw new InvalidOperationException("This object has no group membership to change");
            var wasSeparate = NativeSceneObjects.IsSeparatePart(go);
            NativeSceneObjects.RecordPartMembership(go, separate);
            membershipEdits.RemoveWhere(member => member == null);
            if (separate.HasValue) membershipEdits.Add(go); else membershipEdits.Remove(go);
            if (root != null && wasSeparate != NativeSceneObjects.IsSeparatePart(go) && (fullDisables.Contains(root) || disabledGroups.Contains(root)))
                SyncDisabledGroup(root);
        }
        static bool Loaded(GameObject g) => SceneHierarchy.Loaded(g);
        public IReadOnlyList<object> Find(string scene, string path) =>
            SceneHierarchy.LoadedAt(scene, path).Where(g => Loaded(g) && NativeSceneObjects.ResolvesGroup(g)).Cast<object>().ToArray();
        public string Refusal(object group) => Problem(group as GameObject);
        // Construction segments apply only to rail bridge top objects carrying a TrackConstructionScenery.
        static TrackConstructionScenery OwnController(object group) => group is GameObject root && RailBridgeRoot(root) ? ConstructionSegmentNative.On(root) : null;
        public IReadOnlyList<string> ConstructionSegments(object group) => ConstructionSegmentNative.Segments(OwnController(group));
        public IReadOnlyList<string> NativeConstructionSegments(object group) => ConstructionSegmentNative.NativeOf(OwnController(group));
        public int SegmentMatches(string id) => ConstructionSegmentNative.Matches(id);
        public void SetConstructionSegments(object group, IReadOnlyList<string> ids) => ConstructionSegmentNative.Write(OwnController(group), ids);
        internal static Refusal ProblemRefusal(GameObject root) {
            if (!Loaded(root)) return new Refusal(RefusalCode.Scene, "The group's scene is not loaded");
            // Let holders (e.g. Bryson Yard) resolve so they report the structured refusal reason.
            var verdict = NativeSceneObjects.VerdictOf(root);
            var refusal = SceneObjectRules.GroupRefusalDetail(verdict, NativeSceneObjects.PartVerdictOf(root));
            if (refusal != null) return refusal;
            if (verdict?.Disposition != GroupDisposition.Group) return new Refusal(RefusalCode.Structure, "This object is not a listed group");
            var components = root.GetComponentsInChildren<Component>(true);
            for (var i = 0; i < components.Length; i++) {
                var c = components[i];
                if (c == null) return new Refusal(RefusalCode.Structure, "Missing script in the group hierarchy");
                if (c is Rigidbody) return new Refusal(RefusalCode.Structure, "The group contains a rigidbody; only static colliders are supported");
            }
            // Rail bridge moves must leave track-owned scenery in place.
            if (verdict.Bridge == BridgeKind.Rail) {
                var owned = SceneObjectRules.TrackOwnedRefusal(components.Select(c => c.GetType().FullName));
                if (owned != null) return new Refusal(RefusalCode.Structure, owned);
            }
            return PileRefusal(components) ?? MaskRefusal(root);
        }
        internal static string Problem(GameObject root) => ProblemRefusal(root)?.Detail;
        // Refuse edits on mask-holding groups when ground mask members are unavailable.
        internal static Refusal MaskRefusal(GameObject root) =>
            root != null && !GroundMaskWorld.Available && GroundMaskWorld.Holds(root) ? new Refusal(RefusalCode.Members, "The game's ground mask members are unavailable, so you can't move, enable, or disable this group or its parts.") : null;
        internal static string MaskProblem(GameObject root) => MaskRefusal(root)?.Detail;
        // Resolve SimpleCuller-only children and top objects so they fail with PartRefusal.
        public IReadOnlyList<object> FindParts(string scene, string path) =>
            SceneHierarchy.LoadedAt(scene, path).Where(g => Loaded(g) && NativeSceneObjects.ResolvesPart(g)).Cast<object>().ToArray();
        public string PartRefusal(object part) => PartProblem(part as GameObject);
        internal static Refusal PartProblemRefusal(GameObject part) => PartProblemRefusal(part, null);
        internal static Refusal PartProblemRefusal(GameObject part, Func<GameObject, Refusal> rootRefusal) {
            if (!Loaded(part)) return new Refusal(RefusalCode.Scene, "The part's scene is not loaded");
            var rule = SceneObjectRules.PartRefusalDetail(NativeSceneObjects.PartVerdictOf(part), NativeSceneObjects.VerdictOf(part));
            if (rule != null) return rule;
            if (!NativeSceneObjects.IsPart(part)) return new Refusal(RefusalCode.Structure, "This object is not listed as a part");
            var root = NativeSceneObjects.TopObjectOf(part);
            return root == null ? new Refusal(RefusalCode.Structure, "The group of this part is no longer listed")
                : (rootRefusal != null ? rootRefusal(root) : ProblemRefusal(root));
        }
        internal static string PartProblem(GameObject part) => PartProblemRefusal(part)?.Detail;
        public string ActivityRefusal(object part) => ActivityProblem(part as GameObject);
        // Refuse Enabled edits on culler-switched or marker-holding parts (construction-switched objects allow explicit disables).
        internal static Refusal ActivityProblemRefusal(GameObject go) => go == null ? null : SwitchedPartRefusal(go) ?? MarkerActivityRefusal(go);
        internal static string ActivityProblem(GameObject go) => ActivityProblemRefusal(go)?.Detail;
        public string GroupActivityRefusal(object group) => MarkerActivityProblem(group as GameObject);
        // Disabling marker-holding objects would unregister their markers from track.
        static Refusal MarkerActivityRefusal(GameObject go) {
            if (go == null) return null;
            var verdict = NativeSceneObjects.VerdictOf(go);
            if (verdict?.Disposition == GroupDisposition.Group) return verdict.HoldsTrackMarkers ? new Refusal(RefusalCode.CrossingNoActivity, SceneObjectRules.MarkerActivityRefusal) : null;
            if (!NativeSceneObjects.IsPart(go)) return null;
            return go.GetComponentsInChildren<TrackMarker>(true).Any(c => c != null && (c.gameObject.hideFlags & HideFlags.DontSave) == 0) ? new Refusal(RefusalCode.CrossingNoActivity, SceneObjectRules.MarkerActivityRefusal) : null;
        }
        static string MarkerActivityProblem(GameObject go) => MarkerActivityRefusal(go)?.Detail;
        public string FollowingRefusal(object target) => FollowingProblem(target as GameObject);
        internal static string FollowingProblem(GameObject go) => SceneObjectRules.FollowingRefusal(BridgeKindOf(go));
        // Inherit bridge kind from the group's top scene object.
        internal static BridgeKind BridgeKindOf(GameObject go) {
            if (go == null) return BridgeKind.None;
            var verdict = NativeSceneObjects.VerdictOf(go);
            if (verdict?.Disposition != GroupDisposition.Group) verdict = NativeSceneObjects.VerdictOf(NativeSceneObjects.TopObjectOf(go));
            return verdict?.Disposition == GroupDisposition.Group ? verdict.Bridge : BridgeKind.None;
        }
        static bool RailBridgeRoot(GameObject go) { var verdict = NativeSceneObjects.VerdictOf(go); return verdict?.Disposition == GroupDisposition.Group && verdict.Bridge == BridgeKind.Rail; }
        // ProgressionEntityObjectController (Awake/IndustriesDidChange) and MapFeature.gameObjectsEnableOnUnlock drive game switches in 0.6.3.
        internal const string ProgressionControllerType = "Game.Progression.ProgressionEntityObjectController", MapFeatureType = "Game.Progression.MapFeature";
        static string SwitchMembersProblem =>
            !SceneryAccess.HasProgressionLists ? "The patcher can't read which objects the game's progression controllers switch on or off. " + PatcherLog.ReportToAuthor : null;
        // Cache scene switch components until loaded scenes change.
        static readonly Dictionary<Type, Component[]> loadedSwitches = new Dictionary<Type, Component[]>();
        static string switchScenes;
        static int switchScenesFrame = -1;
        static IEnumerable<T> LoadedOf<T>() where T : Component {
            var type = typeof(T);
            if (switchScenesFrame != Time.frameCount) {
                switchScenesFrame = Time.frameCount;
                var key = new System.Text.StringBuilder();
                for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++) {
                    var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    key.Append(scene.handle).Append(scene.isLoaded ? '+' : '-').Append(',');
                }
                var text = key.ToString();
                if (text != switchScenes) { switchScenes = text; loadedSwitches.Clear(); }
            }
            if (!loadedSwitches.TryGetValue(type, out var found) || found.Any(c => c == null))
                loadedSwitches[type] = found = Resources.FindObjectsOfTypeAll<T>().Where(c => c != null && Loaded(c.gameObject)).Cast<Component>().ToArray();
            return found.Cast<T>();
        }
        // Returns live game arrays/lists so SwitchHost can divert slots to stand-ins.
        static IEnumerable<KeyValuePair<IList, GameSwitch>> SwitchLists() {
            foreach (var controller in LoadedOf<TrackConstructionScenery>())
                if (controller.entries != null)
                    foreach (var entry in controller.entries)
                        if (entry.targets != null) yield return new KeyValuePair<IList, GameSwitch>(entry.targets, GameSwitch.Construction);
            if (SceneryAccess.HasProgressionLists)
                foreach (var controller in LoadedOf<ProgressionEntityObjectController>()) {
                    var on = SceneryAccess.ActiveOnProgressionEnabled(controller);
                    if (on != null) yield return new KeyValuePair<IList, GameSwitch>(on, GameSwitch.Progression);
                    var off = SceneryAccess.InactiveOnProgressionEnabled(controller);
                    if (off != null) yield return new KeyValuePair<IList, GameSwitch>(off, GameSwitch.Progression);
                }
            foreach (var feature in LoadedOf<MapFeature>())
                if (feature.gameObjectsEnableOnUnlock != null) yield return new KeyValuePair<IList, GameSwitch>(feature.gameObjectsEnableOnUnlock, GameSwitch.MapFeature);
        }
        // Per-frame map of game-switched GameObjects.
        static Dictionary<GameObject, GameSwitch> switchTargets;
        static int targetsFrame = -1;
        static Dictionary<GameObject, GameSwitch> SwitchTargets() {
            if (switchTargets != null && targetsFrame == Time.frameCount) return switchTargets;
            var found = new Dictionary<GameObject, GameSwitch>();
            foreach (var list in SwitchLists())
                foreach (var item in list.Key)
                    if (item is GameObject target && target != null) found[target] = (found.TryGetValue(target, out var kinds) ? kinds : GameSwitch.None) | list.Value;
            targetsFrame = Time.frameCount;
            return switchTargets = found;
        }
        // Include diverted objects whose switches now point to stand-ins.
        internal static GameSwitch SwitchKinds(GameObject go) =>
            go == null ? GameSwitch.None : (SwitchTargets().TryGetValue(go, out var kinds) ? kinds : GameSwitch.None) | (switchHost?.Kinds(go) ?? GameSwitch.None);
        internal static bool GameSwitched(GameObject go) => SwitchKinds(go) != GameSwitch.None;
        // All switched objects (including diverted ones) at or below root.
        static IEnumerable<object> SwitchNodes(GameObject root) =>
            SwitchTargets().Keys.Concat(switchHost?.Held ?? Enumerable.Empty<GameObject>()).Where(go => go != null && go.transform.IsChildOf(root.transform)).Distinct().Cast<object>().ToArray();
        // Diverts game switch list slots to hidden SwitchStandIn objects so the patcher arbitrates final activity.
        sealed class SwitchHost : IGameSwitchHost {
            sealed class Diversion { internal GameObject StandIn; internal GameSwitch Kinds; internal IReadOnlyList<KeyValuePair<IList, int>> Slots; }
            readonly Dictionary<GameObject, Diversion> diversions = new Dictionary<GameObject, Diversion>();
            internal GameSwitch Kinds(GameObject go) => diversions.TryGetValue(go, out var diversion) ? diversion.Kinds : GameSwitch.None;
            internal IEnumerable<GameObject> Held => diversions.Keys.ToArray();
            internal GameObject HeldBy(GameObject standIn) => diversions.FirstOrDefault(pair => pair.Value.StandIn == standIn).Key;
            public GameSwitch Switches(object node) => node is GameObject go && go != null ? SwitchKinds(go) : GameSwitch.None;
            public bool Active(object node) => ((GameObject)node).activeSelf;
            public void Divert(object node, bool choice, Action<bool> changed) {
                var go = (GameObject)node;
                var standIn = new GameObject("Scene Patcher switch stand-in") { hideFlags = HideFlags.HideAndDontSave };
                try {
                    standIn.SetActive(choice);
                    var forward = standIn.AddComponent<SwitchStandIn>(); forward.Changed = changed; forward.Path = SceneHierarchy.PathOf(go.transform);
                    // Only record diversion once all list slots are diverted (partial failures roll back).
                    var slots = SwitchSlots.Divert(SwitchLists(), go, standIn, out var kinds);
                    diversions[go] = new Diversion { StandIn = standIn, Slots = slots, Kinds = kinds };
                } catch {
                    var behaviour = standIn.GetComponent<SwitchStandIn>(); if (behaviour != null) behaviour.Changed = null;
                    UnityEngine.Object.Destroy(standIn);
                    throw;
                } finally { switchTargets = null; }
            }
            public void Restore(object node) {
                if (!(node is GameObject go) || !diversions.TryGetValue(go, out var diversion)) return;
                diversions.Remove(go);
                SwitchSlots.Restore(diversion.Slots, go, diversion.StandIn);
                if (diversion.StandIn != null) { var standIn = diversion.StandIn.GetComponent<SwitchStandIn>(); if (standIn != null) standIn.Changed = null; UnityEngine.Object.Destroy(diversion.StandIn); }
                switchTargets = null;
            }
            public void SetActive(object node, bool active) { ((GameObject)node).SetActive(active); Physics.SyncTransforms(); }
            public bool Alive(object node) => node is GameObject go && go != null;
            internal void Unload() { foreach (var diversion in diversions.Values) if (diversion.StandIn != null) UnityEngine.Object.Destroy(diversion.StandIn); diversions.Clear(); }
        }
        // Returns segment IDs (including missing ones) from the controlling TrackConstructionScenery.
        internal static string[] ConstructionSegmentsOf(GameObject go) {
            if (go == null) return null;
            for (var t = go.transform; t != null; t = t.parent) {
                var controller = t.GetComponent<TrackConstructionScenery>();
                if (controller != null) return controller.segmentIds ?? throw new InvalidOperationException("The construction segment IDs are unavailable.");
            }
            return null;
        }
        // GameObjectCuller-switched parts cannot hold an explicit Enabled setting.
        internal static Refusal SwitchedPartRefusal(GameObject part) {
            var root = NativeSceneObjects.TopObjectOf(part);
            return root != null && ListingCuller(part, root) != null ? new Refusal(RefusalCode.Camera, "The game's culler enables and disables this part based on camera distance. It would override a saved Enabled setting, so the patcher cannot keep that setting applied") : null;
        }
        static GameObjectCuller ListingCuller(GameObject go, GameObject root) {
            if (root == null) return null;
            foreach (var culler in root.GetComponentsInChildren<GameObjectCuller>(true))
                if (Switches(culler).Contains(go)) return culler;
            return null;
        }
        // True if culler still lists go or own culling handed it over.
        internal static bool ListedOn(GameObject go, GameObject holder) =>
            go != null && holder != null && holder.GetComponents<GameObjectCuller>().Any(culler => culler != null && Switches(culler).Contains(go));
        // True if an active SimpleCuller on go switches it by camera distance.
        internal static bool SwitchesItself(GameObject go) { var group = GroupOf(go.GetComponent<SimpleCuller>()); return group != null && group.enabled; }
        internal static bool RegisterCrossingMast(GameObject controller, GameObject mast) {
            var cullers = controller.GetComponents<GameObjectCuller>();
            if (cullers.Length == 0) return true;
            if (cullers.Length != 1 || cullers[0].gameObjects == null)
                throw new InvalidOperationException("The crossing controller's culling list is unavailable.");
            var visible = !CullingAccess.IsNotVisible(cullers[0]);
            cullers[0].gameObjects.Add(mast);
            return visible;
        }
        internal static void UnregisterCrossingMast(GameObject controller, GameObject mast) {
            if (controller == null) return;
            foreach (var culler in controller.GetComponents<GameObjectCuller>())
                culler.gameObjects?.Remove(mast);
        }
        static SimpleCuller OwnSimple(GameObject root) => root.GetComponent<SimpleCuller>();
        static CullingGroup GroupOf(SimpleCuller culler) => CullingAccess.Group(culler);
        // Authored activity treats culler-hidden objects as active; listingRoot overrides top object (e.g. crossing controller).
        internal static bool Authored(GameObject go, GameObject listingRoot = null) {
            // Check diverted game-switch effective state and own-culling desired state before raw activeSelf.
            var shared = switches?.Effective(go);
            if (shared != null) return shared.Value;
            var desired = culling?.Desired(go);
            if (desired != null) return desired.Value;
            if (go.activeSelf) return true;
            var group = GroupOf(OwnSimple(go));
            if (AuthoredActivity.Enabled(false, group != null && group.enabled, group != null && group.enabled && group.IsVisible(0))) return true;
            var culler = ListingCuller(go, listingRoot ?? NativeSceneObjects.TopObjectOf(go) ?? go);
            return culler != null && AuthoredActivity.Enabled(false, true, CullingAccess.IsVisible(culler));
        }
        // True when object is off solely due to own culling, SimpleCuller, or ancestor GameObjectCuller.
        internal static bool OffThroughCuller(GameObject go) {
            var group = GroupOf(OwnSimple(go));
            var listing = new List<KeyValuePair<bool, bool>>();
            var cullers = new List<GameObjectCuller>();
            for (var t = go.transform; t != null; t = t.parent) cullers.AddRange(t.GetComponents<GameObjectCuller>());
            var root = NativeSceneObjects.TopObjectOf(go);
            if (root != null) cullers.AddRange(root.GetComponentsInChildren<GameObjectCuller>(true));
            foreach (var culler in cullers.Distinct())
                if (culler != null) listing.Add(new KeyValuePair<bool, bool>(Switches(culler).Contains(go), CullingAccess.IsVisible(culler)));
            return CullingActivity.OffThroughCuller(culling?.Desired(go), group != null && group.enabled, group != null && group.enabled && group.IsVisible(0), listing);
        }
        static double[] Coordinates(Vector3 v) => SceneHierarchy.Coordinates(v);
        static double[] Coordinates(Quaternion q) => SceneHierarchy.Coordinates(q);
        public GroupObservation Observe(object target) => Observe(target, null, null);
        // listingRoot overrides culler owner; moves identifies runtime-animated transforms beyond SceneObjectRules.
        internal GroupObservation Observe(object target, GameObject listingRoot, Func<Transform, bool> moves) {
            var root = Root(target);
            var t = root.transform;
            var allComponents = root.GetComponentsInChildren<Component>(true);
            var transforms = new List<Transform>();
            var simpleCullers = new List<SimpleCuller>();
            var hasSimpleCuller = new HashSet<Transform>();
            var rendererCullers = new List<RendererCuller>();
            var goCullers = new List<GameObjectCuller>();
            var piles = new List<BulkScenery>();
            SimpleCuller ownSimple = null;
            for (var i = 0; i < allComponents.Length; i++) {
                var component = allComponents[i];
                if (component == null) continue;
                if (component is Transform tr) transforms.Add(tr);
                else if (component is SimpleCuller sc) { simpleCullers.Add(sc); hasSimpleCuller.Add(sc.transform); if (sc.transform == t && ownSimple == null) ownSimple = sc; }
                else if (component is RendererCuller rc) rendererCullers.Add(rc);
                else if (component is GameObjectCuller goc) goCullers.Add(goc);
                else if (component is BulkScenery bulk) piles.Add(bulk);
            }
            if (piles.Count != 0) {
                foreach (var gone in laidOut.Keys.Where(pile => pile == null).ToList()) laidOut.Remove(gone);
                for (var i = 0; i < piles.Count; i++) if (!laidOut.ContainsKey(piles[i])) laidOut[piles[i]] = PileAt(piles[i]);
            }
            var position = NativeInventory.MapPosition(t); var rotation = t.rotation;
            var invRotation = Quaternion.Inverse(rotation);
            var state = new ObjectState(new Placement(Coordinates(position), Coordinates(rotation)), Enabled(root));
            var listed = new HashSet<GameObject>();
            var goCullerSwitches = goCullers.Count == 0 ? null : new GameObject[goCullers.Count][];
            for (var i = 0; i < goCullers.Count; i++) {
                var switched = Switches(goCullers[i]);
                goCullerSwitches[i] = switched;
                for (var j = 0; j < switched.Length; j++) listed.Add(switched[j]);
            }
            NativeSceneObjects.Verdicts();
            var parts = new List<GroupPart>(transforms.Count);
            var relPaths = new Dictionary<Transform, string>(transforms.Count) { [t] = "." };
            var transientSet = new HashSet<Transform>();
            var separateSet = new Dictionary<Transform, bool>(transforms.Count) { [t] = false };
            for (var i = 0; i < transforms.Count; i++) {
                var part = transforms[i];
                if (part == t) continue;
                var parent = part.parent;
                var isTransient = (part.gameObject.hideFlags & HideFlags.DontSave) != 0 || (parent != null && transientSet.Contains(parent));
                if (isTransient) { transientSet.Add(part); continue; }
                var rel = parent != null && relPaths.TryGetValue(parent, out var parentRel) ? parentRel + "/" + part.name : Relative(t, part);
                relPaths[part] = rel;
                var ownSep = NativeSceneObjects.OwnSeparateBranchNoRefresh(part.gameObject);
                var separate = ownSep ?? (parent != null && separateSet.TryGetValue(parent, out var parentSep) && parentSep);
                separateSet[part] = separate;
                var local = t.InverseTransformPoint(part.position); var turn = invRotation * part.rotation;
                // Culler/switch-controlled parts omit own activity from invariant checks.
                var switched = hasSimpleCuller.Contains(part) || listed.Contains(part.gameObject) || GameSwitched(part.gameObject);
                parts.Add(new GroupPart(rel + "#" + part.GetInstanceID(), Coordinates(local), Coordinates(turn), switched ? Authored(part.gameObject, listingRoot) : OwnActivity(part.gameObject), switched, part.gameObject, parent == t ? null : parent.gameObject, NativeSceneObjects.Animated(part, t) || (moves != null && moves(part)), separate));
            }
            var cullers = new List<GroupCuller>(simpleCullers.Count + rendererCullers.Count + goCullers.Count);
            var regions = culling == null ? new ObservedRegion[0] : culling.Regions(root);
            for (var i = 0; i < simpleCullers.Count; i++) {
                var culler = simpleCullers[i];
                var group = GroupOf(culler); var spheres = CullingAccess.Spheres(culler);
                var holds = group != null && group.enabled && spheres != null && spheres.Length > 0 && (culler.transform == t || culler.transform.parent.gameObject.activeInHierarchy);
                // Report both live sphere radius and authored culler radius.
                var authored = culler.radius;
                var radius = spheres != null && spheres.Length > 0 ? spheres[0].radius : authored;
                var cullerPath = relPaths.TryGetValue(culler.transform, out var cp) ? cp : Relative(t, culler.transform);
                cullers.Add(new GroupCuller(cullerPath + "|" + culler.GetType().FullName, holds ? Map(spheres[0].position, culler.transform) : null, Map(culler.transform.position, culler.transform), radius, authored, culler.gameObject, null, CullerKind.Simple, culler, regions.Count == 0 ? (IEnumerable<ObservedRegion>)regions : regions.Where(r => ReferenceEquals(r.Culler, culler))));
            }
            for (var i = 0; i < rendererCullers.Count; i++) {
                var culler = rendererCullers[i];
                var token = CullingAccess.Token(culler);
                var cullerPath = relPaths.TryGetValue(culler.transform, out var cp) ? cp : Relative(t, culler.transform);
                cullers.Add(new GroupCuller(cullerPath + "|" + culler.GetType().FullName, Registered(token, culler.transform), Map(culler.transform.position, culler.transform), SphereRadius(token, culler.radius), culler.radius, culler.gameObject, Array.Empty<GameObject>(),
                    CullerKind.Renderer, culler, regions.Count == 0 ? (IEnumerable<ObservedRegion>)regions : regions.Where(r => ReferenceEquals(r.Culler, culler))));
            }
            for (var i = 0; i < goCullers.Count; i++) {
                var culler = goCullers[i];
                var token = CullingAccess.Token(culler);
                var cullerPath = relPaths.TryGetValue(culler.transform, out var cp) ? cp : Relative(t, culler.transform);
                cullers.Add(new GroupCuller(cullerPath + "|" + culler.GetType().FullName, Registered(token, culler.transform), Map(culler.transform.position, culler.transform), SphereRadius(token, culler.radius), culler.radius, culler.gameObject, goCullerSwitches[i],
                    CullerKind.GameObject, culler, regions.Count == 0 ? (IEnumerable<ObservedRegion>)regions : regions.Where(r => ReferenceEquals(r.Culler, culler))));
            }
            var ownGroup = GroupOf(ownSimple);
            var verdict = NativeSceneObjects.VerdictOf(root);
            // Bridge edits verify colliders; rail bridges also verify nearby track-owned scenery.
            var bridge = verdict?.Disposition == GroupDisposition.Group && (verdict.Bridge == BridgeKind.Rail || verdict.Bridge == BridgeKind.Road);
            var rail = bridge && verdict.Bridge == BridgeKind.Rail;
            // Only bridge observations inspect collider world bounds; mutators already sync physics after writing.
            if (bridge) Physics.SyncTransforms();
            return new GroupObservation(state, parts, cullers, t.parent, ownGroup == null ? (bool?)null : ownGroup.enabled, bridge ? Colliders(t) : null, rail ? TrackScenery(root) : null, partialDisables.ContainsKey(root));
        }
        // Pin initial nearby AutoTrestles per bridge so moves compare the same set.
        static readonly Dictionary<GameObject, AutoTrestle.AutoTrestle[]> trestles = new Dictionary<GameObject, AutoTrestle.AutoTrestle[]>();
        static string TrackScenery(GameObject root) {
            if (!trestles.TryGetValue(root, out var selected)) trestles[root] = selected = BridgeFamily.TrestlesNear(root.transform.position);
            return BridgeFamily.DescribeTrestles(selected);
        }
        // Compare scene-saved colliders only (excludes runtime-generated objects).
        static IEnumerable<ColliderState> Colliders(Transform root) {
            var found = new List<ColliderState>();
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) {
                if (c == null || NativeSceneObjects.Transient(c.transform, root)) continue;
                var chain = true;
                for (var node = c.transform; node != null && node != root; node = node.parent) chain &= node.gameObject.activeSelf;
                var local = root.InverseTransformPoint(c.transform.position); var turn = Quaternion.Inverse(root.rotation) * c.transform.rotation;
                var enabled = c.enabled || partialDisables.TryGetValue(root.gameObject, out var suppressed) && suppressed.ContainsKey(c);
                found.Add(new ColliderState(Relative(root, c.transform) + "|" + c.GetType().FullName + "|" + c.GetInstanceID(), BridgeFamily.Shape(c), enabled, chain, c.gameObject.activeInHierarchy,
                    Coordinates(local), Coordinates(turn), BridgeFamily.BoundsFollow(c)));
            }
            return found;
        }
        public PartObservation ObservePart(object target) {
            var part = PartObject(target);
            var root = NativeSceneObjects.TopObjectOf(part) ?? throw new InvalidOperationException("The group of this part is no longer listed");
            var group = Observe(root);
            var position = NativeInventory.MapPosition(part.transform);
            // Unpinned parts stay relative to their immediate parent.
            var parent = part.transform.parent;
            var parentPlacement = parent == null ? null : new Placement(Coordinates(NativeInventory.MapPosition(parent)), Coordinates(parent.rotation));
            return new PartObservation(new ObjectState(new Placement(Coordinates(position), Coordinates(part.transform.rotation)), Enabled(part)), root, group, parent == null ? null : parent.gameObject, parentPlacement, NativeSceneObjects.IsSeparatePart(part));
        }
        static GameObject[] Switches(GameObjectCuller culler) =>
            ListedObjects.Union(culler.gameObjects?.Cast<object>(), culling?.HandedOver(culler)).OfType<GameObject>().Where(go => go != null).ToArray();
        // Read live sphere radius from CullingManager when registered; fall back to authored radius.
        static double SphereRadius(CullingManager.Token token, float authoredRadius) {
            if (token != null && !token.IsRemoved) {
                var index = token.Index;
                var all = CullingAccess.Spheres(token.Manager);
                if (all != null && index >= 0 && index < all.Length) return all[index].radius;
            }
            return authoredRadius;
        }
        // Collects presence corners from meshes, colliders, and lights (ignoring transient/excluded objects).
        public IReadOnlyList<IReadOnlyList<double>> Presence(object target, IReadOnlyList<object> without) {
            var part = PartObject(target).transform;
            var skip = (without ?? new object[0]).OfType<GameObject>().Where(go => go != null).Select(go => go.transform).ToArray();
            // Exclude runtime-generated objects (e.g. pile colliders) so presence stays camera-independent.
            bool Counts(Component c) => c != null && !skip.Any(c.transform.IsChildOf) && !NativeSceneObjects.Transient(c.transform, part);
            var points = new List<Vector3>();
            // Fall back to object position when inactive/meshless renderer or collider has no bounds.
            void Add(IEnumerable<Vector3> corners, Component c) { var found = corners.ToList(); if (found.Count == 0) found.Add(c.transform.position); points.AddRange(found); }
            foreach (var shape in part.GetComponentsInChildren<Renderer>(true))
                if (Counts(shape) && SceneObjectRules.GivesPresence(shape.GetType().FullName, true, false, false)) Add(Corners(shape), shape);
            var shapes = points.Count;
            foreach (var collider in part.GetComponentsInChildren<Collider>(true)) if (Counts(collider)) Add(Corners(collider), collider);
            // BulkScenery has no saved renderer/collider; use its culling sphere.
            if (CullingAccess.HasBulkMembers)
                foreach (var pile in part.GetComponentsInChildren<BulkScenery>(true))
                    if (Counts(pile)) { var r = CullingAccess.BulkCullingRadius(pile); for (var i = 0; i < 8; i++) points.Add(pile.transform.position + Sign(i) * r); shapes++; }
            if (shapes == 0) foreach (var light in part.GetComponentsInChildren<Light>(true)) if (Counts(light)) points.Add(light.transform.position);
            var moves = NativeInventory.MovesWithOrigin(part);
            return points.Select(point => { var map = NativeInventory.MapPosition(point, moves); return (IReadOnlyList<double>)new double[] { map.x, map.y, map.z }; }).ToArray();
        }
        public IReadOnlyList<double> Anchor(object target) {
            var part = PartObject(target).transform;
            var map = NativeInventory.MapPosition(part.position, NativeInventory.MovesWithOrigin(part));
            return new double[] { map.x, map.y, map.z };
        }
        internal static IEnumerable<Vector3> Corners(Collider collider) {
            Bounds local;
            if (collider is BoxCollider box) local = new Bounds(box.center, box.size);
            else if (collider is SphereCollider sphere) local = new Bounds(sphere.center, Vector3.one * sphere.radius * 2);
            else if (collider is CapsuleCollider capsule) { var size = Vector3.one * capsule.radius * 2; size[capsule.direction] = Math.Max(capsule.height, capsule.radius * 2); local = new Bounds(capsule.center, size); }
            else if (collider is MeshCollider mesh && mesh.sharedMesh != null) local = mesh.sharedMesh.bounds;
            else {
                if (collider.enabled && collider.gameObject.activeInHierarchy) { var b = collider.bounds; for (var i = 0; i < 8; i++) yield return b.center + Vector3.Scale(b.extents, Sign(i)); }
                yield break;
            }
            var matrix = collider.transform.localToWorldMatrix;
            for (var i = 0; i < 8; i++) yield return matrix.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents, Sign(i)));
        }
        static Vector3 Sign(int i) => new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1);
        static IEnumerable<Vector3> Corners(Renderer shape) {
            Bounds local; Matrix4x4 matrix;
            if (shape is SkinnedMeshRenderer skinned) { local = skinned.localBounds; matrix = (skinned.rootBone != null ? skinned.rootBone : skinned.transform).localToWorldMatrix; }
            else {
                var filter = shape.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null) { local = filter.sharedMesh.bounds; matrix = shape.transform.localToWorldMatrix; }
                else if (shape.gameObject.activeInHierarchy) { local = shape.bounds; matrix = Matrix4x4.identity; }
                else yield break;
            }
            for (var i = 0; i < 8; i++)
                yield return matrix.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
        }
        static string Relative(Transform root, Transform t) => t == root ? "." : Relative(root, t.parent) + "/" + t.name;
        static double[] Map(Vector3 scene, Transform owner) { var p = NativeInventory.MapPosition(scene, NativeInventory.MovesWithOrigin(owner)); return new double[] { p.x, p.y, p.z }; }
        static double[] Registered(CullingManager.Token token, Transform owner) {
            if (token == null || token.IsRemoved) return null;
            var index = token.Index;
            var all = CullingAccess.Spheres(token.Manager);
            if (all == null || index < 0 || index >= all.Length) throw new InvalidOperationException("Culling sphere index out of range");
            return Map(all[index].position, owner);
        }
        public void SetActive(object target, bool active) {
            var root = Root(target);
            if (!active) {
                SyncDisabledGroup(root);
                return;
            }
            if (disabledGroups.Contains(root)) EnableMembers(root);
            else {
                Switch(root, true);
                fullDisables.Remove(root);
            }
        }
        // Keep top object game-controlled while separate parts need its hierarchy; carry disable across modes.
        void SyncDisabledGroup(GameObject root) {
            var selective = root.GetComponentsInChildren<Transform>(true).Any(part => part != root.transform && NativeSceneObjects.IsSeparatePart(part.gameObject));
            if (selective) {
                SuppressMembers(root);
                if (fullDisables.Contains(root)) {
                    Switch(root, true);
                    fullDisables.Remove(root);
                }
            } else {
                fullDisables.Add(root);
                Switch(root, false);
                EnableMembers(root);
            }
        }
        // Suppress member outputs while keeping holder above separate parts under game rules.
        void SuppressMembers(GameObject root) {
            if (!partialDisables.TryGetValue(root, out var restores)) {
                partialDisables.Add(root, restores = new Dictionary<Component, Action>());
                disabledGroups.Add(root);
            }
            foreach (var component in restores.Keys.Where(component => component == null || NativeSceneObjects.SeparateFrom(root.transform, component.transform)).ToArray()) {
                restores[component]();
                restores.Remove(component);
            }
            foreach (var component in root.GetComponentsInChildren<Component>(true)) {
                if (component == null || restores.ContainsKey(component) || NativeSceneObjects.SeparateFrom(root.transform, component.transform)) continue;
                if (component is Renderer draw && !draw.forceRenderingOff) {
                    restores.Add(draw, () => { if (draw != null) draw.forceRenderingOff = false; });
                    draw.forceRenderingOff = true;
                } else if (component is Collider shape && shape.enabled) {
                    restores.Add(shape, () => { if (shape != null) shape.enabled = true; });
                    shape.enabled = false;
                } else if (component is Behaviour behaviour && behaviour.enabled &&
                    (behaviour is Light || behaviour is BulkScenery || SceneObjectRules.HoldsGroundMask(new[] { behaviour.GetType().FullName }) || behaviour.GetType().FullName == CommandBand.PickableToggle)) {
                    restores.Add(behaviour, () => { if (behaviour != null) behaviour.enabled = true; });
                    behaviour.enabled = false;
                }
            }
            Physics.SyncTransforms();
        }
        void EnableMembers(GameObject root) {
            if (!partialDisables.TryGetValue(root, out var restores)) return;
            foreach (var restore in restores.Values) restore();
            partialDisables.Remove(root);
            disabledGroups.Remove(root);
            Physics.SyncTransforms();
        }
        public void SetPartActive(object target, bool active) => Switch(PartObject(target), active);
        // Disable SimpleCuller's CullingGroup while object is off so it stops firing visibility events.
        void Switch(GameObject go, bool active) {
            var group = GroupOf(OwnSimple(go));
            // Diverted game-switch disable holds off the switch; Enable restores switch's choice.
            if (!disposed && ownSwitches.Set(go, active)) { if (group != null) group.enabled = active; Physics.SyncTransforms(); return; }
            // Own-culled objects store desired activity and follow their spheres.
            if (!disposed && own.SetDesired(go, active)) { if (group != null) group.enabled = active; Physics.SyncTransforms(); return; }
            // Re-enabling respects CullingGroup visibility so far objects stay hidden until camera approaches.
            if (active) { if (group != null) group.enabled = true; go.SetActive(group == null || group.IsVisible(0)); }
            else { if (group != null) group.enabled = false; go.SetActive(false); }
            Physics.SyncTransforms();
        }
        public void SetPlacement(object target, Placement placement) {
            var root = Root(target).transform;
            var boundaries = root.GetComponentsInChildren<Transform>(true).Where(part => part != root &&
                NativeSceneObjects.SeparateFrom(root, part) != NativeSceneObjects.SeparateFrom(root, part.parent))
                .Select(part => (part, separate: NativeSceneObjects.SeparateFrom(root, part), before: part.position, rotation: part.rotation)).ToArray();
            Place(root.gameObject, placement);
            // Capture world poses of members under separate parts before restoring their parent.
            var after = boundaries.Select(b => (b.part.position, b.part.rotation)).ToArray();
            for (var i = 0; i < boundaries.Length; i++) {
                var (part, separate, before, rotation) = boundaries[i];
                part.SetPositionAndRotation(separate ? before : after[i].position, separate ? rotation : after[i].rotation);
            }
            if (boundaries.Length != 0) Physics.SyncTransforms();
        }
        public void SetPartPlacement(object target, Placement placement) => Place(PartObject(target), placement);
        static void Place(GameObject go, Placement placement) {
            SceneHierarchy.WritePlacement(go.transform, placement.Position, placement.Rotation, floatingOriginOnly: false);
            // Sync physics immediately so moved static colliders match queries and checks.
            Physics.SyncTransforms();
        }
        public void RefreshCulling(object target, CullingPlan plan) {
            // Disposed world already returned own culling to the game; ignore late refreshes.
            if (disposed) return;
            var root = Root(target);
            // Inactive cullers hold no sphere and register at current placement when enabled.
            foreach (var culler in root.GetComponentsInChildren<RendererCuller>(true))
                if (culler.isActiveAndEnabled) CullingAccess.RefreshRenderer(culler);
            foreach (var culler in root.GetComponentsInChildren<GameObjectCuller>(true))
                if (culler.isActiveAndEnabled) CullingAccess.RefreshSwitcher(culler);
            // SimpleCuller Update does not run while culled, so notify it directly.
            foreach (var culler in root.GetComponentsInChildren<SimpleCuller>(true))
                if (CullingAccess.Spheres(culler) != null) CullingAccess.NotifyTransformChanged(culler);
            RefreshPiles(root);
            // Moved parts outside original spheres receive own spheres via own.Apply.
            own.Apply(root, plan);
            // Reconcile switch-controlled objects entering or leaving own culling.
            ownSwitches.Settle(SwitchNodes(root));
            Physics.SyncTransforms();
        }
        // Update culling sphere for moved BulkScenery; visible piles regenerate logs and destroy replaced collider meshes.
        // Sphere must match new map placement and radius or the edit fails and rolls back.
        static void RefreshPiles(GameObject root) {
            if (PileRefusal(root) != null) return;
            foreach (var pile in root.GetComponentsInChildren<BulkScenery>(true)) {
                var now = PileAt(pile);
                if (laidOut.TryGetValue(pile, out var was) && SamePile(was, now)) continue;
                var token = pile.isActiveAndEnabled ? CullingAccess.BulkToken(pile) : null;
                // Disabled/unregistered piles lay out automatically when re-enabled.
                if (token == null || token.IsRemoved) { laidOut[pile] = now; continue; }
                pile.RequestUpdateCullingPosition();
                if (CullingAccess.BulkVisible(pile)) {
                    var replaced = ColliderMesh(pile);
                    pile.Rebuild();
                    if (replaced != null && replaced != ColliderMesh(pile)) UnityEngine.Object.Destroy(replaced);
                }
                var index = token.Index;
                var all = CullingAccess.Spheres(token.Manager);
                if (all == null || index < 0 || index >= all.Length) throw new InvalidOperationException("The culling sphere of the " + SceneObjectRules.BulkKind(pile.GetType().FullName) + " " + pile.name + " isn't registered.");
                var centre = Map(all[index].position, pile.transform);
                if (Distance(centre, now.Position) > SphereDistance || Math.Abs(all[index].radius - CullingAccess.BulkCullingRadius(pile)) > SameDistance)
                    throw new InvalidOperationException("The culling sphere of the " + SceneObjectRules.BulkKind(pile.GetType().FullName) + " " + pile.name + " didn't move with it to its new position.");
                laidOut[pile] = now;
            }
        }
        public bool Below(object target, object above) =>
            target is GameObject part && part != null && above is GameObject over && over != null && part != over && part.transform.IsChildOf(over.transform);
        public bool Alive(object handle) => handle is GameObject go && go != null;
        public object MarkerGroup(object target) {
            if (NativeSceneObjects.IsSeparatePart(target as GameObject)) return null;
            var group = NativeSceneObjects.TopObjectOf(target as GameObject);
            return group != null && PlacementRefusal(group) == null ? group : null;
        }
        public Placement MarkerParentPlacement(object target) => MapPlacement((MembershipObject(target) ?? throw new InvalidOperationException("The marker no longer exists")).transform.parent.gameObject);
        // Crossbucks move with their unprotected crossing object unless separated (PartHolds).
        public object FrameAbove(object handle) => NativeSceneObjects.IsSeparatePart(handle as GameObject) ? null : NativeSceneObjects.CrossingOfCrossbuck(handle as GameObject);
        public object ModObjectOf(object handle) => ModObjectAt(handle as GameObject);
        internal static GameObject ModObjectAt(GameObject go) {
            for (var t = go == null ? null : go.transform; t != null; t = t.parent) if (ModObjectWorld.IsModObject(t.gameObject)) return t.gameObject;
            return null;
        }
        public IReadOnlyList<object> Stays(object group) => Array.Empty<object>();
        public void SetPlacementKeeping(object group, Placement placement, IReadOnlyList<object> kept) {
            var root = Root(group);
            var standing = (kept ?? Array.Empty<object>()).OfType<GameObject>().Where(go => go != null).Select(go => (go.transform, go.transform.position, go.transform.rotation)).ToArray();
            SetPlacement(root, placement);
            foreach (var (transform, position, rotation) in standing) transform.SetPositionAndRotation(position, rotation);
            Physics.SyncTransforms();
        }
        public Placement PlacementOf(object handle) => MapPlacement(handle as GameObject ?? throw new InvalidOperationException("The object no longer exists"));
        internal static Placement MapPlacement(GameObject go) {
            var at = NativeInventory.MapPosition(go.transform); var turn = go.transform.rotation;
            return new Placement(new double[] { at.x, at.y, at.z }, new double[] { turn.x, turn.y, turn.z, turn.w });
        }
    }
    // Forwarding base delegating transform, culling, membership, and staying objects to GroupWorld.
    internal abstract class GroupWorldAdapter : IGroupWorld {
        protected readonly GroupWorld Groups;
        protected GroupWorldAdapter(GroupWorld groups) { Groups = groups ?? throw new ArgumentNullException(nameof(groups)); }
        protected abstract GameObject RequireGroup(object group);
        public IEnumerable<string> MapIds => Groups.MapIds;
        public virtual IReadOnlyList<object> Find(string scene, string path) => Array.Empty<object>();
        public virtual string Refusal(object group) => GroupWorld.MaskProblem(group as GameObject);
        public abstract GroupObservation Observe(object group);
        public abstract void SetActive(object group, bool active);
        public virtual void SetPlacement(object group, Placement placement) => Groups.SetPlacement(group, placement);
        public virtual IReadOnlyList<object> FindParts(string scene, string path) => Array.Empty<object>();
        public virtual string PartRefusal(object part) => Groups.PartRefusal(part);
        public virtual string ActivityRefusal(object part) => Groups.ActivityRefusal(part);
        public virtual string DisableRefusal(object target) => Groups.DisableRefusal(target);
        public virtual string FollowingRefusal(object target) => null;
        public virtual string PlacementRefusal(object target) => Groups.PlacementRefusal(target);
        public virtual PartObservation ObservePart(object part) => Groups.ObservePart(part);
        public virtual void SetPartActive(object part, bool active) => Groups.SetPartActive(part, active);
        public virtual void SetPartPlacement(object part, Placement placement) => Groups.SetPartPlacement(part, placement);
        public void RefreshCulling(object group, CullingPlan plan) => Groups.RefreshCulling(group, plan);
        public IReadOnlyList<IReadOnlyList<double>> Presence(object part, IReadOnlyList<object> without) => Groups.Presence(part, without);
        public IReadOnlyList<double> Anchor(object part) => Groups.Anchor(part);
        public bool Below(object part, object above) => Groups.Below(part, above);
        public bool Alive(object handle) => Groups.Alive(handle);
        public virtual object FrameAbove(object handle) => Groups.FrameAbove(handle);
        public virtual object ModObjectOf(object handle) => Groups.ModObjectOf(handle);
        public Placement PlacementOf(object handle) => Groups.PlacementOf(handle);
        public object PartGroup(object part) => Groups.PartGroup(part);
        public bool IsSeparatePart(object part) => Groups.IsSeparatePart(part);
        public bool? SeparateAt(object part, Placement inMap, Func<object, bool> held) => Groups.SeparateAt(part, inMap, held);
        public bool? PartMembership(object part) => Groups.PartMembership(part);
        public void SetPartMembership(object part, bool? separate) => Groups.SetPartMembership(part, separate);
        public IReadOnlyList<CrossbuckPadIdentity> CrossbucksAt(string scene, string path) => Array.Empty<CrossbuckPadIdentity>();
        public string GroupActivityRefusal(object group) => null;
        public object MarkerGroup(object target) => null;
        public Placement MarkerParentPlacement(object target) => null;
        public abstract IReadOnlyList<object> Stays(object group);
        public void SetPlacementKeeping(object group, Placement placement, IReadOnlyList<object> kept) =>
            Groups.SetPlacementKeeping(RequireGroup(group), placement, kept);
    }

    // Proxy receiving switch OnEnable/OnDisable writes for diverted game-switched objects.
    internal sealed class SwitchStandIn : MonoBehaviour {
        internal Action<bool> Changed;
        internal string Path;
        void OnEnable() { try { Changed?.Invoke(true); } catch (Exception e) { Failed(e); } }
        void OnDisable() { try { Changed?.Invoke(false); } catch (Exception e) { Failed(e); } }
        // Throttle repeated per-frame switch failure logs.
        static readonly LogOnce failures = new LogOnce();
        void Failed(Exception e) {
            var message = PatcherLog.Reason(e, useBaseException: true).TrimEnd('.');
            failures.Warning(Path + "|" + message, (Path ?? "A scene object") + " may not turn on or off when progression, a map feature or track construction switches it, because the patcher couldn't pass the change on: " + message + ". " + PatcherLog.ReportToAuthor);
        }
    }
}
