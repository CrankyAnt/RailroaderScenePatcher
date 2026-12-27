// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene;

public readonly struct PickTarget
{
    public PickTarget(double x, double y, bool marked, bool area)
    {
        X = x;
        Y = y;
        Marked = marked;
        Area = area;
    }

    public double X { get; }
    public double Y { get; }
    public bool Marked { get; }
    public bool Area { get; }
}

public sealed class PickGroup
{
    public PickGroup(
        PickTarget target,
        IReadOnlyList<int> objects,
        IReadOnlyList<int>? own = null,
        ComplexKind? kind = null,
        int choiceRoot = -1
    )
    {
        Target = target;
        Objects = objects ?? throw new ArgumentNullException(nameof(objects));
        Own = own ?? Array.Empty<int>();
        Kind = kind;
        ChoiceRoot = choiceRoot;
    }

    public ComplexKind? Kind { get; }
    public PickTarget Target { get; }
    public IReadOnlyList<int> Objects { get; }
    public IReadOnlyList<int> Own { get; }
    public int ChoiceRoot { get; }
}

public sealed class WorldPickResult
{
    internal WorldPickResult(
        IReadOnlyList<int> objects,
        IReadOnlyList<int> groups,
        IReadOnlyList<int> hoveredObjects,
        bool isCrossingSetup
    )
    {
        Objects = objects;
        Groups = groups;
        HoveredObjects = hoveredObjects;
        IsCrossingSetup = isCrossingSetup;
    }

    public IReadOnlyList<int> Objects { get; }
    public IReadOnlyList<int> Groups { get; }
    public IReadOnlyList<int> HoveredObjects { get; }
    public bool IsCrossingSetup { get; }
}

public sealed class ChoiceListLayout
{
    internal ChoiceListLayout(ScreenRect viewport, IReadOnlyList<ScreenRect> rows, double scroll, double maxScroll)
    {
        Viewport = viewport;
        Rows = rows;
        Scroll = scroll;
        MaxScroll = maxScroll;
    }

    public ScreenRect Viewport { get; }
    public IReadOnlyList<ScreenRect> Rows { get; }
    public double Scroll { get; }
    public double MaxScroll { get; }

    public ScreenRect VisibleRow(int index)
    {
        var row = Rows[index];
        var top = Math.Max(Viewport.Y, row.Y);
        var bottom = Math.Min(Viewport.Bottom, row.Bottom);
        return bottom <= top
            ? default
            : ScreenRect.FromEdges((float)row.X, (float)top, (float)row.Right, (float)bottom);
    }
}

public sealed class CaptionMeasure
{
    public CaptionMeasure(double width, Func<double, double> heightAt, double minimumWidth, double minimumHeight)
    {
        Width = width;
        HeightAt = heightAt ?? throw new ArgumentNullException(nameof(heightAt));
        MinimumWidth = minimumWidth;
        MinimumHeight = minimumHeight;
    }

    public double Width { get; }
    public Func<double, double> HeightAt { get; }
    public double MinimumWidth { get; }
    public double MinimumHeight { get; }
}

public static class WorldPick
{
    public const double SameSpot = ObjectMarkingGeometry.MarkerSize / 2;

    static bool OnMarker(PickTarget target, double x, double y) =>
        target.Marked && Math.Abs(target.X - x) <= SameSpot && Math.Abs(target.Y - y) <= SameSpot;

    static bool Touches(PickTarget target, double x, double y) => target.Area || OnMarker(target, x, y);

    public static IReadOnlyList<int> Resolve(double x, double y, IReadOnlyList<PickTarget> targets)
    {
        if (targets == null || targets.Count == 0)
            return Array.Empty<int>();
        double Distance(int i)
        {
            double dx = targets[i].X - x,
                dy = targets[i].Y - y;
            return dx * dx + dy * dy;
        }
        var winner = -1;
        for (var pass = 0; pass < 2 && winner < 0; pass++)
        for (var i = 0; i < targets.Count; i++)
            if (pass == 0 ? OnMarker(targets[i], x, y) : targets[i].Area)
                if (winner < 0 || Distance(i).CompareTo(Distance(winner)) < 0)
                    winner = i;
        if (winner < 0)
            return Array.Empty<int>();
        var spot = new List<int>();
        if (targets[winner].Marked)
            for (var i = 0; i < targets.Count; i++)
            {
                if (i == winner || !targets[i].Marked)
                    continue;
                double dx = targets[i].X - targets[winner].X,
                    dy = targets[i].Y - targets[winner].Y;
                if (dx * dx + dy * dy < SameSpot * SameSpot)
                    spot.Add(i);
            }
        spot.Sort(
            (a, b) =>
            {
                var order = Distance(a).CompareTo(Distance(b));
                return order != 0 ? order : a.CompareTo(b);
            }
        );
        var result = new int[spot.Count + 1];
        result[0] = winner;
        spot.CopyTo(result, 1);
        return result;
    }

    static readonly WorldPickResult NoHit = new WorldPickResult(
        Array.Empty<int>(),
        Array.Empty<int>(),
        Array.Empty<int>(),
        false
    );

    static bool Hits(double x, double y, IReadOnlyList<PickTarget> targets, IReadOnlyList<PickGroup> groups)
    {
        for (var i = 0; i < targets.Count; i++)
            if (Touches(targets[i], x, y))
                return true;
        for (var i = 0; i < groups.Count; i++)
            if (Touches(groups[i].Target, x, y))
                return true;
        return false;
    }

    public static WorldPickResult Resolve(
        double x,
        double y,
        IReadOnlyList<PickTarget> targets,
        IReadOnlyList<PickGroup> groups
    )
    {
        targets = targets ?? Array.Empty<PickTarget>();
        groups = groups ?? Array.Empty<PickGroup>();
        if (!Hits(x, y, targets, groups))
            return NoHit;
        var hidden = new HashSet<int>();
        foreach (var group in groups)
        foreach (var member in group.Objects)
            if (!group.Own.Contains(member))
                hidden.Add(member);
        var entries = new List<int>();
        var shown = new List<PickTarget>();
        for (var i = 0; i < targets.Count; i++)
            if (!hidden.Contains(i))
            {
                entries.Add(i);
                shown.Add(targets[i]);
            }
        for (var g = 0; g < groups.Count; g++)
        {
            entries.Add(-1 - g);
            shown.Add(groups[g].Target);
        }
        var hits = Resolve(x, y, shown).Select(index => entries[index]).ToArray();
        var picked = hits.Where(entry => entry < 0).Select(entry => -1 - entry).ToArray();
        var objects = new List<int>();
        bool Listed(PickGroup group, int member) => member == group.ChoiceRoot || group.Objects.Contains(member);
        foreach (var entry in hits)
        {
            if (entry >= 0)
            {
                if (!picked.Any(g => Listed(groups[g], entry)) && !objects.Contains(entry))
                    objects.Add(entry);
                continue;
            }
            var group = groups[-1 - entry];
            var root = group.ChoiceRoot;
            if (root >= 0 && root < targets.Count && !objects.Contains(root))
                objects.Add(root);
            foreach (var member in group.Objects)
                if (member >= 0 && member < targets.Count && !objects.Contains(member))
                    objects.Add(member);
        }
        var hovered = objects.Where(i => !hidden.Contains(i) && Touches(targets[i], x, y)).ToArray();
        var onlyGroup = picked.Length == 1 ? groups[picked[0]] : null;
        var isCrossingSetup =
            onlyGroup?.Kind == ComplexKind.GradeCrossingSetup
            && objects.Count > 0
            && objects.All(i => Listed(onlyGroup, i));
        return new WorldPickResult(objects, picked, hovered, isCrossingSetup);
    }

    public static ScreenRect ChoiceListArea(
        double x,
        double y,
        double width,
        IReadOnlyList<double> heights,
        IEnumerable<ScreenRect> available,
        CaptionMeasure? caption = null,
        double captionSpace = 0,
        double rowTextMinimum = 0,
        double scrollbarWidth = 0
    )
    {
        var total = ListHeight(heights);
        bool ShowsRows(ScreenRect area, ScreenRect view) =>
            ChoiceListRowWidth(width, area.Width, view.Height < total, scrollbarWidth).Rows >= rowTextMinimum;
        bool HoldsCaption(ScreenRect area, ScreenRect view) =>
            caption == null
            || view.Height >= total
                && area.Height >= view.Height + captionSpace + caption.HeightAt(Math.Min(caption.Width, area.Width));
        return available
            .Select(area => new { Area = area, View = ListViewport(x, y, width, total, area) })
            .OrderByDescending(item => ShowsRows(item.Area, item.View))
            .ThenByDescending(item => HoldsCaption(item.Area, item.View))
            .ThenByDescending(item => item.View.Width * item.View.Height)
            .ThenBy(item =>
                Math.Max(0, Math.Max(item.View.X - x, x - item.View.Right))
                + Math.Max(0, Math.Max(item.View.Y - y, y - item.View.Bottom))
            )
            .ThenByDescending(item => item.View.X)
            .Select(item => item.Area)
            .FirstOrDefault();
    }

    public static (double Rows, double Bar) ChoiceListRowWidth(
        double width,
        double areaWidth,
        bool scrolls,
        double scrollbarWidth
    )
    {
        var rows = Math.Min(width, areaWidth);
        if (!scrolls)
            return (rows, 0);
        var bar = Math.Min(scrollbarWidth, rows * .5);
        return (Math.Min(rows + bar, areaWidth) - bar, bar);
    }

    public static ScreenRect CaptionArea(
        ScreenRect list,
        double rowX,
        CaptionMeasure caption,
        ScreenRect screen,
        IEnumerable<ScreenRect> covered,
        double gap
    )
    {
        if (caption == null)
            throw new ArgumentNullException(nameof(caption));
        double Clamp(double value, double low, double high) => Math.Max(low, Math.Min(value, high));
        List<ScreenRect> PlacesAround(double space) =>
            FreeRectangles(
                screen,
                covered.Append(
                    ScreenRect.FromEdges(
                        (float)(list.X - space),
                        (float)(list.Y - space),
                        (float)(list.Right + space),
                        (float)(list.Bottom + space)
                    )
                ),
                caption.MinimumWidth,
                caption.MinimumHeight
            );
        return new[] { gap, 0 }
            .SelectMany(space =>
                PlacesAround(space)
                    .Select(place =>
                    {
                        double width = Math.Min(caption.Width, place.Width),
                            full = caption.HeightAt(width),
                            height = Math.Min(full, place.Height);
                        double left = Clamp(rowX, place.X, place.Right - width),
                            top = Clamp(list.Bottom + gap, place.Y, place.Bottom - height);
                        return new
                        {
                            Area = ScreenRect.FromEdges(
                                (float)left,
                                (float)top,
                                (float)(left + width),
                                (float)(top + height)
                            ),
                            Whole = full <= place.Height,
                            Space = space,
                            Distance = Math.Abs(left - rowX) + Math.Abs(top - list.Bottom - gap),
                        };
                    })
            )
            .OrderByDescending(item => item.Whole)
            .ThenByDescending(item => item.Space)
            .ThenByDescending(item =>
                item.Whole ? Math.Min(item.Area.Width, list.Width) : item.Area.Width * item.Area.Height
            )
            .ThenBy(item => item.Distance)
            .Select(item => item.Area)
            .FirstOrDefault();
    }

    static List<ScreenRect> FreeRectangles(
        ScreenRect screen,
        IEnumerable<ScreenRect> covered,
        double minimumWidth,
        double minimumHeight
    )
    {
        bool Overlap(ScreenRect a, ScreenRect b) => a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;
        bool Holds(ScreenRect a, ScreenRect b) =>
            a.X <= b.X && a.Y <= b.Y && a.Right >= b.Right && a.Bottom >= b.Bottom;
        var free = new List<ScreenRect> { screen };
        foreach (var block in covered)
        {
            var cut = free.Where(place => Overlap(place, block)).ToArray();
            if (cut.Length == 0)
                continue;
            free.RemoveAll(place => Overlap(place, block));
            foreach (
                var piece in cut.SelectMany(place =>
                    new[]
                    {
                        ScreenRect.FromEdges((float)place.X, (float)place.Y, (float)place.Right, (float)block.Y),
                        ScreenRect.FromEdges(
                            (float)place.X,
                            (float)block.Bottom,
                            (float)place.Right,
                            (float)place.Bottom
                        ),
                        ScreenRect.FromEdges((float)place.X, (float)place.Y, (float)block.X, (float)place.Bottom),
                        ScreenRect.FromEdges(
                            (float)block.Right,
                            (float)place.Y,
                            (float)place.Right,
                            (float)place.Bottom
                        ),
                    }
                )
            )
            {
                if (
                    piece.Width < minimumWidth
                    || piece.Height < minimumHeight
                    || free.Any(place => Holds(place, piece))
                )
                    continue;
                free.RemoveAll(place => Holds(piece, place));
                free.Add(piece);
            }
        }
        return free;
    }

    static double ListHeight(IReadOnlyList<double> heights) => heights.Sum();

    static ScreenRect ListViewport(double x, double y, double width, double height, ScreenRect area)
    {
        const double gap = 16;
        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);
        var left = x + gap + width <= area.Right ? x + gap : x - gap - width;
        left = Math.Max(area.X, Math.Min(left, area.Right - width));
        var top = Math.Max(area.Y, Math.Min(y, area.Bottom - height));
        return ScreenRect.FromEdges((float)left, (float)top, (float)(left + width), (float)(top + height));
    }

    public static ChoiceListLayout ListBeside(
        double x,
        double y,
        double width,
        IReadOnlyList<double> heights,
        ScreenRect area,
        double scroll = 0
    )
    {
        var total = ListHeight(heights);
        var viewport = ListViewport(x, y, width, total, area);
        var maxScroll = Math.Max(0, total - viewport.Height);
        scroll = Math.Max(0, Math.Min(scroll, maxScroll));
        var top = viewport.Y - scroll;
        var rows = new List<ScreenRect>();
        foreach (var height in heights)
        {
            rows.Add(ScreenRect.FromEdges((float)viewport.X, (float)top, (float)viewport.Right, (float)(top + height)));
            top += height;
        }
        return new ChoiceListLayout(viewport, rows, scroll, maxScroll);
    }
}

public sealed class WorldPickShield
{
    readonly Action? resolutionFailed;
    Action? click;
    public bool Captured { get; private set; }
    public event Action? ChoiceEnded;

    internal WorldPickShield(Action resolutionFailed)
    {
        this.resolutionFailed = resolutionFailed;
    }

    public bool Press(Func<(bool Hit, Action? Apply)> resolve)
    {
        if (Captured)
            return true;
        try
        {
            var result = resolve();
            click = result.Apply;
            return Captured = result.Hit;
        }
        catch
        {
            click = null;
            resolutionFailed?.Invoke();
            throw;
        }
    }

    public Action? TakeClick()
    {
        var result = click;
        click = null;
        return result;
    }

    public void ReleasePointer()
    {
        Captured = false;
    }

    internal void EndChoice()
    {
        Captured = false;
        click = null;
        ChoiceEnded?.Invoke();
    }
}
