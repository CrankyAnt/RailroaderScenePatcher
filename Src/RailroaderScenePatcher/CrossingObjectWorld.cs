// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher {
    // The crossing objects of the loaded scene (ICrossingObjectWorld): the object that holds the crossbucks and
    // crossing pads of a crossing without a crossing controller, such as Crossing Unprotected (1) at Alarka Jct. The
    // game gives it no component of its own, so it is known by what stands directly in it: a crossing pad. A mod
    // object this patcher built from one is a crossing object too.
    internal sealed class CrossingObjectWorld : ICrossingObjectWorld {
        public IEnumerable<string> MapIds => ModScenePatchFiles.MapIds();
        internal static IEnumerable<TrackMarker> PadMarkers(GameObject crossing) {
            for (var i = 0; i < crossing.transform.childCount; i++) {
                var child = crossing.transform.GetChild(i).gameObject;
                var held = child.GetComponent<TrackMarker>();
                if (held != null && child.GetComponent<TrackCurveMeshBuilder>() != null) yield return held;
            }
        }
        public IReadOnlyList<object> Find(string scene, string path) => SceneHierarchy.LoadedAt(scene, path).Where(NativeSceneObjects.IsCrossingObject).Cast<object>().ToArray();
        // Whether other crossing objects stand at the object's path, as the three below Old River Rd do.
        internal static bool SharesPath(GameObject go) => SceneHierarchy.LoadedAt(go.scene.name, SceneHierarchy.PathOf(go.transform)).Count(NativeSceneObjects.IsCrossingObject) > 1;
        internal static string OriginalMarkerId(Component marker) {
            var key = TargetKeyCache.Of(marker);
            return key == null ? (marker as TrackMarker)?.id : key.MarkerId;
        }
        // The original marker ID of the crossing object's first pad names it where crossings share a path.
        internal static string PadMarkerId(GameObject go) => PadMarkers(go).Select(OriginalMarkerId).FirstOrDefault(id => !String.IsNullOrEmpty(id));
        internal static string[] CurrentPadMarkerIds(GameObject go) =>
            PadMarkers(go).Select(m => m.id).Where(id => !String.IsNullOrEmpty(id)).ToArray();
        internal static bool HasSeveralPads(GameObject go) => PadMarkers(go).Skip(1).Any();
        public IReadOnlyList<string> PadMarkerIds(object crossing) =>
            crossing is GameObject go && go != null ? PadMarkers(go).Select(OriginalMarkerId).Where(id => !String.IsNullOrEmpty(id)).ToArray() : new string[0];
        public double[] Position(object crossing) {
            var go = (GameObject)crossing;
            var at = NativeInventory.MapPosition(go.transform.position, NativeInventory.MovesWithOrigin(go.transform));
            return new double[] { at.x, at.y, at.z };
        }
        public double[] Rotation(object crossing) { var r = ((GameObject)crossing).transform.rotation; return new double[] { r.x, r.y, r.z, r.w }; }
        public bool Active(object crossing) => ((GameObject)crossing).activeSelf;
    }

    // The crossing object as the root of the whole move of its crossing without signals (WholeMove), in the group world:
    // everything below it moves with its transform, its crossbucks with their parts included, and each track marker
    // below it, a crossing pad, is put back where it stood (Stays). A crossing pad is generated along its marker's track
    // location, so it does not follow a move. A crossbuck with its own placement takes its place in the moved crossing
    // object through the own placements the groups share (PartHolds).
    internal sealed class CrossingObjectGroupWorld : IGroupWorld {
        readonly GroupWorld groups;
        internal CrossingObjectGroupWorld(GroupWorld groups) { this.groups = groups ?? throw new ArgumentNullException(nameof(groups)); }
        static GameObject Crossing(object group) => group as GameObject ?? throw new InvalidOperationException("The crossing object no longer exists");
        public IEnumerable<string> MapIds => groups.MapIds;
        // The crossing capability resolves the crossing object and moves it through this world.
        public IReadOnlyList<object> Find(string scene, string path) => Array.Empty<object>();
        // Why the crossing cannot move now, or null: a ground mask below the crossing object that cannot be read and rebuilt.
        public string Refusal(object group) => GroupWorld.MaskProblem(group as GameObject);
        public GroupObservation Observe(object group) { var root = Crossing(group); return groups.Observe(root, root, null); }
        public void SetActive(object group, bool active) => throw new InvalidOperationException(CrossingObjectScene.NoActivity);
        // The crossing object, or a crossbuck that a held own placement puts back in it (PartHolds.Reassert).
        public void SetPlacement(object group, Placement placement) => groups.SetPlacement(group, placement);
        public IReadOnlyList<object> Stays(object group) {
            var root = Crossing(group);
            return GroupPlacement.StayingTrackObjects(root, includeSpans: false);
        }
        // Each kept object keeps the scene position and rotation it has, read before the root moves and written back after.
        public void SetPlacementKeeping(object group, Placement placement, IReadOnlyList<object> kept) {
            var root = Crossing(group);
            var standing = (kept ?? Array.Empty<object>()).OfType<GameObject>().Where(go => go != null).Select(go => (go.transform, go.transform.position, go.transform.rotation)).ToArray();
            groups.SetPlacement(root, placement);
            foreach (var (transform, position, rotation) in standing) transform.SetPositionAndRotation(position, rotation);
            Physics.SyncTransforms();
        }
        public IReadOnlyList<object> FindParts(string scene, string path) => Array.Empty<object>();
        public string PartRefusal(object part) => groups.PartRefusal(part);
        public string ActivityRefusal(object part) => groups.ActivityRefusal(part);
        public string DisableRefusal(object target) => groups.DisableRefusal(target);
        public string FollowingRefusal(object target) => CrossingObjectScene.NoFollowing;
        public string PlacementRefusal(object target) => groups.PlacementRefusal(target);
        public PartObservation ObservePart(object part) => groups.ObservePart(part);
        public void SetPartActive(object part, bool active) => groups.SetPartActive(part, active);
        public void SetPartPlacement(object part, Placement placement) => groups.SetPartPlacement(part, placement);
        public void RefreshCulling(object group, CullingPlan plan) => groups.RefreshCulling(group, plan);
        public IReadOnlyList<IReadOnlyList<double>> Presence(object part, IReadOnlyList<object> without) => groups.Presence(part, without);
        public IReadOnlyList<double> Anchor(object part) => groups.Anchor(part);
        public bool Below(object part, object above) => groups.Below(part, above);
        public bool Alive(object handle) => groups.Alive(handle);
        public object FrameAbove(object handle) => groups.FrameAbove(handle);
        public object ModObjectOf(object handle) => groups.ModObjectOf(handle);
        public object PartGroup(object part) => groups.PartGroup(part);
        public bool IsSeparatePart(object part) => groups.IsSeparatePart(part);
        public bool? SeparateAt(object part, Placement inMap, Func<object, bool> held) => groups.SeparateAt(part, inMap, held);
        public bool? PartMembership(object part) => groups.PartMembership(part);
        public void SetPartMembership(object part, bool? separate) => groups.SetPartMembership(part, separate);
        public IReadOnlyList<CrossbuckPadIdentity> CrossbucksAt(string scene, string path) => Array.Empty<CrossbuckPadIdentity>();
        public string GroupActivityRefusal(object group) => null;
        public object MarkerGroup(object target) => null;
        public Placement MarkerParentPlacement(object target) => null;
        public Placement PlacementOf(object handle) => groups.PlacementOf(handle);
    }
}
