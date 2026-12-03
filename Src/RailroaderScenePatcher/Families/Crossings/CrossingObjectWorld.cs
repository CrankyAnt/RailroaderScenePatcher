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
    internal sealed class CrossingObjectGroupWorld : GroupWorldAdapter {
        internal CrossingObjectGroupWorld(GroupWorld groups) : base(groups) { }
        protected override GameObject RequireGroup(object group) => group as GameObject ?? throw new InvalidOperationException("The crossing object no longer exists");
        public override GroupObservation Observe(object group) { var root = RequireGroup(group); return Groups.Observe(root, root, null); }
        public override void SetActive(object group, bool active) => throw new InvalidOperationException(CrossingObjectScene.NoActivity);
        public override IReadOnlyList<object> Stays(object group) => GroupPlacement.StayingTrackObjects(RequireGroup(group), includeSpans: false);
        public override string FollowingRefusal(object target) => CrossingObjectScene.NoFollowing;
    }
}
