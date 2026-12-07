// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // The game's bulk storage components: piles and log ponds draw instanced logs without serialized renderers or colliders.
    public static class StorageDisplays {
        // StoragePile renders instanced logs and builds colliders only near camera, so it counts as present despite no
        // serialized renderer/collider.
        public const string StoragePile = "Scenery.Pile";
        // LogPond renders instanced logs without a serialized renderer or collider.
        public const string LogPond = "Scenery.LogPond";
        internal const string StorageSynchronizer = "Scenery.BulkIndustryStorageSynchronizer";

        public static string BulkKind(string type) => type == LogPond ? "log pond" : "storage pile";

        // LogPond.ComputeLayout places logs at water height 0; capsule extents span X=width, Z=length+width, Y=+-radius.
        public static Tuple<double[], double[]> LogPondBox(double width, double length, double radius) {
            var center = new[] { 0.0, 0, 0 };
            var extents = new[] { width / 2, radius, (Math.Max(length, 0) + width) / 2 };
            return Tuple.Create(center, extents);
        }
    }
}
