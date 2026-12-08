// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Outliner {
    // The outline view items of the grouped outliner tree: a key and markup for each row and group, the object behind
    // each row key, the crossing group behind each group key, and where the inspected row or crossing group is.
    internal sealed class OutlineItems {
        readonly PatcherBehaviour host;
        readonly OutlinerGrouping.Result tree;
        readonly string crossingNodeKey;
        readonly string view = OutlinerGrouping.ByPlace ? "place/" : "category/";
        readonly Dictionary<SceneObservation, int> indices = new Dictionary<SceneObservation, int>();

        internal OutlineItems(PatcherBehaviour host, OutlinerGrouping.Result tree, string crossingNodeKey) {
            this.host = host;
            this.tree = tree;
            this.crossingNodeKey = crossingNodeKey;
            var entries = host.Scan.Inventory?.Entries;
            if (entries != null) {
                for (var i = 0; i < entries.Count; i++) indices[entries[i]] = i;
            }
            if (tree == null) return;
            var named = InventoryPresentationState.DistinctLabels(tree.Tops);
            foreach (var top in tree.Tops) Nest(null, top, Array.Empty<string>(), named);
        }

        internal List<UIOutlineItem> Tops { get; } = new List<UIOutlineItem>();
        internal Dictionary<string, SceneObservation> Rows { get; } = new Dictionary<string, SceneObservation>();
        internal Dictionary<string, (string NodeKey, OutlinerGrouping.GroupNode Node)> CrossingGroups { get; }
            = new Dictionary<string, (string, OutlinerGrouping.GroupNode)>();
        // The key of the inspected row, or of the selected crossing group while nothing is inspected, and the keys above it.
        internal string SelectedKey { get; private set; }
        internal string[] SelectedPath { get; private set; } = Array.Empty<string>();
        internal OutlinerGrouping.GroupNode SelectedCrossing { get; private set; }

        void Nest(UIOutlineItem holder, OutlineNode node, string[] above, IReadOnlyDictionary<OutlineNode, string> distinct) {
            UIOutlineItem made;
            string key;
            if (node.Row == null) {
                key = view + node.Key;
                var count = node.Count.ToString(CultureInfo.InvariantCulture);
                made = new UIOutlineItem(key, $"<alpha=#99>({count})<alpha=#FF> {ScenePatcherUi.Literal(node.Label)}") {
                    Tooltip = OutlinerTooltips.Folder(node),
                };
                if (tree.GroupNodes.TryGetValue(node.Key, out var group)) {
                    CrossingGroups[key] = (node.Key, group);
                    if (host.Inspected.Row == null && crossingNodeKey == node.Key) {
                        Select(key, above);
                        SelectedCrossing = group;
                    }
                }
            } else {
                key = RowKey(node.Row);
                if (ReferenceEquals(host.Inspected.Row, node.Row)) Select(key, above);
                var label = distinct.TryGetValue(node, out var shownLabel) ? shownLabel : node.Label;
                made = Row(key, node.Row, label, node.Context);
            }
            if (holder == null) Tops.Add(made);
            else holder.AddChild(made);
            if (node.Children.Count == 0) return;
            var below = above.Append(key).ToArray();
            var named = InventoryPresentationState.DistinctLabels(node.Children);
            foreach (var child in node.Children) Nest(made, child, below, named);
        }

        void Select(string key, string[] above) {
            SelectedKey = key;
            SelectedPath = above;
        }

        // A row's key stays the same across rebuilds while its object lives; the index tells apart rows that share one.
        string RowKey(SceneObservation item) {
            var index = indices[item].ToString(CultureInfo.InvariantCulture);
            var key = item.Handle is UnityEngine.Object handle
                ? $"row/{handle.GetInstanceID().ToString(CultureInfo.InvariantCulture)}/{item.Identity.Component}/{item.Family}"
                : $"index/{index}";
            return Rows.ContainsKey(key) ? $"{key}/{index}" : key;
        }

        UIOutlineItem Row(string key, SceneObservation item, string label, bool dimmed) {
            Rows[key] = item;
            var changed = host.Inspector.ModChanges.IsChanged(item);
            var added = host.Inspector.ModChanges.IsAdded(item);
            var failure = CommandBand.ShownFailure(changed, changed ? host.Inspector.ModChanges.FailureOf(item) : null);
            var markers = CommandBand.RowMarkers(item.Problems.Count != 0, changed, added, failure);
            var mark = InventoryPresentationState.RowMark(item);
            var context = mark == null ? "" : $"  <alpha=#99>{mark}<alpha=#FF>";
            var text = item.Active ? ScenePatcherUi.Literal(label) : $"<i>{ScenePatcherUi.Literal(label)}</i>";
            if (dimmed) text = $"<alpha=#99>{text}<alpha=#FF>";
            var inactive = item.Active ? "" : "  <alpha=#99>inactive<alpha=#FF>";
            var markup = $"{MarkerPrefix(markers)}{text}{context}{inactive}";
            return new UIOutlineItem(key, markup, item) { Tooltip = OutlinerTooltips.Row(tree, item, changed, failure) };
        }

        static string MarkerPrefix(string markers) {
            if (markers.Length == 0) return "";
            var colored = markers
                .Replace("!", Marker(ScenePatcherUi.Red, "!"))
                .Replace("*", Marker(ScenePatcherUi.Amber, "*"))
                .Replace("+", Marker(ScenePatcherUi.Green, "+"))
                .Replace("×", Marker(ScenePatcherUi.Red, "×"));
            return $"{colored} ";
        }

        static string Marker(string color, string sign) => $"<color={color}><b>{sign}</b></color>";
    }
}
