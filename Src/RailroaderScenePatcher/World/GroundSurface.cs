// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // The height of the ground under a point of the scene: the terrain, or ballast lying on it. A bridge that carries
    // track above the terrain is no ground. Object frames are cut off at this height.
    internal sealed class GroundSurface {
        const int LayerUnread = -2;
        const int MissingLayer = -1;
        const int KeptHeights = 50000;
        // Heights are read on a grid of half a metre.
        const double CellsPerMetre = 2;

        readonly ReadPacing pacing;
        readonly InventorySource inventory;
        readonly Dictionary<long, double?> heights = new Dictionary<long, double?>();
        Vector3 origin;
        int terrainLayer = LayerUnread;
        int trackLayer = LayerUnread;

        internal GroundSurface(ReadPacing pacing, InventorySource inventory) {
            this.pacing = pacing;
            this.inventory = inventory;
        }

        // Null where there is no terrain, and where the height is not read yet and the pass postpones reading it:
        // a frame stays uncut there until the height is known.
        internal double? At(double x, double z) {
            if (terrainLayer == LayerUnread) ReadLayers();
            if (terrainLayer == MissingLayer) return null;
            var cell = Cell(x, z);
            if (heights.TryGetValue(cell, out var known)) return known;
            if (pacing.Postpones) return null;
            var height = pacing.Read(() => Raycast(x, z));
            if (heights.Count > KeptHeights) heights.Clear();
            heights[cell] = height;
            return height;
        }

        // The heights are kept by scene position, so they no longer hold after the origin shifts.
        internal void FollowOrigin(Vector3 current) {
            if (current == origin) return;
            heights.Clear();
            origin = current;
        }

        internal void Clear() => heights.Clear();

        // A missing layer switches its step of the clipping off, which is logged once.
        void ReadLayers() {
            terrainLayer = LayerMask.NameToLayer("Terrain");
            trackLayer = LayerMask.NameToLayer("Track");
            if (terrainLayer == MissingLayer) {
                PatcherLog.Debug("Object frames won't clip against the ground because the Terrain layer is missing.");
            } else if (trackLayer == MissingLayer) {
                PatcherLog.Debug("Object frames clip against terrain only because the Track layer is missing.");
            }
        }

        static long Cell(double x, double z) {
            var column = (long)Math.Floor(x * CellsPerMetre);
            var row = (long)Math.Floor(z * CellsPerMetre);
            return (column << 32) ^ (row & 0xFFFFFFFFL);
        }

        double? Raycast(double x, double z) {
            try {
                var trackMask = trackLayer == MissingLayer ? 0 : 1 << trackLayer;
                var mask = (1 << terrainLayer) | trackMask;
                var above = new Vector3((float)x, 5000f, (float)z);
                double? terrain = null;
                List<double> track = null;
                foreach (var hit in Physics.RaycastAll(above, Vector3.down, 10000f, mask)) {
                    var onTerrainLayer = hit.collider.gameObject.layer == terrainLayer;
                    switch (ObjectMarkingGeometry.HitKind(onTerrainLayer, inventory.Owns(hit.collider.transform))) {
                        case ObjectMarkingGeometry.SurfaceHit.Terrain:
                            terrain = terrain.HasValue ? Math.Max(terrain.Value, hit.point.y) : hit.point.y;
                            break;
                        case ObjectMarkingGeometry.SurfaceHit.Ballast:
                            track = track ?? new List<double>();
                            track.Add(hit.point.y);
                            break;
                    }
                }
                return ObjectMarkingGeometry.Surface(terrain, track);
            } catch {
                return null;
            }
        }
    }
}
