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

    static bool Empty(string segment) => String.IsNullOrWhiteSpace(segment);

    static bool Read(BindingNeed need, bool enabled) =>
        need == BindingNeed.ReadAnyway || (enabled && need != BindingNeed.Never);

    static TrackLocationFault Fault(TrackLocation location, IReadOnlyList<double>? lengths, bool setByFile) =>
        lengths == null
            ? TrackLocationFault.None
            : TrackLocationRule.Fault(location, lengths, setByFile ? TrackMargin.File : TrackMargin.Game);

    public static bool OffTrack(TrackLocation? location, IReadOnlyList<double>? lengths, bool setByFile) =>
        location != null && !Empty(location.Segment) && Fault(location, lengths, setByFile) != TrackLocationFault.None;

    static string Named(TrackLocation location, TrackLocationFault fault, IReadOnlyList<double>? lengths) =>
        fault == TrackLocationFault.MissingSegment
            ? ReferenceReadout.Id(ReferenceKind.Segment, location.Segment, ReferenceStatus.Missing)
            : "the " + LowerFirst(TrackLocationRule.Describe(location, fault, lengths));

    static string LowerFirst(string text) => Char.ToLowerInvariant(text[0]) + text.Substring(1);

    public static string? Problem(
        BindingNeed need,
        bool enabled,
        string role,
        TrackLocation location,
        IReadOnlyList<double>? lengths,
        bool setByFile
    )
    {
        if (!Read(need, enabled))
            return null;
        var anyway =
            need == BindingNeed.ReadAnyway ? ". A new-game setup reads this marker even when it is inactive" : "";
        if (Empty(location.Segment))
            return need == BindingNeed.Optional ? null : role + " has no segment in its track binding" + anyway;
        var fault = Fault(location, lengths, setByFile);
        return fault == TrackLocationFault.None
            ? null
            : role + " has a broken binding: " + Named(location, fault, lengths) + anyway;
    }

    public static InspectionProblem? MarkerProblem(
        BindingNeed need,
        bool enabled,
        TrackLocation location,
        IReadOnlyList<double>? lengths,
        bool setByFile
    ) =>
        Problem(need, enabled, "Marker", location, lengths, setByFile) is { } text
            ? new InspectionProblem(
                text,
                Empty(location.Segment) || Fault(location, lengths, setByFile) == TrackLocationFault.MissingSegment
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
        Read(need, enabled) && !Empty(segment) && resolves == null
            ? role + ": the patcher couldn't verify the track binding. Reason: " + graphError
            : null;

    public static string? Note(
        BindingNeed need,
        bool enabled,
        TrackLocation location,
        IReadOnlyList<double>? lengths,
        bool setByFile,
        bool followsGroup
    )
    {
        if (need == BindingNeed.Never)
            return null;
        if (Empty(location.Segment))
        {
            if (need == BindingNeed.Optional)
                return "Empty. This type of object can work without a track binding"
                    + (followsGroup ? ". It won't follow its track group while unbound" : "");
            return enabled || need == BindingNeed.ReadAnyway
                ? null
                : "Empty. This object needs a track binding when enabled";
        }
        var fault = Fault(location, lengths, setByFile);
        if (fault != TrackLocationFault.None && !Read(need, enabled))
            return (fault == TrackLocationFault.MissingSegment ? "Names " : "Off the track: ")
                + Named(location, fault, lengths)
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
