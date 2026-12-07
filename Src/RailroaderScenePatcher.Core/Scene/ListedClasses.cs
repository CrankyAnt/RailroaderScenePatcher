// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Scene {
    // The class, category and kind, the outliner lists a row under. A separate part, split off by the group range or
    // dragged out, and the one part left in a dissolved group are objects of their own that keep their game group's
    // category (SeparatePartClass).
    internal static class ListedClasses {
        // The listed class for any view. It needs no place names, so it leaves the outliner's prepared names alone.
        internal static SceneClass Of(IReadOnlyList<SceneObservation> entries, SceneObservation row) =>
            Of(ObjectGroups.For(entries ?? Array.Empty<SceneObservation>()), row);

        internal static SceneClass Of(SignGroups groups, SceneObservation row) {
            var own = Own(row);
            if (groups == null || row == null || row.HolderPath != null) return own;
            if (row.SeparatePart) return WithComplex(SplitFrom(groups, row), own);
            var path = groups.GameGroupPathOf(row);
            if (path == null) return CopyClass(groups, row, own);
            groups.DissolvedAt.TryGetValue(ScenePath.Of(row, path), out var dissolved);
            return WithComplex(dissolved, own);
        }

        // The row's own class, read once per observation.
        internal static SceneClass Own(SceneObservation row) {
            var classes = ObservationCaches.Classes;
            if (classes.TryGetValue(row, out var known)) return known;
            var found = OutlinerSceneReads.Facts(row, node => SceneClassification.ClassOf(row, node, OutlinerGrouping.Scene?.Evidence));
            classes[row] = found;
            return found;
        }

        static SceneClass WithComplex(SceneObservation complex, SceneClass own) =>
            complex == null ? own : SceneClassification.SeparatePartClass(Own(complex), own);

        static SceneObservation SplitFrom(SignGroups groups, SceneObservation part) {
            if (part.SeparateFrom == null) return null;
            groups.Tops.TryGetValue(ScenePath.Of(part, part.SeparateFrom), out var top);
            return top;
        }

        // A Duplicate copy of a part keeps its source's category and kind, also where the source keeps its group's. A source
        // within its standing group has the group's category, and its own kind only where its own category is the same.
        static SceneClass CopyClass(SignGroups groups, SceneObservation copy, SceneClass own) {
            var source = SourcePart(groups, copy);
            if (source == null) return own;
            var standing = StandingGroupOf(groups, source);
            return standing == null ? Of(groups, source) : SceneClassification.SeparatePartClass(Own(standing), own);
        }

        static SceneObservation StandingGroupOf(SignGroups groups, SceneObservation part) {
            var path = groups.GameGroupPathOf(part);
            if (path == null) return null;
            var at = ScenePath.Of(part, path);
            if (groups.DissolvedAt.ContainsKey(at)) return null;
            return groups.Tops.TryGetValue(at, out var top) ? top : null;
        }

        // The map's part a mod object was duplicated from, through a chain of copies, or null.
        static SceneObservation SourcePart(SignGroups groups, SceneObservation copy) {
            if (groups.Parts.Count == 0 || !ModObjects.IsPath(copy.Identity.Path)) return null;
            var path = OutlinerSceneReads.Facts(copy, UnpatchedPath);
            if (path == null) return null;
            return groups.Parts.TryGetValue(ScenePath.Of(copy, path), out var source) ? source : null;
        }

        // The path the copied node had in the unpatched state, or null for a node that is no copy.
        static string UnpatchedPath(IHierarchyNode node) {
            if (node?.Source == null) return null;
            var names = new List<string>();
            for (var at = UnpatchedState.Of(node); at != null; at = at.Parent) names.Add(at.Name);
            names.Reverse();
            return String.Join("/", names);
        }
    }
}
