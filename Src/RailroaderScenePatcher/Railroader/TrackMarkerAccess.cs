// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using Track;

namespace RailroaderScenePatcher {
    // JIT-isolated access to non-public TrackMarker and TrackRelativePosition members (ADR 0004).
    internal static class TrackMarkerAccess {
        const BindingFlags Flags = HarmonyHost.AllFlags;

        static readonly bool hasMarkerLocation = typeof(TrackMarker).GetField("_location", Flags)?.FieldType == typeof(SerializableLocation);
        static readonly bool hasRelativeMarker = typeof(TrackRelativePosition).GetField("_marker", Flags)?.FieldType == typeof(TrackMarker);

        internal static bool HasMarkerLocation => hasMarkerLocation;
        internal static bool HasRelativeMarker => hasRelativeMarker;

        internal static SerializableLocation SerializedLocation(TrackMarker marker) {
            if (marker == null) throw new ArgumentNullException(nameof(marker));
            if (!hasMarkerLocation) throw new MissingFieldException(typeof(TrackMarker).FullName, "_location");
            return ReadSerializedLocation(marker);
        }

        internal static TrackMarker RelativeMarker(TrackRelativePosition relative) {
            if (relative == null) return null;
            if (!hasRelativeMarker) throw new MissingFieldException(typeof(TrackRelativePosition).FullName, "_marker");
            return ReadRelativeMarker(relative);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static SerializableLocation ReadSerializedLocation(TrackMarker marker) => marker._location;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static TrackMarker ReadRelativeMarker(TrackRelativePosition relative) => relative._marker;
    }
}
