// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Scene;

internal enum OutlineLevel
{
    Row,
    Category,
    Kind,
    Place,
}

internal sealed class OutlineNode
{
    internal string? Key;
    internal string Label = "";
    internal OutlineLevel Level;
    internal bool Placeless;
    internal SceneObservation? Row;
    internal bool Context;
    internal int Count;
    internal SceneCategory? Category;
    internal readonly List<OutlineNode> Children = new();
}

internal sealed class OutlineEntry
{
    internal OutlineEntry(OutlineNode node, SceneCategory category, SceneKind? kind, string? place)
    {
        Node = node;
        Category = category;
        Kind = kind;
        Place = place;
    }

    internal OutlineNode Node { get; }
    internal SceneCategory Category { get; }
    internal SceneKind? Kind { get; }
    internal string? Place { get; }
}

internal static class OutlineTree
{
    internal const string NoPlaceLabel = "No place";
    const string CategoryKey = "c:",
        KindKey = "k:",
        PlaceKey = "p:",
        PlacelessKey = "n:";

    internal sealed class NaturalComparer : IComparer<string?>
    {
        internal static readonly NaturalComparer Instance = new();

        public int Compare(string? a, string? b)
        {
            a ??= "";
            b ??= "";
            int i = 0,
                j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (Char.IsDigit(a[i]) && Char.IsDigit(b[j]))
                {
                    int si = i,
                        sj = j;
                    while (i < a.Length && Char.IsDigit(a[i]))
                        i++;
                    while (j < b.Length && Char.IsDigit(b[j]))
                        j++;
                    var x = a.Substring(si, i - si).TrimStart('0');
                    var y = b.Substring(sj, j - sj).TrimStart('0');
                    if (x.Length != y.Length)
                        return x.Length.CompareTo(y.Length);
                    var byDigits = String.CompareOrdinal(x, y);
                    if (byDigits != 0)
                        return byDigits;
                    continue;
                }
                var byChar = Char.ToUpperInvariant(a[i]).CompareTo(Char.ToUpperInvariant(b[j]));
                if (byChar != 0)
                    return byChar;
                i++;
                j++;
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }
    }

    internal static HashSet<SceneCategory> KindCategories(IEnumerable<OutlineEntry> all)
    {
        var found = new HashSet<SceneCategory>();
        foreach (var category in all.Where(e => e.Kind != null).GroupBy(e => e.Category))
        {
            var kinds = category.GroupBy(e => e.Kind).ToArray();
            if (kinds.Length >= 2 && kinds.Where(k => k.Count() >= 2).Sum(k => k.Count()) * 2 >= category.Count())
                found.Add(category.Key);
        }
        return found;
    }

    static OutlineNode Folder(
        string key,
        string label,
        OutlineLevel level,
        IEnumerable<OutlineNode> children,
        bool placeless = false
    )
    {
        var folder = new OutlineNode
        {
            Key = key,
            Label = label,
            Level = level,
            Placeless = placeless,
        };
        folder.Children.AddRange(children);
        folder.Count = folder.Children.Sum(c => c.Count);
        return folder;
    }

    static IEnumerable<OutlineNode> Rows(IEnumerable<OutlineEntry> entries) =>
        entries
            .Select(e => e.Node)
            .OrderBy(n => n.Label, NaturalComparer.Instance)
            .ThenBy(n => n.Key, StringComparer.Ordinal);

    static IEnumerable<IGrouping<SceneCategory, OutlineEntry>> ByCategoryName(IEnumerable<OutlineEntry> entries) =>
        entries.GroupBy(e => e.Category).OrderBy(g => SceneObjectCategories.Name(g.Key), NaturalComparer.Instance);

    static IEnumerable<IGrouping<string?, OutlineEntry>> ByPlaceName(IEnumerable<OutlineEntry> entries) =>
        entries.GroupBy(e => e.Place, StringComparer.OrdinalIgnoreCase);

    static OutlineNode PlaceFolder(
        string parentKey,
        IGrouping<string?, OutlineEntry> place,
        Func<string, IEnumerable<OutlineNode>> children
    )
    {
        var key = parentKey + (place.Key == null ? PlacelessKey : PlaceKey + place.Key);
        return Folder(key, place.First().Place ?? NoPlaceLabel, OutlineLevel.Place, children(key), place.Key == null);
    }

    static IEnumerable<OutlineNode> Places(string key, IEnumerable<OutlineEntry> entries) =>
        ByPlaceName(entries)
            .OrderBy(g => g.Key ?? NoPlaceLabel, NaturalComparer.Instance)
            .Select(place => PlaceFolder(key + "/", place, _ => Rows(place)));

    static IEnumerable<OutlineNode> Kinds(
        string key,
        SceneCategory category,
        IEnumerable<OutlineEntry> entries,
        HashSet<SceneCategory> kindCategories,
        Func<string, IEnumerable<OutlineEntry>, IEnumerable<OutlineNode>> make
    ) =>
        !kindCategories.Contains(category)
            ? make(key, entries)
            : entries
                .GroupBy(e => e.Kind)
                .Select(kind =>
                {
                    var name = kind.Key is { } known ? SceneObjectKinds.Name(known) : null;
                    var kindKey = key + "/" + KindKey + kind.Key;
                    return Folder(kindKey, name ?? "Unspecified kind", OutlineLevel.Kind, make(kindKey, kind));
                })
                .OrderBy(folder => folder.Label, NaturalComparer.Instance);

    static OutlineNode CategoryFolder(
        string parentKey,
        IGrouping<SceneCategory, OutlineEntry> category,
        HashSet<SceneCategory> kindCategories,
        Func<string, IEnumerable<OutlineEntry>, IEnumerable<OutlineNode>> make
    )
    {
        var name = SceneObjectCategories.Name(category.Key);
        var key = parentKey + CategoryKey + name;
        var folder = Folder(key, name, OutlineLevel.Category, Kinds(key, category.Key, category, kindCategories, make));
        folder.Category = category.Key;
        return folder;
    }

    internal static List<OutlineNode> ByCategory(
        IEnumerable<OutlineEntry> entries,
        HashSet<SceneCategory> kindCategories
    ) => ByCategoryName(entries).Select(category => CategoryFolder("", category, kindCategories, Places)).ToList();

    internal static List<OutlineNode> ByPlace(
        IEnumerable<OutlineEntry> entries,
        HashSet<SceneCategory> kindCategories
    ) =>
        ByPlaceName(entries)
            .OrderBy(place => place.Key == null ? 1 : 0)
            .ThenBy(place => place.Key ?? NoPlaceLabel, NaturalComparer.Instance)
            .Select(place =>
                PlaceFolder("", place, key =>
                    ByCategoryName(place)
                        .Select(category =>
                            CategoryFolder(key + "/", category, kindCategories, (_, list) => Rows(list))
                        )
                )
            )
            .Where(folder => folder.Count > 0)
            .ToList();

    internal static List<string> Violations(
        IReadOnlyList<OutlineNode> tops,
        bool byPlace,
        IEnumerable<string> placeNames
    )
    {
        var found = new List<string>();
        var places = new HashSet<string>(placeNames, StringComparer.OrdinalIgnoreCase);
        void Ordered(IReadOnlyList<OutlineNode> list, string where)
        {
            for (var i = 1; i < list.Count; i++)
                if (NaturalComparer.Instance.Compare(list[i - 1].Label, list[i].Label) > 0 && !list[i - 1].Placeless)
                    found.Add("order: " + where + ": " + list[i - 1].Label + " before " + list[i].Label);
        }
        void Walk(OutlineNode node, string path)
        {
            if (node.Level == OutlineLevel.Row)
                return;
            var levels = node.Children.Select(child => child.Level).Distinct().ToArray();
            if (levels.Length > 1)
                found.Add("mixed: " + path + " holds " + String.Join(" and ", levels.Select(LevelName)));
            Ordered(node.Children, path);
            foreach (var child in node.Children)
            {
                var folder = child.Level != OutlineLevel.Row;
                if (folder && child.Label.StartsWith(node.Label, StringComparison.OrdinalIgnoreCase))
                    found.Add("repeat: " + path + " / " + child.Label);
                if (byPlace && folder && places.Contains(child.Label))
                    found.Add("nested place: " + path + " / " + child.Label);
                Walk(child, path + " / " + child.Label);
            }
        }
        Ordered(tops, "top level");
        foreach (var top in tops)
        {
            if (top.Level != (byPlace ? OutlineLevel.Place : OutlineLevel.Category))
                found.Add("top level: " + top.Label + " is not a " + (byPlace ? "place" : "category"));
            Walk(top, top.Label);
        }
        return found;
    }

    static string LevelName(OutlineLevel level) =>
        level switch
        {
            OutlineLevel.Category => CategoryKey,
            OutlineLevel.Kind => KindKey,
            OutlineLevel.Place => PlaceKey,
            _ => "row",
        };
}
