// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using RailroaderScenePatcher.Core;
using Track;

namespace RailroaderScenePatcher {
    // JIT-isolated access to Track.Graph._segmentsLookup via Krafs.Publicizer (ADR 0004).
    // Incompatible game builds fail the startup field check before ReadSegmentsLookup is ever JIT-compiled.
    internal static class TrackGraphAccess {
        static readonly bool hasSegmentsLookup = CheckSegmentsLookup();
        static bool loggedSuccess;

        static bool CheckSegmentsLookup() {
            var field = typeof(Graph).GetField("_segmentsLookup", BindingFlags.Instance | BindingFlags.NonPublic);
            return field != null && typeof(IDictionary).IsAssignableFrom(field.FieldType);
        }

        internal static bool Available => hasSegmentsLookup;

        internal static IDictionary SegmentsLookup() => SegmentsLookup(Graph.Shared);

        internal static IDictionary SegmentsLookup(Graph graph) {
            if (graph == null) return null;
            if (!hasSegmentsLookup) throw new MissingFieldException(typeof(Graph).FullName, "_segmentsLookup");
            var lookup = ReadSegmentsLookup(graph);
            if (lookup != null && !loggedSuccess) {
                loggedSuccess = true;
                PatcherLog.Debug("TrackGraphAccess verified publicized Track.Graph._segmentsLookup (" + lookup.Count + " segments).");
            }
            return lookup;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static IDictionary ReadSegmentsLookup(Graph graph) => graph._segmentsLookup;
    }
}
