// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // A world-aligned box that grows to take in boxes and points; empty until it takes the first.
    internal sealed class GrowingBox {
        internal double MinX { get; private set; } = Double.PositiveInfinity;
        internal double MinY { get; private set; } = Double.PositiveInfinity;
        internal double MinZ { get; private set; } = Double.PositiveInfinity;
        internal double MaxX { get; private set; } = Double.NegativeInfinity;
        internal double MaxY { get; private set; } = Double.NegativeInfinity;
        internal double MaxZ { get; private set; } = Double.NegativeInfinity;

        internal bool IsEmpty => !(MinX <= MaxX) || !(MinY <= MaxY) || !(MinZ <= MaxZ);

        // Distance along one axis from the span [min, max] to the span center +- extent; 0 when they overlap.
        internal static double Gap(double min, double max, double center, double extent) =>
            Math.Max(0, Math.Max(min - (center + extent), (center - extent) - max));

        internal void Take(ObjectMarkingBox box) {
            var center = box.Center;
            var extents = box.Extents;
            MinX = Math.Min(MinX, center.X - extents.X);
            MaxX = Math.Max(MaxX, center.X + extents.X);
            MinY = Math.Min(MinY, center.Y - extents.Y);
            MaxY = Math.Max(MaxY, center.Y + extents.Y);
            MinZ = Math.Min(MinZ, center.Z - extents.Z);
            MaxZ = Math.Max(MaxZ, center.Z + extents.Z);
        }

        // Takes the finite points and skips the others.
        internal void TakeFinite(IReadOnlyList<WorldPoint> points) {
            foreach (var p in points) {
                if (!p.IsFinite) continue;
                MinX = Math.Min(MinX, p.X);
                MinY = Math.Min(MinY, p.Y);
                MinZ = Math.Min(MinZ, p.Z);
                MaxX = Math.Max(MaxX, p.X);
                MaxY = Math.Max(MaxY, p.Y);
                MaxZ = Math.Max(MaxZ, p.Z);
            }
        }

        // The largest per-axis gap between this box and the given box.
        internal double GapTo(ObjectMarkingBox box) {
            var center = box.Center;
            var extents = box.Extents;
            var x = Gap(MinX, MaxX, center.X, extents.X);
            var y = Gap(MinY, MaxY, center.Y, extents.Y);
            var z = Gap(MinZ, MaxZ, center.Z, extents.Z);
            return Math.Max(x, Math.Max(y, z));
        }

        internal WorldBox ToBox() => new WorldBox(new WorldPoint(MinX, MinY, MinZ), new WorldPoint(MaxX, MaxY, MaxZ));
    }
}
