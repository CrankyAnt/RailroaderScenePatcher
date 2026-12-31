// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene;

public sealed class UnfoldedComplex
{
    const double DoubleClickSeconds = .5,
        DoubleClickPixels = 8;
    (object Complex, double At, ScreenPoint Point)? lastClick,
        press;

    public object? Key { get; private set; }

    public bool Is(object complex) => complex.Equals(Key);

    public bool Click(object? complex, double at, ScreenPoint point, bool partsShown)
    {
        var first = lastClick;
        lastClick = null;
        if (complex == null)
            return false;
        if (
            first is { } click
            && click.Complex.Equals(complex)
            && at - click.At <= DoubleClickSeconds
            && Near(point, click.Point)
            && !(partsShown && Is(complex))
        )
        {
            Key = complex;
            return true;
        }
        lastClick = (complex, at, point);
        return false;
    }

    public void Press(object? complex, double at, ScreenPoint point)
    {
        if (complex == null)
            ForgetClicks();
        else
            press = (complex, at, point);
    }

    public void Hold(ScreenPoint point)
    {
        if (press is { } held && !Near(point, held.Point))
            ForgetClicks();
    }

    public bool Release()
    {
        if (press is not { } click)
            return false;
        press = null;
        return Click(click.Complex, click.At, click.Point, partsShown: false);
    }

    public void ForgetClicks() => lastClick = press = null;

    static bool Near(ScreenPoint a, ScreenPoint b) =>
        Math.Abs(a.X - b.X) <= DoubleClickPixels && Math.Abs(a.Y - b.Y) <= DoubleClickPixels;

    public void Fold() => Key = null;
}

public readonly struct PartMarker
{
    public PartMarker(int index, WorldPoint spot, ScreenPoint at, bool selected)
    {
        Index = index;
        Spot = spot;
        At = at;
        Selected = selected;
    }

    public int Index { get; }
    public WorldPoint Spot { get; }
    public ScreenPoint At { get; }
    public bool Selected { get; }
}

public sealed class ShownPartMarker
{
    internal ShownPartMarker(int index, ScreenPoint? movedTo, IReadOnlyList<int> sharing)
    {
        Index = index;
        MovedTo = movedTo;
        Sharing = sharing;
    }

    public int Index { get; }
    public ScreenPoint? MovedTo { get; }
    public IReadOnlyList<int> Sharing { get; }
}

public static class PartMarkers
{
    const double SameSpotMeters = .25;

    public static IReadOnlyList<ShownPartMarker> Shown(
        IEnumerable<PartMarker> parts,
        (WorldPoint Spot, ScreenPoint At)? whole
    )
    {
        var spots = new List<List<PartMarker>>();
        foreach (var part in parts.OrderByDescending(part => part.Selected))
        {
            var spot = spots.Find(held => SameSpot(held[0].Spot, part.Spot));
            if (spot == null)
                spots.Add(new List<PartMarker> { part });
            else
                spot.Add(part);
        }
        var shown = new List<ShownPartMarker>();
        var taken = new List<ScreenPoint>();
        if (whole is { } drawn)
            taken.Add(drawn.At);
        foreach (var spot in spots)
        {
            var first = spot[0];
            ScreenPoint? beside =
                whole is { } covering && SameSpot(covering.Spot, first.Spot)
                    ? new ScreenPoint(
                        covering.At.X + ObjectMarkingGeometry.MarkerSize + ObjectMarkingGeometry.Margin,
                        covering.At.Y
                    )
                    : null;
            var at = beside ?? first.At;
            if (!first.Selected && taken.Any(other => Covers(other, at)))
                continue;
            taken.Add(at);
            shown.Add(new ShownPartMarker(first.Index, beside, spot.Skip(1).Select(part => part.Index).ToArray()));
        }
        return shown;
    }

    static bool SameSpot(WorldPoint a, WorldPoint b)
    {
        double x = a.X - b.X,
            y = a.Y - b.Y,
            z = a.Z - b.Z;
        return x * x + y * y + z * z <= SameSpotMeters * SameSpotMeters;
    }

    static bool Covers(ScreenPoint a, ScreenPoint b) =>
        Math.Abs(a.X - b.X) < ObjectMarkingGeometry.MarkerSize
        && Math.Abs(a.Y - b.Y) < ObjectMarkingGeometry.MarkerSize;
}
