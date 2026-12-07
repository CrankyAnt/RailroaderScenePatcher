// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // The scene object outliner: its view, the rows a search and filter leave, and the tree it builds from them.
    internal static class OutlinerGrouping {
        internal static bool ByPlace { get; set; }
        internal static bool LogPending { get; set; } = true;
        internal static IOutlinerScene Scene { get; set; }
        static IReadOnlyList<OutlineNode> lastTops;
        static bool detailLogged;

        // Focus/frame proxy for controllerless crossings; PadMarkerId disambiguates crossings sharing one path.
        internal sealed class GroupNode {
            internal string Label;
            internal double[] Point;
            internal TargetIdentity Identity;
            internal SceneObservation Member;
            internal IReadOnlyList<SceneObservation> Members = Array.Empty<SceneObservation>();
        }

        internal sealed class Result {
            internal IReadOnlyList<OutlineNode> Tops;
            internal SignGroups Signs;
            internal int Listed;
            internal int Unplaced;
            internal List<string> Hidden = new List<string>();
            internal List<string> CatchAll = new List<string>();
            internal List<string> Violations = new List<string>();
            internal List<string> InspectionOnlyRows = new List<string>();
            internal List<string> Crossings = new List<string>();
            // Crossing nodes without an inventory row, keyed by CrossingGrouping.NodeKey.
            internal Dictionary<string, GroupNode> GroupNodes = new Dictionary<string, GroupNode>(StringComparer.Ordinal);
            // Cached (category, kind, place) tuple per row for tooltips.
            internal Dictionary<SceneObservation, string[]> Shown = new Dictionary<SceneObservation, string[]>();
        }

        // Forgets what the outliner built from the loaded world and its snapshots, so the next build reads them again.
        // The names, kind folders, copied crossing names and places line of the last build stay until a build replaces them.
        internal static void InvalidatePlaces() {
            OutlinerPlaces.Reset();
            ObservationCaches.Reset();
            WholeOutline.Reset();
            ObjectGroups.Reset();
        }

        // Builds the places and the whole outliner for a scan's entries before they replace the shown ones, one part per
        // step, so the first draw after the scan finds them built instead of building them in the frame that lays out the
        // window. The caches are keyed by the entries, so the draw of these entries reads the same results. A failure
        // clears the caches and leaves the work to that draw, which reports it.
        internal static IEnumerable<object> Prepared(IReadOnlyList<SceneObservation> entries, Func<SceneObservation, double[]> trackPoint) {
            if (entries == null || !Attempt(() => OutlinerPlaces.Prepare(entries, trackPoint))) yield break;
            yield return null;
            Attempt(() => WholeOutline.Prepare(entries, trackPoint));
            yield return null;
        }

        internal static IReadOnlyList<SceneObservation> Rows(
            SceneInventory inventory, string search, OutlinerFilter filter, Func<SceneObservation, bool> changed,
            Func<SceneObservation, double[]> trackPoint) {
            if (inventory == null) return Array.Empty<SceneObservation>();
            OutlinerPlaces.Prepare(inventory.Entries, trackPoint);
            var hasSearch = !String.IsNullOrEmpty(search);
            var matched = hasSearch ? new HashSet<SceneObservation>(inventory.Search(search)) : null;
            bool Found(SceneObservation entry) =>
                !hasSearch || matched.Contains(entry) || OutlinerSearch.Matches(entry, search, trackPoint);
            return inventory.Entries
                .Where(entry => !TrackSpanListing.SpanWithoutRow(entry))
                .Where(entry => InventoryPresentationState.Passes(entry, filter, changed))
                .Where(Found)
                .ToArray();
        }

        internal static Result Build(
            IReadOnlyList<SceneObservation> rows, IReadOnlyList<SceneObservation> inventory, string search, bool narrowed,
            Func<SceneObservation, double[]> trackPoint) {
            // Clear lastTops first so a failed build leaves no stale tree for FitLabels.
            lastTops = null;
            var entries = inventory ?? rows ?? Array.Empty<SceneObservation>();
            OutlinerPlaces.Prepare(entries, trackPoint);
            var signs = ObjectGroups.For(entries);
            WholeOutline.Prepare(entries, trackPoint);
            var diagnostics = LogPending;
            var placeView = ByPlace;
            var whole = WholeOutline.Built;
            var takesWhole = !narrowed && whole != null && ListsAll(rows, entries);
            var (units, result) = takesWhole
                ? FromWhole(whole, rows.Count != entries.Count, diagnostics)
                : Shaped(new OutlineBuild(rows ?? Array.Empty<SceneObservation>(), entries, signs, search, diagnostics, trackPoint));
            var kindCategories = WholeOutline.KindCategories;
            var shown = units.Select(unit => unit.Entry()).ToArray();
            var tops = placeView ? OutlineTree.ByPlace(shown, kindCategories) : OutlineTree.ByCategory(shown, kindCategories);
            foreach (var unit in units) {
                Remember(result, unit.Node, unit, kindCategories);
                if (unit.Row == null && unit.CrossingPath != null) result.GroupNodes[unit.Node.Key] = unit.GroupNode();
            }
            lastTops = tops;
            result.Tops = tops;
            result.Signs = signs;
            result.Listed = tops.Sum(top => top.Count);
            result.Unplaced = tops.Where(IsCatchAll).Sum(top => top.Count);
            if (diagnostics) {
                result.CatchAll.AddRange(units.Where(IsCatchAll).Select(unit => unit.Describe()));
                var placeNames = OutlinerPlaces.Places.All.Select(place => place.Name);
                result.Violations.AddRange(OutlineTree.Violations(tops, placeView, placeNames));
            }
            return result;
        }

        internal static string Summary(Result result, IReadOnlyList<SceneObservation> entries) {
            var listed = result.Listed.ToString(CultureInfo.InvariantCulture);
            var listable = Math.Max(0, (entries?.Count ?? 0) - ObjectGroups.HiddenCount(entries)).ToString(CultureInfo.InvariantCulture);
            return $"{listed} of {listable} objects";
        }

        // The labels of the tree built last with their depth, for the outliner's width.
        internal static IReadOnlyList<KeyValuePair<string, int>> FitLabels() {
            var labels = new List<KeyValuePair<string, int>>();
            foreach (var top in lastTops ?? new OutlineNode[0]) AddLabels(labels, top, 0);
            return labels;
        }

        // Emit full places/crossings/exclusions breakdown on view switch or empty search.
        internal static void Log(Result result, int rowsShown, string search, string filter) {
            var view = ByPlace ? "Place" : "Category";
            var missing = rowsShown - result.Hidden.Count - result.Listed;
            var kindFolders = String.Join(", ", WholeOutline.KindCategories.OrderBy(category => category, StringComparer.Ordinal));
            var topCounts = String.Join(", ", result.Tops.Select(top => $"{top.Label}={top.Count.ToString(CultureInfo.InvariantCulture)}"));
            PatcherLog.Debug($"Built the outliner. View: {view}. Top-level folders: {result.Tops.Count}. Objects listed: {result.Listed}. "
                + $"Objects matching the search and filter: {rowsShown}. Objects with no row of their own: {result.Hidden.Count}. "
                + $"Objects under No place or Unclassified: {result.Unplaced}. Objects missing from the tree: {missing}. "
                + $"Filter: {filter}. Search: '{search}'. Categories with kind subfolders: {{{kindFolders}}}. "
                + $"Top-level object counts: [{topCounts}]");
            PatcherLog.Debug($"Outliner objects with no place or category: {Listing(result.CatchAll)}. "
                + $"Problems in the outliner tree: {Listing(result.Violations)}");
            if (detailLogged && !String.IsNullOrEmpty(search)) return;
            detailLogged = true;
            PatcherLog.Debug($"Places found for the outliner: {OutlinerPlaces.Line}");
            PatcherLog.Debug($"Crossings grouped in the outliner: {Listing(result.Crossings)}");
            PatcherLog.Debug($"Objects listed for inspection only in the outliner: {Listing(result.InspectionOnlyRows)}");
            PatcherLog.Debug($"Outliner exclusions, native containers and track spans: {Listing(result.Hidden)}");
        }

        static bool Attempt(Action work) {
            try {
                work();
                return true;
            } catch (Exception e) when (!(e is OutOfMemoryException)) {
                InvalidatePlaces();
                return false;
            }
        }

        // The whole outliner's units serve rows that hold every entry, or every entry but the track spans.
        static (List<OutlineUnit> Units, Result Result) FromWhole(OutlineBuild whole, bool withoutSpans, bool diagnostics) {
            var result = new Result();
            if (diagnostics) {
                // Rows that leave out the track spans never held them, so their hidden list has no span lines.
                var hidden = whole.Result.Hidden;
                IEnumerable<string> listed = withoutSpans
                    ? hidden.Where(line => !line.StartsWith(OutlineShaping.HiddenSpan, StringComparison.Ordinal))
                    : hidden;
                result.Hidden.AddRange(listed);
                result.Crossings.AddRange(whole.Result.Crossings);
                result.InspectionOnlyRows.AddRange(whole.Result.InspectionOnlyRows);
            }
            return (whole.Units, result);
        }

        static (List<OutlineUnit> Units, Result Result) Shaped(OutlineBuild build) {
            OutlineShaping.Shape(build, WholeOutline.CrossingNames);
            return (build.Units, build.Result);
        }

        static bool ListsAll(IReadOnlyList<SceneObservation> rows, IReadOnlyList<SceneObservation> entries) =>
            rows != null && (rows.Count == entries.Count || AllRowsBut(rows, entries));

        // True when the rows are every entry except the track spans, as Rows gives them with no search or filter: the whole
        // outliner already hides the spans, so it is the tree these rows build.
        static bool AllRowsBut(IReadOnlyList<SceneObservation> rows, IReadOnlyList<SceneObservation> entries) {
            var spans = 0;
            for (var i = 0; i < entries.Count; i++) {
                if (TrackSpanListing.SpanWithoutRow(entries[i])) spans++;
            }
            if (spans == 0 || rows.Count != entries.Count - spans) return false;
            for (var i = 0; i < rows.Count; i++) {
                if (TrackSpanListing.SpanWithoutRow(rows[i])) return false;
            }
            return true;
        }

        static void Remember(Result result, OutlineNode node, OutlineUnit unit, HashSet<string> kindCategories) {
            // Omit Kind when the category suppresses kind subfolders in the tree.
            var kind = kindCategories.Contains(unit.Category) ? unit.Kind : null;
            if (node.Row != null) result.Shown[node.Row] = new[] { unit.Category, kind, unit.Place };
            foreach (var child in node.Children) Remember(result, child, unit, kindCategories);
        }

        static bool IsCatchAll(OutlineNode top) => top.Label == OutlineTree.NoPlace || top.Label == SceneObjectCategories.Unclassified;

        static bool IsCatchAll(OutlineUnit unit) => unit.Place == null || unit.Category == SceneObjectCategories.Unclassified;

        static void AddLabels(List<KeyValuePair<string, int>> labels, OutlineNode node, int depth) {
            var count = node.Row == null ? $"({node.Count.ToString(CultureInfo.InvariantCulture)}) " : "";
            labels.Add(new KeyValuePair<string, int>(count + (node.Label ?? ""), depth));
            foreach (var child in node.Children) AddLabels(labels, child, depth + 1);
        }

        static string Listing(List<string> lines) => $"{lines.Count} {{{String.Join(" | ", lines)}}}";
    }
}
