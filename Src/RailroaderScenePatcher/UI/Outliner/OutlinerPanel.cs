// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Panels;
using RailroaderScenePatcher.UI.Window;
using TMPro;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Outliner;

internal sealed class OutlineSelectionAfterLayout : MonoBehaviour
{
    (UIOutlineViewController Outline, UIState<string?> Selection, string Key, Action? AfterReveal)? pending;
    int restoreFrame;

    internal void Set(UIOutlineViewController view, UIState<string?> state, string selectedKey, Action? afterReveal)
    {
        pending = (view, state, selectedKey, afterReveal);
    }

    void OnEnable() => restoreFrame = Time.frameCount + 1;

    void LateUpdate()
    {
        if (Time.frameCount < restoreFrame || pending is not { } set)
            return;
        if (set.AfterReveal != null)
            set.AfterReveal();
        else if (set.Selection.Value == null)
            set.Outline.SetSelected(set.Key);
        Destroy(this);
    }
}

internal abstract class OutlineRowSetup : MonoBehaviour
{
    int preparedRows;

    protected abstract void Prepare(OutlineRowClickHandler row, global::UI.Tooltips.UITooltipProvider tooltip);

    protected void LateUpdate()
    {
        for (; preparedRows < transform.childCount; preparedRows++)
        {
            var row = transform.GetChild(preparedRows).GetComponent<OutlineRowClickHandler>();
            if (row != null)
                Prepare(row, row.Ensure<global::UI.Tooltips.UITooltipProvider>());
        }
    }
}

internal sealed class OutlineTooltipDelay : OutlineRowSetup
{
    const float Wait = 0.45f,
        Gap = 0.25f;
    static global::UI.Tooltips.UITooltipProvider? current;
    static string? currentTitle;
    static float since,
        lastAsked;
    internal Func<bool> ShowsAtOnce = () => false;

    protected override void Prepare(OutlineRowClickHandler row, global::UI.Tooltips.UITooltipProvider tooltip) =>
        tooltip.DynamicTooltipInfo = () => Ask(tooltip, ShowsAtOnce);

    static bool Reads(Func<bool> showsAtOnce)
    {
        try
        {
            return showsAtOnce();
        }
        catch (Exception)
        {
            return false;
        }
    }

    static TooltipInfo Ask(global::UI.Tooltips.UITooltipProvider row, Func<bool> showsAtOnce)
    {
        var title = row.Title;
        if (String.IsNullOrEmpty(title))
            return TooltipInfo.Empty;
        var now = Time.realtimeSinceStartup;
        if (!ReferenceEquals(current, row) || currentTitle != title || now - lastAsked > Gap)
        {
            current = row;
            currentTitle = title;
            since = now;
        }
        lastAsked = now;
        return !Reads(showsAtOnce) || now - since >= Wait ? Shown(title) : TooltipInfo.Empty;
    }

    internal static TooltipInfo Shown(string tooltip)
    {
        var lineEnd = tooltip.IndexOf('\n');
        if (lineEnd < 0)
            return new TooltipInfo(tooltip, String.Empty);
        return new TooltipInfo(tooltip.Substring(0, lineEnd), tooltip.Substring(lineEnd + 1));
    }
}

internal sealed class OutlineRowLock : OutlineRowSetup
{
    internal string? Reason;

    void Awake() => this.Ensure<CanvasGroup>().alpha = InactiveStyle.Alpha;

    protected override void Prepare(OutlineRowClickHandler row, global::UI.Tooltips.UITooltipProvider tooltip)
    {
        row.enabled = false;
        foreach (var disclosure in row.GetComponentsInChildren<Button>(true))
        {
            disclosure.enabled = false;
            disclosure.gameObject.layer = LayerMask.NameToLayer("UI");
        }
        tooltip.DynamicTooltipInfo = () =>
            new TooltipInfo(OutlineTooltipDelay.Shown(tooltip.Title ?? "").Title, EditReasons.Tooltip(null, Reason));
    }
}

internal sealed class OutlinerPanel(
    ScenePatcherUi ui,
    Func<SceneObservation?> selected,
    Func<SceneInventory?> inventory,
    EditFeedback feedback,
    Func<bool> tooltipShowsAtOnce,
    (
        Func<WindowLock> FileLock,
        Action<Action> LeaveCircuitEditor,
        Func<object, string, Action, bool> AskBeforeSelecting,
        Func<SceneObservation, bool> GuidedSelect,
        Action ClearInspection,
        Action<SceneObservation> Select,
        Action ReadPlacement,
        Func<SceneObservation, double[][]?> TrackPoints
    ) session,
    MilestonesPanel milestones,
    (
        Action<UIPanelBuilder> DrawLeftBand,
        Func<SceneObservation, bool> IsChanged,
        Func<SceneObservation, bool> IsAdded,
        Func<SceneObservation, FailureKind?> FailureOf,
        Func<SceneObservation, IReadOnlyList<InspectionProblem>> ProblemsOf,
        Func<string?> EditedModId
    ) inspector
)
{
    internal const float OutlinerWidth = 296,
        OutlinerLeastHeight = 120;
    internal const string SearchTitle = "Search objects",
        SearchTip =
            "Show only the objects whose name, number, category, kind, place, path, or marker ID contains the text you type.";
    internal const float DefaultWidth = OutlinerWidth,
        MinimumWidth = OutlinerWidth,
        RowDecoration = 80,
        OutlineIndent = 16f;
    const string OutlinerWidthKey = "window." + ScenePatchWindow.WindowIdentifier + ".outliner-width";
    static readonly FeedbackPlace FitPlace = new("Fit", general: true);

    UIOutlineViewState state = new UIOutlineViewState();
    readonly OutlinerExpansion expansion = new OutlinerExpansion();
    OutlinerFilter outlinerFilter;
    string filter = "";
    string drawnSearch = "";
    float width = DefaultWidth;
    string? crossingNodeKey;
    OutlinerGrouping.GroupNode? crossingNode;
    SceneObservation? clickedSelection;
    string? clickedCrossingNodeKey;
    UIPanel? rows;

    internal OutlinerFilter Filter => outlinerFilter;
    internal string SearchText => filter;
    internal string DrawnSearch => drawnSearch;
    internal float Width
    {
        get => width;
        set
        {
            width = value;
            StoreWidth(value);
        }
    }
    internal string? CrossingNodeKey
    {
        get => crossingNodeKey;
        set => crossingNodeKey = value;
    }
    internal OutlinerGrouping.GroupNode? CrossingNode
    {
        get => crossingNode;
        set => crossingNode = value;
    }

    internal bool SelectionMatchesOutlinerClick(SceneObservation? selected, string? currentCrossingKey) =>
        (selected != null && ReferenceEquals(selected, clickedSelection) && currentCrossingKey == null)
        || (selected == null && currentCrossingKey != null && currentCrossingKey == clickedCrossingNodeKey);

    internal void ClearCrossingNode()
    {
        crossingNodeKey = null;
        crossingNode = null;
    }

    internal void ForgetSelection()
    {
        expansion.ForgetSelection();
        state.ScrollOffset = 0f;
    }

    internal void ScrollToNextSelection() => expansion.ScrollToNextSelection();

    internal bool ScrollRequested => expansion.ScrollRequested;

    internal void RebuildRows() => rows?.SetNeedsRebuild();

    void CollapseAll()
    {
        state = new UIOutlineViewState();
    }

    internal void LoadStoredWidth()
    {
        width = ReadWidth();
    }

    internal void ResetWidth()
    {
        width = DefaultWidth;
        ForgetWidth();
    }

    static float ReadWidth()
    {
        try
        {
            var stored = Game.GlobalPreferences.GetFloat(OutlinerWidthKey, DefaultWidth);
            return Single.IsNaN(stored) || stored <= 0 ? DefaultWidth : stored;
        }
        catch
        {
            return DefaultWidth;
        }
    }

    static void StoreWidth(float value)
    {
        try
        {
            Game.GlobalPreferences.SetFloat(OutlinerWidthKey, value);
        }
        catch { }
    }

    static void ForgetWidth()
    {
        try
        {
            Game.GlobalPreferences.DeleteKey(OutlinerWidthKey);
        }
        catch { }
    }

    internal double[]? TrackPoint(SceneObservation entry)
    {
        var point = FocusTarget.Point(entry.FamilyId, null, session.TrackPoints(entry), out _);
        return point != null && point.Length >= 3 ? new[] { point[0], point[2] } : null;
    }

    internal void SelectCrossingNode(string key, OutlinerGrouping.GroupNode node) =>
        session.LeaveCircuitEditor(() =>
        {
            milestones.Close();
            if (selected() != null)
                session.ClearInspection();
            if (selected() != null)
                return;
            crossingNodeKey = key;
            crossingNode = node;
        });

    internal void FocusCrossingNode()
    {
        var point = crossingNode?.Point;
        if (point == null)
            return;
        try
        {
            PatcherBehaviour.JumpTo(new Vector3((float)point[0], (float)point[1], (float)point[2]));
        }
        catch (Exception e)
        {
            feedback.RefuseWithGuidance(PatcherBehaviour.FocusPlace, "Focus", e, WindowGuidance.FocusFailed);
        }
    }

    internal void Draw(UIPanelBuilder builder)
    {
        builder.ConfigureLayout(4f);
        inspector.DrawLeftBand(builder);
        UIPanel? results = null;
        builder
            .HStack(row =>
            {
                var search = row.AddFilterField(
                    filter,
                    value =>
                    {
                        filter = value ?? "";
                        results?.SetNeedsRebuild();
                    },
                    null,
                    true
                );
                var searchInput = search.GetComponentInChildren<TMP_InputField>(true);
                (searchInput != null ? searchInput.gameObject : search.gameObject)
                    .Ensure<global::UI.Tooltips.UITooltipProvider>()
                    .TooltipInfo = new TooltipInfo(SearchTitle, SearchTip);
                var searchWidth = search.Ensure<LayoutElement>();
                searchWidth.minWidth = 0;
                searchWidth.preferredWidth = 0;
                searchWidth.flexibleWidth = 1;
                searchWidth.layoutPriority = 2;
                ui.HelpButton(row, HelpRegion.Outliner, "Outliner");
                IConfigurableElement? fit = null;
                fit = ui.Button(row, "Fit", () => Fit(fit?.RectTransform.GetComponentInChildren<TMP_Text>(true)));
                fit.Tooltip("Fit names", "Fit the column to most names. Drag the divider to adjust the width.");
            })
            .Height(30);
        builder.AddSegmentedControlCompact(segments =>
        {
            var filters = new[]
            {
                (OutlinerFilter.All, InventoryPresentationState.AllFilter, "Show all objects."),
                (
                    OutlinerFilter.Changed,
                    InventoryPresentationState.ChangedFilter,
                    "Show the objects this mod changes."
                ),
                (
                    OutlinerFilter.Disabled,
                    InventoryPresentationState.DisabledFilter,
                    "Show disabled objects. Exclude objects that are inactive only because their parent is disabled."
                ),
                (
                    OutlinerFilter.Problems,
                    InventoryPresentationState.ProblemsFilter,
                    "Show objects with detected problems."
                ),
            };
            foreach (var (kind, caption, tip) in filters)
            {
                var target = kind;
                segments
                    .AddSegment(
                        caption,
                        outlinerFilter == target,
                        ui.LivePresentation.Action(() => outlinerFilter = target)
                    )
                    .Tooltip(caption, tip);
            }
        });
        TMP_Text? measure = null;
        ScenePatcherUi.HRow(builder, countRow =>
        {
            var countLine = ScenePatcherUi.Line(
                countRow,
                "<style=Footnote></style>",
                "Objects",
                "Inactive loaded objects are included.",
                ScenePatcherUi.RowHeight
            );
            measure = countLine.GetComponent<TMP_Text>();
            if (measure != null)
                measure.verticalAlignment = VerticalAlignmentOptions.Middle;
            var grow = countLine.Ensure<LayoutElement>();
            grow.flexibleWidth = 1;
            grow.minWidth = 0;
            OutlinerViewIcons.DrawCollapseAll(countRow, ui, () =>
            {
                CollapseAll();
                results?.SetNeedsRebuild();
            });
            OutlinerViewIcons.DrawSwitch(countRow, ui);
        });
        results = DrawRows(builder, measure, summary =>
            "<style=Footnote>" + ScenePatcherUi.Literal(summary) + "</style>"
        );
        rows = results;
        builder.AddHRule();
        milestones.DrawCommand(builder);
        builder.Spacer(4f);
        ScenePatcherUi.Line(builder, "<style=Footnote>Use Save, Undo, and Redo in the Map Editor</style>", null, null);
        ScenePatcherUi.Line(builder, "<style=Footnote>" + WindowGuidance.RefreshAfterEdits + "</style>", null, null);
        ScenePatcherUi.Line(builder, "<style=Footnote>Reload clears Undo and Redo history</style>", null, null);
        builder.Spacer(4f);
    }

    internal OutlinerGrouping.Result? BuildTree(out IReadOnlyList<SceneObservation> shown)
    {
        shown = Array.Empty<SceneObservation>();
        var narrowed = !String.IsNullOrEmpty(filter) || outlinerFilter != OutlinerFilter.All;
        try
        {
            var current = inventory();
            shown = OutlinerGrouping.Rows(
                current,
                filter,
                outlinerFilter,
                InventoryPresentationState.ChangedOrMade(inspector.IsChanged, inspector.EditedModId()),
                TrackPoint,
                inspector.ProblemsOf
            );
            return OutlinerGrouping.Build(shown, current?.Entries, filter, narrowed, TrackPoint);
        }
        catch (Exception e) when (!(e is OutOfMemoryException))
        {
            PatcherLog.Error("The patcher couldn't build the scene object outliner. " + PatcherLog.ReportToAuthor, e);
            return null;
        }
    }

    internal string Summary(OutlinerGrouping.Result? tree) =>
        inventory() is not { } current ? "Inspection is unavailable"
        : tree == null ? "The patcher couldn't build the outliner. Check the Player log for the cause."
        : OutlinerGrouping.Summary(tree, current.Entries);

    internal UIPanel DrawRows(UIPanelBuilder builder, TMP_Text? countLine, Func<string, string> countMarkup)
    {
        return builder.AddRebuildableSection(items =>
        {
            drawnSearch = filter;
            items.ConfigureLayout(4f);
            var rows = new List<UIOutlineItem>();
            var byKey = new Dictionary<string, SceneObservation>();
            var crossingKeys = new Dictionary<string, string>();
            string? selectedKey = null;
            var selectedPath = Array.Empty<string>();
            var indices = new Dictionary<SceneObservation, int>();
            var listed = inventory();
            if (listed != null)
                for (var i = 0; i < listed.Entries.Count; i++)
                    indices[listed.Entries[i]] = i;
            var tree = BuildTree(out var shown);
            var summary = Summary(tree);
            if (countLine != null)
                countLine.text = countMarkup(summary);
            if (tree != null && OutlinerGrouping.LogPending && inventory() is { } logged && logged.Entries.Count > 0)
            {
                OutlinerGrouping.LogPending = false;
                OutlinerGrouping.Log(tree, shown.Count, filter, outlinerFilter.ToString());
            }
            var view = OutlinerGrouping.ByPlace ? "place/" : "category/";
            UIOutlineItem Row(
                OutlinerGrouping.Result built,
                string key,
                SceneObservation item,
                string label,
                bool dimmed
            )
            {
                byKey[key] = item;
                var changed = inspector.IsChanged(item);
                var added = inspector.IsAdded(item);
                var failure = InventoryPresentationState.ShownFailure(
                    changed,
                    changed ? inspector.FailureOf(item) : null
                );
                var problems = inspector.ProblemsOf(item);
                var markers = InventoryPresentationState.RowMarkers(problems.Count != 0, changed, added, failure);
                var mark = InventoryPresentationState.RowMark(item);
                var context = mark == null ? "" : "  <alpha=#99>" + mark + "<alpha=#FF>";
                var prefix =
                    markers
                        .Replace("!", "<color=" + ScenePatcherUi.Red + "><b>!</b></color>")
                        .Replace("*", "<color=" + ScenePatcherUi.Amber + "><b>*</b></color>")
                        .Replace("+", "<color=" + ScenePatcherUi.Green + "><b>+</b></color>")
                        .Replace("×", "<color=" + ScenePatcherUi.Red + "><b>×</b></color>")
                    + (markers.Length == 0 ? "" : " ");
                var text = item.Active ? ScenePatcherUi.Literal(label) : "<i>" + ScenePatcherUi.Literal(label) + "</i>";
                if (dimmed)
                    text = "<alpha=#99>" + text + "<alpha=#FF>";
                var markup = prefix + text + context + (item.Active ? "" : "  <alpha=#99>inactive<alpha=#FF>");
                return new UIOutlineItem(key, markup, item)
                {
                    Tooltip = OutlinerGrouping.Tooltip(built, item, label, changed, failure, problems),
                };
            }
            void Nest(
                OutlinerGrouping.Result built,
                UIOutlineItem? holder,
                OutlineNode node,
                string[] above,
                IReadOnlyDictionary<OutlineNode, string> distinct
            )
            {
                UIOutlineItem made;
                string key;
                if (node.Row == null)
                {
                    key = view + node.Key;
                    made = new UIOutlineItem(
                        key,
                        "<alpha=#99>("
                            + node.Count.ToString(CultureInfo.InvariantCulture)
                            + ")<alpha=#FF> "
                            + ScenePatcherUi.Literal(node.Label)
                    )
                    {
                        Tooltip = OutlinerGrouping.FolderTooltip(node),
                    };
                    if (node.Key is string folderKey && built.GroupNodes.ContainsKey(folderKey))
                    {
                        crossingKeys[key] = folderKey;
                        if (selected() == null && crossingNodeKey == folderKey)
                        {
                            selectedKey = key;
                            selectedPath = above;
                            crossingNode = built.GroupNodes[folderKey];
                        }
                    }
                }
                else
                {
                    var item = node.Row;
                    var index = indices[item].ToString(CultureInfo.InvariantCulture);
                    key = item.Handle is UnityEngine.Object handle
                        ? "row/"
                            + handle.GetInstanceID().ToString(CultureInfo.InvariantCulture)
                            + "/"
                            + item.Identity.Component
                            + "/"
                            + item.Family
                        : "index/" + index;
                    if (byKey.ContainsKey(key))
                        key += "/" + index;
                    if (ReferenceEquals(selected(), item))
                    {
                        selectedKey = key;
                        selectedPath = above;
                    }
                    made = Row(
                        built,
                        key,
                        item,
                        distinct.TryGetValue(node, out var shownLabel) ? shownLabel : node.Label,
                        node.Context
                    );
                }
                if (holder == null)
                    rows.Add(made);
                else
                    holder.AddChild(made);
                if (node.Children.Count == 0)
                    return;
                var below = new string[above.Length + 1];
                if (above.Length != 0)
                    Array.Copy(above, below, above.Length);
                below[above.Length] = key;
                var named = InventoryPresentationState.DistinctLabels(node.Children);
                foreach (var child in node.Children)
                    Nest(built, made, child, below, named);
            }
            var emptyReason = InventoryPresentationState.EmptyListReason(inventory());
            if (emptyReason != null)
            {
                var reasonLine = items
                    .AddLabel(ScenePatcherUi.Literal(emptyReason))
                    .TextWrap(TextOverflowModes.Overflow, TextWrappingModes.Normal);
                var reasonLayout = reasonLine.Ensure<LayoutElement>();
                reasonLayout.minHeight = OutlinerLeastHeight;
                reasonLayout.flexibleHeight = 10000;
                foreach (var text in reasonLine.GetComponentsInChildren<TMP_Text>(true))
                    text.verticalAlignment = VerticalAlignmentOptions.Top;
                ui.LivePresentation.OutlinerView = null;
                return;
            }
            if (tree != null)
            {
                var named = InventoryPresentationState.DistinctLabels(tree.Tops);
                foreach (var top in tree.Tops)
                    Nest(tree, null, top, Array.Empty<string>(), named);
            }
            var nativeRows = new Dictionary<string, string>();
            if (outlinerFilter == OutlinerFilter.Problems)
                foreach (var (name, problem) in milestones.Problems())
                    if (name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var key = "native/" + nativeRows.Count.ToString(CultureInfo.InvariantCulture);
                        nativeRows[key] = name;
                        rows.Add(
                            new UIOutlineItem(
                                key,
                                "<color="
                                    + ScenePatcherUi.Red
                                    + "><b>!</b></color> "
                                    + ScenePatcherUi.Literal(name)
                                    + "  <alpha=#99>native object<alpha=#FF>"
                            )
                            {
                                Tooltip = name + "\n" + problem.Text + "\nClick to open Milestones.",
                            }
                        );
                    }
            var next = expansion.Update(filter, selectedKey, selectedPath, outlinerFilter, OutlinerGrouping.ByPlace);
            if (next.ResetScroll)
                state.ScrollOffset = 0f;
            foreach (var ancestor in next.OpenPath)
                state.SetExpanded(ancestor, true);
            var outlineSelection = new UIState<string?>(next.ScrollToSelection ? selectedKey : null);
            var outline = items.AddOutlineView(rows, state, outlineSelection, key =>
            {
                clickedSelection = null;
                clickedCrossingNodeKey = null;
                if (session.FileLock().Locked)
                {
                    RebuildRows();
                    return;
                }
                if (nativeRows.TryGetValue(key, out var native))
                {
                    ui.LivePresentation.Action(() => milestones.OpenAt(native))();
                    RebuildRows();
                    return;
                }
                if (!byKey.TryGetValue(key, out var observation))
                {
                    if (
                        tree != null
                        && crossingKeys.TryGetValue(key, out var nodeKey)
                        && tree.GroupNodes.TryGetValue(nodeKey, out var node)
                    )
                    {
                        ui.LivePresentation.Action(() =>
                        {
                            if (!session.AskBeforeSelecting(node, node.Label, () => SelectCrossingNode(nodeKey, node)))
                                SelectCrossingNode(nodeKey, node);
                        })();
                        if (crossingNodeKey == nodeKey)
                            clickedCrossingNodeKey = nodeKey;
                        else
                            RebuildRows();
                    }
                    return;
                }
                ui.LivePresentation.Action(() =>
                {
                    if (
                        !session.AskBeforeSelecting(observation, OutlinerGrouping.RowName(observation), () =>
                            SelectRow(observation, true)
                        )
                    )
                        SelectRow(observation, false);
                })();
                if (ReferenceEquals(selected(), observation))
                    clickedSelection = observation;
                else
                    RebuildRows();
            });
            outline.ForceExpand = next.ForceExpand;
            var scrollRect = outline.GetComponent<ScrollRect>();
            if (selectedKey != null)
            {
                Action? afterReveal = null;
                if (next.ScrollToSelection)
                    afterReveal = () =>
                    {
                        if (ui.LivePresentation.OutlinerView != scrollRect)
                            return;
                        state.ScrollOffset = scrollRect.content.anchoredPosition.y;
                        expansion.FinishScroll();
                    };
                outline
                    .gameObject.AddComponent<OutlineSelectionAfterLayout>()
                    .Set(outline, outlineSelection, selectedKey, afterReveal);
            }
            var fileLock = session.FileLock();
            if (fileLock.Locked)
                scrollRect.content.Ensure<OutlineRowLock>().Reason = fileLock.Reason;
            else
                scrollRect.content.Ensure<OutlineTooltipDelay>().ShowsAtOnce = tooltipShowsAtOnce;
            var listLayout = outline.GetComponent<LayoutElement>();
            listLayout.minHeight = OutlinerLeastHeight;
            listLayout.flexibleHeight = 10000;
            ui.LivePresentation.OutlinerView = scrollRect;
        });
    }

    void SelectRow(SceneObservation observation, bool afterDuplicate)
    {
        if (!session.GuidedSelect(observation) || !InventoryPresentationState.CanSelect(inventory(), observation))
            return;
        session.LeaveCircuitEditor(() =>
        {
            ClearCrossingNode();
            if (WindowInput.ClearsInspection(selected(), observation))
            {
                if (!afterDuplicate)
                    session.ClearInspection();
                return;
            }
            session.Select(observation);
            session.ReadPlacement();
        });
    }

    void Fit(TMP_Text? measure)
    {
        if (measure == null || inventory() == null)
            return;
        var widths = OutlinerGrouping
            .FitLabels()
            .Select(label => measure.GetPreferredValues(label.Key).x + Math.Max(0, label.Value - 1) * OutlineIndent)
            .ToArray();
        var divider = NativePresentation.DividerWidth + 26;
        Width = InventoryPresentationState.FitWidth(
            widths,
            RowDecoration,
            ui.LivePresentation.ContentWidth,
            MinimumWidth,
            ScenePatcherUi.InspectorMinimumWidth,
            divider
        );
        var wanted = InventoryPresentationState.FitWidth(
            widths,
            RowDecoration,
            100000,
            MinimumWidth,
            ScenePatcherUi.InspectorMinimumWidth,
            divider
        );
        if (wanted > width + 0.5f)
            feedback.Report(
                FitPlace,
                "Most names need "
                    + Mathf.RoundToInt(wanted)
                    + " px. The column is limited to "
                    + Mathf.RoundToInt(width)
                    + " px. Widen the window to show more.",
                StatusTone.Warning
            );
    }
}
