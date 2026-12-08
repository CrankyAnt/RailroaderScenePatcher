// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using TMPro;
using UI.Builder;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Outliner {
    internal sealed class OutlineSelectionAfterLayout : MonoBehaviour {
        UIOutlineViewController outline;
        UIState<string> selection;
        string key;
        Action afterReveal;
        int restoreFrame;

        internal void Set(UIOutlineViewController view, UIState<string> state, string selectedKey, Action afterReveal) {
            outline = view; selection = state; key = selectedKey; this.afterReveal = afterReveal;
        }

        void OnEnable() => restoreFrame = Time.frameCount + 1;

        void LateUpdate() {
            if (Time.frameCount < restoreFrame) return;
            if (afterReveal != null) afterReveal();
            else if (selection.Value == null) outline.SetSelected(key);
            Destroy(this);
        }
    }

    internal sealed class OutlineTooltipDelay : MonoBehaviour {
        const float Wait = 0.45f, Gap = 0.25f;
        static global::UI.Tooltips.UITooltipProvider current;
        static string currentTitle;
        static float since, lastAsked;
        readonly HashSet<global::UI.Tooltips.UITooltipProvider> wrapped = new HashSet<global::UI.Tooltips.UITooltipProvider>();
        float nextScan;

        void LateUpdate() {
            if (Time.unscaledTime < nextScan) return;
            nextScan = Time.unscaledTime + 0.2f;
            foreach (var provider in GetComponentsInChildren<global::UI.Tooltips.UITooltipProvider>(true)) {
                if (provider == null || !wrapped.Add(provider)) continue;
                var row = provider;
                row.DynamicTooltipInfo = () => Ask(row);
            }
        }

        static bool ShowsAtOnce() {
            try { return UiAccess.HasLastShownTooltip(global::UI.Tooltips.UITooltipController.Shared); }
            catch (Exception) { return false; }
        }

        static TooltipInfo Ask(global::UI.Tooltips.UITooltipProvider row) {
            var title = row.Title;
            if (String.IsNullOrEmpty(title)) return TooltipInfo.Empty;
            var now = Time.realtimeSinceStartup;
            if (!ReferenceEquals(current, row) || currentTitle != title || now - lastAsked > Gap) { current = row; currentTitle = title; since = now; }
            lastAsked = now;
            return !ShowsAtOnce() || now - since >= Wait ? Shown(title) : TooltipInfo.Empty;
        }

        // The game's tooltip box fits and wraps only its text, so a long line in the title runs past the box edge.
        // The first line, the name, stays the title, and the other lines become the text.
        static TooltipInfo Shown(string tooltip) {
            var lineEnd = tooltip.IndexOf('\n');
            if (lineEnd < 0) return new TooltipInfo(tooltip, String.Empty);
            return new TooltipInfo(tooltip.Substring(0, lineEnd), tooltip.Substring(lineEnd + 1));
        }
    }

    // Owns the outliner tree, search/filter state, column width persistence, and crossing-node selection.
    internal sealed class OutlinerPanel {
        internal const float OutlinerWidth = 296, OutlinerLeastHeight = 120;
        internal const string SearchTitle = "Search objects",
            SearchTip = "Show only the objects whose name, number, category, kind, place, path, or marker ID contains the text you type.";
        internal const float DefaultWidth = OutlinerWidth, MinimumWidth = OutlinerWidth, RowDecoration = 80, OutlineIndent = 16f;
        const string OutlinerWidthKey = "window." + ScenePatchWindow.WindowIdentifier + ".outliner-width";

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        UIOutlineViewState state = new UIOutlineViewState();
        readonly OutlinerExpansion expansion = new OutlinerExpansion();
        OutlinerFilter outlinerFilter;
        string filter = "";
        string drawnSearch = "";
        float width = DefaultWidth;
        string crossingNodeKey;
        OutlinerGrouping.GroupNode crossingNode;
        SceneObservation clickedSelection;
        string clickedCrossingNodeKey;
        UIPanel rows;

        internal OutlinerPanel(PatcherBehaviour host, ScenePatcherUi ui) { this.host = host; this.ui = ui; }

        internal OutlinerFilter Filter => outlinerFilter;
        internal string SearchText => filter;
        internal string DrawnSearch => drawnSearch;
        internal float Width { get => width; set { width = value; StoreWidth(value); } }
        internal string CrossingNodeKey { get => crossingNodeKey; set => crossingNodeKey = value; }
        internal OutlinerGrouping.GroupNode CrossingNode { get => crossingNode; set => crossingNode = value; }

        internal bool SelectionMatchesOutlinerClick(SceneObservation selected, string currentCrossingKey) =>
            (selected != null && ReferenceEquals(selected, clickedSelection) && currentCrossingKey == null)
            || (selected == null && currentCrossingKey != null && currentCrossingKey == clickedCrossingNodeKey);

        internal void ClearCrossingNode() { crossingNodeKey = null; crossingNode = null; }
        internal void ForgetSelection() { expansion.ForgetSelection(); state.ScrollOffset = 0f; }
        internal void ScrollToNextSelection() => expansion.ScrollToNextSelection();
        internal bool ScrollRequested => expansion.ScrollRequested;
        // Builds the rows again at the end of this frame, without the rest of the window.
        internal void RebuildRows() => rows?.SetNeedsRebuild();
        // Every group closes, as in the outliner after a reload. The inspected object stays inspected; its row opens
        // again only when it is chosen again.
        void CollapseAll() { state = new UIOutlineViewState(); }
        internal void LoadStoredWidth() { width = ReadWidth(); }
        internal void ResetWidth() { width = DefaultWidth; ForgetWidth(); }

        static float ReadWidth() {
            try { var stored = Game.GlobalPreferences.GetFloat(OutlinerWidthKey, DefaultWidth); return Single.IsNaN(stored) || stored <= 0 ? DefaultWidth : stored; }
            catch { return DefaultWidth; }
        }
        static void StoreWidth(float value) { try { Game.GlobalPreferences.SetFloat(OutlinerWidthKey, value); } catch { } }
        static void ForgetWidth() { try { Game.GlobalPreferences.DeleteKey(OutlinerWidthKey); } catch { } }

        internal double[] TrackPoint(SceneObservation entry) {
            var point = FocusTarget.Point(entry.Family, null, host.TrackPoints(entry), out _);
            return point != null && point.Length >= 3 ? new[] { point[0], point[2] } : null;
        }

        internal void SelectCrossingNode(string key, OutlinerGrouping.GroupNode node) => host.CrossingConnections.LeaveCircuitEditor(() => {
            if (host.Selected != null) host.ClearInspection();
            if (host.Selected != null) return;
            crossingNodeKey = key; crossingNode = node;
            clickedSelection = null; clickedCrossingNodeKey = key;
        });

        internal void FocusCrossingNode() {
            var point = crossingNode?.Point;
            if (point == null) return;
            try { PatcherBehaviour.JumpTo(new Vector3((float)point[0], (float)point[1], (float)point[2])); }
            catch (Exception e) { host.Feedback.Report("Focus", "Focus refused: " + PatcherLog.Reason(e, useBaseException: true), StatusTone.Bad); }
        }

        internal void Draw(UIPanelBuilder builder) {
            builder.ConfigureLayout(4f);
            host.Inspector.DrawLeftBandSection(builder);
            UIPanel results = null;
            builder.HStack(row => {
                var search = row.AddFilterField(filter, value => { filter = value; results?.SetNeedsRebuild(); }, null, true);
                var searchInput = search.GetComponentInChildren<TMP_InputField>(true);
                (searchInput != null ? searchInput.gameObject : search.gameObject).Ensure<global::UI.Tooltips.UITooltipProvider>().TooltipInfo = new TooltipInfo(SearchTitle, SearchTip);
                var searchWidth = search.Ensure<LayoutElement>();
                searchWidth.minWidth = 0; searchWidth.preferredWidth = 0; searchWidth.flexibleWidth = 1; searchWidth.layoutPriority = 2;
                ui.HelpButton(row, "outliner", "Outliner");
                IConfigurableElement fit = null;
                fit = ui.Button(row, "Fit", () => Fit(fit.RectTransform.GetComponentInChildren<TMP_Text>(true)));
                fit.Tooltip("Fit names", "Fit the column to most names. Drag the divider to adjust the width.");
            }).Height(30);
            builder.AddSegmentedControlCompact(segments => {
                var filters = new[] {
                    (OutlinerFilter.All, InventoryPresentationState.AllFilter, "Show all objects."),
                    (OutlinerFilter.Changed, InventoryPresentationState.ChangedFilter, "Show the objects this mod changes."),
                    (OutlinerFilter.Disabled, InventoryPresentationState.DisabledFilter, "Show the disabled objects. An object that is only inactive because its parent is disabled isn't shown."),
                    (OutlinerFilter.Problems, InventoryPresentationState.ProblemsFilter, "Show objects with detected problems.")
                };
                foreach (var (kind, caption, tip) in filters) {
                    var target = kind;
                    segments.AddSegment(caption, outlinerFilter == target, ui.Presentation.Action(() => outlinerFilter = target)).Tooltip(caption, tip);
                }
            });
            TMP_Text measure = null;
            ui.HRow(builder, countRow => {
                var countLine = ui.Line(countRow, "<style=Footnote></style>", "Objects", "Inactive loaded objects are included.", ScenePatcherUi.RowHeight);
                measure = countLine.GetComponent<TMP_Text>();
                if (measure != null) measure.verticalAlignment = VerticalAlignmentOptions.Middle;
                var grow = countLine.Ensure<LayoutElement>();
                grow.flexibleWidth = 1; grow.minWidth = 0;
                OutlinerViewIcons.DrawCollapseAll(countRow, ui, () => { CollapseAll(); results?.SetNeedsRebuild(); });
                OutlinerViewIcons.DrawSwitch(countRow, ui);
            });
            results = DrawRows(builder, measure, summary => "<style=Footnote>" + ScenePatcherUi.Literal(summary) + "</style>");
            rows = results;
            builder.AddHRule();
            builder.Spacer(4f);
            ui.Line(builder, "<style=Footnote>Use Save, Undo, and Redo in the Map Editor</style>", null, null);
            ui.Line(builder, "<style=Footnote>Click Refresh after Map Editor edits</style>", null, null);
            ui.Line(builder, "<style=Footnote>Reload clears Undo history</style>", null, null);
            builder.Spacer(4f);
        }

        internal OutlinerGrouping.Result BuildTree(out IReadOnlyList<SceneObservation> shown) {
            shown = Array.Empty<SceneObservation>();
            var narrowed = !String.IsNullOrEmpty(filter) || outlinerFilter != OutlinerFilter.All;
            try {
                shown = OutlinerGrouping.Rows(host.Inventory, filter, outlinerFilter, InventoryPresentationState.ChangedOrMade(host.Inspector.IsChanged, host.Inspector.EditedModId), TrackPoint);
                return OutlinerGrouping.Build(shown, host.Inventory?.Entries, filter, narrowed, TrackPoint);
            } catch (Exception e) when (!(e is OutOfMemoryException)) { PatcherLog.Error("The patcher couldn't build the scene object outliner. " + PatcherLog.ReportToAuthor, e); return null; }
        }

        internal string Summary(OutlinerGrouping.Result tree) =>
            host.Inventory == null ? "Inspection is unavailable" : tree == null ? "The patcher couldn't build the outliner. Check the Player log for the cause." : OutlinerGrouping.Summary(tree, host.Inventory.Entries);

        internal UIPanel DrawRows(UIPanelBuilder builder, TMP_Text countLine, Func<string, string> countMarkup) {
            return builder.AddRebuildableSection(items => {
                drawnSearch = filter ?? "";
                items.ConfigureLayout(4f);
                var rows = new List<UIOutlineItem>();
                var byKey = new Dictionary<string, SceneObservation>();
                var crossingKeys = new Dictionary<string, string>();
                string selectedKey = null;
                var selectedPath = Array.Empty<string>();
                var indices = new Dictionary<SceneObservation, int>();
                if (host.Inventory != null) for (var i = 0; i < host.Inventory.Entries.Count; i++) indices[host.Inventory.Entries[i]] = i;
                var tree = BuildTree(out var shown);
                var summary = Summary(tree);
                if (countLine != null) countLine.text = countMarkup(summary);
                if (tree != null && OutlinerGrouping.LogPending && host.Inventory != null && host.Inventory.Entries.Count > 0) {
                    OutlinerGrouping.LogPending = false;
                    OutlinerGrouping.Log(tree, shown.Count, filter, outlinerFilter.ToString());
                }
                var view = OutlinerGrouping.ByPlace ? "place/" : "category/";
                UIOutlineItem Row(string key, SceneObservation item, string label, bool dimmed) {
                    byKey[key] = item;
                    var changed = host.Inspector.IsChanged(item); var added = host.Inspector.IsAdded(item); var failure = ObjectLabels.ShownFailure(changed, changed ? host.Inspector.FailureOf(item) : null);
                    var markers = ObjectLabels.RowMarkers(item.Problems.Count != 0, changed, added, failure);
                    var mark = InventoryPresentationState.RowMark(item);
                    var context = mark == null ? "" : "  <alpha=#99>" + mark + "<alpha=#FF>";
                    var prefix = markers.Replace("!", "<color=" + ScenePatcherUi.Red + "><b>!</b></color>").Replace("*", "<color=" + ScenePatcherUi.Amber + "><b>*</b></color>").Replace("+", "<color=" + ScenePatcherUi.Green + "><b>+</b></color>").Replace("×", "<color=" + ScenePatcherUi.Red + "><b>×</b></color>") + (markers.Length == 0 ? "" : " ");
                    var text = item.Active ? ScenePatcherUi.Literal(label) : "<i>" + ScenePatcherUi.Literal(label) + "</i>";
                    if (dimmed) text = "<alpha=#99>" + text + "<alpha=#FF>";
                    var markup = prefix + text + context + (item.Active ? "" : "  <alpha=#99>inactive<alpha=#FF>");
                    return new UIOutlineItem(key, markup, item) { Tooltip = OutlinerGrouping.Tooltip(tree, item, changed, failure) };
                }
                void Nest(UIOutlineItem holder, InventoryPresentationState.OutlineNode node, string[] above, IReadOnlyDictionary<InventoryPresentationState.OutlineNode, string> distinct) {
                    UIOutlineItem made; string key;
                    if (node.Row == null) {
                        key = view + node.Key;
                        made = new UIOutlineItem(key, "<alpha=#99>(" + node.Count.ToString(CultureInfo.InvariantCulture) + ")<alpha=#FF> " + ScenePatcherUi.Literal(node.Label)) { Tooltip = OutlinerGrouping.FolderTooltip(node) };
                        if (tree.GroupNodes.ContainsKey(node.Key)) {
                            crossingKeys[key] = node.Key;
                            if (host.Selected == null && crossingNodeKey == node.Key) {
                                selectedKey = key; selectedPath = above; crossingNode = tree.GroupNodes[node.Key];
                            }
                        }
                    } else {
                        var item = node.Row;
                        var index = indices[item].ToString(CultureInfo.InvariantCulture);
                        key = item.Handle is UnityEngine.Object handle
                            ? "row/" + handle.GetInstanceID().ToString(CultureInfo.InvariantCulture) + "/" + item.Identity.Component + "/" + item.Family
                            : "index/" + index;
                        if (byKey.ContainsKey(key)) key += "/" + index;
                        if (ReferenceEquals(host.Selected, item)) { selectedKey = key; selectedPath = above; }
                        made = Row(key, item, distinct.TryGetValue(node, out var shownLabel) ? shownLabel : node.Label, node.Context);
                    }
                    if (holder == null) rows.Add(made); else holder.AddChild(made);
                    if (node.Children.Count == 0) return;
                    var below = new string[above.Length + 1];
                    if (above.Length != 0) Array.Copy(above, below, above.Length);
                    below[above.Length] = key;
                    var named = InventoryPresentationState.DistinctLabels(node.Children);
                    foreach (var child in node.Children) Nest(made, child, below, named);
                }
                var emptyReason = InventoryPresentationState.EmptyListReason(host.Inventory);
                if (emptyReason != null) {
                    var reasonLine = items.AddLabel(ScenePatcherUi.Literal(emptyReason)).TextWrap(TextOverflowModes.Overflow, TextWrappingModes.Normal);
                    var reasonLayout = reasonLine.Ensure<LayoutElement>();
                    reasonLayout.minHeight = OutlinerLeastHeight; reasonLayout.flexibleHeight = 10000;
                    foreach (var text in reasonLine.GetComponentsInChildren<TMP_Text>(true)) text.verticalAlignment = VerticalAlignmentOptions.Top;
                    ui.Presentation.OutlinerView = null;
                    return;
                }
                if (tree != null) { var named = InventoryPresentationState.DistinctLabels(tree.Tops); foreach (var top in tree.Tops) Nest(null, top, new string[0], named); }
                var next = expansion.Update(filter, selectedKey, selectedPath, outlinerFilter, OutlinerGrouping.ByPlace);
                if (next.ResetScroll) state.ScrollOffset = 0f;
                foreach (var ancestor in next.OpenPath) state.SetExpanded(ancestor, true);
                var outlineSelection = new UIState<string>(next.ScrollToSelection ? selectedKey : null);
                var outline = items.AddOutlineView(rows, state, outlineSelection, key => {
                    if (host.FilePanel.Locked) return;
                    if (!byKey.TryGetValue(key, out var observation)) {
                        if (tree != null && crossingKeys.TryGetValue(key, out var nodeKey) && tree.GroupNodes.TryGetValue(nodeKey, out var node))
                            ui.Presentation.Action(() => { if (!host.Duplicate.AskBeforeOutlinerSelection(node, node.Label, () => SelectCrossingNode(nodeKey, node))) SelectCrossingNode(nodeKey, node); })();
                        return;
                    }
                    ui.Presentation.Action(() => { if (!host.Duplicate.AskBeforeOutlinerSelection(observation, observation.DisplayName, () => SelectRow(observation, true))) SelectRow(observation, false); })();
                });
                outline.ForceExpand = next.ForceExpand;
                var scrollRect = outline.GetComponent<ScrollRect>();
                if (selectedKey != null) {
                    Action afterReveal = null;
                    if (next.ScrollToSelection) afterReveal = () => {
                        if (ui.Presentation.OutlinerView != scrollRect) return;
                        state.ScrollOffset = scrollRect.content.anchoredPosition.y;
                        expansion.FinishScroll();
                    };
                    outline.gameObject.AddComponent<OutlineSelectionAfterLayout>().Set(outline, outlineSelection, selectedKey, afterReveal);
                }
                outline.Ensure<OutlineTooltipDelay>();
                var listLayout = outline.GetComponent<LayoutElement>();
                listLayout.minHeight = OutlinerLeastHeight; listLayout.flexibleHeight = 10000;
                ui.Presentation.OutlinerView = scrollRect;
            });
        }

        void SelectRow(SceneObservation observation, bool afterDuplicate) {
            if (!host.Guided.Select(observation)) return;
            if (!host.InventoryPresentation.CanSelect(host.Inventory, observation)) return;
            host.CrossingConnections.LeaveCircuitEditor(() => {
                ClearCrossingNode();
                if (WindowInput.ClearsInspection(host.Selected, observation)) { if (!afterDuplicate) host.ClearInspection(); return; }
                host.CancelGizmo(); host.ClearSnap();
                host.Selected = host.InventoryPresentation.CurrentSelection(host.Inventory, observation);
                clickedSelection = host.Selected; clickedCrossingNodeKey = null;
                host.ReadPlacement();
            });
        }

        void Fit(TMP_Text measure) {
            if (measure == null || host.Inventory == null) return;
            var widths = OutlinerGrouping.FitLabels().Select(label => measure.GetPreferredValues(label.Key).x + Math.Max(0, label.Value - 1) * OutlineIndent).ToArray();
            var divider = NativePresentation.DividerWidth + 26;
            Width = InventoryPresentationState.FitWidth(widths, RowDecoration, ui.Presentation.ContentWidth, MinimumWidth, ScenePatcherUi.InspectorMinimumWidth, divider);
            var wanted = InventoryPresentationState.FitWidth(widths, RowDecoration, 100000, MinimumWidth, ScenePatcherUi.InspectorMinimumWidth, divider);
            if (wanted > width + 0.5f) host.Feedback.Report("Fit", "Most names need " + Mathf.RoundToInt(wanted) + " px. The column stops at " + Mathf.RoundToInt(width) + " px. Widen the window to show more.", StatusTone.Warning);
        }
    }
}
