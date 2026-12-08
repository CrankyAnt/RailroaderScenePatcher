// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // Projects world curves and paths to screen ribbons: world-wide, but never thinner than a minimum screen width.
    public static class WorldRibbonGeometry {
        public static ProjectedWorldRibbon ProjectCurve(IReadOnlyList<WorldPoint> controls, double worldRadius,
            Func<WorldPoint, ClipPoint> project, ScreenRect viewport, double minimumRadius = 10) {
            if (controls == null) throw new ArgumentNullException(nameof(controls));
            if (project == null) throw new ArgumentNullException(nameof(project));
            if (controls.Count != 4) throw new ArgumentException("A cubic requires four controls", nameof(controls));
            var radii = IsRadius(worldRadius) && IsRadius(minimumRadius);
            if (!radii) throw new ArgumentOutOfRangeException(nameof(worldRadius));
            if (!IsUsable(viewport)) throw new ArgumentOutOfRangeException(nameof(viewport));
            foreach (var p in controls) {
                if (!p.IsFinite) throw new ArgumentOutOfRangeException(nameof(controls));
            }
            var builder = new RibbonBuilder(worldRadius, minimumRadius, project, viewport);
            builder.Subdivide(controls[0], controls[1], controls[2], controls[3], 0);
            return new ProjectedWorldRibbon(builder.Ribbon, builder.Centerline);
        }

        // Screen-space stroke capped at sampled path ends.
        public static IReadOnlyList<ScreenTriangle> ProjectPathStroke(IReadOnlyList<WorldPoint> points,
            Func<WorldPoint, ClipPoint> project, ScreenRect viewport, double radius) {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (project == null) throw new ArgumentNullException(nameof(project));
            var triangles = new List<ScreenTriangle>();
            if (points.Count < 2) return triangles;
            var zones = new[] { viewport };
            var from = project(points[0]);
            for (var i = 1; i < points.Count; i++) {
                var to = project(points[i]);
                if (ClipSpace.TryProjectLine(from, to, viewport, out var start, out var end)) {
                    triangles.AddRange(WorldStrokeGeometry.Triangulate(start, end, radius, false, zones));
                }
                from = to;
            }
            return triangles;
        }

        // Models each straight segment as a degenerate cubic to reuse curve ribbon projection.
        public static ProjectedWorldRibbon ProjectPath(IReadOnlyList<WorldPoint> points, double worldRadius,
            Func<WorldPoint, ClipPoint> project, ScreenRect viewport, double minimumRadius = 10) {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (points.Count < 2) throw new ArgumentException("A path requires two points", nameof(points));
            var ribbon = new List<ScreenTriangle>();
            var centerline = new List<ScreenTriangle>();
            for (var i = 0; i + 1 < points.Count; i++) {
                var controls = StraightCubic(points[i], points[i + 1]);
                var piece = ProjectCurve(controls, worldRadius, project, viewport, minimumRadius);
                ribbon.AddRange(piece.Ribbon);
                centerline.AddRange(piece.Centerline);
            }
            return new ProjectedWorldRibbon(ribbon, centerline);
        }

        static bool IsRadius(double radius) => PlacementMath.IsFinite(radius) && radius >= 0;

        static bool IsUsable(ScreenRect viewport) {
            var edges = new[] { viewport.X, viewport.Y, viewport.Right, viewport.Bottom };
            return edges.All(PlacementMath.IsFinite) && viewport.Width > 0 && viewport.Height > 0;
        }

        // The cubic controls of the straight segment from a to b.
        static WorldPoint[] StraightCubic(WorldPoint a, WorldPoint b) {
            WorldPoint At(double t) => new WorldPoint(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
            return new[] { a, At(1.0 / 3), At(2.0 / 3), b };
        }

        // Collects one curve's ribbon and centerline triangles while it splits the curve into screen-flat pieces.
        sealed class RibbonBuilder {
            // Splits stop at this depth even when a piece is not flat yet.
            const int MaxDepth = 10;
            readonly double radius, minimum;
            readonly Func<WorldPoint, ClipPoint> project;
            readonly ScreenRect viewport;

            internal RibbonBuilder(double radius, double minimum, Func<WorldPoint, ClipPoint> project, ScreenRect viewport) {
                this.radius = radius;
                this.minimum = minimum;
                this.project = project;
                this.viewport = viewport;
            }

            internal List<ScreenTriangle> Ribbon { get; } = new List<ScreenTriangle>();
            internal List<ScreenTriangle> Centerline { get; } = new List<ScreenTriangle>();

            // Splits the cubic a, b, c, d at its middle until each piece projects flat, then adds each piece.
            internal void Subdivide(WorldPoint a, WorldPoint b, WorldPoint c, WorldPoint d, int depth) {
                if (OutsideBounds(a, b, c, d)) return;
                var ab = Mid(a, b);
                var bc = Mid(b, c);
                var cd = Mid(c, d);
                var abc = Mid(ab, bc);
                var bcd = Mid(bc, cd);
                var mid = Mid(abc, bcd);
                if (depth < MaxDepth && !Flat(a, b, c, d)) {
                    Subdivide(a, ab, abc, mid, depth + 1);
                    Subdivide(mid, bcd, cd, d, depth + 1);
                    return;
                }
                AddLeaf(a, d);
            }

            bool OutsideBounds(WorldPoint a, WorldPoint b, WorldPoint c, WorldPoint d) {
                // Both square end extensions and side offsets fit inside this expansion.
                var e = radius * 2;
                var minX = Math.Min(Math.Min(a.X, b.X), Math.Min(c.X, d.X)) - e;
                var maxX = Math.Max(Math.Max(a.X, b.X), Math.Max(c.X, d.X)) + e;
                var minY = Math.Min(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)) - e;
                var maxY = Math.Max(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y)) + e;
                var minZ = Math.Min(Math.Min(a.Z, b.Z), Math.Min(c.Z, d.Z)) - e;
                var maxZ = Math.Max(Math.Max(a.Z, b.Z), Math.Max(c.Z, d.Z)) + e;
                return ClipSpace.OutsideBox(minX, minY, minZ, maxX, maxY, maxZ, project);
            }

            // Subdivides until control points project within 1 px of the chord.
            bool Flat(WorldPoint a, WorldPoint b, WorldPoint c, WorldPoint d) {
                var clips = new[] { project(a), project(b), project(c), project(d) };
                if (clips.Any(p => !p.IsFinite) || clips.Any(p => p.W <= 0)) return false;
                var screen = clips
                    .Select(p => ClipSpace.Screen(p, viewport))
                    .ToArray();
                var start = screen[0];
                var end = screen[3];
                return DistanceToSegment(screen[1], start, end) <= 1 && DistanceToSegment(screen[2], start, end) <= 1;
            }

            // Adds the ribbon piece from a to d: the hull of its world quad and its minimum-width screen stroke.
            void AddLeaf(WorldPoint a, WorldPoint d) {
                var points = new List<ScreenPoint>();
                AddWorldQuad(a, d, points);
                AddScreenStroke(a, d, points);
                var hull = ConvexHull.Hull(points);
                if (hull.Count < 3) return;
                var fan = new List<ScreenTriangle>();
                for (int i = 1; i + 1 < hull.Count; i++) fan.Add(new ScreenTriangle(hull[0], hull[i], hull[i + 1]));
                Ribbon.AddRange(WorldStrokeGeometry.ClipTriangles(fan, new[] { viewport }));
            }

            // The square-ended world quad of the ribbon radius around a to d, clipped to the view.
            void AddWorldQuad(WorldPoint a, WorldPoint d, List<ScreenPoint> points) {
                double dx = d.X - a.X, dy = d.Y - a.Y, dz = d.Z - a.Z;
                var length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                var ux = length == 0 ? 1 : dx / length;
                var uy = length == 0 ? 0 : dy / length;
                var uz = length == 0 ? 0 : dz / length;
                double sx = uz, sz = -ux;
                var polygon = new List<ClipPoint> {
                    project(Offset(a, -ux * radius + sx * radius, -uy * radius, -uz * radius + sz * radius)),
                    project(Offset(d, ux * radius + sx * radius, uy * radius, uz * radius + sz * radius)),
                    project(Offset(d, ux * radius - sx * radius, uy * radius, uz * radius - sz * radius)),
                    project(Offset(a, -ux * radius - sx * radius, -uy * radius, -uz * radius - sz * radius))
                };
                if (polygon.Any(p => !p.IsFinite)) return;
                for (int plane = 0; plane < 6; plane++) polygon = ClipSpace.ClipPolygon(polygon, plane);
                foreach (var p in polygon) {
                    if (p.W > 0) points.Add(ClipSpace.Screen(p, viewport));
                }
            }

            // The screen stroke of the minimum radius from a to d, so a far ribbon stays visible; also adds the centerline.
            void AddScreenStroke(WorldPoint a, WorldPoint d, List<ScreenPoint> points) {
                if (!ClipSpace.TryProjectLine(project(a), project(d), viewport, out var start, out var end)) return;
                var zones = new[] { viewport };
                foreach (var t in WorldStrokeGeometry.Triangulate(start, end, minimum, true, zones)) {
                    points.Add(t.A);
                    points.Add(t.B);
                    points.Add(t.C);
                }
                Centerline.AddRange(WorldStrokeGeometry.Triangulate(start, end, 1, false, zones));
            }

            static double DistanceToSegment(ScreenPoint p, ScreenPoint a, ScreenPoint b) {
                double dx = b.X - a.X, dy = b.Y - a.Y, length2 = dx * dx + dy * dy;
                var t = length2 == 0 ? 0 : Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length2));
                double x = p.X - (a.X + t * dx), y = p.Y - (a.Y + t * dy);
                return Math.Sqrt(x * x + y * y);
            }

            static WorldPoint Mid(WorldPoint a, WorldPoint b) => new WorldPoint(a.X / 2 + b.X / 2, a.Y / 2 + b.Y / 2, a.Z / 2 + b.Z / 2);

            static WorldPoint Offset(WorldPoint p, double x, double y, double z) => new WorldPoint(p.X + x, p.Y + y, p.Z + z);
        }
    }

    // A world ribbon on screen: its fill triangles, its centerline triangles and a hit test.
    public sealed class ProjectedWorldRibbon {
        internal ProjectedWorldRibbon(List<ScreenTriangle> ribbon, List<ScreenTriangle> centerline) {
            Ribbon = ribbon;
            Centerline = centerline;
        }

        public IReadOnlyList<ScreenTriangle> Ribbon { get; }
        public IReadOnlyList<ScreenTriangle> Centerline { get; }

        public bool Contains(ScreenPoint point) {
            foreach (var t in Ribbon) {
                if (InTriangle(t, point)) return true;
            }
            return false;
        }

        // Inside or on the edge, whichever way the triangle winds.
        static bool InTriangle(ScreenTriangle t, ScreenPoint point) {
            var a = ConvexHull.Cross(t.A, t.B, point);
            var b = ConvexHull.Cross(t.B, t.C, point);
            var c = ConvexHull.Cross(t.C, t.A, point);
            return (a >= 0 && b >= 0 && c >= 0) || (a <= 0 && b <= 0 && c <= 0);
        }
    }
}
