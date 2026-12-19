// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using RailroaderScenePatcher.Core.Runtime;
using Track;

namespace RailroaderScenePatcher.Railroader;

internal static class TrackGraphAccess
{
    static readonly bool hasSegmentsLookup = MemberCheck.Field<Graph>("_segmentsLookup", typeof(IDictionary));
    static readonly bool hasNamedLocations = MemberCheck.Field<Graph>(
        "_namedLocationsBySegmentId",
        typeof(IDictionary)
    );
    static readonly FieldInfo? groupEnabledEventField = MemberCheck.EventField<Graph>("GroupEnabledDidChange");
    static bool loggedSuccess;

    internal static void RequireTrackMarkerMembers()
    {
        MemberCheck.Require(hasNamedLocations, typeof(Graph), "_namedLocationsBySegmentId");
        MemberCheck.Require(groupEnabledEventField != null, typeof(Graph), "GroupEnabledDidChange");
    }

    internal static IDictionary? SegmentsLookup()
    {
        var graph = Graph.Shared;
        if (graph == null)
            return null;
        MemberCheck.Require(hasSegmentsLookup, typeof(Graph), "_segmentsLookup");
        var lookup = ReadSegmentsLookup(graph);
        if (lookup != null && !loggedSuccess)
        {
            loggedSuccess = true;
            PatcherLog.Debug(
                "TrackGraphAccess verified publicized Track.Graph._segmentsLookup (" + lookup.Count + " segments)."
            );
        }
        return lookup;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Dictionary<string, TrackSegment>? ReadSegmentsLookup(Graph graph) => graph._segmentsLookup;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static Dictionary<string, Dictionary<string, Graph.NamedLocation>> NamedLocationsBySegmentId(
        Graph? graph
    ) => (graph ?? throw new InvalidOperationException("The track graph is unavailable"))._namedLocationsBySegmentId;

    internal static void RemoveAllNamedLocationsForId(Graph graph, string id) => graph.RemoveNamedLocation(id);

    internal static void RemoveOwnNamedLocation(Graph graph, TrackMarker marker)
    {
        var id = marker.id;
        foreach (var bucket in NamedLocationsBySegmentId(graph))
        {
            var entries = bucket.Value;
            if (entries.TryGetValue(id, out var named) && ReferenceEquals(named.ObjectValue, marker))
                entries.Remove(id);
        }
    }

    internal static Delegate? GroupEnabledHandlers(Graph? graph)
    {
        if (graph == null)
            throw new InvalidOperationException("The track graph is unavailable");
        var field = groupEnabledEventField
            ?? throw new MissingMemberException(typeof(Graph).FullName, "GroupEnabledDidChange");
        return field.GetValue(graph) as Delegate;
    }
}
