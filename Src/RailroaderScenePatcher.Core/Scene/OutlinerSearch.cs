// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // What the outliner search matches beside the inventory's own search: the folders a row is listed in and the name
    // the outliner gives it.
    internal static class OutlinerSearch {
        // The row's shown name covers the numbers the outliner adds, such as a shared path's "(2)" and a copy's name.
        internal static bool Matches(SceneObservation row, string search, Func<SceneObservation, double[]> trackPoint) {
            if (String.IsNullOrEmpty(search)) return false;
            if (FolderText(row, trackPoint).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return OutlinerNames.RowName(row).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Indexes category, kind, crossing name, and place aliases so search matches grouping metadata.
        static string FolderText(SceneObservation row, Func<SceneObservation, double[]> trackPoint) {
            var tags = ObservationCaches.SearchTags;
            if (tags.TryGetValue(row, out var cached)) return cached;
            var isTop = row.GroupPath == null && row.HolderPath == null;
            var listed = isTop ? ListedClasses.Of(ObjectGroups.For(OutlinerPlaces.PreparedEntries), row) : null;
            var place = isTop ? OutlinerPlaces.PlaceOf(row, trackPoint) : null;
            var crossing = CrossingMembers.CanJoin(row) ? HierarchyPaths.Last(HierarchyPaths.Parent(row.Identity.Path) ?? "") : null;
            var words = new[] { listed?.Category, listed?.Kind, crossing }
                .Concat(place?.Names ?? new string[0])
                .Where(word => !String.IsNullOrEmpty(word));
            var text = String.Join(" ", words);
            tags[row] = text;
            return text;
        }
    }
}
