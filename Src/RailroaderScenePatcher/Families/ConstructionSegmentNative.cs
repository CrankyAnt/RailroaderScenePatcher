// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Game.Mow;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Reads and writes the construction segments of a construction controller,
    // and remembers the segments each controller had before the patcher first wrote them.
    internal static class ConstructionSegmentNative {
        const string RefreshFailed = "The construction controller couldn't update which parts appear for its construction segments: ";

        static readonly Dictionary<TrackConstructionScenery, string[]> native = new Dictionary<TrackConstructionScenery, string[]>();

        internal static Refusal RefusalDetail {
            get {
                if (SceneryAccess.HasConstructionWrite) return null;
                return new Refusal(RefusalCode.Members, "The patcher can't set construction segments in this game build.");
            }
        }

        // Throws when this game build can't write construction segments.
        internal static void RequireWritable() {
            var refusal = RefusalDetail;
            if (refusal != null) throw new InvalidOperationException(refusal.Detail);
        }

        internal static TrackConstructionScenery On(GameObject go) => go == null ? null : go.GetComponent<TrackConstructionScenery>();

        internal static string[] Segments(Component c) {
            if (c == null) return null;
            var controller = c as TrackConstructionScenery;
            return controller?.segmentIds ?? throw new InvalidOperationException("The construction segment IDs are unavailable.");
        }

        internal static string[] NativeOf(TrackConstructionScenery c) {
            if (c == null) return null;
            foreach (var gone in native.Keys.Where(k => k == null).ToList()) native.Remove(gone);
            if (!native.TryGetValue(c, out var found)) {
                found = (Segments(c) ?? Array.Empty<string>()).ToArray();
                native[c] = found;
            }
            return found;
        }

        internal static int Matches(string id) {
            var shared = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable.");
            return shared.GetSegment(id) != null ? 1 : 0;
        }

        internal static void Write(TrackConstructionScenery c, IReadOnlyList<string> values) {
            RequireWritable();
            if (c == null) throw new InvalidOperationException("The construction controller no longer exists.");
            // Remember the native segments before the first write replaces them.
            NativeOf(c);
            c.segmentIds = values.ToArray();
            var refresh = c.isActiveAndEnabled && values.All(id => Matches(id) == 1);
            try {
                SceneryAccess.ResetAndRefreshConstruction(c, refresh);
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true);
                throw new InvalidOperationException($"{RefreshFailed}{reason}", e);
            }
        }
    }
}
