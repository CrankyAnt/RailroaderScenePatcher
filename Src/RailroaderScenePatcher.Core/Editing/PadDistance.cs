// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

public interface ISegmentGeometry
{
    IReadOnlyList<double> SegmentLengths(string segment);
    double DistanceFromA(string segment, double[] position);
}

public static class PadDistance
{
    const int Decimals = 3;

    public static double? Length(ISegmentGeometry geometry, string? segment)
    {
        if (segment is not { } id || String.IsNullOrWhiteSpace(id))
            return null;
        var lengths = geometry.SegmentLengths(id.Trim()) ?? Array.Empty<double>();
        return lengths.Count == 1 ? lengths[0] : null;
    }

    public static double RequiredLength(ISegmentGeometry geometry, string segment) =>
        Length(geometry, segment) ?? throw new InvalidOperationException(Missing(geometry, segment));

    public static bool Same(TrackLocation? a, TrackLocation? b) => TrackLocation.Same(a, b);

    public static TrackLocation FromEndA(TrackLocation location, double length) =>
        location.End != "b"
            ? location
            : new TrackLocation(location.Segment, "a", Rounded(length - location.Distance, length));

    static double Rounded(double fromA, double length)
    {
        var rounded = Math.Round(fromA, Decimals);
        return TrackLocationRule.ReachesEnd(fromA, length) && !TrackLocationRule.ReachesEnd(rounded, length)
            ? Math.Round(length, Decimals)
            : rounded;
    }

    public static TrackLocation Along(string segment, double fromA, double length) =>
        new TrackLocation(segment, "a", Math.Round(Math.Max(0, Math.Min(length, fromA)), Decimals));

    public static TrackLocation At(ISegmentGeometry geometry, string segment, double[] position)
    {
        var length = RequiredLength(geometry, segment);
        return Along(segment.Trim(), geometry.DistanceFromA(segment.Trim(), position), length);
    }

    public static string CannotBuild(TrackLocation location, double? padLength) =>
        "The game can't build "
        + (padLength == null ? "the pad" : "this " + DisplayText.Number(padLength.Value) + " m pad")
        + " at "
        + location.Display
        + ". This can happen when the pad extends onto a short neighboring segment. Move the pad along the track";

    public static TrackLocation? Start(ISegmentGeometry geometry, string? segment, TrackLocation? entered)
    {
        if (segment == null || Length(geometry, segment) is not double length)
            return null;
        var id = segment.Trim();
        if (
            entered != null
            && entered.Segment == id
            && TrackLocationRule.Fault(entered, new[] { length }, TrackMargin.File) == TrackLocationFault.None
        )
            return entered;
        return new TrackLocation(id, "a", length / 2);
    }

    static string Missing(ISegmentGeometry geometry, string? segment)
    {
        var id = (segment ?? "").Trim();
        var count = id.Length == 0 ? 0 : (geometry.SegmentLengths(id) ?? Array.Empty<double>()).Count;
        return count == 0 ? "Segment " + id + " is missing" : "Segment " + id + " is ambiguous";
    }
}

internal static class PadBindingWindow
{
    internal const string PadGizmoDragging = "Release to bind the pad here. Press Escape to keep its current binding.";
    internal const string PadStoredFromEndA = "The patcher stores the pad's distance from End A.";
    internal const string SegmentLengthTip =
        "This is the length of the segment you entered. Measure from the end you chose. You can enter any distance from 0 to the full segment length.";

    internal static string PadPlacement(string action) =>
        action
        + " moved only the pad object. To move the pad geometry, change the pad's track binding on the Connections tab.";

    internal static (string? Text, StatusTone Tone) Completion(bool padPlacement, string action, string? result) =>
        padPlacement ? (PadPlacement(action), StatusTone.Plain) : (result, StatusTone.Good);

    internal static string PadGizmoState(bool dragging) =>
        dragging ? PadGizmoDragging : "Drag the gizmo to move the pad along the track.";

    internal static bool ShowsPadGizmo(bool pad, bool connections, bool editable, bool choicePending, bool guided) =>
        pad && connections && editable && !choicePending && !guided;

    internal static bool PadGizmoBlocks(bool handleUnderPointer, bool dragging, bool fieldEdited) =>
        handleUnderPointer || dragging || fieldEdited;

    internal static bool ReleasePad(
        string[] fields,
        string[]? before,
        TrackLocation start,
        TrackLocation? released,
        Action bind
    )
    {
        if (
            released == null
            || PadDistance.Same(released, start)
            || !EnteredEditValues.FillTrackLocation(fields, released)
        )
        {
            if (before != null)
                Array.Copy(before, fields, fields.Length);
            return false;
        }
        bind();
        return true;
    }

    internal static string? SegmentLength(string? segment, double? length) =>
        String.IsNullOrWhiteSpace(segment) ? null
        : length == null ? "Segment not found"
        : "Segment length " + DisplayText.Number(length.Value) + " m";

    internal static string? MarkedEnds(bool fieldEdited, bool dragging, string? segment)
    {
        var marked = segment?.Trim();
        return (fieldEdited || dragging) && marked is { Length: > 0 } ? marked : null;
    }

    internal static string EndMark(string? end, string segment) =>
        "End "
        + (end ?? "").ToUpperInvariant()
        + " of "
        + ReferenceReadout.Id(ReferenceKind.Segment, segment, ReferenceStatus.Observed);

    static bool IsPadEndBOnSegment(string? end, double distance, double length) =>
        end == "b"
        && TrackLocationRule.Fault(new TrackLocation("", end, distance), new[] { length }, TrackMargin.File)
            == TrackLocationFault.None;

    internal static string PadEndNote(IReadOnlyList<string>? fields, double? length)
    {
        var end = (fields?.Count > 1 ? fields[1] : null)?.Trim().ToLowerInvariant();
        if (
            fields == null
            || fields.Count < 3
            || length is not double full
            || !EnteredEditValues.TryParseNumber((fields[2] ?? "").Trim(), out var distance)
            || !IsPadEndBOnSegment(end, distance, full)
        )
            return PadStoredFromEndA;
        return "The patcher stores the same location as "
            + DisplayText.Number(PadDistance.FromEndA(new TrackLocation("", "b", distance), full).Distance)
            + " m from End A.";
    }

    internal static TrackLocation StoredBinding(TrackLocation entered, bool pad, double? length) =>
        pad && length is double full && IsPadEndBOnSegment(entered.End, entered.Distance, full)
            ? PadDistance.FromEndA(entered, full)
            : entered;

    internal static bool DefaultEnd(string[]? fields)
    {
        if (
            fields == null
            || fields.Length < 3
            || String.IsNullOrWhiteSpace(fields[0])
            || !String.IsNullOrWhiteSpace(fields[1])
        )
            return false;
        fields[1] = "a";
        return true;
    }
}
