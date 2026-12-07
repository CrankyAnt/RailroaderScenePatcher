// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    // Sizes are canvas units unless noted.
    internal static class CompactRail {
        // Fits inspector min width (350), right-band commands (335), action rows (340), and 5 title-bar icons.
        internal const float Width = 356;
        // Rule=14 is the remainder of the 476 min height after other rows, not measured independently.
        internal const float Row = 24, Spacing = 4, Rule = 14;
        // GripClearance leaves room below the last row for the 22-unit native resize grip.
        internal const float MessageHeight = 112, PlacementBody = 196, PlacementCollapsedBody = 140, GripClearance = 12;
        internal const float CollapsedContent = 6 * Row + PlacementCollapsedBody + MessageHeight + 2 * Rule + GripClearance + 10 * Spacing;
        internal const float OutlinerRow = 26;
        internal const int OutlinerRows = 6;
        // Extra height in shorter contexts goes to the message area, never the outliner.
        internal const float ExpandedLeastContent =
            CollapsedContent + (PlacementBody - PlacementCollapsedBody) + OutlinerRows * OutlinerRow + Spacing;
        internal const int ContextLines = 3;

        internal static float WholeRows(float available, float row = OutlinerRow) =>
            Math.Max(row, (float)Math.Floor((available + 0.5f) / row) * row);

        // Snaps in the scroll direction so one wheel notch moves a whole row.
        internal static float SnappedOffset(float offset, float lastSnapped, float contentHeight, float shown, float row = OutlinerRow) {
            var rows = offset / row;
            var target = offset > lastSnapped + 0.5f ? Math.Ceiling(rows - 0.01f)
                : offset < lastSnapped - 0.5f ? Math.Floor(rows + 0.01f)
                : Math.Round(rows);
            return Math.Min(Math.Max(0, (float)target * row), Math.Max(0, contentHeight - shown));
        }

        // Reserves ContextLines height so switching objects does not shift lower sections.
        internal static float ContextPadding(int lines, float lineHeight, float spacing) =>
            lines >= ContextLines ? 0 : (ContextLines - lines) * (lineHeight + spacing) - spacing;

        internal static int OutlinerRowsFor(float windowHeight, float defaultHeight, float scale) {
            var extra = (windowHeight - defaultHeight) / (OutlinerRow * (scale > 0 ? scale : 1));
            return OutlinerRows + Math.Max(0, (int)Math.Floor(extra + 0.01f));
        }

        internal static PanelPlacement.Area DefaultPlace(float width, float height, float screenWidth, float screenHeight) {
            width = Math.Min(width, screenWidth);
            height = Math.Min(height, screenHeight);
            return new PanelPlacement.Area {
                X = Math.Max(0, screenWidth - width), Y = Math.Max(0, screenHeight - height), Width = width, Height = height };
        }

        internal static PanelPlacement.Area ToCanvas(PanelPlacement.Area pixels, float scale) {
            var s = scale > 0 ? scale : 1;
            return new PanelPlacement.Area { X = pixels.X / s, Y = pixels.Y / s, Width = pixels.Width / s, Height = pixels.Height / s };
        }

        internal static PanelPlacement.Area RestoredFull(
            PanelPlacement.Area canvas, float scale, float minimumWidth, float minimumHeight, float screenWidth, float screenHeight) {
            var width = Math.Min(Math.Max(canvas.Width, minimumWidth) * scale, screenWidth);
            var height = Math.Min(Math.Max(canvas.Height, minimumHeight) * scale, screenHeight);
            return new PanelPlacement.Area {
                X = Math.Min(Math.Max(0, canvas.X * scale), Math.Max(0, screenWidth - width)),
                Y = Math.Min(Math.Max(0, canvas.Y * scale), Math.Max(0, screenHeight - height)),
                Width = width, Height = height };
        }

        // Keeps top-left corner fixed on UI scale change and clamps size inside screen.
        internal static PanelPlacement.Area Rescaled(
            PanelPlacement.Area pixels, float oldScale, float newScale, float leastWidth, float leastHeight,
            float screenWidth, float screenHeight) {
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
            var parsed = Double.TryParse(fields[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var distance);
            var finite = parsed && !Double.IsNaN(distance) && !Double.IsInfinity(distance);
            return ReferenceReadout.Location(fields[0], fields[1], finite ? (double?)distance : null, status);
        }

        internal static string FilterName(OutlinerFilter value) =>
            value == OutlinerFilter.Changed ? CommandBand.ChangedFilter
            : value == OutlinerFilter.Disabled ? CommandBand.DisabledFilter
            : value == OutlinerFilter.Problems ? CommandBand.ProblemsFilter
            : CommandBand.AllFilter;
    }

    // Rewrites pre-compact bounds over native auto-saved bounds so compact bounds do not persist.
    internal sealed class FullWindowRecord {
        string saved;
        internal void Keep(string record) { saved = record; }
        internal string Rewrite(string current) => saved != null && current != saved ? saved : null;
    }

    // Waits for mouse release + 1 tick so native map editor does not treat button-up over exposed world as a selection click.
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
            placed = rect;
            placedScale = scale;
            if (Dragged != null) Dragged = rect;
        }

        // Bounds differing by >1px at the same scale with button up indicate user drag; scale changes resize natively.
        internal bool Observe(PanelPlacement.Area bounds, float scale, bool buttonDown) {
            if (buttonDown || scale != placedScale || bounds.Width <= 0 || bounds.Height <= 0) return false;
            var near = Near(bounds.X, placed.X) && Near(bounds.Y, placed.Y);
            if (near && Near(bounds.Width, placed.Width) && Near(bounds.Height, placed.Height)) return false;
            placed = bounds;
            Dragged = bounds;
            return true;
        }

        static bool Near(float a, float b) => Math.Abs(a - b) <= 1;

        internal PanelPlacement.Area? AfterScaleChange(
            float scale, float leastWidth, float leastHeight, float screenWidth, float screenHeight) {
            if (Dragged == null) return null;
            Dragged = CompactRail.Rescaled(Dragged.Value, placedScale, scale, leastWidth, leastHeight, screenWidth, screenHeight);
            return Dragged;
        }

        internal void Forget() { Dragged = null; }
    }
}
