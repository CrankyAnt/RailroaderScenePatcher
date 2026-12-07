// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // Produces final screen-space float triangles for GL; visibleZones never alter hit geometry.
    public static class WorldStrokeGeometry {
        public static IReadOnlyList<ScreenTriangle> Triangulate(ScreenPoint a, ScreenPoint b, double radius,
            bool extend, IEnumerable<ScreenRect> visibleZones) {
            if (visibleZones == null) throw new ArgumentNullException(nameof(visibleZones));
            var finite = Finite(a.X) && Finite(a.Y) && Finite(b.X) && Finite(b.Y) && Finite(radius);
            if (!finite || radius < 0) {
                throw new ArgumentOutOfRangeException(nameof(radius),
                    "World stroke coordinates and radius must be finite; radius must be nonnegative");
            }
            var triangles = new List<ScreenTriangle>();
            if (radius == 0) return triangles;
            double dx = b.X - a.X, dy = b.Y - a.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length == 0 && !extend) return triangles;
            var quad = Quad(a, b, radius, extend, dx, dy, length);
            foreach (var zone in visibleZones) {
                if (!HasFiniteEdges(zone)) {
                    throw new ArgumentOutOfRangeException(nameof(visibleZones), "Visible screen edges must be finite");
                }
                if (zone.Width <= 0 || zone.Height <= 0) continue;
                AddClipped(quad, zone, triangles);
            }
            return triangles;
        }

        public static IReadOnlyList<ScreenTriangle> ClipTriangles(IEnumerable<ScreenTriangle> source,
            IEnumerable<ScreenRect> visibleZones) {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (visibleZones == null) throw new ArgumentNullException(nameof(visibleZones));
            var zones = new List<ScreenRect>(visibleZones);
            var result = new List<ScreenTriangle>();
            foreach (var triangle in source) {
                foreach (var zone in zones) {
                    if (!HasFiniteEdges(zone)) throw new ArgumentOutOfRangeException(nameof(visibleZones));
                    if (zone.Width <= 0 || zone.Height <= 0) continue;
                    AddClipped(new List<ScreenPoint> { triangle.A, triangle.B, triangle.C }, zone, result);
                }
            }
            return result;
        }

        // The stroke's quad from a to b, radius wide on each side and, when extended, radius longer at each end.
        static List<ScreenPoint> Quad(ScreenPoint a, ScreenPoint b, double radius, bool extend, double dx, double dy, double length) {
            var ux = length == 0 ? 1 : dx / length;
            var uy = length == 0 ? 0 : dy / length;
            var end = extend ? radius : 0;
            return new List<ScreenPoint> {
                new ScreenPoint(a.X - ux * end + uy * radius, a.Y - uy * end - ux * radius),
                new ScreenPoint(b.X + ux * end + uy * radius, b.Y + uy * end - ux * radius),
                new ScreenPoint(b.X + ux * end - uy * radius, b.Y + uy * end + ux * radius),
                new ScreenPoint(a.X - ux * end - uy * radius, a.Y - uy * end + ux * radius)
            };
        }

        static bool HasFiniteEdges(ScreenRect zone) => Finite(zone.X) && Finite(zone.Y) && Finite(zone.Right) && Finite(zone.Bottom);

        // Clips a polygon to one zone and fans it into the triangles that survive float conversion.
        static void AddClipped(List<ScreenPoint> polygon, ScreenRect zone, List<ScreenTriangle> triangles) {
            polygon = Clip(polygon, true, zone.X, true);
            polygon = Clip(polygon, true, zone.Right, false);
            polygon = Clip(polygon, false, zone.Y, true);
            polygon = Clip(polygon, false, zone.Bottom, false);
            if (polygon.Count < 3) return;
            var first = Submitted(polygon[0]);
            for (int i = 1; i + 1 < polygon.Count; i++) {
                var second = Submitted(polygon[i]);
                var third = Submitted(polygon[i + 1]);
                // Drop zero-area triangles after float conversion, including boundary-only contact.
                var area = (second.X - first.X) * (third.Y - first.Y) - (second.Y - first.Y) * (third.X - first.X);
                if (area != 0) triangles.Add(new ScreenTriangle(first, second, third));
            }
        }

        static bool Finite(double value) => PlacementMath.IsFinite(value);

        static ScreenPoint Submitted(ScreenPoint point) => new ScreenPoint((float)point.X, (float)point.Y);

        // The part of the polygon on the inner side of one screen edge: x or y at least, or at most, the edge.
        static List<ScreenPoint> Clip(List<ScreenPoint> polygon, bool xAxis, double edge, bool greater) {
            var result = new List<ScreenPoint>();
            if (polygon.Count == 0) return result;
            var previous = polygon[polygon.Count - 1];
            var previousCoordinate = xAxis ? previous.X : previous.Y;
            var previousInside = greater ? previousCoordinate >= edge : previousCoordinate <= edge;
            foreach (var current in polygon) {
                var coordinate = xAxis ? current.X : current.Y;
                var inside = greater ? coordinate >= edge : coordinate <= edge;
                if (inside != previousInside) {
                    var t = (edge - previousCoordinate) / (coordinate - previousCoordinate);
                    result.Add(xAxis
                        ? new ScreenPoint(edge, previous.Y + t * (current.Y - previous.Y))
                        : new ScreenPoint(previous.X + t * (current.X - previous.X), edge));
                }
                if (inside) result.Add(current);
                previous = current;
                previousCoordinate = coordinate;
                previousInside = inside;
            }
            return result;
        }
    }
}
