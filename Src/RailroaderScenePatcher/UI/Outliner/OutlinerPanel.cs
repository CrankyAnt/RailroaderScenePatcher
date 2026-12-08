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
            outline = view;
            selection = state;
            key = selectedKey;
            this.afterReveal = afterReveal;
        }

        void OnEnable() => restoreFrame = Time.frameCount + 1;

        void LateUpdate() {
            if (Time.frameCount < restoreFrame) return;
            if (afterReveal != null) afterReveal();
            else if (selection.Value == null) outline.SetSelected(key);
            Destroy(this);
        }
    }

    // Owns the outliner tree, search/filter state, column width persistence, and crossing-node selection.
    internal sealed class OutlinerPanel {
        internal const float DefaultWidth = CommandBand.OutlinerWidth, MinimumWidth = CommandBand.OutlinerWidth;
        const float RowDecoration = 80, OutlineIndent = 16f;
        const string OutlinerWidthKey = "window." + ScenePatchWindow.WindowIdentifier + ".outliner-width";

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        UIOutlineViewState state = new UIOutlineViewState();
        readonly OutlinerExpansion expansion = new OutlinerExpansion();
        OutlinerFilter outlinerFilter;
        string filter = "";
        string drawnSearch = "";
        float width = DefaultWidth;
        OutlinerGrouping.GroupNode crossingNode;
        SceneObservation clickedSelection;
        string clickedCrossingNodeKey;
        UIPanel rows;

        internal OutlinerPanel(PatcherBehaviour host, ScenePatcherUi ui) {
            this.host = host;
            this.ui = ui;
        }

        internal OutlinerFilter Filter => outlinerFilter;
        internal string SearchText => filter;
        internal string DrawnSearch => drawnSearch;
        internal float Width {
            get => width;
            set {
                width = value;
                StoreWidth(value);
            }
        }
        internal string CrossingNodeKey { get; set; }
        internal OutlinerGrouping.GroupNode CrossingNode => crossingNode;

        internal bool SelectionMatchesOutlinerClick(SceneObservation selected, string currentCrossingKey) =>
            (selected != null && ReferenceEquals(selected, clickedSelection) && currentCrossingKey == null)
            || (selected == null && currentCrossingKey != null && currentCrossingKey == clickedCrossingNodeKey);

        internal void ClearCrossingNode() {
            CrossingNodeKey = null;
            crossingNode = null;
        }

        internal void ForgetSelection() {
            expansion.ForgetSelection();
            state.ScrollOffset = 0f;
        }

        internal void ScrollToNextSelection() => expansion.ScrollToNextSelection();
        internal bool ScrollRequested => expansion.ScrollRequested;
        // Builds the rows again at the end of this frame, without the rest of the window.
        internal void RebuildRows() => rows?.SetNeedsRebuild();
        // Every group closes, as in the outliner after a reload. The inspected object stays inspected; its row opens
        // again only when it is chosen again.
        void CollapseAll() => state = new UIOutlineViewState();
        internal void LoadStoredWidth() => width = ReadWidth();

        internal void ResetWidth() {
            width = DefaultWidth;
            ForgetWidth();
        }

        static float ReadWidth() {
            float stored;
            try {
                stored = Game.GlobalPreferences.GetFloat(OutlinerWidthKey, DefaultWidth);
            } catch {
                return DefaultWidth;
            }
            return Single.IsNaN(stored) || stored <= 0 ? DefaultWidth : stored;
        }
        static void StoreWidth(float value) { try { Game.GlobalPreferences.SetFloat(OutlinerWidthKey, value); } catch { } }
        static void ForgetWidth() { try { Game.GlobalPreferences.DeleteKey(OutlinerWidthKey); } catch { } }

        internal double[] TrackPoint(SceneObservation entry) {
            var point = FocusTarget.Point(entry.Family, null, host.Starter.TrackPoints(entry), out _);
            return point != null && point.Length >= 3 ? new[] { point[0], point[2] } : null;
        }

        internal void SelectCrossingNode(string key, OutlinerGrouping.GroupNode node) => host.CrossingConnections.LeaveCircuitEditor(() => {
            if (host.Inspected.Row != null) host.Inspection.Clear();
            if (host.Inspected.Row != null) return;
            CrossingNodeKey = key;
            crossingNode = node;
            clickedSelection = null;
            clickedCrossingNodeKey = key;
        });

        internal void FocusCrossingNode() {
            var point = crossingNode?.Point;
            if (point == null) return;
            try { CameraFocus.JumpTo(new Vector3((float)point[0], (float)point[1], (float)point[2])); }
            catch (Exception e) { host.Feedback.Report("Focus", $"Focus refused: {PatcherLog.Reason(e, useBaseException: true)}"); }
        }

        internal void Draw(UIPanelBuilder builder) {
            builder.ConfigureLayout(4f);
            host.Inspector.DrawLeftBandSection(builder);
            UIPanel results = null;
            builder.HStack(row => {
                var search = row.AddFilterField(filter, value => {
                    filter = value;
                    results?.SetNeedsRebuild();
                }, null, true);
                var searchInput = search.GetComponentInChildren<TMP_InputField>(true);
                var tipped = searchInput != null ? searchInput.gameObject : search.gameObject;
                var tooltip = tipped.Ensure<global::UI.Tooltips.UITooltipProvider>();
                tooltip.TooltipInfo = new TooltipInfo(CommandBand.SearchTitle, CommandBand.SearchTip);
                var searchWidth = search.Ensure<LayoutElement>();
                searchWidth.minWidth = 0;
                searchWidth.preferredWidth = 0;
                searchWidth.flexibleWidth = 1;
                searchWidth.layoutPriority = 2;
                ui.HelpButton(row, "outliner", "Outliner");
                IConfigurableElement fit = null;
                fit = ui.Button(row, "Fit", () => Fit(fit.RectTransform.GetComponentInChildren<TMP_Text>(true)));
                fit.Tooltip("Fit names", "Fit the column to most names. Drag the divider to adjust the width.");
            }).Height(30);
            builder.AddSegmentedControlCompact(segments => {
                var filters = new[] {
                    (OutlinerFilter.All, CommandBand.AllFilter, "Show all objects."),
                    (OutlinerFilter.Changed, CommandBand.ChangedFilter, "Show the objects this mod changes."),
                    (OutlinerFilter.Disabled, CommandBand.DisabledFilter,
                        "Show the disabled objects. An object that is only inactive because its parent is disabled isn't shown."),
                    (OutlinerFilter.Problems, CommandBand.ProblemsFilter, "Show objects with detected problems.")
                };
                foreach (var (kind, caption, tip) in filters)
                    segments.AddSegment(caption, outlinerFilter == kind, ui.Presentation.Action(() => outlinerFilter = kind))
                        .Tooltip(caption, tip);
            });
            TMP_Text measure = null;
            ui.HRow(builder, countRow => {
                var countLine = ui.Line(countRow, "<style=Footnote></style>", "Objects", "Inactive loaded objects are included.",
                    ScenePatcherUi.RowHeight);
                measure = countLine.GetComponent<TMP_Text>();
                if (measure != null) measure.verticalAlignment = VerticalAlignmentOptions.Middle;
                var grow = countLine.Ensure<LayoutElement>();
                grow.flexibleWidth = 1;
                grow.minWidth = 0;
                OutlinerViewIcons.DrawCollapseAll(countRow, ui, () => {
                    CollapseAll();
                    results?.SetNeedsRebuild();
                });
                OutlinerViewIcons.DrawSwitch(countRow, ui);
            });
            results = DrawRows(builder, measure, summary => $"<style=Footnote>{ScenePatcherUi.Literal(summary)}</style>");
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
                var modChanges = host.Inspector.ModChanges;
                var changed = InventoryPresentationState.ChangedOrMade(modChanges.IsChanged, modChanges.EditedModId);
                shown = OutlinerGrouping.Rows(host.Scan.Inventory, filter, outlinerFilter, changed, TrackPoint);
                return OutlinerGrouping.Build(shown, host.Scan.Inventory?.Entries, filter, narrowed, TrackPoint);
            } catch (Exception e) when (!(e is OutOfMemoryException)) {
                PatcherLog.Error($"The patcher couldn't build the scene object outliner. {PatcherLog.ReportToAuthor}", e);
                return null;
            }
        }

        internal string Summary(OutlinerGrouping.Result tree) {
            if (host.Scan.Inventory == null) return "Inspection is unavailable";
            if (tree == null) return "The patcher couldn't build the outliner. Check the Player log for the cause.";
            return OutlinerGrouping.Summary(tree, host.Scan.Inventory.Entries);
        }

        internal UIPanel DrawRows(UIPanelBuilder builder, TMP_Text countLine, Func<string, string> countMarkup) =>
            builder.AddRebuildableSection(items => {
                drawnSearch = filter ?? "";
                items.ConfigureLayout(4f);
                var tree = BuildTree(out var shown);
                if (countLine != null) countLine.text = countMarkup(Summary(tree));
                var inventory = host.Scan.Inventory;
                if (tree != null && OutlinerGrouping.LogPending && inventory != null && inventory.Entries.Count > 0) {
                    OutlinerGrouping.LogPending = false;
                    OutlinerGrouping.Log(tree, shown.Count, filter, outlinerFilter.ToString());
                }
                var emptyReason = InventoryPresentationState.EmptyListReason(inventory);
                if (emptyReason != null) {
                    DrawEmptyReason(items, emptyReason);
                    return;
                }
                var outline = new OutlineItems(host, tree, CrossingNodeKey);
                if (outline.SelectedCrossing != null) crossingNode = outline.SelectedCrossing;
                DrawOutline(items, outline);
            });

        void DrawEmptyReason(UIPanelBuilder items, string reason) {
            var reasonLine = items.AddLabel(ScenePatcherUi.Literal(reason)).TextWrap(TextOverflowModes.Overflow, TextWrappingModes.Normal);
            var reasonLayout = reasonLine.Ensure<LayoutElement>();
            reasonLayout.minHeight = CommandBand.OutlinerLeastHeight;
            reasonLayout.flexibleHeight = 10000;
            foreach (var text in reasonLine.GetComponentsInChildren<TMP_Text>(true)) text.verticalAlignment = VerticalAlignmentOptions.Top;
            ui.Presentation.OutlinerView = null;
        }

        void DrawOutline(UIPanelBuilder items, OutlineItems outline) {
            var selectedKey = outline.SelectedKey;
            var next = expansion.Update(filter, selectedKey, outline.SelectedPath, outlinerFilter, OutlinerGrouping.ByPlace);
            if (next.ResetScroll) state.ScrollOffset = 0f;
            foreach (var ancestor in next.OpenPath) state.SetExpanded(ancestor, true);
            var outlineSelection = new UIState<string>(next.ScrollToSelection ? selectedKey : null);
            var view = items.AddOutlineView(outline.Tops, state, outlineSelection, key => Click(key, outline));
            view.ForceExpand = next.ForceExpand;
            var scrollRect = view.GetComponent<ScrollRect>();
            if (selectedKey != null) {
                Action afterReveal = null;
                if (next.ScrollToSelection) afterReveal = () => {
                    if (ui.Presentation.OutlinerView != scrollRect) return;
                    state.ScrollOffset = scrollRect.content.anchoredPosition.y;
                    expansion.FinishScroll();
                };
                view.gameObject.AddComponent<OutlineSelectionAfterLayout>().Set(view, outlineSelection, selectedKey, afterReveal);
            }
            view.Ensure<OutlineTooltipDelay>();
            var listLayout = view.GetComponent<LayoutElement>();
            listLayout.minHeight = CommandBand.OutlinerLeastHeight;
            listLayout.flexibleHeight = 10000;
            ui.Presentation.OutlinerView = scrollRect;
        }

        // A click on a row inspects its object, a click on a crossing group selects the crossing; Duplicate asks first.
        void Click(string key, OutlineItems outline) {
            if (host.FilePanel.Locked) return;
            if (outline.Rows.TryGetValue(key, out var observation)) {
                ui.Presentation.Action(() => {
                    var name = observation.DisplayName;
                    var asked = host.Duplicate.AskBeforeOutlinerSelection(observation, name, () => SelectRow(observation, true));
                    if (!asked) SelectRow(observation, false);
                })();
                return;
            }
            if (!outline.CrossingGroups.TryGetValue(key, out var group)) return;
            var (nodeKey, node) = group;
            ui.Presentation.Action(() => {
                var asked = host.Duplicate.AskBeforeOutlinerSelection(node, node.Label, () => SelectCrossingNode(nodeKey, node));
                if (!asked) SelectCrossingNode(nodeKey, node);
            })();
        }

        void SelectRow(SceneObservation observation, bool afterDuplicate) {
            if (!host.Guided.Select(observation)) return;
            if (!host.InventoryPresentation.CanSelect(host.Scan.Inventory, observation)) return;
            host.CrossingConnections.LeaveCircuitEditor(() => {
                ClearCrossingNode();
                if (CommandBand.ClearsInspection(host.Inspected.Row, observation)) {
                    if (!afterDuplicate) host.Inspection.Clear();
                    return;
                }
                host.PlacementGizmo.Cancel();
                host.Snapping.Clear();
                host.Inspected.Row = host.InventoryPresentation.CurrentSelection(host.Scan.Inventory, observation);
                clickedSelection = host.Inspected.Row;
                clickedCrossingNodeKey = null;
                host.Fields.ReadPlacement();
            });
        }

        void Fit(TMP_Text measure) {
            if (measure == null || host.Scan.Inventory == null) return;
            var widths = OutlinerGrouping.FitLabels()
                .Select(label => measure.GetPreferredValues(label.Key).x + Math.Max(0, label.Value - 1) * OutlineIndent)
                .ToArray();
            var divider = OutlinerDivider.Width + 26;
            float FitWidth(float room) => InventoryPresentationState.FitWidth(
                widths, RowDecoration, room, MinimumWidth, ScenePatcherUi.InspectorMinimumWidth, divider);
            Width = FitWidth(ui.Presentation.ContentWidth);
            var wanted = FitWidth(100000);
            if (wanted > width + 0.5f) {
                host.Feedback.Report("Fit", $"Most names need {Mathf.RoundToInt(wanted)} px. "
                    + $"The column stops at {Mathf.RoundToInt(width)} px. Widen the window to show more.");
            }
        }
    }
}
