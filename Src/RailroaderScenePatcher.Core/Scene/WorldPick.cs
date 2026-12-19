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
    /// <param name="naturalWidth">The caption's width on one line without that cap.</param>
    /// <param name="heightAt">The caption's height when wrapped at a given width.</param>
    /// <param name="paddingX">The caption's left and right padding together, which shows no text.</param>
    /// <param name="paddingY">The caption's top and bottom padding together, which shows no text.</param>
    /// <param name="ellipsisWidth">The width of the ellipsis, which a place's text box needs to show anything readable.</param>
    /// <param name="lineHeight">The height the text needs to draw one line of the caption, which a place's text box needs as well.</param>
    /// <param name="minimumTextWidth">The width of the caption's longest word, capped at the label width limit, which a place's
    /// text box needs so that no word breaks inside.</param>
    /// <param name="fragmentWidth">The width of the caption's first characters, never more than its longest word, which a
    /// fallback place's text box needs so that it shows a readable fragment instead of a stack of characters.</param>
    public CaptionMeasure(double width, double naturalWidth, Func<double, double> heightAt, double paddingX = 0, double paddingY = 0,
        double ellipsisWidth = 0, double lineHeight = 0, double minimumTextWidth = 0, double fragmentWidth = 0) {
        Width = width; NaturalWidth = Math.Max(width, naturalWidth);
        HeightAt = heightAt ?? throw new ArgumentNullException(nameof(heightAt));
        PaddingX = paddingX; PaddingY = paddingY; EllipsisWidth = ellipsisWidth; LineHeight = lineHeight;
        MinimumTextWidth = minimumTextWidth; FragmentWidth = Math.Min(fragmentWidth, minimumTextWidth);
    }
    public double Width { get; }
    public double NaturalWidth { get; }
    public Func<double, double> HeightAt { get; }
    public double PaddingX { get; }
    public double PaddingY { get; }
    public double EllipsisWidth { get; }
    public double LineHeight { get; }
    public double MinimumTextWidth { get; }
    public double FragmentWidth { get; }
}

/// <summary>Where a row's full caption goes: always inside one uncovered area, and clipped when no area holds all of it.</summary>
public sealed class CaptionPlacement {
    internal CaptionPlacement(ScreenRect area, bool clipped) { Area = area; Clipped = clipped; }
    public ScreenRect Area { get; }
    /// <summary>True when the caption is cut off at the bottom of <see cref="Area"/> and must end in an ellipsis.</summary>
    public bool Clipped { get; }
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
    /// Places a row's full caption in a free place beside the list: an uncovered area, or a largest rectangle across adjacent
    /// uncovered areas that only windows bound, or the part of such an area under, over, left or right of the list. Only a
    /// readable place counts: its text box inside the padding holds the ellipsis, the caption's longest word and one line of
    /// the caption. Among them, a caption that fits whole at the label width limit comes first: under the list, else over it,
    /// else in the nearest place, each wrapped at the place's width. Next comes a caption widened past the limit that fits
    /// whole, in the widest place. Else the caption is clipped in the place that shows the most text inside the padding. When
    /// no place holds the longest word, the widest place whose text box holds the ellipsis, one line and a readable fragment of
    /// the caption takes it, so that the caption never becomes a stack of characters. The result never covers the list or a
    /// window; it is empty when no place holds that fragment on one line.
    /// </summary>
    public static CaptionPlacement CaptionArea(ScreenRect list, ScreenRect row, CaptionMeasure caption, ScreenRect room,
        IEnumerable<ScreenRect> available, double gap) {
        if (caption == null) throw new ArgumentNullException(nameof(caption));
        var pieces = available.ToList();
        if (!pieces.Any(area => Same(area, room))) pieces.Add(room);
        var areas = pieces.Concat(FreeRectangles(pieces).Where(free => !pieces.Any(area => Same(area, free)))).ToList();
        double Clamp(double value, double low, double high) => Math.Max(low, Math.Min(value, Math.Max(low, high)));
        var widths = caption.NaturalWidth > caption.Width ? new[] { caption.Width, caption.NaturalWidth } : new[] { caption.Width };
        var readable = areas.SelectMany(area => Places(area, list, gap)).SelectMany(place => widths.Select(wanted => {
            var width = Math.Min(wanted, place.Slot.Width);
            var height = caption.HeightAt(width);
            var shown = Math.Min(height, place.Slot.Height);
            var top = place.Side == PlaceSide.Below ? place.Slot.Y : place.Side == PlaceSide.Above ? place.Slot.Bottom - shown
                : Clamp(place.Side == PlaceSide.Beside ? row.Y : list.Bottom + gap, place.Slot.Y, place.Slot.Bottom - shown);
            var left = Clamp(row.X, place.Slot.X, place.Slot.Right - width);
            var rect = ScreenRect.FromEdges((float)left, (float)top, (float)(left + width), (float)(top + shown));
            return new CaptionCandidate(rect, height <= place.Slot.Height, wanted == caption.Width, place.Side,
                Math.Max(0, width - caption.PaddingX) * Math.Max(0, shown - caption.PaddingY),
                width > caption.PaddingX && width - caption.PaddingX >= caption.EllipsisWidth
                    && shown - caption.PaddingY >= caption.LineHeight,
                width - caption.PaddingX >= caption.MinimumTextWidth, Math.Abs(rect.X - row.X) + Math.Abs(rect.Y - list.Bottom));
        })).Where(candidate => candidate.Readable && candidate.Rect.Width > 0 && candidate.Rect.Height > 0).ToArray();
        var words = readable.Where(candidate => candidate.HoldsWords).ToArray();
        var chosen = words.Where(candidate => candidate.Whole && candidate.AtLimit)
                .OrderBy(candidate => candidate.Preference).ThenBy(candidate => candidate.Distance).FirstOrDefault()
            ?? words.Where(candidate => candidate.Whole)
                .OrderByDescending(candidate => candidate.Rect.Width).ThenBy(candidate => candidate.Distance).FirstOrDefault()
            ?? words.OrderByDescending(candidate => candidate.Text).ThenBy(candidate => candidate.Distance).FirstOrDefault()
            ?? readable.Where(candidate => candidate.Rect.Width - caption.PaddingX >= caption.FragmentWidth)
                .OrderByDescending(candidate => candidate.Rect.Width).ThenByDescending(candidate => candidate.Whole)
                .ThenByDescending(candidate => candidate.Text).ThenBy(candidate => candidate.Distance).FirstOrDefault();
        if (chosen != null) return new CaptionPlacement(chosen.Rect, !chosen.Whole);
        var x = Clamp(row.X, room.X, room.Right);
        return new CaptionPlacement(ScreenRect.FromEdges((float)x, (float)room.Y, (float)x, (float)room.Y), true);
    }

    enum PlaceSide { Elsewhere, Below, Above, Beside }

    sealed class CaptionCandidate(ScreenRect rect, bool whole, bool atLimit, PlaceSide side, double text, bool readable,
        bool holdsWords, double distance) {
        internal ScreenRect Rect { get; } = rect;
        internal bool Whole { get; } = whole;
        internal bool AtLimit { get; } = atLimit;
        internal int Preference { get; } = side == PlaceSide.Below ? 0 : side == PlaceSide.Above ? 1 : 2;
        internal double Text { get; } = text;
        internal bool Readable { get; } = readable;
        internal bool HoldsWords { get; } = holdsWords;
        internal double Distance { get; } = distance;
    }

    static IEnumerable<(ScreenRect Slot, PlaceSide Side)> Places(ScreenRect area, ScreenRect list, double gap) {
        if (!Overlaps(area, list)) {
            yield return (area, PlaceSide.Elsewhere);
            yield break;
        }
        var edges = new[] {
            (area.X, Math.Max(area.Y, list.Bottom + gap), area.Right, area.Bottom, PlaceSide.Below),
            (area.X, area.Y, area.Right, Math.Min(area.Bottom, list.Y - gap), PlaceSide.Above),
            (area.X, area.Y, Math.Min(area.Right, list.X - gap), area.Bottom, PlaceSide.Beside),
            (Math.Max(area.X, list.Right + gap), area.Y, area.Right, area.Bottom, PlaceSide.Beside),
        };
        foreach (var (left, top, right, bottom, side) in edges)
            if (right > left && bottom > top)
                yield return (ScreenRect.FromEdges((float)left, (float)top, (float)right, (float)bottom), side);
    }

    static List<ScreenRect> FreeRectangles(List<ScreenRect> pieces) {
        var xs = pieces.SelectMany(piece => new[] { piece.X, piece.Right }).Distinct().OrderBy(edge => edge).ToArray();
        var ys = pieces.SelectMany(piece => new[] { piece.Y, piece.Bottom }).Distinct().OrderBy(edge => edge).ToArray();
        var found = new List<ScreenRect>();
        int columns = xs.Length - 1, rows = ys.Length - 1;
        if (columns <= 0 || rows <= 0) return found;
        var free = new bool[columns, rows];
        for (var column = 0; column < columns; column++)
            for (var line = 0; line < rows; line++) {
                double x = (xs[column] + xs[column + 1]) / 2, y = (ys[line] + ys[line + 1]) / 2;
                free[column, line] = pieces.Any(piece => piece.X <= x && x <= piece.Right && piece.Y <= y && y <= piece.Bottom);
            }
        for (var top = 0; top < rows; top++) {
            var open = Enumerable.Repeat(true, columns).ToArray();
            for (var bottom = top; bottom < rows; bottom++) {
                for (var column = 0; column < columns; column++) open[column] &= free[column, bottom];
                for (var column = 0; column < columns;) {
                    if (!open[column]) { column++; continue; }
                    var start = column;
                    while (column < columns && open[column]) column++;
                    if (!RowFree(free, top - 1, start, column) && !RowFree(free, bottom + 1, start, column))
                        found.Add(ScreenRect.FromEdges((float)xs[start], (float)ys[top], (float)xs[column], (float)ys[bottom + 1]));
                }
            }
        }
        return found;
    }

    static bool RowFree(bool[,] free, int row, int from, int to) {
        if (row < 0 || row >= free.GetLength(1)) return false;
        for (var column = from; column < to; column++) if (!free[column, row]) return false;
        return true;
    }

    static bool Same(ScreenRect a, ScreenRect b) => a.X == b.X && a.Y == b.Y && a.Right == b.Right && a.Bottom == b.Bottom;

    static bool Overlaps(ScreenRect a, ScreenRect b) => a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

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
