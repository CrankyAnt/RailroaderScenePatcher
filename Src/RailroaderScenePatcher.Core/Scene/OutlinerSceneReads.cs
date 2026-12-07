// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // Every read the outliner makes from the loaded world. A failed read leaves the outliner with what it has and
    // logs one warning per failure kind, so a failure across 1,900 objects does not spam the log.
    internal static class OutlinerSceneReads {
        static readonly LogOnce warnings = new LogOnce();

        static IOutlinerScene Scene => OutlinerGrouping.Scene;

        internal static void WarnOnce(string kind, string message) {
            var text = $"The scene object outliner is missing information: {message}. {PatcherLog.ReportToAuthor}";
            warnings.Warning(kind, text);
        }

        // Reads the row's hierarchy facts; a failed read, or no loaded world, reads them as null.
        internal static T Facts<T>(SceneObservation row, Func<IHierarchyNode, T> read) {
            try {
                return read(Scene?.Facts(row));
            } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
                WarnOnce("facts", $"The patcher couldn't read the details it uses to classify an object: {Reason(ex)}");
                return read(null);
            }
        }

        // The key of the loaded world, or null when it can't be read.
        internal static string WorldKey() {
            try {
                return Scene?.WorldKey;
            } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
                WarnOnce("world", $"The patcher couldn't identify the loaded world: {Reason(ex)}");
                return null;
            }
        }

        // The track point the caller resolves for the row, or null when it fails.
        internal static double[] TrackPoint(SceneObservation row, Func<SceneObservation, double[]> trackPoint) {
            try {
                return trackPoint(row);
            } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
                var message = "The patcher couldn't find an object's track position. To assign a place, the outliner will try "
                    + $"its visible shape or its position: {Reason(ex)}";
                WarnOnce("track point", message);
                return null;
            }
        }

        internal static double[] Bounds(SceneObservation row) {
            if (Scene == null) return null;
            try {
                return Scene.Bounds(row);
            } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
                var message = "The patcher couldn't read an object's shape. "
                    + $"The outliner uses its position to assign a place: {Reason(ex)}";
                WarnOnce("bounds", message);
                return null;
            }
        }

        internal static double[] Displacement(SceneObservation row) {
            if (Scene == null) return null;
            try {
                return Scene.Displacement(row);
            } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
                var message = "The patcher couldn't read an object's position before scene patches. The outliner uses its "
                    + $"current position instead: {Reason(ex)}";
                WarnOnce("displacement", message);
                return null;
            }
        }

        // The world's own place sources. A failed read keeps the sources read so far and adds a note.
        internal static List<PlaceSource> PlaceSources(IReadOnlyList<SceneObservation> entries, List<string> notes) {
            var sources = new List<PlaceSource>();
            if (Scene == null) return sources;
            try {
                sources.AddRange(Scene.PlaceSources(entries, notes));
            } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
                notes.Add($"The patcher couldn't read the world's places: {Reason(ex)}");
            }
            return sources;
        }

        static string Reason(Exception ex) => PatcherLog.Reason(ex, useBaseException: true);
    }
}
