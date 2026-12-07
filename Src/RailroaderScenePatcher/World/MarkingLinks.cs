// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // Reads, for a part and each object above it, whether it is switched on and whether a culler switched it off.
    internal static class MarkingLinks {
        // Asked once per object and frame, because parts of one object share most of their chain.
        static readonly Dictionary<GameObject, bool> offThroughCuller = new Dictionary<GameObject, bool>();
        static int readFrame = -1;

        internal static List<MarkingLink> AncestorChain(Transform part) {
            var chain = new List<MarkingLink>();
            for (var t = part; t != null; t = t.parent) {
                chain.Add(Link(t.gameObject));
            }
            return chain;
        }

        static MarkingLink Link(GameObject go) {
            if (go.activeSelf) return new MarkingLink(true, false);
            if (readFrame != Time.frameCount) {
                offThroughCuller.Clear();
                readFrame = Time.frameCount;
            }
            if (!offThroughCuller.TryGetValue(go, out var off)) {
                off = WorldActivity.OffThroughCuller(go);
                offThroughCuller[go] = off;
            }
            return new MarkingLink(false, off);
        }
    }
}
