// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Diagnostics;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using Track;

namespace RailroaderScenePatcher.Families {
    // Reruns a restored marker's OnEnable check and captures the off-track warning the game shows for it in the Log window.
    internal static class RestoredMarkerWarning {
        internal static CurrentWarning Capture(TrackMarker marker) {
            var collector = MessageCollector.Shared;
            if (collector == null) return null;
            var description = OffTrackDescription(marker);
            var emitted = new List<CurrentWarning>();
            Action<DiagnosticMessage> observe = message => {
                if (IsOffTrackWarning(message, marker, description)) emitted.Add(NativeCurrentWarnings.Snapshot(message));
            };
            collector.OnMessageAdded += observe;
            collector.OnMessageUpdated += observe;
            try {
                NativeRepairHooks.CheckRestoredBinding(marker, () => TrackMarkerAccess.InvokeOnEnable(marker));
            } finally {
                collector.OnMessageAdded -= observe;
                collector.OnMessageUpdated -= observe;
            }
            return emitted.Count == 1 ? emitted[0] : null;
        }

        // The description the game writes for a marker that is not on the track.
        static string OffTrackDescription(TrackMarker marker) {
            var serialized = TrackMarkerAccess.SerializedLocation(marker);
            var distance = serialized.distance.ToString("F1", CultureInfo.CurrentCulture);
            return $"Track marker {marker.id} is not on the track at {serialized.segmentId} + {distance}m and will have no effect.";
        }

        static bool IsOffTrackWarning(DiagnosticMessage message, TrackMarker marker, string description) {
            var fromSystem = message.Severity == MessageSeverity.Warning && message.Source == "System";
            var aboutMarker = message.DeduplicationKey == marker.id && message.Originator == marker.name;
            return fromSystem && aboutMarker && message.Description == description;
        }
    }
}
