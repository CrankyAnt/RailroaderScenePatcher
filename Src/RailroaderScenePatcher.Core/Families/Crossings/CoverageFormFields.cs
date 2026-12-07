// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    // Per-role From/To fields; From and To can lie on different segments since the game routes between them.
    internal sealed class CoverageFormFields {
        internal const int PerEnd = 3, PerRole = 2 * PerEnd, Count = 3 * PerRole;
        internal static readonly string[] EndLabels = { "Segment", "Segment end", "Distance (m)" };
        internal readonly string[] Values = new string[Count];
        // Keeps exact read TrackLocations so unchanged fields preserve full precision on Preview/Apply.
        readonly TrackLocation[] read = new TrackLocation[6];
        // The circuit's ranges as read, so ranges left unchanged keep their stored form.
        readonly SpanRange[] stored = new SpanRange[3];
        internal IReadOnlyList<SpanRange> Stored => stored;
        internal CoverageFormFields() { Clear(); }
        internal static int First(int role, bool to) => role * PerRole + (to ? PerEnd : 0);
        internal static string EndCaption(bool to) => to ? "To" : "From";
        internal void Clear() {
            for (var i = 0; i < Count; i++) Values[i] = i % PerEnd == 1 ? "a" : "";
            Array.Clear(read, 0, read.Length);
            Array.Clear(stored, 0, stored.Length);
        }
        internal void Read(CircuitCoverage value) {
            Clear();
            var ranges = value?.CurrentRanges ?? (value?.Kind == CircuitKind.Detached ? value.SpanRanges : null);
            if (ranges == null) return;
            for (var role = 0; role < 3; role++) {
                Fill(role, false, ranges[role].From);
                Fill(role, true, ranges[role].To);
                stored[role] = ranges[role];
            }
        }
        // Shows the ranges that Preview checks and Apply writes, such as picked ends turned into the game's inward form.
        internal void Show(CircuitCoverage value) {
            if (value?.Ranges == null) return;
            for (var role = 0; role < 3; role++) {
                Fill(role, false, value.Ranges[role].From);
                Fill(role, true, value.Ranges[role].To);
            }
        }
        internal void Pick(int role, bool to, TrackLocation at) {
            if (at == null || String.IsNullOrWhiteSpace(at.Segment)) return;
            Fill(role, to, at);
        }
        // Segment-only pick updates only the segment field when no distance was clicked.
        internal void PickSegment(int role, bool to, string segment) {
            if (String.IsNullOrWhiteSpace(segment)) return;
            Values[First(role, to)] = segment;
        }
        void Fill(int role, bool to, TrackLocation at) {
            var first = First(role, to);
            Values[first] = at.Segment ?? "";
            Values[first + 1] = (at.End ?? "a").ToLowerInvariant();
            Values[first + 2] = CommandBand.Number(at.Distance);
            read[role * 2 + (to ? 1 : 0)] = at;
        }
        internal CircuitCoverage Parse(bool addition, out string problem) {
            problem = null;
            var ranges = new SpanRange[3];
            for (var role = 0; role < 3; role++) {
                var from = Location(role, false, out problem);
                if (from == null) return null;
                var to = Location(role, true, out problem);
                if (to == null) return null;
                ranges[role] = new SpanRange(from, to);
            }
            return addition ? CircuitCoverage.Added(ranges[0], ranges[1], ranges[2]) : CircuitCoverage.Tracks(ranges[0], ranges[1], ranges[2]);
        }
        TrackLocation Location(int role, bool to, out string problem) {
            problem = null;
            var first = First(role, to);
            var segment = (Values[first] ?? "").Trim(); var end = (Values[first + 1] ?? "").Trim().ToLowerInvariant();
            var caption = CircuitCoverage.RoleCaption(CircuitCoverage.Roles[role]) + " " + EndCaption(to);
            if (segment.Length == 0 || (end != "a" && end != "b") || String.IsNullOrWhiteSpace(Values[first + 2])) {
                problem = "Preview needs a segment ID, segment end A or B, and distance for " + caption + ".";
                return null;
            }
            var own = read[role * 2 + (to ? 1 : 0)];
            double distance;
            var ok = own != null ? CommandBand.Entered(Values[first + 2], own.Distance, out distance)
                : Double.TryParse(Values[first + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out distance);
            if (!ok || Double.IsNaN(distance) || Double.IsInfinity(distance)) {
                problem = "Preview needs a distance in meters for " + caption + ". Enter a number, such as 45 or 45.5.";
                return null;
            }
            return new TrackLocation(segment, end, distance);
        }
    }
}
