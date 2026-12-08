// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene {
    // A folder or object row of the outliner tree. Context marks a non-matching parent shown only to hold matching
    // descendants.
    internal sealed class OutlineNode {
        internal string Key;
        internal string Label;
        internal SceneObservation Row;
        internal bool Context;
        internal int Count;
        internal readonly List<OutlineNode> Children = new List<OutlineNode>();
    }

    // A row for the tree with the folders it goes in.
    internal sealed class OutlineEntry {
        internal OutlineNode Node;
        internal string Category;
        internal string Kind;
        internal string Place;
    }

    // Folders hold either one child folder level or sorted object rows, never both.
    internal static class OutlineTree {
        internal const string NoPlace = "No place";
        internal const string CategoryKey = "c:";
        internal const string KindKey = "k:";
        internal const string PlaceKey = "p:";

        // Show Kind subfolders only when >= 2 kinds exist and >= half of objects share a kind; computed on full inventory
        // so searches keep tree shape.
        internal static HashSet<string> KindCategories(IEnumerable<OutlineEntry> all) {
            var found = new HashSet<string>(StringComparer.Ordinal);
            var categories = (all ?? Enumerable.Empty<OutlineEntry>())
                .Where(e => e.Kind != null)
                .GroupBy(e => e.Category);
            foreach (var category in categories) {
                var kinds = category.GroupBy(e => e.Kind, StringComparer.OrdinalIgnoreCase).ToArray();
                if (kinds.Length < 2) continue;
                var sharingKind = kinds.Where(kind => kind.Count() >= 2).Sum(kind => kind.Count());
                if (sharingKind * 2 >= category.Count()) found.Add(category.Key);
            }
            return found;
        }

        internal static List<OutlineNode> ByCategory(IEnumerable<OutlineEntry> entries, HashSet<string> kindCategories) =>
            Sorted(entries.GroupBy(e => e.Category, StringComparer.Ordinal))
                .Select(category => CategoryFolder(CategoryKey + category.Key, category, kindCategories, Places))
                .ToList();

        // Build place folders from the objects shown in the tree.
        internal static List<OutlineNode> ByPlace(IEnumerable<OutlineEntry> entries, HashSet<string> kindCategories) =>
            entries
                .GroupBy(e => e.Place ?? NoPlace, StringComparer.OrdinalIgnoreCase)
                .OrderBy(place => place.Key == NoPlace ? 1 : 0)
                .ThenBy(place => place.Key, NaturalComparer.Instance)
                .Select(place => PlaceFolder(place, kindCategories))
                .Where(folder => folder.Count > 0)
                .ToList();

        // Diagnostic check for mixed folder levels, sort order, repeated parent labels, or nested places.
        internal static List<string> Violations(IReadOnlyList<OutlineNode> tops, bool byPlace, IEnumerable<string> placeNames) {
            var found = new List<string>();
            var places = new HashSet<string>(placeNames ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            void Walk(OutlineNode node, string path) {
                var isFolder = IsFolder(node);
                var levels = node.Children.Select(Level).Distinct().ToArray();
                if (isFolder && levels.Length > 1) found.Add($"mixed: {path} holds {String.Join(" and ", levels)}");
                if (isFolder) CheckOrder(found, node.Children, path);
                foreach (var child in node.Children) {
                    if (IsFolder(child) && Repeats(node, child)) found.Add($"repeat: {path} / {child.Label}");
                    if (byPlace && IsFolder(child) && places.Contains(child.Label)) found.Add($"nested place: {path} / {child.Label}");
                    if (isFolder) Walk(child, $"{path} / {child.Label}");
                }
            }
            CheckOrder(found, tops, "top level");
            var topLevel = byPlace ? PlaceKey : CategoryKey;
            var topNoun = byPlace ? "place" : "category";
            foreach (var top in tops) {
                if (Level(top) != topLevel) found.Add($"top level: {top.Label} is no {topNoun}");
                Walk(top, top.Label);
            }
            return found;
        }

        static OutlineNode PlaceFolder(IGrouping<string, OutlineEntry> place, HashSet<string> kindCategories) {
            var key = PlaceKey + place.Key;
            var categories = Sorted(place.GroupBy(e => e.Category, StringComparer.Ordinal))
                .Select(category => CategoryFolder(key + "/" + CategoryKey + category.Key, category, kindCategories, Rows));
            return Folder(key, place.Key, categories);
        }

        // A category's folder: its kind folders where the category has them, each holding what make builds, and
        // otherwise what make builds directly.
        static OutlineNode CategoryFolder(
            string key, IGrouping<string, OutlineEntry> category, HashSet<string> kindCategories,
            Func<string, IEnumerable<OutlineEntry>, IEnumerable<OutlineNode>> make) {
            if (!kindCategories.Contains(category.Key)) return Folder(key, category.Key, make(key, category));
            var kinds = category
                .GroupBy(e => e.Kind, StringComparer.OrdinalIgnoreCase)
                .Select(kind => {
                    var kindKey = key + "/" + KindKey + kind.Key;
                    return Folder(kindKey, kind.Key ?? "Unspecified kind", make(kindKey, kind));
                })
                .OrderBy(folder => folder.Label, NaturalComparer.Instance);
            return Folder(key, category.Key, kinds);
        }

        static OutlineNode Folder(string key, string label, IEnumerable<OutlineNode> children) {
            var folder = new OutlineNode { Key = key, Label = label };
            folder.Children.AddRange(children);
            folder.Count = folder.Children.Sum(c => c.Count);
            return folder;
        }

        static IEnumerable<OutlineNode> Rows(string key, IEnumerable<OutlineEntry> entries) =>
            entries
                .Select(e => e.Node)
                .OrderBy(node => node.Label, NaturalComparer.Instance)
                .ThenBy(node => node.Key, StringComparer.Ordinal);

        static IEnumerable<IGrouping<string, OutlineEntry>> Sorted(IEnumerable<IGrouping<string, OutlineEntry>> groups) =>
            groups.OrderBy(g => g.Key, NaturalComparer.Instance);

        static IEnumerable<OutlineNode> Places(string key, IEnumerable<OutlineEntry> entries) =>
            Sorted(entries.GroupBy(e => e.Place ?? NoPlace, StringComparer.OrdinalIgnoreCase))
                .Select(place => Folder(key + "/" + PlaceKey + place.Key, place.First().Place ?? NoPlace, Rows(key, place)));

        // A folder's level from the last segment of its key ("c:", "k:" or "p:"), or "row" for an object row.
        static string Level(OutlineNode node) {
            if (node.Row != null || node.Key == null) return "row";
            var last = node.Key.Substring(node.Key.LastIndexOf('/') + 1);
            return last.Length > 1 && last[1] == ':' ? last.Substring(0, 2) : "row";
        }

        static bool IsFolder(OutlineNode node) => Level(node) != "row";

        static bool Repeats(OutlineNode parent, OutlineNode child) =>
            child.Label.StartsWith(parent.Label, StringComparison.OrdinalIgnoreCase);

        static void CheckOrder(List<string> found, IReadOnlyList<OutlineNode> list, string where) {
            for (var i = 1; i < list.Count; i++) {
                var before = list[i - 1].Label;
                var after = list[i].Label;
                var outOfOrder = NaturalComparer.Instance.Compare(before, after) > 0 && before != NoPlace;
                if (outOfOrder) found.Add($"order: {where}: {before} before {after}");
            }
        }
    }

    // Case-insensitive natural ordering so numeric suffixes sort by value (e.g., T-2 before T-10).
    internal sealed class NaturalComparer : IComparer<string> {
        internal static readonly NaturalComparer Instance = new NaturalComparer();

        public int Compare(string a, string b) {
            a = a ?? "";
            b = b ?? "";
            var i = 0;
            var j = 0;
            while (i < a.Length && j < b.Length) {
                if (Char.IsDigit(a[i]) && Char.IsDigit(b[j])) {
                    var byNumber = CompareNumbers(a, ref i, b, ref j);
                    if (byNumber != 0) return byNumber;
                    continue;
                }
                var byChar = Char.ToUpperInvariant(a[i]).CompareTo(Char.ToUpperInvariant(b[j]));
                if (byChar != 0) return byChar;
                i++;
                j++;
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }

        // Compares the digit runs at i and j by value and moves both past their run.
        static int CompareNumbers(string a, ref int i, string b, ref int j) {
            var x = DigitRun(a, ref i).TrimStart('0');
            var y = DigitRun(b, ref j).TrimStart('0');
            if (x.Length != y.Length) return x.Length.CompareTo(y.Length);
            return String.CompareOrdinal(x, y);
        }

        static string DigitRun(string text, ref int at) {
            var start = at;
            while (at < text.Length && Char.IsDigit(text[at])) at++;
            return text.Substring(start, at - start);
        }
    }
}
