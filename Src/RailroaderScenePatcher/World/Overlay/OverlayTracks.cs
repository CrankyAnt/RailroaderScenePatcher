// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.World.Overlay;

internal sealed class OverlayTracks
{
    const int RouteRadius = 3,
        IslandRadius = 5,
        EndMarkRadius = 7;

    sealed class Ribbon : IOverlayView
    {
        const float FillAlpha = .22f;
        readonly OverlayShapes fill,
            centerline;
        public GameObject Root { get; }

        internal Ribbon(OverlayCanvas canvas, RectTransform parent)
        {
            var root = canvas.Child(parent, "Tracks");
            Root = root.gameObject;
            fill = new OverlayShapes(canvas, canvas.Child(root, "Fill"), merged: true);
            centerline = new OverlayShapes(canvas, canvas.Child(root, "Centerline"));
        }

        internal void Begin()
        {
            fill.Clear();
            centerline.Clear();
        }

        internal void Add(ProjectedWorldRibbon track, Color color)
        {
            fill.Triangles(track.Ribbon, new Color(color.r, color.g, color.b, FillAlpha));
            centerline.Triangles(track.Centerline, color);
        }

        internal void End()
        {
            fill.Apply();
            centerline.Apply();
        }
    }

    readonly OverlayCanvas canvas;
    readonly OverlayLayer layer;
    readonly Ribbon offered;
    readonly OverlayPool<Ribbon> marked;
    readonly OverlayShapes routes;
    readonly List<ScreenTriangle> triangles = new List<ScreenTriangle>();
    IReadOnlyList<object?>? drawnOffers;
    CoverageRoutes? drawnRoutes;
    object? drawnEndMarks;
    ClipView? drawnMap;
    (WorldPoint[] Path, int Radius, Color Color)[] strokes = Array.Empty<(WorldPoint[], int, Color)>();

    internal OverlayTracks(OverlayCanvas canvas)
    {
        this.canvas = canvas;
        layer = canvas.Layer(OverlayLayerId.Ribbons);
        offered = new Ribbon(canvas, layer.Root);
        marked = new OverlayPool<Ribbon>(
            parent => new Ribbon(canvas, parent),
            canvas.Child(layer.Root, "Marked tracks")
        );
        routes = new OverlayShapes(canvas, canvas.Child(layer.Root, "Routes"));
        layer.Hidden = Forget;
    }

    internal bool On(OverlayCanvas surface) => ReferenceEquals(canvas, surface);

    internal void Begin()
    {
        layer.Show();
        marked.Begin();
    }

    internal void Offer<T>(IReadOnlyList<T>? shapes, Func<T, ProjectedWorldRibbon?> trackOf, Color color)
        where T : class?
    {
        if (ReferenceEquals(shapes, drawnOffers))
            return;
        drawnOffers = shapes;
        offered.Begin();
        if (shapes != null)
            foreach (var shape in shapes)
                if (trackOf(shape) is { } track)
                    offered.Add(track, color);
        offered.End();
    }

    internal void Mark(ProjectedWorldRibbon track, Color color)
    {
        var ribbon = marked.Next();
        ribbon.Begin();
        ribbon.Add(track, color);
        ribbon.End();
    }

    internal void Route(CoverageRoutes? shown, ClipView map)
    {
        var same = ReferenceEquals(shown, drawnRoutes) && ReferenceEquals(shown?.EndMarks, drawnEndMarks);
        if (same && (shown == null || ReferenceEquals(map, drawnMap)))
            return;
        if (!same)
            strokes = shown == null ? Array.Empty<(WorldPoint[], int, Color)>() : StrokesOf(shown);
        drawnRoutes = shown;
        drawnEndMarks = shown?.EndMarks;
        drawnMap = map;
        routes.Clear();
        var visible = 0;
        foreach (var (path, radius, color) in strokes)
        {
            triangles.Clear();
            WorldRibbonProjector.Stroke(path, map, radius, triangles);
            routes.Triangles(triangles, color);
            if (radius == RouteRadius)
                visible += triangles.Count;
        }
        routes.Apply();
        shown?.LogDraw(visible);
    }

    internal void End()
    {
        marked.End();
    }

    void Forget()
    {
        drawnOffers = null;
        drawnRoutes = null;
        drawnEndMarks = null;
        drawnMap = null;
        strokes = Array.Empty<(WorldPoint[], int, Color)>();
        offered.Begin();
        offered.End();
        routes.Clear();
        routes.Apply();
    }

    static (WorldPoint[], int, Color)[] StrokesOf(CoverageRoutes routes)
    {
        (WorldPoint[], int, Color) Stroke(IReadOnlyList<Vector3> path, int radius, Color color) =>
            (path.Select(SceneHierarchy.Point).ToArray(), radius, color);
        return routes
            .Paths.Select(path => Stroke(path, RouteRadius, routes.Color))
            .Concat(routes.IslandPaths.Select(path => Stroke(path, IslandRadius, CoverageRoutes.IslandColor)))
            .Concat(routes.EndMarks.Select(mark => Stroke(mark.Path, EndMarkRadius, mark.Color)))
            .ToArray();
    }
}
