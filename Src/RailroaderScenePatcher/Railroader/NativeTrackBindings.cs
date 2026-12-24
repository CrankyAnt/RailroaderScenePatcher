// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal sealed class NativeTrackBindings : ITrackBindingScene
{
    public bool GraphAvailable => Graph.Shared != null;

    public IReadOnlyList<double> SegmentLengths(string segment)
    {
        var graph = Graph.Shared;
        var found = graph == null ? null : graph.GetSegment(segment);
        return found == null ? Array.Empty<double>() : new double[] { found.GetLength() };
    }

    public BindingProposal Propose(double[] mapPosition)
    {
        var graph = Graph.Shared ?? throw new InvalidOperationException("The track graph is unavailable");
        var point = new Vector3((float)mapPosition[0], (float)mapPosition[1], (float)mapPosition[2]);
        return BindingProposal.Find(Projections(graph, point));
    }

    static IEnumerable<(TrackLocation Location, double Offset)> Projections(Graph graph, Vector3 point)
    {
        foreach (var segment in graph.EnabledSegments)
        {
            if (!graph.TryGetLocationFromPoint(segment, point, BindingProposal.LookupRadius, out var location))
                continue;
            var offset = Vector3.Distance(graph.GetPosition(location), point);
            yield return (new TrackLocation(segment.id, "a", Math.Round(location.distance, 3)), offset);
        }
    }
}
