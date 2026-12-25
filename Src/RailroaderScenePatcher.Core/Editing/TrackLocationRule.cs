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

public enum TrackMargin
{
    File,
    Game,
}

public sealed class TrackReading
{
    readonly IReadOnlyList<double>? lengths;

    public TrackReading(TrackLocation location, IReadOnlyList<double>? lengths, TrackMargin margin)
    {
        Location = location ?? throw new ArgumentNullException(nameof(location));
        this.lengths = lengths;
        Fault = lengths == null ? TrackLocationFault.None : TrackLocationRule.Fault(location, lengths, margin);
    }

    public TrackLocation Location { get; }
    internal TrackLocationFault Fault { get; }
    public bool Bound => !String.IsNullOrWhiteSpace(Location.Segment);
    public bool OffTrack => Bound && Fault != TrackLocationFault.None;

    internal string? Problem =>
        OffTrack && lengths != null ? TrackLocationRule.Describe(Location, Fault, lengths) : null;

    internal TrackLocation InGame => lengths == null ? Location : TrackLocationRule.InGame(Location, lengths);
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
        IReadOnlyList<double> lengths,
        TrackMargin margin
    ) =>
        location.End != "a" && location.End != "b" ? TrackLocationFault.InvalidEnd
        : lengths.Count == 0 ? TrackLocationFault.MissingSegment
        : lengths.Count > 1 ? TrackLocationFault.AmbiguousSegment
        : Within(location.Distance, lengths[0], margin) ? TrackLocationFault.None
        : TrackLocationFault.OutsideSegment;

    static bool Within(double distance, double length, TrackMargin margin) =>
        margin == TrackMargin.File
            ? ReachesStart(distance) && ReachesEnd(distance, length)
            : (float)distance >= -GameMargin && (float)distance <= (float)length + GameMargin;

    internal static string? Problem(TrackLocation location, IReadOnlyList<double> lengths)
    {
        var fault = Fault(location, lengths, TrackMargin.File);
        return fault == TrackLocationFault.None ? null : Describe(location, fault, lengths);
    }

    internal static string Describe(TrackLocation location, TrackLocationFault fault, IReadOnlyList<double> lengths) =>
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
                + DisplayText.Number(lengths[0])
                + " m)",
        };

    internal static TrackLocation InGame(TrackLocation location, IReadOnlyList<double> lengths)
    {
        if (Fault(location, lengths, TrackMargin.File) != TrackLocationFault.None)
            return location;
        var distance = Math.Max(0, Math.Min(lengths[0], location.Distance));
        return distance == location.Distance ? location : new TrackLocation(location.Segment, location.End, distance);
    }

    internal static string? Problem(ITrackPoseScene tracks, FollowAnchor anchor) =>
        anchor.Location is { } location ? Problem(location, tracks.SegmentLengths(location.Segment))
        : anchor.Node is { } node && !tracks.HasNode(node)
            ? "Track " + anchor.Display + " refers to a missing track node"
        : null;

    internal static TrackPose Pose(ITrackPoseScene tracks, FollowAnchor anchor)
    {
        if (Problem(tracks, anchor) is { } problem)
            throw new InvalidPatchDefinitionException(problem, RefusalCode.FollowAnchor);
        if (anchor.Location is not { } location)
            return tracks.TrackPose(anchor);
        var inGame = InGame(location, tracks.SegmentLengths(location.Segment));
        return tracks.TrackPose(ReferenceEquals(inGame, location) ? anchor : FollowAnchor.At(inGame));
    }
}
