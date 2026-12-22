// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing;

public interface IContinuousTrack
{
    bool Continues(string fromSegment, string toSegment, double within);
}

internal sealed class CrossingCopyPads
{
    const double Reach = 100;

    readonly IReadOnlyList<int> nearestFirst;

    CrossingCopyPads(IReadOnlyList<double[]> positions, IReadOnlyList<int> nearestFirst)
    {
        Positions = positions;
        this.nearestFirst = nearestFirst;
    }

    internal IReadOnlyList<double[]> Positions { get; }
    internal int? Reference => nearestFirst.Count == 0 ? null : nearestFirst[0];

    internal static CrossingCopyPads At(ModObjectHost pads, object holder, IReadOnlyList<object> parts, Placement at)
    {
        var positions = parts.Select(part => pads.PlacedPadPosition(holder, part, at)).ToList();
        return new CrossingCopyPads(
            positions,
            Enumerable.Range(0, positions.Count).OrderBy(index => Distance(positions[index], at.Position)).ToList()
        );
    }

    internal IReadOnlyList<int> OnTakenTrack(IReadOnlyList<TrackLocation> locations, IContinuousTrack? joints)
    {
        var taken = new List<string>();
        var onTaken = new List<int>();
        foreach (var index in nearestFirst)
        {
            var at = locations[index].Segment;
            if (taken.Any(segment => OneTrack(segment, at, joints)))
                onTaken.Add(index);
            else
                taken.Add(at);
        }
        return onTaken;
    }

    static bool OneTrack(string a, string b, IContinuousTrack? joints) =>
        String.Equals(a, b, StringComparison.Ordinal) || joints?.Continues(a, b, Reach) == true;

    static double Distance(double[] a, double[] b) =>
        Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]) + (a[2] - b[2]) * (a[2] - b[2]));
}
