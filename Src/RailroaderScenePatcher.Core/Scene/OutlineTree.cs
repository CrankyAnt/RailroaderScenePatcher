// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using OutlineNode = RailroaderScenePatcher.Core.Scene.InventoryPresentationState.OutlineNode;

namespace RailroaderScenePatcher.Core.Scene {
    internal sealed class OutlineEntry {
        internal OutlineNode Node;
        internal string Category, Kind, Place;
    }

    // Folders hold either one child folder level or sorted object rows, never both.
    internal static class OutlineTree {
        internal const string NoPlace = "No place";
        internal const string CategoryKey = "c:", KindKey = "k:", PlaceKey = "p:";

        // Case-insensitive natural ordering so numeric suffixes sort by value (e.g., T-2 before T-10).
        internal sealed class NaturalComparer : IComparer<string> {
            internal static readonly NaturalComparer Instance = new NaturalComparer();
            public int Compare(string a, string b) {
                a = a ?? ""; b = b ?? "";
                int i = 0, j = 0;
                while (i < a.Length && j < b.Length) {
                    if (Char.IsDigit(a[i]) && Char.IsDigit(b[j])) {
                        int si = i, sj = j;
                        while (i < a.Length && Char.IsDigit(a[i])) i++;
                        while (j < b.Length && Char.IsDigit(b[j])) j++;
                        var x = a.Substring(si, i - si).TrimStart('0'); var y = b.Substring(sj, j - sj).TrimStart('0');
                        if (x.Length != y.Length) return x.Length.CompareTo(y.Length);
                        var byDigits = String.CompareOrdinal(x, y);
                        if (byDigits != 0) return byDigits;
                        continue;
                    }
                    var byChar = Char.ToUpperInvariant(a[i]).CompareTo(Char.ToUpperInvariant(b[j]));
                    if (byChar != 0) return byChar;
                    i++; j++;
                }
                return (a.Length - i).CompareTo(b.Length - j);
            }
        }

        // Show Kind subfolders only when >= 2 kinds exist and >= half of objects share a kind; computed on full inventory so searches keep tree shape.
        internal static HashSet<string> KindCategories(IEnumerable<OutlineEntry> all) {
            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (var category in (all ?? Enumerable.Empty<OutlineEntry>()).Where(e => e.Kind != null).GroupBy(e => e.Category)) {
                var kinds = category.GroupBy(e => e.Kind, StringComparer.OrdinalIgnoreCase).ToArray();
                if (kinds.Length >= 2 && kinds.Where(k => k.Count() >= 2).Sum(k => k.Count()) * 2 >= category.Count()) found.Add(category.Key);
            }
            return found;
        }

        static OutlineNode Folder(string key, string label, IEnumerable<OutlineNode> children) {
            var folder = new OutlineNode { Key = key, Label = label };
            folder.Children.AddRange(children);
            folder.Count = folder.Children.Sum(c => c.Count);
            return folder;
        }
        static IEnumerable<OutlineNode> Rows(IEnumerable<OutlineEntry> entries) =>
            entries.Select(e => e.Node).OrderBy(n => n.Label, NaturalComparer.Instance).ThenBy(n => n.Key, StringComparer.Ordinal);
        static IEnumerable<IGrouping<string, OutlineEntry>> Sorted(IEnumerable<IGrouping<string, OutlineEntry>> groups) => groups.OrderBy(g => g.Key, NaturalComparer.Instance);
        static IEnumerable<OutlineNode> Places(string key, IEnumerable<OutlineEntry> entries) =>
            Sorted(entries.GroupBy(e => e.Place ?? NoPlace, StringComparer.OrdinalIgnoreCase)).Select(place => Folder(key + "/" + PlaceKey + place.Key, place.First().Place ?? NoPlace, Rows(place)));
        static IEnumerable<OutlineNode> Kinds(string key, string category, IEnumerable<OutlineEntry> entries, HashSet<string> kindCategories, Func<string, IEnumerable<OutlineEntry>, IEnumerable<OutlineNode>> make) =>
            !kindCategories.Contains(category) ? make(key, entries)
            : entries.GroupBy(e => e.Kind, StringComparer.OrdinalIgnoreCase).Select(kind => {
                var kindKey = key + "/" + KindKey + kind.Key;
                return Folder(kindKey, kind.Key ?? "Unspecified kind", make(kindKey, kind));
            }).OrderBy(folder => folder.Label, NaturalComparer.Instance);

        internal static List<OutlineNode> ByCategory(IEnumerable<OutlineEntry> entries, HashSet<string> kindCategories) =>
            Sorted(entries.GroupBy(e => e.Category, StringComparer.Ordinal))
                .Select(category => Folder(CategoryKey + category.Key, category.Key, Kinds(CategoryKey + category.Key, category.Key, category, kindCategories, Places))).ToList();

        // Non-null places include empty place folders in unfiltered Place view.
        internal static List<OutlineNode> ByPlace(IEnumerable<OutlineEntry> entries, HashSet<string> kindCategories, IEnumerable<string> places) {
            var byPlace = entries.GroupBy(e => e.Place ?? NoPlace, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
            var names = (places ?? Enumerable.Empty<string>()).Concat(byPlace.Values.Select(g => g[0].Place ?? NoPlace)).Distinct(StringComparer.OrdinalIgnoreCase);
            return names.OrderBy(n => n == NoPlace ? 1 : 0).ThenBy(n => n, NaturalComparer.Instance).Select(name => {
                var key = PlaceKey + name;
                byPlace.TryGetValue(name, out var members);
                return Folder(key, name, Sorted((members ?? new OutlineEntry[0]).GroupBy(e => e.Category, StringComparer.Ordinal))
                    .Select(category => Folder(key + "/" + CategoryKey + category.Key, category.Key, Kinds(key + "/" + CategoryKey + category.Key, category.Key, category, kindCategories, (k, list) => Rows(list)))));
            }).ToList();
        }

        // Diagnostic check for mixed folder levels, sort order, repeated parent labels, or nested places.
        internal static List<string> Violations(IReadOnlyList<OutlineNode> tops, bool byPlace, IEnumerable<string> placeNames) {
            var found = new List<string>();
            var places = new HashSet<string>(placeNames ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            string Level(OutlineNode n) { if (n.Row != null || n.Key == null) return "row"; var last = n.Key.Substring(n.Key.LastIndexOf('/') + 1); return last.Length > 1 && last[1] == ':' ? last.Substring(0, 2) : "row"; }
            void Ordered(IReadOnlyList<OutlineNode> list, string where) {
                for (var i = 1; i < list.Count; i++) if (NaturalComparer.Instance.Compare(list[i - 1].Label, list[i].Label) > 0 && list[i - 1].Label != NoPlace) found.Add("order: " + where + ": " + list[i - 1].Label + " before " + list[i].Label);
            }
            void Walk(OutlineNode node, string path, int depth) {
                var levels = node.Children.Select(Level).Distinct().ToArray();
                if (Level(node) != "row" && levels.Length > 1) found.Add("mixed: " + path + " holds " + String.Join(" and ", levels));
                if (Level(node) != "row") Ordered(node.Children, path);
                foreach (var child in node.Children) {
                    if (Level(child) != "row" && child.Label.StartsWith(node.Label, StringComparison.OrdinalIgnoreCase)) found.Add("repeat: " + path + " / " + child.Label);
                    if (byPlace && Level(child) != "row" && places.Contains(child.Label)) found.Add("nested place: " + path + " / " + child.Label);
                    if (Level(node) != "row") Walk(child, path + " / " + child.Label, depth + 1);
                }
            }
            Ordered(tops, "top level");
            foreach (var top in tops) {
                if (Level(top) != (byPlace ? PlaceKey : CategoryKey)) found.Add("top level: " + top.Label + " is no " + (byPlace ? "place" : "category"));
                Walk(top, top.Label, 0);
            }
            return found;
        }
    }
}
