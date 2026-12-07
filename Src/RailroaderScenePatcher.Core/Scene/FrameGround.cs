// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Scene {
    // The surface a frame stands on: terrain, raised to ballasted track that lies on it.
    public static class FrameGround {
        // Track within 1 m of terrain is ballast; higher track is carried (e.g., bridges) and not ground.
        public const double BallastDepth = 1;

        // Ignore colliders of inventory objects on the terrain layer (e.g., coal heaps),
        // which would raise the frame floor to the object's top.
        public enum SurfaceHit { None, Terrain, Ballast }

        public static SurfaceHit HitKind(bool terrainLayer, bool inventoryObject) {
            if (inventoryObject) return SurfaceHit.None;
            return terrainLayer ? SurfaceHit.Terrain : SurfaceHit.Ballast;
        }

        // Bridges carry track above terrain (> BallastDepth), so carried track and terrain-less track do not cut frames.
        public static double? Surface(double? terrain, IEnumerable<double> track) {
            if (!terrain.HasValue || !PlacementMath.IsFinite(terrain.Value)) return null;
            var surface = terrain.Value;
            if (track == null) return surface;
            foreach (var height in track) {
                var ballast = PlacementMath.IsFinite(height) && height > surface && height - terrain.Value <= BallastDepth;
                if (ballast) surface = height;
            }
            return surface;
        }
    }
}
