// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    public interface ISegmentGeometry {
        IReadOnlyList<double> SegmentLengths(string segment);
        double DistanceFromA(string segment, double[] position);
    }
    // TrackCurveMeshBuilder always measures pad distance from end a, so end-b locations are converted.
    public static class PadDistance {
        const int Decimals = 3;
        public static double? Length(ISegmentGeometry geometry, string segment) {
            if (String.IsNullOrWhiteSpace(segment)) return null;
            var lengths = geometry.SegmentLengths(segment.Trim()) ?? Array.Empty<double>();
            return lengths.Count == 1 ? lengths[0] : (double?)null;
        }
        public static bool Same(TrackLocation a, TrackLocation b) => TrackLocation.Same(a, b);
        public static TrackLocation FromEndA(TrackLocation location, double length) =>
            location == null || location.End != "b" ? location : new TrackLocation(location.Segment, "a", Math.Round(length - location.Distance, Decimals));
        public static TrackLocation Along(string segment, double fromA, double length) =>
            new TrackLocation(segment, "a", Math.Round(Math.Max(0, Math.Min(length, fromA)), Decimals));
        public static TrackLocation At(ISegmentGeometry geometry, string segment, double[] position) {
            var length = Length(geometry, segment) ?? throw new InvalidOperationException(Missing(geometry, segment));
            return Along(segment.Trim(), geometry.DistanceFromA(segment.Trim(), position), length);
        }
        public static string CannotBuild(TrackLocation location, double? padLength, ReferenceStatus? status = null) =>
            "The game can't build " + (padLength == null ? "the pad" : "this " + ShownNumber.Text(padLength.Value) + " m pad") + " at "
            + (status.HasValue ? ReferenceReadout.Location(location, status.Value) : location.Display)
            + ": its pad builder fails there, as where the pad runs into a short neighbouring segment. Move the pad along the track";
        public static TrackLocation Start(ISegmentGeometry geometry, string segment, TrackLocation entered) {
            var length = Length(geometry, segment);
            if (length == null) return null;
            var id = segment.Trim();
            if (entered != null && entered.Segment == id && (entered.End == "a" || entered.End == "b") && !Double.IsNaN(entered.Distance)
                && entered.Distance >= 0 && entered.Distance <= length.Value + TrackLocation.DistanceTolerance) return entered;
            return new TrackLocation(id, "a", length.Value / 2);
        }
        static string Missing(ISegmentGeometry geometry, string segment) {
            var id = (segment ?? "").Trim();
            var count = id.Length == 0 ? 0 : (geometry.SegmentLengths(id) ?? Array.Empty<double>()).Count;
            return count == 0 ? "Segment " + id + " is missing" : "Segment " + id + " is ambiguous";
        }
    }
}
