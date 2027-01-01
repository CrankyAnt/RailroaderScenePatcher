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
using UI;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;
using FitScope = (
    float Window,
    float Column,
    bool OfMilestones,
    RailroaderScenePatcher.Core.Scene.OutlinerFilter Filter,
    string Search
);

namespace RailroaderScenePatcher.UI.Outliner;

internal sealed class OutlineAfterRebuild : MonoBehaviour
{
    internal record struct Rebuilt(
        UIOutlineViewController Outline,
        ScrollRect Scroll,
        RectTransform WindowContent,
        UIOutlineViewState State,
        UIState<string?> Selection,
        string? SelectedKey,
        Action? AfterReveal
    );

    Rebuilt? rebuilt;
    int rebuiltFrame;
    Vector2 drawnSize;

    internal void Set(Rebuilt view) => rebuilt = view;

    void OnEnable()
    {
        rebuiltFrame = Time.frameCount;
        Canvas.preWillRenderCanvases += DrawRowsInSameFrame;
    }

    void OnDisable() => Canvas.preWillRenderCanvases -= DrawRowsInSameFrame;

    void DrawRowsInSameFrame()
    {
        if (Time.frameCount != rebuiltFrame || rebuilt is not { } view)
            return;
        LayoutRebuilder.ForceRebuildLayoutImmediate(view.WindowContent);
        var content = view.Scroll.content;
        var size = ((RectTransform)view.Scroll.transform).rect.size;
        if (size == drawnSize || content.rect.width <= 0)
            return;
        drawnSize = size;
        content.anchoredPosition = new Vector2(
            content.anchoredPosition.x,
            Mathf.Clamp(view.State.ScrollOffset, 0, Mathf.Max(0, content.rect.height - size.y))
        );
        view.Outline.SetItems(view.Outline.Items);
        if (view.SelectedKey == null || view.Selection.Value != null)
            return;
        view.Outline.SetSelected(view.SelectedKey);
        view.Selection.Value = null;
    }

    void LateUpdate()
    {
        if (Time.frameCount <= rebuiltFrame || rebuilt is not { } view)
            return;
        if (view.AfterReveal != null)
            view.AfterReveal();
        else if (view.SelectedKey != null && view.Selection.Value == null)
            view.Outline.SetSelected(view.SelectedKey);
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

internal sealed class OutlineSelection : MonoBehaviour
{
    const string RowNameStart = "Row ";
    internal Func<string, bool> Holds = _ => false;

    void LateUpdate()
    {
        foreach (Transform row in transform)
        {
            var highlight = row.Find("Highlight");
            if (
                highlight == null
                || !row.name.StartsWith(RowNameStart, StringComparison.Ordinal)
                || highlight.GetComponent<Image>() is not { enabled: false } background
                || !Holds(row.name.Substring(RowNameStart.Length))
            )
                continue;
            background.enabled = true;
            foreach (var text in row.GetComponentsInChildren<TMP_Text>(true))
                text.color = Color.black;
            foreach (var disclosure in row.GetComponentsInChildren<Button>(true))
                disclosure.targetGraphic.color = Color.black;
        }
    }
}

internal sealed class OutlineRows
{
    internal readonly List<UIOutlineItem> Rows = new();
    internal string Summary = "";
    internal string? EmptyReason;
    internal Func<string, IEnumerable<string>, bool> Click = (_, _) => true;
    internal Func<string, bool>? Holds;

    internal string? SelectedKey { get; private set; }
    internal string[] SelectedPath { get; private set; } = Array.Empty<string>();

    internal void Select(string key, params string[] path)
    {
        SelectedKey = key;
        SelectedPath = path;
    }
}

internal sealed class OutlinerPanel(
    ScenePatcherUi ui,
    Func<ObjectSelection> selection,
    Func<SceneInventory?> inventory,
    EditFeedback feedback,
    Func<bool> tooltipShowsAtOnce,
    (
        Func<WindowLock> FileLock,
        Action<Action> LeaveCircuitEditor,
        Func<object, string, Action, bool> AskBeforeSelecting,
        Action ClearInspection,
        Action<ObjectSelection> Select,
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
    internal const float DefaultWidth = OutlinerWidth,
        MinimumWidth = OutlinerWidth,
        NativeRowPadding = 24f,
        NativeRowIndent = 18f;
    const string OutlinerWidthKey = "window." + ScenePatchWindow.WindowIdentifier + ".outliner-width";
    static readonly FeedbackPlace FitPlace = new("Fit", general: true);

    sealed class OutlineList
    {
        internal readonly OutlinerExpansion Expansion = new();
        internal UIOutlineViewState State = new();
        internal OutlinerFilter Filter;
        internal string Search = "",
            DrawnSearch = "";
    }

    readonly OutlineList objectList = new(),
        milestoneList = new();
    float width = DefaultWidth;
    string? crossingNodeKey;
    OutlinerGrouping.GroupNode? crossingNode;
    ObjectSelection clickedSelection = ObjectSelection.None;
    string? clickedCrossingNodeKey;
    UIPanel? rows;
    IReadOnlyList<UIOutlineItem> drawnRows = Array.Empty<UIOutlineItem>();
    (EditFeedback.Message Message, FitScope Scope)? fitMessage;

    OutlineList Shown => ShowsMilestones ? milestoneList : objectList;
    internal bool ShowsMilestones => milestones.Open && !ui.LivePresentation.Compact;
    internal OutlinerFilter Filter => Shown.Filter;
    internal string SearchText => Shown.Search;
    internal string DrawnSearch => Shown.DrawnSearch;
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

    internal bool SelectionMatchesOutlinerClick(ObjectSelection selected, string? currentCrossingKey) =>
        (selected.Any && selected.IsSame(clickedSelection) && currentCrossingKey == null)
        || (!selected.Any && currentCrossingKey != null && currentCrossingKey == clickedCrossingNodeKey);

    internal void ClearCrossingNode()
    {
        crossingNodeKey = null;
        crossingNode = null;
    }

    internal void ForgetSelection()
    {
        objectList.Expansion.ForgetSelection();
        objectList.State.ScrollOffset = 0f;
    }

    internal void ScrollToNextSelection() => objectList.Expansion.ScrollToNextSelection();

    internal void RevealNextSelection()
    {
        objectList.Search = "";
        objectList.Filter = OutlinerFilter.All;
        ScrollToNextSelection();
    }

    internal void RevealMilestoneRow() => milestoneList.Expansion.ScrollToNextSelection();

    internal void RevealFilteredMilestoneRow()
    {
        if (MilestoneRows.List(milestones, milestoneList.Search, milestoneList.Filter).SelectedKey == null)
        {
            milestoneList.Search = "";
            milestoneList.Filter = OutlinerFilter.All;
        }
        RevealMilestoneRow();
    }

    internal bool ScrollRequested => Shown.Expansion.ScrollRequested;

    internal void RebuildRows() => rows?.SetNeedsRebuild();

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
            if (selection().Any)
                session.ClearInspection();
            if (selection().Any)
                return;
            crossingNodeKey = key;
            crossingNode = node;
        });

    internal void Draw(UIPanelBuilder builder)
    {
        builder.ConfigureLayout(4f);
        inspector.DrawLeftBand(builder);
        var list = Shown;
        var ofMilestones = ShowsMilestones;
        UIPanel? results = null;
        TMP_Text? measure = null;
        builder
            .HStack(row =>
            {
                var search = row.AddFilterField(
                    list.Search,
                    value =>
                    {
                        list.Search = value ?? "";
                        results?.SetNeedsRebuild();
                    },
                    null,
                    true
                );
                var searchInput = search.GetComponentInChildren<TMP_InputField>(true);
                (searchInput != null ? searchInput.gameObject : search.gameObject)
                    .Ensure<global::UI.Tooltips.UITooltipProvider>()
                    .TooltipInfo = ofMilestones
                    ? new TooltipInfo(
                        "Search milestones",
                        "Show only the milestones and objects whose names contain the text you type."
                    )
                    : new TooltipInfo(
                        "Search objects",
                        "Show only the objects whose name, number, category, kind, place, path, marker ID, or \"inspection only\" label contains the text you type."
                    );
                var searchWidth = search.Ensure<LayoutElement>();
                searchWidth.minWidth = 0;
                searchWidth.preferredWidth = 0;
                searchWidth.flexibleWidth = 1;
                searchWidth.layoutPriority = 2;
                ui.HelpButton(row, HelpRegion.Outliner, "Outliner");
                ui.Button(row, "Fit", () => Fit(measure))
                    .Tooltip("Fit names", "Fit the column to most names. Drag the divider to adjust the width.");
            })
            .Height(30);
        builder.AddSegmentedControlCompact(segments =>
        {
            var filters = new[]
            {
                (
                    OutlinerFilter.All,
                    InventoryPresentationState.AllFilter,
                    ofMilestones ? "Show all milestones." : "Show all objects."
                ),
                (
                    OutlinerFilter.Changed,
                    InventoryPresentationState.ChangedFilter,
                    ofMilestones
                        ? "Show milestones this mod marks as completed, and objects with a link or removed mark from this mod."
                        : "Show the objects this mod changes."
                ),
                (
                    OutlinerFilter.Disabled,
                    InventoryPresentationState.DisabledFilter,
                    ofMilestones
                        ? "Show objects that are disabled or marked as removed."
                        : "Show disabled objects. Exclude objects that are inactive only because their parent is disabled."
                ),
                (
                    OutlinerFilter.Problems,
                    InventoryPresentationState.ProblemsFilter,
                    ofMilestones
                        ? "Show milestones with problems, missing objects, and objects with link or mark problems."
                        : "Show objects with detected problems. Click Milestones to see milestone problems."
                ),
            };
            foreach (var (kind, caption, tip) in filters)
            {
                var target = kind;
                segments
                    .AddSegment(caption, list.Filter == target, ui.LivePresentation.Action(() => list.Filter = target))
                    .Tooltip(caption, tip);
            }
        });
        ScenePatcherUi.HRow(builder, countRow =>
        {
            var countLine = ScenePatcherUi.Line(
                countRow,
                "<style=Footnote></style>",
                ofMilestones ? "Milestones" : "Objects",
                ofMilestones
                    ? "This count includes linked objects from all enabled mods."
                    : "Inactive loaded objects are included.",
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
                list.State = new UIOutlineViewState();
                results?.SetNeedsRebuild();
            });
            if (!ofMilestones)
                OutlinerViewIcons.DrawSwitch(countRow, ui);
        });
        results = DrawRows(builder, measure, summary =>
            "<style=Footnote>" + ScenePatcherUi.Literal(summary) + "</style>"
        );
        milestones.DrawSwitch(builder);
        builder.AddHRule();
        builder.Spacer(4f);
        ScenePatcherUi.Line(builder, "<style=Footnote>Use Save, Undo, and Redo in the Map Editor</style>", null, null);
        ScenePatcherUi.Line(builder, "<style=Footnote>" + WindowGuidance.RefreshAfterEdits + "</style>", null, null);
        ScenePatcherUi.Line(builder, "<style=Footnote>Reload clears Undo and Redo history</style>", null, null);
        builder.Spacer(4f);
    }

    internal OutlinerGrouping.Result? BuildTree(out IReadOnlyList<SceneObservation> shown)
    {
        shown = Array.Empty<SceneObservation>();
        var filter = objectList.Search;
        var narrowed = !String.IsNullOrEmpty(filter) || objectList.Filter != OutlinerFilter.All;
        try
        {
            var current = inventory();
            shown = OutlinerGrouping.Rows(
                current,
                filter,
                objectList.Filter,
                InventoryPresentationState.ChangedOrMade(inspector.IsChanged, inspector.EditedModId()),
                TrackPoint,
                inspector.ProblemsOf
            );
            return OutlinerGrouping.Build(shown, current?.Entries, filter, narrowed, TrackPoint);
        }
        catch (Exception e) when (!(e is OutOfMemoryException))
        {
            PatcherLog.Error("The patcher couldn't build the scene object outliner.", ReportTo.PatcherAuthor, e);
            return null;
        }
    }

    internal string Summary(OutlinerGrouping.Result? tree) =>
        inventory() is not { } current ? "Inspection is unavailable"
        : tree == null ? "The patcher couldn't build the outliner. Check the Player log for the cause."
        : OutlinerGrouping.Summary(tree, current.Entries);

    internal UIPanel DrawRows(UIPanelBuilder builder, TMP_Text? countLine, Func<string, string> countMarkup)
    {
        return rows = builder.AddRebuildableSection(items =>
        {
            var list = Shown;
            list.DrawnSearch = list.Search;
            items.ConfigureLayout(4f);
            var listing = ShowsMilestones ? MilestoneRows.List(milestones, list.Search, list.Filter) : ListObjects();
            drawnRows = listing.Rows;
            if (countLine != null)
                countLine.text = countMarkup(listing.Summary);
            if (listing.EmptyReason is { } emptyReason)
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
            var next = list.Expansion.Update(
                list.Search,
                listing.SelectedKey,
                listing.SelectedPath,
                list.Filter,
                !ShowsMilestones && OutlinerGrouping.ByPlace
            );
            if (next.ResetScroll)
                list.State.ScrollOffset = 0f;
            foreach (var ancestor in next.OpenPath)
                list.State.SetExpanded(ancestor, true);
            var outlineSelection = new UIState<string?>(next.ScrollToSelection ? listing.SelectedKey : null);
            var outline = items.AddOutlineView(listing.Rows, list.State, outlineSelection, key =>
            {
                clickedSelection = ObjectSelection.None;
                clickedCrossingNodeKey = null;
                if (session.FileLock().Locked)
                {
                    RebuildRows();
                    return;
                }
                if (!listing.Click(key, VisibleKeys(listing.Rows, list.State, next.ForceExpand)))
                    RebuildRows();
            });
            outline.ForceExpand = next.ForceExpand;
            var scrollRect = outline.GetComponent<ScrollRect>();
            Action? afterReveal = null;
            if (next.ScrollToSelection && listing.SelectedKey != null)
                afterReveal = () =>
                {
                    if (ui.LivePresentation.OutlinerView != scrollRect)
                        return;
                    list.State.ScrollOffset = scrollRect.content.anchoredPosition.y;
                    list.Expansion.FinishScroll();
                };
            outline
                .gameObject.AddComponent<OutlineAfterRebuild>()
                .Set(
                    new OutlineAfterRebuild.Rebuilt(
                        outline,
                        scrollRect,
                        ui.LivePresentation.MainWindow.NativeWindow.contentRectTransform,
                        list.State,
                        outlineSelection,
                        listing.SelectedKey,
                        afterReveal
                    )
                );
            if (listing.Holds is { } holds)
                scrollRect.content.Ensure<OutlineSelection>().Holds = holds;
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

    static IEnumerable<string> VisibleKeys(
        IReadOnlyList<UIOutlineItem> rows,
        UIOutlineViewState state,
        bool forceExpand
    ) => UIOutlineFlattener.Flatten(rows, state, forceExpand).Select(row => row.Item.Identifier);

    OutlineRows ListObjects()
    {
        var selected = selection();
        var listing = new OutlineRows { EmptyReason = InventoryPresentationState.EmptyListReason(inventory()) };
        var rows = listing.Rows;
        var byKey = new Dictionary<string, SceneObservation>();
        var crossingKeys = new Dictionary<string, string>();
        var indices = new Dictionary<SceneObservation, int>();
        var listed = inventory();
        if (listed != null)
            for (var i = 0; i < listed.Entries.Count; i++)
                indices[listed.Entries[i]] = i;
        var tree = BuildTree(out var shown);
        listing.Summary = Summary(tree);
        if (tree != null && OutlinerGrouping.LogPending && inventory() is { } logged && logged.Entries.Count > 0)
        {
            OutlinerGrouping.LogPending = false;
            OutlinerGrouping.Log(tree, shown.Count, objectList.Search, objectList.Filter.ToString());
        }
        var view = OutlinerGrouping.ByPlace ? "place/" : "category/";
        UIOutlineItem Row(OutlinerGrouping.Result built, string key, SceneObservation item, string label, bool dimmed)
        {
            byKey[key] = item;
            var changed = inspector.IsChanged(item);
            var added = inspector.IsAdded(item);
            var failure = InventoryPresentationState.ShownFailure(changed, changed ? inspector.FailureOf(item) : null);
            var problems = inspector.ProblemsOf(item);
            var markers = InventoryPresentationState.RowMarkers(problems.Count != 0, changed, added, failure);
            var markup = RowMarkup(markers, label, InventoryPresentationState.RowMark(item), !item.Active, dimmed);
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
                made = new UIOutlineItem(key, FolderMarkup(node.Count, node.Label))
                {
                    Tooltip = OutlinerGrouping.FolderTooltip(node),
                };
                if (node.Key is string folderKey && built.GroupNodes.ContainsKey(folderKey))
                {
                    crossingKeys[key] = folderKey;
                    if (!selected.Any && crossingNodeKey == folderKey)
                    {
                        listing.Select(key, above);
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
                if (ReferenceEquals(selected.Anchor, item))
                {
                    listing.Select(key, above);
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
        if (tree != null)
        {
            var named = InventoryPresentationState.DistinctLabels(tree.Tops);
            foreach (var top in tree.Tops)
                Nest(tree, null, top, Array.Empty<string>(), named);
        }
        listing.Holds = key =>
            selection() is { Several: true } several && byKey.TryGetValue(key, out var row) && several.Contains(row);
        listing.Click = (key, visible) =>
        {
            var several = GameInput.IsControlDown || GameInput.IsShiftDown;
            if (!byKey.TryGetValue(key, out var row))
            {
                if (several)
                    return false;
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
                    if (crossingNodeKey != nodeKey)
                        return false;
                    clickedCrossingNodeKey = nodeKey;
                }
                return true;
            }
            var observation = InventoryPresentationState.CurrentSelection(inventory(), row) ?? row;
            Action<bool> select = afterDuplicate => SelectRow(observation, afterDuplicate);
            if (GameInput.IsShiftDown)
            {
                var listedRows = visible
                    .Select(shownKey => byKey.TryGetValue(shownKey, out var shownRow) ? shownRow : null)
                    .OfType<SceneObservation>()
                    .ToArray();
                select = _ => ChangeSelection(current => current.Through(observation, listedRows));
            }
            else if (GameInput.IsControlDown)
                select = _ => ChangeSelection(current => current.Toggled(observation));
            ui.LivePresentation.Action(() =>
            {
                if (!session.AskBeforeSelecting(observation, OutlinerGrouping.RowName(observation), () => select(true)))
                    select(false);
            })();
            if (!several && !ReferenceEquals(selection().Single, observation))
                return false;
            clickedSelection = selection();
            return !several;
        };
        return listing;
    }

    internal static string FolderMarkup(int count, string label, string markers = "") =>
        Marked(
            markers,
            "<alpha=#99>("
                + count.ToString(CultureInfo.InvariantCulture)
                + ")<alpha=#FF> "
                + ScenePatcherUi.Literal(label),
            null
        );

    static string Marked(string markers, string text, string? mark) =>
        markers
            .Replace("!", "<color=" + ScenePatcherUi.Red + "><b>!</b></color>")
            .Replace("*", "<color=" + ScenePatcherUi.Amber + "><b>*</b></color>")
            .Replace("+", "<color=" + ScenePatcherUi.Green + "><b>+</b></color>")
            .Replace("×", "<color=" + ScenePatcherUi.Red + "><b>×</b></color>")
        + (markers.Length == 0 ? "" : " ")
        + text
        + (mark == null ? "" : "  <alpha=#99>" + mark + "<alpha=#FF>");

    internal static string RowMarkup(string markers, string label, string? mark, bool inactive, bool dimmed = false)
    {
        var text = inactive ? "<i>" + ScenePatcherUi.Literal(label) + "</i>" : ScenePatcherUi.Literal(label);
        if (dimmed)
            text = "<alpha=#99>" + text + "<alpha=#FF>";
        return Marked(markers, text, mark) + (inactive ? "  <alpha=#99>inactive<alpha=#FF>" : "");
    }

    void SelectRow(SceneObservation observation, bool afterDuplicate)
    {
        if (!InventoryPresentationState.CanSelect(inventory(), observation))
            return;
        session.LeaveCircuitEditor(() =>
        {
            ClearCrossingNode();
            if (WindowInput.ClearsInspection(selection().Single, observation))
            {
                if (!afterDuplicate)
                    session.ClearInspection();
                return;
            }
            session.Select(ObjectSelection.Of(observation));
            session.ReadPlacement();
        });
    }

    void ChangeSelection(Func<ObjectSelection, ObjectSelection> change) =>
        session.LeaveCircuitEditor(() =>
        {
            ClearCrossingNode();
            var changed = change(selection());
            if (!changed.Any)
            {
                session.ClearInspection();
                return;
            }
            session.Select(changed);
            session.ReadPlacement();
        });

    FitScope CurrentScope() => (ui.LivePresentation.ContentWidth, width, ShowsMilestones, Filter, SearchText);

    internal void WithdrawStaleFit()
    {
        if (fitMessage is not { } shown || shown.Scope == CurrentScope())
            return;
        fitMessage = null;
        feedback.Withdraw(shown.Message);
    }

    float RowSurroundings()
    {
        var view = ui.LivePresentation.OutlinerView;
        if (view == null || view.content == null)
            return NativeRowPadding;
        return NativeRowPadding + ((RectTransform)view.transform).rect.width - view.content.rect.width;
    }

    void Fit(TMP_Text? measure)
    {
        if (measure == null || inventory() == null)
            return;
        feedback.ClearPlace(FitPlace);
        IEnumerable<float> RowWidths(UIOutlineItem row, int depth) =>
            row
                .Children.SelectMany(child => RowWidths(child, depth + 1))
                .Prepend(Mathf.Ceil(measure.GetPreferredValues(row.Text).x) + 1f + depth * NativeRowIndent);
        var widths = drawnRows.SelectMany(row => RowWidths(row, 0)).ToArray();
        float WidthIn(float window) =>
            InventoryPresentationState.FitWidth(
                widths,
                RowSurroundings(),
                window,
                MinimumWidth,
                ScenePatcherUi.InspectorMinimumWidth,
                NativePresentation.DividerWidth + 26
            );
        var needed = WidthIn(100000);
        Width = WidthIn(ui.LivePresentation.ContentWidth);
        if (needed <= width)
            return;
        var message = feedback.Report(
            FitPlace,
            "Most names need "
                + Mathf.RoundToInt(needed)
                + " px. The column is limited to "
                + Mathf.RoundToInt(width)
                + " px. Widen the window to show more.",
            StatusTone.Warning
        );
        fitMessage = (message, CurrentScope());
    }
}
