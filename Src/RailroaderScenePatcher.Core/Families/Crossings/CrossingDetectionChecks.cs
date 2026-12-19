// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families.Crossings;

public sealed class DetectionSpan {
    public DetectionSpan(string id, TrackLocation lower, TrackLocation upper) {
        Id = id; Lower = lower ?? throw new ArgumentNullException(nameof(lower)); Upper = upper ?? throw new ArgumentNullException(nameof(upper));
    }
    DetectionSpan(string? id, string error) { Id = id; Error = error; }
    public static DetectionSpan Unreadable(string? id, string? error) => new DetectionSpan(id, error ?? "the span could not be read");
    public string? Id { get; }
    /// <summary>The lower end, or null when the span couldn't be read.</summary>
    public TrackLocation? Lower { get; }
    /// <summary>The upper end, or null when the span couldn't be read.</summary>
    public TrackLocation? Upper { get; }
    /// <summary>Why the span couldn't be read, or null when it could.</summary>
    public string? Error { get; }
}
/// <summary>Segment lengths and routes read from the live track, never from cached span routes that the native Move Node leaves stale.</summary>
public interface IDetectionTrack {
    double? SegmentLength(string segment);
    /// <summary>Whether the game's endpoint-to-segment snapping finds a route between the ends; without a route the game gives the span length zero.</summary>
    bool HasRoute(TrackLocation lower, TrackLocation upper);
}
/// <summary>A route cache that discovery and track node changes clear, so the native Move Node triggers fresh route checks.</summary>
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
        ProblemDetails = problems.ToArray(); Problems = ProblemDetails.Select(problem => problem.Text).ToArray();
        Information = information.ToArray(); Notes = notes.ToArray();
    }
    public IReadOnlyList<InspectionProblem> ProblemDetails { get; }
    public IReadOnlyList<string> Problems { get; }
    public IReadOnlyList<string> Information { get; }
    public IReadOnlyList<string> Notes { get; }
}
/// <summary>Mirrors the native TrackSpan.IsValid and route checks without mutating scene state.</summary>
public static class CircuitSpanChecks {
    const float EndTolerance = 0.0001f;

    /// <summary>
    /// Whether the detection of a controller is checked: only the controller itself is. When the patcher can't edit its
    /// coverage, <paramref name="refusal"/> says why, and its findings become information.
    /// </summary>
    public static bool Judges(bool controllerItself, string? structure, Refusal? coverageRefusal, Refusal? sharedPath, out Refusal? refusal) {
        refusal = null;
        if (!controllerItself) return false;
        if (structure != CrossingCoverageScene.Structure) refusal = coverageRefusal ?? sharedPath ?? NoCoverageEditRefusal;
        return true;
    }
    public const string NoCoverageEdit = "The reason is unknown";
    static readonly Refusal NoCoverageEditRefusal = new Refusal(RefusalCode.Other, NoCoverageEdit);

    /// <summary>
    /// Checks the spans of one circuit. <paramref name="lastDetecting"/> says that the crossing has no other circuit that detects trains,
    /// so the findings don't advise detaching or deleting it.
    /// </summary>
    public static DetectionFindings Findings(int index, CircuitKey? circuit, IReadOnlyList<DetectionSpan?> spans, ISet<string>? segments, IDetectionTrack? track, Refusal? refusal,
        bool lastDetecting) {
        var existing = new List<string>();
        var faults = new List<string>();
        var notes = new List<string>();
        var named = circuit != null && !String.IsNullOrWhiteSpace(circuit.Value.Id) ? circuit : null;
        for (var i = 0; i < spans.Count && i < CircuitCoverage.Roles.Count; i++) {
            var span = spans[i];
            var role = CircuitCoverage.Roles[i];
            if (span == null) { existing.Add(CircuitSpanProblems.MissingSpan(named, index, role)); continue; }
            if (span.Error != null || span.Lower is not { } lower || span.Upper is not { } upper) {
                notes.Add("Inspection unavailable: " + CircuitSpanProblems.SpanName(named, index, role, span.Id) + " couldn't be read: " + span.Error);
                continue;
            }
            if (named is not { } name) continue;
            var unresolved = CircuitSpanProblems.UnresolvedFault(name, role, span.Id, lower.Segment, upper.Segment, segments);
            if (unresolved != null) existing.Add(unresolved);
            if (segments == null || track == null) continue;
            try { faults.AddRange(SpanFaults(name, role, span.Id, lower, upper, segments, track)); }
            catch (Exception e) { notes.Add(Unavailable(CircuitSpanProblems.SpanName(name, role, span.Id), e)); }
        }
        if (refusal != null) {
            var reason = " The patcher can't edit this controller's crossing coverage. " + refusal.ToString().TrimEnd('.') + ".";
            return new DetectionFindings(Enumerable.Empty<InspectionProblem>(), existing.Concat(faults).Select(f => f + reason), notes);
        }
        var problems = existing.Concat(faults)
            .Select(fault => new InspectionProblem(fault + " " + CircuitSpanProblems.Recovery(named, lastDetecting), InspectionProblemKind.CrossingDetection));
        return new DetectionFindings(problems, Enumerable.Empty<string>(), notes);
    }
    static List<string> SpanFaults(CircuitKey circuit, string role, string? id, TrackLocation lower, TrackLocation upper, ISet<string> segments, IDetectionTrack track) {
        var name = CircuitSpanProblems.SpanName(circuit, role, id);
        var found = new List<string>();
        foreach (var end in new[] { new KeyValuePair<string, TrackLocation>("lower", lower), new KeyValuePair<string, TrackLocation>("upper", upper) }) {
            var at = end.Value;
            if (!Measurable(at, segments, track, out var length) || Valid(at.Distance, length)) continue;
            found.Add(name + " has its " + end.Key + " end at "
                + ReferenceReadout.Location(at, ReferenceStatus.Observed) + ", outside its track segment. The segment is " + ReferenceReadout.Metres(length)
                + " long. This span can't detect trains until both ends are on their segments.");
        }
        if (!Measurable(lower, segments, track, out _) || !Measurable(upper, segments, track, out _)) return found;
        if (!track.HasRoute(lower, upper))
            found.Add(name + " has no connected track between its ends. The game treats this span as zero length, so it can't detect trains.");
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
    static bool Valid(double distance, double length) {
        var at = (float)distance;
        return at >= -EndTolerance && at <= (float)length + EndTolerance;
    }
    static string Unavailable(string name, Exception e) => "Inspection unavailable: " + name + " couldn't be checked against the loaded track: "
        + PatcherLog.Reason(e, useBaseException: true);
}
