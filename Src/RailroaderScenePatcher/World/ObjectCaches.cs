// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // The rules every per-object cache of the overlay shares.
    internal static class ObjectCaches {
        // The frame at which an object's cached reading is read again. Each object gets its own beat within 600 to 855
        // frames, so the readings never fall due in the same frame.
        internal static int RefreshFrame(GameObject go) => Time.frameCount + 600 + (go.GetInstanceID() & 255);

        internal static void PruneDestroyed<TKey, TValue>(Dictionary<TKey, TValue> map) where TKey : Object {
            foreach (var gone in map.Keys.Where(key => key == null).ToArray()) {
                map.Remove(gone);
            }
        }
    }
}
