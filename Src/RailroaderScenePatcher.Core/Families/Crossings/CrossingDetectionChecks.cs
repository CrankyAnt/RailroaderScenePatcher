// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families.Crossings;

public sealed class DetectionSpan
{
    public DetectionSpan(string id, TrackLocation lower, TrackLocation upper, TrackMargin margin = TrackMargin.Game)
    {
        Margin = margin;
        Id = id;
        Lower = lower ?? throw new ArgumentNullException(nameof(lower));
        Upper = upper ?? throw new ArgumentNullException(nameof(upper));
    }

    DetectionSpan(string? id, string error)
    {
        Id = id;
        Error = error;
    }

    public static DetectionSpan Unreadable(string? id, string? error) =>
        new DetectionSpan(id, error ?? "the span could not be read");

    public string? Id { get; }
    public TrackLocation? Lower { get; }
    public TrackLocation? Upper { get; }
    public string? Error { get; }
    public TrackMargin Margin { get; }
}

public interface IDetectionTrack
{
    double? SegmentLength(string segment);
    bool HasRoute(TrackLocation lower, TrackLocation upper);
}

public sealed class DetectionRouteCache : IDetectionTrack
{
    readonly IDetectionTrack track;
    readonly Dictionary<string, bool> routes = new Dictionary<string, bool>(StringComparer.Ordinal);

    public DetectionRouteCache(IDetectionTrack track)
    {
        this.track = track ?? throw new ArgumentNullException(nameof(track));
    }

    public void Clear()
    {
        routes.Clear();
    }

    public double? SegmentLength(string segment) => track.SegmentLength(segment);

    public bool HasRoute(TrackLocation lower, TrackLocation upper)
    {
        var key = lower + "|" + upper;
        if (!routes.TryGetValue(key, out var found))
            routes[key] = found = track.HasRoute(lower, upper);
        return found;
    }
}

public enum DetectionFaultKind
{
    MissingSpan,
    UnreadSpan,
    MissingSegment,
    LowerEndOutsideSegment,
    UpperEndOutsideSegment,
    NoRoute,
}

public sealed class DetectionFault(
    int circuit,
    CircuitRole role,
    DetectionFaultKind kind,
    double? segmentLength = null,
    DetectionSpan? span = null,
    string? reason = null
)
{
    public int Circuit { get; } = circuit;
    public CircuitRole Role { get; } = role;
    public DetectionFaultKind Kind { get; } = kind;
    public double? SegmentLength { get; } = segmentLength;
    public string? SpanId { get; } = span?.Id;
    public TrackLocation? Lower { get; } = span?.Lower;
    public TrackLocation? Upper { get; } = span?.Upper;
    public string? Reason { get; } = reason ?? span?.Error;

    internal static bool Same(DetectionFault a, DetectionFault b) =>
        a.Circuit == b.Circuit
        && a.Role == b.Role
        && a.Kind == b.Kind
        && ObservedNumbers.Same(a.SegmentLength, b.SegmentLength)
        && a.SpanId == b.SpanId
        && SameLocation(a.Lower, b.Lower)
        && SameLocation(a.Upper, b.Upper)
        && a.Reason == b.Reason;

    static bool SameLocation(TrackLocation? a, TrackLocation? b) =>
        a == null || b == null
            ? a == b
            : a.Segment == b.Segment && a.End == b.End && ObservedNumbers.Same(a.Distance, b.Distance);
}

public sealed class DetectionFindings
{
    internal DetectionFindings(
        IEnumerable<DetectionFault> faults,
        IEnumerable<InspectionProblem> problems,
        IEnumerable<string> information,
        IEnumerable<string> notes
    )
    {
        Faults = faults.ToArray();
        ProblemDetails = problems.ToArray();
        Problems = ProblemDetails.Select(problem => problem.Text).ToArray();
        Information = information.ToArray();
        Notes = notes.ToArray();
    }

    public IReadOnlyList<DetectionFault> Faults { get; }
    public IReadOnlyList<InspectionProblem> ProblemDetails { get; }
    public IReadOnlyList<string> Problems { get; }
    public IReadOnlyList<string> Information { get; }
    public IReadOnlyList<string> Notes { get; }
}

public static class CircuitSpanChecks
{
    public static bool Judges(
        bool controllerItself,
        string? structure,
        Refusal? coverageRefusal,
        Refusal? sharedPath,
        out Refusal? refusal
    )
    {
        refusal = null;
        if (!controllerItself)
            return false;
        if (structure != CrossingCoverageScene.Structure)
            refusal = coverageRefusal ?? sharedPath ?? NoCoverageEditRefusal;
        return true;
    }

    public const string NoCoverageEdit = "The reason is unknown";
    static readonly Refusal NoCoverageEditRefusal = new Refusal(RefusalCode.Other, NoCoverageEdit);

    public static DetectionFindings Findings(
        int index,
        CircuitKey? circuit,
        IReadOnlyList<DetectionSpan?> spans,
        ISet<string>? segments,
        IDetectionTrack? track,
        Refusal? refusal,
        bool lastDetecting,
        string? circuitName = null
    )
    {
        var found = new List<DetectionFault>();
        var existing = new List<string>();
        var unrouted = new List<string>();
        var lostRoles = new List<string>();
        var lostCauses = new List<string>();
        var notes = new List<string>();
        var named = circuit != null && !String.IsNullOrWhiteSpace(circuit.Value.Id) ? circuit : null;
        var title = CircuitSpanProblems.Title(named, circuitName, index);
        for (var i = 0; i < spans.Count && i < CircuitCoverage.Roles.Count; i++)
        {
            var span = spans[i];
            var role = CircuitCoverage.Roles[i];
            void Found(DetectionFaultKind kind, double? segmentLength = null, string? reason = null) =>
                found.Add(new DetectionFault(index, (CircuitRole)i, kind, segmentLength, span, reason));
            if (span == null)
            {
                Found(DetectionFaultKind.MissingSpan);
                existing.Add(CircuitSpanProblems.MissingSpan(named, circuitName, index, role));
                continue;
            }
            if (span.Error != null || span.Lower is not { } lower || span.Upper is not { } upper)
            {
                Found(DetectionFaultKind.UnreadSpan);
                notes.Add("The patcher couldn't read " + CircuitSpanProblems.SpanName(title, role) + ": " + span.Error);
                continue;
            }
            if (named == null)
                continue;
            void Lost(DetectionFaultKind kind, double? segmentLength, params string[] causes)
            {
                Found(kind, segmentLength);
                if (!lostRoles.Contains(role))
                    lostRoles.Add(role);
                lostCauses.AddRange(causes.Except(lostCauses).ToArray());
            }
            var missing = CircuitSpanProblems.MissingTrack(lower.Segment, upper.Segment, segments);
            if (missing.Length != 0)
                Lost(DetectionFaultKind.MissingSegment, null, missing);
            if (segments == null || track == null)
                continue;
            try
            {
                foreach (
                    var (at, kind) in new[]
                    {
                        (lower, DetectionFaultKind.LowerEndOutsideSegment),
                        (upper, DetectionFaultKind.UpperEndOutsideSegment),
                    }
                )
                    if (
                        Measurable(at, segments, track, out var length)
                        && new TrackReading(at, new[] { length }, span.Margin).OffTrack
                    )
                        Lost(kind, length, CircuitSpanProblems.ShortTrack(at.Segment, length));
                if (
                    Measurable(lower, segments, track, out _)
                    && Measurable(upper, segments, track, out _)
                    && !track.HasRoute(lower, upper)
                )
                {
                    Found(DetectionFaultKind.NoRoute);
                    unrouted.Add(CircuitSpanProblems.NoRoute(title, role));
                }
            }
            catch (Exception e)
            {
                Found(DetectionFaultKind.UnreadSpan, reason: PatcherLog.Reason(e, useBaseException: true));
                notes.Add(Unavailable(CircuitSpanProblems.SpanName(title, role), e));
            }
        }
        if (lostRoles.Count != 0)
            existing.Add(CircuitSpanProblems.LostTrack(title, lostRoles, lostCauses));
        if (refusal != null)
        {
            var reason =
                " The patcher can't edit this controller's crossing coverage. " + refusal.ToString().TrimEnd('.') + ".";
            return new DetectionFindings(
                found,
                Enumerable.Empty<InspectionProblem>(),
                existing.Concat(unrouted).Select(f => f + reason),
                notes
            );
        }
        var problems = existing
            .Concat(unrouted)
            .Select(fault => new InspectionProblem(
                fault + " " + CircuitSpanProblems.Recovery(named, title, lastDetecting),
                InspectionProblemKind.CrossingDetection
            ));
        return new DetectionFindings(found, problems, Enumerable.Empty<string>(), notes);
    }

    static bool Measurable(TrackLocation at, ISet<string> segments, IDetectionTrack track, out double length)
    {
        length = 0;
        if (String.IsNullOrWhiteSpace(at.Segment) || !segments.Contains(at.Segment))
            return false;
        var found = track.SegmentLength(at.Segment);
        if (found == null)
            return false;
        length = found.Value;
        return true;
    }

    static string Unavailable(string name, Exception e) =>
        "The patcher couldn't check "
        + name
        + " against the loaded track: "
        + PatcherLog.Reason(e, useBaseException: true);
}
