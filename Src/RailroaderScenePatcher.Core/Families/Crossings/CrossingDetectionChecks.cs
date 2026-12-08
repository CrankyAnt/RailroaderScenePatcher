// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    public sealed class DetectionSpan {
        public DetectionSpan(string id, TrackLocation lower, TrackLocation upper) {
            Id = id;
            Lower = lower ?? throw new ArgumentNullException(nameof(lower));
            Upper = upper ?? throw new ArgumentNullException(nameof(upper));
        }
        DetectionSpan(string id, string error) {
            Id = id;
            Error = error;
        }
        public static DetectionSpan Unreadable(string id, string error) => new DetectionSpan(id, error ?? "the span could not be read");
        public string Id { get; }
        public TrackLocation Lower { get; }
        public TrackLocation Upper { get; }
        public string Error { get; }
    }
    // Read segment lengths and routes from live track, never cached span routes left stale by native Move Node.
    public interface IDetectionTrack {
        double? SegmentLength(string segment);
        // Uses the game's endpoint-to-segment snapping; without a route the game gives the span length zero.
        bool HasRoute(TrackLocation lower, TrackLocation upper);
    }
    // Cleared on discovery and track-node changes so native Move Node triggers fresh route checks.
    public sealed class DetectionRouteCache : IDetectionTrack {
        readonly IDetectionTrack track;
        readonly Dictionary<string, bool> routes = new Dictionary<string, bool>(StringComparer.Ordinal);
        public DetectionRouteCache(IDetectionTrack track) { this.track = track ?? throw new ArgumentNullException(nameof(track)); }
        public void Clear() { routes.Clear(); }
        public double? SegmentLength(string segment) => track.SegmentLength(segment);
        public bool HasRoute(TrackLocation lower, TrackLocation upper) {
            var key = lower + "|" + upper;
            if (!routes.TryGetValue(key, out var found)) routes[key] = found = track.HasRoute(lower, upper);
            return found;
        }
    }
    public sealed class DetectionFindings {
        internal DetectionFindings(IEnumerable<InspectionProblem> problems, IEnumerable<string> information, IEnumerable<string> notes) {
            ProblemDetails = problems.ToArray();
            Problems = ProblemDetails.Select(problem => problem.Text).ToArray();
            Information = information.ToArray();
            Notes = notes.ToArray();
        }
        public IReadOnlyList<InspectionProblem> ProblemDetails { get; }
        public IReadOnlyList<string> Problems { get; }
        public IReadOnlyList<string> Information { get; }
        public IReadOnlyList<string> Notes { get; }
    }
    // Mirrors native TrackSpan.IsValid and route checks without mutating scene state.
    public static class CircuitSpanChecks {
        // Matches game's Location.IsValid boundary tolerance.
        const float EndTolerance = 0.0001f;

        public static bool Judges(bool controllerItself, string structure, string coverageRefusal, string sharedPath, out string refusal) {
            refusal = null;
            if (!controllerItself) return false;
            if (structure != CrossingCoverageScene.Structure) refusal = coverageRefusal ?? sharedPath ?? NoCoverageEdit;
            return true;
        }
        public const string NoCoverageEdit = "The patcher has no crossing coverage edit for this controller";

        public static DetectionFindings Findings(int index, string circuit, IReadOnlyList<DetectionSpan> spans, ISet<string> segments,
            IDetectionTrack track, string refusal) {
            var missing = new List<string>();
            var existing = new List<string>();
            var faults = new List<string>();
            var notes = new List<string>();
            var named = !String.IsNullOrWhiteSpace(circuit);
            for (var i = 0; i < spans.Count && i < CircuitCoverage.Roles.Length; i++) {
                var span = spans[i];
                var role = CircuitCoverage.Roles[i];
                if (span == null) {
                    missing.Add($"Missing circuit {index.ToString(CultureInfo.InvariantCulture)} {role}");
                    continue;
                }
                if (!named) continue;
                if (span.Error != null) {
                    notes.Add($"Inspection unavailable: {span.Error}");
                    continue;
                }
                var unresolved = CircuitSpanProblems.UnresolvedFault(circuit, role, span.Id, span.Lower.Segment, span.Upper.Segment,
                    segments);
                if (unresolved != null) existing.Add(unresolved);
                if (segments == null || track == null) continue;
                try {
                    faults.AddRange(SpanFaults(circuit, role, span, segments, track));
                } catch (Exception e) {
                    notes.Add(Unavailable(CircuitSpanProblems.SpanName(circuit, role, span.Id), e));
                }
            }
            if (refusal != null) {
                var reason = " The patcher can't fix this because it can't edit this controller's crossing coverage: "
                    + $"{refusal.TrimEnd('.')}.";
                var information = missing
                    .Select(m => m + ".")
                    .Concat(existing)
                    .Concat(faults)
                    .Select(f => f + reason);
                return new DetectionFindings(Enumerable.Empty<InspectionProblem>(), information, notes);
            }
            var recovery = named ? $" {CircuitSpanProblems.Recovery(circuit)}" : "";
            var problems = missing.Concat(existing.Concat(faults).Select(f => f + recovery))
                .Select(text => new InspectionProblem(text, InspectionProblemKind.CrossingDetection));
            return new DetectionFindings(problems, Enumerable.Empty<string>(), notes);
        }
        // Game still routes spans whose endpoints lie out of bounds, so check both out-of-range and no-route.
        static IEnumerable<string> SpanFaults(string circuit, string role, DetectionSpan span, ISet<string> segments,
            IDetectionTrack track) {
            var name = CircuitSpanProblems.SpanName(circuit, role, span.Id);
            var found = new List<string>();
            foreach (var (end, at) in new[] { ("lower", span.Lower), ("upper", span.Upper) }) {
                if (!Measurable(at, segments, track, out var length) || Valid(at.Distance, length)) continue;
                found.Add($"{name} has its {end} end outside its track segment. {ReferenceReadout.Location(at, ReferenceStatus.Observed)} "
                    + $"is outside the segment, which is {ReferenceReadout.Metres(length)} long. "
                    + "This span can't detect trains until both ends are on their segments.");
            }
            if (!Measurable(span.Lower, segments, track, out _) || !Measurable(span.Upper, segments, track, out _)) return found;
            if (!track.HasRoute(span.Lower, span.Upper))
                found.Add($"{name} has no connected track between its ends. "
                    + "The game treats this span as zero length, so it can't detect trains.");
            return found;
        }
        static bool Measurable(TrackLocation at, ISet<string> segments, IDetectionTrack track, out double length) {
            length = 0;
            if (String.IsNullOrWhiteSpace(at.Segment) || (at.End != "a" && at.End != "b") || !segments.Contains(at.Segment)) return false;
            var found = track.SegmentLength(at.Segment);
            if (found == null) return false;
            length = found.Value;
            return true;
        }
        // Cast to float to match Location.IsValid single-precision bounds check.
        static bool Valid(double distance, double length) {
            var at = (float)distance;
            return at >= -EndTolerance && at <= (float)length + EndTolerance;
        }
        static string Unavailable(string name, Exception e) =>
            $"Inspection unavailable: {name} couldn't be checked against the loaded track: {PatcherLog.Reason(e, useBaseException: true)}";
    }
}
