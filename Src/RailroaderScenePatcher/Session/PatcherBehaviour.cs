// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Newtonsoft.Json.Linq;
using Railroader.Modding;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.UI.Outliner;
using RailroaderScenePatcher.UI.Panels;
using RailroaderScenePatcher.UI.Window;
using RailroaderScenePatcher.World;
using RailroaderScenePatcher.World.Overlay;
using TMPro;
using UnityEngine;

namespace RailroaderScenePatcher.Session;

internal sealed class PatcherBehaviour : MonoBehaviour, IDisposable
{
    internal static readonly string Version = typeof(PatcherLifecycle).Assembly.GetName().Version.ToString(3);
    internal static readonly FeedbackPlace BindingPlace = new("Track binding"),
        PlacementPlace = new("Placement"),
        GizmoPlace = EditFeedback.GizmoPlace,
        SnapPlace = new("Snap"),
        ActivityPlace = new("Activity"),
        ModificationPlace = new("Modification", general: true),
        SavePlace = new("Save", general: true, fileLevel: true),
        TerrainPlace = new("Terrain output"),
        CoveragePlace = new("Crossing coverage"),
        WreckPlace = new("Start derailed"),
        SegmentsPlace = new("Construction segments"),
        FollowPlace = new("Follow"),
        FocusPlace = new("Focus");
    const double InventoryCheckBudgetMs = 2,
        EditCheckBudgetMs = 8;
    const float ComparedSeconds = 120;

    sealed class NativeOverlapNotices(Func<LogWindowMessages> logWindow) : IOverlapNotices
    {
        public void Notice(OverlapNotice notice) =>
            logWindow().Notice(notice.Key, notice.Target.Scene + "/" + notice.Target.Path, notice.Message);
    }

    internal sealed class PreparedRuntime(
        PatchEngine engine,
        NativeInventory native,
        SceneCapabilities capabilities,
        NativePatchDiagnostics diagnostics,
        TrackMarkerScene? markerScene,
        ModObjectWorld modObjects
    )
    {
        internal PatchEngine Engine { get; } = engine;
        internal NativeInventory Native { get; } = native;
        internal SceneCapabilities Capabilities { get; } = capabilities;
        internal NativePatchDiagnostics Diagnostics { get; } = diagnostics;
        internal TrackMarkerScene? MarkerScene { get; } = markerScene;
        internal PatchRuntime Runtime { get; private set; } =
            new PatchRuntime(engine, diagnostics, Version, Application.version);

        internal ModObjectWorld ModObjects { get; } = modObjects;

        internal ReentryResult Reenter()
        {
            ModObjects.Enter();
            var reentry = Engine.Reenter();
            Runtime = new PatchRuntime(Engine, Diagnostics, Version, Application.version);
            return reentry;
        }
    }

    PreparedRuntime? prepared;
    SceneInventory? inventory;

    NativeTerrainWorld? terrainWorld;
    LocationSigns? scene;
    readonly List<SceneTargetHandler> maskHandlers = new List<SceneTargetHandler>();
    GroundMasks? groundMasks;
    readonly TrackPlacedObjects trackPlaced = new TrackPlacedObjects();
    GroundMaskWorld? groundMaskWorld;
    LogWindowMessages? logWindow;
    LogWindowMessages LogWindow => logWindow ?? (logWindow = new LogWindowMessages(new LogWindowOutput(() => loadId)));
    bool earlyRepairsFinished,
        loadPassFinished;
    PointerInputRouter? inputRouter;
    OverlayCanvas? worldOverlay;
    WorldMapIcon? inspectedIcon;
    bool marksFailed;
    bool worldEditActionOpen,
        urgentCheck,
        inMapEditor,
        staleLogged = true,
        presentationFailed,
        fullRefresh,
        filled,
        initialSteppedRefresh,
        escapeHeld,
        running,
        applicationFocused,
        fileCheckAfterFocus,
        released;
    Action? afterSteppedRefresh;
    (string Text, StatusTone Tone, bool FromMarkings)? selectionProblem;
    string? presentationSnapshot,
        problemStamp,
        reloadRequirement,
        severalModifications;
    InspectorTab? worldEditActionTab;
    string scenePatchFileInspection = "",
        status = "Initializing",
        editingStatus = "";
    string loadId = Guid.NewGuid().ToString("N");
    string? idleKey,
        comparedKey,
        passKey,
        surfaceStamp,
        outstandingKey,
        outstandingText,
        lastWorldMarkingException,
        loggedChoiceProblem,
        queuedKey,
        loggedVerdicts;
    int worldEditActionMode,
        numericEditFocusFrame,
        refreshFrame,
        replayFrame,
        milestoneRereadFrame,
        queuedPasses,
        trackPointFrame = -1,
        cutFrame = -100,
        wreckFrame = -100;
    float nextInventoryCheck,
        nextDefinitionCheck,
        nextReloadCheck,
        nextTrackUpdate,
        nextLinkUpdate,
        comparedAt,
        nextFileVersionCheck,
        outstandingUntil;
    object? worldEditActionTarget,
        attachedMapEditor,
        outstandingOwner,
        terrainFor,
        followedOf,
        modeOf,
        trackPointOf,
        cutOf,
        wreckOf;
    bool queuedCompared;
    ViewReset viewReset = ViewReset.AllCompleted;
    string? steppedLink;
    bool? wreck;
    double[]? trackPoint;
    string? trackPointMissing;
    IReadOnlyList<double[]>? cut;
    TMP_InputField? numericEditField;
    SceneObservation? inspected,
        refreshTarget,
        groupMarkingRead;
    GroupMarkingGeometry.KeptPiece? groupMarkingPiece;
    NativePresentation? presentation;
    MapEditorAttachment? attachment;
    NativeTrackPoses? trackPoses;
    CrossingCoverageScene? crossingCoverageScene;
    CrossingObjectScene? crossingObjectScene;
    NativeOverlapNotices? overlapNotices;
    EditDrafts? pendingEditDrafts;
    FeedbackPlace? placementFeedbackPlace;
    RequestQueue? requests;
    (long Signs, long Masks) editTerrain;

    readonly LastReadScenePatchFiles lastReadFiles = new LastReadScenePatchFiles();
    readonly System.Diagnostics.Stopwatch inventoryCheckClock = new System.Diagnostics.Stopwatch();
    readonly HashSet<string> reported = new HashSet<string>();
    readonly List<SessionDiagnostic> diagnostics = new List<SessionDiagnostic>();
    readonly InventoryPresentationState inventoryPresentation = new InventoryPresentationState();
    readonly EditFeedback feedback = new EditFeedback();
    readonly MilestoneSteps steps = new MilestoneSteps();
    MilestoneView milestoneView = new MilestoneView();
    readonly LogOnce milestoneViewFailures = new LogOnce();
    readonly string[] placementFields = { "", "", "", "", "", "" };
    readonly string[] binding = { "", "a", "" };
    readonly string[] segmentFields = { "" };
    readonly string[] padLengthFields = { "" };
    readonly List<TargetIdentity> replayed = new List<TargetIdentity>();
    readonly List<object> moved = new List<object>();
    readonly HashSet<GameObject> placedByEditorTools = new HashSet<GameObject>();
    EditorToolsEdits? editorToolsEdits;

    sealed class Collaborators(
        WorldInteraction interaction,
        ScenePatcherUi ui,
        OutlinerPanel outliner,
        InspectorLayout inspector,
        CompactWindowView compactWindow,
        FilePanel filePanel,
        EmptyFileCleanupPanel emptyFileCleanup,
        ScenePatchFileRecoveryPanel recovery,
        DuplicatePanel duplicate,
        GuidedTaskPanel guided,
        CrossingConnectionsPanel crossingConnections,
        ReplacementMarkerIdPanel markerIds,
        MilestoneLinkPanel milestoneLinks,
        MilestonesPanel milestones,
        MilestoneStepRow stepRow,
        PadBindingController padBinding
    )
    {
        internal WorldInteraction Interaction { get; } = interaction;
        internal ScenePatcherUi Ui { get; } = ui;
        internal OutlinerPanel Outliner { get; } = outliner;
        internal InspectorLayout Inspector { get; } = inspector;
        internal CompactWindowView CompactWindow { get; } = compactWindow;
        internal FilePanel FilePanel { get; } = filePanel;
        internal EmptyFileCleanupPanel EmptyFileCleanup { get; } = emptyFileCleanup;
        internal ScenePatchFileRecoveryPanel Recovery { get; } = recovery;
        internal DuplicatePanel Duplicate { get; } = duplicate;
        internal GuidedTaskPanel Guided { get; } = guided;
        internal CrossingConnectionsPanel CrossingConnections { get; } = crossingConnections;
        internal ReplacementMarkerIdPanel MarkerIds { get; } = markerIds;
        internal MilestoneLinkPanel MilestoneLinks { get; } = milestoneLinks;
        internal MilestonesPanel Milestones { get; } = milestones;
        internal MilestoneStepRow StepRow { get; } = stepRow;
        internal PadBindingController PadBinding { get; } = padBinding;
    }

    Collaborators? collaborators;
    Collaborators Parts =>
        collaborators ?? throw new InvalidOperationException("The patcher behaviour isn't awake yet.");
    WorldInteraction Interaction => Parts.Interaction;
    ScenePatcherUi Ui => Parts.Ui;
    OutlinerPanel Outliner => Parts.Outliner;
    InspectorLayout Inspector => Parts.Inspector;
    CompactWindowView CompactWindow => Parts.CompactWindow;
    FilePanel FilePanel => Parts.FilePanel;
    EmptyFileCleanupPanel EmptyFileCleanup => Parts.EmptyFileCleanup;
    ScenePatchFileRecoveryPanel Recovery => Parts.Recovery;
    DuplicatePanel Duplicate => Parts.Duplicate;
    GuidedTaskPanel Guided => Parts.Guided;
    CrossingConnectionsPanel CrossingConnections => Parts.CrossingConnections;
    ReplacementMarkerIdPanel MarkerIds => Parts.MarkerIds;
    MilestoneLinkPanel MilestoneLinks => Parts.MilestoneLinks;
    MilestonesPanel Milestones => Parts.Milestones;
    MilestoneStepRow StepRow => Parts.StepRow;
    PadBindingController PadBinding => Parts.PadBinding;

    void Awake() => EnsureCollaborators();

    void EnsureCollaborators()
    {
        if (collaborators != null)
            return;
        collaborators = BuildCollaborators();
    }

    Collaborators BuildCollaborators()
    {
        var interaction = new WorldInteraction(
            () => trackPoses,
            () =>
            {
                CrossingConnections.ResetPreview();
                EndWorldEditAction();
            },
            (
                Target: () =>
                    !Guided.Enabled
                    && Selected != null
                    && Inspector.ActiveTab == InspectorTab.Placement
                    && Inspector.PlacementMode == SupportedEdits.GizmoMode
                    && !IsPad
                    && Interaction.Selection?.Pending == null
                    && Editable
                    && attachment != null
                    && (GameObject)Selected.Handle != null
                        ? Selected.Handle
                        : null,
                Key: () =>
                    System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Selected)
                    + "|"
                    + ChangeStamp()
                    + "|"
                    + (inventory?.IsStale),
                Pending: () => Requests.Pending,
                Busy: () =>
                    Requests.Busy || refreshFrame != 0 || replayFrame != 0 || inventory?.RefreshInProgress == true
            )
        );
        var ui = new ScenePatcherUi(
            () => presentation,
            () => Selected,
            () => inventory?.IsStale == true,
            new NativeTrackBindings(),
            (
                Placement: placementFields,
                Binding: binding,
                BindingChanged: () => PadBinding.UseFields(),
                BindInput: (index, field) => Inspector.BindInput(index, field),
                BeginNumericEdit: BeginNumericWorldEdit
            )
        );
        var stepRow = new MilestoneStepRow(
            ui,
            feedback,
            (
                Read: steps.Read,
                Show: ShowStep,
                ViewReset: () => viewReset,
                ResetAll: ResetMilestones,
                GameOrder: () => milestoneView.GameOrder,
                SetGameOrder: SetGameOrder,
                ChoiceBlock: () => Inspector.ChoiceBlock
            )
        );
        void CancelTrackPick()
        {
            if (MilestoneLinks.Picking && Interaction.Selection?.Pending != null)
                CancelSelection();
        }
        var milestoneLinks = new MilestoneLinkPanel(
            ui,
            () => attachment,
            SubmitEdit,
            (linkable => BeginSelection(SelectionKind.TrackSegment, Selected, linkable: linkable), CancelTrackPick),
            NativeTrackPoses.SegmentsAt,
            stepRow
        );
        var milestones = new MilestonesPanel(
            ui,
            () => attachment,
            () => inventory,
            feedback,
            milestoneLinks,
            stepRow,
            (
                OpenBlock: () => Guided.Enabled ? "Finish or exit the guided task first." : WindowLock.Reason,
                EditBlock: () => Inspector.ChoiceBlock ?? EmptyFileCleanup.CleanupCommandBlock(),
                PickBlock: () => Interaction.Selection == null ? "World selection is unavailable." : null,
                SegmentsAt: NativeTrackPoses.SegmentsAt,
                Open: OpenMilestones,
                CancelPick: CancelTrackPick,
                BeginEdit: BeginEdit,
                Queue: QueueRun,
                EditEntry: (entry, place, action, change, result, completed) =>
                    Edit(place, action, change, completed: completed, result: result, entry: entry),
                Edited: OwnChange,
                OpenInOutliner: entry =>
                {
                    Outliner.RevealNextSelection();
                    SelectEntry(entry);
                    Inspector.ActiveTab = InspectorTab.Connections;
                },
                RevealRow: () => Outliner.RevealMilestoneRow(),
                RevealFilteredRow: () => Outliner.RevealFilteredMilestoneRow(),
                RebuildRows: () => Outliner.RebuildRows(),
                ChangeStamp: ChangeStamp
            )
        );
        var outliner = new OutlinerPanel(
            ui,
            () => Selected,
            () => inventory,
            feedback,
            () => UiAccess.HasLastShownTooltip(global::UI.Tooltips.UITooltipController.Shared),
            (
                FileLock: () => new WindowLock(FilePanel.Kind, duplicate: false),
                LeaveCircuitEditor: next => CrossingConnections.LeaveCircuitEditor(next),
                AskBeforeSelecting: (target, name, select) =>
                    Duplicate.AskBeforeOutlinerSelection(target, name, select),
                GuidedSelect: observation => Guided.Select(observation),
                ClearInspection: ClearInspection,
                Select: observation =>
                {
                    CancelGizmo();
                    Interaction.ClearSnap();
                    Selected = InventoryPresentationState.CurrentSelection(inventory, observation);
                },
                ReadPlacement: ReadPlacement,
                TrackPoints: TrackPoints
            ),
            milestones,
            (
                DrawLeftBand: builder => Inspector.DrawLeftBandSection(builder),
                IsChanged: entry => Inspector.IsChanged(entry),
                IsAdded: entry => Inspector.IsAdded(entry),
                FailureOf: entry => Inspector.FailureOf(entry),
                ProblemsOf: entry => Inspector.ProblemsOf(entry),
                EditedModId: () => Inspector.EditedModId
            )
        );
        var recovery = new ScenePatchFileRecoveryPanel(
            ui,
            () => attachment,
            feedback,
            (
                Inspect: () => Inspect(),
                ReadPlacement: ReadPlacement,
                VersionChanged: VersionChanged,
                EditingReady: editor =>
                {
                    editingStatus = ReadyStatus(editor);
                    lastReadFiles.Edited();
                },
                ReplaceDiagnostics: ReplaceEditedDiagnostics
            )
        );
        var filePanel = new FilePanel(
            ui,
            () => attachment,
            feedback,
            recovery,
            (
                VersionChanged: VersionChanged,
                Inspect: () => Inspect(),
                ReadPlacement: ReadPlacement,
                ReadDrafts: () => ReadEditDrafts(),
                RestoreDrafts: RestoreEditDrafts,
                TrackTerrain: TrackEditTerrain
            )
        );
        var emptyFileCleanup = new EmptyFileCleanupPanel(
            ui,
            () => attachment,
            feedback,
            (
                WindowLock: () => WindowLock,
                EditingBlock: EditingBlock,
                Busy: () => Requests.Busy,
                ChangeStamp: ChangeStamp,
                InventoryStale: () => inventory?.IsStale != false,
                Queue: QueueRun,
                BeginEdit: BeginEdit,
                ReadDrafts: () => ReadEditDrafts(),
                RemovedAll: drafts =>
                {
                    CrossingConnections.CloseForm();
                    Outliner.ClearCrossingNode();
                    OwnChange();
                    fullRefresh = true;
                    RefreshAfterEdit(drafts);
                }
            )
        );
        var crossingConnections = new CrossingConnectionsPanel(
            ui,
            () => Selected,
            () => inventory,
            () => attachment,
            () => crossingCoverageScene,
            feedback,
            (
                Edit: SubmitEdit,
                Queue: QueueRun,
                ChangeStamp: ChangeStamp,
                EditBlock: EditBlock,
                FileLocked: () => FilePanel.Locked,
                Guided: () => Guided.Enabled
            ),
            (
                ActiveTab: () => Inspector.ActiveTab,
                ShowTab: tab => Inspector.ActiveTab = tab,
                ChoiceBlock: () => Inspector.ChoiceBlock,
                PickBlock: () => Inspector.CoveragePickBlock,
                DrawBell: builder => Inspector.DrawCrossingBell(builder),
                DrawMilestoneLink: (builder, crossing) => Inspector.DrawMilestoneLink(builder, crossing)
            ),
            interaction,
            (
                BeginPick: pick => BeginSelection(SelectionKind.TrackSegment, Selected, pick),
                CancelSelection: CancelSelection
            ),
            (
                EndMark: at => CoverageRoutes.EndMark(trackPoses, at),
                Propose: (route, owner) => CircuitRouteWorld.Propose(route, owner, trackPoses),
                Warnings: (route, ranges, owner) => CircuitRouteWorld.Warnings(route, ranges, owner, trackPoses),
                Routes: CrossingDetectionTrack.Routes
            )
        );
        var blocks = (
            Edit: (Func<string?>)EditBlock,
            Starter: (Func<string?>)StarterEditBlock,
            Unavailable: (Func<EditKind, string?>)(edit => Inspector.EditUnavailable(edit))
        );
        var markerIds = new ReplacementMarkerIdPanel(
            ui,
            () => Selected,
            () => inventory,
            () => attachment,
            feedback,
            SubmitEdit,
            blocks,
            (
                Select: entry =>
                {
                    CancelGizmo();
                    Interaction.ClearSnap();
                    CrossingConnections.ClearCircuitSelection();
                    Selected = InventoryPresentationState.CurrentSelection(inventory, entry);
                    ReadPlacement();
                },
                ShowTab: tab => Inspector.ActiveTab = tab,
                GuidedBlock: kind => Guided.Block(kind),
                StartGuided: kind =>
                {
                    Milestones.Close();
                    Guided.Start(kind);
                }
            )
        );
        var guided = new GuidedTaskPanel(
            ui,
            () => Selected,
            () => inventory,
            () => attachment,
            () => prepared?.Capabilities,
            feedback,
            markerIds,
            (
                Edit: SubmitEdit,
                Queue: QueueRun,
                Pending: () => Requests.Pending,
                CancelRequest: CancelRequest,
                EditBlock: blocks.Edit,
                StarterBlock: blocks.Starter,
                ReadPlacement: ReadPlacement,
                Reselect: entry =>
                {
                    Selected = InventoryPresentationState.CurrentSelection(inventory, entry);
                    ReadPlacement();
                }
            ),
            (
                ActiveTab: () => Inspector.ActiveTab,
                ShowTab: tab => Inspector.ActiveTab = tab,
                FeedbackView: () => Inspector.FeedbackView(),
                ChoiceBlock: () => Inspector.ChoiceBlock,
                Unavailable: blocks.Unavailable,
                BindingUnavailable: () => Inspector.BindingUnavailable(),
                EnteredPlacement: (fields, own, observation) => Inspector.EnteredPlacement(fields, own, observation)
            ),
            interaction,
            (
                BeginSelection: (kind, origin, purpose) => BeginSelection(kind, origin, trackPurpose: purpose),
                CancelSelection: CancelSelection,
                BeginSnap: BeginSnap,
                CancelGizmo: CancelGizmo
            ),
            (
                PlacementValues: PlacementValues,
                CurrentPlacement: CurrentPlacement,
                CurrentBinding: CurrentBinding,
                CurrentWreck: CurrentWreck,
                StoredBinding: location => location == null ? null : PadBinding.StoredBinding(location),
                GroupCenter: () => InspectedGroupPiece(Selected) != null,
                ShownPosition: ShownPosition
            )
        );
        var duplicate = new DuplicatePanel(
            ui,
            () => Selected,
            () => inventory,
            () => attachment,
            feedback,
            outliner,
            emptyFileCleanup,
            markerIds.Random.Next,
            (
                InspectOn: InspectOn,
                EditingBlock: EditingBlock,
                Pending: () => Requests.Pending,
                Busy: () => Requests.Busy,
                FileLocked: () => FilePanel.Locked,
                EndEdits: () =>
                {
                    CancelGizmo();
                    Interaction.ClearSnap();
                    CrossingConnections.CloseForm();
                    EndWorldEditAction();
                },
                Edited: OwnChange,
                TrackTerrain: TrackEditTerrain,
                WorldClick: () =>
                {
                    var router = inputRouter;
                    return router == null ? null : router.WorldClick;
                }
            )
        );
        var padBinding = new PadBindingController(
            interaction,
            () => attachment,
            () => prepared?.Capabilities,
            () => Selected,
            binding,
            feedback,
            transform,
            (
                ConnectionsOpen: () => Inspector.ActiveTab == InspectorTab.Connections,
                EditBlock: EditBlock,
                Guided: () => Guided.Enabled,
                Busy: () => Requests.Busy,
                Refreshing: () => refreshFrame != 0 || replayFrame != 0,
                ChangeStamp: ChangeStamp,
                FieldEdited: () => Inspector.FieldEdited
            ),
            (
                ApplyBinding: () => Inspector.ApplyBinding(),
                FieldsShown: () => Inspector.ShowBindingFields(),
                RequestRefresh: () => presentation?.RequestRefresh(),
                GizmoUnavailable: problem => GizmoUnavailable(problem, WindowGuidance.SetBindingByHand)
            )
        );
        var inspector = new InspectorLayout(
            ui,
            Snapshot,
            Actions(interaction),
            feedback,
            (placementFields, binding, segmentFields, padLengthFields),
            outliner,
            filePanel,
            duplicate,
            guided,
            crossingConnections,
            markerIds,
            milestoneLinks,
            milestones,
            padBinding,
            emptyFileCleanup,
            recovery,
            builder => CompactWindow.Draw(builder)
        );
        var compactWindow = new CompactWindowView(
            ui,
            inspector,
            outliner,
            guided,
            crossingConnections,
            () => Duplicate.CrossingNodeLabel(),
            () => Selected,
            () => inventory,
            () => attachment,
            interaction,
            () => binding,
            (
                CurrentPlacement: CurrentPlacement,
                HoldsConstructionSegments: () => HoldsConstructionSegments,
                GroupCenter: () => InspectedGroupPiece(Selected) != null,
                TrackPoint: InspectedTrackPoint,
                FocusUnavailable: FocusUnavailable,
                Pending: () => Requests.Pending,
                EditBlock: EditBlock
            )
        );
        return new Collaborators(
            interaction,
            ui,
            outliner,
            inspector,
            compactWindow,
            filePanel,
            emptyFileCleanup,
            recovery,
            duplicate,
            guided,
            crossingConnections,
            markerIds,
            milestoneLinks,
            milestones,
            stepRow,
            padBinding
        );
    }

    static string? WorldInputProblemOf(PointerInputRouter? router) => router == null ? null : router.WorldInputProblem;

    InspectorSnapshot Snapshot() =>
        new InspectorSnapshot(
            new InspectorSnapshot.SaveState(
                attachment,
                editingStatus,
                Requests.Place?.Name,
                ChangeStamp,
                (
                    Edit: EditBlock(),
                    Modification: IsStarter ? StarterBlock() : ObjectEditBlock(),
                    Footer: FooterEditBlock(),
                    WindowLock: WindowLock
                )
            ),
            new InspectorSnapshot.InspectedState(
                Selected,
                inventory,
                attachment,
                prepared?.Capabilities,
                (
                    ScenePatchFilesStale: lastReadFiles.Stale,
                    Editable: Editable,
                    HoldsSegments: HoldsConstructionSegments,
                    MovesCrossingSetup: crossingCoverageScene?.MovesSetup == true,
                    MovesCrossing: crossingObjectScene?.MovesCrossing == true
                ),
                severalModifications,
                (
                    FocusUnavailable: FocusUnavailable,
                    TrackPoint: InspectedTrackPoint,
                    Segments: CurrentSegments,
                    GroupPiece: InspectedGroupPiece
                )
            ),
            new WorldState(
                Interaction.Selection,
                Selected,
                (Interaction.GizmoActive, Interaction.GizmoState),
                Interaction.Snap,
                Interaction.PreparedSnap,
                (
                    ChoosingSnap: Interaction.ChoosingSnap,
                    PickedBinding: Interaction.HasPickedBinding,
                    FollowsTracks: trackPoses != null
                ),
                selectionProblem,
                WorldInputProblemOf(inputRouter)
            )
        );

    InspectorActions Actions(WorldInteraction interaction) =>
        new InspectorActions(
            attachment: () => attachment,
            worldInteraction: interaction,
            capabilities: () => prepared?.Capabilities,
            poses: () => trackPoses,
            trackTerrain: TrackEditTerrain,
            selected: () => Selected,
            inventory: () => inventory,
            currentPlacement: CurrentPlacement,
            currentBinding: CurrentBinding,
            placementValues: PlacementValues,
            wreck: InspectedWreck,
            groupPiece: InspectedGroupPiece,
            edit: SubmitEdit,
            beginSelection: (kind, origin, purpose) => BeginSelection(kind, origin, trackPurpose: purpose),
            commands: (
                Refresh: () =>
                {
                    CheckFileVersion();
                    if (!FilePanel.Locked)
                    {
                        OutlinerGrouping.InvalidatePlaces();
                        BeginInspectRefresh();
                    }
                },
                RefreshSeveralModifications: () => severalModifications = SeveralModifications(Selected?.Identity),
                Inspect: () => Inspect(),
                ConfirmSelection: () => ConfirmSelection(),
                CancelSelection: () => CancelSelection(),
                ClearInspection: () => ClearInspection(),
                ConsumeChoice: DropWorldChoice,
                CancelPickedBinding: () => CancelPickedBinding(),
                DiscardSnap: () => DiscardSnap(),
                ReadNumericPlacement: () => ReadNumericPlacement()
            ),
            inspectCandidate: observation =>
            {
                CancelGizmo();
                InspectObservation(observation);
            },
            focus: (Focus, FocusPoint),
            select: SelectEntry,
            beginSnap: BeginSnap,
            changePlacementMode: ChangePlacementMode,
            reportSelectionProblem: text => selectionProblem = (text, StatusTone.Bad, false),
            setGizmoTool: tool =>
            {
                if (Interaction.Selection?.Pending != null)
                    return false;
                Interaction.SetGizmoMode(tool);
                WorldInputHooks.PlacementAction();
                return true;
            }
        );

    void OpenMilestones() =>
        CrossingConnections.LeaveCircuitEditor(() =>
        {
            if (Selected != null)
                ClearInspection();
            if (Selected != null)
                return;
            Outliner.ClearCrossingNode();
            Milestones.Show();
        });

    void InspectOn(SceneObservation entry, InspectorTab tab)
    {
        Interaction.ClearSnap();
        Selected = entry;
        Inspector.ActiveTab = tab;
        feedback.Inspecting(entry.Handle);
        feedback.View(Inspector.FeedbackView());
    }

    void SelectEntry(SceneObservation? entry)
    {
        CancelGizmo();
        Interaction.ClearSnap();
        if (inventory != null)
            Selected = InventoryPresentationState.CurrentSelection(inventory, entry);
        ReadPlacement();
    }

    internal bool Initialized { get; private set; }
    internal SceneObservation? Selected
    {
        get => inspected;
        set
        {
            if (value != null)
            {
                if (!ReferenceEquals(value.Handle, inspected?.Handle))
                    DropSelectionProblem();
                Milestones.Close();
            }
            inspected = value;
            Interaction.Selection?.Inspect(value);
        }
    }
    internal RequestQueue Requests => requests ?? (requests = new RequestQueue(feedback));
    WindowLock WindowLock => new(FilePanel.Kind, Duplicate.Open);

    [MemberNotNullWhen(true, nameof(Selected))]
    bool IsStarter => Selected != null && Selected.Identity.Structure == StarterPlacementScene.Structure;

    [MemberNotNullWhen(true, nameof(Selected))]
    internal bool IsPad => Selected != null && Selected.Identity.Structure == CrossingPadScene.Structure;

    bool IsManaged => Selected != null && attachment?.Session.IsManaged(Selected) == true;

    [MemberNotNullWhen(true, nameof(Selected))]
    bool Editable =>
        Selected != null
        && !IsManaged
        && ObjectOperations.EditableStructure(Selected.Identity.Structure)
        && Selected.Handle is GameObject;

    [MemberNotNullWhen(true, nameof(Selected))]
    bool HoldsConstructionSegments =>
        Selected != null
        && (
            Selected.Identity.Structure == ConstructionSceneryScene.Structure
            || (
                Selected.Identity.Structure == SceneObjects.Structure
                && Selected.Handle is GameObject root
                && ConstructionSegmentNative.On(root) != null
            )
        );

    internal void Initialize()
    {
        EnsureCollaborators();
        Outliner.LoadStoredWidth();
        Initialized = true;
        feedback.Describe = message =>
        {
            var outstanding = "";
            try
            {
                if (attachment != null)
                    outstanding = " Still to save: " + attachment.Outstanding();
            }
            catch { }
            string? file = null;
            try
            {
                file = attachment?.FileLabel;
            }
            catch { }
            return feedback.LogLine(message, Selected?.Identity.Path, file) + outstanding;
        };
        try
        {
            inMapEditor = ModScenePatchFiles.IsMapEditor;
            var parts = PrepareRuntime();
            if (inMapEditor)
            {
                inventory = NewInventory(parts.Native);
                var selection = new SpatialSelection(
                    parts.Native,
                    () => inventory?.Entries,
                    row =>
                        row != null
                        && Selected != null
                        && ReferenceEquals(row.Handle, Selected.Handle)
                        && TargetIdentity.SameObject(row.Identity, Selected.Identity)
                            ? InspectedGroupPiece(Selected)
                            : ReadGroupPiece(row)
                );
                Interaction.Start(selection);
                try
                {
                    inputRouter = gameObject.AddComponent<PointerInputRouter>();
                    inputRouter.Initialize(selection.WorldInput);
                    inputRouter.RefreshRegions = SyncInputRegions;
                    inputRouter.ResolveInspectionClick = point =>
                        presentation?.IsOpen == true && !Requests.Busy
                            ? selection.ResolveInspectionClick(point, presentation.WorldUiBounds())
                            : default;
                    inputRouter.ScrollChoiceList = selection.ScrollChoiceList;
                }
                catch (Exception e)
                {
                    var router = inputRouter;
                    if (router != null)
                        router.Release();
                    inputRouter = null;
                    Report(
                        "inspection-input",
                        "The patcher couldn't set up world selection: "
                            + PatcherLog.Reason(e, useBaseException: true)
                            + ". "
                            + PatcherLog.ReportToAuthor
                    );
                }
                try
                {
                    worldOverlay = OverlayCanvas.Create(transform, DrawWorldOverlay);
                }
                catch (Exception e)
                {
                    Report(
                        "world-overlay",
                        "The patcher couldn't set up world markers and frames: "
                            + PatcherLog.Reason(e, useBaseException: true)
                            + ". "
                            + PatcherLog.ReportToAuthor
                    );
                }
            }
            parts.Capabilities.Live = (target, identity) =>
                target is GameObject live
                && live != null
                && live.scene.IsValid()
                && live.scene.isLoaded
                && live.scene.name == identity.Scene
                && SceneHierarchy.PathOf(live.transform) == identity.Path;
            var registration = new FamilyRegistrationContext(parts.Capabilities, trackPlaced)
            {
                KnownReferrers = KnownReferrers,
                MarkerScene = parts.MarkerScene,
                MaskHandlers = maskHandlers,
                Report = (key, message) => Report(key, message),
                SetStatus = message => status = message,
            };
            maskHandlers.AddRange(ModFamilyRegistry.RegisterWorldCapabilities(registration));
            terrainWorld = registration.TerrainWorld;
            scene = registration.LocationSigns;
            groundMasks = registration.GroundMasks;
            groundMaskWorld = registration.GroundMaskWorld;
            crossingCoverageScene = registration.CrossingCoverageScene;
            crossingObjectScene = registration.CrossingObjectScene;
            try
            {
                parts.Capabilities.Tracks = trackPoses = new NativeTrackPoses();
            }
            catch (Exception e)
            {
                PatcherLog.Debug(
                    "The patcher couldn't prepare to place objects along tracks: "
                        + PatcherLog.Reason(e, useBaseException: true)
                );
            }
            PatcherLog.Debug(
                "Finished checking which changes the patcher can make in game version " + Application.version + "."
            );
            ApplyScenePatchFiles();
        }
        catch (Exception e)
        {
            status =
                "The patcher couldn't prepare to change scene objects: " + PatcherLog.Reason(e, useBaseException: true);
            Report("capability", status + ". " + PatcherLog.ReportToAuthor);
        }
    }

    internal PreparedRuntime PrepareRuntime()
    {
        EnsureCollaborators();
        if (prepared != null)
            return prepared;
        inMapEditor = ModScenePatchFiles.IsMapEditor;
        var native = new NativeInventory(
            () => scene != null,
            () => crossingCoverageScene,
            target => prepared?.Capabilities.CheckStarterCut(target) ?? default,
            target => attachment?.Session.SetsTrackLocation(target) == true
        );
        OutlinerGrouping.Scene = new OutlinerScene();
        var modObjects = new ModObjectWorld();
        var capabilities = new SceneCapabilities(ModScenePatchFiles.MapIds, native)
        {
            MapPatches = ModScenePatchFiles.MapPatchIds,
            Keys = TargetKeyCache.Of,
            Resolved = target => TargetKeyCache.Of(target),
            ModObjectWorld = modObjects,
            NativeObjects = new NativeMapObjects(),
            Milestones = steps.Milestones,
        };
        var early = new FamilyRegistrationContext(capabilities, trackPlaced)
        {
            GroundMasks = groundMasks,
            KnownReferrers = KnownReferrers,
        };
        maskHandlers.AddRange(ModFamilyRegistry.RegisterEarlyCapabilities(early));
        var engine = new PatchEngine(capabilities);
        if (inMapEditor)
            engine.AdditionalMarkerClaimSources = ModScenePatchFiles.DiscoverMarkerClaimSources;
        return prepared = new PreparedRuntime(
            engine,
            native,
            capabilities,
            new NativePatchDiagnostics(Report),
            early.MarkerScene,
            modObjects
        );
    }

    static TargetIdentity IdentityOf(Track.TrackMarker marker) =>
        new TargetIdentity(
            marker.gameObject.scene.name,
            SceneHierarchy.PathOf(marker.transform),
            SceneHierarchy.Get(marker.gameObject, TrackMarkerFamily.Milepost) == null
                ? TrackMarkerFamily.MarkerType
                : MilepostScene.Component
        );

    internal void RepairBeforeMarkerCheck(Track.TrackMarker marker)
    {
        var parts = PrepareRuntime();
        if (earlyRepairsFinished)
            return;
        var identity = IdentityOf(marker);
        var result = TrackMarkerFamily.DuringEnable(marker.gameObject, () =>
            parts.Runtime.BeforeNativeCheck(ModScenePatchFiles.Discover, identity, marker.gameObject)
        );
        if (result?.EarlyRouteUnavailable != null)
            PatcherLog.Debug(() => identity.Label + ". " + result.EarlyRouteUnavailable);
    }

    internal bool AwaitsModification(Track.TrackMarker marker) =>
        !loadPassFinished && PrepareRuntime().Runtime.Modifies(ModScenePatchFiles.Discover, IdentityOf(marker));

    internal void FinishLoadPass() => loadPassFinished = true;

    internal bool SettledByModification(Track.TrackMarker marker) =>
        prepared is { } parts && parts.Runtime.SettlesOffTrack(marker.gameObject);

    internal bool AccountsForMissing(string nativeObject) => prepared?.Runtime.AccountsForMissing(nativeObject) == true;

    internal int BeforeNewGameStart()
    {
        var parts = PrepareRuntime();
        var applied = 0;
        foreach (var mod in ModScenePatchFiles.Discover())
        {
            if (mod == null || mod.Error != null || !mod.Applicable)
                continue;
            try
            {
                applied += parts.Runtime.BeforeNewGameStart(mod.Json, mod.Source).Outcomes.Values.Count(o => o.Applied);
            }
            catch (Exception e)
            {
                PatcherLog.Warning(
                    Describe(
                        mod,
                        "The patcher couldn't place spawn points before the new game started: "
                            + PatcherLog.Reason(e, useBaseException: true),
                        toMaintainer: true
                    )
                );
            }
        }
        return applied;
    }

    internal void ApplyScenePatchFiles()
    {
        if (prepared is not { } parts)
            return;
        earlyRepairsFinished = true;
        parts.Runtime.HideUntilLinked(new HiddenMembers(drawingOnly: inMapEditor));
        if (terrainWorld != null)
        {
            try
            {
                terrainWorld.Rebind();
            }
            catch (Exception e)
            {
                Report(
                    "terrain-rebind",
                    "The patcher couldn't reconnect location signs to the loaded terrain: "
                        + PatcherLog.Reason(e, useBaseException: true)
                        + ". "
                        + WindowGuidance.ReloadMap
                        + " "
                        + PatcherLog.ReportToAuthor
                );
            }
        }
        editorToolsEdits = EditorToolsAccess.Connect(EditorToolsActed) is { } editorTools
            ? new EditorToolsEdits(editorTools, (key, message) => Report(key, message))
            : null;
        parts.Engine.EditorTools = editorToolsEdits;
        IReadOnlyList<LoadedScenePatchFile> scenePatchFiles;
        try
        {
            scenePatchFiles = parts.Runtime.ApplyLoaded(
                ModScenePatchFiles.Discover(),
                ModScenePatchFiles.IsMapEditor
                    ? null
                    : overlapNotices ?? (overlapNotices = new NativeOverlapNotices(() => LogWindow)),
                ModScenePatchFiles.Requirements()
            );
        }
        catch (Exception e)
        {
            Report(
                "discovery",
                "The patcher couldn't finish reading or applying the loaded mods' scene patch files: "
                    + PatcherLog.Reason(e, useBaseException: true).TrimEnd('.')
                    + ". "
                    + WindowGuidance.ReloadMap
                    + " "
                    + PatcherLog.ReportToAuthor
            );
            return;
        }
        string[]? maps = null;
        try
        {
            maps = ModScenePatchFiles.MapIds();
        }
        catch { }
        foreach (var scenePatchFile in scenePatchFiles)
        {
            var mod = scenePatchFile.Mod;
            try
            {
                scenePatchFile.WriteLog(LoadAttempt.Number, maps);
            }
            catch { }
            try
            {
                if (scenePatchFile.PresentationError != null)
                    PatcherLog.Warning(Describe(mod, scenePatchFile.PresentationError, toMaintainer: true));
                if (scenePatchFile.Result == null)
                {
                    if (mod.Error != null)
                        EditedScenePatchFileDiagnostic(mod, Describe(mod, mod.Error));
                    continue;
                }
                var result = scenePatchFile.Result;
                if (result.Error != null)
                {
                    if (result.MapEditorOnly)
                        EditedScenePatchFileDiagnostic(mod, Describe(mod, result.Error));
                    continue;
                }
                foreach (var item in result.Outcomes)
                {
                    if (!item.Value.Applied && item.Value.MapEditorOnly)
                        EditedScenePatchFileDiagnostic(
                            mod,
                            Describe(mod, item.Key + ": " + item.Value.Error),
                            result.EntryOf(item.Key)
                        );
                }
            }
            catch (Exception e)
            {
                PatcherLog.Warning(
                    Describe(
                        mod,
                        "The patcher couldn't finish reporting the problems in this scene patch file: "
                            + PatcherLog.Reason(e, useBaseException: true),
                        toMaintainer: true
                    )
                );
            }
        }
        status = "Scene patch files processed. " + (scene?.Status ?? "");
    }

    string? ListedName(TargetIdentity target) =>
        inventory?.Entries.FirstOrDefault(entry => TargetIdentity.SameObject(entry.Identity, target)) is { } row
            ? OutlinerGrouping.ListedName(inventory.Entries, row).Name
            : null;

    void TakePlacesOfEditorTools(SceneInventory current)
    {
        var placed = new HashSet<object>(
            placedByEditorTools
                .Where(target => target != null)
                .SelectMany(target => target.GetComponentsInChildren<Transform>(true))
                .Select(part => part.gameObject)
        );
        foreach (
            var (before, now) in current.TakePlaces(entry =>
                placed.Contains(entry.Handle) && NativeInventory.Moved(entry)
            )
        )
            KeepSelection(current, before, now);
    }

    void EditorToolsActed(EditorToolsKind kind)
    {
        if (inventory != null && editorToolsEdits != null)
            placedByEditorTools.UnionWith(editorToolsEdits.Placed(kind).OfType<GameObject>());
        if (attachment == null)
        {
            prepared?.Runtime.EditorToolsActed(kind);
            return;
        }
        var changed = attachment.Session.EditorToolsActed(kind);
        if (changed.Count == 0)
            return;
        moved.AddRange(changed.Where(target => !moved.Any(known => ReferenceEquals(known, target))));
        feedback.HistoryMoved();
    }

    static string Describe(LoadedMod loaded, string message, bool toMaintainer = false) =>
        ScenePatchFileReport.Line(loaded.Source, message, Version, toMaintainer);

    internal void ReportWorld(string message) => Report("world", message);

    sealed class SessionDiagnostic(string text, bool ofEditedMod = false, ModificationEntry? modification = null)
    {
        internal string Text { get; } = text;
        internal bool OfEditedMod { get; } = ofEditedMod;
        internal ModificationEntry? Modification { get; } = modification;
    }

    void AddMapEditorDiagnostic(string message, bool ofEditedMod = false, ModificationEntry? modification = null)
    {
        if (inMapEditor && !diagnostics.Any(known => known.Text == message))
            diagnostics.Add(new SessionDiagnostic(message, ofEditedMod, modification));
    }

    void EditedScenePatchFileDiagnostic(LoadedMod mod, string message, ModificationEntry? modification = null) =>
        AddMapEditorDiagnostic(message, mod.EditTarget, mod.EditTarget ? modification : null);

    string[] ShownDiagnostics() =>
        diagnostics
            .Where(diagnostic => attachment?.Session.Outdated(diagnostic.Modification) != true)
            .Select(diagnostic => diagnostic.Text)
            .ToArray();

    void ReplaceEditedDiagnostics(ScenePatchFileResult? applied)
    {
        diagnostics.RemoveAll(diagnostic => diagnostic.OfEditedMod);
        if (applied == null)
            return;
        string mod;
        try
        {
            mod = ModScenePatchFiles.EditedModId();
        }
        catch
        {
            mod = "Edited mod";
        }
        var messages =
            applied.Error != null
                ? new[]
                {
                    (
                        mod + " scene patch file not applied. " + EditReasons.Sentence(applied.Error),
                        (ModificationEntry?)null
                    ),
                }
                : applied
                    .Outcomes.Where(o => !o.Value.Applied)
                    .Select(o =>
                        (
                            mod + "/" + o.Key + " not applied. " + EditReasons.Sentence(o.Value.Error),
                            applied.EntryOf(o.Key)
                        )
                    );
        foreach (var (message, modification) in messages)
            AddMapEditorDiagnostic(message, ofEditedMod: true, modification);
    }

    void Report(string key, string message, string originator = LoadedMod.PatcherId)
    {
        if (!reported.Add(key))
            return;
        diagnostics.Add(new SessionDiagnostic(message));
        status = message;
        LogWindow.Warning(key, originator, message);
    }

    void Attach()
    {
        if (!inMapEditor || prepared is not { } parts)
            return;
        var controller = Game.MapEditor.MapEditorController.Shared;
        var found = controller == null ? null : controller.MapEditor;
        if (ReferenceEquals(found, attachedMapEditor))
        {
            if (found != null)
                Present();
            return;
        }
        presentation?.Dispose();
        presentation = null;
        Interaction.Selection?.Cancel();
        selectionProblem = null;
        Interaction.ClearSnap();
        Detach();
        attachedMapEditor = found;
        presentationSnapshot = null;
        presentationFailed = false;
        if (found == null)
            return;
        Present();
        if (MapEditorEditingHooks.Installation.HasFailed)
        {
            editingStatus = MapEditorEditingHooks.Installation.Reason;
            return;
        }
        try
        {
            attachment = new MapEditorAttachment(parts.Engine, found);
            MapEditorEditingHooks.Attach(found, attachment.Manager, attachment);
            attachment.VersionChanged = VersionChanged;
            attachment.SaveRefused = check =>
            {
                feedback.Refuse(SavePlace, "Save", check.Reason);
                var alert = FilePanelState.SaveRefusalAlert(
                    presentation != null && presentation.IsOpen,
                    check.Reason,
                    check.FileVersion && attachment.Session.VersionState == FileVersionState.Changed
                );
                if (alert != null)
                    global::UI.Common.ModalAlertController.PresentOkay(alert.Value.Title, alert.Value.Message);
            };
            attachment.SaveAllowed = () => feedback.ClearPlace(SavePlace);
            attachment.Session.Replayed = identity => replayed.Add(identity);
            attachment.Session.ListedName = ListedName;
            attachment.Session.HistoryNotice = feedback.QueueHistoryNotice;
            attachment.Session.ModObjectsChanged = ModObjectsChanged;
            ModScenePatchFiles.Written = text => lastReadFiles.Written(ModScenePatchFiles.EditedModId(), text);
            filled = false;
            Interaction.Attach(
                new SnapController(attachment.Session, parts.Capabilities, new NativeSnapScene(parts.Native))
            );
            editingStatus = attachment.Session.BlockedState ?? ReadyStatus(attachment);
            attachment.RefreshChrome();
        }
        catch (Exception e)
        {
            editingStatus = "Editing unavailable: " + PatcherLog.Reason(e, useBaseException: true);
        }
    }

    static string ReadyStatus(MapEditorAttachment attached) =>
        "Editing ready for "
        + FilePanelState.ShownPath(attached.PatchPath, System.IO.Path.GetDirectoryName(Application.dataPath));

    void Present()
    {
        if (inputRouter == null || presentation != null || presentationFailed)
            return;
        inputRouter.Renew();
        if (inputRouter.RenewProblem != null)
            Report(
                "inspection-input-renew",
                "The patcher couldn't set up world selection after the Map Editor reloaded: "
                    + inputRouter.RenewProblem
                    + ". "
                    + PatcherLog.ReportToAuthor
            );
        if (presentation != null || !inputRouter.Available || presentationFailed)
            return;
        try
        {
            presentation = new NativePresentation(
                Inspector.DrawWindow,
                WindowClosed,
                new NativeUiAccess(
                    UiAccess.LoadImage,
                    UiAccess.TooltipCalloutGroup,
                    UiAccess.IsTooltipVisible,
                    window => UiAccess.TryNotifyWindowPositioned(window, out _),
                    ClickedTooltips.Own,
                    ClickedTooltips.Release
                )
            );
            presentation.PartialRefresh = Inspector.TryPartialRefresh;
            presentation.ResetRequested = ResetLayout;
            presentation.CancelEdit = () => CancelRequest("you canceled before the edit ran");
            presentation.CompactSwitched = CompactWindow.LogSwitch;
            presentation.AutoOpenReady = SessionReady;
            presentation.Logged = line => PatcherLog.Debug(line);
            presentation.Details = builder =>
                Ui.ScrollBody(
                    builder,
                    120,
                    content =>
                        Inspector.DrawSession(
                            content,
                            (status, scene?.Status, reloadRequirement, scenePatchFileInspection, ShownDiagnostics())
                        ),
                    keepPosition: false
                );
            presentation.Help = (builder, region) =>
                Ui.ScrollBody(
                    builder,
                    80,
                    content => HelpCatalog.Draw(content, region, Ui, ResetLayout),
                    keepPosition: false
                );
            if (presentation.TitleIconProblem != null)
                PatcherLog.Debug(
                    "Scene Patcher couldn't set up the title bar icon for Reset layout or Session details: "
                        + presentation.TitleIconProblem
                );
            if (presentation.TitleHelpProblem != null)
                PatcherLog.Debug(
                    "Scene Patcher couldn't set up the help button in the title bar: " + presentation.TitleHelpProblem
                );
            if (attachment != null)
                presentation.SetFileLock(FilePanel.Kind);
        }
        catch (Exception e)
        {
            presentation = null;
            presentationFailed = true;
            Report(
                "inspection-presentation",
                "The Scene Patcher window couldn't open: "
                    + PatcherLog.Reason(e, useBaseException: true).TrimEnd('.')
                    + ". "
                    + WindowGuidance.ReloadMapEditor
                    + " "
                    + PatcherLog.ReportToAuthor
            );
            PatcherLog.Debug(() => PatcherLog.ExceptionDetail + e);
        }
    }

    void WindowClosed()
    {
        CancelSteppedRefresh();
        Guided.Cancel();
        CancelGizmo();
        CancelSelection(windowClosed: true);
        InterruptRequest(WindowClosedReason);
    }

    const string WindowClosedReason = "the window was closed before the request ran";

    static bool SessionReady()
    {
        try
        {
            var state = Game.State.StateManager.Shared;
            return state == null || state.IsSessionReady;
        }
        catch
        {
            return true;
        }
    }

    void Detach()
    {
        CancelSteppedRefresh();
        reloadRequirement = null;
        var parts = collaborators;
        parts?.Duplicate.Detach();
        parts?.Milestones.Reset();
        steps.Leave();
        milestoneView = new MilestoneView();
        viewReset = ViewReset.AllCompleted;
        steppedLink = null;
        milestoneRereadFrame = 0;
        presentation?.SetFileLock(FilePanelState.Kind.None);
        parts?.Guided.Cancel();
        parts?.Interaction.Detach();
        parts?.PadBinding.Cancel();
        InterruptRequest("you left the Map Editor before the request ran");
        Requests.ObserveTerrain(false);
        Requests.Refreshed();
        pendingEditDrafts = null;
        ShowEditBusy();
        ModScenePatchFiles.Written = null;
        if (attachment == null)
            return;
        MapEditorEditingHooks.Detach(attachment);
        attachment.Dispose();
        attachment = null;
    }

    void SyncInputRegions()
    {
        if (inputRouter == null)
            return;
        var openWindow = presentation is { IsOpen: true } window ? window : null;
        var open = openWindow != null;
        inputRouter.SetRegions(
            open,
            openWindow?.PanelBounds ?? Rect.zero,
            presentation == null ? Rect.zero : presentation.EntryBounds
        );
        inputRouter.ChoiceListBounds =
            open && !Requests.Busy && Interaction.Selection != null ? Interaction.Selection.ChoiceListBounds : default;
        var pendingInspectOnly = Interaction.Selection?.Pending?.InspectOnly == true;
        var pendingEdit = Interaction.Selection?.Pending != null && !pendingInspectOnly;
        var padBlocks = open && PadBinding.EditBlocks();
        PadDistanceGizmo.Blocking = padBlocks;
        var gizmoShown = Interaction.GizmoShown || padBlocks;
        if (
            worldEditActionOpen
            && (
                !open
                || worldEditActionTab != Inspector.ActiveTab
                || worldEditActionMode != Inspector.PlacementMode
                || !ReferenceEquals(worldEditActionTarget, Selected?.Handle)
            )
        )
            EndWorldEditAction();
        ReleaseUnchangedNumericEdit();
        var placing = Duplicate.Placing;
        inputRouter.WorldPicking = open && (pendingEdit || placing);
        inputRouter.WorldInspecting = open && pendingInspectOnly;
        inputRouter.WorldEditing = open && (Requests.Busy || pendingEdit || worldEditActionOpen || placing);
        inputRouter.GizmoShown = open && gizmoShown;
        var placement = Inspector.ActiveTab == InspectorTab.Placement;
        var connections = Inspector.ActiveTab == InspectorTab.Connections;
        var recheckingStandingGizmo = Interaction.GizmoHolding && Requests.Kind == RequestKind.Gizmo;
        WorldInputHooks.GizmoEditOpen =
            open
            && (placement || connections)
            && (
                pendingEdit
                || worldEditActionOpen
                || placing
                || Requests.Busy && !recheckingStandingGizmo
                || connections && Inspector.FieldEdited
            );
        var gizmoTarget =
            open
            && !Guided.Enabled
            && Selected != null
            && (placement && Inspector.PlacementMode == SupportedEdits.GizmoMode && !IsPad || connections && IsPad)
                ? Selected.Handle
                : null;
        WorldInputHooks.PlacementContext(gizmoTarget);
    }

    void BeginWorldEditAction()
    {
        worldEditActionOpen = true;
        worldEditActionTab = Inspector.ActiveTab;
        worldEditActionMode = Inspector.PlacementMode;
        worldEditActionTarget = Selected?.Handle;
    }

    void EndWorldEditAction()
    {
        worldEditActionOpen = false;
        worldEditActionTab = null;
        worldEditActionTarget = null;
        numericEditField = null;
    }

    internal void BeginNumericWorldEdit(TMP_InputField field)
    {
        BeginWorldEditAction();
        numericEditField = field;
        numericEditFocusFrame = Time.frameCount;
    }

    void ReleaseUnchangedNumericEdit()
    {
        if (ReferenceEquals(numericEditField, null))
            return;
        var focused =
            numericEditField != null && (numericEditField.isFocused || numericEditFocusFrame == Time.frameCount);
        if (!WindowInput.NumericEditBlocksWorld(focused, placementFields, focused ? null : CurrentPlacement()))
            EndWorldEditAction();
        if (!focused)
            numericEditField = null;
    }

    void ModObjectsChanged()
    {
        feedback.Refreshed();
        OwnChange();
        fullRefresh = true;
        refreshTarget = null;
        refreshFrame = Time.frameCount + 2;
        inventory?.CancelFreshnessCheck();
    }

    void RefreshAfterEdit(EditDrafts? drafts, FeedbackPlace? placementPlace = null, SceneObservation? entry = null)
    {
        refreshFrame = Time.frameCount + 2;
        refreshTarget = entry ?? Selected;
        pendingEditDrafts = drafts;
        placementFeedbackPlace = placementPlace;
        Requests.WaitForRefresh();
        inventory?.CancelFreshnessCheck();
    }

    void ReportPartMembership(FeedbackPlace? place, SceneObservation? before, SceneObservation? after)
    {
        if (
            place == null
            || before == null
            || after == null
            || !ReferenceEquals(before.Handle, after.Handle)
            || before.SeparatePart == after.SeparatePart
        )
            return;
        var entries = inventory?.Entries;
        if (after.SeparatePart && after.SeparateFrom is { } from && OutlinerGrouping.SplitFromDissolved(entries, after))
        {
            var group = from.Substring(from.LastIndexOf('/') + 1);
            feedback.AddNotice(
                place,
                "This part is outside its group's range, so "
                    + group
                    + " is no longer a group. Its parts are now listed on their own.",
                StatusTone.Plain
            );
            return;
        }
        feedback.AddNotice(
            place,
            after.SeparatePart
                ? "This part is outside its group's range. Scene Patcher now treats it as a separate part."
                : "This part is within its group's range again. It now belongs to the group.",
            StatusTone.Plain
        );
    }

    ReferenceScan? KnownReferrers() =>
        inMapEditor && inventory != null && !inventory.IsStale && (running || Compared())
            ? NativeInventory.LastReferrers
            : null;

    void InspectObservation(SceneObservation observation)
    {
        if (!Guided.Select(observation))
            return;
        var entry =
            inventory == null ? null
            : inventory.Entries.Any(e => ReferenceEquals(e, observation)) ? observation
            : InventoryPresentationState.CurrentSelection(inventory, observation);
        void InspectIt()
        {
            Outliner?.ScrollToNextSelection();
            presentation?.RequestRefresh();
            if (entry != null)
            {
                Interaction.ClearSnap();
                Selected = entry;
            }
            else
            {
                Selected = observation;
                Inspect();
            }
            ReadPlacement();
        }
        if (ReferenceEquals(Selected?.Handle, observation.Handle))
            InspectIt();
        else
            CrossingConnections.LeaveCircuitEditor(InspectIt);
    }

    bool Compared() =>
        inventory != null
        && !inventory.IsStale
        && comparedKey != null
        && comparedKey == ChangeStamp()
        && Time.unscaledTime - comparedAt < ComparedSeconds;

    void Step(SceneInventory checkedInventory, double budget)
    {
        if (!checkedInventory.CheckInProgress)
            passKey = ChangeStamp();
        var before = checkedInventory.CompletedPasses;
        inventoryCheckClock.Restart();
        checkedInventory.AdvanceFreshnessCheck(() => inventoryCheckClock.Elapsed.TotalMilliseconds < budget);
        if (checkedInventory.CompletedPasses != before)
        {
            comparedKey = passKey;
            comparedAt = Time.unscaledTime;
        }
    }

    void OwnChange()
    {
        var now = ChangeStamp();
        if (comparedKey != null && comparedKey == idleKey)
            comparedKey = now;
        idleKey = now;
        lastReadFiles.Edited();
    }

    void ReobserveMarkerIdHolders(SceneObservation before, SceneObservation after)
    {
        if (inventory == null)
            return;
        foreach (var holder in InventoryPresentationState.OtherMarkerIdHolders(inventory.Entries, before, after))
        {
            if (!inventory.Entries.Any(e => ReferenceEquals(e, holder)))
                continue;
            var updated = inventory.ReobserveRelated(holder);
            if (updated != null)
                KeepSelection(inventory, holder, updated);
        }
    }

    void KeepSelection(SceneInventory current, SceneObservation before, SceneObservation updated)
    {
        if (ReferenceEquals(Selected, before))
            Selected = updated;
        else if (Selected != null && !current.Entries.Any(e => ReferenceEquals(e, Selected)))
            Selected = InventoryPresentationState.CurrentSelection(current, Selected);
    }

    void FollowMilestoneView()
    {
        var open = presentation is { IsOpen: true };
        var listed = open && Outliner.ShowsMilestones;
        var milestone = open ? Inspector.ShownLink.Milestone : null;
        if (listed || milestone != steppedLink)
            steppedLink = null;
        var viewing = listed || steppedLink != null;
        var follows = listed && milestone != null && milestoneView.Select(milestone);
        try
        {
            if ((follows || viewing != steps.Viewing) && (viewing ? ShowMilestones() : steps.Leave()))
                MilestoneStepped();
            else if (listed)
                ReadViewReset();
        }
        catch (Exception e)
        {
            milestoneViewFailures.Warning(
                PatcherLog.Reason(e, useBaseException: true),
                "The patcher couldn't show the milestones at the moments you set. " + PatcherLog.ReportToAuthor,
                e
            );
        }
        if (milestone != null && StepRow.Outdated(milestone))
            presentation?.RequestRefresh();
    }

    bool ShowMilestones(params IEnumerable<string> changed) =>
        steps.Show(milestoneView.Shown(Milestones.ReadOrder(), steps.Milestones.Viewed.Keys.Concat(changed)));

    void ShowStep(string milestone, ShownMoment moment)
    {
        steppedLink = milestone;
        milestoneView.Select(milestone);
        milestoneView.Set(milestone, moment);
        ShowStepped(milestone);
    }

    void ResetMilestones()
    {
        milestoneView.ResetAll();
        ShowStepped(steps.Milestones.NotCompleted());
    }

    void SetGameOrder(bool on)
    {
        milestoneView.GameOrder = on;
        ShowStepped();
    }

    void ShowStepped(params IEnumerable<string> changed)
    {
        try
        {
            ShowMilestones(changed);
        }
        finally
        {
            MilestoneStepped();
        }
    }

    void MilestoneStepped()
    {
        prepared?.Runtime.UpdateLinkedObjects();
        CancelSteppedRefresh();
        inventory?.CancelFreshnessCheck();
        milestoneRereadFrame = Time.frameCount + 2;
        ReadViewReset();
    }

    void ReadViewReset() =>
        viewReset = milestoneView.ResetOf(Milestones.ReadOrder(), steps.Milestones.NotCompleted().ToArray());

    void LateUpdate()
    {
        if (prepared != null)
            CrossingMastBells.Update();
        presentation?.PauseTooltip();
    }

    void OnApplicationFocus(bool focused)
    {
        applicationFocused = focused;
        if (focused)
            fileCheckAfterFocus = true;
    }

    void CheckFileVersion()
    {
        if (attachment == null)
            return;
        try
        {
            var session = attachment.Session;
            session.CheckFileVersion();
            var changed = feedback.ObserveFileVersion(session.FileVersionSnapshot);
            if (session.ImportOutdated)
            {
                session.ImportOutdated = false;
                feedback.Report(FilePanel.ImportPlace, FilePanelState.ImportOutdated, StatusTone.Plain);
                changed = true;
            }
            if (changed)
                VersionChanged();
        }
        catch (Exception e)
        {
            attachment.Fault.Fail(
                EditingFailure.FileCheck,
                PatcherLog.Reason(e, useBaseException: true),
                attachment.FileLabel
            );
        }
    }

    void VersionChanged()
    {
        if (attachment != null)
            feedback.ObserveFileVersion(attachment.Session.FileVersionSnapshot);
        var fileLock = FilePanel.Kind;
        if (fileLock != FilePanelState.Kind.None)
        {
            Duplicate.End();
            CancelGizmo();
            Interaction.ClearSnap();
            Interaction.Selection?.Cancel();
            InterruptRequest(FilePanelState.Reason(fileLock));
            EndWorldEditAction();
            presentation?.ClearFocus();
            ReadPlacement();
        }
        presentation?.SetFileLock(fileLock);
        attachment?.RefreshChrome();
        presentation?.RequestRefresh();
    }

    void Update()
    {
        logWindow?.Flush();
        ClickedTooltips.Tick();
        if (!Initialized || prepared == null)
            return;
        GroupWorld.Tick();
        GroupWorld.ReportCulling();
        if (Time.unscaledTime >= nextLinkUpdate)
        {
            nextLinkUpdate = Time.unscaledTime + 0.25f;
            prepared.Runtime.UpdateLinkedObjects();
            prepared.Runtime.CompleteMarkedMilestones();
            if (attachment != null)
                MissingObjectWarnings.FollowEdits();
            FollowMilestoneView();
        }
        var focused = Application.isFocused;
        if (focused && !applicationFocused)
            fileCheckAfterFocus = true;
        applicationFocused = focused;
        if (Requests.Pending && !(presentation != null && presentation.IsOpen))
            InterruptRequest(WindowClosedReason);
        RemoveResultsBeforeRequestReports();
        if (Requests.Pending)
        {
            bool ready;
            if (
                queuedKey != ChangeStamp()
                || inventory is not { IsStale: false } checking
                || queuedCompared
                || checking.CompletedPasses > queuedPasses
            )
                ready = true;
            else
            {
                Step(checking, EditCheckBudgetMs);
                ready = checking.IsStale || checking.CompletedPasses > queuedPasses;
            }
            if (ready)
            {
                running = true;
                try
                {
                    TrackEditTerrain(Requests.Run);
                }
                finally
                {
                    running = false;
                }
                presentation?.RequestRefresh();
            }
        }
        if (refreshFrame != 0 && Time.frameCount >= refreshFrame && !Input.GetMouseButton(0))
        {
            refreshFrame = 0;
            var edited = refreshTarget;
            refreshTarget = null;
            var drafts = pendingEditDrafts;
            pendingEditDrafts = null;
            var place = placementFeedbackPlace;
            placementFeedbackPlace = null;
            try
            {
                SceneObservation? updated = null;
                if (!fullRefresh && inventory is { } current && edited != null)
                {
                    updated = current.ReobserveRelated(edited);
                    if (updated != null)
                    {
                        KeepSelection(current, edited, updated);
                        ReobserveMarkerIdHolders(edited, updated);
                    }
                }
                fullRefresh = false;
                if (updated == null)
                    Inspect(preserveFeedback: true);
                ReportPartMembership(place, edited, updated ?? Selected);
                Duplicate.InspectPlaced();
                ReadPlacement();
                RestoreEditDrafts(drafts);
            }
            finally
            {
                Requests.Refreshed();
                presentation?.RequestRefresh();
            }
        }
        FollowGroupModels();
        if ((replayed.Count != 0 || moved.Count != 0 || placedByEditorTools.Count != 0) && replayFrame == 0)
        {
            replayFrame = Time.frameCount + 2;
            if (replayed.Count != 0 || moved.Count != 0)
                OwnChange();
            inventory?.CancelFreshnessCheck();
        }
        if (replayFrame != 0 && Time.frameCount >= replayFrame)
        {
            replayFrame = 0;
            var inspectedBeforeReplay = Selected;
            if (inventory != null)
                foreach (var identity in replayed.ToArray())
                {
                    var entry = inventory.Entries.FirstOrDefault(e => TargetIdentity.SameObject(e.Identity, identity));
                    if (entry == null)
                        continue;
                    var updated = inventory.ReobserveRelated(entry);
                    if (updated != null)
                    {
                        KeepSelection(inventory, entry, updated);
                        ReobserveMarkerIdHolders(entry, updated);
                    }
                }
            var replayRefreshedSelection = !ReferenceEquals(Selected, inspectedBeforeReplay);
            if (inventory != null)
                foreach (var handle in moved.ToArray())
                foreach (var entry in inventory.Entries.Where(e => ReferenceEquals(e.Handle, handle)).ToArray())
                {
                    if (!inventory.Entries.Any(e => ReferenceEquals(e, entry)))
                        continue;
                    var updated = inventory.ReobserveRelated(entry);
                    if (updated != null)
                        KeepSelection(inventory, entry, updated);
                }
            if (inventory != null && placedByEditorTools.Count != 0)
                TakePlacesOfEditorTools(inventory);
            if (!ReferenceEquals(Selected, inspectedBeforeReplay))
                ReadPlacement();
            if (replayRefreshedSelection)
                CrossingConnections.ReadOpenAfterReplay();
            if (IsManaged)
            {
                Duplicate.End();
                Guided.Leave();
                CancelGizmo();
                DiscardSnap();
            }
            replayed.Clear();
            moved.Clear();
            placedByEditorTools.Clear();
            presentation?.RequestRefresh();
        }
        if (
            milestoneRereadFrame != 0
            && Time.frameCount >= milestoneRereadFrame
            && presentation is { IsOpen: true }
            && inventory is { RefreshInProgress: false }
        )
            BeginInspectRefresh(preserveFeedback: true);
        if (inventory != null && inventory.RefreshInProgress)
        {
            if (presentation == null || !presentation.IsOpen)
                CancelSteppedRefresh();
            else if (!Requests.Pending && !Interaction.GizmoActive && !PadBinding.Dragging)
                StepRefresh(EditCheckBudgetMs);
        }
        if (
            !filled
            && attachment != null
            && inventory != null
            && presentation != null
            && presentation.IsOpen
            && inventory.Entries.Count == 0
            && refreshFrame == 0
            && !inventory.RefreshInProgress
        )
        {
            filled = true;
            BeginInspectRefresh(
                preserveFeedback: false,
                after: () =>
                {
                    Duplicate.InspectPlaced();
                    ReadPlacement();
                },
                initial: true
            );
        }
        var fieldFocused = presentation != null && presentation.FieldFocused;
        var escapable =
            Requests.Busy
            || !fieldFocused
                && (
                    Interaction.Selection?.Pending != null
                    || Interaction.GizmoActive
                    || PadBinding.Dragging
                    || Interaction.GizmoJustEnded
                    || EscapeGizmo()
                    || EscapeSnap()
                    || Duplicate.Placing
                );
        if (escapable != escapeHeld)
            try
            {
                if (escapable)
                    UiAccess.RegisterTransientEscapeHandler(HandleEscape);
                else
                    UiAccess.UnregisterTransientEscapeHandler();
                escapeHeld = escapable;
            }
            catch (Exception e)
            {
                escapeHeld = escapable;
                PatcherLog.Debug(
                    "Escape handling for the world choice and the gizmo is unavailable: "
                        + PatcherLog.Reason(e, useBaseException: true)
                );
            }
        try
        {
            Attach();
        }
        catch (Exception e)
        {
            editingStatus = "Editing unavailable: " + PatcherLog.Reason(e, useBaseException: true);
        }
        if (fileCheckAfterFocus && applicationFocused && attachment != null)
        {
            fileCheckAfterFocus = false;
            CheckFileVersion();
        }
        if (attachment != null && Time.unscaledTime >= nextFileVersionCheck)
        {
            nextFileVersionCheck = Time.unscaledTime + 2f;
            CheckFileVersion();
        }
        MapEditorReload.Poll(attachment);
        UpdateShownDefinitions();
        if (attachment != null && Time.unscaledTime >= nextReloadCheck)
        {
            reloadRequirement = attachment.Session.ReloadRequirement;
            nextReloadCheck = Time.unscaledTime + 1f;
        }
        var openWindow = presentation is { IsOpen: true } openNow ? openNow : null;
        bool open = openWindow != null;
        var entryStatus = ReloadAdvisor.EntryStatus(open, reloadRequirement);
        presentation?.SetEntryStatus(entryStatus.Caption, entryStatus.Reason);
        if (!open)
            CancelGizmo();
        SyncInputRegions();
        Duplicate.Tick(open);
        var router = inputRouter;
        var inspectionClick = router == null ? null : router.InspectionClick;
        var worldClick = router == null ? null : router.WorldClick;
        if (
            openWindow != null
            && !Requests.Busy
            && Interaction.Selection is { Pending: PendingSelection pending } selection
        )
        {
            Action? choose =
                pending.InspectOnly ? inspectionClick
                : worldClick is Vector2 at ? () => selection.Pick(at, openWindow.WorldUiBounds())
                : null;
            if (choose != null)
                try
                {
                    choose();
                    selectionProblem = null;
                }
                catch (Exception e)
                {
                    selection.Pending?.ClearOffers();
                    selectionProblem = (
                        "The patcher couldn't make a selection where you clicked. "
                            + PatcherLog.Reason(e, useBaseException: true).TrimEnd('.', ' ')
                            + ".",
                        StatusTone.Bad,
                        false
                    );
                }
        }
        if (inMapEditor && open && inventory != null)
        {
            if (HistoryMovedSinceLastUpdate())
            {
                idleKey = ChangeStamp();
                urgentCheck = true;
                nextInventoryCheck = 0;
            }
            feedback.FlushHistoryNotice();
            var previewing = Interaction.GizmoActive || PadBinding.Dragging;
            if (previewing)
                inventory.CancelFreshnessCheck();
            if (
                !Requests.Pending
                && !previewing
                && refreshFrame == 0
                && replayFrame == 0
                && milestoneRereadFrame == 0
                && !inventory.RefreshInProgress
                && (inventory.CheckInProgress || Time.unscaledTime >= nextInventoryCheck)
                && (urgentCheck || Time.frameCount % 3 == 0)
            )
            {
                Step(inventory, urgentCheck ? EditCheckBudgetMs : InventoryCheckBudgetMs);
                if (!inventory.CheckInProgress)
                {
                    nextInventoryCheck = Time.unscaledTime + 5f;
                    urgentCheck = false;
                }
            }
            if (Time.unscaledTime >= nextDefinitionCheck)
            {
                nextDefinitionCheck = Time.unscaledTime + 2f;
                try
                {
                    lastReadFiles.Compare(ModScenePatchFiles.DiscoverEditedMod());
                }
                catch
                {
                    lastReadFiles.Unreadable();
                }
            }
        }
        else
            inventory?.CancelFreshnessCheck();
        if (inventory != null && inventory.IsStale != staleLogged)
        {
            staleLogged = inventory.IsStale;
            if (staleLogged)
                PatcherLog.Debug("Scene inventory became stale: " + inventory.StaleReason);
        }
        UpdateFollowingAndPads();
        var surfaceKey = ChangeStamp();
        if (surfaceKey != surfaceStamp)
        {
            surfaceStamp = surfaceKey;
            Interaction.Selection?.ClearSurface();
        }
        var terrainReadFailed = false;
        if (scene != null)
            try
            {
                scene.Poll();
                foreach (var failure in scene.Failures)
                    Report(
                        "terrain/" + LocationSignFamily.Label(failure.Key) + "/" + failure.Value.Error,
                        "Terrain output for "
                            + LocationSignFamily.Label(failure.Key)
                            + " didn't complete: "
                            + failure.Value.Error
                            + ". Completed: "
                            + JoinItems(failure.Value.Completed)
                            + ". Outstanding: "
                            + JoinItems(failure.Value.Outstanding)
                            + ". "
                            + WindowGuidance.PlacementKeptUntilReload
                            + " "
                            + PatcherLog.ReportToAuthor
                    );
            }
            catch (Exception e)
            {
                terrainReadFailed = true;
                Report(
                    "terrain",
                    "The patcher couldn't check the terrain affected by the changes. "
                        + WindowGuidance.ReloadMapBeforeRetrying
                        + " "
                        + EditReasons.Sentence(PatcherLog.Reason(e, useBaseException: true))
                        + " "
                        + PatcherLog.ReportToAuthor
                );
            }
        if (groundMasks != null)
            try
            {
                groundMasks.Poll();
                foreach (var failure in groundMasks.Failures)
                {
                    var label =
                        failure.Key is GameObject movedObj && movedObj != null
                            ? SceneHierarchy.PathOf(movedObj.transform)
                            : "an unloaded object";
                    Report(
                        "terrain/" + label + "/" + failure.Value.Error,
                        "Terrain output for "
                            + label
                            + " didn't complete: "
                            + failure.Value.Error
                            + ". Completed: "
                            + JoinItems(failure.Value.Completed)
                            + ". Outstanding: "
                            + JoinItems(failure.Value.Outstanding)
                            + ". "
                            + WindowGuidance.PlacementKeptUntilReload
                            + " "
                            + PatcherLog.ReportToAuthor
                    );
                }
            }
            catch (Exception e)
            {
                terrainReadFailed = true;
                Report(
                    "terrain-masks",
                    "The patcher couldn't check the terrain affected by a ground mask. "
                        + WindowGuidance.ReloadMapBeforeRetrying
                        + " "
                        + EditReasons.Sentence(PatcherLog.Reason(e, useBaseException: true))
                        + " "
                        + PatcherLog.ReportToAuthor
                );
            }
        if (Requests.WaitingForTerrain)
        {
            Requests.ObserveTerrain(!terrainReadFailed && TerrainWorkingSince(editTerrain));
            if (terrainReadFailed)
                feedback.AddNotice(
                    TerrainPlace,
                    "Couldn't verify the terrain update. " + WindowGuidance.ReloadMapBeforeRetrying,
                    StatusTone.Plain
                );
        }
        ShowEditBusy();
        if (presentation != null)
        {
            if (open)
            {
                CrossingConnections.CheckEditorContext();
                Recovery.Track();
                Outliner.WithdrawStaleFit();
                if (Outliner.ShowsMilestones)
                    Milestones.FollowMapEditor();
                var snapshot = PresentationSnapshot();
                feedback.Inspecting(Selected?.Handle);
                MarkFollowed();
                MarkBound();
                if (Interaction.Arm())
                    BeginGizmo(Inspector.GizmoTool);
                Inspector.ShowLivePlacement();
                Inspector.ShowLiveGizmoDrag(Interaction.GizmoActive);
                LogChoiceProblem();
                feedback.View(Guided.Enabled ? Guided.FeedbackView() : Inspector.FeedbackView());
                PadBinding.Arm();
                if (
                    presentation.HelpRegion is { } help
                    && help != Inspector.HelpRegionOf(Inspector.ActiveTab)
                    && HelpCatalog.ForInspectorTab(help)
                )
                    presentation.CloseHelp();
                var inventoryChanged = inventoryPresentation.Observe(
                    inventory,
                    Selected,
                    Outliner.SearchText,
                    Outliner.Filter,
                    ChangeStamp()
                );
                if (snapshot != presentationSnapshot || inventoryChanged)
                {
                    presentationSnapshot = snapshot;
                    presentation.RequestRefresh();
                }
                Inspector.BuildDeferredRows();
            }
            presentation.Tick();
            SyncInputRegions();
        }
    }

    bool HistoryMovedSinceLastUpdate()
    {
        var replayWaits = replayed.Count != 0 && replayFrame == 0;
        var watched = inMapEditor && inventory != null && presentation is { IsOpen: true };
        return replayWaits || watched && ChangeStamp() != idleKey;
    }

    void RemoveResultsBeforeRequestReports()
    {
        if (HistoryMovedSinceLastUpdate())
            feedback.HistoryMoved();
    }

    void UpdateFollowingAndPads()
    {
        if (attachment == null || Interaction.GizmoActive || PadBinding.Dragging || Time.unscaledTime < nextTrackUpdate)
            return;
        nextTrackUpdate = Time.unscaledTime + 0.25f;
        try
        {
            ConstructionSegmentNative.ReconcileSegments();
            if (!attachment.Session.HasTrackUpdates)
            {
                problemStamp = null;
                return;
            }
            foreach (var item in attachment.Session.ReconcileFollowingAndPads())
                if (item.Value.Applied)
                {
                    PatcherLog.Debug(() => PatchEditingSession.FollowLogLine(item.Key, item.Value));
                    if (
                        item.Value.ResolvedTarget != null
                        && !moved.Any(known => ReferenceEquals(known, item.Value.ResolvedTarget))
                    )
                        moved.Add(item.Value.ResolvedTarget);
                    Interaction.Selection?.ClearSurface();
                }
                else if (
                    reported.Add("follow/" + item.Value.Supplier?.Identifier + "/" + item.Key + "/" + item.Value.Error)
                )
                {
                    diagnostics.Add(
                        new SessionDiagnostic(
                            item.Key
                                + (item.Value.Supplier is { } supplier ? " of " + supplier.DisplayName : "")
                                + (
                                    item.Value.UpdatesPadGeometry ? " couldn't rebuild at its bound track location: "
                                    : item.Value.PreventsFollowing ? " prevents the object from following its track: "
                                    : " couldn't follow its track: "
                                )
                                + item.Value.Error
                        )
                    );
                    PatcherLog.Debug(() => PatchEditingSession.FollowLogLine(item.Key, item.Value));
                }
            problemStamp = attachment.Session.ProblemStamp();
        }
        catch (Exception e)
        {
            if (reported.Add("follow/" + PatcherLog.Reason(e)))
                PatcherLog.Warning(
                    "The patcher couldn't update objects that follow or bind to track: "
                        + PatcherLog.Reason(e)
                        + ". "
                        + PatcherLog.ReportToAuthor
                );
        }
    }

    internal string? ChangeStamp()
    {
        try
        {
            return attachment?.ChangeKey;
        }
        catch
        {
            return null;
        }
    }

    string PresentationSnapshot()
    {
        var pending = Interaction.Selection?.Pending;
        string outstanding = "";
        try
        {
            if (attachment != null)
            {
                var session = attachment.Session;
                outstanding =
                    OutstandingSnapshot(attachment)
                    + "|"
                    + session.LastSave?.Error
                    + "|"
                    + (session.LastSave == null ? "" : String.Join(", ", session.LastSave.Completed))
                    + "|"
                    + (session.LastSave == null ? "" : String.Join(", ", session.LastSave.Outstanding))
                    + "|"
                    + session.IncompleteOperation
                    + "|"
                    + attachment.Fault.Text;
            }
        }
        catch (Exception e)
        {
            outstanding = PatcherLog.Reason(e, useBaseException: true);
        }
        return String.Join(
            "|",
            Guided.Enabled,
            Guided.Step,
            Guided.Kind,
            Guided.Message,
            Guided.Recovery,
            Inspector.ActiveTab,
            presentation?.HelpRegion,
            Inspector.CandidateDetails,
            Inspector.GizmoTool,
            Requests.Place?.Name,
            status,
            scene?.Status,
            inventory?.IsStale,
            inventory?.StaleReason,
            lastReadFiles.Stale,
            editingStatus,
            feedback.Place?.Name,
            feedback.Result,
            scenePatchFileInspection,
            String.Join("\n", ShownDiagnostics()),
            selectionProblem?.Text,
            WorldInputProblemOf(inputRouter),
            pending?.Purpose,
            pending?.Source?.Label,
            pending?.Problem,
            pending?.Candidate?.Label,
            pending == null ? "" : String.Join("\n", pending.Offers.Select(o => o.Label)),
            Interaction.Selection?.Confirmed?.Identity,
            Interaction.PreparedSnap?.Identity,
            Interaction.ChoosingSnap,
            Interaction.GizmoState,
            PadBinding.Shown,
            outstanding,
            problemStamp,
            reloadRequirement,
            MapEditorReload.UnavailableReason,
            TerrainSnapshot(),
            CrossingConnections.EditorOpen,
            CrossingConnections.PreviewSnapshot,
            Recovery.Snapshot(),
            attachment?.Session.VersionState,
            attachment?.Session.VersionMessage,
            attachment?.Session.SaveRefusal,
            attachment?.Session.ObservedVersion,
            FilePanel.ImportSnapshot(),
            Milestones.Snapshot(),
            viewReset,
            attachment?.Session.ModificationCount,
            attachment?.Session.HasPendingEmptyFileCleanup,
            attachment?.Session.CanOfferEmptyFileCleanup,
            editorToolsEdits?.HasPreview,
            Requests.Busy
        );
    }

    string? OutstandingSnapshot(MapEditorAttachment attached)
    {
        var session = attached.Session;
        var key =
            attached.ChangeKey
            + "|"
            + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(session.LastSave)
            + "|"
            + session.IncompleteOperation
            + "|"
            + session.Blocked;
        if (
            !ReferenceEquals(outstandingOwner, attached)
            || key != outstandingKey
            || Time.unscaledTime >= outstandingUntil
        )
        {
            outstandingText = String.Join(", ", session.Outstanding(attached.NativeDirty));
            outstandingOwner = attached;
            outstandingKey = key;
            outstandingUntil = Time.unscaledTime + 1f;
        }
        return outstandingText;
    }

    enum TerrainFollow
    {
        Unknown,
        Stopped,
        Outstanding,
        Complete,
        None,
    }

    const int TerrainOverdueSeconds = 5;
    float? terrainOverdueAt;
    string? terrainChangeKey;
    TerrainFollow? terrainState;

    string TerrainSnapshot()
    {
        if (attachment == null || Selected == null || !Editable)
        {
            if (terrainFor != null && terrainState == TerrainFollow.Outstanding)
                feedback.WithdrawFollowUp(TerrainPlace);
            terrainFor = null;
            return "";
        }
        var output = attachment.Session.InspectedOutput(Selected, out var problem);
        var state =
            problem != null ? TerrainFollow.Unknown
            : output.Error != null ? TerrainFollow.Stopped
            : output.Outstanding.Count != 0 ? TerrainFollow.Outstanding
            : output.Completed.Count != 0 ? TerrainFollow.Complete
            : TerrainFollow.None;
        var changeKey = state == TerrainFollow.Outstanding ? attachment.ChangeKey : null;
        if (!ReferenceEquals(terrainFor, Selected.Handle))
        {
            terrainFor = Selected.Handle;
            terrainState = state;
            terrainOverdueAt = null;
        }
        else if (state != terrainState)
        {
            var was = terrainState;
            terrainState = state;
            terrainOverdueAt = null;
            switch (was, state)
            {
                case (_, TerrainFollow.Outstanding):
                    feedback.Follow(TerrainPlace, "Updating terrain…", StatusTone.Plain);
                    terrainOverdueAt = Time.unscaledTime + TerrainOverdueSeconds;
                    break;
                case (_, TerrainFollow.Complete):
                    feedback.Follow(TerrainPlace, "Terrain updated.", StatusTone.Good);
                    Interaction.Selection?.ClearSurface();
                    break;
                case (_, TerrainFollow.Stopped):
                    feedback.Follow(
                        TerrainPlace,
                        "Terrain update stopped: "
                            + (output.Error ?? "").TrimEnd('.')
                            + ". "
                            + WindowGuidance.RetryOnChanges,
                        StatusTone.Bad
                    );
                    break;
                case (TerrainFollow.Outstanding, TerrainFollow.None):
                    feedback.Follow(TerrainPlace, "Terrain unchanged.", StatusTone.Plain);
                    break;
                case (TerrainFollow.Outstanding, TerrainFollow.Unknown):
                case (TerrainFollow.Stopped, TerrainFollow.None):
                    feedback.WithdrawFollowUp(TerrainPlace);
                    break;
            }
        }
        else if (state == TerrainFollow.Outstanding && changeKey != terrainChangeKey)
            terrainOverdueAt = Time.unscaledTime + TerrainOverdueSeconds;
        terrainChangeKey = changeKey;
        if (state == TerrainFollow.Outstanding && terrainOverdueAt is float due && Time.unscaledTime >= due)
        {
            terrainOverdueAt = null;
            feedback.Follow(
                TerrainPlace,
                "The terrain update is taking longer than "
                    + TerrainOverdueSeconds
                    + " seconds. "
                    + WindowGuidance.RetryOnChanges,
                StatusTone.Warning
            );
        }
        return problem
            ?? String.Join("|", String.Join(";", output.Completed), String.Join(";", output.Outstanding), output.Error);
    }

    internal void BeginAttempt()
    {
        if (prepared is not { } parts)
            return;
        EndAttempt();
        earlyRepairsFinished = false;
        loadPassFinished = false;
        var reentry = parts.Reenter();
        overlapNotices = null;
        logWindow?.Abandon();
        logWindow = null;
        reported.Clear();
        diagnostics.Clear();
        loadId = Guid.NewGuid().ToString("N");
        if (inventory != null)
        {
            inventory = NewInventory(parts.Native);
            staleLogged = true;
        }
        Selected = null;
        selectionProblem = null;
        scenePatchFileInspection = "";
        lastReadFiles.Reset();
        comparedKey = null;
        passKey = null;
        idleKey = null;
        urgentCheck = false;
        filled = false;
        fullRefresh = false;
        terrainFor = null;
        Outliner.ForgetSelection();
        CrossingConnections.CloseForm();
        feedback.Clear();
        status = "Checking scene patches against the map that's already loaded";
        PatcherLog.Debug(
            "Reconciled scene patch targets for the retained world: "
                + reentry.Retained
                + " retained, "
                + reentry.Released
                + " released, "
                + reentry.Failures.Count
                + " cleanup failures."
        );
        foreach (var failure in reentry.Failures)
            Report(
                "reentry/" + failure,
                "The patcher couldn't undo its changes from the previous load of this map: "
                    + failure
                    + ". Reload the map to retry cleanup."
                    + " "
                    + PatcherLog.ReportToAuthor
            );
    }

    internal void EndAttempt()
    {
        EditorToolsAccess.Remove();
        if (prepared != null)
        {
            prepared.Runtime.SuspendMilestoneEffects();
            prepared.Engine.EditorTools = null;
        }
        presentation?.Dispose();
        presentation = null;
        attachedMapEditor = null;
        presentationSnapshot = null;
        Detach();
        Interaction.Selection?.Cancel();
        Requests.Interrupt("you left the Map Editor before the request ran");
        refreshFrame = 0;
        replayFrame = 0;
        refreshTarget = null;
        placementFeedbackPlace = null;
        replayed.Clear();
        moved.Clear();
        placedByEditorTools.Clear();
        CancelSteppedRefresh();
        inventory?.CancelFreshnessCheck();
        if (escapeHeld)
        {
            try
            {
                UiAccess.UnregisterTransientEscapeHandler();
            }
            catch { }
            escapeHeld = false;
        }
        logWindow?.Abandon();
    }

    bool HandleEscape()
    {
        if (Requests.Busy)
        {
            CancelRequest("you canceled before the edit ran");
            return true;
        }
        if (Duplicate.ReleasePlacing())
        {
            presentation?.RequestRefresh();
            return true;
        }
        var escape = WindowInput.Escape(
            presentation != null && presentation.FieldFocused,
            Interaction.Selection?.Pending?.ListOpen == true,
            Interaction.Selection?.Pending != null,
            Interaction.GizmoActive || PadBinding.Dragging,
            EscapeGizmo(),
            EscapeSnap()
        );
        if (WindowInput.HandleEscapeChoice(escape, () => Interaction.Selection?.Pending?.CloseList(), CancelSelection))
        {
            selectionProblem = null;
            presentation?.RequestRefresh();
            return true;
        }
        switch (escape)
        {
            case WindowInput.EscapeStep.CancelDrag:
                if (PadBinding.Dragging)
                    PadBinding.CancelDrag();
                else
                    Interaction.CancelGizmoDrag();
                presentation?.RequestRefresh();
                return true;
            case WindowInput.EscapeStep.CancelGizmo:
                if (Requests.Kind == RequestKind.Gizmo)
                    CancelRequest("you canceled the gizmo before the action could run");
                CancelGizmo();
                presentation?.RequestRefresh();
                return true;
            case WindowInput.EscapeStep.CancelSnap:
                DiscardSnap();
                presentation?.RequestRefresh();
                return true;
        }
        return Interaction.GizmoJustEnded;
    }

    internal void Release()
    {
        if (released)
            return;
        released = true;
        var modObjects = prepared?.ModObjects;
        modObjects?.Enter();
        try
        {
            ReleaseParts();
        }
        finally
        {
            modObjects?.Leave();
        }
    }

    void ReleaseParts()
    {
        var overlay = worldOverlay;
        if (overlay != null)
            overlay.Release();
        worldOverlay = null;
        presentation?.Dispose();
        presentation = null;
        attachedMapEditor = null;
        Detach();
        var router = inputRouter;
        if (router != null)
            router.Release();
        inputRouter = null;
        collaborators?.Interaction.Release();
        prepared?.Runtime.ReleaseMilestoneEffects();
        prepared?.Capabilities.Dispose();
        groundMasks?.Dispose();
        groundMasks = null;
        GroundMaskWorld.Release(groundMaskWorld);
        groundMaskWorld = null;
        scene?.Dispose();
        scene = null;
        terrainWorld?.Dispose();
        terrainWorld = null;
        maskHandlers.Clear();
        prepared = null;
        crossingCoverageScene = null;
        inventory = null;
        Selected = null;
        logWindow?.Abandon();
        logWindow = null;
        overlapNotices = null;
    }

    internal static string JoinItems(IReadOnlyList<string> items) =>
        items.Count == 0 ? "none" : String.Join("; ", items);

    void OnDestroy()
    {
        Release();
    }

    public void Dispose() => Release();

    void DrawWorldOverlay(OverlayCanvas overlay)
    {
        if (!isActiveAndEnabled || presentation == null || !presentation.IsOpen)
            return;
        try
        {
            Duplicate.DrawPlacingMark(overlay);
        }
        catch (Exception e)
        {
            overlay.Layer(OverlayLayerId.PlacingMark).Hide();
            PatcherLog.Debug(
                "The pointer mark for placing a mod object is unavailable: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
        if (Interaction.Selection is not { } selection)
            return;
        try
        {
            var crossingNodeFrame = Duplicate.CrossingNodeFrame();
            var marked = Outliner.ShowsMilestones ? Milestones.ChosenEntry : Selected;
            var links = Inspector.ShownLink.Tracks;
            if (selection.Pending == null && marked == null && crossingNodeFrame == null && links.Count == 0)
                return;
            DrawInspectedIcon(overlay, marked);
            selection.Draw(
                marked,
                presentation.WorldUiBounds(),
                overlay,
                InspectedTrackPoint(),
                InspectedCut(),
                crossingNodeFrame,
                PadBinding.MarkedEnds(),
                CrossingConnections.ShownRoutes(),
                links
            );
            WorldMarkingDrawn(ref marksFailed, null);
        }
        catch (Exception e)
        {
            overlay.Layer(OverlayLayerId.MapIcon).Hide();
            selection.HideMarks(overlay);
            WorldMarkingDrawn(ref marksFailed, e);
        }
    }

    void DrawInspectedIcon(OverlayCanvas overlay, SceneObservation? marked)
    {
        if (
            marked is not { } shown
            || !StationMapIconRules.ShowsMapIcon(shown)
            || !(shown.Handle is GameObject icon)
            || icon == null
        )
            return;
        var layer = overlay.Layer(OverlayLayerId.MapIcon);
        layer.Show();
        if (inspectedIcon?.On(overlay) != true)
            inspectedIcon = new WorldMapIcon(overlay, layer.Root, "Inspected icon");
        if (!inspectedIcon.Show(icon, icon.transform.position))
            layer.Hide();
    }

    void WorldMarkingDrawn(ref bool failed, Exception? e)
    {
        failed = e != null;
        if (e == null)
        {
            lastWorldMarkingException = null;
            if (selectionProblem?.FromMarkings == true)
                selectionProblem = null;
            return;
        }
        selectionProblem = (WorldMarkingDiagnostics.DrawFailed, StatusTone.Bad, true);
        if (!PatcherLog.DebugEnabled)
            return;
        var detail = e.ToString();
        if (detail != lastWorldMarkingException)
        {
            lastWorldMarkingException = detail;
            PatcherLog.Debug(WorldMarkingDiagnostics.DrawFailed + " " + detail);
        }
    }

    void DropSelectionProblem()
    {
        if (selectionProblem?.FromMarkings == false)
            selectionProblem = null;
    }

    void BeginSelection(
        SelectionKind kind,
        SceneObservation? origin,
        CoveragePick? coveragePick = null,
        TrackPickPurpose trackPurpose = TrackPickPurpose.Other,
        HashSet<string>? linkable = null
    )
    {
        CompleteSteppedRefresh();
        if (Interaction.Selection?.Pending != null)
            return;
        CancelGizmo();
        Interaction.ClearSnap();
        try
        {
            var selection = Interaction.Selection
                ?? throw new InvalidOperationException("World selection isn't available in this session");
            IReadOnlyList<SelectionIdentity>? excluded =
                !coveragePick.HasValue
                && kind == SelectionKind.TrackSegment
                && origin != null
                && ReferenceEquals(origin, Selected)
                    ? SelectionOffers.TrackPickExclusions(trackPurpose, CurrentSegments, origin.MarkerLocation?.Segment)
                    : null;
            string? purpose = null;
            switch (coveragePick)
            {
                case CoveragePick.Start:
                    purpose = "Select the track where the circuit route starts";
                    break;
                case CoveragePick.End:
                    purpose = "Select the track where the circuit route ends";
                    break;
                case CoveragePick.Island:
                    purpose = "Select where the road crosses the circuit route";
                    break;
            }
            selection.Begin(
                kind,
                origin,
                origin == null && kind == SelectionKind.SceneObject,
                excluded,
                purpose,
                linkable
            );
            CrossingConnections.Choosing = coveragePick;
            MilestoneLinks.Picking = linkable != null;
            selectionProblem = null;
            if (selection.Pending?.InspectOnly == false)
                BeginWorldEditAction();
            if (selection.Pending != null)
                feedback.ChoiceStarted();
        }
        catch (Exception e)
        {
            selectionProblem =
                kind == SelectionKind.SceneObject
                && origin == null
                && InventoryPresentationState.FoundNoEditableObjects(inventory)
                    ? (EditReasons.NothingToSelect, StatusTone.Plain, false)
                    : (
                        "Couldn't start world selection. "
                            + PatcherLog.Reason(e, useBaseException: true).TrimEnd('.', ' ')
                            + ".",
                        StatusTone.Bad,
                        false
                    );
        }
    }

    void CancelSelection() => CancelSelection(windowClosed: false);

    void CancelSelection(bool windowClosed)
    {
        Interaction.Selection?.Cancel(windowClosed);
        selectionProblem = null;
        Interaction.ClearSnap();
    }

    bool EscapeGizmo() => PointerOverPanel() && (Interaction.GizmoShown || Requests.Kind == RequestKind.Gizmo);

    bool EscapeSnap() => PointerOverPanel() && (Interaction.PreparedSnap != null || Requests.Kind == RequestKind.Snap);

    bool PointerOverPanel()
    {
        if (presentation == null || !presentation.IsOpen)
            return false;
        var pointer = Input.mousePosition;
        return presentation.PanelBounds.Contains(new Vector2(pointer.x, Screen.height - pointer.y));
    }

    void ClearInspection()
    {
        if (
            Guided.Enabled
            && (Guided.Step == GuidedTaskStep.Values || Guided.Step == GuidedTaskStep.Review)
            && Interaction.Selection?.Pending != null
        )
        {
            CancelSelection();
            presentation?.RequestRefresh();
            return;
        }
        if (!Guided.Select(null))
            return;
        Guided.Cancel();
        var waited = Requests.ReleaseInspection(
            Interaction.Selection?.Pending != null,
            CancelSelection,
            () =>
            {
                Interaction.Selection?.Clear();
                selectionProblem = null;
                CancelGizmo();
                Interaction.ClearSnap();
                CrossingConnections.CloseForm();
                Selected = null;
            },
            "the inspection was cleared before the request ran"
        );
        if (waited)
            inventory?.CancelFreshnessCheck();
        presentation?.RequestRefresh();
    }

    void MarkFollowed()
    {
        var managed = IsManaged;
        var key = Selected == null ? null : ChangeStamp() + (managed ? " managed" : "");
        if (ReferenceEquals(followedOf, Selected?.Handle) && key == followedKey)
            return;
        followedOf = Selected?.Handle;
        followedKey = key;
        FollowingPlacement? following = null;
        try
        {
            if (Selected != null && attachment != null)
                following = attachment.Session.FollowingOf(Selected.Identity);
        }
        catch { }
        if (Selected != null && !ReferenceEquals(modeOf, Selected.Handle))
        {
            modeOf = Selected.Handle;
            Inspector.PlacementMode = SupportedEdits.PlacementMode(following != null);
        }
        if (Selected == null)
            modeOf = null;
        Interaction.Selection?.Follows(Selected?.Handle, managed ? null : FollowingPlacement.Followed(following));
    }

    string? followedKey;
    (int Selected, string? Stamp, CircuitKey? Circuit)? bound;

    SelectionIdentity[] BoundIdentities(SceneObservation inspectedRow)
    {
        try
        {
            var segments =
                inspectedRow.Identity.Structure == CrossingCoverageScene.Structure
                    ? crossingCoverageScene?.CoveredSegments(inspectedRow.Handle, CrossingConnections.SelectedCircuit)
                        ?? Array.Empty<string>()
                    : inspectedRow.BoundSegmentIds;
            return segments
                .Where(id => !String.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .Select(id => SelectionIdentity.Graph(SelectionKind.TrackSegment, id))
                .ToArray();
        }
        catch { }
        return Array.Empty<SelectionIdentity>();
    }

    void MarkBound()
    {
        if (Interaction.Selection == null)
            return;
        var shown = Selected != null && !IsManaged && Inspector.ActiveTab == InspectorTab.Connections ? Selected : null;
        var circuit = ObjectOperations.EditsCoverage(Selected?.Identity) ? CrossingConnections.SelectedCircuit : null;
        (int Selected, string? Stamp, CircuitKey? Circuit)? key =
            shown != null
                ? (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(shown), ChangeStamp(), circuit)
                : null;
        if (key == bound)
            return;
        bound = key;
        Interaction.Selection.Binds(
            shown?.Handle,
            shown == null ? Array.Empty<SelectionIdentity>() : BoundIdentities(shown)
        );
    }

    void LogChoiceProblem()
    {
        var pending = Interaction.Selection?.Pending;
        var problem = pending?.Problem ?? (selectionProblem?.FromMarkings == true ? null : selectionProblem?.Text);
        var offers = pending?.Offers;
        var forObject = pending?.Source == null ? null : Selected?.Identity.Path;
        var line = problem == null ? null : SelectionOffers.ChoiceLog(forObject, problem, offers);
        if (line == loggedChoiceProblem)
            return;
        loggedChoiceProblem = line;
        if (line != null)
            PatcherLog.Debug(line);
    }

    void ResetLayout()
    {
        Outliner.ResetWidth();
        presentation?.ResetLayout();
    }

    SceneInventory NewInventory(NativeInventory native) =>
        new SceneInventory(native, entries => OutlinerGrouping.Prepared(entries, Outliner.TrackPoint));

    void ConfirmSelection()
    {
        if (Interaction.Selection is not { } selection)
            return;
        var snapping = Interaction.ChoosingSnap;
        try
        {
            var inspectOnly = selection.Pending?.InspectOnly == true;
            var forObject = selection.Pending?.Source == null ? null : Selected?.Identity.Path;
            var candidate = selection.Confirm();
            if (candidate == null)
            {
                presentation?.RequestRefresh();
                return;
            }
            PatcherLog.Debug(() => SelectionOffers.ChoiceConfirmedLog(forObject, candidate.Choice.Label));
            if (!inspectOnly)
                feedback.ChoiceConfirmed(attachment?.Session.FileVersionSnapshot);
            Interaction.ClearPickedTrack();
            selectionProblem = null;
            if (snapping)
            {
                var snapped = Selected
                    ?? throw new InvalidOperationException(
                        "no object is open in the inspector, so there's nothing to snap"
                    );
                var confirmed = selection.Confirmed;
                var choice = candidate.Choice;
                Interaction.EndSnapChoice();
                Queue(
                    SnapPlace,
                    "Snap target",
                    (_, pin) =>
                    {
                        try
                        {
                            Interaction.PrepareSnap(snapped.Identity, pin(snapped), confirmed, choice);
                            feedback.ClearPlace(SnapPlace);
                        }
                        catch (Exception e)
                        {
                            DropWorldChoice();
                            feedback.RefuseWithGuidance(
                                SnapPlace,
                                "Snap target",
                                e,
                                "Select a track or endpoint again and click Confirm."
                            );
                        }
                    },
                    DropWorldChoice,
                    kind: RequestKind.Snap
                );
            }
            if (inspectOnly && candidate.Observation != null)
                InspectObservation(candidate.Observation);
            var picked = selection.Confirmed;
            CrossingConnections.HandleConfirmedPick(picked);
            var fillsBinding = false;
            if (MilestoneLinks.TakePick(picked))
                selection.Consume();
            else if (
                !snapping
                && picked is { Identity: { Kind: SelectionKind.TrackSegment, Identifier: { } segment } }
                && Inspector.ActiveTab == InspectorTab.Connections
                && Selected != null
                && (
                    IsStarter
                    || Selected.Identity.Structure == TrackMarkerScene.Structure
                    || Selected.Identity.Structure == CrossingPadScene.Structure
                    || Selected.Identity.Structure == MilepostScene.Structure
                )
                && picked.Source != null
                && picked.Source.Equals(SelectionIdentity.SceneObject(Selected.Identity))
            )
            {
                fillsBinding = true;
                Interaction.PickTrack(picked);
                binding[0] = segment;
                PadBinding.UseFields();
                PlaceAtClick(picked, segment);
            }
            if ((Inspector.ActiveTab == InspectorTab.Connections || Milestones.Open) && !fillsBinding)
                EndWorldEditAction();
        }
        catch (Exception e)
        {
            if (snapping && selection.Pending == null)
                EndWorldEditAction();
            selection.Pending?.Offer(Array.Empty<SelectionCandidate>());
            PatcherLog.Debug(() => "Confirming the world selection: " + PatcherLog.Reason(e, useBaseException: true));
            selectionProblem = (
                "Couldn't confirm the world selection. " + WindowGuidance.CancelAndStartAgain,
                StatusTone.Bad,
                false
            );
        }
    }

    void PlaceAtClick(ConfirmedSelection picked, string segment)
    {
        const string action = "Select track location";
        if (trackPoses == null)
        {
            feedback.Refuse(
                BindingPlace,
                action,
                "the patcher can't locate your click on the track because it can't access the track graph in this game build. "
                    + WindowGuidance.EnterByHand
            );
            return;
        }
        try
        {
            var (at, found) = Interaction.Locate(picked, segment);
            if (!found)
            {
                feedback.Refuse(
                    BindingPlace,
                    action,
                    "the patcher couldn't find the point you clicked on the track segment. "
                        + WindowGuidance.EnterByHand
                );
                return;
            }
            if (!EnteredEditValues.FillTrackLocation(binding, at))
            {
                feedback.Refuse(
                    BindingPlace,
                    action,
                    "The track location has an invalid segment ID, end, or distance. "
                        + WindowGuidance.EnterTrackLocation
                );
                return;
            }
            Interaction.PlaceTrack(at);
        }
        catch (Exception e)
        {
            RefuseClickLocation(BindingPlace, action, e);
        }
    }

    void RefuseClickLocation(FeedbackPlace place, string action, Exception exception) =>
        feedback.Refuse(
            place,
            action,
            PatcherLog.Reason(exception, useBaseException: true).TrimEnd('.') + ". " + WindowGuidance.EnterByHand
        );

    internal string? EditBlock() => ObjectEditBlock() ?? severalModifications;

    string? FooterEditBlock() =>
        EditingBlock()
        ?? (attachment?.Session.Blocked is { } blocked ? blocked + " " + WindowGuidance.OpenRecoveryOptions : null)
        ?? (Alive(Selected) ? null : DuplicateState.Gone);

    string? StarterEditBlock() => StarterBlock() ?? severalModifications;

    string? SeveralModifications(TargetIdentity? identity)
    {
        if (attachment == null || identity == null)
            return null;
        try
        {
            return attachment.Session.SeveralModificationsBlock(identity);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    string? ObjectEditBlock() =>
        attachment == null ? (String.IsNullOrEmpty(editingStatus) ? "Editing is unavailable." : editingStatus)
        : FilePanel.Locked ? FilePanelState.Reason(FilePanel.Kind)
        : attachment.Session.Blocked != null ? attachment.Session.Blocked + " " + WindowGuidance.OpenRecoveryOptions
        : Interaction.Selection?.Pending != null ? "Confirm or cancel the world selection to edit."
        : IsStarter && StarterBlock() is string starterBlock ? starterBlock
        : IsManaged ? ManagedObject.Refusal
        : ObjectOperations.InspectorEditBlock(Editable, Selected)
            ?? (
                Interaction.GizmoActive || PadBinding.Dragging
                    ? "Release the gizmo to apply, or press Escape to cancel."
                : !Alive(Selected) ? "The inspected object no longer exists. Refresh the outliner."
                : null
            );

    string? StarterBlock() => EditingBlock() ?? (Alive(Selected) ? null : DuplicateState.Gone);

    string? EditingBlock() =>
        attachment == null ? (String.IsNullOrEmpty(editingStatus) ? "Editing is unavailable." : editingStatus)
        : FilePanel.Locked ? FilePanelState.Reason(FilePanel.Kind)
        : Interaction.Selection?.Pending != null ? "Confirm or cancel the world selection to edit."
        : Interaction.GizmoActive || PadBinding.Dragging ? "Release the gizmo to apply, or press Escape to cancel."
        : null;

    internal static bool Alive(SceneObservation? entry) => entry?.Handle is GameObject live && live != null;

    void DropWorldChoice()
    {
        Interaction.Selection?.Consume();
        EndWorldEditAction();
    }

    void DiscardSnap()
    {
        if (Requests.Kind == RequestKind.Snap)
            CancelRequest("you canceled the snap before the action could run");
        if (Interaction.DiscardSnap())
            selectionProblem = null;
        EndWorldEditAction();
    }

    void ChangePlacementMode(int mode)
    {
        if (Inspector.PlacementMode == mode)
            return;
        if (
            Inspector.PlacementMode == SupportedEdits.SnapMode
            && (Interaction.ChoosingSnap || Interaction.PreparedSnap != null || Requests.Kind == RequestKind.Snap)
        )
            DiscardSnap();
        Inspector.PlacementMode = mode;
    }

    void BeginSnap(SelectionKind kind)
    {
        BeginSelection(kind, Selected, trackPurpose: TrackPickPurpose.Snap);
        Interaction.ChooseSnap();
    }

    void ReadPlacement()
    {
        var current = CurrentPlacement();
        if (current == null)
            return;
        for (var i = 0; i < 6; i++)
            placementFields[i] = current[i];
        ReadBinding();
    }

    EditDrafts? ReadEditDrafts(string[]? submitted = null)
    {
        if (Selected == null)
            return null;
        var groups = new[]
        {
            (Label: "Placement", Fields: placementFields, Observed: CurrentPlacement()),
            (Label: "Track location", Fields: binding, Observed: CurrentBinding()),
            (
                Label: "Segments",
                Fields: segmentFields,
                Observed: new[] { ConstructionSegmentEditing.SegmentText(CurrentSegments()) }
            ),
            (Label: "Replacement ID", Fields: MarkerIds.Fields, Observed: new[] { MarkerIds.CurrentMarkerId() }),
            (Label: "Pad length", Fields: padLengthFields, Observed: new[] { PadLengthText() }),
        }
            .Where(group => EnteredEditValues.IsDraft(group.Fields, group.Observed, submitted))
            .Select(group => (group.Label, group.Fields, (string[])group.Fields.Clone()))
            .ToArray();
        return new EditDrafts(Selected, groups);
    }

    void RestoreEditDrafts(EditDrafts? drafts)
    {
        if (drafts == null)
            return;
        var sameTarget =
            Selected != null
            && ReferenceEquals(drafts.Target.Handle, Selected.Handle)
            && TargetIdentity.SameObject(drafts.Target.Identity, Selected.Identity);
        feedback.Inspecting(Selected?.Handle, preserve: true);
        foreach (var draft in drafts.Groups)
        {
            if (sameTarget)
                Array.Copy(draft.Draft, draft.Fields, draft.Fields.Length);
            else
                feedback.AddNotice(
                    ModificationPlace,
                    "Cleared unapplied values for " + draft.Label + " (" + String.Join(" / ", draft.Draft) + ").",
                    StatusTone.Plain
                );
        }
    }

    void ReadNumericPlacement()
    {
        EndWorldEditAction();
        presentation?.ClearFocus();
        ReadPlacement();
    }

    void CancelPickedBinding()
    {
        Interaction.ClearPickedTrack();
        Interaction.Selection?.Consume();
        ReadBinding();
        EndWorldEditAction();
    }

    string[]? CurrentPlacement()
    {
        var values = PlacementValues();
        return values == null ? null : values.Select(DisplayText.Number).ToArray();
    }

    double[]? PlacementValues()
    {
        if (Selected == null || Selected.Position.Count != 3 || Selected.Rotation.Count != 4)
            return null;
        var angles = new Quaternion(
            (float)Selected.Rotation[0],
            (float)Selected.Rotation[1],
            (float)Selected.Rotation[2],
            (float)Selected.Rotation[3]
        ).eulerAngles;
        var position = ShownPosition(new Placement(Selected.Position.ToArray(), Selected.Rotation.ToArray()));
        return new[] { position[0], position[1], position[2], angles.x, angles.y, angles.z };
    }

    double[] ShownPosition(Placement placement) =>
        InspectedGroupPiece(Selected)?.Center is { } middle
            ? GizmoDrag.AtMiddle(placement, middle).Position
            : placement.Position;

    ObjectMarkingGroupPiece? ReadGroupPiece(SceneObservation? row) =>
        row == null ? null : GroupMarkingGeometry.Read(row.Handle as GameObject, row.Identity, trackPlaced);

    ObjectMarkingGroupPiece? InspectedGroupPiece(SceneObservation? row)
    {
        if (!ReferenceEquals(groupMarkingRead, row))
        {
            var sameObject =
                row != null
                && groupMarkingRead != null
                && ReferenceEquals(row.Handle, groupMarkingRead.Handle)
                && TargetIdentity.SameObject(row.Identity, groupMarkingRead.Identity);
            if (!EnteredEditValues.CarriesGroupPiece(sameObject, groupMarkingPiece?.Current != false))
                groupMarkingPiece = new GroupMarkingGeometry.KeptPiece(row?.Handle as GameObject, () =>
                    ReadGroupPiece(row)
                );
            groupMarkingRead = row;
        }
        return groupMarkingPiece?.Piece;
    }

    void FollowGroupModels()
    {
        if (
            Selected == null
            || groupMarkingPiece == null
            || !ReferenceEquals(groupMarkingRead, Selected)
            || groupMarkingPiece.Current
        )
            return;
        bool editing = !ReferenceEquals(numericEditField, null),
            shown = Interaction.Gizmo != null,
            guided = Guided.Enabled,
            pending = Requests.Pending || refreshFrame != 0;
        if (editing || shown || guided || pending)
            return;
        if (
            !EnteredEditValues.MayFollowGroupMiddle(
                placementFields,
                CurrentPlacement(),
                editing,
                shown,
                guided,
                pending
            )
        )
            return;
        var row = Selected;
        groupMarkingPiece = new GroupMarkingGeometry.KeptPiece(row.Handle as GameObject, () => ReadGroupPiece(row));
        Interaction.Selection?.ForgetGroupPiece(row.Handle);
        var current = CurrentPlacement();
        if (current != null)
            for (var i = 0; i < 6; i++)
                placementFields[i] = current[i];
        presentation?.RequestRefresh();
    }

    void ReadBinding()
    {
        var current = CurrentBinding();
        for (var i = 0; i < 3; i++)
            binding[i] = current[i];
        segmentFields[0] = ConstructionSegmentEditing.SegmentText(CurrentSegments());
        MarkerIds.Fields[0] = MarkerIds.CurrentMarkerId();
        padLengthFields[0] = PadLengthText();
    }

    string PadLengthText() => Selected?.PadLength is double length ? CrossingPadScene.DisplayLength(length) : "";

    IReadOnlyList<string> CurrentSegments()
    {
        if (!HoldsConstructionSegments || attachment == null)
            return Array.Empty<string>();
        try
        {
            return attachment.Session.ConstructionSegmentsOf(Selected.Identity)?.Ids
                ?? (IReadOnlyList<string>)Array.Empty<string>();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    string[] CurrentBinding()
    {
        var at = Selected?.MarkerLocation;
        return at == null ? new[] { "", "a", "" } : new[] { at.Segment ?? "", at.End, DisplayText.Number(at.Distance) };
    }

    void BeginEdit()
    {
        EndWorldEditAction();
        presentation?.ClearFocus();
    }

    void QueueRun(
        FeedbackPlace place,
        string action,
        Action<Func<SceneObservation, InspectedTarget>> run,
        Action? refused,
        RequestKind kind
    ) => Queue(place, action, (_, pin) => run(pin), refused, kind: kind);

    void SubmitEdit(
        FeedbackPlace place,
        string action,
        SessionEdit change,
        bool consumes,
        bool guarded,
        string[]? submitted,
        string? result,
        RequestKind kind,
        Action<bool>? completed,
        PlacementEffect effect
    ) => Edit(place, action, change, consumes, completed, guarded, submitted, result, kind, effect);

    void Edit(
        FeedbackPlace place,
        string action,
        SessionEdit change,
        bool consumes = false,
        Action<bool>? completed = null,
        bool guarded = true,
        string[]? submitted = null,
        string? result = null,
        RequestKind kind = RequestKind.Other,
        PlacementEffect effect = PlacementEffect.None,
        SceneObservation? entry = null
    )
    {
        BeginEdit();
        Queue(
            place,
            action,
            (attached, pin) =>
            {
                var fixedPlacement = effect == PlacementEffect.Fixes;
                var completion = PadBindingWindow.Completion(IsPad && effect != PlacementEffect.None, action, result);
                var current = InventoryPresentationState.CurrentSelection(inventory, entry) ?? entry;
                var edited = current ?? Selected;
                var target = edited?.Identity;
                Func<Outcome?>? guard = guarded && target != null ? () => attached.Session.GuardOutcome(target) : null;
                var drafts = ReadEditDrafts(submitted);
                var applied = feedback.Run(
                    place,
                    action,
                    null,
                    inventory,
                    edited,
                    inspection => change(attached.Session, inspection),
                    pin,
                    completion.Text,
                    guard,
                    completion.Tone
                );
                if (applied)
                {
                    if (consumes)
                        Interaction.Selection?.Consume();
                    OwnChange();
                    RefreshAfterEdit(drafts, fixedPlacement ? place : null, current);
                }
                completed?.Invoke(applied);
            },
            () => completed?.Invoke(false),
            kind: kind
        );
    }

    void Queue(
        FeedbackPlace place,
        string action,
        Action<MapEditorAttachment, Func<SceneObservation, InspectedTarget>> run,
        Action? refused = null,
        bool retryOnHistoryChange = false,
        RequestKind kind = RequestKind.Other
    )
    {
        CompleteSteppedRefresh();
        void Refuse(string reason)
        {
            feedback.Refuse(place, action, reason, RequestQueue.FeedbackKindFor(kind));
            refused?.Invoke();
        }
        if (Requests.RefuseBusyInput(place, action))
        {
            refused?.Invoke();
            return;
        }
        var blocked =
            Interaction.Selection?.Pending != null ? "a world selection is pending. Confirm or cancel it first."
            : Interaction.GizmoActive || PadBinding.Dragging
                ? "the gizmo is being dragged. Release it to apply, or press Escape to cancel."
            : attachment == null ? "editing is unavailable"
            : null;
        if (blocked != null)
        {
            Refuse(blocked);
            return;
        }
        Interaction.ResetSnap();
        if (RequestQueue.ClearsConnectionsPreviewOnQueue(kind))
            CrossingConnections.ResetPreview();
        var inspectedNow = Selected;
        queuedCompared = Compared();
        if (!queuedCompared)
            inventory?.CancelFreshnessCheck();
        queuedPasses = inventory == null ? 0 : inventory.CompletedPasses;
        queuedKey = ChangeStamp();
        Requests.Enqueue(
            place,
            action,
            () =>
            {
                if (!ReferenceEquals(inspectedNow, Selected))
                {
                    Refuse("you inspected another object before the action could run");
                    return;
                }
                if (ChangeStamp() != queuedKey)
                {
                    inventory?.CancelFreshnessCheck();
                    if (retryOnHistoryChange)
                        return;
                    feedback.RefuseInterrupted(
                        place,
                        action,
                        "the Map Editor's history changed during the scene check. " + WindowGuidance.SelectActionAgain
                    );
                    refused?.Invoke();
                    return;
                }
                if (inventory == null)
                {
                    Refuse("Inspection is unavailable");
                    return;
                }
                if (attachment is not { } attached)
                {
                    Refuse("editing is unavailable");
                    return;
                }
                var passes = queuedPasses;
                var compared = queuedCompared;
                run(attached, entry =>
                    compared ? inventory.PinCompared(entry) : inventory.PinAfterPass(entry, passes, true)
                );
            },
            kind
        );
        ShowEditBusy();
    }

    (long Signs, long Masks) TerrainRevision() => (scene?.TerrainRevision ?? 0, groundMasks?.TerrainRevision ?? 0);

    bool TerrainWorkingSince((long Signs, long Masks) revision) =>
        scene?.TerrainWorkingSince(revision.Signs) == true || groundMasks?.TerrainWorkingSince(revision.Masks) == true;

    void WaitForEditTerrain((long Signs, long Masks) revision)
    {
        if (TerrainWorkingSince(revision))
        {
            if (!Requests.WaitingForTerrain)
                editTerrain = revision;
            Requests.WaitForTerrain();
        }
        ShowEditBusy();
    }

    void TrackEditTerrain(Action edit)
    {
        var revision = TerrainRevision();
        try
        {
            edit();
        }
        finally
        {
            WaitForEditTerrain(revision);
        }
    }

    T TrackEditTerrain<T>(Func<T> edit)
    {
        var revision = TerrainRevision();
        try
        {
            return edit();
        }
        finally
        {
            WaitForEditTerrain(revision);
        }
    }

    void ShowEditBusy()
    {
        Requests.ShowBusyRefusals();
        presentation?.SetEditBusy(Requests.Busy, Requests.WaitingForTerrain, Requests.Pending);
    }

    void CancelRequest(string reason) => EndRequest(Requests.Cancel, reason);

    void InterruptRequest(string reason) => EndRequest(Requests.Interrupt, reason);

    void EndRequest(Func<string, bool> end, string reason)
    {
        var snapPending = Requests.Kind == RequestKind.Snap;
        if (!end(reason))
            return;
        if (snapPending)
            DropWorldChoice();
        inventory?.CancelFreshnessCheck();
        ShowEditBusy();
        presentation?.RequestRefresh();
    }

    void CancelGizmo()
    {
        Interaction.CloseGizmo();
        PadBinding.Cancel();
    }

    void BeginGizmo(global::UI.Gizmos.TransformGizmoMode mode)
    {
        if (!Interaction.GizmoHolding)
            Interaction.CloseGizmo();
        Queue(
            EditFeedback.GizmoStartPlace,
            "Gizmo",
            (attached, pin) =>
            {
                var standing = Interaction.Gizmo;
                if (standing == null || !standing.Holding)
                {
                    StartGizmo(mode, attached, pin);
                    return;
                }
                try
                {
                    var held = Selected ?? throw new EditRefusalException(GizmoNeedsObject);
                    standing.Rebind(EditRefusalException.Check(() => pin(held)));
                    standing.SetMode(mode);
                    feedback.ClearPlace(EditFeedback.GizmoStartPlace);
                }
                catch (Exception e)
                {
                    Interaction.CloseGizmo();
                    GizmoUnavailable(e);
                }
            },
            retryOnHistoryChange: true,
            kind: RequestKind.Gizmo
        );
    }

    const string GizmoNeedsObject =
        "To use the gizmo, inspect an object you can edit in the Map Editor. Confirm or cancel any pending world selection.";

    void StartGizmo(
        global::UI.Gizmos.TransformGizmoMode mode,
        MapEditorAttachment attached,
        Func<SceneObservation, InspectedTarget> pin
    )
    {
        try
        {
            if (!Editable || Interaction.Selection?.Pending != null)
                throw new EditRefusalException(GizmoNeedsObject);
            var edited = Selected;
            var inspection = EditRefusalException.Check(() => pin(edited));
            var root = new GameObject("CrankyAnt Scene Patcher transform gizmo");
            root.transform.SetParent(transform, false);
            var opened = Interaction.OpenGizmo(root);
            var terrainBeforeGizmo = TerrainRevision();
            EditDrafts? drafts = null;
            var engine = attached.Session.Engine;
            opened.Initialize(
                engine,
                engine.Scene,
                attached,
                edited.Identity,
                inspection,
                mode,
                trackPlaced,
                () => Requests.Busy,
                () =>
                {
                    terrainBeforeGizmo = TerrainRevision();
                    drafts = ReadEditDrafts();
                },
                (outcome, message) =>
                {
                    Interaction.EndGizmo();
                    if (outcome?.Applied == true && !outcome.Unchanged)
                        CrossingConnections.ResetPreview();
                    feedback.Report(
                        GizmoPlace,
                        message ?? EditFeedback.GizmoResult(outcome, IsPad),
                        FeedbackKind.Gizmo
                    );
                    OwnChange();
                    RefreshAfterEdit(drafts, outcome?.Applied == true && !outcome.Unchanged ? GizmoPlace : null);
                    WaitForEditTerrain(terrainBeforeGizmo);
                    attachment?.RefreshChrome();
                }
            );
            feedback.ClearPlace(EditFeedback.GizmoStartPlace);
        }
        catch (Exception e)
        {
            Interaction.DropGizmo();
            GizmoUnavailable(e);
        }
    }

    internal void GizmoUnavailable(Exception e, string? guidance = null)
    {
        var reason = e is EditRefusalException ? e.Message : PatcherLog.Reason(e, useBaseException: true);
        if (!(e is EditRefusalException))
            attachment?.Fault.Fail(EditingFailure.GizmoUnavailable, reason, Selected?.Identity.Path);
        feedback.Report(
            EditFeedback.GizmoStartPlace,
            "Gizmo unavailable: " + (guidance == null ? reason : EditReasons.FullStop(reason) + " " + guidance),
            StatusTone.Bad,
            FeedbackKind.Gizmo,
            Refusal.CodeOf(e)
        );
    }

    void LogGroupVerdicts()
    {
        if (loggedVerdicts == loadId)
            return;
        loggedVerdicts = loadId;
        if (!PatcherLog.DebugEnabled)
            return;
        var entries = inventory?.Entries;
        try
        {
            var report = NativeSceneObjects.Report(
                (scene, path) => OutlinerGrouping.IsDissolvedPath(entries, scene, path)
            );
            foreach (var line in SceneObjectChecks.Summary(report))
                PatcherLog.Debug(LoadAttempt.Label + ": " + line);
        }
        catch (Exception e)
        {
            PatcherLog.Debug(
                LoadAttempt.Label
                    + ": The patcher couldn't report the scene object checks: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
    }

    void BeginInspectRefresh(bool preserveFeedback = false, Action? after = null, bool initial = false)
    {
        if (!preserveFeedback)
        {
            feedback.Refreshed();
            DropSelectionProblem();
        }
        Interaction.ClearSnap();
        if (inventory == null)
        {
            AddMapEditorDiagnostic("Inspection is unavailable");
            return;
        }
        NativeSceneObjects.Invalidate();
        Families.Crossings.CrossingDetectionTrack.Invalidate();
        afterSteppedRefresh = after;
        initialSteppedRefresh = initial;
        inventory.BeginSteppedRefresh();
    }

    void StepRefresh(double budget)
    {
        if (inventory is not { RefreshInProgress: true } refreshing)
            return;
        try
        {
            inventoryCheckClock.Restart();
            if (!refreshing.AdvanceRefresh(() => inventoryCheckClock.Elapsed.TotalMilliseconds < budget))
                return;
            CompleteRefresh(refreshing);
        }
        catch (Exception e)
        {
            FailRefresh(e);
        }
    }

    void CompleteSteppedRefresh()
    {
        if (milestoneRereadFrame != 0 && inventory is { RefreshInProgress: false })
            BeginInspectRefresh(preserveFeedback: true);
        if (inventory is not { RefreshInProgress: true } refreshing)
            return;
        try
        {
            refreshing.FinishSteppedRefresh();
            CompleteRefresh(refreshing);
        }
        catch (Exception e)
        {
            FailRefresh(e);
        }
    }

    void CompleteRefresh(SceneInventory refreshing)
    {
        var after = afterSteppedRefresh;
        ForgetSteppedRefresh();
        FinishInspectPostSteps(refreshing);
        after?.Invoke();
        presentation?.RequestRefresh();
    }

    void FailRefresh(Exception e)
    {
        milestoneRereadFrame = 0;
        ForgetSteppedRefresh();
        AddMapEditorDiagnostic(PatcherLog.Reason(e, useBaseException: true));
        presentation?.RequestRefresh();
    }

    void ForgetSteppedRefresh()
    {
        afterSteppedRefresh = null;
        initialSteppedRefresh = false;
    }

    void CancelSteppedRefresh()
    {
        if (initialSteppedRefresh)
            filled = false;
        ForgetSteppedRefresh();
        inventory?.CancelRefresh();
    }

    void FinishInspectPostSteps(SceneInventory read)
    {
        milestoneRereadFrame = 0;
        feedback.InventoryCurrent();
        LogGroupVerdicts();
        comparedKey = idleKey = ChangeStamp();
        comparedAt = Time.unscaledTime;
        urgentCheck = false;
        nextInventoryCheck = Time.unscaledTime + 5f;
        var inspectedBefore = Selected != null;
        if (Selected != null)
            Selected = InventoryPresentationState.CurrentSelection(read, Selected);
        lastReadFiles.Read(ModScenePatchFiles.DiscoverEditedMod());
        var activeSession = attachment?.Session is { Blocked: null } s ? s : null;
        scenePatchFileInspection = lastReadFiles.SessionDetails(
            read,
            activeSession?.ModId,
            activeSession?.ScenePatchFileText
        );
        if (NativeSceneObjects.Starters is { Readable: false } unreadable)
            AddMapEditorDiagnostic(StarterPlacements.Unreadable(unreadable.Error));
        status = InventoryPresentationState.InventoryRead(inspectedBefore && Selected == null);
    }

    void Inspect(bool preserveFeedback = false)
    {
        CancelSteppedRefresh();
        if (!preserveFeedback)
            feedback.Refreshed();
        Interaction.ClearSnap();
        try
        {
            var read = inventory ?? throw new InvalidOperationException("Inspection is unavailable");
            read.Refresh();
            FinishInspectPostSteps(read);
        }
        catch (Exception e)
        {
            AddMapEditorDiagnostic(PatcherLog.Reason(e, useBaseException: true));
        }
    }

    void UpdateShownDefinitions()
    {
        if (
            !lastReadFiles.ShownOutdated
            || inventory == null
            || refreshFrame != 0
            || replayFrame != 0
            || inventory.RefreshInProgress
        )
            return;
        lastReadFiles.Shown();
        var activeSession = attachment?.Session is { Blocked: null } s ? s : null;
        try
        {
            scenePatchFileInspection = lastReadFiles.SessionDetails(
                inventory,
                activeSession?.ModId,
                activeSession?.ScenePatchFileText
            );
        }
        catch (Exception e)
        {
            AddMapEditorDiagnostic(PatcherLog.Reason(e, useBaseException: true));
        }
        presentation?.RequestRefresh();
    }

    void Focus(SceneObservation entry)
    {
        try
        {
            if (!(entry.Handle is GameObject target) || target == null)
            {
                feedback.Refuse(
                    FocusPlace,
                    "Focus",
                    "The inspected object no longer exists. " + WindowGuidance.RefreshAndInspect
                );
                return;
            }
            var map = (entry.FamilyId == FamilyId.StarterPlacement ? null : Interaction.Selection?.FrameMiddle(entry))
                ?? SceneCoordinates.MapPosition(target.transform);
            var point = FocusTarget.Point(
                entry.FamilyId,
                new double[] { map.x, map.y, map.z },
                TrackPoints(entry),
                out var refusal
            );
            if (point == null)
            {
                feedback.Refuse(
                    FocusPlace,
                    "Focus",
                    EditReasons.Sentence(refusal) + " " + WindowGuidance.RefreshAndInspect
                );
                return;
            }
            FocusPoint(point);
        }
        catch (Exception e)
        {
            feedback.RefuseWithGuidance(FocusPlace, "Focus", e, WindowGuidance.FocusFailed);
        }
    }

    void FocusPoint(double[] point)
    {
        try
        {
            JumpTo(new Vector3((float)point[0], (float)point[1], (float)point[2]));
            feedback.ClearPlace(FocusPlace);
        }
        catch (Exception e)
        {
            feedback.RefuseWithGuidance(FocusPlace, "Focus", e, WindowGuidance.FocusFailed);
        }
    }

    double[][]? TrackPoints(SceneObservation entry)
    {
        if (trackPoses == null || !(entry?.Handle is GameObject target) || target == null)
            return null;
        if (entry.FamilyId != FamilyId.StarterPlacement)
            return null;
        var point = NativeTrackPoses.MarkerPoint(target);
        return point == null ? Array.Empty<double[]>() : new[] { point };
    }

    IReadOnlyList<double[]>? InspectedCut()
    {
        if (!IsStarter || attachment == null)
            return null;
        if (Time.frameCount < cutFrame + 15 && ReferenceEquals(cutOf, Selected.Handle))
            return cut;
        cutFrame = Time.frameCount;
        cutOf = Selected.Handle;
        try
        {
            var body = attachment.Session.StarterCut(Selected.Identity, null);
            cut = body.Where((p, i) => i % 6 == 0 || i == body.Count - 1).ToArray();
        }
        catch
        {
            cut = null;
        }
        return cut;
    }

    bool? InspectedWreck()
    {
        if (!IsStarter || attachment == null)
            return null;
        if (Time.frameCount < wreckFrame + 10 && ReferenceEquals(wreckOf, Selected.Handle))
            return wreck;
        wreckFrame = Time.frameCount;
        wreckOf = Selected.Handle;
        try
        {
            wreck = attachment.Session.StarterWreck(Selected.Identity);
        }
        catch
        {
            wreck = null;
        }
        return wreck;
    }

    bool CurrentWreck()
    {
        const string unread = "The patcher couldn't read the wreck setting.";
        var starter = Selected ?? throw new InvalidOperationException(unread);
        var effective = attachment?.Session.StarterWreck(starter.Identity);
        if (effective == null)
            throw new InvalidOperationException(
                StarterPlacements.WreckReason(NativeSceneObjects.Starters, starter.SetupReaders.ToArray()) ?? unread
            );
        return effective.Value;
    }

    double[]? InspectedTrackPoint()
    {
        if (Selected == null || Selected.FamilyId != FamilyId.StarterPlacement)
            return null;
        if (trackPointFrame != Time.frameCount || !ReferenceEquals(trackPointOf, Selected.Handle))
        {
            trackPointFrame = Time.frameCount;
            trackPointOf = Selected.Handle;
            trackPoint = null;
            if (trackPoses == null)
                trackPointMissing = "The patcher can't access the track graph in this game build.";
            else if (!(Selected.Handle is GameObject target) || target == null)
                trackPointMissing = "The inspected object no longer exists. " + WindowGuidance.RefreshAndInspect;
            else
            {
                try
                {
                    trackPoint = TrackPoints(Selected)?.FirstOrDefault();
                }
                catch
                {
                    trackPoint = null;
                }
                trackPointMissing = trackPoint == null ? StarterPlacements.NoTrackPoint : null;
            }
        }
        return trackPoint;
    }

    string? FocusUnavailable()
    {
        if (Selected == null || Selected.FamilyId != FamilyId.StarterPlacement)
            return null;
        return InspectedTrackPoint() == null ? trackPointMissing : null;
    }

    internal static void JumpTo(Vector3 position)
    {
        var selector = CameraSelector.shared;
        if (selector == null)
            throw new InvalidOperationException("Native camera unavailable");
        selector.JumpToPoint(position, Quaternion.identity, CameraSelector.CameraIdentifier.Strategy);
    }
}
