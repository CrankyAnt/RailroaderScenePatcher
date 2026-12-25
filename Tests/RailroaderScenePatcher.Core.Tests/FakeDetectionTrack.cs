// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

sealed class FakeDetectionTrack : IDetectionTrack
{
    public readonly Dictionary<string, double> Segments = new Dictionary<string, double>(StringComparer.Ordinal);
    public readonly HashSet<string> NoRoutes = new HashSet<string>(StringComparer.Ordinal);

    public FakeDetectionTrack Segment(string id, double length)
    {
        Segments[id] = length;
        return this;
    }

    public double? SegmentLength(string segment) =>
        Segments.TryGetValue(segment, out var length) ? length : (double?)null;

    public static string Key(TrackLocation from, TrackLocation to) => from + "|" + to;

    public bool HasRoute(TrackLocation lower, TrackLocation upper) => !NoRoutes.Contains(Key(lower, upper));
}
