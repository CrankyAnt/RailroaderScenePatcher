// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // Where the world choice list goes beside a click, and where its rows fall while it scrolls.
    public sealed class ChoiceListLayout {
        const double Gap = 16;

        internal ChoiceListLayout(ScreenRect viewport, IReadOnlyList<ScreenRect> rows, double scroll, double maxScroll) {
            Viewport = viewport;
            Rows = rows;
            Scroll = scroll;
            MaxScroll = maxScroll;
        }

        public ScreenRect Viewport { get; }
        public IReadOnlyList<ScreenRect> Rows { get; }
        public double Scroll { get; }
        public double MaxScroll { get; }

        public ScreenRect VisibleRow(int index) {
            var row = Rows[index];
            var top = Math.Max(Viewport.Y, row.Y);
            var bottom = Math.Min(Viewport.Bottom, row.Bottom);
            return bottom <= top ? default : ScreenRect.FromEdges((float)row.X, (float)top, (float)row.Right, (float)bottom);
        }

        // Prefer the available rect that shows the most list area, breaking ties nearest the click.
        public static ScreenRect ChooseArea(
            double x, double y, double width, IReadOnlyList<double> heights, IEnumerable<ScreenRect> available) {
            var total = ListHeight(heights);
            return available
                .Select(area => (Area: area, View: ListViewport(x, y, width, total, area)))
                .OrderByDescending(item => item.View.Width * item.View.Height)
                .ThenBy(item => DistanceOutside(item.View, x, y))
                .ThenByDescending(item => item.View.X)
                .Select(item => item.Area)
                .FirstOrDefault();
        }

        // A bounded viewport beside the click. Row coordinates move with scroll, but only their visible parts take clicks.
        public static ChoiceListLayout Beside(
            double x, double y, double width, IReadOnlyList<double> heights, ScreenRect area, double scroll = 0) {
            var total = ListHeight(heights);
            var viewport = ListViewport(x, y, width, total, area);
            var maxScroll = Math.Max(0, total - viewport.Height);
            scroll = Math.Max(0, Math.Min(scroll, maxScroll));
            var top = viewport.Y - scroll;
            var rows = new List<ScreenRect>();
            foreach (var height in heights) {
                rows.Add(ScreenRect.FromEdges((float)viewport.X, (float)top, (float)viewport.Right, (float)(top + height)));
                top += height + LabelLayout.LabelStack;
            }
            return new ChoiceListLayout(viewport, rows, scroll, maxScroll);
        }

        static double ListHeight(IReadOnlyList<double> heights) =>
            heights.Sum() + LabelLayout.LabelStack * Math.Max(0, heights.Count - 1);

        // Horizontal plus vertical distance from the click to the view; zero along an axis the view spans.
        static double DistanceOutside(ScreenRect view, double x, double y) {
            var horizontal = Math.Max(0, Math.Max(view.X - x, x - view.Right));
            var vertical = Math.Max(0, Math.Max(view.Y - y, y - view.Bottom));
            return horizontal + vertical;
        }

        static ScreenRect ListViewport(double x, double y, double width, double height, ScreenRect area) {
            width = Math.Min(width, area.Width);
            height = Math.Min(height, area.Height);
            var left = x + Gap + width <= area.Right ? x + Gap : x - Gap - width;
            left = Math.Max(area.X, Math.Min(left, area.Right - width));
            var top = Math.Max(area.Y, Math.Min(y, area.Bottom - height));
            return ScreenRect.FromEdges((float)left, (float)top, (float)(left + width), (float)(top + height));
        }
    }
}
