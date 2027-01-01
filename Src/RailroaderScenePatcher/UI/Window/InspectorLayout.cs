// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Outliner;
using RailroaderScenePatcher.UI.Panels;
using RailroaderScenePatcher.World;
using TMPro;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window;

internal sealed class InspectorLayout(
    ScenePatcherUi ui,
    Func<InspectorSnapshot> snapshots,
    InspectorActions act,
    EditFeedback feedback,
    EnteredEdits entered,
    OutlinerPanel outlinerPanel,
    FilePanel filePanel,
    DuplicatePanel duplicatePanel,
    CrossingConnectionsPanel crossingPanel,
    ReplacementMarkerIdPanel markerIdPanel,
    MilestoneLinkPanel milestoneLinkPanel,
    MilestonesPanel milestonesPanel,
    PadBindingController padBinding,
    EmptyFileCleanupPanel cleanupPanel,
    ScenePatchFileRecoveryPanel recoveryPanel,
    Action<UIPanelBuilder> drawCompact
)
{
    record struct WindowShape(
        object? Selected,
        string? CrossingNode,
        bool Compact,
        bool Locked,
        bool Duplicate,
        bool Milestones,
        bool Managed,
        bool MarkerIdRepair
    );

    const string ChangesStateTip = "Whether this mod added the object or changed an existing object.";
    internal const string RemoveModification = "Remove modification";
    const float RefreshWidth = 75,
        LampSpacing = 4,
        LampGap = 3,
        InventoryWord = 66,
        SaveWord = 72;
    const float LeftBandWidth =
        RefreshWidth + 2 * (ScenePatcherUi.LampDot + LampGap) + InventoryWord + SaveWord + 3 * LampSpacing;

    readonly UIState<string> inspectorTab = new UIState<string>(ScenePatcherUi.TabId(InspectorTab.Object));
    readonly MessageAreaView messageArea = new MessageAreaView(ui, act, feedback, filePanel, padBinding);
    readonly ModFeatureRow modFeatures = new ModFeatureRow(ui);
    readonly ConnectionsTabView connectionsTab = new ConnectionsTabView(
        ui,
        act,
        entered,
        crossingPanel,
        markerIdPanel,
        padBinding
    );
    SelectionView? selectionView;
    SelectionView Several => selectionView ??= new SelectionView(ui, act, outlinerPanel, ActivityFacts);
    ObjectMode objectMode;
    bool dependenciesLong,
        runtimeLong,
        firstOpenDone;
    RectTransform? refreshButton,
        windowHelpButton;
    (Image Background, Sprite Idle)? selectInWorld;
    UIPanel? leftBandSection,
        inspectorSection;
    bool builtCompact,
        builtLocked,
        builtDuplicate,
        builtByPlace,
        builtMilestones,
        builtNoEditableObjects;
    readonly List<UIPanel> liveSections = new();
    WindowShape builtShape;
    (string Stamp, int Modifications) rowsChange;
    string? rowsProblems;
    (InspectorSnapshot View, IReadOnlyList<SupportedEdits.Edit> Edits)? readEdits;
    IReadOnlyList<SceneObservation>? builtEntries;
    int builtCount;
    (string Stamp, int Modifications) builtChange;
    string? builtProblems;
    OutlinerFilter builtFilter;
    ObjectSelection builtOutlinerSelected = ObjectSelection.None;
    string? builtOutlinerCrossingKey;
    int rowsDueFrame = -1,
        viewFrame = -1;
    InspectorSnapshot? view;

    InspectorSnapshot Fresh()
    {
        view = snapshots();
        viewFrame = Time.frameCount;
        return view;
    }

    InspectorSnapshot View => view != null && viewFrame == Time.frameCount ? view : Fresh();
    InspectorSnapshot.SaveState Save => View.Save;
    InspectorSnapshot.InspectedState Inspected => View.Inspected;
    WorldState World => View.World;

    internal bool TryPartialRefresh()
    {
        var compact = ui.LivePresentation.Compact && !filePanel.Locked;
        if (
            compact
            || builtCompact
            || filePanel.Locked
            || builtLocked
            || duplicatePanel.Open
            || builtDuplicate
            || leftBandSection == null
            || inspectorSection == null
        )
            return false;
        Fresh();
        var entries = Inspected.Inventory?.Entries;
        if (!ReferenceEquals(builtEntries, entries) || builtCount != (entries?.Count ?? 0))
            return false;
        if (builtNoEditableObjects != InventoryPresentationState.FoundNoEditableObjects(Inspected.Inventory))
            return false;
        if (
            builtMilestones != milestonesPanel.Open
            || builtFilter != outlinerPanel.Filter
            || builtByPlace != OutlinerGrouping.ByPlace
        )
            return false;
        if (builtChange != Save.Change || builtProblems != Inspected.ProblemStamp())
            return false;
        if ((outlinerPanel.SearchText ?? "") != (outlinerPanel.DrawnSearch ?? ""))
            return false;
        var sameCrossing = builtOutlinerCrossingKey == outlinerPanel.CrossingNodeKey;
        var sameSelection = builtOutlinerSelected.IsSame(Inspected.Selection) && sameCrossing;
        var clicked =
            sameSelection
            || outlinerPanel.SelectionMatchesOutlinerClick(Inspected.Selection, outlinerPanel.CrossingNodeKey);
        if (outlinerPanel.ScrollRequested || !clicked)
        {
            if (!sameCrossing)
                return false;
            rowsDueFrame = Time.frameCount + 1;
        }
        builtOutlinerSelected = Inspected.Selection;
        builtOutlinerCrossingKey = outlinerPanel.CrossingNodeKey;
        ui.LivePresentation.ClearInspectorScroll();
        leftBandSection.SetNeedsRebuild();
        inspectorSection.SetNeedsRebuild();
        return true;
    }

    WindowShape Shape() =>
        new(
            Inspected.Selection.Subject,
            outlinerPanel.CrossingNodeKey,
            ui.LivePresentation.Compact,
            filePanel.Locked,
            duplicatePanel.Open,
            milestonesPanel.Open,
            Managed != null,
            markerIdPanel.RepairOpen
        );

    void LiveSection(UIPanelBuilder builder, float spacing, Action<UIPanelBuilder> draw) =>
        liveSections.Add(
            builder.AddRebuildableSection(section =>
            {
                section.ConfigureLayout(spacing);
                draw(section);
            })
        );

    internal void RefreshAroundField()
    {
        act.RefreshSeveralModifications();
        Fresh();
        if (filePanel.Locked || builtShape != Shape())
            return;
        leftBandSection?.SetNeedsRebuild();
        foreach (var section in liveSections)
            section.SetNeedsRebuild();
        messageArea.Refresh();
        if (rowsChange == Save.Change && rowsProblems == Inspected.ProblemStamp())
            return;
        KeepRowStamps();
        outlinerPanel.RebuildRows();
    }

    void KeepRowStamps()
    {
        rowsChange = Save.Change;
        rowsProblems = Inspected.ProblemStamp();
    }

    internal void BuildDeferredRows()
    {
        if (rowsDueFrame < 0 || Time.frameCount < rowsDueFrame || Input.GetMouseButton(0))
            return;
        rowsDueFrame = -1;
        outlinerPanel.RebuildRows();
    }

    internal void DrawLeftBandSection(UIPanelBuilder builder) =>
        DrawLeftBandSection(builder, () =>
            Mathf.Clamp(outlinerPanel.Width, OutlinerPanel.MinimumWidth, OutlinerMaximum())
        );

    internal void DrawLeftBandSection(UIPanelBuilder builder, Func<float> width)
    {
        leftBandSection = builder.AddRebuildableSection(section =>
        {
            section.ConfigureLayout(0f);
            Fresh();
            DrawLeftBand(section, width());
        });
    }

    internal InspectorTab ActiveTab => ScenePatcherUi.TabOf(inspectorTab.Value);

    internal ConnectionsTabView Connections => connectionsTab;

    internal void ShowTab(InspectorTab tab) => inspectorTab.Value = ScenePatcherUi.TabId(tab);

    internal void EnsureAvailableTab(IReadOnlyList<SupportedEdits.Edit>? edits = null)
    {
        if (edits == null)
            Fresh();
        var resolved = Inspected.Selection.Several
            ? InspectorTab.Object
            : SupportedEdits.AvailableTab(ActiveTab, Inspected.Selected, edits ?? InspectedEdits());
        if (resolved != ActiveTab)
            ShowTab(resolved);
    }

    bool IsStarter => Inspected.Selected?.Identity.Structure == StarterPlacementScene.Structure;
    bool IsPad => Inspected.Selected?.Identity.Structure == CrossingPadScene.Structure;

    internal HelpRegion HelpRegionOf(InspectorTab tab) =>
        tab switch
        {
            InspectorTab.Connections => crossingPanel.EditorOpen ? HelpRegion.CircuitEditor : HelpRegion.Connections,
            InspectorTab.Milestone => HelpRegion.Milestone,
            InspectorTab.Details => HelpRegion.Details,
            _ => HelpRegion.Object,
        };

    internal ObjectMode ObjectMode
    {
        get => objectMode;
        set => objectMode = value;
    }
    internal global::UI.Gizmos.TransformGizmoMode GizmoMode =>
        objectMode == ObjectMode.Rotate
            ? global::UI.Gizmos.TransformGizmoMode.Rotate
            : global::UI.Gizmos.TransformGizmoMode.Move;
    internal string? ChoiceBlock => World.Pending != null ? EditReasons.PickPending : null;

    internal FeedbackView FeedbackView() => Core.Editing.FeedbackView.Inspector(ActiveTab, objectMode);

    internal void ResetLiveDragVisuals()
    {
        messageArea.ResetLiveDragVisuals();
    }

    MilestoneLinkPanel.ShownLink shownLink;

    internal MilestoneLinkPanel.ShownLink ShownLink =>
        builtCompact || builtMilestones == milestonesPanel.Open ? shownLink : default;

    internal void DrawWindow(UIPanelBuilder builder)
    {
        shownLink = default;
        leftBandSection = null;
        inspectorSection = null;
        rowsDueFrame = -1;
        Fresh();
        KeepRowStamps();
        if (ui.LivePresentation.Compact && !filePanel.Locked)
        {
            builtCompact = true;
            drawCompact(builder);
            return;
        }
        builtCompact = false;
        builtLocked = filePanel.Locked;
        builtDuplicate = duplicatePanel.Open;
        builtEntries = Inspected.Inventory?.Entries;
        builtCount = builtEntries?.Count ?? 0;
        builtNoEditableObjects = InventoryPresentationState.FoundNoEditableObjects(Inspected.Inventory);
        builtMilestones = milestonesPanel.Open;
        builtFilter = outlinerPanel.Filter;
        builtByPlace = OutlinerGrouping.ByPlace;
        builtChange = Save.Change;
        builtProblems = Inspected.ProblemStamp();
        builtOutlinerSelected = Inspected.Selection;
        builtOutlinerCrossingKey = outlinerPanel.CrossingNodeKey;
        ui.ClearTyped();
        builder.ConfigureLayout(4f);
        var columns = builder
            .HStack(row =>
            {
                if (ui.LivePresentation.FirstOpen && !firstOpenDone)
                {
                    firstOpenDone = true;
                    outlinerPanel.ResetWidth();
                }
                var width = Mathf.Clamp(outlinerPanel.Width, OutlinerPanel.MinimumWidth, OutlinerMaximum());
                var outlinerRect = row.VStack(col =>
                {
                    outlinerPanel.Draw(col);
                });
                FilePanel.LockControls(Save.WindowLock, outlinerRect, filePanel.Locked ? refreshButton : null);
                var outliner = outlinerRect.gameObject.AddComponent<LayoutElement>();
                outliner.minWidth = width;
                outliner.preferredWidth = width;
                outliner.flexibleWidth = 0;
                outliner.flexibleHeight = 10000;
                ui.LivePresentation.Divider(
                    row,
                    outliner,
                    OutlinerPanel.MinimumWidth,
                    OutlinerMaximum,
                    () => outlinerPanel.Width,
                    w => outlinerPanel.Width = w
                );
                var inspectorRect = row.VStack(col =>
                {
                    col.ConfigureLayout(0f);
                    inspectorSection = col.AddRebuildableSection(section =>
                    {
                        ui.ClearTyped();
                        DrawInspector(section);
                    });
                });
                var inspector = inspectorRect.gameObject.AddComponent<LayoutElement>();
                inspector.minWidth = ScenePatcherUi.InspectorMinimumWidth;
                inspector.preferredWidth = ScenePatcherUi.InspectorMinimumWidth;
                inspector.flexibleWidth = 10000;
                inspector.flexibleHeight = 10000;
            })
            .gameObject.AddComponent<LayoutElement>();
        columns.flexibleWidth = 10000;
        columns.flexibleHeight = 10000;
    }

    float OutlinerMaximum() =>
        Mathf.Max(
            OutlinerPanel.MinimumWidth,
            ui.LivePresentation.ContentWidth
                - NativePresentation.DividerWidth
                - ScenePatcherUi.InspectorMinimumWidth
                - 26
        );

    bool Stale => Inspected.Inventory == null || Inspected.Inventory.IsStale || Inspected.ScenePatchFilesStale;

    void DrawLeftBand(UIPanelBuilder builder, float width)
    {
        var fit = LeftBandWidth <= width + 0.5f;
        var stale = Stale;
        var (unsaved, saveText) = Save.Unsaved;
        var saveAvailable = Save.SaveAvailable;
        var band = builder
            .HStack(row =>
            {
                row.ConfigureLayout(4f);
                var refresh = ui.Button(row, "Refresh", act.Refresh);
                refreshButton = refresh.RectTransform;
                if (filePanel.Locked)
                    ScenePatcherUi.AllowDuringRepair(refresh.RectTransform);
                refresh.Tooltip(
                    "Refresh",
                    "Reread the scene and the enabled mods' scene patch files without applying changes."
                );
                DrawLamp(
                    row,
                    fit,
                    filePanel.Locked ? "Paused"
                        : stale ? InventoryPresentationState.StaleWord
                        : "Current",
                    !filePanel.Locked && !stale,
                    InventoryWord,
                    filePanel.Locked
                        ? FilePanelState.Reason(filePanel.Kind)
                        : InventoryPresentationState.Notice(
                            Inspected.Inventory,
                            Inspected.ScenePatchFilesStale,
                            Save.FileBlock
                        )
                );
                DrawLamp(
                    row,
                    fit,
                    unsaved ? "Unsaved"
                        : saveAvailable ? "Saved"
                        : "Blocked",
                    saveAvailable && !unsaved,
                    SaveWord,
                    saveText
                );
                row.Spacer();
            })
            .Height(ScenePatcherUi.RowHeight);
        if (builtCompact)
            FilePanel.LockControls(Save.WindowLock, band);
    }

    static void DrawLamp(UIPanelBuilder row, bool fit, string word, bool good, float wordWidth, string? reason)
    {
        var color = good ? ScenePatcherUi.Green : ScenePatcherUi.Amber;
        var tip = EditReasons.Sentence(reason);
        var lamp = row.HStack(parts =>
        {
            parts.ConfigureLayout(LampGap);
            if (!fit)
                return;
            parts
                .AddLabel(ScenePatcherUi.Tint(color, word))
                .TextWrap(TextOverflowModes.Overflow, TextWrappingModes.NoWrap)
                .Width(wordWidth)
                .Height(ScenePatcherUi.RowHeight)
                .Tooltip(word, tip);
        });
        ScenePatcherUi.AddLampDot(lamp, color).Tooltip(word, tip);
        lamp.ChildrenKeepHeight().Height(ScenePatcherUi.RowHeight);
        if (!fit)
            return;
        var own = lamp.Ensure<LayoutElement>();
        own.minWidth = own.preferredWidth = ScenePatcherUi.LampDot + LampGap + wordWidth;
        own.flexibleWidth = 0;
    }

    RectTransform DrawRightBand(UIPanelBuilder builder) =>
        builder
            .HStack(row =>
            {
                row.ConfigureLayout(4f);
                var selected = Inspected.Selected;
                var pending = World.Pending != null;
                var select = EditReasons.SelectInWorld(World.SelectionAvailable, pending, duplicatePanel.Placing);
                var selectButton = ui.Button(row, "Select in world", act.ToggleSelecting);
                selectButton
                    .Inactive(select != null)
                    .Tooltip(
                        "Select in world",
                        EditReasons.Tooltip(
                            "Click a marker, frame, or label in the world to select an object or group. Shift+click adds an object to the selection, and Alt+click removes a selected one. Double-click a group marker to show its parts. Select in world stays on; click again to turn it off. Hold the Select in world key, left Alt by default, to turn it on until you release the key.",
                            select
                        )
                    );
                selectInWorld = selectButton.RectTransform.GetComponent<Button>().targetGraphic is Image background
                    ? (background, background.sprite)
                    : null;
                ShowSelecting(World.Selecting);
                var groupNode = selected == null ? outlinerPanel.CrossingNode : null;
                var (entry, point, focus) =
                    outlinerPanel.ShowsMilestones ? milestonesPanel.FocusTarget()
                    : groupNode != null
                        ? (null, groupNode.Point, groupNode.Point == null ? "This crossing has no position." : null)
                    : (selected, null, EditReasons.Focus(Inspected.Selection, Inspected.FocusUnavailable));
                var starter = selected != null && selected.FamilyId == FamilyId.StarterPlacement;
                ui.Button(row, "Focus", () =>
                    {
                        if (entry != null)
                            act.Focus(entry);
                        else if (point != null)
                            act.FocusPoint(point);
                    })
                    .Inactive(focus != null)
                    .Tooltip(
                        "Focus",
                        EditReasons.Tooltip(
                            outlinerPanel.ShowsMilestones ? "Move the camera to the selected milestone or object."
                                : groupNode != null ? "Move the camera to the selected crossing."
                                : starter
                                    ? "Move the camera to the marker's track point, where the start setup places its cars."
                                : "Move the camera to the inspected object.",
                            focus
                        )
                    );
                var (clear, clearSelection) = ClearCommand();
                ui.Button(row, "Clear", clearSelection)
                    .Inactive(clear != null)
                    .Tooltip(
                        "Clear",
                        EditReasons.Tooltip(
                            outlinerPanel.ShowsMilestones
                                ? "End the selection here and in the Map Editor, and cancel a pending world choice. Applied changes stay. The Map Editor's deselect key, O by default, also clears and turns Select in world off."
                                : "End the inspection, close any choice list, and cancel a gizmo or pick. Applied changes stay; Select in world stays on. The Map Editor's deselect key, O by default, also clears and turns it off.",
                            clear
                        )
                    );
                row.Spacer();
                windowHelpButton = ui.LivePresentation.TitleHelp
                    ? null
                    : ui.HelpButton(row, HelpRegion.Window, "Window");
            })
            .Height(ScenePatcherUi.RowHeight);

    UiAct CopyIdAct()
    {
        var copy = EditReasons.NeedsOneObject(Inspected.Selection) ?? Save.CopyIdRefusal;
        return ScenePatcherUi.Slot(
            "Copy ID",
            "Copy the object's ID, placement, and the map ID needed by the scene patch file.",
            copy,
            CopyIdentity
        );
    }

    internal void ShowSelecting(bool selecting)
    {
        if (selectInWorld is not { } button || button.Background == null)
            return;
        var sprite = selecting ? UIBuilderAssets.Shared.segmentSelected.single : button.Idle;
        if (button.Background.sprite != sprite)
            button.Background.sprite = sprite;
    }

    (string? Refusal, Action Run) ClearCommand()
    {
        var pending = World.Pending != null;
        return outlinerPanel.ShowsMilestones
            ? (EditReasons.Clear(milestonesPanel.HasSelection, pending), ClearMilestoneSelection)
            : (EditReasons.Clear(Inspected.Selection.Any, pending), () =>
                crossingPanel.LeaveCircuitEditor(act.ClearInspection)
            );
    }

    internal void Deselect(Action endWorldChoice)
    {
        var window = ui.LivePresentation;
        if (window.IsOpen)
            window.Action(EndSelection)();
        else
            EndSelection();

        void EndSelection()
        {
            endWorldChoice();
            if (filePanel.Locked || !window.IsOpen && crossingPanel.DraftDirty)
                return;
            outlinerPanel.ClearCrossingNode();
            var (refusal, clearSelection) = ClearCommand();
            if (refusal == null)
                clearSelection();
        }
    }

    void ClearMilestoneSelection()
    {
        act.CancelSelection();
        milestonesPanel.ClearSelection();
    }

    void CopyIdentity()
    {
        if (act.Selected() is not { } selected)
            return;
        try
        {
            GUIUtility.systemCopyBuffer = act.CopyIdText(selected);
            feedback.Report(
                EditFeedback.CopyIdPlace,
                "Copied the ID for " + ReferenceReadout.SceneObject(selected.Identity, ReferenceStatus.Observed) + ".",
                StatusTone.Plain,
                FeedbackKind.CopyId
            );
        }
        catch (Exception e)
        {
            feedback.Report(
                EditFeedback.CopyIdPlace,
                "Couldn't copy the ID: " + PatcherLog.Reason(e, useBaseException: true),
                StatusTone.Bad,
                FeedbackKind.CopyId
            );
        }
    }

    internal string? EditedModId => Save.ModId;

    internal bool IsAdded(SceneObservation? entry) => InventoryPresentationState.IsAdded(entry, EditedModId);

    string ChangesBadge(bool changed, FailureKind? failure) =>
        String.Join(
            " ",
            InventoryPresentationState
                .Badges(changed, IsAdded(Inspected.Selected), failure)
                .Select(ScenePatcherUi.BadgeMarkup)
                .DefaultIfEmpty("Unchanged")
        );

    internal bool IsChanged(SceneObservation? entry) => Inspected.Changed(entry);

    internal FailureKind? FailureOf(SceneObservation? entry) => Inspected.Failure(entry);

    internal IReadOnlyList<InspectionProblem> ProblemsOf(SceneObservation entry) => Inspected.Problems(entry);

    internal void DrawInspector(UIPanelBuilder builder)
    {
        shownLink = default;
        builder.ConfigureLayout(4f);
        act.RefreshSeveralModifications();
        Fresh();
        builtShape = Shape();
        liveSections.Clear();
        LiveSection(builder, 0f, section =>
            FilePanel.LockControls(Save.WindowLock, DrawRightBand(section), windowHelpButton)
        );
        if (duplicatePanel.Open && !filePanel.Locked)
        {
            duplicatePanel.Draw(builder);
            DrawFooter(builder);
            return;
        }
        if (!builtCompact && milestonesPanel.Open && !filePanel.Locked)
        {
            shownLink = milestonesPanel.Draw(builder);
            DrawFooter(builder);
            return;
        }
        if (filePanel.Locked && !Inspected.Selection.Any)
        {
            filePanel.Draw(builder);
            DrawFooter(builder);
            return;
        }
        LiveSection(builder, 4f, DrawHeading);
        if (Managed is { } managed && !filePanel.Locked)
        {
            DrawManaged(builder, managed);
            return;
        }
        if (markerIdPanel.RepairOpen && Inspected.Selected is { } repairing && !filePanel.Locked)
        {
            DrawDuplicateIdRepairView(builder, repairing);
            return;
        }
        if (filePanel.Locked)
        {
            filePanel.Draw(builder);
            DrawFooter(builder);
            return;
        }
        var goesWithModFeatures = ModFeatureRow.Shown(View);
        if (goesWithModFeatures)
            LiveSection(builder, 0f, section =>
                modFeatures.Draw(
                    section,
                    View,
                    act,
                    ChoiceBlock ?? ModificationBlock() ?? Inspected.SeveralModificationsText
                )
            );
        DrawTabs(builder);
        DrawFooter(builder, goesWithModFeatures ? ModFeatureRow.Height + CompactWindowLayout.Spacing : 0);
    }

    void DrawHeading(UIPanelBuilder builder)
    {
        if (Inspected.Selection is { Several: true } several)
        {
            Several.DrawHeading(builder, several);
            return;
        }
        var headingRow = ScenePatcherUi.HRow(
            builder,
            row =>
            {
                ObjectHeading(row).EqualFlexibleWidth(0);
                if (SelectedHasGroup)
                    ui.ActButton(row, SelectGroupAct());
            },
            ScenePatcherUi.RowHeight
        );
        FilePanel.LockControls(Save.WindowLock, headingRow);
        if (StateOf() is { } state)
        {
            StateRow(builder, state, ScenePatcherUi.RowHeight);
            return;
        }
        var crossingLabel = duplicatePanel.CrossingNodeLabel();
        var subtitle = DuplicateState.EmptyInstruction(crossingLabel) ?? DuplicateState.CrossingField;
        ScenePatcherUi.Line(
            builder,
            $"<style=Footnote>{ScenePatcherUi.Literal(subtitle)}</style>",
            DuplicateState.EmptyHeading(crossingLabel),
            subtitle
        );
        if (outlinerPanel.CrossingNode?.Identity != null && !filePanel.Locked)
            duplicatePanel.DrawCrossingNode(builder);
    }

    void DrawTabs(UIPanelBuilder builder)
    {
        var edits = InspectedEdits();
        EnsureAvailableTab(edits);
        var specs = BuildTabs(edits);
        builder.AddTabbedPanels(inspectorTab, tabs =>
        {
            foreach (var spec in specs)
                tabs.AddTab(spec.Title, ScenePatcherUi.TabId(spec.Tab), body =>
                {
                    InspectorTabs.DrawTab(ui, body, spec);
                    LiveSection(body, 0f, section => InspectorTabs.DrawActions(ui, section, spec, ChoiceBlock));
                });
        });
        var tabHelp = ui.TabHelpButton(builder, () =>
        {
            var region = HelpRegionOf(ActiveTab);
            return (region, HelpCatalog.Regions[region].Title);
        });
        var tabView = tabHelp.parent.GetChild(tabHelp.GetSiblingIndex() - 1).GetComponent<global::UI.TabView.TabView>();
        InspectorTabs.ConfigureTabStrip(ui, tabView, specs, tabHelp);
    }

    ManagedObject? Managed => Inspected.Managed;

    void DrawDuplicateIdRepairView(UIPanelBuilder builder, SceneObservation inspected) =>
        ObjectProblemsView.DrawDuplicateIdRepairView(
            ui,
            builder,
            markerIdPanel,
            inspected,
            () => DrawMessages(builder),
            World.Pending != null ? FooterActs() : null,
            Save.WindowLock.Reason
        );

    void DrawManaged(UIPanelBuilder builder, ManagedObject managed)
    {
        ui.ScrollBody(builder, ScenePatcherUi.TabBodyMinimumHeight, content =>
        {
            ScenePatcherUi.Section(content, ManagedObject.Title);
            ScenePatcherUi.PlainLabel(content, managed.Explanation);
            ScenePatcherUi.PlainLabel(content, managed.Instruction);
            var number = 0;
            foreach (var step in managed.RestoreSteps)
                content.AddLabel(
                    ++number
                        + ". "
                        + String.Concat(
                            step.Select(part =>
                                part.Bold
                                    ? "<b>" + ScenePatcherUi.Literal(part.Text) + "</b>"
                                    : ScenePatcherUi.Literal(part.Text)
                            )
                        )
                );
        });
        if (World.ReportedChoice != null || World.SelectionProblem != null || feedback.Messages.Count != 0)
            DrawMessages(builder);
        ui.ActionRow(
            builder,
            World.Pending != null ? FooterActs() : new[] { TakeOverAct(managed), CopyIdAct() },
            Save.WindowLock.Reason
        );
    }

    UiAct TakeOverAct(ManagedObject managed) =>
        ScenePatcherUi.Slot(
            ManagedObject.TakeOverButton,
            ManagedObject.TakeOverTip,
            Save.FooterEditBlock ?? managed.TakeOverBlock,
            () =>
            {
                if (Inspected.Selected is { } inspected)
                    ConfirmTakeOver(inspected, managed);
            }
        );

    void ConfirmTakeOver(SceneObservation inspected, ManagedObject managed) =>
        ConfirmDialog.Show(ManagedObject.TakeOverQuestion, managed.TakeOverExplanation, 600, (buttons, dismiss) =>
        {
            buttons.AddButtonMedium("Cancel", dismiss);
            buttons.AddButtonMedium("Take over", () =>
            {
                dismiss();
                if (ReferenceEquals(inspected, act.Selected()))
                    act.Edit(
                        PatcherBehaviour.ModificationPlace,
                        "Taking over",
                        SessionEdits.TakeOver(inspected.Identity),
                        result: managed.TakeOverResult
                    );
            });
        });

    RectTransform ObjectHeading(UIPanelBuilder builder) =>
        Inspected.Selected is not { } selected
            ? duplicatePanel.EmptyHeading(builder)
            : ScenePatcherUi.Heading(
                builder,
                ScenePatcherUi.Literal(
                    OutlinerGrouping.InspectorName(selected, Inspected.Inventory, outlinerPanel.TrackPoint)
                ),
                "Object",
                OutlinerGrouping.InspectorPath(selected, Inspected.Inventory, outlinerPanel.TrackPoint)
            );

    internal sealed class HeadingState(string fixedParts, string rest, string plain)
    {
        internal const string Gap = "  ";

        internal readonly string Fixed = fixedParts,
            Rest = rest,
            Plain = plain;
    }

    internal HeadingState? StateOf()
    {
        var selected = Inspected.Selected;
        if (selected == null)
            return null;
        var standsAlone = OutlinerGrouping.StandsAlone(Inspected.Inventory?.Entries, selected);
        var family = InventoryPresentationState.ShownFamily(selected, standsAlone);
        var badges = InventoryPresentationState.Badges(IsChanged(selected), IsAdded(selected), FailureOf(selected));
        var count = ProblemCount(ProblemsOf(selected).Count);
        var problems = count == null ? null : $"<color={ScenePatcherUi.Red}>{count}</color>";
        var inactive = selected.Active ? null : "Inactive";
        var inspectionOnly = selected.InspectionOnly == null ? null : "Inspection only";
        var restParts = InventoryPresentationState.StateParts(
            $"<style=Footnote>{ScenePatcherUi.Literal(family)}</style>",
            inactive,
            null,
            inspectionOnly,
            null
        );
        var fixedParts = InventoryPresentationState.StateParts(
            null,
            null,
            badges.Select(ScenePatcherUi.BadgeMarkup),
            null,
            problems
        );
        return new HeadingState(
            String.Join(HeadingState.Gap, fixedParts),
            String.Join(HeadingState.Gap, restParts),
            PlainState(selected, family, badges, count)
        );
    }

    string PlainState(
        SceneObservation selected,
        string? family,
        IEnumerable<InventoryPresentationState.Badge> badges,
        string? count
    )
    {
        var text = new List<string?> { family };
        if (!selected.Active)
            text.Add("Inactive");
        text.AddRange(badges.Select(BadgeWords));
        if (selected.InspectionOnly != null)
            text.Add(InventoryPresentationState.InspectionOnlyLine(selected.InspectionOnly));
        if (count != null)
            text.Add(count);
        var current = ReferenceReadout.Current(ReferenceStatus.Observed, Inspected.Inventory?.IsStale == true);
        return $"{String.Join("; ", text)}\n{ReferenceReadout.SceneObject(selected.Identity, current)}";
    }

    static string BadgeWords(InventoryPresentationState.Badge badge) =>
        ReferenceEquals(badge, InventoryPresentationState.Badge.Changed) ? "Changed by this mod"
        : ReferenceEquals(badge, InventoryPresentationState.Badge.Refused) ? "Modification refused"
        : ReferenceEquals(badge, InventoryPresentationState.Badge.NotApplied) ? "Modification not applied"
        : "Added by this mod";

    static string? ProblemCount(int problems) =>
        problems == 0 ? null
        : problems == 1 ? "1 problem"
        : $"{problems} problems";

    static RectTransform StateRow(UIPanelBuilder builder, HeadingState state, float height)
    {
        return ScenePatcherUi.HRow(
            builder,
            row =>
            {
                if (state.Fixed.Length != 0)
                    ScenePatcherUi.FittedLine(row, state.Fixed, "State", state.Plain, height);
                ScenePatcherUi.Line(row, state.Rest, "State", state.Plain, height).EqualFlexibleWidth(0);
            },
            height,
            spacing: 12f
        );
    }

    TabSpec[] BuildTabs(IReadOnlyList<SupportedEdits.Edit> edits) =>
        Inspected.Selection.Several
            ? SeveralTabs()
            : new[] { ObjectTab(), ConnectionsTab(edits), MilestoneTab(edits), DetailsTab() };

    TabSpec[] SeveralTabs()
    {
        static TabSpec NeedsOne(InspectorTab tab, string title) =>
            new(tab, title, null, Array.Empty<UiAct>, unavailable: EditReasons.SeveralSelected);
        return new[]
        {
            new TabSpec(
                InspectorTab.Object,
                "Object",
                builder =>
                    Several.DrawObject(
                        builder,
                        Inspected.Selection,
                        View,
                        GizmoMode == global::UI.Gizmos.TransformGizmoMode.Rotate ? ObjectMode.Rotate : ObjectMode.Move,
                        entered.Placement
                    ),
                () => Several.ObjectActs(Inspected.Selection, View)
            ),
            NeedsOne(InspectorTab.Connections, "Connections"),
            NeedsOne(InspectorTab.Milestone, "Milestone"),
            NeedsOne(InspectorTab.Details, "Details"),
        };
    }

    TabSpec ObjectTab() =>
        new(InspectorTab.Object, "Object", Inspected.Selected == null ? null : DrawObject, () =>
            ObjectActs(InspectedEdits())
        );

    TabSpec ConnectionsTab(IReadOnlyList<SupportedEdits.Edit> edits)
    {
        var unavailable = SupportedEdits.TabUnavailable(InspectorTab.Connections, Inspected.Selected, edits);
        var crossing = unavailable == null && ObjectOperations.EditsCoverage(Inspected.Selected?.Identity);
        return new TabSpec(
            InspectorTab.Connections,
            "Connections",
            Inspected.Selected == null || unavailable != null
                ? null
                : builder => connectionsTab.Draw(builder, View, edits, ChoiceBlock),
            () =>
                unavailable != null
                    ? Array.Empty<UiAct>()
                    : connectionsTab.Actions(View, InspectedEdits(), ChoiceBlock),
            unavailable: unavailable,
            fitFullLabels: crossing && crossingPanel.EditorOpen,
            blockBackground: crossing
        );
    }

    TabSpec MilestoneTab(IReadOnlyList<SupportedEdits.Edit> edits)
    {
        var unavailable = SupportedEdits.TabUnavailable(InspectorTab.Milestone, Inspected.Selected, edits);
        return new TabSpec(
            InspectorTab.Milestone,
            "Milestone",
            Inspected.Selected == null || unavailable != null ? null : builder => DrawMilestone(builder, edits),
            () => unavailable != null ? Array.Empty<UiAct>() : MilestoneActs(InspectedEdits()),
            unavailable: unavailable
        );
    }

    TabSpec DetailsTab() =>
        new(InspectorTab.Details, "Details", Inspected.Selected == null ? null : DrawDetails, Array.Empty<UiAct>);

    string? HoldWarning => LiveSceneReads.HoldWarning(Inspected.Selected);

    string? ListedCategory() => OutlinerGrouping.ListedLine(Inspected.Inventory?.Entries, Inspected.Selected);

    const string CategoryTip = "The category and kind of this object's outliner row.";

    void DrawTeleportName(UIPanelBuilder builder, SceneObservation selected)
    {
        var block = Inspected.ModObject == false ? TeleportNameField.OtherMod : Save.EditBlock;
        ScenePatcherUi.FieldLabel(builder, TeleportNameField.Label);
        builder.HStack(row =>
        {
            if (block != null)
                ScenePatcherUi
                    .Line(
                        row,
                        ScenePatcherUi.Literal(TeleportNameField.Value(selected)),
                        TeleportNameField.Label,
                        block,
                        30
                    )
                    .FlexibleWidth();
            else
            {
                var input = row.AddInputField(entered.TeleportName[0], _ => { });
                var field = input.GetComponent<TMP_InputField>();
                ScenePatcherUi.FreeText(field);
                ui.BindEntered(entered.TeleportName, 0, field);
                input.Tooltip(TeleportNameField.Label, TeleportNameField.Tip);
                input.FlexibleWidth();
            }
        });
        if (TeleportNameField.Note(selected) is string note)
            ScenePatcherUi.PlainLabel(builder, note);
    }

    (string? PartOf, string? GroupPath) PartLine()
    {
        if (Inspected.Selected is not { } selected)
            return (null, null);
        var groupPath = OutlinerGrouping.GroupPathOf(Inspected.Inventory?.Entries, selected);
        var partOf =
            groupPath != null
            || selected.SeparatePart && OutlinerGrouping.ShowsSeparateGroup(Inspected.Inventory?.Entries, selected)
                ? InventoryPresentationState.PartOf(selected, groupPath)
                : null;
        var crossing = partOf == null ? CrossingOfSelected() : null;
        if (crossing != null)
        {
            partOf = InventoryPresentationState.PartOf(selected, crossing.Label);
            groupPath = crossing.Path;
        }
        return (partOf, groupPath);
    }

    internal static string ObjectModeLabel(ObjectMode mode) =>
        mode switch
        {
            ObjectMode.Move => "Move",
            ObjectMode.Rotate => "Rotate",
            ObjectMode.Snap => "Snap",
            ObjectMode.Follow => "Follow",
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };

    internal static string ObjectModeDescription(ObjectMode mode) =>
        mode switch
        {
            ObjectMode.Move =>
                "Activate the Map Editor's Move gizmo in the world. This mode also shows the editable position and rotation fields.",
            ObjectMode.Rotate =>
                "Activate the Map Editor's Rotate gizmo in the world. This mode also shows the editable position and rotation fields.",
            ObjectMode.Snap =>
                "Move the object once onto a chosen track or endpoint. This mode also shows what the object follows.",
            ObjectMode.Follow =>
                "Keep the object's placement relative to a chosen track or endpoint. This mode also shows what the object follows.",
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };

    void DrawObject(UIPanelBuilder builder)
    {
        if (Inspected.Selected is not { } selected)
            return;
        var placement = SupportedEdits.Placement(selected, Inspected.EditFacts(selected));
        var block = placement.Reason ?? Save.EditBlock;
        if (IsPad)
            ScenePatcherUi.PlainLabel(
                builder,
                "The track binding places this pad. Use the Connections tab to move it along the track."
            );
        else if (placement.Never)
            ScenePatcherUi.PlainLabel(
                builder,
                selected.LabeledInspectionOnly ?? placement.Reason ?? EditReasons.Structure
            );
        else
        {
            var shownMode = SupportedEdits.ShownObjectMode(placement, objectMode);
            builder.AddSegmentedControlCompact(
                segments =>
                {
                    foreach (var mode in SupportedEdits.AllObjectModes)
                    {
                        var chosen = mode;
                        segments
                            .AddSegment(
                                ObjectModeLabel(chosen),
                                shownMode == chosen,
                                ui.LivePresentation.Action(() =>
                                {
                                    if (placement.Reason == null)
                                        act.ChangeObjectMode(chosen);
                                })
                            )
                            .Inactive(placement.Reason != null)
                            .Tooltip(
                                ObjectModeLabel(chosen),
                                SupportedEdits.ObjectModeTip(
                                    chosen,
                                    ObjectModeDescription(chosen),
                                    placement.Reason,
                                    block
                                ) ?? ""
                            );
                    }
                },
                true
            );
            if (SupportedEdits.UsesGizmo(shownMode))
                DrawGizmoAndFields(builder, selected, block);
            else if (shownMode == ObjectMode.Snap)
                DrawSnapSection(builder, selected, block);
            else
                DrawFollowSection(builder, selected, block);
        }
        DrawEquipmentGuide(builder, selected);
        if (TeleportNameField.Shows(selected))
            DrawTeleportName(builder, selected);
        if (HoldWarning is string warning)
            builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, warning));
        if (KeptOffByGame(selected))
            ScenePatcherUi.Line(
                builder,
                "<style=FieldLabel>Enabled</style> " + ScenePatcherUi.Literal(GameSwitchActivity.SwitchedOffByGame),
                "Enabled",
                EnabledTip,
                ScenePatcherUi.RowHeight
            );
        DrawTrackGroup(builder, selected);
        var problems = ProblemsOf(selected);
        ObjectProblemsView.Draw(
            ui,
            builder,
            ObjectProblems.List(
                selected,
                problems,
                problems.Count != 0 ? markerIdPanel.RepairedMarkerId() : null,
                Inspected.HoldsConstructionSegments
            ),
            Stale,
            ProblemRepairBlock,
            RunProblemRepair
        );
    }

    void DrawEquipmentGuide(UIPanelBuilder builder, SceneObservation selected)
    {
        if (!ObjectOperations.RefusedEquipment(selected.FamilyId, selected.Refusal))
            return;
        ui.ActionRow(
            builder,
            new[]
            {
                ScenePatcherUi.Slot(
                    "Why this equipment cannot be edited",
                    "Open the guide's refusal reasons in your browser.",
                    null,
                    () => GuideLinks.Open(GuideLinks.EquipmentRefusal)
                ),
            },
            null
        );
    }

    void DrawTrackGroup(UIPanelBuilder builder, SceneObservation selected)
    {
        if (!SupportedEdits.FollowsGroup(selected))
            return;
        var enabled = LiveSceneReads.OwnActivity(selected);
        ScenePatcherUi.Field(
            builder,
            "Track group",
            ObjectOperations.TrackGroup(
                Inspected.HoldsInactive && !enabled,
                (Unavailable(EditKind.Activity) ?? Save.EditBlock) == null,
                enabled ? null : Inspected.KeptInactiveBy?.DisplayName
            )
        );
    }

    void DrawGizmoAndFields(UIPanelBuilder builder, SceneObservation selected, string? block)
    {
        if (selected.FamilyId == FamilyId.StarterPlacement)
        {
            var point = Inspected.TrackPoint;
            ScenePatcherUi
                .Field(
                    builder,
                    "Track point",
                    point == null
                        ? "None: " + (Inspected.FocusUnavailable ?? StarterPlacements.NoTrackPoint)
                        : EnteredEditValues.PositionLine(point)
                )
                .Tooltip(
                    "Track point",
                    "Where the start setup places the front of this marker's car cut, in map coordinates. Focus goes here."
                );
            if (point != null)
                ScenePatcherUi.WrappedLine(
                    builder,
                    "<style=Footnote>The start setup places the front of the car cut here. To move this point, set the track location on the Connections tab.</style>"
                );
        }
        var groupCenter = Inspected.GroupPiece != null;
        ui.ValueRow(
            builder,
            EnteredEditValues.PositionCaption(groupCenter),
            EnteredEditValues.PlacementUnits[0],
            EnteredEditValues.AxisColumns,
            entered.Placement,
            0,
            block,
            groupCenter ? EnteredEditValues.GroupCenterTip : "Map coordinates",
            _ => true
        );
        ScenePatcherUi.StarterPositionNote(builder, IsStarter);
        builder.Spacer(6f);
        ui.ValueRow(
            builder,
            EnteredEditValues.PlacementGroups[1],
            EnteredEditValues.PlacementUnits[1],
            EnteredEditValues.AxisColumns,
            entered.Placement,
            3,
            block,
            "Rotation in degrees",
            _ => true
        );
    }

    void DrawSnapSection(UIPanelBuilder builder, SceneObservation selected, string? block)
    {
        var unavailable = block ?? (World.SnapAvailable ? null : "Snapping is unavailable.");
        ui.ActionRow(
            builder,
            new[]
            {
                ScenePatcherUi.Slot(
                    "Track",
                    "Move the object once to the nearest point on a track you select in the world. Rotation and binding stay the same.",
                    unavailable,
                    () => Snap(SelectionKind.TrackSegment)
                ),
                ScenePatcherUi.Slot(
                    "Node",
                    "Move the object once to an endpoint you select in the world. Rotation and binding stay the same.",
                    unavailable,
                    () => Snap(SelectionKind.TrackNode)
                ),
            },
            ChoiceBlock
        );
        ScenePatcherUi.StarterPositionNote(builder, IsStarter);
        DrawFollowingSummary(builder, selected, block);
        ScenePatcherUi.WrappedLine(
            builder,
            "<style=Footnote>"
                + (
                    World.Pending != null
                        ? "Select a track or endpoint in the world to move the object there. Rotation and binding stay the same."
                        : "Click Track or Node, then select a track or endpoint in the world to move the object there. Rotation and binding stay the same."
                )
                + "</style>"
        );
    }

    void Snap(SelectionKind kind)
    {
        if (act.Selected()?.Identity is { } identity)
            act.BeginPick(kind, TrackPickPurpose.Snap, picked => act.Snap(identity, picked));
    }

    void Follow(SelectionKind kind)
    {
        if (act.Selected() is not { } selected)
            return;
        act.BeginPick(kind, TrackPickPurpose.Follow, picked =>
            act.Edit(
                PatcherBehaviour.FollowPlace,
                FeedbackText.PlaceName,
                SessionEdits.Follow(selected.Identity, () => act.AnchorFor(picked, selected)),
                effect: PlacementEffect.Follows
            )
        );
    }

    string? FollowBlock(string? block) =>
        block ?? (World.FollowsTracks ? null : "Follow is unavailable in this game build.");

    void DrawFollowSection(UIPanelBuilder builder, SceneObservation selected, string? block)
    {
        var unavailable = Unavailable(EditKind.Follow) ?? FollowBlock(block);
        ui.ActionRow(
            builder,
            new[]
            {
                ScenePatcherUi.Slot(
                    "Track",
                    "Follow a track you select in the world. The object stays where it is and keeps its placement relative to the track.",
                    unavailable,
                    () => Follow(SelectionKind.TrackSegment)
                ),
                ScenePatcherUi.Slot(
                    "Node",
                    "Follow an endpoint you select in the world. The object stays where it is and keeps its placement relative to the endpoint.",
                    unavailable,
                    () => Follow(SelectionKind.TrackNode)
                ),
            },
            ChoiceBlock
        );
        var following = DrawFollowingSummary(builder, selected, block);
        ScenePatcherUi.WrappedLine(
            builder,
            "<style=Footnote>"
                + (
                    World.Pending != null
                        ? "Select a track or endpoint in the world to start following it. The object stays where it is and keeps its relative placement."
                    : following != null
                        ? "Click Stop to end following, or click Track or Node to follow a different track or endpoint."
                    : "Click Track or Node, then select a track or endpoint in the world to start following it. The object stays where it is and keeps its relative placement."
                )
                + "</style>"
        );
    }

    FollowingPlacement? DrawFollowingSummary(UIPanelBuilder builder, SceneObservation selected, string? block)
    {
        var following = World.FollowsTracks ? Inspected.Following : null;
        var identity = selected.Identity;
        var stopAct = ScenePatcherUi.Slot(
            "Stop",
            "Stop following and keep the current placement.",
            ChoiceBlock ?? block,
            () =>
                act.Edit(
                    PatcherBehaviour.FollowPlace,
                    "Stop following",
                    SessionEdits.StopFollowing(identity),
                    effect: PlacementEffect.Fixes
                ),
            "Stop following"
        );
        var value =
            following != null
                ? ReferenceReadout.FollowAnchor(following.Anchor, InspectorActions.FollowStatus(following.Anchor))
                : "Nothing";
        ScenePatcherUi.HRow(
            builder,
            row =>
            {
                ScenePatcherUi
                    .Line(
                        row,
                        "<style=FieldLabel>Following</style> "
                            + ScenePatcherUi.Literal(following != null ? ScenePatcherUi.Breakable(value) : value),
                        "Following",
                        value,
                        ScenePatcherUi.RowHeight
                    )
                    .EqualFlexibleWidth(0);
                if (following != null)
                    ui.ActButton(row, stopAct);
            },
            ScenePatcherUi.RowHeight
        );
        if (following != null)
            ScenePatcherUi
                .Field(builder, "Offset", EnteredEditValues.PositionLine(following.Offset))
                .Tooltip(
                    "Offset",
                    "The distance from the track or endpoint that the object follows. The axes turn with the track: X is sideways, Y is up, and Z is along the track."
                );
        return following;
    }

    string? ProblemRepairBlock(ProblemRepair repair) =>
        ChoiceBlock
        ?? (
            repair == ProblemRepair.DuplicateMarkerId ? markerIdPanel.DuplicateRepairBlock
            : repair == ProblemRepair.FollowAnchor ? Unavailable(EditKind.Follow) ?? Save.EditBlock
            : Save.EditBlock
        );

    void RunProblemRepair(ProblemRepair repair)
    {
        switch (repair)
        {
            case ProblemRepair.DuplicateMarkerId:
                markerIdPanel.OpenRepair();
                break;
            case ProblemRepair.TrackBinding:
            case ProblemRepair.StarterLocation:
            case ProblemRepair.ConstructionSegments:
            case ProblemRepair.CrossingCoverage:
                ui.Presentation?.ResetTabScroll();
                ShowTab(InspectorTab.Connections);
                break;
            case ProblemRepair.FollowAnchor:
                ui.Presentation?.ResetTabScroll();
                ShowTab(InspectorTab.Object);
                act.ChangeObjectMode(ObjectMode.Follow);
                break;
        }
    }

    void DrawDetails(UIPanelBuilder builder)
    {
        if (Inspected.Selected is not { } selected)
            return;
        ScenePatcherUi.Section(builder, "This mod", divider: false);
        var changed = IsChanged(selected);
        var shownFailure = FailureOf(selected);
        ScenePatcherUi
            .FieldMarkup(builder, "Object", ChangesBadge(changed, shownFailure))
            .Tooltip("Object state", ChangesStateTip);
        foreach (var line in ChangeLines(selected))
            ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
        if (Inspected.UnderlyingMods.Count != 0)
            ScenePatcherUi.Section(builder, "Underlying mods");
        foreach (var line in Inspected.UnderlyingMods)
            ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
        if (HasTerrain)
        {
            ScenePatcherUi.Section(builder, "Terrain");
            var text = TerrainLine(selected, out var failed);
            if (failed)
                builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, text));
            else
                ScenePatcherUi.PlainLabel(builder, text);
        }
        ScenePatcherUi.Section(builder, "Origin");
        var origin = InventoryPresentationState.ObjectOrigin(selected);
        ScenePatcherUi.Field(builder, origin.Label, origin.Value);
        if (ListedCategory() is { } listed)
            ScenePatcherUi.Field(builder, "Category", listed).Tooltip("Category", listed + "\n" + CategoryTip);
        var (partOf, groupPath) = PartLine();
        if (partOf != null)
        {
            var partLine = ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(partOf));
            if (!String.IsNullOrEmpty(groupPath))
                partLine.Tooltip("Group", groupPath);
        }
        if (selected.Information.Count != 0)
        {
            ScenePatcherUi.Section(builder, "Information");
            foreach (var line in selected.Information)
                ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
        }
        if (selected.Notes.Count != 0)
        {
            ScenePatcherUi.Section(builder, "Inspection notes");
            foreach (var note in selected.Notes)
                ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(note));
        }
        if (selected.InspectionOnly == null && SceneObjectRules.InFamilies(selected.FamilyId))
        {
            ScenePatcherUi.Section(builder, "Use in the game");
            ScenePatcherUi.PlainLabel(
                builder,
                InventoryPresentationState.UseInGame(
                    selected,
                    selected.GroupPath != null
                        ? InventoryPresentationState.GroupOf(Inspected.Inventory, selected)
                        : null,
                    Inspected.Inventory?.IsStale == true,
                    OutlinerGrouping.StandsAlone(Inspected.Inventory?.Entries, selected),
                    Inspected.Inventory == null
                        ? null
                        : OutlinerGrouping.ListedClass(Inspected.Inventory.Entries, selected).Category
                )
            );
        }
        if (selected.FamilyId == FamilyId.SpawnPoint)
        {
            ScenePatcherUi.Section(builder, "Use in the game");
            foreach (
                var use in SpawnPoints.Uses(
                    selected.OtherBindings,
                    LiveSceneReads.NativeSpawnCount,
                    SpawnPoints.Rank(selected, Inspected.Inventory?.Entries, point =>
                        OutlinerGrouping.ListedName(Inspected.Inventory?.Entries, point)
                    )
                )
            )
                ScenePatcherUi.PlainLabel(builder, use);
        }
        if (selected.FamilyId == FamilyId.LocationSign)
        {
            ScenePatcherUi.Section(builder, "Use in the game");
            ScenePatcherUi.PlainLabel(
                builder,
                "This sign marks a location along the track. Its ground mask moves with it and can affect vegetation or flatten the ground around it."
            );
        }
        if (selected.FamilyId == FamilyId.BridgeConstruction)
        {
            ScenePatcherUi.Section(builder, "Use in the game");
            ScenePatcherUi.PlainLabel(
                builder,
                "This controller shows or hides the objects it lists, such as bridge steel and abutments, based on the state of its construction segments."
            );
            ScenePatcherUi.PlainLabel(
                builder,
                "If you rebuild the track, set the construction segments again on the Connections tab."
            );
        }
        if (selected.FamilyId == FamilyId.StarterPlacement)
            DrawUsedBy(builder, selected);
        builder.AddHRule();
        ScenePatcherUi.HRow(
            builder,
            row =>
            {
                row.AddLabel("<b>Identity</b>").EqualFlexibleWidth(0);
                ui.ActButton(row, CopyIdAct());
            },
            ScenePatcherUi.RowHeight
        );
        ScenePatcherUi.PlainLabel(
            builder,
            ScenePatcherUi.Breakable(
                ReferenceReadout.Target(
                    selected.Identity,
                    ReferenceReadout.Current(ReferenceStatus.Observed, Inspected.Inventory?.IsStale == true)
                )
            )
        );
        ScenePatcherUi.Field(builder, "Structure", selected.Identity.Structure ?? "None");
        if (selected.Identity.PadMarkerId != null)
            ScenePatcherUi
                .Field(
                    builder,
                    "Pad marker ID",
                    ReferenceReadout.Id(
                        ReferenceKind.Marker,
                        selected.Identity.PadMarkerId,
                        ReferenceReadout.Current(ReferenceStatus.Observed, Inspected.Inventory?.IsStale == true),
                        captionNamesKind: true
                    )
                )
                .Tooltip(
                    "Pad marker ID",
                    "The marker ID of this crossing's pad. Other crossbucks share this path, so the scene patch file names this crossbuck by its path and this ID."
                );
        if (selected.Identity.MarkerId != null)
            ScenePatcherUi
                .Field(
                    builder,
                    ObjectOperations.KeyMarkerIdField,
                    ReferenceReadout.Id(
                        ReferenceKind.Marker,
                        selected.Identity.MarkerId,
                        ReferenceReadout.Current(ReferenceStatus.Observed, Inspected.Inventory?.IsStale == true),
                        captionNamesKind: true
                    )
                )
                .Tooltip(ObjectOperations.KeyMarkerIdField, ObjectOperations.KeyMarkerIdTooltip);
        if (selected.Identity.MapPosition != null)
            ScenePatcherUi
                .Field(
                    builder,
                    ObjectOperations.KeyPositionField,
                    ObjectOperations.KeyPosition(selected.Identity.MapPosition)
                )
                .Tooltip(ObjectOperations.KeyPositionField, ObjectOperations.KeyPositionTooltip);
        if (selected.MarkerType != null && selected.MarkerId != selected.Identity.MarkerId)
            ScenePatcherUi.Field(
                builder,
                "Marker ID",
                ScenePatcherUi.Breakable(
                    ReferenceReadout.Id(
                        ReferenceKind.Marker,
                        selected.MarkerId,
                        ReferenceReadout.Current(selected.MarkerIdStatus, Inspected.Inventory?.IsStale == true),
                        captionNamesKind: true
                    )
                )
            );
        if (selected.MarkerType != null)
            ScenePatcherUi.Field(builder, "Marker type", selected.MarkerType);
        ScenePatcherUi.Section(builder, "State");
        ScenePatcherUi.Field(builder, "Enabled", EnabledText(selected)).Tooltip("Enabled", EnabledTip);
        DrawTrackGroup(builder, selected);
        ScenePatcherUi.FieldLabel(builder, "Supported edits");
        foreach (var line in SupportedEdits.Lines(InspectedEdits()))
            ScenePatcherUi.PlainLabel(builder, line);
        DrawEquipmentGuide(builder, selected);
        DrawObservedBindings(builder, selected);
        ui.DisclosureSection(builder, "Dependencies", dependenciesLong, () => dependenciesLong = !dependenciesLong);
        if (
            selected.Dependencies.Count == 0
            && selected.DependencyReferences.Count == 0
            && selected.HierarchyDependencies.Count == 0
        )
            ScenePatcherUi.Line(builder, "None observed", null, null);
        if (selected.MarkerIdNote != null)
            ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(selected.MarkerIdNote));
        foreach (var reference in selected.DependencyReferences)
            ui.ReferenceField(builder, reference);
        foreach (var line in selected.Dependencies)
            ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
        foreach (
            var line in HierarchyReference.Describe(
                selected.HierarchyDependencies,
                selected.Identity,
                !dependenciesLong,
                Inspected.Inventory?.IsStale == true
            )
        )
            ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
        ui.DisclosureSection(builder, "Runtime state", runtimeLong, () => runtimeLong = !runtimeLong);
        if (selected.RuntimeState.Count == 0 && selected.RuntimeReferences.Count == 0)
            ScenePatcherUi.Line(builder, "None observed", null, null);
        foreach (var line in selected.RuntimeState)
            ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
        foreach (
            var line in HierarchyReference.Describe(
                selected.RuntimeReferences,
                selected.Identity,
                !runtimeLong,
                Inspected.Inventory?.IsStale == true
            )
        )
            ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
    }

    void DrawObservedBindings(UIPanelBuilder builder, SceneObservation selected)
    {
        if (SupportedEdits.TabUnavailable(InspectorTab.Connections, selected, InspectedEdits()) != null)
            return;
        ui.ObservedBindings(
            builder,
            selected
                .ConnectionReferences.Where(reference => reference.Circuit == null)
                .Except(selected.DependencyReferences),
            selected.MarkerNote == null
                ? selected.OtherBindings
                : selected.OtherBindings.Prepend(
                    ObservedBinding.Sentence(selected.MarkerNote, ObservedBinding.MarkerNoteCaption)
                ),
            selected.Interactive
        );
    }

    static void DrawUsedBy(UIPanelBuilder builder, SceneObservation selected)
    {
        ScenePatcherUi.Section(builder, "Used by");
        if (selected.SetupReaders.Count == 0)
            ScenePatcherUi.Line(builder, "No active setup", null, null);
        foreach (var reader in selected.SetupReaders)
            ScenePatcherUi.PlainLabel(builder, reader.Description);
    }

    static OutlinerGrouping.CrossingHolder? CrossingOf(SceneInventory? inventory, SceneObservation? selected) =>
        OutlinerGrouping.GroupPathOf(inventory?.Entries, selected) != null || SeparateFromGroup(inventory, selected)
            ? null
            : OutlinerGrouping.CrossingOf(inventory?.Entries, selected);

    static bool SeparateFromGroup(SceneInventory? inventory, SceneObservation? selected) =>
        selected?.SeparatePart == true && OutlinerGrouping.ShowsSeparateGroup(inventory?.Entries, selected);

    OutlinerGrouping.CrossingHolder? CrossingOfSelected() => CrossingOf(Inspected.Inventory, Inspected.Selected);

    bool SelectedHasGroup =>
        OutlinerGrouping.GroupPathOf(Inspected.Inventory?.Entries, Inspected.Selected) != null
        || SeparateFromGroup(Inspected.Inventory, Inspected.Selected)
        || CrossingOfSelected() != null;

    UiAct SelectGroupAct()
    {
        if (CrossingOfSelected() != null)
            return ScenePatcherUi.Slot("Select group", InventoryPresentationState.SelectGroupTip, null, () =>
                SelectGroupOf(act.Selected())
            );
        return ScenePatcherUi.Slot(
            "Select group",
            InventoryPresentationState.SelectGroupTip,
            InventoryPresentationState.SelectableGroupOf(Inspected.Inventory, Inspected.Selected) == null
                ? "this part's group isn't in the outliner. " + WindowGuidance.ClickRefresh
                : null,
            () => SelectGroupOf(act.Selected())
        );
    }

    internal SceneObservation? GroupRowOf(SceneObservation part) =>
        CrossingOf(act.Inventory(), part) is { } crossing
            ? crossing.Row
            : InventoryPresentationState.SelectableGroupOf(act.Inventory(), part);

    internal void SelectGroupOf(SceneObservation? part)
    {
        var crossing = CrossingOf(act.Inventory(), part);
        if (crossing == null)
            InspectHolder(InventoryPresentationState.SelectableGroupOf(act.Inventory(), part));
        else if (crossing.Row != null)
            InspectHolder(crossing.Row);
        else if (crossing.Node is { } node)
            outlinerPanel.SelectCrossingNode(crossing.NodeKey, node);
    }

    void InspectHolder(SceneObservation? entry)
    {
        if (!InventoryPresentationState.CanSelect(act.Inventory(), entry))
            return;
        crossingPanel.LeaveCircuitEditor(() => act.Select(entry));
    }

    const string EnabledTip =
        "Whether this object itself is enabled. An enabled object is still inactive in the scene while a parent is inactive or the game switches it off.";

    static bool KeptOffByGame(SceneObservation selected) =>
        LiveSceneReads.OwnActivity(selected) && LiveSceneReads.SwitchedOffByGame(selected);

    static string EnabledText(SceneObservation selected) =>
        KeptOffByGame(selected) ? GameSwitchActivity.SwitchedOffByGame
        : !LiveSceneReads.OwnActivity(selected) ? "No"
        : selected.Active ? "Yes"
        : "Yes (a parent is inactive)";

    internal IReadOnlyList<SupportedEdits.Edit> InspectedEdits()
    {
        var shown = View;
        if (readEdits is not { } read || !ReferenceEquals(read.View, shown))
            readEdits = read = (shown, ReadEdits());
        return read.Edits;
    }

    IReadOnlyList<SupportedEdits.Edit> ReadEdits()
    {
        var selected = Inspected.Selected;
        if (selected == null)
            return Array.Empty<SupportedEdits.Edit>();
        var live = ActivityFacts(selected);
        live.HoldsConstructionSegments = Inspected.HoldsConstructionSegments;
        live.Starters = LiveSceneReads.Starters;
        live.DuplicateReason = DuplicatePanel.RuleRefusal(selected);
        if (ObjectOperations.EditsCoverage(selected.Identity) && Save.Attached)
            live.BellSoundReason = Inspected.Bell.Problem;
        if (markerIdPanel.SupportsReplacementId)
        {
            var reading = markerIdPanel.ReadSharers();
            live.MarkerIdReason = ReplacementMarkerIdState.MarkerIdUnavailableRefusal(
                true,
                reading.Underlying,
                reading.Sharers.Count,
                markerIdPanel.HasMarkerIdValue(selected.Identity)
            );
        }
        return SupportedEdits.Of(selected, live);
    }

    SupportedEdits.Live ActivityFacts(SceneObservation entry)
    {
        var live = Inspected.EditFacts(entry);
        live.Enabled = LiveSceneReads.OwnActivity(entry);
        if (!Inspected.IsEditable(entry) || entry.Handle is not GameObject target || target == null)
            return live;
        live.ActivitySwitched =
            entry.GroupPath != null || entry.FamilyId.IsSceneObjectGroup() ? LiveSceneReads.ActivityProblem(entry)
            : entry.Identity.Structure == ExistingEquipmentScene.MastStructure
            || entry.Identity.Structure == ExistingEquipmentScene.BellStructure
                ? Inspected.ActivityRefusal(entry)
            : null;
        live.DisableProblem = LiveSceneReads.DisableProblem(entry);
        return live;
    }

    string? Unavailable(EditKind edit) => SupportedEdits.Find(InspectedEdits(), edit)?.Reason;

    internal string? MoveRefusal(ObjectSelection selection) => Several.MoveRefusal(selection, snapshots());

    internal string? EditUnavailable(EditKind edit)
    {
        Fresh();
        return Unavailable(edit);
    }

    internal void DrawCrossingBell(UIPanelBuilder builder) =>
        connectionsTab.DrawCrossingBell(builder, View, InspectedEdits());

    internal string? CoveragePickBlock =>
        ChoiceBlock ?? Save.EditBlock ?? (World.SelectionAvailable ? null : EditReasons.SelectionUnavailable);

    void DrawMilestone(UIPanelBuilder builder, IReadOnlyList<SupportedEdits.Edit> edits)
    {
        if (Inspected.Selected is not { } selected)
            return;
        shownLink = milestoneLinkPanel.Draw(builder, selected, MilestoneBlock(edits), CoveragePickBlock);
    }

    string? MilestoneBlock(IReadOnlyList<SupportedEdits.Edit> edits) =>
        SupportedEdits.Find(edits, EditKind.MilestoneLink)?.Reason ?? ChoiceBlock ?? Save.EditBlock;

    UiAct[] MilestoneActs(IReadOnlyList<SupportedEdits.Edit> edits)
    {
        if (Inspected.Selected is not { } selected)
            return Array.Empty<UiAct>();
        return milestoneLinkPanel.TabActions(selected, MilestoneBlock(edits));
    }

    IReadOnlyList<string> ChangeLines(SceneObservation? selected) => Inspected.ChangeLines(selected);

    string TerrainLine(SceneObservation selected, out bool failed)
    {
        string? problem = null;
        var output = !Inspected.Editable
            ? DependentOutput.None
            : Inspected.Output(selected, out problem) ?? DependentOutput.None;
        failed = problem != null;
        var own = TerrainOutput.Line(
            problem,
            output.Error,
            output.Settled,
            PatcherBehaviour.JoinItems(output.Completed),
            PatcherBehaviour.JoinItems(output.Outstanding),
            output.Completed.Count != 0
        );
        if (
            problem != null
            || output.Error != null
            || output.Completed.Count != 0
            || output.Outstanding.Count != 0
            || selected.GroupPath == null
        )
            return own;
        var group = InventoryPresentationState.GroupOf(Inspected.Inventory, selected);
        if (group == null || Inspected.Output(group, out var groupProblem, group: true) is not { } held)
            return own;
        if (groupProblem != null || (held.Error == null && held.Completed.Count == 0 && held.Outstanding.Count == 0))
            return own;
        var text = TerrainOutput.Line(
            null,
            held.Error,
            held.Settled,
            PatcherBehaviour.JoinItems(held.Completed),
            PatcherBehaviour.JoinItems(held.Outstanding),
            held.Completed.Count != 0
        );
        return TerrainOutput.GroupLine(
            ReferenceReadout.SceneObject(
                group.Identity,
                ReferenceReadout.Current(ReferenceStatus.Observed, Inspected.Inventory?.IsStale == true)
            ),
            text,
            held.Error != null,
            OutlinerGrouping.DissolvedGroupOf(Inspected.Inventory?.Entries, selected) != null
        );
    }

    bool HasTerrain =>
        Inspected.Selected != null
        && (Inspected.Selected.Identity.Structure == LocationSigns.Structure || Inspected.Selected.GroundMask != null);

    internal void ShowLiveGizmoDrag(bool dragging) => messageArea.ShowLiveGizmoDrag(dragging);

    internal void ShowLivePlacement(bool dragging)
    {
        if (
            !dragging
            || !Inspected.Selection.Several && (!SupportedEdits.UsesGizmo(objectMode) || act.Selected() == null)
        )
            return;
        string[]? values = null;
        try
        {
            if (act.TryGizmoPlacement(out var map, out var rotation))
            {
                var angles = rotation.eulerAngles;
                values = new[] { map.x, map.y, map.z, angles.x, angles.y, angles.z }
                    .Select(v => DisplayText.Number(v))
                    .ToArray();
            }
        }
        catch { }
        if (values == null)
            return;
        values.CopyTo(entered.Placement, 0);
        ui.ShowEntered();
    }

    void DrawFooter(UIPanelBuilder builder, float takenAbove = 0)
    {
        DrawMessages(builder, takenAbove);
        LiveSection(builder, 0f, DrawFooterActions);
    }

    void DrawFooterActions(UIPanelBuilder builder)
    {
        var choosing = filePanel.Locked || duplicatePanel.Open || World.Pending != null;
        if (!builtCompact && milestonesPanel.Open && !choosing)
        {
            milestonesPanel.DrawFooter(builder);
            return;
        }
        ui.ActionRow(builder, FooterActs(), Save.WindowLock.Reason);
    }

    void DrawMessages(UIPanelBuilder builder, float takenAbove = 0) =>
        messageArea.Draw(builder, takenAbove, () => (View, Stale, HasTerrain, ModificationBlock()));

    internal void ShowMessages()
    {
        Fresh();
        messageArea.Refresh();
    }

    UiAct[] FooterActs()
    {
        if (World.Pending != null)
            return new[] { ScenePatcherUi.Slot("Cancel", "Cancel the world choice.", null, act.CancelSelection) };
        if (World.GizmoActive)
            return new[]
            {
                ScenePatcherUi.Slot(
                    "Cancel",
                    "Cancel the drag and restore the placement.",
                    null,
                    act.CancelGizmoDrag,
                    "Cancel gizmo drag"
                ),
            };
        return Inspected.Selection.Several
            ? SelectionView.FooterActs()
            : new[] { duplicatePanel.DuplicateAct(), RemoveModificationAct() };
    }

    string? ModificationBlock() =>
        filePanel.Locked
            ? FilePanelState.Reason(filePanel.Kind)
            : EditReasons.NeedsOneObject(Inspected.Selection) ?? Save.ModificationBlock;

    internal static UiAct RemoveModificationSlot(string tip, string? reason, Action run) =>
        ScenePatcherUi.Slot(RemoveModification, tip, reason, run, shorter: "Remove");

    UiAct RemoveModificationAct()
    {
        const string UnderlyingTip = "Remove this mod's modification. The object returns to its underlying state.";
        if (Inspected.Selected is not { } inspected)
            return RemoveModificationSlot(UnderlyingTip, ModificationBlock(), () => { });
        var identity = inspected.Identity;
        var targets = Inspected.Inventory?.RemovalTargets(inspected) ?? new[] { identity };
        var unchanged = ModificationBlock()
            ?? (
                IsChanged(inspected) ? null
                : Inspected.Creator is { } creator ? DuplicateState.AddedByUnderlying(creator)
                : "This mod does not change this object."
            )
            ?? Inspected.SeveralModificationsText;
        var modObject = false;
        try
        {
            modObject = Inspected.ModObject == true;
        }
        catch { }
        var removeTip =
            modObject ? DuplicateState.RemoveTip
            : identity.Structure != CrossingCoverageScene.Structure ? UnderlyingTip
            : "Remove this mod's modification. Each circuit returns to the coverage it would have without this modification. This mod's detection additions are deleted.";
        if (Inspected.ModFeatures.Variants.Count != 0)
            removeTip += " Its changes for every mod feature go too.";
        if (targets.Count > 1)
            return RemoveModificationSlot(removeTip, unchanged, () => RemoveWithDissolvedGroup(inspected, targets));
        return RemoveModificationSlot(removeTip, unchanged, () =>
            Remove(inspected, new[] { identity }, choice => SessionEdits.RemoveModification(identity, choice))
        );
    }

    void RemoveWithDissolvedGroup(SceneObservation inspected, IReadOnlyList<TargetIdentity> targets)
    {
        var own = false;
        var group = false;
        try
        {
            own = act.Removable(targets[0]);
            group = act.Removable(targets[1]);
        }
        catch { }
        Remove(
            inspected,
            targets,
            choice => SessionEdits.RemoveTogether(targets, choice),
            InventoryPresentationState.RemovalResult(own, group, targets[1])
        );
    }

    void Remove(
        SceneObservation inspected,
        IReadOnlyList<TargetIdentity> targets,
        Func<EmptyFileChoice?, SessionEdit> removal,
        string? result = null
    ) =>
        crossingPanel.ConfirmDiscard(() =>
            cleanupPanel.RemoveWithCleanup(
                targets,
                PatcherBehaviour.ModificationPlace,
                () => ReferenceEquals(inspected.Handle, act.Selected()?.Handle),
                (choice, validateReview) =>
                    act.Edit(
                        PatcherBehaviour.ModificationPlace,
                        "Removal",
                        SessionEdits.Around(removal(choice), validateReview, removed =>
                        {
                            if (removed?.Applied == true)
                                crossingPanel.CloseForm();
                        }),
                        result: result
                    )
            )
        );

    UiAct[] ObjectActs(IReadOnlyList<SupportedEdits.Edit> edits)
    {
        var selected = Inspected.Selected;
        if (selected == null || SupportedEdits.Find(edits, EditKind.Activity) is not { Never: false } activity)
            return Array.Empty<UiAct>();
        var enabled = LiveSceneReads.OwnActivity(selected);
        return new[]
        {
            ScenePatcherUi.Slot(
                enabled ? "Disable" : "Enable",
                enabled
                    ? "Disable this object."
                    : "Enable this object, or remove this mod's disable setting so the map and game decide again. The game can still keep it switched off.",
                activity.Reason ?? Save.EditBlock,
                () =>
                {
                    var enable = !enabled;
                    act.EditTogether(
                        PatcherBehaviour.ActivityPlace,
                        enable ? "Enable" : "Disable",
                        SessionEdits.SetActivity(enable)
                    );
                },
                other: enabled ? "Enable" : "Disable"
            ),
        };
    }

    void DrawChoice(UIPanelBuilder builder)
    {
        if (World.ReportedChoice is not { } pending)
            return;
        ScenePatcherUi.Section(builder, "World choice", divider: false);
        ScenePatcherUi.PlainLabel(builder, MessageAreaView.PickPrompt(pending) + ".");
        if (pending.Source != null)
            ScenePatcherUi.PlainLabel(
                builder,
                ScenePatcherUi.Breakable(
                    "Object: "
                        + ReferenceReadout.Selection(
                            pending.Source.Identity,
                            ReferenceReadout.Current(ReferenceStatus.Observed, Inspected.Inventory?.IsStale == true)
                        )
                )
            );
        if (pending.Problem != null)
            builder.AddLabel(ScenePatcherUi.ToneMarkup(pending.Problem, pending.ProblemTone));
        if (pending.Offers.Count == 0)
            ScenePatcherUi.Line(builder, "Click an object's marker or a track in the world.", null, null);
        foreach (var offer in pending.Offers)
        {
            var choice = offer;
            var button = ui.Button(
                builder,
                SelectionOffers.ChoiceTag("Choose", pending.Number(choice), pending.Offers.Count)
                    + ": "
                    + SelectionOffers.ChoiceLabel(choice, pending.Offers, observation: act.Find(choice)?.Observation),
                () => act.ChooseInWorld(() => pending.Choose(choice))
            );
            button.Tooltip(
                "Choose this candidate",
                ReferenceReadout.Selection(choice.Identity, ReferenceStatus.Observed)
            );
            button.RectTransform.gameObject.AddComponent<HoverReport>().Changed = over =>
            {
                if (over)
                    pending.Highlight = choice;
                else if (ReferenceEquals(pending.Highlight, choice))
                    pending.Highlight = null;
            };
        }
    }

    internal void DrawSession(
        UIPanelBuilder builder,
        (
            string Inventory,
            string? Signs,
            string? Reload,
            string ScenePatchFileInspection,
            IReadOnlyList<string> Diagnostics
        ) status
    )
    {
        Fresh();
        if (Save.Repair)
        {
            ScenePatcherUi.Section(builder, "Scene patch file", divider: false);
            ScenePatcherUi.PlainLabel(builder, Save.Diagnosis);
            recoveryPanel.DrawReferenceButtons(builder);
            ui.Button(builder, "Copy to clipboard", act.CopyDiagnosis)
                .Tooltip("Copy to clipboard", "Copy the full diagnosis.");
            DrawReloadButton(builder);
            return;
        }
        DrawChoice(builder);
        ScenePatcherUi.Section(builder, "Inventory", divider: World.ReportedChoice != null);
        ScenePatcherUi.PlainLabel(builder, status.Inventory);
        if (status.Signs != null)
            ScenePatcherUi.PlainLabel(builder, status.Signs);
        ScenePatcherUi.Section(builder, "Editing");
        builder.AddLabel(
            ScenePatcherUi.PathBreaks(
                ScenePatcherUi.Literal(
                    Save.WindowLock.Reason
                        ?? (
                            String.IsNullOrEmpty(Save.EditingStatus)
                                ? "Editing is unavailable."
                                : PatcherLog.WithoutAbsolutePaths(Save.EditingStatus)
                        )
                )
            )
        );
        if (Save.Attached)
        {
            cleanupPanel.Draw(builder);
            if (status.Reload != null)
                ScenePatcherUi.PlainLabel(builder, "Reload required: " + status.Reload);
            DrawReloadButton(builder);
            if (Save.LastSaveFailure is { } failure)
                builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, failure));
            if (Save.IncompleteOperation != null)
                builder.AddLabel(
                    ScenePatcherUi.Tint(ScenePatcherUi.Red, "Incomplete operation: " + Save.IncompleteOperation)
                );
            if (Save.Fault != null)
                builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, Save.Fault));
        }
        recoveryPanel.Draw(builder);
        ScenePatcherUi.Section(builder, "Scene patch file check");
        if (String.IsNullOrEmpty(status.ScenePatchFileInspection))
            ScenePatcherUi.Line(
                builder,
                Inspected.ScenePatchFilesStale ? "Not read yet. " + WindowGuidance.ClickRefresh : "No modifications",
                null,
                null
            );
        else
            ScenePatcherUi.PlainLabel(builder, status.ScenePatchFileInspection);
        ScenePatcherUi.Section(builder, "Diagnostics");
        if (status.Diagnostics.Count == 0 && ui.LivePresentation.EntryProblem == null)
            ScenePatcherUi.Line(builder, "None", null, null);
        if (ui.LivePresentation.EntryProblem != null)
            builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, ui.LivePresentation.EntryProblem));
        foreach (var diagnostic in status.Diagnostics)
            ScenePatcherUi.PlainLabel(builder, diagnostic);
    }

    void DrawReloadButton(UIPanelBuilder builder)
    {
        var unavailable = MapEditorReload.Unavailable;
        ui.Button(builder, "Reload Map Editor...", act.ReloadMapEditor)
            .Disable(unavailable)
            .Tooltip(
                "Reload Map Editor",
                EditReasons.Tooltip(
                    "Reload the Map Editor. If you have unsaved work, you can save or discard it first. Reloading clears the Undo and Redo history.",
                    unavailable ? EditReasons.Sentence(MapEditorReload.UnavailableReason) : null
                )
            );
        if (unavailable)
            ScenePatcherUi.PlainLabel(builder, MapEditorReload.UnavailableReason);
    }
}
