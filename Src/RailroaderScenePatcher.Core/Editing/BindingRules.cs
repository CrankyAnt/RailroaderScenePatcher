// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

public enum BindingNeed
{
    Never,
    Optional,
    Required,
    ReadAnyway,
}

public static class BindingRules
{
    public static BindingNeed Need(string markerType, bool crossingPad, bool referencedByActiveSetup) =>
        referencedByActiveSetup ? BindingNeed.ReadAnyway
        : crossingPad || markerType == "Crossing" ? BindingNeed.Required
        : markerType == "Flare" ? BindingNeed.Never
        : BindingNeed.Optional;

    public static bool Listed(string? markerType, bool nativeMapObject, bool builderPhoto) =>
        markerType != "Signal" && !nativeMapObject && !builderPhoto;

    static bool Read(BindingNeed need, bool enabled) =>
        need == BindingNeed.ReadAnyway || (enabled && need != BindingNeed.Never);

    static string Named(TrackReading reading, string problem) =>
        reading.Fault == TrackLocationFault.MissingSegment
            ? ReferenceReadout.Id(ReferenceKind.Segment, reading.Location.Segment, ReferenceStatus.Missing)
            : "the " + LowerFirst(problem);

    static string LowerFirst(string text) => Char.ToLowerInvariant(text[0]) + text.Substring(1);

    public static string? Problem(BindingNeed need, bool enabled, string role, TrackReading reading)
    {
        if (!Read(need, enabled))
            return null;
        var anyway =
            need == BindingNeed.ReadAnyway ? ". A new-game setup reads this marker even when it is inactive" : "";
        if (!reading.Bound)
            return need == BindingNeed.Optional ? null : role + " has no segment in its track binding" + anyway;
        return reading.Problem is { } problem
            ? role + " has a broken binding: " + Named(reading, problem) + anyway
            : null;
    }

    public static InspectionProblem? MarkerProblem(BindingNeed need, bool enabled, TrackReading reading) =>
        Problem(need, enabled, "Marker", reading) is { } text
            ? new InspectionProblem(
                text,
                !reading.Bound || reading.Fault == TrackLocationFault.MissingSegment
                    ? InspectionProblemKind.MarkerBinding
                    : InspectionProblemKind.MarkerDistance,
                need == BindingNeed.ReadAnyway
            )
            : null;

    public static string? Unknown(
        BindingNeed need,
        bool enabled,
        string role,
        string segment,
        bool? resolves,
        string? graphError
    ) =>
        Read(need, enabled) && !String.IsNullOrWhiteSpace(segment) && resolves == null
            ? role + ": the patcher couldn't verify the track binding. Reason: " + graphError
            : null;

    public static string? Note(BindingNeed need, bool enabled, TrackReading reading, bool followsGroup)
    {
        if (need == BindingNeed.Never)
            return null;
        if (!reading.Bound)
        {
            if (need == BindingNeed.Optional)
                return "Empty. This type of object can work without a track binding"
                    + (followsGroup ? ". It won't follow its track group while unbound" : "");
            return enabled || need == BindingNeed.ReadAnyway
                ? null
                : "Empty. This object needs a track binding when enabled";
        }
        if (reading.Problem is { } problem && !Read(need, enabled))
            return (reading.Fault == TrackLocationFault.MissingSegment ? "Names " : "Off the track: ")
                + Named(reading, problem)
                + ". The binding becomes a problem when the object is enabled.";
        return null;
    }
}

public sealed class BindingProposal
{
    public const float LookupRadius = 25f;
    const double TieDistance = 0.1;
    public IReadOnlyList<TrackLocation> Candidates { get; }

    BindingProposal(IReadOnlyList<TrackLocation> candidates)
    {
        Candidates = candidates;
    }

    public static BindingProposal Find(IEnumerable<(TrackLocation Location, double Offset)> projections)
    {
        var nearby = projections.Where(item => item.Offset >= 0 && item.Offset <= LookupRadius).ToArray();
        if (nearby.Length == 0)
            return new BindingProposal(Array.Empty<TrackLocation>());
        var limit = nearby.Min(item => item.Offset) + TieDistance;
        return new BindingProposal(
            Array.AsReadOnly(
                nearby
                    .Where(item => item.Offset <= limit)
                    .Select(item => item.Location)
                    .OrderBy(at => at.Segment, StringComparer.Ordinal)
                    .ToArray()
            )
        );
    }
}

public interface ITrackBindingScene
{
    bool GraphAvailable { get; }
    IReadOnlyList<double> SegmentLengths(string segment);
    BindingProposal Propose(double[] mapPosition);
}
