// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene;

public sealed class HelperMarking
{
    internal HelperMarking(
        WorldPoint pivot,
        ScreenPoint? marker,
        ScreenRect? frame,
        IReadOnlyList<ScreenPoint>? outline,
        double distance,
        bool colliderFrame
    )
    {
        Pivot = pivot;
        Marker = marker;
        Frame = frame;
        Outline = outline;
        Distance = distance;
        ColliderFrame = colliderFrame;
    }

    public WorldPoint Pivot { get; }
    public ScreenPoint? Marker { get; }
    public ScreenRect? Frame { get; }
    public IReadOnlyList<ScreenPoint>? Outline { get; }
    public bool ColliderFrame { get; }
    public double Distance { get; }
}

public readonly struct HelperCollider
{
    public HelperCollider(bool enabled, bool trigger, bool terrain, IReadOnlyList<MarkingLink>? chain)
    {
        Enabled = enabled;
        Trigger = trigger;
        Terrain = terrain;
        Chain = chain;
    }

    public bool Enabled { get; }
    public bool Trigger { get; }
    public bool Terrain { get; }
    public IReadOnlyList<MarkingLink>? Chain { get; }
}

public static class HelperMarkers
{
    public static bool Shows(ObjectMarkingFrame renderers, bool waits, int unseen) =>
        !waits && unseen == 0 && (renderers == null || !renderers.Bounds.HasValue);

    public static IReadOnlyList<int> Framing(IReadOnlyList<HelperCollider> colliders)
    {
        var counted = new List<int>();
        if (colliders == null)
            return counted;
        for (var i = 0; i < colliders.Count; i++)
            if (
                !colliders[i].Terrain && ObjectMarkingGeometry.Outlines(colliders[i].Enabled, false, colliders[i].Chain)
            )
                counted.Add(i);
        var solid = counted.Where(i => !colliders[i].Trigger).ToList();
        return solid.Count != 0 ? solid : counted;
    }

    public static IReadOnlyList<ObjectMarkingBox> ColliderBoxes(
        IReadOnlyList<int> framing,
        Func<int, IReadOnlyList<WorldPoint>?> corners
    )
    {
        if (corners == null)
            throw new ArgumentNullException(nameof(corners));
        var boxes = new List<ObjectMarkingBox>();
        foreach (var index in framing ?? Array.Empty<int>())
        {
            IReadOnlyList<WorldPoint>? box;
            try
            {
                box = corners(index);
            }
            catch
            {
                continue;
            }
            if (box == null || box.Count != 8)
                continue;
            double minX = box.Min(c => c.X),
                maxX = box.Max(c => c.X),
                minY = box.Min(c => c.Y),
                maxY = box.Max(c => c.Y),
                minZ = box.Min(c => c.Z),
                maxZ = box.Max(c => c.Z);
            boxes.Add(
                new ObjectMarkingBox(
                    new WorldPoint((minX + maxX) / 2, (minY + maxY) / 2, (minZ + maxZ) / 2),
                    new WorldPoint((maxX - minX) / 2, (maxY - minY) / 2, (maxZ - minZ) / 2),
                    box.ToArray()
                )
            );
        }
        return boxes;
    }

    public static HelperMarking Mark(
        WorldPoint pivot,
        WorldPoint camera,
        IReadOnlyList<ObjectMarkingBox> colliders,
        Func<WorldPoint, ClipPoint> project,
        ScreenRect view,
        double frameDistance = ObjectMarkingGeometry.FrameDistance,
        WorldBasis? orientation = null
    )
    {
        if (project == null)
            throw new ArgumentNullException(nameof(project));
        var marker = OnScreen(project(pivot), view);
        var bounds = (colliders ?? Array.Empty<ObjectMarkingBox>())
            .Select(c => new ObjectMarkingBox(c.Center, c.Extents, c.Oriented, ObjectMarkingBoxKind.Mesh, null))
            .ToArray();
        double distance = Distance(pivot, camera);
        if (bounds.Length != 0)
        {
            var framed = ObjectMarkingGeometry.Frame(
                pivot,
                camera,
                bounds,
                project,
                view,
                null,
                frameDistance,
                orientation
            );
            if (framed.Bounds.HasValue)
                distance = framed.Distance;
            if (framed.Frame.HasValue && framed.Outline is { } framedOutline)
                return new HelperMarking(
                    pivot,
                    marker,
                    framed.Frame,
                    ObjectMarkingGeometry.VisibleOutline(framedOutline),
                    distance,
                    true
                );
        }
        if (marker.HasValue && distance <= frameDistance)
        {
            var outline = ObjectMarkingGeometry.MarkerOutline(marker.Value.X, marker.Value.Y);
            var half = ObjectMarkingGeometry.MarkerSize / 2 + ObjectMarkingGeometry.MarkerMargin;
            return new HelperMarking(
                pivot,
                marker,
                ScreenRect.FromEdges(
                    (float)(marker.Value.X - half),
                    (float)(marker.Value.Y - half),
                    (float)(marker.Value.X + half),
                    (float)(marker.Value.Y + half)
                ),
                outline,
                distance,
                false
            );
        }
        return new HelperMarking(pivot, marker, null, null, distance, false);
    }

    static double Distance(WorldPoint a, WorldPoint b)
    {
        double dx = a.X - b.X,
            dy = a.Y - b.Y,
            dz = a.Z - b.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    static ScreenPoint? OnScreen(ClipPoint p, ScreenRect view)
    {
        if (!(p.W > 0) || !Finite(p.X) || !Finite(p.Y) || !Finite(p.W))
            return null;
        double x = view.X + (p.X / p.W + 1) * view.Width / 2,
            y = view.Y + (1 - p.Y / p.W) * view.Height / 2;
        return Finite(x) && Finite(y) ? new ScreenPoint(x, y) : (ScreenPoint?)null;
    }

    static bool Finite(double value) => !Double.IsNaN(value) && !Double.IsInfinity(value);
}
