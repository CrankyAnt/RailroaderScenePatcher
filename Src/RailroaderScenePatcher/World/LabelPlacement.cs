// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.World.Overlay;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // Places the labels of the world marks on the screen.
    internal static class LabelPlacement {
        internal static float MaximumWidth => Mathf.Min(480, Screen.width);

        // The parts of the screen that the given rectangles leave free.
        internal static List<Rect> VisibleWorld(IReadOnlyList<Rect> exclusions) {
            var zones = new List<Rect> { new Rect(0, 0, Screen.width, Screen.height) };
            foreach (var block in exclusions) {
                var next = new List<Rect>();
                foreach (var zone in zones) {
                    if (zone.Overlaps(block)) {
                        AddAround(next, zone, block);
                    } else {
                        next.Add(zone);
                    }
                }
                zones = next;
            }
            return zones;
        }

        // The label lies centred under the marker of its shape, clear of the panels, of the labels placed before it and
        // of the square markers that are not at the same spot. Empty when native UI leaves no part of the world visible.
        internal static Rect Place(
            MarkingShape shape, List<MarkingShape> shapes, IReadOnlyList<MarkingShape> placedLabels, IReadOnlyList<Rect> panels,
            List<Rect> zones, OverlayCanvas canvas) {
            if (zones.Count == 0) return default;
            var size = OverlayLabel.Size(canvas, shape.Text, MaximumWidth);
            var placed = placedLabels
                .Select(label => WorldSpace.ToScreenRect(label.Label))
                .ToArray();
            var blocked = panels
                .Select(WorldSpace.ToScreenRect)
                .Concat(OtherMarkers(shape, shapes))
                .Concat(OwnRibbon(shape))
                .ToArray();
            var under = ObjectMarkingGeometry.LabelUnder(
                WorldSpace.ToScreenRect(shape.Marker), size.x, size.y, WorldSpace.WholeScreen(), placed, blocked);
            return WorldSpace.ToUnityRect(under);
        }

        // The parts of the zone above, below, left and right of the block.
        static void AddAround(List<Rect> zones, Rect zone, Rect block) {
            var cut = Rect.MinMaxRect(
                Mathf.Max(zone.xMin, block.xMin), Mathf.Max(zone.yMin, block.yMin),
                Mathf.Min(zone.xMax, block.xMax), Mathf.Min(zone.yMax, block.yMax));
            if (cut.yMin > zone.yMin) zones.Add(Rect.MinMaxRect(zone.xMin, zone.yMin, zone.xMax, cut.yMin));
            if (cut.yMax < zone.yMax) zones.Add(Rect.MinMaxRect(zone.xMin, cut.yMax, zone.xMax, zone.yMax));
            if (cut.xMin > zone.xMin) zones.Add(Rect.MinMaxRect(zone.xMin, cut.yMin, cut.xMin, cut.yMax));
            if (cut.xMax < zone.xMax) zones.Add(Rect.MinMaxRect(cut.xMax, cut.yMin, zone.xMax, cut.yMax));
        }

        static IEnumerable<ScreenRect> OtherMarkers(MarkingShape shape, List<MarkingShape> shapes) {
            var centre = shape.Marker.center;
            bool Elsewhere(MarkingShape other) => (other.Marker.center - centre).sqrMagnitude >= WorldPick.SameSpot * WorldPick.SameSpot;
            return shapes
                .Where(other => !ReferenceEquals(other, shape) && other.HasMarker && Elsewhere(other))
                .Select(other => WorldSpace.ToScreenRect(other.Marker));
        }

        static IEnumerable<ScreenRect> OwnRibbon(MarkingShape shape) {
            if (!shape.LabelClearsTrack || shape.Track == null) return Enumerable.Empty<ScreenRect>();
            return WorldStrokeGeometry
                .ClipTriangles(shape.Track.Ribbon, new[] { WorldSpace.WholeScreen() })
                .Select(Bounds);
        }

        static ScreenRect Bounds(ScreenTriangle t) => ScreenRect.FromEdges(
            (float)Math.Min(t.A.X, Math.Min(t.B.X, t.C.X)), (float)Math.Min(t.A.Y, Math.Min(t.B.Y, t.C.Y)),
            (float)Math.Max(t.A.X, Math.Max(t.B.X, t.C.X)), (float)Math.Max(t.A.Y, Math.Max(t.B.Y, t.C.Y)));
    }
}
