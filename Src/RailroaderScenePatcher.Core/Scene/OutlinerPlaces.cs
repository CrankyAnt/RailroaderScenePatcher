// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Scene {
    // The places of the loaded world and the place of each object. Places are built once per loaded world; a new
    // snapshot of the same world only names its objects again and keeps the observation caches.
    internal static class OutlinerPlaces {
        static string worldKey;
        static bool builtWithEntries;
        static IReadOnlyList<SceneObservation> preparedEntries;
        static ScenePlaces places;
        // The places found, for the outliner log; a reset keeps the line of the last world.
        static string line;

        internal static ScenePlaces Places => places;
        internal static IReadOnlyList<SceneObservation> PreparedEntries => preparedEntries;
        internal static string Line => line;

        internal static void Reset() {
            worldKey = null;
            builtWithEntries = false;
            preparedEntries = null;
            places = null;
        }

        // Builds the world's places when the world changed, or when they were built from an empty snapshot, and names
        // the snapshot's objects.
        internal static void Prepare(IReadOnlyList<SceneObservation> entries, Func<SceneObservation, double[]> trackPoint) {
            entries = entries ?? Array.Empty<SceneObservation>();
            if (places != null && ReferenceEquals(preparedEntries, entries)) return;
            var key = OutlinerSceneReads.WorldKey();
            var hasEntries = entries.Count > 0;
            var sameWorld = places != null && worldKey == key && (builtWithEntries || !hasEntries);
            preparedEntries = entries;
            if (sameWorld) {
                OutlinerNames.Prepare(entries, trackPoint);
                ObservationCaches.Trim(entries);
                return;
            }
            worldKey = key;
            builtWithEntries = hasEntries;
            ObservationCaches.Start();
            var notes = new List<string>();
            places = ScenePlaces.From(Sources(entries, trackPoint, notes));
            OutlinerNames.Prepare(entries, trackPoint);
            line = Describe(notes);
        }

        internal static ScenePlace PlaceOf(SceneObservation row, Func<SceneObservation, double[]> trackPoint) {
            if (row == null) return null;
            var cache = ObservationCaches.Places;
            if (cache.TryGetValue(row, out var cached)) return cached;
            var place = places.Of(row.Identity.Path, Measure(row, trackPoint), Placed(row, trackPoint));
            cache[row] = place;
            return place;
        }

        // The row's map x/z position now. Fallback order: track point (when used) -> scene bounds -> observed transform
        // position.
        internal static double[] Measure(SceneObservation row, Func<SceneObservation, double[]> trackPoint) {
            if (row == null) return null;
            var measured = ObservationCaches.Measured;
            if (measured.TryGetValue(row, out var known)) return known;
            var at = TrackPointOf(row, trackPoint) ?? OutlinerSceneReads.Bounds(row) ?? TransformPoint(row);
            measured[row] = at;
            return at;
        }

        // The map position in the unpatched state, so moving an object does not reassign its original place source.
        internal static double[] Placed(SceneObservation row, Func<SceneObservation, double[]> trackPoint) {
            if (row == null) return null;
            var placed = ObservationCaches.Placed;
            if (placed.TryGetValue(row, out var known)) return known;
            var at = Measure(row, trackPoint);
            var by = at == null ? null : OutlinerSceneReads.Displacement(row);
            var moved = by != null && by.Length >= 2 && Finite(by[0], by[1]);
            var unpatched = moved ? new[] { at[0] - by[0], at[1] - by[1] } : at;
            placed[row] = unpatched;
            return unpatched;
        }

        internal static bool HasPosition(SceneObservation row) => row.Position != null && row.Position.Count >= 3;

        static List<PlaceSource> Sources(
            IReadOnlyList<SceneObservation> entries, Func<SceneObservation, double[]> trackPoint, List<string> notes) {
            var sources = entries.Count > 0 ? OutlinerSceneReads.PlaceSources(entries, notes) : new List<PlaceSource>();
            // Use map positions in the unpatched state so scene edits never shift place origins.
            var tops = entries
                .Where(e => e.GroupPath == null && e.HolderPath == null && !TrackSpanListing.SpanWithoutRow(e))
                .ToArray();
            var topPaths = new HashSet<string>(tops.Select(e => e.Identity.Path), StringComparer.Ordinal);
            foreach (var top in tops) {
                sources.AddRange(ScenePlaces.SourcesOf(top.Identity.Path, Placed(top, trackPoint), topPaths));
            }
            return sources;
        }

        // Starter placements act at their resolved track point, not their transform.
        static double[] TrackPointOf(SceneObservation row, Func<SceneObservation, double[]> trackPoint) {
            if (trackPoint == null) return null;
            if (FamilyDescriptors.ById(row.FamilyId)?.UsesTrackPoint != true) return null;
            var point = OutlinerSceneReads.TrackPoint(row, trackPoint);
            var valid = point != null && point.Length >= 2 && Finite(point[0], point[1]);
            return valid ? new[] { point[0], point[1] } : null;
        }

        static double[] TransformPoint(SceneObservation row) {
            var valid = HasPosition(row) && Finite(row.Position[0], row.Position[2]);
            return valid ? new[] { row.Position[0], row.Position[2] } : null;
        }

        static bool Finite(double x, double z) =>
            !Double.IsNaN(x) && !Double.IsNaN(z) && !Double.IsInfinity(x) && !Double.IsInfinity(z);

        static string Describe(List<string> notes) {
            var found = places.All
                .OrderBy(place => place.Name, StringComparer.OrdinalIgnoreCase)
                .Select(Describe);
            var problems = notes.Count == 0 ? "" : $" Problems reading places: {String.Join("; ", notes)}";
            return String.Join(" | ", found) + problems;
        }

        static string Describe(ScenePlace place) {
            var points = String.Join(" ", place.Points.Select(at => $"@{Round(at[0])},{Round(at[1])}"));
            var pointsFrom = place.PointsFrom == null ? "" : $" ({place.PointsFrom})";
            var names = String.Join("; ", place.Names);
            return $"{place.Name} [{place.From}] {{{names}}} {points}{pointsFrom}";
        }

        static string Round(double value) => Math.Round(value).ToString(CultureInfo.InvariantCulture);
    }
}
