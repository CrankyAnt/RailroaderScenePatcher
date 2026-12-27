// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene;

public sealed class ProjectedWorldRibbon
{
    internal static readonly ProjectedWorldRibbon Empty = new ProjectedWorldRibbon(
        Array.Empty<ScreenTriangle>(),
        Array.Empty<ScreenTriangle>(),
        null
    );
    readonly ScreenTriangle[] ribbon;
    readonly double left = Double.PositiveInfinity,
        top = Double.PositiveInfinity,
        right = Double.NegativeInfinity,
        bottom = Double.NegativeInfinity;

    internal ProjectedWorldRibbon(ScreenTriangle[] ribbon, ScreenTriangle[] centerline, ScreenPoint? middle)
    {
        this.ribbon = ribbon;
        Centerline = centerline;
        foreach (var t in ribbon)
        {
            left = Math.Min(left, Math.Min(t.A.X, Math.Min(t.B.X, t.C.X)));
            top = Math.Min(top, Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y)));
            right = Math.Max(right, Math.Max(t.A.X, Math.Max(t.B.X, t.C.X)));
            bottom = Math.Max(bottom, Math.Max(t.A.Y, Math.Max(t.B.Y, t.C.Y)));
        }
        Middle = middle ?? new ScreenPoint((left + right) / 2, (top + bottom) / 2);
    }

    public IReadOnlyList<ScreenTriangle> Ribbon => ribbon;
    public IReadOnlyList<ScreenTriangle> Centerline { get; }
    public ScreenPoint Middle { get; }

    public bool Contains(ScreenPoint point)
    {
        if (!(point.X >= left && point.X <= right && point.Y >= top && point.Y <= bottom))
            return false;
        foreach (var t in ribbon)
        {
            double a = WorldRibbonGeometry.Cross(t.A, t.B, point),
                b = WorldRibbonGeometry.Cross(t.B, t.C, point),
                c = WorldRibbonGeometry.Cross(t.C, t.A, point);
            if ((a >= 0 && b >= 0 && c >= 0) || (a <= 0 && b <= 0 && c <= 0))
                return true;
        }
        return false;
    }
}

public sealed class WorldRibbonProjector
{
    const int DeepestSplit = 10;
    const double CenterlineRadius = 1;

    readonly struct Pen(ClipView view, double worldRadius, double screenRadius)
    {
        internal readonly ClipView View = view;
        internal readonly double WorldRadius = worldRadius,
            ScreenRadius = screenRadius;
    }

    readonly struct Node(WorldPoint at, ClipPoint clip)
    {
        internal readonly WorldPoint At = at;
        internal readonly ClipPoint Clip = clip;

        internal static Node Between(in Node a, in Node b) =>
            new Node(
                WorldRibbonGeometry.Mid(a.At, b.At),
                new ClipPoint(
                    (a.Clip.X + b.Clip.X) / 2,
                    (a.Clip.Y + b.Clip.Y) / 2,
                    (a.Clip.Z + b.Clip.Z) / 2,
                    (a.Clip.W + b.Clip.W) / 2
                )
            );
    }

    readonly List<ScreenTriangle> ribbon = new List<ScreenTriangle>(),
        centerline = new List<ScreenTriangle>();
    readonly List<(ScreenPoint Start, ScreenPoint End)> lines = new List<(ScreenPoint, ScreenPoint)>();
    readonly List<ScreenPoint> points = new List<ScreenPoint>(),
        hull = new List<ScreenPoint>();
    readonly ClipPoint[] corners = new ClipPoint[4];
    List<ClipPoint> polygon = new List<ClipPoint>(),
        clipped = new List<ClipPoint>();

    public ProjectedWorldRibbon Curve(
        WorldPoint a,
        WorldPoint b,
        WorldPoint c,
        WorldPoint d,
        double worldRadius,
        ClipView view,
        double screenRadius
    )
    {
        var pen = new Pen(view, worldRadius, screenRadius);
        Node start = At(a, view),
            startHandle = At(b, view),
            endHandle = At(c, view),
            end = At(d, view);
        if (Valid(start) && Valid(startHandle) && Valid(endHandle) && Valid(end))
            Split(start, startHandle, endHandle, end, 0, pen);
        return TakeResult();
    }

    public ProjectedWorldRibbon Path(
        IReadOnlyList<WorldPoint> path,
        double worldRadius,
        ClipView view,
        double screenRadius
    )
    {
        var pen = new Pen(view, worldRadius, screenRadius);
        for (var i = 0; i + 1 < path.Count; i++)
        {
            Node from = At(path[i], view),
                to = At(path[i + 1], view);
            if (Valid(from) && Valid(to) && !Outside(from, from, to, to, pen))
                Leaf(from, to, pen);
        }
        return TakeResult();
    }

    public static void Stroke(
        IReadOnlyList<WorldPoint> path,
        ClipView view,
        double screenRadius,
        List<ScreenTriangle> triangles
    )
    {
        if (path.Count < 2)
            return;
        var from = view.Clip(path[0]);
        for (var i = 1; i < path.Count; i++)
        {
            var to = view.Clip(path[i]);
            if (TryLine(from, to, view.Viewport, out var start, out var end))
                Bar(start, end, screenRadius, 0, triangles);
            from = to;
        }
    }

    static Node At(WorldPoint point, ClipView view) => new Node(point, view.Clip(point));

    static bool Valid(in Node node) => WorldRibbonGeometry.Valid(node.Clip);

    ProjectedWorldRibbon TakeResult()
    {
        if (ribbon.Count == 0 && centerline.Count == 0)
            return ProjectedWorldRibbon.Empty;
        var taken = new ProjectedWorldRibbon(ribbon.ToArray(), centerline.ToArray(), MiddleOfLines());
        ribbon.Clear();
        centerline.Clear();
        lines.Clear();
        return taken;
    }

    ScreenPoint? MiddleOfLines()
    {
        var left = 0.0;
        foreach (var (start, end) in lines)
            left += Along(start, end).Length / 2;
        foreach (var (start, end) in lines)
        {
            var (x, y, length) = Along(start, end);
            if (left <= length)
                return new ScreenPoint(start.X + x * left, start.Y + y * left);
            left -= length;
        }
        return lines.Count == 0 ? null : lines[lines.Count - 1].End;
    }

    void Split(in Node a, in Node b, in Node c, in Node d, int depth, in Pen pen)
    {
        if (Outside(a, b, c, d, pen))
            return;
        if (depth == DeepestSplit || Flat(a.Clip, b.Clip, c.Clip, d.Clip, pen.View.Viewport))
        {
            Leaf(a, d, pen);
            return;
        }
        Node ab = Node.Between(a, b),
            bc = Node.Between(b, c),
            cd = Node.Between(c, d),
            abc = Node.Between(ab, bc),
            bcd = Node.Between(bc, cd),
            middle = Node.Between(abc, bcd);
        Split(a, ab, abc, middle, depth + 1, pen);
        Split(middle, bcd, cd, d, depth + 1, pen);
    }

    static bool Outside(in Node a, in Node b, in Node c, in Node d, in Pen pen)
    {
        for (var plane = 0; plane < WorldRibbonGeometry.Planes; plane++)
        {
            var edge = -pen.View.Reach(plane, 2 * pen.WorldRadius);
            if (
                WorldRibbonGeometry.Distance(a.Clip, plane) < edge
                && WorldRibbonGeometry.Distance(b.Clip, plane) < edge
                && WorldRibbonGeometry.Distance(c.Clip, plane) < edge
                && WorldRibbonGeometry.Distance(d.Clip, plane) < edge
            )
                return true;
        }
        return false;
    }

    static bool Flat(in ClipPoint a, in ClipPoint b, in ClipPoint c, in ClipPoint d, ScreenRect viewport)
    {
        if (a.W <= 0 || b.W <= 0 || c.W <= 0 || d.W <= 0)
            return false;
        ScreenPoint start = WorldRibbonGeometry.Screen(a, viewport),
            end = WorldRibbonGeometry.Screen(d, viewport);
        return DistanceToSegment(WorldRibbonGeometry.Screen(b, viewport), start, end) <= 1
            && DistanceToSegment(WorldRibbonGeometry.Screen(c, viewport), start, end) <= 1;
    }

    static double DistanceToSegment(ScreenPoint p, ScreenPoint a, ScreenPoint b)
    {
        double dx = b.X - a.X,
            dy = b.Y - a.Y,
            length2 = dx * dx + dy * dy;
        double t = length2 == 0 ? 0 : Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length2));
        double x = p.X - (a.X + t * dx),
            y = p.Y - (a.Y + t * dy);
        return Math.Sqrt(x * x + y * y);
    }

    void Leaf(in Node a, in Node d, in Pen pen)
    {
        var viewport = pen.View.Viewport;
        var visible = TryLine(a.Clip, d.Clip, viewport, out var start, out var end);
        if (visible)
        {
            lines.Add((start, end));
            Bar(start, end, CenterlineRadius, 0, centerline);
        }
        points.Clear();
        AddGroundCorners(a.At, d.At, pen);
        if (visible && Covers(start, end, pen.ScreenRadius, points))
        {
            Bar(start, end, pen.ScreenRadius, pen.ScreenRadius, ribbon);
            return;
        }
        if (visible)
        {
            var bar = Corners(start, end, pen.ScreenRadius, pen.ScreenRadius);
            points.Add(bar.A);
            points.Add(bar.B);
            points.Add(bar.C);
            points.Add(bar.D);
        }
        WorldRibbonGeometry.Hull(points, hull);
        for (var i = 1; i + 1 < hull.Count; i++)
            ribbon.Add(new ScreenTriangle(hull[0], hull[i], hull[i + 1]));
    }

    void AddGroundCorners(WorldPoint a, WorldPoint d, in Pen pen)
    {
        var radius = pen.WorldRadius;
        double dx = d.X - a.X,
            dy = d.Y - a.Y,
            dz = d.Z - a.Z,
            length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        double ux = length == 0 ? radius : dx / length * radius,
            uy = length == 0 ? 0 : dy / length * radius,
            uz = length == 0 ? 0 : dz / length * radius;
        corners[0] = pen.View.Clip(new WorldPoint(a.X - ux + uz, a.Y - uy, a.Z - uz - ux));
        corners[1] = pen.View.Clip(new WorldPoint(d.X + ux + uz, d.Y + uy, d.Z + uz - ux));
        corners[2] = pen.View.Clip(new WorldPoint(d.X + ux - uz, d.Y + uy, d.Z + uz + ux));
        corners[3] = pen.View.Clip(new WorldPoint(a.X - ux - uz, a.Y - uy, a.Z - uz + ux));
        polygon.Clear();
        var inside = true;
        foreach (var corner in corners)
        {
            polygon.Add(corner);
            inside &= Inside(corner);
        }
        for (var plane = 0; !inside && plane < WorldRibbonGeometry.Planes; plane++)
        {
            WorldRibbonGeometry.ClipPolygon(polygon, plane, clipped);
            (polygon, clipped) = (clipped, polygon);
        }
        foreach (var corner in polygon)
            if (corner.W > 0)
                points.Add(WorldRibbonGeometry.Screen(corner, pen.View.Viewport));
    }

    static bool Inside(in ClipPoint p) => Math.Abs(p.X) <= p.W && Math.Abs(p.Y) <= p.W && Math.Abs(p.Z) <= p.W;

    static bool Covers(ScreenPoint start, ScreenPoint end, double radius, List<ScreenPoint> points)
    {
        var (ux, uy, length) = Along(start, end);
        foreach (var point in points)
        {
            double x = point.X - start.X,
                y = point.Y - start.Y,
                along = x * ux + y * uy;
            if (along < -radius || along > length + radius || Math.Abs(x * uy - y * ux) > radius)
                return false;
        }
        return true;
    }

    static (double X, double Y, double Length) Along(ScreenPoint start, ScreenPoint end)
    {
        double dx = end.X - start.X,
            dy = end.Y - start.Y,
            length = Math.Sqrt(dx * dx + dy * dy);
        return length == 0 ? (1, 0, 0) : (dx / length, dy / length, length);
    }

    static (ScreenPoint A, ScreenPoint B, ScreenPoint C, ScreenPoint D) Corners(
        ScreenPoint start,
        ScreenPoint end,
        double radius,
        double extension
    )
    {
        var (ux, uy, _) = Along(start, end);
        double ex = ux * extension,
            ey = uy * extension,
            sx = uy * radius,
            sy = -ux * radius;
        return (
            new ScreenPoint(start.X - ex + sx, start.Y - ey + sy),
            new ScreenPoint(end.X + ex + sx, end.Y + ey + sy),
            new ScreenPoint(end.X + ex - sx, end.Y + ey - sy),
            new ScreenPoint(start.X - ex - sx, start.Y - ey - sy)
        );
    }

    static void Bar(ScreenPoint start, ScreenPoint end, double radius, double extension, List<ScreenTriangle> triangles)
    {
        if (extension == 0 && start.X == end.X && start.Y == end.Y)
            return;
        var (a, b, c, d) = Corners(start, end, radius, extension);
        triangles.Add(new ScreenTriangle(a, b, c));
        triangles.Add(new ScreenTriangle(a, c, d));
    }

    static bool TryLine(ClipPoint from, ClipPoint to, ScreenRect viewport, out ScreenPoint start, out ScreenPoint end)
    {
        start = end = default;
        if (!WorldRibbonGeometry.Valid(from) || !WorldRibbonGeometry.Valid(to))
            return false;
        for (var plane = 0; plane < WorldRibbonGeometry.Planes; plane++)
        {
            double a = WorldRibbonGeometry.Distance(from, plane),
                b = WorldRibbonGeometry.Distance(to, plane);
            if (a < 0 && b < 0)
                return false;
            if (a < 0)
                from = WorldRibbonGeometry.Lerp(from, to, a / (a - b));
            else if (b < 0)
                to = WorldRibbonGeometry.Lerp(from, to, a / (a - b));
        }
        if (from.W <= 0 || to.W <= 0)
            return false;
        start = WorldRibbonGeometry.Screen(from, viewport);
        end = WorldRibbonGeometry.Screen(to, viewport);
        return true;
    }
}
