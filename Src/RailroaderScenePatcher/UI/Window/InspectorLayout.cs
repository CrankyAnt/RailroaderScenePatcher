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
    (string[] Placement, string[] Binding, string[] Segments, string[] PadLength) editFields,
    OutlinerPanel outlinerPanel,
    FilePanel filePanel,
    DuplicatePanel duplicatePanel,
    GuidedTaskPanel guidedPanel,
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
    internal const string ChangesStateTip = "Whether this mod added the object or changed an existing object.";
    internal const string RemoveModification = "Remove modification";
    const string ClearActivity = "Clear activity",
        DiscardPrepared = "Discard",
        ClearBinding = "Clear binding",
        ClearLocation = "Clear location";
    static readonly FeedbackPlace TeleportNamePlace = new("Teleport name");
    const string SetTeleportNameAction = "Set teleport name";
    const string BellSound = "Bell sound",
        BellSoundTip = "Choose the crossing's bell sound. Choose None to silence the bell.";
    static readonly FeedbackPlace BellSoundPlace = new(BellSound);
    static readonly FeedbackPlace PadLengthPlace = new("Pad length");
    const float RefreshWidth = 75,
        LampSpacing = 4,
        LampGap = 3,
        InventoryWord = 66,
        SaveWord = 72;
    const float LeftBandWidth =
        RefreshWidth + 2 * (ScenePatcherUi.LampDot + LampGap) + InventoryWord + SaveWord + 3 * LampSpacing;
    static readonly ValueColumn[] LengthColumn = EnteredEditValues.Columns("Length"),
        IdsColumn = EnteredEditValues.Columns("IDs");
    static readonly string[] PlacementModes = { "Numeric", "Gizmo", "Snap", "Follow" };

    readonly UIState<string> inspectorTab = new UIState<string>(ScenePatcherUi.TabId(InspectorTab.Object));
    readonly TMP_InputField?[] bindingInputs = new TMP_InputField?[3];
    TMP_Text? segmentLengthText;
    TMP_Text? padEndNote;
    global::UI.Gizmos.TransformGizmoMode gizmoTool = global::UI.Gizmos.TransformGizmoMode.Move;
    int placementMode;
    bool candidateDetails,
        dependenciesLong,
        runtimeLong,
        firstOpenDone;
    RectTransform? refreshButton,
        windowHelpButton;
    string? teleportNameEntry;
    string teleportNameShown = "";
    TargetIdentity? teleportNameFor;
    TMP_Text?[]? gizmoPlacement;
    GameObject? gizmoDragMessage,
        padDragMessage;
    UIPanel? leftBandSection,
        inspectorSection;
    bool builtCompact,
        builtLocked,
        builtDuplicate,
        builtByPlace,
        builtMilestones,
        builtNoEditableObjects;
    IReadOnlyList<SceneObservation>? builtEntries;
    int builtCount;
    (string Stamp, int Modifications) builtChange;
    string? builtProblems;
    OutlinerFilter builtFilter;
    SceneObservation? builtOutlinerSelected;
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
        var sameSelection = ReferenceEquals(builtOutlinerSelected, Inspected.Selected) && sameCrossing;
        var clicked =
            sameSelection
            || outlinerPanel.SelectionMatchesOutlinerClick(Inspected.Selected, outlinerPanel.CrossingNodeKey);
        if (outlinerPanel.ScrollRequested || !clicked)
        {
            if (!sameCrossing)
                return false;
            rowsDueFrame = Time.frameCount + 1;
        }
        builtOutlinerSelected = Inspected.Selected;
        builtOutlinerCrossingKey = outlinerPanel.CrossingNodeKey;
        ui.LivePresentation.ClearInspectorScroll();
        leftBandSection.SetNeedsRebuild();
        inspectorSection.SetNeedsRebuild();
        return true;
    }

    internal void BuildDeferredRows()
    {
        if (rowsDueFrame < 0 || Time.frameCount < rowsDueFrame || Input.GetMouseButton(0))
            return;
        rowsDueFrame = -1;
        outlinerPanel.RebuildRows();
    }

    internal void DrawLeftBandSection(UIPanelBuilder builder)
    {
        leftBandSection = builder.AddRebuildableSection(section =>
        {
            section.ConfigureLayout(0f);
            Fresh();
            DrawLeftBand(section, Mathf.Clamp(outlinerPanel.Width, OutlinerPanel.MinimumWidth, OutlinerMaximum()));
        });
    }

    internal InspectorTab ActiveTab
    {
        get => ScenePatcherUi.TabOf(inspectorTab.Value);
        set => inspectorTab.Value = ScenePatcherUi.TabId(value);
    }
    bool IsStarter => Inspected.Selected?.Identity.Structure == StarterPlacementScene.Structure;
    bool IsPad => Inspected.Selected?.Identity.Structure == CrossingPadScene.Structure;

    internal HelpRegion HelpRegionOf(InspectorTab tab) =>
        tab switch
        {
            InspectorTab.Placement => HelpRegion.Placement,
            InspectorTab.Connections => crossingPanel.EditorOpen ? HelpRegion.CircuitEditor : HelpRegion.Connections,
            InspectorTab.Changes => HelpRegion.Changes,
            _ => HelpRegion.Object,
        };

    internal int PlacementMode
    {
        get => placementMode;
        set => placementMode = value;
    }
    internal global::UI.Gizmos.TransformGizmoMode GizmoTool => gizmoTool;
    internal bool CandidateDetails => candidateDetails;
    internal string? ChoiceBlock => World.Pending != null ? "Confirm or cancel the pending world choice first." : null;

    internal FeedbackView FeedbackView() => Core.Editing.FeedbackView.Inspector(ActiveTab, placementMode);

    internal void ResetLiveDragVisuals()
    {
        gizmoPlacement = null;
        gizmoDragMessage = null;
        padDragMessage = null;
    }

    internal MilestoneLinkPanel.ShownLink ShownLink { get; private set; }

    internal void DrawWindow(UIPanelBuilder builder)
    {
        ShownLink = default;
        leftBandSection = null;
        inspectorSection = null;
        rowsDueFrame = -1;
        Fresh();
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
        builtOutlinerSelected = Inspected.Selected;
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
                    currentBandWidth = width;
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

    float currentBandWidth = OutlinerPanel.DefaultWidth;

    float OutlinerMaximum() =>
        Mathf.Max(
            OutlinerPanel.MinimumWidth,
            ui.LivePresentation.ContentWidth
                - NativePresentation.DividerWidth
                - ScenePatcherUi.InspectorMinimumWidth
                - 26
        );

    bool Stale => Inspected.Inventory == null || Inspected.Inventory.IsStale || Inspected.ScenePatchFilesStale;

    internal void DrawLeftBand(UIPanelBuilder builder, float? overrideWidth = null)
    {
        var fit = LeftBandWidth <= (overrideWidth ?? currentBandWidth) + 0.5f;
        var stale = Stale;
        var (unsaved, saveText) = Save.Unsaved;
        var saveAvailable = Save.SaveAvailable;
        builder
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

    internal RectTransform DrawRightBand(UIPanelBuilder builder) =>
        builder
            .HStack(row =>
            {
                row.ConfigureLayout(4f);
                var selected = Inspected.Selected;
                var pending = World.Pending != null;
                var select = EditReasons.SelectInWorld(World.SelectionAvailable, pending);
                ui.Button(row, "Select in world", () => act.BeginSelection(SelectionKind.SceneObject, null))
                    .Inactive(select != null)
                    .Tooltip(
                        "Select in world",
                        EditReasons.Tooltip(
                            "Click an object's marker in the world. If a list opens, select a row. Then click Confirm to inspect the object.",
                            select
                        )
                    );
                var groupNode = selected == null ? outlinerPanel.CrossingNode : null;
                var (entry, point, focus) =
                    outlinerPanel.ShowsMilestones ? milestonesPanel.FocusTarget()
                    : groupNode != null
                        ? (null, groupNode.Point, groupNode.Point == null ? "This crossing has no position." : null)
                    : (selected, null, EditReasons.Focus(selected != null, Inspected.FocusUnavailable));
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
                var keepDraft =
                    guidedPanel.Enabled
                    && (guidedPanel.Step == GuidedTaskStep.Values || guidedPanel.Step == GuidedTaskStep.Review);
                var clear =
                    keepDraft && !pending
                        ? "No world choice is pending."
                        : EditReasons.Clear(
                            outlinerPanel.ShowsMilestones ? milestonesPanel.HasSelection : selected != null,
                            pending
                        );
                ui.Button(row, "Clear", outlinerPanel.ShowsMilestones ? ClearMilestoneSelection : act.ClearInspection)
                    .Inactive(clear != null)
                    .Tooltip(
                        "Clear",
                        EditReasons.Tooltip(
                            keepDraft ? "Cancel the world choice and keep the object and draft."
                                : outlinerPanel.ShowsMilestones
                                    ? "End the selection here and in the Map Editor, and cancel a pending world choice. Applied changes stay."
                                : "End the inspection and cancel a pending world choice, gizmo, or snap. Applied changes stay.",
                            clear
                        )
                    );
                var copy = EditReasons.CopyId(selected != null, Save.CopyIdRefusal);
                ui.Button(row, "Copy ID", CopyIdentity)
                    .Inactive(copy != null)
                    .Tooltip(
                        "Copy ID",
                        EditReasons.Tooltip(
                            "Copy the object's ID, placement, and the map ID needed by the scene patch file.",
                            copy
                        )
                    );
                row.Spacer();
                windowHelpButton = ui.LivePresentation.TitleHelp
                    ? null
                    : ui.HelpButton(row, HelpRegion.Window, "Window");
            })
            .Height(ScenePatcherUi.RowHeight);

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

    internal string ChangesBadge(bool changed, FailureKind? failure) =>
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

    void DrawInspector(UIPanelBuilder builder)
    {
        ShownLink = default;
        builder.ConfigureLayout(4f);
        act.RefreshSeveralModifications();
        Fresh();
        FilePanel.LockControls(Save.WindowLock, DrawRightBand(builder), windowHelpButton);
        if (duplicatePanel.Open && !filePanel.Locked)
        {
            duplicatePanel.Draw(builder);
            DrawFooter(builder);
            return;
        }
        if (milestonesPanel.Open && !filePanel.Locked)
        {
            ShownLink = milestonesPanel.Draw(builder);
            DrawFooter(builder);
            return;
        }
        if (filePanel.Locked && Inspected.Selected == null)
        {
            filePanel.Draw(builder);
            DrawFooter(builder);
            return;
        }
        var headingRow = ObjectHeading(builder).Height(ScenePatcherUi.RowHeight);
        FilePanel.LockControls(Save.WindowLock, headingRow);
        if (Managed is { } managed && !filePanel.Locked)
        {
            if (StateOf() is { } state)
                StateRow(builder, state, kind: true, ScenePatcherUi.RowHeight);
            DrawManaged(builder, managed, ScenePatcherUi.InspectorMessageHeight);
            return;
        }
        if (Inspected.Selected == null)
        {
            var crossingLabel = duplicatePanel.CrossingNodeLabel();
            var subtitle = DuplicateState.EmptyInstruction(crossingLabel) ?? DuplicateState.CrossingField;
            ScenePatcherUi.Line(
                builder,
                $"<style=Footnote>{ScenePatcherUi.Literal(subtitle)}</style>",
                DuplicateState.EmptyHeading(crossingLabel),
                subtitle
            );
            DrawSwitchRow(builder, row => ScenePatcherUi.Line(row, "", null, null, ScenePatcherUi.RowHeight));
            if (outlinerPanel.CrossingNode?.Identity != null && !filePanel.Locked && !guidedPanel.Enabled)
                duplicatePanel.DrawCrossingNode(builder);
        }
        else
            DrawStateRows(builder);

        if (filePanel.Locked)
            filePanel.Draw(builder);
        else
        {
            if (guidedPanel.Enabled)
                guidedPanel.Draw(builder);
            else
                builder.AddTabbedPanels(inspectorTab, tabs =>
                {
                    tabs.AddTab("Object", ScenePatcherUi.TabId(InspectorTab.Object), body =>
                        DrawTab(body, InspectorTab.Object, DrawObject)
                    );
                    tabs.AddTab("Placement", ScenePatcherUi.TabId(InspectorTab.Placement), body =>
                        DrawTab(body, InspectorTab.Placement, DrawPlacement)
                    );
                    tabs.AddTab("Connections", ScenePatcherUi.TabId(InspectorTab.Connections), body =>
                        DrawTab(body, InspectorTab.Connections, DrawConnections)
                    );
                    tabs.AddTab("Changes", ScenePatcherUi.TabId(InspectorTab.Changes), body =>
                        DrawTab(body, InspectorTab.Changes, DrawChanges)
                    );
                });
            var section = headingRow.parent;
            FitTabStrip(section.GetChild(section.childCount - 1).GetComponent<global::UI.TabView.TabView>());
        }
        DrawFooter(builder);
    }

    internal ManagedObject? Managed => Inspected.Managed;

    internal void DrawManaged(UIPanelBuilder builder, ManagedObject managed, float messageHeight)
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
        if (World.Pending != null || World.SelectionProblem != null || feedback.Messages.Count != 0)
            DrawMessages(builder, messageHeight);
        ui.ActionRow(
            builder,
            World.Pending != null ? FooterActs() : new[] { TakeOverAct(managed) },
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
                        result: ManagedObject.TakeOverResult
                    );
            });
        });

    void FitTabStrip(global::UI.TabView.TabView tabView)
    {
        var tabsLayout = tabView.Ensure<LayoutElement>();
        tabsLayout.minHeight = tabsLayout.preferredHeight =
            ScenePatcherUi.TabStripHeight + ScenePatcherUi.TabBodyMinimumHeight + ScenePatcherUi.RowHeight;
        tabsLayout.flexibleHeight = 10000;
        foreach (var toggle in tabView.GetComponentsInChildren<Toggle>(true))
        {
            var strip = toggle.transform.parent as RectTransform;
            if (strip == null || strip.parent != tabView.transform)
                continue;
            strip.Height(ScenePatcherUi.TabStripHeight);
            if (guidedPanel.Enabled)
                toggle.enabled = false;
            var title = toggle.GetComponentInChildren<TMP_Text>(true);
            if (title == null)
                continue;
            title.overflowMode = TextOverflowModes.Ellipsis;
            title.textWrappingMode = TextWrappingModes.NoWrap;
            title.margin = new Vector4(8, title.margin.y, 8, title.margin.w);
        }
    }

    void DrawStateRows(UIPanelBuilder builder)
    {
        if (StateOf() is not { } state)
            return;
        ScenePatcherUi.Line(builder, state.Kind, "State", state.Plain);
        var full = state.Badges(shortProblems: false);
        DrawSwitchRow(builder, row =>
        {
            var badges = ScenePatcherUi.Line(row, full, "State", state.Plain, ScenePatcherUi.RowHeight);
            ProblemBadgeFit.Attach(badges, full, state.Badges(shortProblems: true));
            return badges;
        });
    }

    void DrawSwitchRow(UIPanelBuilder builder, Func<UIPanelBuilder, RectTransform> drawLeft)
    {
        FilePanel.LockControls(
            Save.WindowLock,
            ScenePatcherUi.HRow(
                builder,
                row =>
                {
                    drawLeft(row).EqualFlexibleWidth(0);
                    DrawModeSwitch(row);
                },
                spacing: 12f
            )
        );
    }

    void DrawModeSwitch(UIPanelBuilder row) =>
        ui.TwoSegmentSwitch(
            row,
            "Inspector",
            !guidedPanel.Enabled,
            guidedPanel.Leave,
            "Show the object's values and edits in tabs. An unfinished guided task ends without writing anything.",
            "Guided",
            guidedPanel.Enabled,
            guidedPanel.Open,
            "Work through Target, Values, Review, and Apply to complete an edit.",
            compact: true
        );

    internal RectTransform ObjectHeading(UIPanelBuilder builder) =>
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

    internal sealed class HeadingState(string kind, string fixedParts, string shortFixed, string rest, string plain)
    {
        internal const string Gap = "  ";

        internal readonly string Kind = kind,
            Fixed = fixedParts,
            Plain = plain;

        internal string RestWith(bool withKind) => Joined(withKind ? Kind : null, rest);

        internal string Badges(bool shortProblems) => Joined(shortProblems ? shortFixed : Fixed, rest);

        static string Joined(params string?[] parts) =>
            String.Join(Gap, parts.Where(part => !String.IsNullOrEmpty(part)));
    }

    internal HeadingState? StateOf()
    {
        var selected = Inspected.Selected;
        if (selected == null)
            return null;
        var standsAlone = OutlinerGrouping.StandsAlone(Inspected.Inventory?.Entries, selected);
        var family = InventoryPresentationState.ShownFamily(selected, standsAlone);
        var badges = InventoryPresentationState.Badges(IsChanged(selected), IsAdded(selected), FailureOf(selected));
        var problemCount = ProblemsOf(selected).Count;
        var count = ProblemCount(problemCount);
        var inactive = selected.Active ? null : "Inactive";
        var inspectionOnly = selected.InspectionOnly == null ? null : "Inspection only";
        var restParts = InventoryPresentationState.StateParts(null, inactive, null, inspectionOnly, null);
        string FixedWith(string? problems)
        {
            var markup = problems == null ? null : $"<color={ScenePatcherUi.Red}>{problems}</color>";
            return String.Join(
                HeadingState.Gap,
                InventoryPresentationState.StateParts(
                    null,
                    null,
                    badges.Select(ScenePatcherUi.BadgeMarkup),
                    null,
                    markup
                )
            );
        }
        return new HeadingState(
            $"<style=Footnote>{ScenePatcherUi.Literal(family)}</style>",
            FixedWith(count),
            FixedWith(count == null ? null : $"{problemCount}"),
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

    internal static RectTransform StateRow(UIPanelBuilder builder, HeadingState state, bool kind, float height)
    {
        return ScenePatcherUi.HRow(
            builder,
            row =>
            {
                if (state.Fixed.Length != 0)
                    ScenePatcherUi.FittedLine(row, state.Fixed, "State", state.Plain, height);
                ScenePatcherUi.Line(row, state.RestWith(kind), "State", state.Plain, height).EqualFlexibleWidth(0);
            },
            height,
            spacing: 12f
        );
    }

    void DrawTab(UIPanelBuilder builder, InspectorTab id, Action<UIPanelBuilder> body)
    {
        var view = ui.ScrollBody(builder, ScenePatcherUi.TabBodyMinimumHeight, content =>
        {
            var region = HelpRegionOf(id);
            var help = HelpCatalog.Regions[region];
            content
                .HStack(row =>
                {
                    row.AddLabel("<style=Footnote>" + help.Intro + "</style>")
                        .TextWrap(TextOverflowModes.Ellipsis, TextWrappingModes.Normal)
                        .Height(32)
                        .FlexibleWidth();
                    ui.HelpButton(row, region, help.Title);
                })
                .Height(32);
            if (Inspected.Selected == null)
                content.AddExpandingVerticalSpacer();
            else
                body(content);
        });
        var crossing = id == InspectorTab.Connections && ObjectOperations.EditsCoverage(Inspected.Selected?.Identity);
        var actions = ui.ActionRow(
            builder,
            TabActs(id),
            ChoiceBlock,
            fitFullLabels: crossing && crossingPanel.EditorOpen
        );
        if (crossing)
        {
            NativePresentation.BlockBackground(view.GetComponent<ScrollRect>().viewport);
            NativePresentation.BlockBackground(actions);
        }
    }

    string SelectionProblemMarkup =>
        World.SelectionProblem is { } problem ? ScenePatcherUi.ToneMarkup(problem.Text, problem.Tone) : "";
    string? HoldWarning => LiveSceneReads.HoldWarning(Inspected.Selected, FollowsGroup);
    bool FollowsGroup => SupportedEdits.FollowsGroup(Inspected.Selected);

    internal void DrawOrigin(UIPanelBuilder builder, bool withCategory = false)
    {
        if (Inspected.Selected is not { } selected)
            return;
        var origin = InventoryPresentationState.ObjectOrigin(selected);
        var text =
            "<style=FieldLabel>"
            + ScenePatcherUi.Literal(origin.Label)
            + "</style> "
            + ScenePatcherUi.Literal(origin.Value);
        var listed = withCategory ? ListedCategory() : null;
        if (listed == null)
        {
            ScenePatcherUi.Line(builder, text, origin.Label, origin.Value, ScenePatcherUi.LineHeight);
            return;
        }
        ScenePatcherUi.Line(
            builder,
            text + "   <style=FieldLabel>Category</style> " + ScenePatcherUi.Literal(listed),
            "Category",
            listed + "\n" + CategoryTip,
            ScenePatcherUi.LineHeight
        );
    }

    string? ListedCategory() => OutlinerGrouping.ListedLine(Inspected.Inventory?.Entries, Inspected.Selected);

    const string CategoryTip = "The category and kind of this object's outliner row.";

    void DrawCategory(UIPanelBuilder builder)
    {
        var listed = ListedCategory();
        if (listed != null)
            ScenePatcherUi.Line(
                builder,
                "<style=FieldLabel>Category</style> " + ScenePatcherUi.Literal(listed),
                "Category",
                listed + "\n" + CategoryTip,
                ScenePatcherUi.LineHeight
            );
    }

    void DrawTeleportName(UIPanelBuilder builder)
    {
        if (Inspected.Selected is not { } selected)
            return;
        var identity = selected.Identity;
        var teleportName = TeleportNameField.Value(selected);
        if (
            teleportNameFor == null
            || !TargetIdentity.SameObject(teleportNameFor, identity)
            || teleportNameEntry == teleportNameShown
            || teleportNameEntry?.Trim() == teleportName
        )
            teleportNameEntry = teleportName;
        teleportNameFor = identity;
        teleportNameShown = teleportName;
        var block = Inspected.ModObject == false ? TeleportNameField.OtherMod : Save.EditBlock;
        ScenePatcherUi.FieldLabel(builder, TeleportNameField.Label);
        builder.HStack(row =>
        {
            if (block != null)
                ScenePatcherUi
                    .Line(row, ScenePatcherUi.Literal(teleportName), TeleportNameField.Label, block, 30)
                    .FlexibleWidth();
            else
            {
                var input = row.AddInputField(teleportNameEntry ?? "", value => teleportNameEntry = value);
                var field = input.GetComponent<TMP_InputField>();
                ScenePatcherUi.FreeText(field);
                field.onValueChanged.AddListener(value => teleportNameEntry = value);
                input.Tooltip(TeleportNameField.Label, TeleportNameField.Tip);
                input.FlexibleWidth();
            }
            var set = ui.Button(row, TeleportNameField.SetLabel, () =>
            {
                var entered = teleportNameEntry;
                if (TeleportNameField.Refusal(entered) is { } refusal)
                {
                    feedback.Refuse(TeleportNamePlace, SetTeleportNameAction, refusal);
                    return;
                }
                act.Edit(TeleportNamePlace, SetTeleportNameAction, SessionEdits.SetTeleportName(identity, entered));
            });
            ScenePatcherUi.FitButton(set, TeleportNameField.SetLabel);
            set.Inactive(block != null)
                .Tooltip(TeleportNameField.SetLabel, EditReasons.Tooltip(TeleportNameField.SetTip, block));
        });
        if (TeleportNameField.Note(selected) is string note)
            ScenePatcherUi.PlainLabel(builder, note);
    }

    internal (string? PartOf, string? GroupPath) PartLine()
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

    void DrawObject(UIPanelBuilder builder)
    {
        if (Inspected.Selected is not { } selected)
            return;
        DrawOrigin(builder);
        DrawCategory(builder);
        var (partOf, groupPath) = PartLine();
        if (partOf != null)
        {
            var partLine = ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(partOf));
            if (!String.IsNullOrEmpty(groupPath))
                partLine.Tooltip("Group", groupPath);
            ScenePatcherUi.HRow(builder, row => ui.ActButton(row, SelectGroupAct()), spacer: true);
        }
        if (selected.LabeledInspectionOnly is { } inspectionOnly)
        {
            ScenePatcherUi.Section(builder, "Inspection only");
            ScenePatcherUi.PlainLabel(builder, inspectionOnly);
        }
        ScenePatcherUi.Section(builder, "Detected problems");
        if (Stale)
            builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, InventoryPresentationState.StaleProblems));
        var problems = ProblemsOf(selected);
        if (
            problems.Count == 0
            && ReplacementMarkerIdState.OffersDuplicateRepair(selected.Identity.Structure, selected.DuplicateMarkerId)
        )
            ScenePatcherUi.PlainLabel(builder, ReplacementMarkerIdState.NoDetectedProblems(true));
        else if (problems.Count == 0)
            ScenePatcherUi.Line(builder, ReplacementMarkerIdState.NoDetectedProblems(false), null, null);
        var repaired = problems.Count != 0 ? markerIdPanel.RepairedMarkerId() : null;
        foreach (var problem in problems)
            builder.AddLabel(
                ScenePatcherUi.Tint(
                    ScenePatcherUi.Red,
                    ReplacementMarkerIdState.ProblemText(problem, repaired, selected.MarkerLocation?.Segment)
                )
            );
        if (problems.Count != 0)
            guidedPanel.DrawProblemTasks(builder);
        markerIdPanel.DrawDuplicateIdTasks(builder);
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
        if (TeleportNameField.Shows(selected))
            DrawTeleportName(builder);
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
        ScenePatcherUi.Section(builder, "State");
        if (HoldWarning is string warning)
            builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, warning));
        ScenePatcherUi.Field(builder, "Enabled", EnabledText(selected)).Tooltip("Enabled", EnabledTip);
        if (FollowsGroup)
        {
            var (enabled, toggleBlock, clearBlock) = ActivityActs(selected);
            ScenePatcherUi.Field(
                builder,
                "Track group",
                ObjectOperations.TrackGroup(
                    Inspected.HoldsInactive && !enabled,
                    enabled && toggleBlock == null,
                    clearBlock == null,
                    enabled ? null : Inspected.KeptInactiveBy?.DisplayName
                )
            );
        }
        ScenePatcherUi.FieldLabel(builder, "Supported edits");
        foreach (var line in SupportedEdits.Lines(InspectedEdits()))
            ScenePatcherUi.PlainLabel(builder, line);
        if (ObjectOperations.RefusedEquipment(selected.FamilyId, selected.Refusal))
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
        if (selected.FamilyId == FamilyId.StarterPlacement)
            DrawUsedBy(builder, selected);
        ScenePatcherUi.Section(builder, "Identity");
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

    static OutlinerGrouping.CrossingHolder? CrossingOf(SceneInventory? inventory, SceneObservation? selected) =>
        OutlinerGrouping.GroupPathOf(inventory?.Entries, selected) != null || SeparateFromGroup(inventory, selected)
            ? null
            : OutlinerGrouping.CrossingOf(inventory?.Entries, selected);

    static bool SeparateFromGroup(SceneInventory? inventory, SceneObservation? selected) =>
        selected?.SeparatePart == true && OutlinerGrouping.ShowsSeparateGroup(inventory?.Entries, selected);

    OutlinerGrouping.CrossingHolder? CrossingOfSelected() => CrossingOf(Inspected.Inventory, Inspected.Selected);

    internal bool SelectedHasGroup =>
        OutlinerGrouping.GroupPathOf(Inspected.Inventory?.Entries, Inspected.Selected) != null
        || SeparateFromGroup(Inspected.Inventory, Inspected.Selected)
        || CrossingOfSelected() != null;

    internal UiAct SelectGroupAct()
    {
        if (CrossingOfSelected() != null)
            return ScenePatcherUi.Slot("Select group", InventoryPresentationState.SelectGroupTip, null, () =>
            {
                var crossing = CrossingOf(act.Inventory(), act.Selected());
                if (crossing?.Row != null)
                    InspectHolder(crossing.Row);
                else if (crossing?.Node is { } node)
                    outlinerPanel.SelectCrossingNode(crossing.NodeKey, node);
            });
        return ScenePatcherUi.Slot(
            "Select group",
            InventoryPresentationState.SelectGroupTip,
            InventoryPresentationState.SelectableGroupOf(Inspected.Inventory, Inspected.Selected) == null
                ? "this part's group isn't in the outliner. " + WindowGuidance.ClickRefresh
                : null,
            () => InspectHolder(InventoryPresentationState.SelectableGroupOf(act.Inventory(), act.Selected()))
        );
    }

    void InspectHolder(SceneObservation? entry)
    {
        if (!InventoryPresentationState.CanSelect(act.Inventory(), entry))
            return;
        crossingPanel.LeaveCircuitEditor(() => act.Select(entry));
    }

    internal const string EnabledTip =
        "Whether this object itself is enabled. An enabled object is still inactive in the scene while a parent is inactive or the game switches it off.";

    internal static string EnabledText(SceneObservation selected)
    {
        var own = LiveSceneReads.OwnActivity(selected);
        var switchedOff = LiveSceneReads.SwitchedOffByProgression(selected);
        return own
            ? (
                switchedOff ? GameSwitchActivity.SwitchedOffByGame
                : selected.Active ? "Yes"
                : "Yes (a parent is inactive)"
            )
            : "No";
    }

    object? sharedOf;
    int sharedFrame = -100;
    Refusal? shared;

    Refusal? SharedTarget(SceneObservation selected)
    {
        if (ReferenceEquals(sharedOf, selected) && Time.frameCount < sharedFrame + 30)
            return shared;
        sharedOf = selected;
        sharedFrame = Time.frameCount;
        try
        {
            var count = Inspected.Matching;
            shared =
                count > 1
                    ? new Refusal(
                        RefusalCode.SharedPath,
                        PatchEngine.InspectedShared(selected.Identity, count).TrimEnd('.')
                    )
                    : null;
        }
        catch
        {
            shared = null;
        }
        return shared;
    }

    internal IReadOnlyList<SupportedEdits.Edit> InspectedEdits()
    {
        var selected = Inspected.Selected;
        if (selected == null)
            return Array.Empty<SupportedEdits.Edit>();
        var target = selected.Handle as GameObject;
        var live = new SupportedEdits.Live
        {
            Present = selected.Handle is GameObject presentTarget && presentTarget != null,
            Enabled = LiveSceneReads.OwnActivity(selected),
            HoldsConstructionSegments = Inspected.HoldsConstructionSegments,
            Starters = LiveSceneReads.Starters,
            DuplicateReason = DuplicatePanel.RuleRefusal(selected),
        };
        if (Inspected.Editable && target != null)
        {
            live.SharedTarget = SharedTarget(selected);
            live.ActivitySwitched =
                selected.GroupPath != null || selected.FamilyId.IsSceneObjectGroup()
                    ? LiveSceneReads.ActivityProblem(selected)
                : selected.Identity.Structure == ExistingEquipmentScene.MastStructure
                || selected.Identity.Structure == ExistingEquipmentScene.BellStructure
                    ? Inspected.ActivityRefusal
                : null;
            live.DisableProblem = LiveSceneReads.DisableProblem(selected);
        }
        if (
            target != null
            && (
                ObjectOperations.EditsCoverage(selected.Identity)
                    ? !Inspected.MovesCrossingSetup
                    : selected.Identity.Structure == CrossingObjectScene.Structure && !Inspected.MovesCrossing
            )
        )
            live.WholeMoveReason = new Refusal(RefusalCode.GameBuild);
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

    string? Unavailable(EditKind edit) => SupportedEdits.Find(InspectedEdits(), edit)?.Reason;

    internal string? EditUnavailable(EditKind edit)
    {
        Fresh();
        return Unavailable(edit);
    }

    internal void DrawPlacement(UIPanelBuilder builder)
    {
        if (IsPad)
        {
            ScenePatcherUi.PlainLabel(
                builder,
                "The track binding places this pad. Use the Connections tab to move it along the track."
            );
            return;
        }
        if (Inspected.Selected is not { } selected)
            return;
        var edits = InspectedEdits();
        var moveBlock = SupportedEdits.Find(edits, EditKind.Move)?.Reason;
        if (moveBlock != null)
            placementMode = SupportedEdits.NumericMode;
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
        string Caption(int group) =>
            group == 0 ? EnteredEditValues.PositionCaption(groupCenter) : EnteredEditValues.PlacementGroups[group];
        string ValueTip(int group) =>
            group != 0 ? "Rotation in degrees"
            : groupCenter ? EnteredEditValues.GroupCenterTip
            : "Map coordinates";
        void PlacementRows(string? block, Func<int, string?> tip, TMP_Text?[]? live = null, bool spaceFirst = false)
        {
            for (var group = 0; group < 2; group++)
            {
                if (group != 0 || spaceFirst)
                    builder.Spacer(6f);
                var row = ui.ValueRow(
                    builder,
                    Caption(group),
                    EnteredEditValues.PlacementUnits[group],
                    EnteredEditValues.AxisColumns,
                    editFields.Placement,
                    group * 3,
                    block,
                    tip(group),
                    column => true
                );
                if (live != null)
                    live[group] = row;
                if (group == 0)
                    ScenePatcherUi.StarterPositionNote(builder, IsStarter);
            }
        }
        var refusal = SupportedEdits.WholeMoveRefusal(selected);
        if (refusal != null)
        {
            ScenePatcherUi.PlainLabel(builder, refusal);
            PlacementRows(moveBlock, _ => null, spaceFirst: true);
            return;
        }
        var tips = new[]
        {
            "Enter a position in map coordinates and a rotation in degrees.",
            "Drag the native map editor's Move or Rotate gizmo in the world.",
            "Move the object once onto a chosen track or endpoint.",
            "Keep the object's placement relative to a chosen track or endpoint.",
        };
        builder.AddSegmentedControlCompact(
            segments =>
            {
                foreach (var i in SupportedEdits.PlacementModes(selected))
                {
                    var modeBlock = SupportedEdits.ModeBlock(
                        edits,
                        i,
                        !ObjectOperations.RefusedEquipment(selected.FamilyId, selected.Refusal)
                    );
                    segments
                        .AddSegment(
                            PlacementModes[i],
                            placementMode == i,
                            ui.LivePresentation.Action(() =>
                            {
                                if (modeBlock == null)
                                    act.ChangePlacementMode(i);
                            })
                        )
                        .Inactive(modeBlock != null)
                        .Tooltip(
                            PlacementModes[i],
                            SupportedEdits.ModeTip(i, tips[i], modeBlock, moveBlock ?? Save.EditBlock)
                        );
                }
            },
            true
        );
        var block = moveBlock ?? Save.EditBlock;
        if (placementMode == SupportedEdits.NumericMode)
            PlacementRows(block, ValueTip);
        else if (placementMode == SupportedEdits.GizmoMode)
        {
            builder.AddSegmentedControlCompact(
                tools =>
                {
                    foreach (
                        var tool in new[]
                        {
                            global::UI.Gizmos.TransformGizmoMode.Move,
                            global::UI.Gizmos.TransformGizmoMode.Rotate,
                        }
                    )
                    {
                        var chosen = tool;
                        var name = tool == global::UI.Gizmos.TransformGizmoMode.Move ? "Move" : "Rotate";
                        var toolBlock = ChoiceBlock;
                        tools
                            .AddSegment(
                                name,
                                gizmoTool == tool,
                                ui.LivePresentation.Action(() =>
                                {
                                    if (toolBlock != null || !act.SetGizmoTool(chosen))
                                        return;
                                    gizmoTool = chosen;
                                })
                            )
                            .Inactive(toolBlock != null)
                            .Tooltip(
                                name,
                                EditReasons.Tooltip(
                                    tool == global::UI.Gizmos.TransformGizmoMode.Move
                                        ? "Drag the native map editor's Move gizmo in the world."
                                        : "Drag the native map editor's Rotate gizmo in the world.",
                                    toolBlock
                                )
                            );
                    }
                },
                true
            );
            PlacementRows(
                "The current placement updates as you drag the gizmo.",
                _ => null,
                gizmoPlacement = new TMP_Text?[2]
            );
            ScenePatcherUi.WrappedLine(
                builder,
                "<style=Footnote>"
                    + ScenePatcherUi.Literal(
                        block ?? ChoiceBlock ?? (World.GizmoState ?? "The gizmo appears on the object in the world.")
                    )
                    + "</style>"
            );
        }
        else if (placementMode == SupportedEdits.SnapMode)
        {
            var offered = World.ChoosingSnap && World.Pending is { } offer ? act.Find(offer.Candidate) : null;
            ScenePatcherUi.Field(
                builder,
                "Target",
                World.PreparedSnap != null
                        ? ReferenceReadout.Selection(World.PreparedSnap.Identity, ReferenceStatus.Observed)
                    : offered != null
                        ? "Candidate: " + ReferenceReadout.Selection(offered.Choice.Identity, ReferenceStatus.Observed)
                    : "None"
            );
            ScenePatcherUi.Field(
                builder,
                "Position",
                World.PreparedSnap == null
                    ? "None"
                    : EnteredEditValues.PositionLine(World.PreparedSnap.Placement.Position)
            );
            ScenePatcherUi.StarterPositionNote(builder, IsStarter);
            ScenePatcherUi.WrappedLine(
                builder,
                "<style=Footnote>"
                    + (
                        World.PreparedSnap != null ? "Click Apply to move the object to this position."
                        : offered != null
                            ? "Click Confirm to select this candidate, then click Apply to move the object."
                        : World.ChoosingSnap ? "Select a track or endpoint in the world."
                        : "Click Track or Node, then select a track or endpoint in the world. Click Confirm, then click Apply."
                    )
                    + "</style>"
            );
        }
        else
        {
            FollowingPlacement? following = null;
            if (block == null && World.FollowsTracks)
                following = Inspected.Following;
            var picked = FollowTarget();
            if (following != null)
            {
                ScenePatcherUi.Field(
                    builder,
                    "Following",
                    ScenePatcherUi.Breakable(
                        ReferenceReadout.FollowAnchor(following.Anchor, InspectorActions.FollowStatus(following.Anchor))
                    )
                );
                ScenePatcherUi
                    .Field(builder, "Offset", EnteredEditValues.PositionLine(following.Offset))
                    .Tooltip(
                        "Offset",
                        "The distance from the track or endpoint that the object follows. The axes turn with the track: X is sideways, Y is up, and Z is along the track."
                    );
            }
            if (picked != null)
                ScenePatcherUi.Field(
                    builder,
                    "Picked",
                    ScenePatcherUi.Breakable(ReferenceReadout.Selection(picked.Identity, ReferenceStatus.Observed))
                );
            if (following == null && picked == null)
                ScenePatcherUi.Field(builder, "Following", "Nothing");
            ScenePatcherUi.WrappedLine(
                builder,
                "<style=Footnote>"
                    + (
                        picked != null
                            ? "Click Start to keep the object's placement relative to the selected track or endpoint."
                        : following != null
                            ? "Click Stop to end following, or click Track or Node to follow a different track or endpoint."
                        : "Click Track or Node, then select a track or endpoint in the world. Click Confirm, then click Start."
                    )
                    + "</style>"
            );
        }
    }

    ConfirmedSelection? ConfirmedForInspected => World.ConfirmedForInspected;

    ConfirmedSelection? FollowTarget()
    {
        var confirmed = World.Confirmed;
        return
            confirmed != null
            && Inspected.Selected != null
            && confirmed.Identity.Kind != SelectionKind.SceneObject
            && (
                confirmed.Source == null
                || confirmed.Source.Equals(SelectionIdentity.SceneObject(Inspected.Selected.Identity))
            )
            ? confirmed
            : null;
    }

    internal void DrawCrossingBell(UIPanelBuilder builder)
    {
        ScenePatcherUi.Section(builder, BellSound);
        if (Inspected.Selected?.Identity is not { } identity)
            return;
        var block = Save.EditBlock;
        string? current = null;
        IReadOnlyList<CrossingBellOption> options = Array.Empty<CrossingBellOption>();
        if (Save.Attached)
        {
            (current, var problem) = Inspected.Bell;
            block = block ?? EditReasons.Short(problem);
            if (current != null)
            {
                try
                {
                    options = Inspected.BellOptions;
                }
                catch (Exception e)
                {
                    block = block
                        ?? EditReasons.Message(Refusal.CodeOf(e), PatcherLog.Reason(e, useBaseException: true));
                }
            }
        }
        if (options.Count == 0)
            block = block ?? EditReasons.GameBuild;
        var names = options.ToLookup(option => option.Name, StringComparer.OrdinalIgnoreCase);
        var labels = options.Select(option => BellOptionLabel(option, names[option.Name].Count() > 1)).ToList();
        var currentIndex = options.ToList().FindIndex(option => option.Identifier == current);
        var recorded = current == CrossingBellChoice.Default ? Inspected.RecordedBell : null;
        if (recorded != null && recorded != current)
        {
            currentIndex = labels.Count;
            labels.Add("Default (saved sound unavailable)");
        }
        else if (currentIndex < 0)
        {
            currentIndex = labels.Count;
            labels.Add(
                current == CrossingBellChoice.None ? "None"
                : current == CrossingBellChoice.Default ? "Default"
                : current ?? "Unavailable"
            );
        }
        ui.Dropdown(builder, labels, currentIndex, BellSound, BellSoundTip, block, index =>
        {
            if (index < options.Count)
                act.Edit(
                    BellSoundPlace,
                    SupportedEdits.NameOf(EditKind.BellSound),
                    SessionEdits.SetCrossingBell(identity, options[index].Identifier)
                );
        });
    }

    static string BellOptionLabel(CrossingBellOption option, bool sharedName) =>
        sharedName && option.Identifier != CrossingBellChoice.None && option.Identifier != CrossingBellChoice.Default
            ? option.Name + " (" + option.Identifier + ")"
            : option.Name;

    string NoBinding() => Unavailable(EditKind.Binding) ?? ObjectOperations.NoTrackBinding;

    internal string BindingUnavailable()
    {
        Fresh();
        return NoBinding();
    }

    internal bool HoldsBinding => Inspected.Selected is { } selected && SupportedEdits.HoldsBinding(selected.FamilyId);
    internal string? CoveragePickBlock =>
        ChoiceBlock ?? Save.EditBlock ?? (World.SelectionAvailable ? null : "World selection is unavailable.");

    void DrawConnections(UIPanelBuilder builder)
    {
        if (Inspected.Selected is not { } selected)
            return;
        if (IsStarter)
        {
            DrawStarterLocation(builder, selected);
            return;
        }
        if (Inspected.HoldsConstructionSegments)
        {
            DrawConstructionSegments(builder, selected);
            return;
        }
        if (ObjectOperations.EditsCoverage(selected.Identity))
        {
            crossingPanel.Draw(builder, selected);
            return;
        }
        var pad = selected.Identity.Structure == CrossingPadScene.Structure;
        var marker =
            pad
            || selected.Identity.Structure == TrackMarkerScene.Structure
            || selected.Identity.Structure == MilepostScene.Structure;
        var block = marker ? Save.EditBlock : NoBinding();
        if (HoldsBinding)
        {
            ScenePatcherUi.Section(builder, "Replacement targets");
            ReplacementRow(builder);
            ScenePatcherUi.Section(builder, pad ? "Crossing pad binding" : "Track binding");
            var locationTip = pad
                ? "Click Set to rebuild the visible pad at the entered track location. The scene object's position stays the same. Enter a or b in End. Enter the distance from that end in meters. The patcher saves the distance from End A. You can also drag the gizmo to move the pad along the segment."
                : "The track location stored on the marker. Enter a or b in End. Changing the binding leaves the object in place.";
            ui.ValueRow(
                builder,
                "Track location",
                "m",
                EnteredEditValues.TrackLocationColumns,
                editFields.Binding,
                0,
                block,
                locationTip,
                column => column == 2,
                pad ? SegmentLengthLabel : null
            );
            if (pad)
                padEndNote = ScenePatcherUi
                    .Line(builder, PadEndNoteMarkup(), null, null)
                    .GetComponentInChildren<TMP_Text>(true);
            if (pad && padBinding.Shown)
                ScenePatcherUi.WrappedLine(
                    builder,
                    "<style=Footnote>" + ScenePatcherUi.Literal(PadBindingWindow.PadGizmoState(false)) + "</style>"
                );
            ui.DrawBindingProposal(builder, editFields.Binding, block);
            ui.CurrentMarkerBinding(builder, pad ? "Track binding" : null);
        }
        if (pad)
            DrawPadLength(builder);
        if (marker)
            markerIdPanel.Draw(builder, selected);
        DrawMilestoneLink(builder, selected);
        ui.ObservedBindings(
            builder,
            selected.ConnectionReferences,
            selected.OtherBindings,
            showNoneIfEmpty: true,
            beforeReferences: !HoldsBinding && selected.MarkerId != null
                ? (Action)(() => ui.CurrentMarkerBinding(builder, "Track binding"))
                : null,
            interactive: selected.Interactive
        );
    }

    internal void DrawMilestoneLink(UIPanelBuilder builder, SceneObservation selected)
    {
        if (Unavailable(EditKind.MilestoneLink) == null)
            ShownLink = milestoneLinkPanel.Draw(builder, selected, ChoiceBlock ?? Save.EditBlock, CoveragePickBlock);
    }

    void DrawPadLength(UIPanelBuilder builder)
    {
        if (Inspected.Selected?.Identity is not { } identity)
            return;
        var block = Save.EditBlock ?? Unavailable(EditKind.PadLength);
        var canClear = false;
        if (block == null)
            canClear = Inspected.HasPadLength;
        ui.ValueRow(
            builder,
            PadLengthPlace.Name,
            "m",
            LengthColumn,
            editFields.PadLength,
            0,
            block,
            "The total length of the pad along the track. Changing it rebuilds the pad at its track location.",
            _ => true,
            fieldWidth: 88,
            valueActions: new[]
            {
                ScenePatcherUi.Slot("Set length", "Rebuild the pad with this length.", block, () =>
                    SetPadLength(identity)
                ),
                ScenePatcherUi.Slot(
                    "Clear length",
                    "Restore the pad's length without this mod's setting.",
                    block ?? (canClear ? null : "This mod doesn't set a length for this pad."),
                    () =>
                        act.Edit(
                            PadLengthPlace,
                            "Clear pad length",
                            SessionEdits.SetPadLength(identity, null),
                            submitted: editFields.PadLength
                        )
                ),
            }
        );
    }

    void SetPadLength(TargetIdentity identity)
    {
        if (
            !EnteredEditValues.Entered(editFields.PadLength[0], act.Selected()?.PadLength ?? Double.NaN, out var length)
        )
        {
            feedback.Refuse(PadLengthPlace, "Set pad length", WindowGuidance.EnterPadLength);
            return;
        }
        act.Edit(
            PadLengthPlace,
            "Set pad length",
            SessionEdits.SetPadLength(identity, length),
            submitted: editFields.PadLength
        );
    }

    internal UiAct[] ReplacementActs()
    {
        if (Inspected.Selected is not { } selected)
            return Array.Empty<UiAct>();
        var busy = Save.EditBlock ?? (World.SelectionAvailable ? ChoiceBlock : "World selection is unavailable.");
        if (IsStarter)
            return new[]
            {
                ScenePatcherUi.Slot(
                    "Segment",
                    "Click the track where the front of the car cut belongs and confirm the segment. The fields show the segment and the distance from End A to the point you clicked.",
                    busy,
                    () => act.BeginSelection(SelectionKind.TrackSegment, selected),
                    "Place on a segment"
                ),
            };
        if (Inspected.HoldsConstructionSegments)
            return new[]
            {
                ScenePatcherUi.Slot(
                    "Segment",
                    "Select a track segment in the world and click Confirm. Click Picked to add it to the construction segments that control which bridge parts the game shows.",
                    busy,
                    () =>
                        act.BeginSelection(
                            SelectionKind.TrackSegment,
                            selected,
                            trackPurpose: TrackPickPurpose.ConstructionBinding
                        ),
                    "Replacement segment"
                ),
            };
        var marker =
            selected.Identity.Structure == CrossingPadScene.Structure
            || selected.Identity.Structure == TrackMarkerScene.Structure
            || selected.Identity.Structure == MilepostScene.Structure;
        var reason =
            !marker
                ? (
                    HoldsBinding
                        ? NoBinding()
                        : "This object doesn't take a track binding. Replacement targets are only for crossing pads, track markers, and mileposts."
                )
            : !World.SelectionAvailable ? "World selection is unavailable."
            : ChoiceBlock;
        var pad = selected.Identity.Structure == CrossingPadScene.Structure;
        return new[]
        {
            pad
                ? default(UiAct)
                : ScenePatcherUi.Slot(
                    "Object",
                    "Select a replacement object in the world and click Confirm.",
                    reason,
                    () => act.BeginSelection(SelectionKind.SceneObject, selected),
                    "Replacement object"
                ),
            ScenePatcherUi.Slot(
                "Segment",
                "Select a track segment in the world and click Confirm.",
                reason,
                () =>
                    act.BeginSelection(
                        SelectionKind.TrackSegment,
                        selected,
                        trackPurpose: marker ? TrackPickPurpose.MarkerBinding : TrackPickPurpose.Other
                    ),
                "Replacement segment"
            ),
            ScenePatcherUi.Slot(
                "Node",
                "Select a track node in the world and click Confirm.",
                reason,
                () => act.BeginSelection(SelectionKind.TrackNode, selected),
                "Replacement node"
            ),
        }
            .Where(act => act.Label != null)
            .ToArray();
    }

    void ReplacementRow(UIPanelBuilder builder) => ui.ActionRow(builder, ReplacementActs(), null);

    void DrawConstructionSegments(UIPanelBuilder builder, SceneObservation selected)
    {
        var block = Save.EditBlock;
        ScenePatcherUi.Section(builder, "Replacement targets");
        ReplacementRow(builder);
        ScenePatcherUi.Section(builder, "Construction segments");
        ScenePatcherUi.PlainLabel(builder, ConstructionSegmentEditing.ConstructionSegmentsEffect);
        ui.ValueRow(
            builder,
            "Segments",
            null,
            IdsColumn,
            editFields.Segments,
            0,
            block,
            "The game uses these segments' construction state to show or hide bridge parts. Enter segment IDs separated by commas and click Set. The bridge stays in place.",
            column => false
        );
        DrawMilestoneLink(builder, selected);
        ui.ObservedBindings(
            builder,
            selected.ConnectionReferences,
            selected.MarkerBindings.Concat(selected.OtherBindings),
            showNoneIfEmpty: true,
            interactive: selected.Interactive
        );
    }

    void ApplySegments()
    {
        if (act.Selected()?.Identity is not { } identity)
            return;
        var ids = ConstructionSegmentEditing.SegmentIds(editFields.Segments[0]);
        if (ids.Count == 0)
        {
            feedback.Refuse(
                PatcherBehaviour.SegmentsPlace,
                "Construction segments",
                "the segment ID list is empty. Enter at least one segment ID."
            );
            return;
        }
        act.Edit(
            PatcherBehaviour.SegmentsPlace,
            "Construction segments",
            SessionEdits.SetConstructionSegments(identity, ids),
            true,
            submitted: editFields.Segments
        );
    }

    void EditTarget(
        TargetIdentity? identity,
        FeedbackPlace place,
        string action,
        Func<TargetIdentity, SessionEdit> change,
        bool consumes = false,
        bool guarded = true,
        PlacementEffect effect = PlacementEffect.None
    )
    {
        if (identity != null)
            act.Edit(place, action, change(identity), consumes, guarded, effect: effect);
    }

    void DrawStarterLocation(UIPanelBuilder builder, SceneObservation selected)
    {
        var block = Save.EditBlock;
        ScenePatcherUi.Section(builder, "Place on the track");
        ReplacementRow(builder);
        ScenePatcherUi.Section(builder, "Track location");
        ui.ValueRow(
            builder,
            "Track location",
            "m",
            EnteredEditValues.TrackLocationColumns,
            editFields.Binding,
            0,
            block,
            "The front of the car cut starts at this track location. The cut extends toward the end you enter (a or b). When you click Set, the patcher uses the game's placement rule to check this cut with the setup's other cuts.",
            column => column == 2
        );
        ui.DrawBindingProposal(builder, editFields.Binding, block);
        ui.CurrentMarkerBinding(builder, "Current track location");
        foreach (var reference in selected.ConnectionReferences)
            ui.ReferenceField(builder, reference);
        markerIdPanel.Draw(builder, selected);
        ScenePatcherUi.Section(builder, "Starting cars");
        var wreckBlock = Unavailable(EditKind.Wreck) ?? block;
        var identity = selected.Identity;
        var wreckRow = builder
            .HStack(row =>
            {
                row.AddToggle(
                    () => act.Wreck() == true,
                    value =>
                        act.Edit(
                            PatcherBehaviour.WreckPlace,
                            StarterPlacements.WreckAction(value),
                            SessionEdits.SetStarterWreck(identity, value)
                        ),
                    wreckBlock == null
                );
                row.AddLabel("Start derailed");
            })
            .Height(ScenePatcherUi.RowHeight);
        if (wreckBlock != null)
            foreach (var text in wreckRow.GetComponentsInChildren<TMP_Text>(true))
                text.alpha = InactiveStyle.Alpha;
        wreckRow.Tooltip(
            "Start derailed",
            EditReasons.Tooltip(
                "Start this car cut derailed. To remove the mod's value, choose the setting the car cut has without this mod.",
                wreckBlock
            )
        );
        DrawMilestoneLink(builder, selected);
        DrawUsedBy(builder, selected);
    }

    static void DrawUsedBy(UIPanelBuilder builder, SceneObservation selected)
    {
        ScenePatcherUi.Section(builder, "Used by");
        if (selected.SetupReaders.Count == 0)
            ScenePatcherUi.Line(builder, "No active setup", null, null);
        foreach (var reader in selected.SetupReaders)
            ScenePatcherUi.PlainLabel(builder, reader.Description);
    }

    void DrawChanges(UIPanelBuilder builder)
    {
        if (Inspected.Selected is not { } selected)
            return;
        ScenePatcherUi.Section(builder, "This mod");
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
        if (!HasTerrain)
            return;
        ScenePatcherUi.Section(builder, "Terrain");
        var text = TerrainLine(selected, out var failed);
        if (failed)
            builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, text));
        else
            ScenePatcherUi.PlainLabel(builder, text);
    }

    internal IReadOnlyList<string> ChangeLines(SceneObservation? selected) => Inspected.ChangeLines(selected);

    internal string TerrainLine(SceneObservation selected, out bool failed)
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

    internal bool HasTerrain =>
        Inspected.Selected != null
        && (Inspected.Selected.Identity.Structure == LocationSigns.Structure || Inspected.Selected.GroundMask != null);

    internal void ShowLiveGizmoDrag(bool dragging)
    {
        if (gizmoDragMessage != null && gizmoDragMessage.activeSelf != dragging)
            gizmoDragMessage.SetActive(dragging);
        var padDragging = padBinding.Dragging;
        if (padDragMessage != null && padDragMessage.activeSelf != padDragging)
            padDragMessage.SetActive(padDragging);
    }

    internal void ShowLivePlacement()
    {
        if (gizmoPlacement == null || act.Selected() is not { } selected || placementMode != SupportedEdits.GizmoMode)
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
            else if (selected.Position.Count == 3 && selected.Rotation.Count == 4)
                values = act.CurrentPlacement();
        }
        catch { }
        if (values == null)
            return;
        for (var i = 0; i < gizmoPlacement.Length && i < 2; i++)
        {
            var text = EnteredEditValues.RunningLine(
                EnteredEditValues.Axes,
                values.Skip(i * 3).Take(3).ToArray(),
                EnteredEditValues.PlacementUnits[i]
            );
            var label = gizmoPlacement[i];
            if (label != null && label.text != text)
                label.text = text;
        }
    }

    void SegmentLengthLabel(UIPanelBuilder row)
    {
        var label = row.AddLabel(SegmentLengthMarkup(), text =>
            text.verticalAlignment = VerticalAlignmentOptions.Bottom
        );
        label.Tooltip("Segment length", PadBindingWindow.SegmentLengthTip);
        segmentLengthText = label.GetComponentInChildren<TMP_Text>(true);
        ui.AddTyped(ShowSegmentLength);
    }

    string SegmentLengthMarkup() =>
        "<style=FieldLabel>" + ScenePatcherUi.Literal(padBinding.SegmentLengthNow() ?? "") + "</style>";

    string PadEndNoteMarkup() => "<style=Footnote>" + ScenePatcherUi.Literal(padBinding.PadEndNoteNow()) + "</style>";

    internal bool FieldEdited => bindingInputs.Any(input => input != null && input.isFocused);

    internal void BindInput(int index, TMP_InputField field)
    {
        if (index >= 0 && index < bindingInputs.Length)
            bindingInputs[index] = field;
    }

    internal void ShowBindingFields()
    {
        for (var i = 0; i < bindingInputs.Length; i++)
        {
            var input = bindingInputs[i];
            if (input != null && input.text != editFields.Binding[i])
                input.SetTextWithoutNotify(editFields.Binding[i]);
        }
        ShowSegmentLength();
    }

    void ShowSegmentLength()
    {
        if (padEndNote != null)
        {
            var note = PadEndNoteMarkup();
            if (padEndNote.text != note)
                padEndNote.text = note;
        }
        if (segmentLengthText == null)
            return;
        var text = SegmentLengthMarkup();
        if (segmentLengthText.text != text)
            segmentLengthText.text = text;
    }

    void DrawFooter(UIPanelBuilder builder)
    {
        DrawMessages(
            builder,
            filePanel.Locked ? ScenePatcherUi.FilePanelMessageHeight : ScenePatcherUi.InspectorMessageHeight
        );
        var choosing = filePanel.Locked || duplicatePanel.Open || World.Pending != null;
        if (milestonesPanel.Open && !choosing)
        {
            milestonesPanel.DrawFooter(builder);
            return;
        }
        ui.ActionRow(
            builder,
            choosing ? FooterActs()
                : guidedPanel.Enabled ? guidedPanel.Acts()
                : FooterActs(),
            Save.WindowLock.Reason
        );
    }

    internal LayoutElement DrawMessages(UIPanelBuilder builder, float messageHeight)
    {
        builder.AddHRule();
        crossingPanel.WithdrawStalePreview();
        var pending = World.Pending;
        string? source = null,
            state = "";
        if (pending == null)
            candidateDetails = false;
        var version = Save.FileVersion;
        var confirmation = World.Confirmed;
        var confirmedForInspected =
            Inspected.Selected != null
            && confirmation?.Source != null
            && confirmation.Source.Equals(SelectionIdentity.SceneObject(Inspected.Selected.Identity));
        var primary = feedback.Primary(version, Save.WorkingPlace != null, pending != null, confirmedForInspected);
        if (primary == EditFeedback.PrimaryMessage.Working)
        {
            source = Save.WorkingPlace;
            state = "In progress...";
        }
        else if (primary == EditFeedback.PrimaryMessage.WorldChoice && pending != null && World.SelectionAvailable)
        {
            var candidate = act.Find(pending.Candidate);
            source = "World choice";
            var purpose =
                crossingPanel.Choosing.HasValue ? pending.Purpose
                : World.ChoosingSnap ? "Choose the snap target"
                : pending.Kind == SelectionKind.SceneObject ? "Choose an object"
                : pending.Kind == SelectionKind.TrackSegment ? "Choose a track"
                : "Choose an endpoint";
            var intro = pending.ListOpen
                ? ScenePatcherUi.Tint(ScenePatcherUi.Blue, pending.OfferCountText + " ")
                    + ScenePatcherUi.Literal(pending.OfferListInstruction)
                : ScenePatcherUi.Literal(purpose + " in the world.");
            var paused = pending.InspectOnly
                ? ""
                : ScenePatcherUi.Literal(" Map Editor selection is paused. Click Cancel to resume it.");
            var problem =
                pending.Problem == null || pending.ListOpen
                    ? ""
                    : " " + ScenePatcherUi.ToneMarkup(pending.Problem, pending.ProblemTone);
            var blocker =
                World.InputProblem == null ? "" : " " + ScenePatcherUi.Tint(ScenePatcherUi.Red, World.InputProblem);
            var selectionError = World.SelectionProblem == null ? "" : " " + SelectionProblemMarkup;
            var candidateLine = "";
            if (candidate != null)
            {
                var noun = pending.Kind == SelectionKind.SceneObject ? "Object" : "Candidate";
                var choice = SelectionOffers.ChoiceLine(
                    noun,
                    pending.Number(candidate.Choice),
                    pending.Offers.Count,
                    candidate.Choice.Identity
                );
                var action =
                    World.ChoosingSnap
                        ? (
                            guidedPanel.Enabled
                                ? " Click Confirm to choose this target, then click Next to review the snap."
                                : " Click Confirm to choose this target. Click Apply to move the object."
                        )
                    : pending.InspectOnly ? " Click Confirm to inspect this object."
                    : " Click Confirm to select this target.";
                candidateLine =
                    "\n"
                    + ScenePatcherUi.Tint(ScenePatcherUi.Blue, ScenePatcherUi.Breakable(choice))
                    + ScenePatcherUi.Literal(action);
            }
            var details = "";
            if (candidate != null && candidateDetails)
            {
                if (candidate.Observation != null)
                    details +=
                        "\n"
                        + ScenePatcherUi.Literal(
                            InventoryPresentationState.ShownFamily(
                                candidate.Observation,
                                OutlinerGrouping.StandsAlone(Inspected.Inventory?.Entries, candidate.Observation)
                            ) + (candidate.Observation.Active ? "" : " (inactive)")
                        );
                if (!String.IsNullOrEmpty(candidate.Details))
                    details += "\n" + ScenePatcherUi.Literal(candidate.Details);
            }
            state = intro + paused + problem + blocker + selectionError + candidateLine + details;
        }
        else if (guidedPanel.Enabled && !String.IsNullOrEmpty(guidedPanel.Recovery))
        {
            source = "Guided task";
            state = ScenePatcherUi.Literal(guidedPanel.Recovery);
        }
        else if (primary == EditFeedback.PrimaryMessage.BackupDiagnosis)
        {
            source = ScenePatchFileRecoveryPanel.RecoveryPlace.Name;
            state = ScenePatcherUi.Literal(EditFeedback.BackupNotice(version));
        }
        else if (World.SelectionProblem != null)
        {
            source = World.SelectionProblem?.FromMarkings == true ? null : "World choice";
            state = SelectionProblemMarkup;
        }
        else if (primary == EditFeedback.PrimaryMessage.Reported)
        {
            state = null;
        }
        else if (primary == EditFeedback.PrimaryMessage.ConfirmedChoice && confirmation != null)
        {
            source = "World choice";
            state = ScenePatcherUi.Tint(
                ScenePatcherUi.Green,
                "Confirmed choice: " + ReferenceReadout.Selection(confirmation.Identity, ReferenceStatus.Observed)
            );
        }
        else if (Managed != null)
        {
            state = null;
        }
        else if (!guidedPanel.Enabled && Inspected.Selected != null && Save.FooterEditBlock is string block)
        {
            source = "Editing";
            state = ScenePatcherUi.Tint(ScenePatcherUi.Amber, EditReasons.EditingLine(block));
        }
        else if (
            feedback.Recovery?.Kind != FailureKind.IncompleteCleanup
            && feedback.Recovery?.Kind != FailureKind.Blocked
            && Inspected.CleanupState is string cleanup
        )
        {
            source = "Editing";
            state = ScenePatcherUi.Tint(ScenePatcherUi.Amber, cleanup);
        }
        else if (!guidedPanel.Enabled && HoldWarning is string warning)
        {
            source = PatcherBehaviour.ActivityPlace.Name;
            state = ScenePatcherUi.Tint(ScenePatcherUi.Amber, warning);
        }

        var messages = feedback.Messages;
        var messageArea = ui.LivePresentation.Scroll(
            builder,
            messageHeight,
            lines =>
            {
                gizmoDragMessage = ScenePatcherUi
                    .MessageSlot(
                        lines,
                        PatcherBehaviour.GizmoPlace.Name,
                        ScenePatcherUi.Literal(WorldState.GizmoDragging),
                        false
                    )
                    .gameObject;
                padDragMessage = ScenePatcherUi
                    .MessageSlot(
                        lines,
                        PatcherBehaviour.BindingPlace.Name,
                        ScenePatcherUi.Literal(PadBindingWindow.PadGizmoDragging),
                        false
                    )
                    .gameObject;
                ShowLiveGizmoDrag(World.GizmoActive);
                var firstReport = 0;
                if (state is { Length: > 0 })
                    ScenePatcherUi.MessageSlot(lines, source, state, false);
                else if (messages.Count != 0)
                {
                    ReportSlot(0);
                    firstReport = 1;
                }
                if (World.PreparedSnap != null && guidedPanel.Enabled && guidedPanel.Step == GuidedTaskStep.Values)
                    ScenePatcherUi.MessageSlot(
                        lines,
                        GuidedTaskPanel.GuidedPlace.Name,
                        "Click Next to review the snap.",
                        false
                    );
                for (var i = firstReport; i < messages.Count; i++)
                    ReportSlot(i);
                if (
                    (
                        primary == EditFeedback.PrimaryMessage.ConfirmedChoice
                        || primary == EditFeedback.PrimaryMessage.Reported
                    ) && EditFeedback.HasBackupNotice(version)
                )
                    ScenePatcherUi.MessageSlot(
                        lines,
                        ScenePatchFileRecoveryPanel.RecoveryPlace.Name,
                        ScenePatcherUi.Literal(EditFeedback.BackupNotice(version)),
                        true
                    );
                if (
                    Stale
                    && !filePanel.Locked
                    && messages.All(message => message.RefusalCode != RefusalCode.StaleInventory)
                )
                    ScenePatcherUi.MessageSlot(
                        lines,
                        InventoryPresentationState.StaleWord,
                        ScenePatcherUi.Tint(ScenePatcherUi.Amber, InventoryPresentationState.StaleNotice),
                        false
                    );

                void ReportSlot(int i)
                {
                    var message = messages[i];
                    var older = i > 0;
                    var tone = ScenePatcherUi.ToneColor(message.Tone);
                    var text = EditFeedback.WithoutSource(message.Source.Name, message.Text);
                    var slot = ScenePatcherUi
                        .MessageSlot(
                            lines,
                            message.Source.Name,
                            ScenePatcherUi.PathBreaks(
                                tone == null
                                    ? ScenePatcherUi.Literal(text)
                                    : ScenePatcherUi.Tint(tone + (older ? "80" : ""), text)
                            ),
                            older
                        )
                        .GetComponentInChildren<TMP_Text>(true);
                    ui.AddTyped(() =>
                    {
                        crossingPanel.WithdrawStalePreview();
                        if (slot != null && !feedback.Messages.Contains(message))
                            slot.text = "";
                    });
                }
            },
            false
        );
        var messageScroll = messageArea.GetComponent<ScrollRect>();
        ScenePatcherUi.EnsureViewportMask(messageScroll.viewport);
        var area = messageArea.GetComponent<LayoutElement>();
        area.preferredHeight = messageHeight;
        area.flexibleHeight = 0;
        var fit = messageArea.gameObject.AddComponent<MessageAreaFit>();
        fit.Set(messageScroll, area, messageHeight, messageHeight * ScenePatcherUi.MessageAreaMaximumScale);
        return area;
    }

    internal UiAct[] FooterActs()
    {
        if (World.Pending is { } pending)
        {
            var candidate = act.Find(pending.Candidate);
            var none = candidate == null ? "Click an object's marker or a track in the world first." : null;
            return new[]
            {
                ScenePatcherUi.Slot(
                    "Confirm",
                    "Confirm the current candidate. This leaves the scene unchanged.",
                    none,
                    act.ConfirmSelection
                ),
                ScenePatcherUi.Slot("Cancel", "Cancel the world choice.", null, act.CancelSelection),
                ScenePatcherUi.Slot("Focus", "Move the camera to the candidate.", none, () =>
                {
                    try
                    {
                        if (candidate != null)
                            PatcherBehaviour.JumpTo(candidate.Position);
                    }
                    catch (Exception e)
                    {
                        PatcherLog.Debug(() => "Focus: " + PatcherLog.Reason(e, useBaseException: true));
                        act.ReportSelectionProblem(
                            "The camera couldn't move to the candidate. " + WindowGuidance.CancelAndStartAgain
                        );
                    }
                }),
                ScenePatcherUi.Slot(
                    "Details",
                    "Show or hide details about the current candidate in the message area.",
                    EditReasons.CandidateDetailsReason(pending.Offers.Count),
                    () => candidateDetails = !candidateDetails,
                    "Candidate details"
                ),
            };
        }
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
        return new[] { RemoveModificationAct(), RecheckAct(), GuideAct() };
    }

    string? ModificationBlock() =>
        filePanel.Locked ? FilePanelState.Reason(filePanel.Kind)
        : Inspected.Selected == null ? "Inspect an object first."
        : Save.ModificationBlock;

    UiAct RemoveModificationAct()
    {
        const string UnderlyingTip = "Remove this mod's modification. The object returns to its underlying state.";
        if (Inspected.Selected is not { } inspected)
            return ScenePatcherUi.Slot(RemoveModification, UnderlyingTip, ModificationBlock(), () => { });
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
        if (targets.Count > 1)
            return ScenePatcherUi.Slot(RemoveModification, removeTip, unchanged, () =>
                RemoveWithDissolvedGroup(inspected, targets)
            );
        return ScenePatcherUi.Slot(RemoveModification, removeTip, unchanged, () =>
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
                () => ReferenceEquals(inspected, act.Selected()),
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

    internal UiAct RecheckAct()
    {
        var identity = Inspected.Selected?.Identity;
        var block = Inspected.CleanupNeedsReload
            ? ModObjects.UnfinishedRemoval + " " + WindowGuidance.ReloadMapEditor
            : ModificationBlock();
        return ScenePatcherUi.Slot(
            "Recheck",
            "Compare the object with the scene patch file after a failed edit. Apply the file's settings wherever they differ.",
            block,
            () =>
            {
                if (identity == null)
                    return;
                act.Inspect();
                EditTarget(
                    identity,
                    PatcherBehaviour.ModificationPlace,
                    "Recheck",
                    SessionEdits.Recheck,
                    guarded: false
                );
            }
        );
    }

    internal UiAct GuideAct()
    {
        return ScenePatcherUi.Slot(
            "Guide",
            "Open the guide for the failed action.",
            feedback.Recovery == null ? "No failed action to show here." : null,
            () =>
            {
                if (feedback.Recovery != null)
                    GuideLinks.Open(GuideLinks.FailedAction);
            },
            "Guide for the failed action"
        );
    }

    internal UiAct[] TabActs(InspectorTab id, bool withDuplicate = true)
    {
        var selected = Inspected.Selected;
        var block = selected == null ? "Inspect an object first." : Save.EditBlock;
        var identity = selected?.Identity;
        switch (id)
        {
            case InspectorTab.Placement:
                if (IsPad)
                    return Array.Empty<UiAct>();
                block = (selected == null ? null : Unavailable(EditKind.Move)) ?? block;
                if (selected != null && SupportedEdits.PlacementModes(selected).Count == 0)
                    return Array.Empty<UiAct>();
                if (placementMode == SupportedEdits.NumericMode)
                {
                    return new[]
                    {
                        ScenePatcherUi.Typed(
                            ScenePatcherUi.Slot(
                                "Apply",
                                "Apply the entered position and rotation. Placement does not change a track binding.",
                                null,
                                ApplyPlacement
                            ),
                            () =>
                                EnteredEditValues
                                    .NumericActionReasons(
                                        block,
                                        block == null
                                            ? EnteredEditValues.FieldReason(
                                                null,
                                                editFields.Placement,
                                                act.CurrentPlacement(),
                                                EnteredEditValues.SamePlacement
                                            )
                                            : null
                                    )
                                    .Apply
                        ),
                        ScenePatcherUi.Slot(
                            "Read",
                            "Fill the fields with the object's current placement.",
                            EnteredEditValues.NumericActionReasons(block, null).Read,
                            act.ReadNumericPlacement
                        ),
                        default(UiAct),
                        default(UiAct),
                    };
                }
                if (placementMode == SupportedEdits.GizmoMode)
                    return Array.Empty<UiAct>();
                if (placementMode == SupportedEdits.SnapMode)
                {
                    var unavailable = block ?? (World.SnapAvailable ? null : "Snapping is unavailable.");
                    var unprepared = unavailable
                        ?? (World.PreparedSnap == null ? "Choose a track or endpoint and confirm it first." : null);
                    return new[]
                    {
                        ScenePatcherUi.Slot("Track", "Choose the track to snap to.", unavailable, () =>
                            act.BeginSnap(SelectionKind.TrackSegment)
                        ),
                        ScenePatcherUi.Slot("Node", "Choose the endpoint to snap to.", unavailable, () =>
                            act.BeginSnap(SelectionKind.TrackNode)
                        ),
                        ScenePatcherUi.Slot(
                            "Apply",
                            "Move the object once to the snap position without changing its rotation or binding.",
                            unprepared,
                            act.ApplySnap
                        ),
                        ScenePatcherUi.Slot(
                            DiscardPrepared,
                            "Discard the prepared snap. The object stays where it is.",
                            unprepared,
                            act.DiscardSnap,
                            "Discard prepared snap"
                        ),
                    };
                }
                else
                {
                    var unavailable = block
                        ?? (!World.FollowsTracks ? "Follow is unavailable in this game build." : null);
                    var picked = FollowTarget();
                    var following = unavailable == null && identity != null ? Inspected.Following : null;
                    return new[]
                    {
                        ScenePatcherUi.Slot("Track", "Choose the track to follow.", unavailable, () =>
                            act.BeginSelection(
                                SelectionKind.TrackSegment,
                                selected,
                                trackPurpose: TrackPickPurpose.Follow
                            )
                        ),
                        ScenePatcherUi.Slot("Node", "Choose the endpoint to follow.", unavailable, () =>
                            act.BeginSelection(SelectionKind.TrackNode, selected)
                        ),
                        ScenePatcherUi.Slot(
                            "Start",
                            "Keep the current placement relative to the selected track or endpoint.",
                            unavailable ?? (picked == null ? "Choose a track or endpoint and confirm it first." : null),
                            () =>
                            {
                                if (picked == null || selected == null)
                                    return;
                                var maps = picked.MapIds.ToArray();
                                EditTarget(
                                    identity,
                                    PatcherBehaviour.FollowPlace,
                                    "Follow",
                                    target => SessionEdits.Follow(target, () => act.AnchorFor(picked, maps, selected)),
                                    consumes: true,
                                    effect: PlacementEffect.Follows
                                );
                            },
                            "Start following"
                        ),
                        picked != null
                            ? ScenePatcherUi.Slot(
                                "Cancel",
                                "Cancel the confirmed track or endpoint.",
                                null,
                                act.ConsumeChoice
                            )
                            : ScenePatcherUi.Slot(
                                "Stop",
                                "Stop following and keep the current placement.",
                                unavailable ?? (following == null ? "This object does not follow a track." : null),
                                () =>
                                    EditTarget(
                                        identity,
                                        PatcherBehaviour.FollowPlace,
                                        "Stop following",
                                        SessionEdits.StopFollowing,
                                        effect: PlacementEffect.Fixes
                                    ),
                                "Stop following"
                            ),
                    };
                }
            case InspectorTab.Connections:
            {
                if (selected is { } crossing && ObjectOperations.EditsCoverage(crossing.Identity))
                    return crossingPanel.EditorActs(ChoiceBlock ?? block, crossing);
                if (!IsStarter && !Inspected.HoldsConstructionSegments && !HoldsBinding)
                    return Array.Empty<UiAct>();
                var row = TrackLocationActs(block);
                return new[] { row.Set, row.Detach, row.Clear, row.Pick };
            }
            case InspectorTab.Changes:
            {
                if (!HasTerrain)
                    return Array.Empty<UiAct>();
                var idle = block;
                var retried = identity;
                if (idle == null && selected != null && Inspected.Output(selected, out _) is { } output)
                {
                    var dissolved =
                        output.Outstanding.Count == 0
                            ? OutlinerGrouping.DissolvedGroupOf(Inspected.Inventory?.Entries, selected)
                            : null;
                    if (dissolved != null && Inspected.Output(dissolved, out _, group: true)?.Outstanding.Count != 0)
                        retried = dissolved.Identity;
                    else if (output.Outstanding.Count == 0)
                        idle = "No terrain output is pending.";
                }
                return new[]
                {
                    ScenePatcherUi.Slot(
                        "Retry",
                        "Ask the game to rebuild the pending terrain output.",
                        idle,
                        () =>
                        {
                            if (retried == null || act.RetryTerrain(retried) is not { } outcome)
                                return;
                            feedback.Report(
                                PatcherBehaviour.TerrainPlace,
                                outcome.Applied
                                    ? "Terrain requested again."
                                    : "Terrain retry refused: " + outcome.Error,
                                outcome.Applied ? StatusTone.Good : StatusTone.Bad
                            );
                        },
                        "Retry terrain output"
                    ),
                };
            }
            default:
            {
                var (enabled, toggleBlock, clearBlock) = ActivityActs(selected);
                var acts = new[]
                {
                    ScenePatcherUi.Slot(
                        enabled ? "Disable" : "Enable",
                        enabled ? "Disable this object." : "Enable this object.",
                        toggleBlock,
                        () =>
                        {
                            var enable = !enabled;
                            EditTarget(
                                identity,
                                PatcherBehaviour.ActivityPlace,
                                enable ? "Enable" : "Disable",
                                target => SessionEdits.Edit(target, null, enable)
                            );
                        },
                        other: enabled ? "Enable" : "Disable"
                    ),
                    ScenePatcherUi.Slot(
                        ClearActivity,
                        "Clear this mod's activity setting and restore the state the object would have without it.",
                        clearBlock,
                        () =>
                            EditTarget(
                                identity,
                                PatcherBehaviour.ActivityPlace,
                                "Clearing the activity's mod value",
                                SessionEdits.ClearActivity
                            )
                    ),
                    duplicatePanel.DuplicateAct(),
                };
                return withDuplicate ? acts : acts.Take(acts.Length - 1).ToArray();
            }
        }
    }

    internal TrackLocationRow TrackLocationActs(string? block)
    {
        var identity = Inspected.Selected?.Identity;
        var structure = identity?.Structure;
        if (structure == StarterPlacementScene.Structure)
        {
            var confirmedTrack = ConfirmedForInspected?.Identity;
            var picked = confirmedTrack != null && confirmedTrack.Kind == SelectionKind.TrackSegment;
            return new TrackLocationRow(
                ScenePatcherUi.Typed(
                    ScenePatcherUi.Slot(
                        "Set",
                        "Set where the front of the car cut starts. The patcher checks the whole cut first. The marker object stays in place.",
                        null,
                        ApplyStarterLocation,
                        "Set track location"
                    ),
                    () =>
                        EnteredEditValues.FieldReason(
                            block,
                            editFields.Binding,
                            act.CurrentBinding(),
                            EnteredEditValues.SameLocation,
                            EnteredEditValues.BindingIds
                        )
                ),
                ScenePatcherUi.Slot(
                    "Detach",
                    "Detach the marker from its track.",
                    block ?? StarterPlacements.NoDetach,
                    () => { },
                    "Detach track location"
                ),
                ScenePatcherUi.Slot(
                    ClearLocation,
                    "Clear this mod's track location and restore the one the marker would use without this setting.",
                    block ?? EditReasons.ClearLocationReason(Inspected.HasStarterTrack),
                    () =>
                        EditTarget(
                            identity,
                            PatcherBehaviour.BindingPlace,
                            "Clearing the track location's mod value",
                            SessionEdits.ClearStarterTrack
                        )
                ),
                World.HasPickedBinding
                    ? ScenePatcherUi.Slot(
                        "Cancel",
                        "Restore the current track location in the fields.",
                        null,
                        act.CancelPickedBinding
                    )
                    : ScenePatcherUi.Slot(
                        "Picked",
                        "Fill the segment field with the confirmed segment.",
                        block ?? (picked ? null : "Click Segment to choose a segment, then confirm it."),
                        () =>
                        {
                            if (confirmedTrack?.Identifier is not { } id)
                                return;
                            editFields.Binding[0] = id;
                            padBinding.UseFields();
                        },
                        "Picked segment"
                    )
            );
        }
        if (Inspected.HoldsConstructionSegments)
        {
            var current = Inspected.CurrentSegments;
            var chosen = ConfirmedForInspected?.Identity;
            var pickedSegment = chosen != null && chosen.Kind == SelectionKind.TrackSegment;
            return new TrackLocationRow(
                ScenePatcherUi.Typed(
                    ScenePatcherUi.Slot(
                        "Set",
                        "Use the entered segments' construction state to show or hide bridge parts. The bridge stays in place.",
                        null,
                        ApplySegments,
                        "Set construction segments"
                    ),
                    () => ConstructionSegmentEditing.SegmentsReason(block, editFields.Segments[0], current)
                ),
                ScenePatcherUi.Slot(
                    "Detach",
                    "Detach the construction from its segments.",
                    block ?? ConstructionSegmentEditing.SegmentDetachReason,
                    () => { },
                    "Detach construction segments"
                ),
                ScenePatcherUi.Slot(
                    ConstructionSegmentEditing.ClearSegments,
                    "Clear this mod's construction segments and restore the ones the bridge would use without this setting.",
                    block ?? ConstructionSegmentEditing.ClearSegmentsReason(Inspected.HasConstructionSegments),
                    () =>
                        EditTarget(
                            identity,
                            PatcherBehaviour.SegmentsPlace,
                            "Clearing the construction segments value",
                            target => SessionEdits.SetConstructionSegments(target, null)
                        )
                ),
                ScenePatcherUi.Slot(
                    "Picked",
                    "Add the confirmed segment to the segments field and remove segments that no longer exist.",
                    block ?? (pickedSegment ? null : "Click Segment to choose a segment, then confirm it."),
                    () =>
                    {
                        if (chosen?.Identifier is not { } id)
                            return;
                        editFields.Segments[0] = ConstructionSegmentEditing.AddSegment(
                            editFields.Segments[0],
                            id,
                            act.Selected()?.MissingConstructionSegments
                        );
                        ui.FieldsChanged();
                    },
                    "Picked segment"
                )
            );
        }
        var pad = structure == CrossingPadScene.Structure;
        var unavailable =
            pad || structure == TrackMarkerScene.Structure || structure == MilepostScene.Structure ? block
            : Inspected.Selected == null ? block
            : NoBinding();
        var confirmed = ConfirmedForInspected?.Identity;
        var segment = confirmed != null && confirmed.Kind == SelectionKind.TrackSegment;
        return new TrackLocationRow(
            ScenePatcherUi.Typed(
                ScenePatcherUi.Slot(
                    "Set",
                    pad
                        ? "Register the pad's marker at the entered track location and regenerate the pad there."
                        : "Register the marker at the entered track location. The object does not move.",
                    null,
                    ApplyBinding,
                    "Set binding"
                ),
                () =>
                    EnteredEditValues.FieldReason(
                        unavailable,
                        editFields.Binding,
                        act.CurrentBinding(),
                        EnteredEditValues.SameBinding,
                        EnteredEditValues.BindingIds
                    )
            ),
            ScenePatcherUi.Slot(
                "Detach",
                "Detach the marker from its track.",
                unavailable
                    ?? (
                        pad ? "A crossing pad can't be detached. To hide it, disable it on the Object tab."
                        : act.CurrentBinding()[0].Length == 0 ? EnteredEditValues.AlreadyDetached
                        : null
                    ),
                () =>
                    EditTarget(identity, PatcherBehaviour.BindingPlace, "Track detachment", target =>
                        SessionEdits.Bind(target, MarkerBinding.Detached)
                    ),
                "Detach binding"
            ),
            ScenePatcherUi.Slot(
                ClearBinding,
                "Clear this mod's binding and restore the one the marker would use without this setting.",
                unavailable ?? Inspected.ClearBindingRefusal,
                () =>
                    EditTarget(identity, PatcherBehaviour.BindingPlace, "Clearing the binding's mod value", target =>
                        SessionEdits.Bind(target, null)
                    )
            ),
            World.HasPickedBinding
                ? ScenePatcherUi.Slot(
                    "Cancel",
                    "Restore the current binding in the fields.",
                    null,
                    act.CancelPickedBinding
                )
                : ScenePatcherUi.Slot(
                    "Picked",
                    "Fill the segment field with the confirmed segment.",
                    unavailable ?? (segment ? null : "Choose a replacement segment and confirm it first."),
                    () =>
                    {
                        if (confirmed?.Identifier is not { } id)
                            return;
                        editFields.Binding[0] = id;
                        padBinding.UseFields();
                    },
                    "Picked segment"
                )
        );
    }

    (bool Enabled, string? ToggleBlock, string? ClearBlock) ActivityActs(SceneObservation? selected)
    {
        var block = selected == null ? "Inspect an object first." : Save.EditBlock;
        return (
            LiveSceneReads.OwnActivity(selected),
            (selected == null ? null : KeptInactive(selected) ?? Unavailable(EditKind.Activity)) ?? block,
            block ?? ControllerClearActivity ?? EditReasons.ClearActivityReason(Inspected.HasActivityValue)
        );
    }

    string? KeptInactive(SceneObservation selected) =>
        SupportedEdits.FollowsGroup(selected)
        && !LiveSceneReads.OwnActivity(selected)
        && Inspected.KeptInactiveBy is { } keeper
            ? ObjectOperations.KeptInactive(keeper.DisplayName)
            : null;

    string? ControllerClearActivity =>
        Inspected.Selected?.Identity.Structure == ConstructionSceneryScene.Structure
            ? EditReasons.ControllerNoClearActivity
        : ObjectOperations.EditsCoverage(Inspected.Selected?.Identity) ? EditReasons.CrossingNoClearActivity
        : null;

    static double[] EnteredRotation(double x, double y, double z)
    {
        var rotation = Quaternion.Euler((float)x, (float)y, (float)z);
        return new double[] { rotation.x, rotation.y, rotation.z, rotation.w };
    }

    internal Placement? EnteredPlacement(string[] fields, double[]? own, SceneObservation? observation)
    {
        var entered = EnteredEditValues.Placement(fields, own, observation?.Rotation, EnteredRotation);
        var middle = act.GroupPiece(observation)?.Center;
        return entered != null && middle.HasValue ? GizmoDrag.AtRoot(entered, middle.Value) : entered;
    }

    void ApplyStarterLocation()
    {
        if (act.Selected()?.Identity is not { } identity)
            return;
        var location = EnteredEditValues.TrackLocation(editFields.Binding);
        if (location == null)
        {
            feedback.Refuse(
                PatcherBehaviour.BindingPlace,
                "Track location",
                "one or more track location values are missing or invalid. " + WindowGuidance.EnterTrackLocation
            );
            return;
        }
        act.Edit(
            PatcherBehaviour.BindingPlace,
            EnteredEditValues.StarterAction(location.Segment, location.End, location.Distance),
            SessionEdits.PlaceStarter(identity, location),
            true,
            submitted: editFields.Binding
        );
    }

    void ApplyPlacement()
    {
        if (act.Selected() is not { } selected)
            return;
        var placement = EnteredPlacement(editFields.Placement, act.PlacementValues(), selected);
        if (placement == null)
        {
            feedback.Refuse(
                PatcherBehaviour.PlacementPlace,
                "Placement",
                "one or more position or rotation values are invalid. " + WindowGuidance.EnterPlacement
            );
            return;
        }
        act.Edit(
            PatcherBehaviour.PlacementPlace,
            "Placement",
            SessionEdits.Edit(selected.Identity, placement, null),
            submitted: editFields.Placement,
            effect: PlacementEffect.Fixes
        );
    }

    internal void ApplyBinding()
    {
        if (act.Selected()?.Identity is not { } identity)
            return;
        var location = EnteredEditValues.TrackLocation(editFields.Binding);
        if (location == null)
        {
            feedback.Refuse(
                PatcherBehaviour.BindingPlace,
                "Track binding",
                "one or more track location values are missing or invalid. " + WindowGuidance.EnterTrackLocation
            );
            return;
        }
        location = padBinding.StoredBinding(location);
        var value = MarkerBinding.At(location);
        act.Edit(
            PatcherBehaviour.BindingPlace,
            EnteredEditValues.BindingAction(location.Segment, location.End, location.Distance),
            SessionEdits.Bind(identity, value),
            true,
            submitted: editFields.Binding
        );
    }

    void DrawChoice(UIPanelBuilder builder)
    {
        if (World.Pending is not { } pending)
            return;
        ScenePatcherUi.Section(builder, "World choice", divider: false);
        ScenePatcherUi.PlainLabel(
            builder,
            (World.ChoosingSnap ? "Select physical snap target" : pending.Purpose) + "."
        );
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
        var candidate = act.Find(pending.Candidate);
        if (candidate == null && pending.Offers.Count == 0)
            ScenePatcherUi.Line(builder, "Click an object's marker or a track in the world.", null, null);
        if (candidate != null)
        {
            builder.AddLabel(
                ScenePatcherUi.Tint(
                    ScenePatcherUi.Blue,
                    SelectionOffers.ChoiceTag("Candidate", pending.Number(candidate.Choice), pending.Offers.Count)
                        + ": "
                        + SelectionOffers.ChoiceLabel(candidate.Choice, pending.Offers, 60, candidate.Observation)
                )
            );
            ScenePatcherUi.PlainLabel(
                builder,
                ScenePatcherUi.Breakable(
                    ReferenceReadout.Selection(candidate.Choice.Identity, ReferenceStatus.Observed)
                )
            );
            ScenePatcherUi.PlainLabel(builder, candidate.Details);
            ui.Button(builder, "Inspect candidate", () =>
                {
                    if (candidate.Observation != null)
                        act.InspectCandidate(candidate.Observation);
                })
                .Inactive(candidate.Observation == null)
                .Tooltip(
                    "Inspect candidate",
                    EditReasons.Tooltip(
                        "Inspect the candidate without confirming it.",
                        candidate.Observation == null ? "Only a scene object can be inspected." : null
                    )
                );
        }
        foreach (var offer in pending.Offers)
        {
            if (ReferenceEquals(offer, pending.Candidate))
                continue;
            var choice = offer;
            var button = ui.Button(
                builder,
                SelectionOffers.ChoiceTag("Choose", pending.Number(choice), pending.Offers.Count)
                    + ": "
                    + SelectionOffers.ChoiceLabel(choice, pending.Offers, observation: act.Find(choice)?.Observation),
                () => pending.Choose(choice)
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
        ScenePatcherUi.Section(builder, "Inventory", divider: World.Pending != null);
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
