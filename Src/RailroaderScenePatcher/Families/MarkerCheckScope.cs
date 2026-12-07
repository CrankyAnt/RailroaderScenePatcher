// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // The marker check that runs while Unity enables a marker. Unity can invoke Awake and OnEnable
    // before scene.isLoaded becomes true, so a marker in a valid scene counts as visible during the check.
    internal static class MarkerCheckScope {
        static GameObject enablingTarget;
        static int checkCount;

        internal static bool Active => enablingTarget != null;
        internal static GameObject Target => enablingTarget;

        // Changes with every check, so a cache read during one check is not reused in the next.
        internal static int CheckNumber => checkCount;

        internal static T During<T>(GameObject target, Func<T> action) {
            var previous = enablingTarget;
            enablingTarget = target;
            checkCount++;
            try {
                return action();
            } finally {
                enablingTarget = previous;
            }
        }

        internal static bool Visible(GameObject target) {
            if (SceneHierarchy.Loaded(target)) return true;
            return enablingTarget != null && target != null && target.scene.IsValid();
        }

        internal static string Readiness(GameObject target) {
            if (enablingTarget == null || target == null) return null;
            if (GroundMaskWorld.Holds(target)) return "The marker's ground masks must be handled when the world loads.";
            var relative = target.GetComponent<TrackRelativePosition>();
            if (relative == null || !TrackMarkerAccess.FollowsTrackGroup(relative)) return null;
            if (TrackMarkerAccess.RelativeMarker(relative) != null) return null;
            return "The marker isn't ready to follow its track group's activity.";
        }
    }
}
