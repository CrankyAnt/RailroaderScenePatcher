// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;

namespace RailroaderScenePatcher.Core.Scene {
    // The outliner of the whole inventory, whatever the search and filter: it decides the kind folders and the names of
    // copied crossings, and answers which crossing and folders a row is listed under. Built once per snapshot, and
    // again when a log is pending that the last build kept no diagnostics for.
    internal static class WholeOutline {
        static IReadOnlyList<SceneObservation> builtFrom;
        static OutlineBuild built;
        static bool builtWithDiagnostics;
        // What a reset keeps until the next build: the track point to build with, the kind folders and crossing names.
        static Func<SceneObservation, double[]> trackPoint;
        static HashSet<string> kindCategories = new HashSet<string>(StringComparer.Ordinal);
        static IReadOnlyDictionary<string, string> crossingNames = new Dictionary<string, string>(StringComparer.Ordinal);
        // Read from the built outliner on first use.
        static Dictionary<SceneObservation, CrossingHolder> crossings;
        static Dictionary<SceneObservation, string> listedLines;

        // The whole outliner built last, or null after a reset.
        internal static OutlineBuild Built => built;
        // The categories with kind folders.
        internal static HashSet<string> KindCategories => kindCategories;
        // The numbered names of copied crossings, by node key.
        internal static IReadOnlyDictionary<string, string> CrossingNames => crossingNames;

        internal static void Reset() {
            builtFrom = null;
            built = null;
            builtWithDiagnostics = false;
        }

        // Kind levels and copied-crossing names depend on the full inventory regardless of active filters.
        internal static void Prepare(IReadOnlyList<SceneObservation> entries, Func<SceneObservation, double[]> trackPoint) {
            var current = ReferenceEquals(builtFrom, entries) && built != null;
            if (current && (!OutlinerGrouping.LogPending || builtWithDiagnostics)) return;
            WholeOutline.trackPoint = trackPoint;
            crossings = null;
            listedLines = null;
            var diagnostics = OutlinerGrouping.LogPending;
            var whole = new OutlineBuild(entries, entries, ObjectGroups.For(entries), "", diagnostics, trackPoint);
            OutlineShaping.Shape(whole, null);
            kindCategories = OutlineTree.KindCategories(whole.Units.Select(unit => unit.Entry()));
            crossingNames = whole.Units
                .Where(unit => ModObjects.IsPath(unit.CrossingPath))
                .ToDictionary(unit => unit.Node.Key, unit => unit.Node.Label, StringComparer.Ordinal);
            built = whole;
            builtWithDiagnostics = diagnostics;
            builtFrom = entries;
        }

        // Reads the outliner of the whole inventory, so a search or filter never hides a part's crossing.
        // Detection spans have no row and so no way back of their own.
        internal static CrossingHolder CrossingOf(IReadOnlyList<SceneObservation> entries, SceneObservation part) {
            if (entries == null || part == null || part.GroupPath != null) return null;
            if (!BuiltFor(entries)) return null;
            crossings = crossings ?? IndexCrossings();
            return crossings.TryGetValue(part, out var found) ? found : null;
        }

        // The crossing of a part in the whole outliner built last, without building one.
        internal static CrossingHolder LatestCrossingOf(SceneObservation part) => CrossingOf(builtFrom, part);

        // The category and kind under which the outliner of the whole inventory lists a row, as its tree shows them: a part
        // under its group's, a crossing's parts under Grade crossing, a kind only where the category has kind folders.
        // The units take ListedClasses, so separate parts and copies agree with the tree. Null for a row the outliner
        // doesn't list.
        internal static string ListedLine(IReadOnlyList<SceneObservation> entries, SceneObservation row) {
            if (entries == null || row == null) return null;
            if (!BuiltFor(entries)) return null;
            listedLines = listedLines ?? IndexListedLines();
            return listedLines.TryGetValue(row, out var found) ? found : null;
        }

        // Builds the whole outliner for these entries when another snapshot's is current. False when no build has
        // given a track point to build with yet.
        static bool BuiltFor(IReadOnlyList<SceneObservation> entries) {
            if (ReferenceEquals(builtFrom, entries) && built != null) return true;
            if (trackPoint == null) return false;
            OutlinerPlaces.Prepare(entries, trackPoint);
            Prepare(entries, trackPoint);
            return true;
        }

        static Dictionary<SceneObservation, CrossingHolder> IndexCrossings() {
            var index = new Dictionary<SceneObservation, CrossingHolder>();
            foreach (var unit in built.Units) {
                var isCrossing = unit.Row?.FamilyId == FamilyId.CrossingController || unit.CrossingPath != null;
                if (!isCrossing) continue;
                var holder = new CrossingHolder {
                    Label = unit.Node.Label,
                    Path = unit.CrossingPath ?? unit.Row.Identity.Path,
                    NodeKey = unit.Node.Key,
                    Row = unit.Row,
                    Node = unit.Row == null ? unit.GroupNode() : null,
                };
                foreach (var child in unit.Node.Children) {
                    if (child.Row != null && !ReferenceEquals(child.Row, unit.Row)) index[child.Row] = holder;
                }
            }
            return index;
        }

        static Dictionary<SceneObservation, string> IndexListedLines() {
            var index = new Dictionary<SceneObservation, string>();
            foreach (var unit in built.Units) {
                var kind = kindCategories.Contains(unit.Category) ? unit.Kind : null;
                var line = kind == null ? unit.Category : $"{unit.Category} / {kind}";
                AddListedLines(index, unit.Node, line);
            }
            return index;
        }

        static void AddListedLines(Dictionary<SceneObservation, string> index, OutlineNode node, string line) {
            if (node.Row != null && !index.ContainsKey(node.Row)) index[node.Row] = line;
            foreach (var child in node.Children) AddListedLines(index, child, line);
        }
    }

    // The crossing a part is listed under: Row is its controller or its crossing object. A crossing without a
    // controller and without a row of its own is opened through its outliner node instead.
    internal sealed class CrossingHolder {
        internal string Label;
        internal string Path;
        internal string NodeKey;
        internal SceneObservation Row;
        internal OutlinerGrouping.GroupNode Node;
    }
}
