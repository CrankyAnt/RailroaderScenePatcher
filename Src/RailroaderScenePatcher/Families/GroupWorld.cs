// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Game.Mow;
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
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // The scene object groups of the loaded world as the core group edits see them: finding, refusing, observing,
    // switching, placing and culling groups and their parts, and changing which parts are separate.
    internal sealed class GroupWorld : IGroupWorld, IConstructionSegmentWorld, IDisposable {
        readonly TrackPlacedObjects trackPlaced;
        readonly WorldActivity.Lease activity;
        readonly GroupSuppression suppression = new GroupSuppression();
        // The parts whose membership this world changed.
        readonly HashSet<GameObject> membershipEdits = new HashSet<GameObject>();
        // The groups disabled as a whole, without separate parts to keep.
        readonly HashSet<GameObject> fullDisables = new HashSet<GameObject>();
        // Set once the world returned its state, so late calls don't take culling again.
        bool disposed;

        internal GroupWorld(TrackPlacedObjects trackPlaced = null) {
            this.trackPlaced = trackPlaced;
            CullingAccess.RequireGroupCullers();
            if (!SceneCoordinates.Available) throw new InvalidOperationException("Floating origin unavailable");
            activity = WorldActivity.Take();
        }

        public void Dispose() {
            if (disposed) return;
            disposed = true;
            suppression.RestoreAll();
            foreach (var part in membershipEdits) GroupMembership.Record(part, null);
            membershipEdits.Clear();
            fullDisables.Clear();
            WorldActivity.Release(activity);
        }

        public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();

        public IReadOnlyList<object> Find(string scene, string path) =>
            SceneHierarchy
                .LoadedAt(scene, path)
                .Where(g => SceneHierarchy.Loaded(g) && SceneVerdicts.ResolvesGroup(g))
                .Cast<object>()
                .ToArray();

        // SimpleCuller-only children and top objects resolve, so they fail with the part refusal.
        public IReadOnlyList<object> FindParts(string scene, string path) =>
            SceneHierarchy
                .LoadedAt(scene, path)
                .Where(g => SceneHierarchy.Loaded(g) && SceneVerdicts.ResolvesPart(g))
                .Cast<object>()
                .ToArray();

        public IReadOnlyList<CrossbuckPadIdentity> CrossbucksAt(string scene, string path) =>
            SceneVerdicts
                .Crossbucks(scene, path)
                .Select(pair => new CrossbuckPadIdentity(pair.Key, pair.Value, PadMarkerIds((GameObject)pair.Key)))
                .ToArray();

        static string[] PadMarkerIds(GameObject crossbuck) {
            var parent = crossbuck.transform.parent;
            return parent == null ? Array.Empty<string>() : CrossingObjectWorld.CurrentPadMarkerIds(parent.gameObject);
        }

        public string Refusal(object group) => GroupRefusals.ForGroup(group as GameObject)?.Detail;

        public string PartRefusal(object part) => GroupRefusals.ForPart(part as GameObject)?.Detail;

        public string ActivityRefusal(object part) => GroupRefusals.ForActivity(part as GameObject)?.Detail;

        public string GroupActivityRefusal(object group) => GroupRefusals.ForMarkerActivity(group as GameObject)?.Detail;

        public string DisableRefusal(object target) => GroupRefusals.DisablingDetail(target as GameObject);

        public string PlacementRefusal(object target) => GroupRefusals.PlacementDetail(target as GameObject);

        // No group or part refuses a following placement: no real risk depends on its category or kind.
        public string FollowingRefusal(object target) => null;

        // Construction segments apply only to rail bridge top objects that carry a TrackConstructionScenery.
        static TrackConstructionScenery OwnController(object group) =>
            group is GameObject root && GameSwitches.RailBridgeRoot(root) ? ConstructionSegmentNative.On(root) : null;

        public IReadOnlyList<string> ConstructionSegments(object group) => ConstructionSegmentNative.Segments(OwnController(group));

        public IReadOnlyList<string> NativeConstructionSegments(object group) => ConstructionSegmentNative.NativeOf(OwnController(group));

        public int SegmentMatches(string id) => ConstructionSegmentNative.Matches(id);

        public void SetConstructionSegments(object group, IReadOnlyList<string> ids) =>
            ConstructionSegmentNative.Write(OwnController(group), ids);

        public object PartGroup(object part) => GroupMembership.RootOf(MembershipObject(part));

        public bool IsSeparatePart(object part) => GroupMembership.IsSeparate(MembershipObject(part));

        public bool? PartMembership(object part) => GroupMembership.Recorded(MembershipObject(part));

        // Whether the part would stand apart from its group at the map placement: true when a member that moves with
        // the group would leave the group's range; null when the part has no group or the placement is invalid.
        public bool? SeparateAt(object part, Placement inMap, Func<object, bool> held) {
            var go = MembershipObject(part);
            var root = GroupMembership.RootOf(go);
            if (root == null || !ValidPosition(inMap)) return null;
            bool Strays(GameObject other) {
                if (other == null || other == go) return false;
                if (GroupMembership.IsSeparate(other) || trackPlaced?.Contains(other) == true) return false;
                if (other.transform.IsChildOf(go.transform) && held?.Invoke(other) != true) return false;
                var position = SceneHierarchy.Coordinates(NativeInventory.MapPosition(other.transform));
                return !GroupRange.WithinGroupRange(inMap.Position, position);
            }
            return GroupMembership.RangeParts(root).Any(Strays);
        }

        static bool ValidPosition(Placement placement) {
            var position = placement?.Position;
            if (position == null || position.Length != 3) return false;
            return !position.Any(value => Double.IsNaN(value) || Double.IsInfinity(value));
        }

        public void SetPartMembership(object part, bool? separate) {
            var go = MembershipObject(part);
            if (go == null || GroupMembership.Recorded(go) == separate) return;
            var root = GroupMembership.RootOf(go);
            if (separate.HasValue && root == null) throw new InvalidOperationException("This object doesn't belong to a group");
            var wasSeparate = GroupMembership.IsSeparate(go);
            GroupMembership.Record(go, separate);
            membershipEdits.RemoveWhere(member => member == null);
            if (separate.HasValue) membershipEdits.Add(go);
            else membershipEdits.Remove(go);
            if (root == null || wasSeparate == GroupMembership.IsSeparate(go)) return;
            if (fullDisables.Contains(root) || suppression.Holds(root)) SyncDisabledGroup(root);
        }

        public GroupObservation Observe(object target) => Observe(target, null, null);

        // listingRoot overrides the object whose cullers list the parts; moves names runtime-animated transforms.
        internal GroupObservation Observe(object target, GameObject listingRoot, Func<Transform, bool> moves) =>
            GroupObserver.Observe(Root(target), listingRoot, moves);

        public PartObservation ObservePart(object target) {
            var part = PartObject(target);
            var root = SceneVerdicts.TopObjectOf(part) ?? throw new InvalidOperationException("This part's group is no longer listed");
            var group = Observe(root);
            var placement = MapPlacement(part.transform);
            // Parts that aren't pinned stay relative to their immediate parent.
            var parent = part.transform.parent;
            var parentPlacement = parent == null ? null : MapPlacement(parent);
            var state = new ObjectState(placement, WorldActivity.Enabled(part));
            var parentObject = parent == null ? null : parent.gameObject;
            return new PartObservation(state, root, group, parentObject, parentPlacement, GroupMembership.IsSeparate(part));
        }

        // The presence corners of the part; objects at or below an object in without don't count.
        public IReadOnlyList<IReadOnlyList<double>> Presence(object target, IReadOnlyList<object> without) =>
            ObjectPresence.Corners(PartObject(target).transform, without);

        public IReadOnlyList<double> Anchor(object target) => ObjectPresence.Anchor(PartObject(target).transform);

        public void SetActive(object target, bool active) {
            var root = Root(target);
            if (!active) {
                SyncDisabledGroup(root);
                return;
            }
            if (suppression.Holds(root)) {
                suppression.Restore(root);
                return;
            }
            Switch(root, true);
            fullDisables.Remove(root);
        }

        public void SetPartActive(object target, bool active) => Switch(PartObject(target), active);

        // While separate parts need the top object's hierarchy, the top object stays under game rules and only its
        // members are suppressed; the disable carries over between the two ways.
        void SyncDisabledGroup(GameObject root) {
            var selective = root
                .GetComponentsInChildren<Transform>(true)
                .Any(part => part != root.transform && GroupMembership.IsSeparate(part.gameObject));
            if (selective) {
                suppression.Suppress(root);
                if (!fullDisables.Contains(root)) return;
                Switch(root, true);
                fullDisables.Remove(root);
                return;
            }
            fullDisables.Add(root);
            Switch(root, false);
            suppression.Restore(root);
        }

        // The SimpleCuller's CullingGroup is disabled while the object is off, so it stops firing visibility events.
        void Switch(GameObject go, bool active) {
            var group = GroupCullers.SimpleGroup(go);
            // A diverted game switch holds the disable against the switch, and Enable gives the switch's choice back.
            // Own-culled objects keep the desired activity and follow their spheres.
            var held = !disposed && (activity.Switches.Set(go, active) || activity.Culling.SetDesired(go, active));
            if (group != null) group.enabled = active;
            // Enabling respects CullingGroup visibility, so far objects stay hidden until the camera comes near.
            if (!held) go.SetActive(active && (group == null || group.IsVisible(0)));
            Physics.SyncTransforms();
        }

        // Members below a separate part keep their world pose; parts below a moved member under a separate part follow
        // the group again.
        public void SetPlacement(object target, Placement placement) {
            var root = Root(target).transform;
            var boundaries = root
                .GetComponentsInChildren<Transform>(true)
                .Where(part => part != root && IsBoundary(root, part))
                .Select(part => new Boundary(part, GroupMembership.SeparateFrom(root, part)))
                .ToArray();
            Place(root.gameObject, placement);
            // The world poses after the move are read before any boundary is put back, since that moves its children.
            var after = boundaries
                .Select(boundary => (boundary.Part.position, boundary.Part.rotation))
                .ToArray();
            for (var i = 0; i < boundaries.Length; i++) {
                var boundary = boundaries[i];
                if (boundary.Separate) boundary.Part.SetPositionAndRotation(boundary.Position, boundary.Rotation);
                else boundary.Part.SetPositionAndRotation(after[i].position, after[i].rotation);
            }
            if (boundaries.Length != 0) Physics.SyncTransforms();
        }

        static bool IsBoundary(Transform root, Transform part) =>
            GroupMembership.SeparateFrom(root, part) != GroupMembership.SeparateFrom(root, part.parent);

        // A part whose separateness differs from its parent's, with its world pose before the move.
        readonly struct Boundary {
            internal Boundary(Transform part, bool separate) {
                Part = part;
                Separate = separate;
                Position = part.position;
                Rotation = part.rotation;
            }

            internal Transform Part { get; }
            internal bool Separate { get; }
            internal Vector3 Position { get; }
            internal Quaternion Rotation { get; }
        }

        public void SetPartPlacement(object target, Placement placement) => Place(PartObject(target), placement);

        // Physics syncs at once, so moved static colliders match queries and checks.
        static void Place(GameObject go, Placement placement) {
            SceneHierarchy.WritePlacement(go.transform, placement.Position, placement.Rotation, floatingOriginOnly: false);
            Physics.SyncTransforms();
        }

        public void SetPlacementKeeping(object group, Placement placement, IReadOnlyList<object> kept) {
            var root = Root(group);
            var standing = (kept ?? Array.Empty<object>())
                .OfType<GameObject>()
                .Where(go => go != null)
                .Select(go => (go.transform, go.transform.position, go.transform.rotation))
                .ToArray();
            SetPlacement(root, placement);
            foreach (var (transform, position, rotation) in standing) transform.SetPositionAndRotation(position, rotation);
            Physics.SyncTransforms();
        }

        public void RefreshCulling(object target, CullingPlan plan) {
            // A disposed world already gave own culling back to the game, so late refreshes do nothing.
            if (disposed) return;
            var root = Root(target);
            // Inactive cullers hold no sphere and register at their current placement when they are enabled.
            foreach (var culler in root.GetComponentsInChildren<RendererCuller>(true)) {
                if (culler.isActiveAndEnabled) CullingAccess.RefreshRenderer(culler);
            }
            foreach (var culler in root.GetComponentsInChildren<GameObjectCuller>(true)) {
                if (culler.isActiveAndEnabled) CullingAccess.RefreshSwitcher(culler);
            }
            // A culled SimpleCuller doesn't run Update, so it is told directly.
            foreach (var culler in root.GetComponentsInChildren<SimpleCuller>(true)) {
                if (CullingAccess.Spheres(culler) != null) CullingAccess.NotifyTransformChanged(culler);
            }
            GroupPiles.Refresh(root);
            // Moved parts outside their original spheres get own spheres.
            activity.Culling.Apply(root, plan);
            // Switch-controlled objects that enter or leave own culling are settled.
            activity.Switches.Settle(GameSwitches.Nodes(root));
            Physics.SyncTransforms();
        }

        public bool Below(object target, object above) {
            if (!(target is GameObject part) || part == null) return false;
            if (!(above is GameObject over) || over == null) return false;
            return part != over && part.transform.IsChildOf(over.transform);
        }

        public bool Alive(object handle) => handle is GameObject go && go != null;

        public object MarkerGroup(object target) {
            if (GroupMembership.IsSeparate(target as GameObject)) return null;
            var group = SceneVerdicts.TopObjectOf(target as GameObject);
            return group != null && PlacementRefusal(group) == null ? group : null;
        }

        public Placement MarkerParentPlacement(object target) {
            var marker = MembershipObject(target) ?? throw new InvalidOperationException("The marker no longer exists");
            var parent = marker.transform.parent;
            return parent == null ? null : MapPlacement(parent);
        }

        // Crossbucks move with their unprotected crossing object unless they are separate parts.
        public object FrameAbove(object handle) {
            var go = handle as GameObject;
            return GroupMembership.IsSeparate(go) ? null : NativeSceneObjects.CrossingOfCrossbuck(go);
        }

        public object ModObjectOf(object handle) {
            var go = handle as GameObject;
            for (var t = go == null ? null : go.transform; t != null; t = t.parent) {
                if (ModObjectWorld.IsModObject(t.gameObject)) return t.gameObject;
            }
            return null;
        }

        public IReadOnlyList<object> Stays(object group) => Array.Empty<object>();

        public Placement PlacementOf(object handle) {
            var go = handle as GameObject ?? throw new InvalidOperationException("The object no longer exists");
            return MapPlacement(go.transform);
        }

        internal static Placement MapPlacement(Transform t) {
            var position = SceneHierarchy.Coordinates(NativeInventory.MapPosition(t));
            return new Placement(position, SceneHierarchy.Coordinates(t.rotation));
        }

        static GameObject Root(object group) => group as GameObject ?? throw new InvalidOperationException("The group no longer exists");

        static GameObject PartObject(object part) => part as GameObject ?? throw new InvalidOperationException("The part no longer exists");

        static GameObject MembershipObject(object part) =>
            part is Component component && component != null ? component.gameObject : part as GameObject;
    }
}
