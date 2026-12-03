// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using Track;

namespace RailroaderScenePatcher.Railroader {
    // The native marker's resolved Location setter cannot represent an unresolved serialized reference.
    internal static class NativeMarkerLocation {
        internal static void Write(TrackMarker marker, TrackLocation value, TrackSegment segment) {
            if (value == null) {
                marker.Location = null;
                return;
            }
            var end = value.End == "a" ? TrackSegment.End.A : TrackSegment.End.B;
            if (segment == null) {
                // Captured underlying state can deliberately name a missing segment. Mod values are checked
                // before mutation; restoration must retain the serialized reference rather than detach or redirect it.
                var serialized = new SerializableLocation {
                    segmentId = value.Segment,
                    distance = (float)value.Distance,
                    end = end
                };
                TrackMarkerAccess.SetSerializedLocation(marker, serialized);
                marker.InvalidateCache();
                TrackMarkerAccess.InvokeLocationChanged(marker);
                return;
            }
            marker.Location = new Location(segment, (float)value.Distance, end);
        }
    }
}
