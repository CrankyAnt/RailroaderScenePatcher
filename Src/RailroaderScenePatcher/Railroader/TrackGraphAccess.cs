// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using RailroaderScenePatcher.Core;
using Track;

namespace RailroaderScenePatcher {
    // JIT-isolated access to non-public Track.Graph internals via Krafs.Publicizer (ADR 0004).
    // Incompatible game builds fail startup field checks before publicized methods are JIT-compiled.
    internal static class TrackGraphAccess {
        const BindingFlags Flags = HarmonyHost.AllFlags;

        static readonly bool hasSegmentsLookup = CheckSegmentsLookup();
        static readonly bool hasNamedLocations = CheckNamedLocations();
        static readonly FieldInfo groupEnabledEventField = CheckGroupEnabledEvent();
        static bool loggedSuccess;

        static bool CheckSegmentsLookup() {
            var field = typeof(Graph).GetField("_segmentsLookup", BindingFlags.Instance | BindingFlags.NonPublic);
            return field != null && typeof(IDictionary).IsAssignableFrom(field.FieldType);
        }

        static bool CheckNamedLocations() {
            var field = typeof(Graph).GetField("_namedLocationsBySegmentId", Flags);
            return field != null && typeof(IDictionary).IsAssignableFrom(field.FieldType);
        }

        static FieldInfo CheckGroupEnabledEvent() {
            var field = typeof(Graph).GetField("GroupEnabledDidChange", Flags);
            return field != null && typeof(Delegate).IsAssignableFrom(field.FieldType) ? field : null;
        }

        internal static bool Available => hasSegmentsLookup;

        internal static void RequireTrackMarkerMembers() {
            if (!hasNamedLocations) throw new MissingFieldException(typeof(Graph).FullName, "_namedLocationsBySegmentId");
            if (groupEnabledEventField == null) throw new MissingFieldException(typeof(Graph).FullName, "GroupEnabledDidChange");
        }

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

        internal static Dictionary<string, Dictionary<string, Graph.NamedLocation>> NamedLocationsBySegmentId(Graph graph) {
            if (graph == null) throw new InvalidOperationException("The track graph is unavailable");
            if (!hasNamedLocations) throw new MissingFieldException(typeof(Graph).FullName, "_namedLocationsBySegmentId");
            return ReadNamedLocations(graph);
        }

        internal static Delegate GroupEnabledHandlers(Graph graph) {
            if (graph == null) throw new InvalidOperationException("The track graph is unavailable");
            if (groupEnabledEventField == null) throw new MissingFieldException(typeof(Graph).FullName, "GroupEnabledDidChange");
            return groupEnabledEventField.GetValue(graph) as Delegate;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static IDictionary ReadSegmentsLookup(Graph graph) => graph._segmentsLookup;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Dictionary<string, Dictionary<string, Graph.NamedLocation>> ReadNamedLocations(Graph graph) => graph._namedLocationsBySegmentId;
    }
}
