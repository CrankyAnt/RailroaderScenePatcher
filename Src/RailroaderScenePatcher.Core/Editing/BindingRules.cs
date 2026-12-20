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

    public static BindingNeed OfModObject(BindingNeed need) =>
        need == BindingNeed.Optional ? BindingNeed.Required : need;

    public static BindingNeed NeedAt(BindingNeed need, string path) =>
        ModObjects.Within(path) ? OfModObject(need) : need;

    public static bool Listed(string? markerType, bool nativeMapObject, bool builderPhoto) =>
        markerType != "Signal" && !nativeMapObject && !builderPhoto;

    public static IReadOnlyList<string> Problems(
        bool enabled,
        IEnumerable<string> all,
        IEnumerable<string> readAnyway
    ) => (enabled ? all ?? Enumerable.Empty<string>() : readAnyway ?? Enumerable.Empty<string>()).ToArray();

    static bool Empty(string segment) => String.IsNullOrWhiteSpace(segment);

    static bool Read(BindingNeed need, bool enabled) =>
        need == BindingNeed.ReadAnyway || (enabled && need != BindingNeed.Never);

    public static string? Problem(BindingNeed need, bool enabled, string role, string segment, bool? resolves)
    {
        if (!Read(need, enabled))
            return null;
        var anyway =
            need == BindingNeed.ReadAnyway ? ". A new-game setup reads this marker even when it is inactive" : "";
        if (Empty(segment))
            return need == BindingNeed.Optional ? null : role + " has no segment in its track binding" + anyway;
        return resolves == false
            ? role
                + " has a broken binding: "
                + ReferenceReadout.Id(ReferenceKind.Segment, segment, ReferenceStatus.Missing)
                + anyway
            : null;
    }

    public static InspectionProblem? MarkerProblem(BindingNeed need, bool enabled, string segment, bool? resolves)
    {
        var text = Problem(need, enabled, "Marker", segment, resolves);
        return text == null
            ? null
            : new InspectionProblem(text, InspectionProblemKind.MarkerBinding, need == BindingNeed.ReadAnyway);
    }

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

    public static string? Note(BindingNeed need, bool enabled, string segment, bool? resolves, bool followsGroup)
    {
        if (need == BindingNeed.Never)
            return null;
        if (Empty(segment))
        {
            if (need == BindingNeed.Optional)
                return "Empty. This type of object can work without a track binding"
                    + (followsGroup ? ". It won't follow its track group while unbound" : "");
            return enabled || need == BindingNeed.ReadAnyway
                ? null
                : "Empty. This object needs a track binding when enabled";
        }
        if (resolves == false && !Read(need, enabled))
            return "Names "
                + ReferenceReadout.Id(ReferenceKind.Segment, segment, ReferenceStatus.Missing)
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
    bool SegmentReaches(string segment, double distance);
    BindingProposal Propose(double[] mapPosition);
}
