// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing;

internal enum TrackLocationFault
{
    None,
    InvalidEnd,
    MissingSegment,
    AmbiguousSegment,
    OutsideSegment,
}

internal enum TrackMargin
{
    File,
    Game,
}

internal static class TrackLocationRule
{
    const double FileMargin = TrackLocation.DistanceTolerance,
        Rounding = 1e-9;
    const float GameMargin = 0.0001f;

    internal static bool ReachesStart(double distance) => distance >= -FileMargin - Rounding;

    internal static bool ReachesEnd(double distance, double length) => distance <= length + FileMargin + Rounding;

    internal static TrackLocationFault Fault(
        TrackLocation location,
        IReadOnlyList<double>? lengths,
        TrackMargin margin
    ) =>
        location.End != "a" && location.End != "b" ? TrackLocationFault.InvalidEnd
        : lengths == null || lengths.Count == 0 ? TrackLocationFault.MissingSegment
        : lengths.Count > 1 ? TrackLocationFault.AmbiguousSegment
        : Within(location.Distance, lengths[0], margin) ? TrackLocationFault.None
        : TrackLocationFault.OutsideSegment;

    static bool Within(double distance, double length, TrackMargin margin) =>
        margin == TrackMargin.File
            ? ReachesStart(distance) && ReachesEnd(distance, length)
            : (float)distance >= -GameMargin && (float)distance <= (float)length + GameMargin;

    internal static string? Problem(TrackLocation location, IReadOnlyList<double>? lengths)
    {
        var fault = Fault(location, lengths, TrackMargin.File);
        return fault == TrackLocationFault.None ? null : Describe(location, fault, lengths);
    }

    internal static string Describe(TrackLocation location, TrackLocationFault fault, IReadOnlyList<double>? lengths) =>
        fault switch
        {
            TrackLocationFault.InvalidEnd => "Track location end must be \"a\" or \"b\"",
            TrackLocationFault.MissingSegment => "Track segment " + location.Segment + " is missing",
            TrackLocationFault.AmbiguousSegment => "Track segment " + location.Segment + " is ambiguous",
            _ => "Distance "
                + DisplayText.Number(location.Distance)
                + " m lies outside segment "
                + location.Segment
                + " ("
                + DisplayText.Number(lengths?[0] ?? 0)
                + " m)",
        };

    internal static TrackLocation InGame(TrackLocation location, IReadOnlyList<double>? lengths)
    {
        if (lengths == null || Fault(location, lengths, TrackMargin.File) != TrackLocationFault.None)
            return location;
        var distance = Math.Max(0, Math.Min(lengths[0], location.Distance));
        return distance == location.Distance ? location : new TrackLocation(location.Segment, location.End, distance);
    }

    internal static TrackPose Pose(ITrackPoseScene tracks, FollowAnchor anchor)
    {
        if (anchor.Node is { } node)
            return tracks.HasNode(node)
                ? tracks.TrackPose(anchor)
                : throw OffTrack("Track " + anchor.Display + " refers to a missing track node");
        var location = anchor.Location
            ?? throw new InvalidOperationException("Track " + anchor.Display + " has no track location");
        var lengths = tracks.SegmentLengths(location.Segment);
        if (Problem(location, lengths) is { } problem)
            throw OffTrack(problem);
        var inGame = InGame(location, lengths);
        return tracks.TrackPose(ReferenceEquals(inGame, location) ? anchor : FollowAnchor.At(inGame));
    }

    static InvalidPatchDefinitionException OffTrack(string problem) =>
        new InvalidPatchDefinitionException(problem, RefusalCode.FollowAnchor);
}
