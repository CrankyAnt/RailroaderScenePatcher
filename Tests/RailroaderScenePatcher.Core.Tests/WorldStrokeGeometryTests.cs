// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Scene;

static class WorldStrokeGeometryTests {
    // capture-f297085c9edf42e1963739d5a18e1294-15654.jsonl, source a9,
    // SHA256 52E561D5CC280C901940B0C04293898AFADB6923496014A47DD279F367E4BBAC.
    // The old first wide draw used destination [596.0106,157.464859,436.648438,101.49192]
    // and beforeDraw matrix [0.661376536,-0.750054,611.207031; 0.750054,0.661376536,-853.4078].
    // Its rotation and destination dimensions support the expected quad below; GUIToScreenPoint
    // and unavailable clip internals do not establish a raster pixel mapping.
    static readonly ScreenRect Panel = new ScreenRect(1660,607,700,660);
    // JSON numbers were serialized from Unity floats; Rect right/bottom use float addition.
    static ScreenRect RecordedZone(double x, double y, double width, double height) {
        float left = (float)x, top = (float)y;
        float right = left + (float)width, bottom = top + (float)height;
        return ScreenRect.FromEdges(left,top,right,bottom);
    }
    static ScreenPoint RecordedPoint(double x, double y) => new ScreenPoint((float)x,(float)y);
    static readonly ScreenRect[] Zones = {
        RecordedZone(604,41.9998779,1956,565.0001), RecordedZone(604,0,1508,41.9998779),
        RecordedZone(0,1267,2560,131), RecordedZone(0,1410,2560,30),
        RecordedZone(0,1398,2440,12), RecordedZone(2530,1398,30,12),
        RecordedZone(0,666,1660,601), RecordedZone(604,607,1056,59),
        RecordedZone(2360,607,200,61), RecordedZone(2360,668,6,2),
        RecordedZone(2500.2002,668,59.7998047,2), RecordedZone(2360,702,200,565),
        RecordedZone(2360,700,6,2), RecordedZone(2500.2002,700,59.7998047,2),
        RecordedZone(2360,670,6,30), RecordedZone(2548,670,12,30)
    };
    static readonly ScreenPoint[] A = { RecordedPoint(1250.75659,250.2107), RecordedPoint(1472.42126,501.5962), RecordedPoint(1902.41382,989.187439), RecordedPoint(58880.59,65616.69) };
    static readonly ScreenPoint[] B = { RecordedPoint(1472.42126,501.5962), RecordedPoint(1902.41382,989.187439), RecordedPoint(2766.59131,1969.13342), RecordedPoint(126044.719,141783.813) };
    static readonly double[] Radii = { (float)50.74596, (float)101.866295, (float)204.492523, (float)123099.414 };
    static double Cross(ScreenPoint a, ScreenPoint b, ScreenPoint c) => (b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
    static double Area(IReadOnlyList<ScreenTriangle> ts) => ts.Sum(t => Math.Abs(Cross(t.A,t.B,t.C))/2);
    static bool InRect(ScreenPoint p, ScreenRect r, double e = 1e-6) => p.X >= r.X-e && p.X <= r.Right+e && p.Y >= r.Y-e && p.Y <= r.Bottom+e;
    static bool Covers(IReadOnlyList<ScreenTriangle> ts, ScreenPoint p) => ts.Any(t => {
        double a = Cross(t.A,t.B,p), b = Cross(t.B,t.C,p), c = Cross(t.C,t.A,p);
        return (a >= -1e-6 && b >= -1e-6 && c >= -1e-6) || (a <= 1e-6 && b <= 1e-6 && c <= 1e-6);
    });
    static void Valid(IReadOnlyList<ScreenTriangle> ts, ScreenRect[] zones) {
        foreach (var t in ts) {
            var vertices = new[] { t.A,t.B,t.C };
            Check(vertices.All(p => !double.IsNaN(p.X) && !double.IsInfinity(p.X) && !double.IsNaN(p.Y) && !double.IsInfinity(p.Y)), "finite vertices");
            Check(Math.Abs(Cross(t.A,t.B,t.C)) > 1e-9, "nondegenerate triangle");
            Check(zones.Any(z => vertices.All(p => InRect(p,z))), "entire triangle belongs to one visible zone");
            var submitted = vertices.Select(p => new ScreenPoint((float)p.X,(float)p.Y)).ToArray();
            Check(submitted.All(p => !double.IsNaN(p.X) && !double.IsInfinity(p.X) && !double.IsNaN(p.Y) && !double.IsInfinity(p.Y)), "submitted float vertices are finite");
            Check(Math.Abs(Cross(submitted[0],submitted[1],submitted[2])) > 0, "submitted float triangle is nondegenerate");
            Check(zones.Any(z => submitted.All(p => InRect(p,z,0))), "submitted float triangle belongs to one visible zone");
        }
    }
    static void Near(double actual, double expected, double tolerance, string message) => Check(Math.Abs(actual-expected) <= tolerance, message + ": " + actual + " expected " + expected);
    static void HasVertex(IReadOnlyList<ScreenTriangle> ts, double x, double y) => Check(ts.Any(t => new[] { t.A,t.B,t.C }.Any(p => Math.Abs(p.X-x)<0.02 && Math.Abs(p.Y-y)<0.02)), "expected quad corner");
    // The spans of overlapping triangles cover each pixel once: a ribbon has one tint however its pieces overlap.
    static void OverlappingTrianglesCoverEachPixelOnce() {
        ScreenTriangle T(double ax, double ay, double bx, double by, double cx, double cy) => new ScreenTriangle(new ScreenPoint(ax, ay), new ScreenPoint(bx, by), new ScreenPoint(cx, cy));
        var first = new[] { T(0, 0, 10, 0, 10, 10), T(0, 0, 10, 10, 0, 10) };
        var second = new[] { T(5, 0, 15, 0, 15, 10), T(5, 0, 15, 10, 5, 10) };
        double SpanArea(IEnumerable<ScreenRect> spans) => spans.Sum(s => s.Width * s.Height);
        var one = WorldStrokeGeometry.Coverage(first); var both = WorldStrokeGeometry.Coverage(first.Concat(second));
        Check(Math.Abs(SpanArea(one) - 100) <= 0.001, "one square covers its own area");
        Check(Math.Abs(SpanArea(both) - 150) <= 0.001 && both.Count == 10 && both.All(s => s.Height == 1 && s.X == 0 && s.Right == 15), "overlapping squares merge per row");
        var apart = WorldStrokeGeometry.Coverage(first.Concat(new[] { T(30, 0, 40, 0, 40, 10), T(30, 0, 40, 10, 30, 10) }));
        Check(apart.Count == 20 && Math.Abs(SpanArea(apart) - 200) <= 0.001, "separate pieces keep separate spans");
        Check(WorldStrokeGeometry.Coverage(Array.Empty<ScreenTriangle>()).Count == 0
            && WorldStrokeGeometry.Coverage(null).Count == 0
            && WorldStrokeGeometry.Coverage(new[] { T(0, 0, 10, 0, 20, 0) }).Count == 0, "empty or degenerate triangles cover nothing");
    }
    public static void Run() {
        OverlappingTrianglesCoverEachPixelOnce();
        foreach (var zone in Zones)
            Check(Math.Min(zone.Right, Panel.Right) <= Math.Max(zone.X, Panel.X) || Math.Min(zone.Bottom, Panel.Bottom) <= Math.Max(zone.Y, Panel.Y), "recorded zone excludes panel");
        Near(B[0].X - A[0].X, 335.156525 * 0.661376536, 0.02, "captured rotation x");
        Near(B[0].Y - A[0].Y, 335.156525 * 0.750054, 0.02, "captured rotation y");
        Near(436.648438 * 101.49192, 44316.28894, 0.01, "captured destination area");

        var all = new[] { new ScreenRect(-1000, -1000, 5000, 5000) };
        var wide = WorldStrokeGeometry.Triangulate(A[0], B[0], Radii[0], true, all);
        Valid(wide, all);
        double left = 596.0106 + 604, top = 157.464859 + 41.9998779;
        foreach (var (x, y) in new[] { (left, top), (left + 436.648438, top), (left + 436.648438, top + 101.49192), (left, top + 101.49192) })
            HasVertex(wide, 0.661376536 * x - 0.750054 * y + 611.207031, 0.750054 * x + 0.661376536 * y - 853.4078);
        foreach (var (x, y) in new[] { (1255.25661, 178.58630), (1544.04566, 506.09622), (1467.92124, 573.22060), (1179.13219, 245.71068) })
            HasVertex(wide, x, y);
        Near(Area(wide), 44316.28894, 0.1, "recorded wide quad area including end extensions");
        var center = WorldStrokeGeometry.Triangulate(A[0], B[0], 1, false, all);
        Valid(center, all); Near(Area(center), 670.31305, 0.06, "recorded centerline area without extensions");

        for (int i = 0; i < A.Length; i++) {
            foreach (bool extended in new[] { true, false }) {
                var tris = WorldStrokeGeometry.Triangulate(A[i], B[i], extended ? Radii[i] : 1, extended, Zones);
                Valid(tris, Zones);
                Check(!tris.Any(t => InRect(t.A, Panel, -1e-6) || InRect(t.B, Panel, -1e-6) || InRect(t.C, Panel, -1e-6)), "no panel interior vertices");
                if (i < 3) Check(Area(tris) > 0, "recorded exposed world remains visible");
            }
        }
        var huge = WorldStrokeGeometry.Triangulate(A[3], B[3], Radii[3], true, Zones);
        foreach (var zone in Zones) Check(Covers(huge, new ScreenPoint(zone.X + zone.Width / 2, zone.Y + zone.Height / 2)), "huge radius covers each visible zone");
        Near(Area(huge), Zones.Sum(z => z.Width * z.Height), 0.1, "huge radius covers visible zone area");

        var unit = new[] { new ScreenRect(0, 0, 10, 10) };
        foreach (var (a, b, r, ext, zs, expArea, hit, label) in new[] {
            (new ScreenPoint(-5, 5), new ScreenPoint(15, 5), 2.0, false, unit, 40.0, (ScreenPoint?)new ScreenPoint(5, 6.5), "crossing retains full width"),
            (new ScreenPoint(15, 5), new ScreenPoint(-5, 5), 2.0, false, unit, 40.0, (ScreenPoint?)null, "reversed endpoints"),
            (new ScreenPoint(2, 5), new ScreenPoint(4, 5), 2.0, true, unit, 24.0, (ScreenPoint?)new ScreenPoint(0.5, 5), "extended end caps"),
            (new ScreenPoint(5, 5), new ScreenPoint(5, 5), 2.0, true, unit, 16.0, (ScreenPoint?)null, "zero-length wide stroke is square"),
            (new ScreenPoint(5, 5), new ScreenPoint(5, 5), 1.0, false, unit, 0.0, (ScreenPoint?)null, "zero-length centerline is empty"),
            (new ScreenPoint(-2, -2), new ScreenPoint(-2, 0), 2.0, false, unit, 0.0, (ScreenPoint?)null, "boundary contact has no area"),
            (new ScreenPoint(-2, -2), new ScreenPoint(-2, -2), 2.0, true, unit, 0.0, (ScreenPoint?)null, "corner contact has no area"),
            (A[0], B[0], Radii[0], true, Array.Empty<ScreenRect>(), 0.0, (ScreenPoint?)null, "empty zones")
        }) {
            var tris = WorldStrokeGeometry.Triangulate(a, b, r, ext, zs);
            if (expArea == 0) Check(tris.Count == 0, label);
            else {
                Valid(tris, zs);
                Near(Area(tris), expArea, 1e-6, label);
                if (hit.HasValue) Check(Covers(tris, hit.Value), label + " covers sample");
            }
        }
        Console.WriteLine("PASS: world stroke geometry");
    }
}
