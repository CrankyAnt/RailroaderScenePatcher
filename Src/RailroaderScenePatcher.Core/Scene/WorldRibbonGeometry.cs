// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene;

public readonly struct WorldPoint
{
    public WorldPoint(double x, double y, double z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public double X { get; }
    public double Y { get; }
    public double Z { get; }
}

public readonly struct ClipPoint
{
    public ClipPoint(double x, double y, double z, double w)
    {
        X = x;
        Y = y;
        Z = z;
        W = w;
    }

    public double X { get; }
    public double Y { get; }
    public double Z { get; }
    public double W { get; }
}

public static class WorldRibbonGeometry
{
    internal const int Planes = 6;

    internal static bool OutsideBox(
        double minX,
        double minY,
        double minZ,
        double maxX,
        double maxY,
        double maxZ,
        Func<WorldPoint, ClipPoint> project
    )
    {
        var corners = new ClipPoint[8];
        for (int i = 0; i < 8; i++)
        {
            var p = project(
                new WorldPoint((i & 1) == 0 ? minX : maxX, (i & 2) == 0 ? minY : maxY, (i & 4) == 0 ? minZ : maxZ)
            );
            if (!Valid(p))
                return false;
            corners[i] = p;
        }
        for (int plane = 0; plane < Planes; plane++)
        {
            bool outside = true;
            for (int i = 0; i < 8; i++)
                if (Distance(corners[i], plane) >= 0)
                {
                    outside = false;
                    break;
                }
            if (outside)
                return true;
        }
        return false;
    }

    internal static List<ScreenPoint> Hull(List<ScreenPoint> points)
    {
        if (points.Count < 3)
            return points;
        var hull = new List<ScreenPoint>();
        Hull(points, hull);
        return hull;
    }

    internal static void Hull(List<ScreenPoint> points, List<ScreenPoint> hull)
    {
        hull.Clear();
        if (points.Count < 3)
            return;
        points.Sort((a, b) => a.X == b.X ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
        foreach (var p in points)
        {
            while (hull.Count >= 2 && Cross(hull[hull.Count - 2], hull[hull.Count - 1], p) <= 0)
                hull.RemoveAt(hull.Count - 1);
            hull.Add(p);
        }
        int lower = hull.Count;
        for (int i = points.Count - 2; i >= 0; i--)
        {
            var p = points[i];
            while (hull.Count > lower && Cross(hull[hull.Count - 2], hull[hull.Count - 1], p) <= 0)
                hull.RemoveAt(hull.Count - 1);
            hull.Add(p);
        }
        hull.RemoveAt(hull.Count - 1);
    }

    internal static double Cross(ScreenPoint a, ScreenPoint b, ScreenPoint c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    internal static List<ClipPoint> ClipPolygon(List<ClipPoint> polygon, int plane)
    {
        var output = new List<ClipPoint>();
        ClipPolygon(polygon, plane, output);
        return output;
    }

    internal static void ClipPolygon(List<ClipPoint> polygon, int plane, List<ClipPoint> output)
    {
        output.Clear();
        if (polygon.Count == 0)
            return;
        var previous = polygon[polygon.Count - 1];
        double pd = Distance(previous, plane);
        foreach (var current in polygon)
        {
            double cd = Distance(current, plane);
            if ((pd >= 0) != (cd >= 0))
                output.Add(Lerp(previous, current, pd / (pd - cd)));
            if (cd >= 0)
                output.Add(current);
            previous = current;
            pd = cd;
        }
    }

    internal static double Distance(in ClipPoint p, int plane)
    {
        switch (plane)
        {
            case 0:
                return p.W + p.X;
            case 1:
                return p.W - p.X;
            case 2:
                return p.W + p.Y;
            case 3:
                return p.W - p.Y;
            case 4:
                return p.W + p.Z;
            default:
                return p.W - p.Z;
        }
    }

    internal static ClipPoint Lerp(in ClipPoint a, in ClipPoint b, double t) =>
        new ClipPoint(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t, a.W + (b.W - a.W) * t);

    internal static ScreenPoint Screen(in ClipPoint p, ScreenRect v) =>
        new ScreenPoint(v.X + (p.X / p.W + 1) * v.Width / 2, v.Y + (1 - p.Y / p.W) * v.Height / 2);

    internal static WorldPoint Mid(WorldPoint a, WorldPoint b) =>
        new WorldPoint(a.X / 2 + b.X / 2, a.Y / 2 + b.Y / 2, a.Z / 2 + b.Z / 2);

    internal static bool Valid(WorldPoint p) =>
        PlacementMath.IsFinite(p.X) && PlacementMath.IsFinite(p.Y) && PlacementMath.IsFinite(p.Z);

    internal static bool Valid(in ClipPoint p) =>
        PlacementMath.IsFinite(p.X)
        && PlacementMath.IsFinite(p.Y)
        && PlacementMath.IsFinite(p.Z)
        && PlacementMath.IsFinite(p.W);
}
