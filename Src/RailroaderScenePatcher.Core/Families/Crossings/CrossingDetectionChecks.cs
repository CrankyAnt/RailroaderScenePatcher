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
    public DetectionSpan(string id, TrackLocation lower, TrackLocation upper)
    {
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
    const float EndTolerance = 0.0001f;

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
        bool lastDetecting
    )
    {
        var found = new List<DetectionFault>();
        var existing = new List<string>();
        var faults = new List<string>();
        var notes = new List<string>();
        var named = circuit != null && !String.IsNullOrWhiteSpace(circuit.Value.Id) ? circuit : null;
        for (var i = 0; i < spans.Count && i < CircuitCoverage.Roles.Count; i++)
        {
            var span = spans[i];
            var role = CircuitCoverage.Roles[i];
            void Found(DetectionFaultKind kind, double? segmentLength = null, string? reason = null) =>
                found.Add(new DetectionFault(index, (CircuitRole)i, kind, segmentLength, span, reason));
            if (span == null)
            {
                Found(DetectionFaultKind.MissingSpan);
                existing.Add(CircuitSpanProblems.MissingSpan(named, index, role));
                continue;
            }
            if (span.Error != null || span.Lower is not { } lower || span.Upper is not { } upper)
            {
                Found(DetectionFaultKind.UnreadSpan);
                notes.Add(
                    "The patcher couldn't read "
                        + CircuitSpanProblems.SpanName(named, index, role, span.Id)
                        + ": "
                        + span.Error
                );
                continue;
            }
            if (named is not { } name)
                continue;
            var unresolved = CircuitSpanProblems.UnresolvedFault(
                name,
                role,
                span.Id,
                lower.Segment,
                upper.Segment,
                segments
            );
            if (unresolved != null)
            {
                Found(DetectionFaultKind.MissingSegment);
                existing.Add(unresolved);
            }
            if (segments == null || track == null)
                continue;
            try
            {
                faults.AddRange(
                    SpanFaults(name, role, span.Id, lower, upper, segments, track, (kind, length) =>
                        Found(kind, length)
                    )
                );
            }
            catch (Exception e)
            {
                Found(DetectionFaultKind.UnreadSpan, reason: PatcherLog.Reason(e, useBaseException: true));
                notes.Add(Unavailable(CircuitSpanProblems.SpanName(name, role, span.Id), e));
            }
        }
        if (refusal != null)
        {
            var reason =
                " The patcher can't edit this controller's crossing coverage. " + refusal.ToString().TrimEnd('.') + ".";
            return new DetectionFindings(
                found,
                Enumerable.Empty<InspectionProblem>(),
                existing.Concat(faults).Select(f => f + reason),
                notes
            );
        }
        var problems = existing
            .Concat(faults)
            .Select(fault => new InspectionProblem(
                fault + " " + CircuitSpanProblems.Recovery(named, lastDetecting),
                InspectionProblemKind.CrossingDetection
            ));
        return new DetectionFindings(found, problems, Enumerable.Empty<string>(), notes);
    }

    static List<string> SpanFaults(
        CircuitKey circuit,
        string role,
        string? id,
        TrackLocation lower,
        TrackLocation upper,
        ISet<string> segments,
        IDetectionTrack track,
        Action<DetectionFaultKind, double?> fault
    )
    {
        var name = CircuitSpanProblems.SpanName(circuit, role, id);
        var found = new List<string>();
        foreach (
            var end in new[]
            {
                new KeyValuePair<string, TrackLocation>("lower", lower),
                new KeyValuePair<string, TrackLocation>("upper", upper),
            }
        )
        {
            var at = end.Value;
            if (!Measurable(at, segments, track, out var length) || Valid(at.Distance, length))
                continue;
            fault(
                ReferenceEquals(at, lower)
                    ? DetectionFaultKind.LowerEndOutsideSegment
                    : DetectionFaultKind.UpperEndOutsideSegment,
                length
            );
            found.Add(
                name
                    + " has its "
                    + end.Key
                    + " end at "
                    + ReferenceReadout.Location(at, ReferenceStatus.Observed)
                    + ", outside its track segment. The segment is "
                    + ReferenceReadout.Metres(length)
                    + " long. This span can't detect trains until both ends are on their segments."
            );
        }
        if (!Measurable(lower, segments, track, out _) || !Measurable(upper, segments, track, out _))
            return found;
        if (!track.HasRoute(lower, upper))
        {
            fault(DetectionFaultKind.NoRoute, null);
            found.Add(
                name
                    + " has no connected track between its ends. The game treats this span as zero length, so it can't detect trains."
            );
        }
        return found;
    }

    static bool Measurable(TrackLocation at, ISet<string> segments, IDetectionTrack track, out double length)
    {
        length = 0;
        if (String.IsNullOrWhiteSpace(at.Segment) || (at.End != "a" && at.End != "b") || !segments.Contains(at.Segment))
            return false;
        var found = track.SegmentLength(at.Segment);
        if (found == null)
            return false;
        length = found.Value;
        return true;
    }

    static bool Valid(double distance, double length)
    {
        var at = (float)distance;
        return at >= -EndTolerance && at <= (float)length + EndTolerance;
    }

    static string Unavailable(string name, Exception e) =>
        "The patcher couldn't check "
        + name
        + " against the loaded track: "
        + PatcherLog.Reason(e, useBaseException: true);
}
