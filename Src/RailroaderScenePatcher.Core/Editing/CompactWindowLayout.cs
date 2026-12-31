// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Globalization;
using System.Linq;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal static class CompactWindowLayout
{
    internal const float Width = 356;
    internal const float Row = 24,
        TabStrip = 30,
        Spacing = 4,
        Rule = 1;
    internal const float MessageHeight = 78,
        TabBodyMinimum = 24,
        TabBody = 146,
        GripClearance = 12;
    internal const float CollapsedContent =
        7 * Row + TabStrip + TabBody + MessageHeight + 2 * Rule + GripClearance + 10 * Spacing;
    internal const float OutlinerRow = 26;
    internal const int OutlinerRows = 6;
    internal const float ExpandedContent = CollapsedContent + OutlinerRows * OutlinerRow + Spacing;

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

    internal static PanelPlacement.Area FromCanvas(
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

    internal static PanelPlacement.Area Resized(
        PanelPlacement.Area current,
        float height,
        float screenWidth,
        float screenHeight
    )
    {
        var width = Math.Min(current.Width, screenWidth);
        height = Math.Min(height, screenHeight);
        var bottom = current.Y + current.Height;
        var y = bottom >= screenHeight * 0.5f ? bottom - height : current.Y;
        return new PanelPlacement.Area
        {
            X = Math.Min(Math.Max(0, current.X), Math.Max(0, screenWidth - width)),
            Y = Math.Min(Math.Max(0, y), Math.Max(0, screenHeight - height)),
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
    const int SettleTicks = 3;
    PanelPlacement.Area placed;
    float placedScale,
        expandedHeight,
        collapsedHeight;
    int settling;
    internal PanelPlacement.Area? Dragged { get; private set; }

    internal void Placed(PanelPlacement.Area rect, float scale)
    {
        placed = rect;
        placedScale = scale;
        if (Dragged != null)
            Dragged = rect;
    }

    internal float ChosenHeight(bool outlinerShown, float scale) =>
        (outlinerShown ? expandedHeight : collapsedHeight) * scale;

    internal bool Observe(PanelPlacement.Area bounds, float scale, bool buttonDown, bool outlinerShown)
    {
        if (buttonDown)
            settling = SettleTicks;
        else if (settling > 0)
            settling--;
        if (buttonDown || scale != placedScale || bounds.Width <= 0 || bounds.Height <= 0)
            return false;
        if (
            Math.Abs(bounds.X - placed.X) <= 1
            && Math.Abs(bounds.Y - placed.Y) <= 1
            && Math.Abs(bounds.Width - placed.Width) <= 1
            && Math.Abs(bounds.Height - placed.Height) <= 1
        )
            return false;
        var resized = Math.Abs(bounds.Height - placed.Height) > 1;
        placed = bounds;
        if (settling == 0)
        {
            if (Dragged != null)
                Dragged = bounds;
            return false;
        }
        Dragged = bounds;
        if (resized && outlinerShown)
            expandedHeight = bounds.Height / scale;
        else if (resized)
            collapsedHeight = bounds.Height / scale;
        return true;
    }

    internal string Stored()
    {
        var place = CompactWindowLayout.ToCanvas(placed, placedScale);
        var values = new[] { place.X, place.Y, place.Width, place.Height, expandedHeight, collapsedHeight };
        return String.Join(" ", values.Select(value => value.ToString("R", CultureInfo.InvariantCulture)));
    }

    internal void Restore(
        string? stored,
        float scale,
        bool outlinerShown,
        float leastWidth,
        float leastHeight,
        float screenWidth,
        float screenHeight
    )
    {
        var values = (stored ?? "")
            .Split(' ')
            .Select(text =>
                Single.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                    ? value
                    : Single.NaN
            )
            .ToArray();
        if (
            values.Length != 6
            || values.Any(value => Single.IsNaN(value) || Single.IsInfinity(value))
            || values[2] <= 0
            || values[3] <= 0
            || values[4] < 0
            || values[5] < 0
        )
            return;
        (expandedHeight, collapsedHeight) = (values[4], values[5]);
        var place = CompactWindowLayout.FromCanvas(
            new PanelPlacement.Area
            {
                X = values[0],
                Y = values[1],
                Width = values[2],
                Height = values[3],
            },
            scale,
            leastWidth / scale,
            0,
            screenWidth,
            screenHeight
        );
        Dragged = CompactWindowLayout.Resized(
            place,
            Math.Max(leastHeight, ChosenHeight(outlinerShown, scale)),
            screenWidth,
            screenHeight
        );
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
        expandedHeight = collapsedHeight = 0;
    }
}
