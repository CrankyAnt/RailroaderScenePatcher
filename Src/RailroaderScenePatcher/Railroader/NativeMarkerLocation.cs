// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using Track;

namespace RailroaderScenePatcher.Railroader;

internal static class NativeMarkerLocation
{
    internal static void Write(TrackMarker marker, TrackLocation? value, TrackSegment? segment)
    {
        if (value == null)
        {
            Clear(marker);
            return;
        }
        var end = value.End == "a" ? TrackSegment.End.A : TrackSegment.End.B;
        if (segment == null)
        {
            var serialized = new SerializableLocation
            {
                segmentId = value.Segment,
                distance = (float)value.Distance,
                end = end,
            };
            TrackMarkerAccess.SetSerializedLocation(marker, serialized);
            marker.InvalidateCache();
            TrackMarkerAccess.InvokeLocationChanged(marker);
            return;
        }
        marker.Location = new Location(segment, (float)value.Distance, end);
    }

    internal static void Clear(TrackMarker marker) => marker.Location = null;
}
