// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.World.Overlay;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // Paints the marks of one frame on the layers of the overlay canvas: track ribbons at the bottom, then frames,
    // helper icons, square markers and labels.
    internal sealed class MarkingPainter {
        const float MarkerEdge = 2f;
        const float StrongMarkerGrowth = 6f;
        const int OutlineWeight = 2;
        const int StrongOutlineWeight = 5;
        const int RouteWeight = 3;
        const int IslandWeight = 5;
        const int EndMarkWeight = 7;
        static readonly Color MarkerDark = new Color(.08f, .08f, .08f, 1f);

        OverlayCanvas labelViewsOn;
        OverlayPool<OverlayLabel> labelViews;
        OverlayCanvas iconsOn;
        OverlayIcons icons;

        internal void Paint(
            List<MarkingShape> shapes, IReadOnlyList<MarkingShape> labels, OverlayCanvas canvas, CoverageRoutes routes, PassView view) {
            PaintTracks(shapes, canvas.Layer(OverlayLayerId.Ribbons), routes, view);
            PaintOutlines(shapes, canvas.Layer(OverlayLayerId.Frames));
            PaintIcons(shapes, canvas);
            PaintMarkers(shapes, canvas.Layer(OverlayLayerId.Markers));
            PaintLabels(labels, canvas);
        }

        static void PaintTracks(List<MarkingShape> shapes, OverlayLayer layer, CoverageRoutes routes, PassView view) {
            if (routes == null && !shapes.Exists(shape => shape.Detailed && shape.HasRibbon)) return;
            var visible = new[] { WorldSpace.WholeScreen() };
            IReadOnlyList<ScreenTriangle> Stroke(IEnumerable<IReadOnlyList<Vector3>> paths, int weight) {
                var strokes = paths.SelectMany(path => PathStroke(path, view, weight));
                return WorldStrokeGeometry.ClipTriangles(strokes, visible);
            }
            var route = routes == null ? null : Stroke(routes.Paths, RouteWeight);
            var island = routes == null || routes.IslandPaths.Length == 0 ? null : Stroke(routes.IslandPaths, IslandWeight);
            layer.Show();
            layer.Shapes.Clear();
            foreach (var shape in shapes.Where(s => s.Detailed && s.Track != null)) {
                var fill = new Color(shape.Color.r, shape.Color.g, shape.Color.b, CommandBand.WorldFill);
                var ribbon = WorldStrokeGeometry.ClipTriangles(shape.Track.Ribbon, visible);
                foreach (var span in WorldStrokeGeometry.Coverage(ribbon)) {
                    layer.Shapes.Quad(WorldSpace.ToUnityRect(span), fill);
                }
                PaintTriangles(layer.Shapes, WorldStrokeGeometry.ClipTriangles(shape.Track.Centerline, visible), shape.Color);
            }
            if (route != null) PaintTriangles(layer.Shapes, route, routes.Color);
            if (island != null) PaintTriangles(layer.Shapes, island, CoverageRoutes.IslandColor);
            if (routes != null) {
                foreach (var mark in routes.EndMarks) {
                    PaintTriangles(layer.Shapes, Stroke(new[] { mark.Path }, EndMarkWeight), mark.Color);
                }
            }
            layer.Shapes.Apply();
            if (route != null) routes.LogDraw(route.Count);
        }

        static IReadOnlyList<ScreenTriangle> PathStroke(IReadOnlyList<Vector3> mapPath, PassView view, int weight) {
            var path = mapPath
                .Select(point => WorldSpace.Point(SceneCoordinates.ToScene(point, view.Origin)))
                .ToArray();
            return WorldRibbonGeometry.ProjectPathStroke(path, view.Projection, view.View, weight);
        }

        static void PaintOutlines(List<MarkingShape> shapes, OverlayLayer layer) {
            var framed = shapes
                .Where(shape => shape.Detailed && IsDrawable(shape.Outline))
                .OrderBy(shape => shape.Strong ? 1 : 0)
                .ToArray();
            if (framed.Length == 0) return;
            var visible = new[] { WorldSpace.WholeScreen() };
            layer.Show();
            layer.Shapes.Clear();
            foreach (var shape in framed) {
                var stroke = ObjectMarkingGeometry.OutlineStroke(shape.Outline, shape.Strong ? StrongOutlineWeight : OutlineWeight);
                PaintTriangles(layer.Shapes, WorldStrokeGeometry.ClipTriangles(stroke, visible), shape.Color);
            }
            layer.Shapes.Apply();
        }

        static bool IsDrawable(IReadOnlyList<ScreenPoint> outline) => outline != null && outline.Count >= 3 && outline.All(IsFinite);

        static bool IsFinite(ScreenPoint point) =>
            !Double.IsNaN(point.X) && !Double.IsInfinity(point.X) && !Double.IsNaN(point.Y) && !Double.IsInfinity(point.Y);

        // Icons have a layer of their own under every square marker, so no icon covers the marker of another object.
        void PaintIcons(List<MarkingShape> shapes, OverlayCanvas canvas) {
            var shown = false;
            foreach (var shape in shapes) {
                if (!shape.Icon.HasValue || shape.Marker.width == 0) continue;
                if (!shown) {
                    shown = true;
                    ShowIconLayer(canvas);
                }
                icons.Add(shape.Icon.Value, shape.Marker.center);
            }
            if (shown) icons.Apply();
        }

        void ShowIconLayer(OverlayCanvas canvas) {
            var layer = canvas.Layer(OverlayLayerId.HelperIcons);
            if (!ReferenceEquals(iconsOn, canvas)) {
                iconsOn = canvas;
                icons = new OverlayIcons(canvas, layer.Root);
            }
            layer.Show();
            icons.Clear();
        }

        // Plain markers lie under detailed ones, and those under the marker of a hovered row.
        static void PaintMarkers(List<MarkingShape> shapes, OverlayLayer layer) {
            layer.Show();
            layer.Shapes.Clear();
            for (var rank = 0; rank <= 2; rank++) {
                foreach (var shape in shapes) {
                    if (CommandBand.DrawRank(shape.Detailed, shape.Strong) == rank) PaintMarker(shape, layer.Shapes);
                }
            }
            layer.Shapes.Apply();
        }

        static void PaintMarker(MarkingShape shape, OverlayShapes mesh) {
            var marker = shape.Marker;
            if (marker.width == 0) return;
            if (shape.Strong) marker = Grown(marker, StrongMarkerGrowth);
            mesh.Quad(marker, shape.Strong ? Color.white : shape.Color);
            mesh.Quad(Grown(marker, -MarkerEdge), shape.Strong ? shape.Color : MarkerDark);
            var symbol = shape.Strong ? MarkerDark : shape.Color;
            foreach (var bar in ObjectMarkingGeometry.MarkerSymbol(shape.Group)) {
                var x = marker.center.x + (float)bar.X;
                var y = marker.center.y + (float)bar.Y;
                mesh.Quad(new Rect(x, y, (float)bar.Width, (float)bar.Height), symbol);
            }
        }

        static Rect Grown(Rect rect, float by) => new Rect(rect.x - by, rect.y - by, rect.width + 2 * by, rect.height + 2 * by);

        void PaintLabels(IReadOnlyList<MarkingShape> labels, OverlayCanvas canvas) {
            var layer = canvas.Layer(OverlayLayerId.Labels);
            if (!ReferenceEquals(labelViewsOn, canvas)) {
                labelViewsOn = canvas;
                labelViews = layer.Pool((host, parent) => new OverlayLabel(host, parent));
            }
            layer.Show();
            labelViews.Begin();
            foreach (var label in labels) {
                labelViews.Next().Set(label.Label, label.Color, label.Text);
            }
            labelViews.End();
        }

        static void PaintTriangles(OverlayShapes mesh, IReadOnlyList<ScreenTriangle> triangles, Color color) {
            foreach (var triangle in triangles) {
                mesh.Triangle(Corner(triangle.A), Corner(triangle.B), Corner(triangle.C), color);
            }
        }

        static Vector2 Corner(ScreenPoint point) => new Vector2((float)point.X, (float)point.Y);
    }
}
