// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Runtime.CompilerServices;
using RailroaderScenePatcher.Railroader;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Keeps a marker that follows its track group switched off while the patcher holds it disabled,
    // by replacing the callback the group uses to switch the object on and off.
    internal sealed class MarkerGroupHolds {
        readonly ConditionalWeakTable<TrackRelativePosition, Action<bool>> callbacks =
            new ConditionalWeakTable<TrackRelativePosition, Action<bool>>();

        internal static bool IsHold(Action<bool> callback) => callback != null && callback.Target is HoldTarget;

        internal void Hold(TrackRelativePosition relative, GameObject target) {
            if (!callbacks.TryGetValue(relative, out var callback)) {
                callback = new HoldTarget(target).Keep;
                callbacks.Add(relative, callback);
            }
            TrackMarkerAccess.SetTargetActiveCallback(relative, callback);
        }

        internal void Release(TrackRelativePosition relative) {
            TrackMarkerAccess.SetTargetActiveCallback(relative, null);
            callbacks.Remove(relative);
        }

        sealed class HoldTarget {
            readonly GameObject target;

            internal HoldTarget(GameObject target) {
                this.target = target;
            }

            // Ignores what the group requests and keeps the object switched off.
            internal void Keep(bool requested) {
                if (target != null && target.activeSelf) target.SetActive(false);
            }
        }
    }
}
