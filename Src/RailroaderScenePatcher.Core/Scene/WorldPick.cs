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
    /// Picks the available area that shows the most of the list, nearest the click on a tie. An area that also holds a full row
    /// caption of the given size under or over the whole list comes first.
    /// </summary>
    public static ScreenRect ChoiceListArea(double x, double y, double width, IReadOnlyList<double> heights,
        IEnumerable<ScreenRect> available, double captionWidth = 0, double captionHeight = 0) {
        var total = ListHeight(heights);
        bool HoldsCaption(ScreenRect area, ScreenRect view) => captionHeight <= 0 ||
            view.Height >= total && area.Width >= captionWidth && area.Height >= view.Height + captionHeight;
        return available.Select(area => new { Area = area, View = ListViewport(x, y, width, total, area) })
            .OrderByDescending(item => HoldsCaption(item.Area, item.View))
            .ThenByDescending(item => item.View.Width * item.View.Height)
            .ThenBy(item => Math.Max(0, Math.Max(item.View.X - x, x - item.View.Right)) +
                Math.Max(0, Math.Max(item.View.Y - y, y - item.View.Bottom)))
            .ThenByDescending(item => item.View.X)
            .Select(item => item.Area).FirstOrDefault();
    }

    /// <summary>
    /// Places a row's full caption under the list, else over it, inside the list's own area; else whole in the nearest other
    /// available area; else as far inside the list's area as it goes.
    /// </summary>
    public static ScreenRect CaptionArea(ScreenRect list, double rowX, double width, double height, ScreenRect room,
        IEnumerable<ScreenRect> available, double gap) {
        double Clamp(double value, double low, double high) => Math.Max(low, Math.Min(value, Math.Max(low, high)));
        ScreenRect At(double left, double top, double w) =>
            ScreenRect.FromEdges((float)left, (float)top, (float)(left + w), (float)(top + height));
        if (width <= room.Width) {
            var x = Clamp(rowX, room.X, room.Right - width);
            if (list.Bottom + gap + height <= room.Bottom) return At(x, list.Bottom + gap, width);
            if (list.Y - gap - height >= room.Y) return At(x, list.Y - gap - height, width);
        }
        var near = available.Where(area => area.Width >= width && area.Height >= height)
            .Select(area => At(Clamp(rowX, area.X, area.Right - width), Clamp(list.Bottom + gap, area.Y, area.Bottom - height), width))
            .Where(place => !Overlaps(place, list))
            .OrderBy(place => Math.Abs(place.X - rowX) + Math.Abs(place.Y - list.Bottom))
            .Select(place => (ScreenRect?)place).FirstOrDefault();
        if (near is { } found) return found;
        var fitted = Math.Min(width, room.Width);
        return At(Clamp(rowX, room.X, room.Right - fitted), Clamp(list.Bottom + gap, room.Y, room.Bottom - height), fitted);
    }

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
