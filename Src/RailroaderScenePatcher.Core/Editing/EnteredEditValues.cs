// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

public enum FieldKind
{
    Plain,
    Number,
    Segment,
    TrackEnd,
    Distance,
    GameField,
    GameNumber,
}

internal readonly struct ValueColumn(string label, FieldKind kind = FieldKind.Plain)
{
    internal string Label => label;
    internal FieldKind Kind => kind;
}

public static class EnteredEditValues
{
    internal static readonly string[] PlacementGroups =  { "Position", "Rotation" },
        PlacementUnits =  { "m", "deg" },
        Axes =  { "X", "Y", "Z" },
        MapAxes =  { "X", "Z" };
    internal static readonly ValueColumn[] AxisColumns = Columns(Axes),
        TrackLocationColumns =
        {
            new("Segment", FieldKind.Segment),
            new("End", FieldKind.TrackEnd),
            new("Distance", FieldKind.Distance),
        };
    internal const string GroupCenterCaption = "Group center",
        PivotPosition = "Pivot position";
    internal const string GroupCenterTip =
        "The center of the parts that move with the group, in map coordinates. The Changes tab shows the group's "
        + "pivot position as recorded in the scene patch file. That's the position of the group's top object.";
    internal static readonly int[] BindingIds = { 0 };
    internal const string ListSeparator = ", ";
    static readonly string[] ListSeparators = { ListSeparator };
    internal const string SamePlacement = "The fields already show the object's current placement.",
        SameBinding = "The fields already show the marker's current binding.",
        AlreadyDetached = "The marker is already detached.",
        SameLocation = "The fields already show the marker's current track location.",
        SameActivity = "The object already has the selected enabled or disabled state.";

    internal static bool IsDraft(string[]? fields, string[]? observed, string[]? submitted) =>
        fields != null && observed != null && !ReferenceEquals(fields, submitted) && !fields.SequenceEqual(observed);

    internal static bool MayFollowGroupMiddle(
        string[]? fields,
        string[]? observed,
        bool editing,
        bool gizmo,
        bool guided,
        bool pending
    ) =>
        fields != null
        && observed != null
        && !editing
        && !gizmo
        && !guided
        && !pending
        && !IsDraft(fields, observed, null);

    internal static bool CarriesGroupPiece(bool sameObject, bool keptCurrent) => sameObject && !keptCurrent;

    public static Placement? Placement(
        string[]? entered,
        double[]? own,
        IReadOnlyList<double>? ownRotation,
        Func<double, double, double, double[]>? rotationFromEuler
    )
    {
        if (
            entered == null
            || entered.Length != 6
            || own == null
            || own.Length != 6
            || ownRotation == null
            || ownRotation.Count != 4
            || rotationFromEuler == null
        )
            return null;
        var values = new double[6];
        for (var i = 0; i < 6; i++)
            if (!Finite(own[i]) || !Entered(entered[i], own[i], out values[i]) || !Finite(values[i]))
                return null;
        if (ownRotation.Any(v => !Finite(v)))
            return null;
        var turned = values[3] != own[3] || values[4] != own[4] || values[5] != own[5];
        var rotation = turned ? rotationFromEuler(values[3], values[4], values[5]) : ownRotation.ToArray();
        if (rotation == null || rotation.Length != 4 || rotation.Any(v => !Finite(v)))
            return null;
        return new Placement(new[] { values[0], values[1], values[2] }, rotation);
    }

    public static TrackLocation? TrackLocation(IReadOnlyList<string>? fields)
    {
        if (fields == null || fields.Count != 3 || String.IsNullOrWhiteSpace(fields[0]) || fields[1] == null)
            return null;
        var end = fields[1].Trim().ToLowerInvariant();
        if ((end != "a" && end != "b") || !TryParseNumber(fields[2], out var distance) || !Finite(distance))
            return null;
        return new TrackLocation(fields[0].Trim(), end, distance);
    }

    internal static bool FillTrackLocation(string[]? fields, TrackLocation? location)
    {
        if (fields == null || fields.Length != 3 || location == null || !Finite(location.Distance))
            return false;
        var parsed = TrackLocation(new[] { location.Segment, location.End, DisplayText.Number(location.Distance) });
        if (parsed == null)
            return false;
        fields[0] = parsed.Segment;
        fields[1] = parsed.End;
        fields[2] = DisplayText.Number(parsed.Distance);
        return true;
    }

    public static bool TryParseNumber(string? text, out double value) =>
        Double.TryParse(text, NumberStyles.Float, NumberFormatInfo.CurrentInfo, out value);

    public static bool Entered(string? text, double own, out double value, double? shown = null)
    {
        var entered = (text ?? "").Trim();
        if (entered == DisplayText.Number(shown ?? own))
        {
            value = own;
            return true;
        }
        return TryParseNumber(entered, out value);
    }

    internal static string? Shown(FieldKind kind, string? value) =>
        kind == FieldKind.TrackEnd ? (value ?? "").ToLowerInvariant()
        : kind == FieldKind.GameField && String.IsNullOrEmpty(value) ? "none"
        : kind is FieldKind.Number or FieldKind.Distance or FieldKind.GameNumber ? ShownNumbers(value)
        : value;

    static string ShownNumbers(string? recorded)
    {
        var numbers = (recorded ?? "")
            .Split(ListSeparators, StringSplitOptions.None)
            .Select(part => DisplayText.TryParseInvariant(part, out var number) ? DisplayText.Number(number) : part)
            .ToArray();
        return numbers.Length == Axes.Length
            ? RunningLine(Axes, numbers, PlacementUnits[0])
            : String.Join(ListSeparator, numbers);
    }

    internal static bool SameFields(IReadOnlyList<string>? entered, IReadOnlyList<string>? current, params int[]? exact)
    {
        if (entered == null || current == null || entered.Count != current.Count)
            return false;
        for (var i = 0; i < entered.Count; i++)
        {
            string a = (entered[i] ?? "").Trim(),
                b = (current[i] ?? "").Trim();
            if (exact != null && Array.IndexOf(exact, i) >= 0)
            {
                if (!String.Equals(a, b, StringComparison.Ordinal))
                    return false;
                continue;
            }
            if (TryParseNumber(a, out var x) && TryParseNumber(b, out var y))
            {
                if (x != y)
                    return false;
            }
            else if (!String.Equals(a, b, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    internal static string? FieldReason(
        string? block,
        IReadOnlyList<string>? entered,
        IReadOnlyList<string>? current,
        string? same,
        params int[]? exact
    ) => block ?? (SameFields(entered, current, exact) ? same : null);

    internal static (string? Apply, string? Read) NumericActionReasons(string? block, string? fieldReason) =>
        (block ?? fieldReason, block);

    internal static string StarterAction(string? segment, string? end, double distance) =>
        TrackAction("Track location to ", segment, end, distance);

    internal static string BindingAction(string? segment, string? end, double distance) =>
        TrackAction("Track binding to ", segment, end, distance);

    static string TrackAction(string prefix, string? segment, string? end, double distance) =>
        prefix + segment + " / " + (end ?? "").ToLowerInvariant() + " / " + DisplayText.Number(distance);

    internal static string PositionCaption(bool groupCenter) => groupCenter ? GroupCenterCaption : PlacementGroups[0];

    internal static string PositionCaption(PositionName position) =>
        position == PositionName.Pivot ? PivotPosition : PlacementGroups[0];

    internal static string GroupCaption(string caption, string? unit, bool editable) =>
        editable && unit != null ? caption + " (" + unit + ")" : caption;

    internal static bool HasBoxLabels(IReadOnlyList<string> labels) => labels.Count > 1;

    internal static ValueColumn[] Columns(params string[] labels) =>
        labels.Select(label => new ValueColumn(label)).ToArray();

    internal static float FieldWeight(FieldKind kind) =>
        kind == FieldKind.Segment ? 2f
        : kind == FieldKind.TrackEnd ? 0.5f
        : kind == FieldKind.Distance ? 1.5f
        : 1f;

    internal static string RunningLine(IReadOnlyList<string> labels, IReadOnlyList<string> values, string? unit) =>
        String.Join(
            "  ",
            labels.Select(
                (label, i) =>
                    (HasBoxLabels(labels) ? label + " " : "")
                    + (i < values.Count && !String.IsNullOrWhiteSpace(values[i]) ? values[i].Trim() : "-")
            )
        ) + (unit == null ? "" : " (" + unit + ")");

    internal static string PositionLine(IEnumerable<double> position) =>
        RunningLine(Axes, position.Select(DisplayText.Number).ToArray(), PlacementUnits[0]);

    internal static string MapPositionLine(double x, double z) =>
        RunningLine(MapAxes, new[] { DisplayText.Number(x), DisplayText.Number(z) }, null);

    static bool Finite(double value) => !Double.IsNaN(value) && !Double.IsInfinity(value);
}
