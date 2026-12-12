// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal static class CompactRail {
    internal const float Width = 356;
    internal const float Row = 24, Spacing = 4, Rule = 14;
    internal const float MessageHeight = 112, PlacementBody = 196, PlacementCollapsedBody = 140, GripClearance = 12;
    internal const float CollapsedContent = 6 * Row + PlacementCollapsedBody + MessageHeight + 2 * Rule + GripClearance + 10 * Spacing;
    internal const float OutlinerRow = 26;
    internal const int OutlinerRows = 6;
    internal const float ExpandedLeastContent = CollapsedContent + (PlacementBody - PlacementCollapsedBody) + OutlinerRows * OutlinerRow + Spacing;
    internal const int ContextLines = 3;

    internal static float WholeRows(float available, float row = OutlinerRow) =>
        Math.Max(row, (float)Math.Floor((available + 0.5f) / row) * row);

    internal static float SnappedOffset(float offset, float lastSnapped, float contentHeight, float shown, float row = OutlinerRow) {
        var rows = offset / row;
        var target = offset > lastSnapped + 0.5f ? Math.Ceiling(rows - 0.01f)
            : offset < lastSnapped - 0.5f ? Math.Floor(rows + 0.01f)
            : Math.Round(rows);
        return Math.Min(Math.Max(0, (float)target * row), Math.Max(0, contentHeight - shown));
    }

    internal static float ContextPadding(int lines, float lineHeight, float spacing) =>
        lines >= ContextLines ? 0 : (ContextLines - lines) * (lineHeight + spacing) - spacing;

    internal static int OutlinerRowsFor(float windowHeight, float defaultHeight, float scale) {
        var extra = (windowHeight - defaultHeight) / (OutlinerRow * (scale > 0 ? scale : 1));
        return OutlinerRows + Math.Max(0, (int)Math.Floor(extra + 0.01f));
    }

    internal static PanelPlacement.Area DefaultPlace(float width, float height, float screenWidth, float screenHeight) {
        width = Math.Min(width, screenWidth); height = Math.Min(height, screenHeight);
        return new PanelPlacement.Area { X = Math.Max(0, screenWidth - width), Y = Math.Max(0, screenHeight - height), Width = width, Height = height };
    }

    internal static PanelPlacement.Area ToCanvas(PanelPlacement.Area pixels, float scale) {
        var s = scale > 0 ? scale : 1;
        return new PanelPlacement.Area { X = pixels.X / s, Y = pixels.Y / s, Width = pixels.Width / s, Height = pixels.Height / s };
    }

    internal static PanelPlacement.Area RestoredFull(PanelPlacement.Area canvas, float scale, float minimumWidth, float minimumHeight, float screenWidth, float screenHeight) {
        var width = Math.Min(Math.Max(canvas.Width, minimumWidth) * scale, screenWidth);
        var height = Math.Min(Math.Max(canvas.Height, minimumHeight) * scale, screenHeight);
        return new PanelPlacement.Area {
            X = Math.Min(Math.Max(0, canvas.X * scale), Math.Max(0, screenWidth - width)),
            Y = Math.Min(Math.Max(0, canvas.Y * scale), Math.Max(0, screenHeight - height)),
            Width = width, Height = height };
    }

    internal static PanelPlacement.Area Rescaled(PanelPlacement.Area pixels, float oldScale, float newScale, float leastWidth, float leastHeight, float screenWidth, float screenHeight) {
        var ratio = oldScale > 0 ? newScale / oldScale : 1;
        var width = Math.Min(Math.Max(pixels.Width * ratio, leastWidth), screenWidth);
        var height = Math.Min(Math.Max(pixels.Height * ratio, leastHeight), screenHeight);
        return new PanelPlacement.Area {
            X = Math.Min(Math.Max(0, pixels.X), Math.Max(0, screenWidth - width)),
            Y = Math.Min(Math.Max(0, pixels.Y), Math.Max(0, screenHeight - height)),
            Width = width, Height = height };
    }

    internal static string LocationText(string[] fields, ReferenceStatus status, string empty = "None") {
        if (fields == null || fields.Length < 3 || fields.All(String.IsNullOrWhiteSpace)) return empty;
        if (String.IsNullOrWhiteSpace(fields[0]) && String.IsNullOrWhiteSpace(fields[2])) return empty;
        var parsed = Double.TryParse(fields[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var distance);
        return ReferenceReadout.Location(fields[0], fields[1], parsed && !Double.IsNaN(distance) && !Double.IsInfinity(distance) ? (double?)distance : null, status);
    }

    internal static string FilterName(OutlinerFilter value) =>
        value == OutlinerFilter.Changed ? InventoryPresentationState.ChangedFilter
        : value == OutlinerFilter.Disabled ? InventoryPresentationState.DisabledFilter
        : value == OutlinerFilter.Problems ? InventoryPresentationState.ProblemsFilter
        : InventoryPresentationState.AllFilter;
}

internal sealed class FullWindowRecord {
    string? saved;
    internal void Keep(string? record) { saved = record; }
    internal string? Rewrite(string current) => saved != null && current != saved ? saved : null;
}

internal sealed class AfterRelease {
    const int Ticks = 2;
    int left;
    internal bool Pending => left > 0;
    internal void Request() { left = Ticks; }
    internal void Cancel() { left = 0; }
    internal bool Tick(bool buttonDown) => left > 0 && !buttonDown && --left == 0;
}

internal sealed class RailPlacement {
    PanelPlacement.Area placed;
    float placedScale;
    internal PanelPlacement.Area? Dragged { get; private set; }
    internal void Placed(PanelPlacement.Area rect, float scale) {
        placed = rect; placedScale = scale;
        if (Dragged != null) Dragged = rect;
    }
    internal bool Observe(PanelPlacement.Area bounds, float scale, bool buttonDown) {
        if (buttonDown || scale != placedScale || bounds.Width <= 0 || bounds.Height <= 0) return false;
        if (Math.Abs(bounds.X - placed.X) <= 1 && Math.Abs(bounds.Y - placed.Y) <= 1 && Math.Abs(bounds.Width - placed.Width) <= 1 && Math.Abs(bounds.Height - placed.Height) <= 1) return false;
        placed = bounds; Dragged = bounds;
        return true;
    }
    internal PanelPlacement.Area? AfterScaleChange(float scale, float leastWidth, float leastHeight, float screenWidth, float screenHeight) {
        if (Dragged == null) return null;
        Dragged = CompactRail.Rescaled(Dragged.Value, placedScale, scale, leastWidth, leastHeight, screenWidth, screenHeight);
        return Dragged;
    }
    internal void Forget() { Dragged = null; }
}

internal static class PanelPlacement {
    internal const float FallbackBelow = 600;
    internal const float HelpWidth = 610;
    internal const float HelpMargin = 8;

    internal struct Area {
        internal float X, Y, Width, Height;
        internal bool TopRight;
    }

    internal static Area HelpSize(Func<float, float> contentHeight, float screenHeight, float frame, float minimumHeight) {
        var most = Math.Max(minimumHeight, screenHeight - frame - 2 * HelpMargin);
        return new Area { Width = HelpWidth, Height = Math.Max(minimumHeight, Math.Min(contentHeight(HelpWidth), most)) };
    }

    internal static Area HelpPlace(float panelLeft, float panelRight, float width, float height, float screenWidth, float screenHeight, float gap, Area? titleBar) =>
        Beside(panelLeft, panelRight, gap, width, height, screenWidth, screenHeight, gap, titleBar);

    internal static Area Beside(float panelLeft, float panelRight, float anchorTop, float width, float height, float screenWidth, float screenHeight, float gap) {
        float x;
        if (panelRight + gap + width <= screenWidth) x = panelRight + gap;
        else if (panelLeft - gap - width >= 0) x = panelLeft - gap - width;
        else x = screenWidth - panelRight >= panelLeft ? Math.Max(0, screenWidth - width) : 0;
        var y = Math.Max(0, Math.Min(anchorTop, screenHeight - height));
        return new Area { X = x, Y = y, Width = width, Height = height };
    }

    internal static Area Beside(float panelLeft, float panelRight, float anchorTop, float width, float height, float screenWidth, float screenHeight, float gap,
        Area? titleBar) {
        var area = Beside(panelLeft, panelRight, anchorTop, width, height, screenWidth, screenHeight, gap);
        if (!(titleBar is Area bar) || bar.Width <= 0 || bar.Height <= 0) return area;
        var overlaps = area.X < bar.X + bar.Width && area.X + area.Width > bar.X && area.Y < bar.Y + bar.Height && area.Y + area.Height > bar.Y;
        if (!overlaps) return area;
        area.Y = Math.Min(bar.Y + bar.Height + gap, screenHeight);
        area.Height = Math.Max(0, Math.Min(area.Height, screenHeight - area.Y));
        return area;
    }

    internal static Area? Within(Area current, float screenWidth, float screenHeight) {
        if (current.Width <= 0 || current.Height <= 0) return null;
        const float slack = 0.5f;
        if (current.X >= -slack && current.Y >= -slack && current.X + current.Width <= screenWidth + slack && current.Y + current.Height <= screenHeight + slack)
            return current;
        float width = Math.Min(current.Width, screenWidth), height = Math.Min(current.Height, screenHeight);
        return new Area { X = Math.Max(0, Math.Min(current.X, screenWidth - width)), Y = Math.Max(0, Math.Min(current.Y, screenHeight - height)), Width = width, Height = height };
    }

    internal static Area Default(float screenWidth, float screenHeight, float scale, float mapEditorLeft, float mapEditorWidth, float mapEditorBottom, float topRightBottom,
        float defaultWidth, float defaultHeight, float minimumHeight) {
        float width = defaultWidth * scale, x = 0, top = screenHeight - defaultHeight * scale;
        if (mapEditorWidth > 0) { x = mapEditorLeft; width = Math.Max(width, mapEditorWidth); top = mapEditorBottom; }
        width = Math.Min(width, screenWidth);
        var below = screenHeight - top;
        var minimum = minimumHeight * scale;
        var belowAtDefaultScale = screenHeight - mapEditorBottom / scale;
        if (mapEditorWidth > 0 && (belowAtDefaultScale < FallbackBelow || below < minimum)) {
            var remaining = screenHeight - topRightBottom;
            var height = Math.Max(minimum, Math.Min(remaining, Math.Max(defaultHeight * scale, below)));
            height = Math.Min(height, screenHeight);
            return new Area { X = screenWidth - width, Y = Math.Min(topRightBottom, screenHeight - height), Width = width, Height = height, TopRight = true };
        }
        if (below < minimum) { below = Math.Min(minimum, screenHeight); top = screenHeight - below; }
        return new Area { X = Math.Max(0, Math.Min(x, screenWidth - width)), Y = Math.Max(0, top), Width = width, Height = below };
    }

    internal static float OccupiedBelow(float columnLeft, float columnRight, IEnumerable<Area> occupied, float limit) {
        var rectangles = new List<Area>(occupied);
        var edge = 0f;
        for (var moved = true; moved;) {
            moved = false;
            foreach (var r in rectangles) {
                if (r.Width <= 0 || r.Height <= 0 || r.X >= columnRight || r.X + r.Width <= columnLeft) continue;
                if (r.Y > edge + 1 || r.Y + r.Height <= edge || r.Y + r.Height > limit) continue;
                edge = r.Y + r.Height; moved = true;
            }
        }
        return edge;
    }
}

internal static class WindowInput {
    internal enum EscapeStep { None, CloseList, CancelDrag, CancelChoice, CancelGizmo, CancelSnap }

    internal const int FocusFrames = 2;
    internal const int WheelRows = 3;

    internal sealed class ClickedTooltip {
        bool held;
        float left, bottom, right, top;
        internal bool Hides { get; private set; }
        internal void Press(float x, float y, float width, float height) {
            held = true; left = x; bottom = y; right = x + width; top = y + height;
        }
        internal void Frame(float x, float y) {
            if (held && (x < left || x > right || y < bottom || y > top)) held = false;
            Hides = held;
        }
    }

    internal static bool HidesTooltip(bool paused, bool panelOpen, bool hidden) => paused && (panelOpen || hidden);

    internal static bool FieldHasFocus(int frame, int lastFocused) => lastFocused >= 0 && frame - lastFocused <= FocusFrames;

    internal static EscapeStep Escape(bool fieldFocused, bool listOpen, bool pending, bool dragging, bool gizmo, bool snap) =>
        fieldFocused ? EscapeStep.None
        : listOpen ? EscapeStep.CloseList
        : dragging ? EscapeStep.CancelDrag
        : pending ? EscapeStep.CancelChoice
        : gizmo ? EscapeStep.CancelGizmo
        : snap ? EscapeStep.CancelSnap
        : EscapeStep.None;

    internal static bool HandleEscapeChoice(EscapeStep step, Action closeList, Action cancelChoice) {
        switch (step) {
            case EscapeStep.CloseList: closeList(); return true;
            case EscapeStep.CancelChoice: cancelChoice(); return true;
            default: return false;
        }
    }

    internal static float WheelStep(bool windows, bool mac) => windows ? 20 : mac ? 2 : 1;

    internal static float WheelOffset(float offset, float notches, float step, float contentHeight, float viewHeight) =>
        Math.Min(Math.Max(0, offset - notches * step), Math.Max(0, contentHeight - viewHeight));

    internal static bool GizmoBlocksWorld(bool gizmoShown, bool padBlocks, bool nativeToolOwnsPointer) =>
        padBlocks || gizmoShown && !nativeToolOwnsPointer;

    internal static bool BlocksPickable(bool gizmoBlocks, bool activation, bool editOpen, bool overlayShielded) =>
        gizmoBlocks || activation && (editOpen || overlayShielded);

    internal static bool BlocksBoxSelect(bool editOpen, bool gizmoDragging, bool padBlocks) =>
        editOpen || gizmoDragging || padBlocks;

    internal static void SetBoxEditLock(ref bool editOpen, bool open, Action cancelDrag) {
        if (editOpen == open) return;
        editOpen = open;
        if (open) cancelDrag();
    }

    internal static bool NumericEditBlocksWorld(bool focused, IReadOnlyList<string> entered, IReadOnlyList<string>? current) =>
        focused || !EnteredEditValues.SameFields(entered, current);

    internal static bool ClearsInspection(object? inspected, object? clicked) => inspected != null && ReferenceEquals(inspected, clicked);
}
