// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Scene;

public readonly struct PickTarget {
    public PickTarget(double x, double y, bool marked, bool area) { X = x; Y = y; Marked = marked; Area = area; }
    public double X { get; }
    public double Y { get; }
    public bool Marked { get; }
    public bool Area { get; }
}
public sealed class PickGroup {
    public PickGroup(PickTarget target, IReadOnlyList<int> objects, IReadOnlyList<int>? own = null, ComplexKind? kind = null, int choiceRoot = -1) {
        Target = target; Objects = objects ?? throw new ArgumentNullException(nameof(objects)); Own = own ?? Array.Empty<int>(); Kind = kind;
        ChoiceRoot = choiceRoot;
    }
    public ComplexKind? Kind { get; }
    public PickTarget Target { get; }
    public IReadOnlyList<int> Objects { get; }
    public IReadOnlyList<int> Own { get; }
    public int ChoiceRoot { get; }
}
public sealed class WorldPickResult {
    internal WorldPickResult(IReadOnlyList<int> objects, IReadOnlyList<int> groups, IReadOnlyList<int> hoveredObjects, bool isCrossingSetup) {
        Objects = objects; Groups = groups; HoveredObjects = hoveredObjects; IsCrossingSetup = isCrossingSetup;
    }
    public IReadOnlyList<int> Objects { get; }
    public IReadOnlyList<int> Groups { get; }
    /// <summary>The hovered objects; same-spot offers can include targets outside the pointer's own hit area.</summary>
    public IReadOnlyList<int> HoveredObjects { get; }
    public bool IsCrossingSetup { get; }
}

public sealed class ChoiceListLayout {
    internal ChoiceListLayout(ScreenRect viewport, IReadOnlyList<ScreenRect> rows, double scroll, double maxScroll) {
        Viewport = viewport; Rows = rows; Scroll = scroll; MaxScroll = maxScroll;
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
}

/// <summary>A row's full caption, measured with the drawing font.</summary>
public sealed class CaptionMeasure {
    /// <param name="width">The caption's width on one line, capped at the label width limit.</param>
    /// <param name="heightAt">The caption's height when wrapped at a given width.</param>
    /// <param name="minimumWidth">The width a place needs to show the ellipsis inside the caption's padding.</param>
    /// <param name="minimumHeight">The height a place needs to show one line inside the caption's padding.</param>
    public CaptionMeasure(double width, Func<double, double> heightAt, double minimumWidth, double minimumHeight) {
        Width = width; HeightAt = heightAt ?? throw new ArgumentNullException(nameof(heightAt));
        MinimumWidth = minimumWidth; MinimumHeight = minimumHeight;
    }
    public double Width { get; }
    public Func<double, double> HeightAt { get; }
    public double MinimumWidth { get; }
    public double MinimumHeight { get; }
}

public static class WorldPick {
    /// <summary>Half a marker in screen pixels; closer markers overlap their crosses and can't be aimed apart.</summary>
    public const double SameSpot = ObjectMarkingGeometry.MarkerSize / 2;
    static bool OnMarker(PickTarget target, double x, double y) => target.Marked &&
        Math.Abs(target.X - x) <= SameSpot && Math.Abs(target.Y - y) <= SameSpot;
    /// <summary>Resolves a click: shown markers beat frame and ribbon areas, and every shown marker within <see cref="SameSpot"/> joins by screen distance.</summary>
    public static IReadOnlyList<int> Resolve(double x, double y, IReadOnlyList<PickTarget> targets) {
        if (targets == null || targets.Count == 0) return Array.Empty<int>();
        double Distance(int i) { double dx = targets[i].X - x, dy = targets[i].Y - y; return dx * dx + dy * dy; }
        var winner = -1;
        for (var pass = 0; pass < 2 && winner < 0; pass++)
            for (var i = 0; i < targets.Count; i++)
                if (pass == 0 ? OnMarker(targets[i], x, y) : targets[i].Area)
                    if (winner < 0 || Distance(i).CompareTo(Distance(winner)) < 0) winner = i;
        if (winner < 0) return Array.Empty<int>();
        var spot = new List<int>();
        if (targets[winner].Marked)
            for (var i = 0; i < targets.Count; i++) {
                if (i == winner || !targets[i].Marked) continue;
                double dx = targets[i].X - targets[winner].X, dy = targets[i].Y - targets[winner].Y;
                if (dx * dx + dy * dy < SameSpot * SameSpot) spot.Add(i);
            }
        spot.Sort((a, b) => { var order = Distance(a).CompareTo(Distance(b)); return order != 0 ? order : a.CompareTo(b); });
        var result = new int[spot.Count + 1];
        result[0] = winner;
        spot.CopyTo(result, 1);
        return result;
    }
    /// <summary>Resolves a click with complexes: groups replace their members outside Own, and a picked group expands to its choice root, then its listed members.</summary>
    public static WorldPickResult Resolve(double x, double y, IReadOnlyList<PickTarget> targets, IReadOnlyList<PickGroup> groups) {
        targets = targets ?? Array.Empty<PickTarget>(); groups = groups ?? Array.Empty<PickGroup>();
        var hidden = new HashSet<int>();
        foreach (var group in groups) foreach (var member in group.Objects) if (!group.Own.Contains(member)) hidden.Add(member);
        var entries = new List<int>(); var shown = new List<PickTarget>();
        for (var i = 0; i < targets.Count; i++) if (!hidden.Contains(i)) { entries.Add(i); shown.Add(targets[i]); }
        for (var g = 0; g < groups.Count; g++) { entries.Add(-1 - g); shown.Add(groups[g].Target); }
        var hits = Resolve(x, y, shown).Select(index => entries[index]).ToArray();
        var picked = hits.Where(entry => entry < 0).Select(entry => -1 - entry).ToArray();
        var objects = new List<int>();
        bool Listed(PickGroup group, int member) => member == group.ChoiceRoot || group.Objects.Contains(member);
        foreach (var entry in hits) {
            if (entry >= 0) {
                if (!picked.Any(g => Listed(groups[g], entry)) && !objects.Contains(entry)) objects.Add(entry);
                continue;
            }
            var group = groups[-1 - entry];
            var root = group.ChoiceRoot;
            if (root >= 0 && root < targets.Count && !objects.Contains(root)) objects.Add(root);
            foreach (var member in group.Objects) if (member >= 0 && member < targets.Count && !objects.Contains(member)) objects.Add(member);
        }
        var hovered = objects.Where(i => !hidden.Contains(i) && (targets[i].Area || OnMarker(targets[i], x, y))).ToArray();
        var onlyGroup = picked.Length == 1 ? groups[picked[0]] : null;
        var isCrossingSetup = onlyGroup?.Kind == ComplexKind.GradeCrossingSetup && objects.Count > 0 &&
            objects.All(i => Listed(onlyGroup, i));
        return new WorldPickResult(objects, picked, hovered, isCrossingSetup);
    }
    /// <summary>
    /// Picks the available area that shows the most of the list, nearest the click on a tie. An area whose rows leave less text
    /// width than <paramref name="rowTextMinimum"/> comes after every area that leaves enough. Among the rest, when a row needs a
    /// full caption, an area that holds the whole list and, under or over it, that caption wrapped at the area's width comes first.
    /// </summary>
    /// <param name="caption">The full caption a shortened row needs; null when no row is shortened.</param>
    /// <param name="captionSpace">Extra height the caption needs between it and the list.</param>
    /// <param name="rowTextMinimum">The row width the text insets and an ellipsis need.</param>
    /// <param name="scrollbarWidth">The scrollbar's width, which a list that scrolls takes from its rows, up to half of them.</param>
    public static ScreenRect ChoiceListArea(double x, double y, double width, IReadOnlyList<double> heights,
        IEnumerable<ScreenRect> available, CaptionMeasure? caption = null, double captionSpace = 0, double rowTextMinimum = 0,
        double scrollbarWidth = 0) {
        var total = ListHeight(heights);
        bool ShowsRows(ScreenRect area, ScreenRect view) =>
            ChoiceListRowWidth(width, area.Width, view.Height < total, scrollbarWidth).Rows >= rowTextMinimum;
        bool HoldsCaption(ScreenRect area, ScreenRect view) => caption == null || view.Height >= total &&
            area.Height >= view.Height + captionSpace + caption.HeightAt(Math.Min(caption.Width, area.Width));
        return available.Select(area => new { Area = area, View = ListViewport(x, y, width, total, area) })
            .OrderByDescending(item => ShowsRows(item.Area, item.View))
            .ThenByDescending(item => HoldsCaption(item.Area, item.View))
            .ThenByDescending(item => item.View.Width * item.View.Height)
            .ThenBy(item => Math.Max(0, Math.Max(item.View.X - x, x - item.View.Right)) +
                Math.Max(0, Math.Max(item.View.Y - y, y - item.View.Bottom)))
            .ThenByDescending(item => item.View.X)
            .Select(item => item.Area).FirstOrDefault();
    }

    /// <summary>
    /// The width a choice list's rows keep in an area, and its scrollbar's: a list that scrolls widens into spare room for its
    /// scrollbar, which takes at most half of the rows.
    /// </summary>
    public static (double Rows, double Bar) ChoiceListRowWidth(double width, double areaWidth, bool scrolls, double scrollbarWidth) {
        var rows = Math.Min(width, areaWidth);
        if (!scrolls) return (rows, 0);
        var bar = Math.Min(scrollbarWidth, rows * .5);
        return (Math.Min(rows + bar, areaWidth) - bar, bar);
    }

    /// <summary>
    /// Places a row's full caption, wrapped at the label width limit or the area's width, whichever is smaller. It goes whole
    /// under the list in the list's own area, else whole over the list there. Else it goes in another area, or in the part of
    /// the list's own area left or right of the list: the one that leaves it the most width, the tallest of those on a tie, cut
    /// off at that place's height. The result is empty when the chosen place can't show one line.
    /// </summary>
    /// <param name="available">The uncovered areas, which don't overlap each other; one of them holds the list.</param>
    public static ScreenRect CaptionArea(ScreenRect list, double rowX, CaptionMeasure caption, IEnumerable<ScreenRect> available,
        double gap) {
        if (caption == null) throw new ArgumentNullException(nameof(caption));
        double Clamp(double value, double low, double high) => Math.Max(low, Math.Min(value, high));
        double centerX = (list.X + list.Right) / 2, centerY = (list.Y + list.Bottom) / 2;
        var areas = available.ToLookup(area => area.X < centerX && centerX < area.Right && area.Y < centerY && centerY < area.Bottom);
        var area = areas[true].FirstOrDefault();
        double width = Math.Min(caption.Width, area.Width), height = caption.HeightAt(width), top = list.Bottom + gap;
        if (top + height > area.Bottom) top = list.Y - gap - height;
        if (top < area.Y) {
            var beside = areas[true].SelectMany(own => new[] {
                ScreenRect.FromEdges((float)own.X, (float)own.Y, (float)(list.X - gap), (float)own.Bottom),
                ScreenRect.FromEdges((float)(list.Right + gap), (float)own.Y, (float)own.Right, (float)own.Bottom),
            });
            area = areas[false].Concat(beside).OrderByDescending(other => Math.Min(caption.Width, other.Width))
                .ThenByDescending(other => other.Height).FirstOrDefault();
            width = Math.Min(caption.Width, area.Width);
            height = Math.Min(caption.HeightAt(width), area.Height);
            top = Clamp(list.Bottom + gap, area.Y, area.Bottom - height);
        }
        if (width < caption.MinimumWidth || height < caption.MinimumHeight) return default;
        var left = Clamp(rowX, area.X, area.Right - width);
        return ScreenRect.FromEdges((float)left, (float)top, (float)(left + width), (float)(top + height));
    }

    static double ListHeight(IReadOnlyList<double> heights) => heights.Sum();

    static ScreenRect ListViewport(double x, double y, double width, double height, ScreenRect area) {
        const double gap = 16;
        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);
        var left = x + gap + width <= area.Right ? x + gap : x - gap - width;
        left = Math.Max(area.X, Math.Min(left, area.Right - width));
        var top = Math.Max(area.Y, Math.Min(y, area.Bottom - height));
        return ScreenRect.FromEdges((float)left, (float)top, (float)(left + width), (float)(top + height));
    }

    /// <summary>Lays out a bounded list beside the click; rows move with the scroll, but only their visible parts take clicks.</summary>
    public static ChoiceListLayout ListBeside(double x, double y, double width, IReadOnlyList<double> heights,
        ScreenRect area, double scroll = 0) {
        var total = ListHeight(heights);
        var viewport = ListViewport(x, y, width, total, area);
        var maxScroll = Math.Max(0, total - viewport.Height);
        scroll = Math.Max(0, Math.Min(scroll, maxScroll));
        var top = viewport.Y - scroll;
        var rows = new List<ScreenRect>();
        foreach (var height in heights) {
            rows.Add(ScreenRect.FromEdges((float)viewport.X, (float)top, (float)viewport.Right, (float)(top + height)));
            top += height;
        }
        return new ChoiceListLayout(viewport, rows, scroll, maxScroll);
    }
}

public sealed class WorldPickShield {
    readonly Action? resolutionFailed;
    Action? click;
    public bool Captured { get; private set; }
    public event Action? ChoiceEnded;

    public WorldPickShield() { }
    internal WorldPickShield(Action resolutionFailed) { this.resolutionFailed = resolutionFailed; }

    public bool Press(Func<(bool Hit, Action? Apply)> resolve) {
        if (Captured) return true;
        try {
            var result = resolve();
            click = result.Apply;
            return Captured = result.Hit;
        } catch {
            click = null;
            resolutionFailed?.Invoke();
            throw;
        }
    }

    public Action? TakeClick() {
        var result = click;
        click = null;
        return result;
    }

    public void ReleasePointer() { Captured = false; }

    internal void EndChoice() {
        Captured = false;
        click = null;
        ChoiceEnded?.Invoke();
    }
}
