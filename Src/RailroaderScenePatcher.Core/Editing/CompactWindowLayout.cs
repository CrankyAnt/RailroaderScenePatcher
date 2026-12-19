// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal static class CompactWindowLayout
{
    internal const float Width = 356;
    internal const float Row = 24,
        Spacing = 4,
        Rule = 14;
    internal const float MessageHeight = 112,
        PlacementBody = 196,
        PlacementCollapsedBody = 140,
        GripClearance = 12;
    internal const float CollapsedContent =
        6 * Row + PlacementCollapsedBody + MessageHeight + 2 * Rule + GripClearance + 10 * Spacing;
    internal const float OutlinerRow = 26;
    internal const int OutlinerRows = 6;
    internal const float ExpandedLeastContent =
        CollapsedContent + (PlacementBody - PlacementCollapsedBody) + OutlinerRows * OutlinerRow + Spacing;
    internal const int ContextLines = 3;

    internal static float WholeRows(float available, float row = OutlinerRow) =>
        Math.Max(row, (float)Math.Floor((available + 0.5f) / row) * row);

    internal static float SnappedOffset(
        float offset,
        float lastSnapped,
        float contentHeight,
        float shown,
        float row = OutlinerRow
    )
    {
        var rows = offset / row;
        var target =
            offset > lastSnapped + 0.5f ? Math.Ceiling(rows - 0.01f)
            : offset < lastSnapped - 0.5f ? Math.Floor(rows + 0.01f)
            : Math.Round(rows);
        return Math.Min(Math.Max(0, (float)target * row), Math.Max(0, contentHeight - shown));
    }

    internal static float ContextPadding(int lines, float lineHeight, float spacing) =>
        lines >= ContextLines ? 0 : (ContextLines - lines) * (lineHeight + spacing) - spacing;

    internal static int OutlinerRowsFor(float windowHeight, float defaultHeight, float scale)
    {
        var extra = (windowHeight - defaultHeight) / (OutlinerRow * (scale > 0 ? scale : 1));
        return OutlinerRows + Math.Max(0, (int)Math.Floor(extra + 0.01f));
    }

    internal static PanelPlacement.Area DefaultPlace(float width, float height, float screenWidth, float screenHeight)
    {
        width = Math.Min(width, screenWidth);
        height = Math.Min(height, screenHeight);
        return new PanelPlacement.Area
        {
            X = Math.Max(0, screenWidth - width),
            Y = Math.Max(0, screenHeight - height),
            Width = width,
            Height = height,
        };
    }

    internal static PanelPlacement.Area ToCanvas(PanelPlacement.Area pixels, float scale)
    {
        var s = scale > 0 ? scale : 1;
        return new PanelPlacement.Area
        {
            X = pixels.X / s,
            Y = pixels.Y / s,
            Width = pixels.Width / s,
            Height = pixels.Height / s,
        };
    }

    internal static PanelPlacement.Area RestoredFull(
        PanelPlacement.Area canvas,
        float scale,
        float minimumWidth,
        float minimumHeight,
        float screenWidth,
        float screenHeight
    )
    {
        var width = Math.Min(Math.Max(canvas.Width, minimumWidth) * scale, screenWidth);
        var height = Math.Min(Math.Max(canvas.Height, minimumHeight) * scale, screenHeight);
        return new PanelPlacement.Area
        {
            X = Math.Min(Math.Max(0, canvas.X * scale), Math.Max(0, screenWidth - width)),
            Y = Math.Min(Math.Max(0, canvas.Y * scale), Math.Max(0, screenHeight - height)),
            Width = width,
            Height = height,
        };
    }

    internal static PanelPlacement.Area Rescaled(
        PanelPlacement.Area pixels,
        float oldScale,
        float newScale,
        float leastWidth,
        float leastHeight,
        float screenWidth,
        float screenHeight
    )
    {
        var ratio = oldScale > 0 ? newScale / oldScale : 1;
        var width = Math.Min(Math.Max(pixels.Width * ratio, leastWidth), screenWidth);
        var height = Math.Min(Math.Max(pixels.Height * ratio, leastHeight), screenHeight);
        return new PanelPlacement.Area
        {
            X = Math.Min(Math.Max(0, pixels.X), Math.Max(0, screenWidth - width)),
            Y = Math.Min(Math.Max(0, pixels.Y), Math.Max(0, screenHeight - height)),
            Width = width,
            Height = height,
        };
    }

    internal static string LocationText(string[] fields, ReferenceStatus status, string empty = "None")
    {
        if (fields == null || fields.Length < 3 || fields.All(String.IsNullOrWhiteSpace))
            return empty;
        if (String.IsNullOrWhiteSpace(fields[0]) && String.IsNullOrWhiteSpace(fields[2]))
            return empty;
        var parsed = Double.TryParse(
            fields[2],
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out var distance
        );
        return ReferenceReadout.Location(
            fields[0],
            fields[1],
            parsed && !Double.IsNaN(distance) && !Double.IsInfinity(distance) ? (double?)distance : null,
            status
        );
    }

    internal static string FilterName(OutlinerFilter value) =>
        value == OutlinerFilter.Changed ? InventoryPresentationState.ChangedFilter
        : value == OutlinerFilter.Disabled ? InventoryPresentationState.DisabledFilter
        : value == OutlinerFilter.Problems ? InventoryPresentationState.ProblemsFilter
        : InventoryPresentationState.AllFilter;
}

internal sealed class FullWindowRecord
{
    string? saved;

    internal void Keep(string? record)
    {
        saved = record;
    }

    internal string? Rewrite(string current) => saved != null && current != saved ? saved : null;
}

internal sealed class AfterRelease
{
    const int Ticks = 2;
    int left;
    internal bool Pending => left > 0;

    internal void Request()
    {
        left = Ticks;
    }

    internal void Cancel()
    {
        left = 0;
    }

    internal bool Tick(bool buttonDown) => left > 0 && !buttonDown && --left == 0;
}

internal sealed class CompactWindowPlacement
{
    PanelPlacement.Area placed;
    float placedScale;
    internal PanelPlacement.Area? Dragged { get; private set; }

    internal void Placed(PanelPlacement.Area rect, float scale)
    {
        placed = rect;
        placedScale = scale;
        if (Dragged != null)
            Dragged = rect;
    }

    internal bool Observe(PanelPlacement.Area bounds, float scale, bool buttonDown)
    {
        if (buttonDown || scale != placedScale || bounds.Width <= 0 || bounds.Height <= 0)
            return false;
        if (
            Math.Abs(bounds.X - placed.X) <= 1
            && Math.Abs(bounds.Y - placed.Y) <= 1
            && Math.Abs(bounds.Width - placed.Width) <= 1
            && Math.Abs(bounds.Height - placed.Height) <= 1
        )
            return false;
        placed = bounds;
        Dragged = bounds;
        return true;
    }

    internal PanelPlacement.Area? AfterScaleChange(
        float scale,
        float leastWidth,
        float leastHeight,
        float screenWidth,
        float screenHeight
    )
    {
        if (Dragged == null)
            return null;
        Dragged = CompactWindowLayout.Rescaled(
            Dragged.Value,
            placedScale,
            scale,
            leastWidth,
            leastHeight,
            screenWidth,
            screenHeight
        );
        return Dragged;
    }

    internal void Forget()
    {
        Dragged = null;
    }
}
