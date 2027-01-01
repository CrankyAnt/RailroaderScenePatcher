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
        FocusPlace = new("Focus"),
        NativeClickPlace = new("Map Editor");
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
    bool urgentCheck,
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
        landing,
        landingPress,
        released;
    Action? afterSteppedRefresh;
    (string Text, StatusTone Tone, bool FromMarkings)? selectionProblem;
    string? presentationSnapshot,
        problemStamp,
        reloadRequirement,
        severalModifications;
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
    int refreshFrame,
        lookAgainFrame,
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
    object? attachedMapEditor,
        outstandingOwner,
        terrainFor,
        followedOf,
        modeOf,
        trackPointOf,
        cutOf,
        wreckOf;
    bool queuedCompared;
    bool? wreck;
    double[]? trackPoint;
    string? trackPointMissing;
    IReadOnlyList<double[]>? cut;
    ObjectSelection selection = ObjectSelection.None;
    IReadOnlyList<SceneObservation> refreshTargets = Array.Empty<SceneObservation>();
    IReadOnlyList<SceneObservation> lookAgainAt = Array.Empty<SceneObservation>();
    SceneObservation? groupMarkingRead;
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
        CrossingConnectionsPanel crossingConnections,
        ReplacementMarkerIdPanel markerIds,
        MilestoneLinkPanel milestoneLinks,
        MilestonesPanel milestones,
        MilestoneViewer viewer,
        MilestoneStepRow stepRow,
        PadBindingController padBinding,
        (EnteredEdits Edits, EnteredValues Values, EnteredFields Fields) entered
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
        internal CrossingConnectionsPanel CrossingConnections { get; } = crossingConnections;
        internal ReplacementMarkerIdPanel MarkerIds { get; } = markerIds;
        internal MilestoneLinkPanel MilestoneLinks { get; } = milestoneLinks;
        internal MilestonesPanel Milestones { get; } = milestones;
        internal MilestoneViewer Viewer { get; } = viewer;
        internal MilestoneStepRow StepRow { get; } = stepRow;
        internal PadBindingController PadBinding { get; } = padBinding;
        internal EnteredEdits EnteredEdits { get; } = entered.Edits;
        internal EnteredValues EnteredValues { get; } = entered.Values;
        internal EnteredFields EnteredFields { get; } = entered.Fields;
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
    CrossingConnectionsPanel CrossingConnections => Parts.CrossingConnections;
    ReplacementMarkerIdPanel MarkerIds => Parts.MarkerIds;
    MilestoneLinkPanel MilestoneLinks => Parts.MilestoneLinks;
    MilestonesPanel Milestones => Parts.Milestones;
    MilestoneViewer Viewer => Parts.Viewer;
    MilestoneStepRow StepRow => Parts.StepRow;
    PadBindingController PadBinding => Parts.PadBinding;
    EnteredEdits EnteredEdits => Parts.EnteredEdits;
    EnteredValues EnteredValues => Parts.EnteredValues;
    EnteredFields EnteredFields => Parts.EnteredFields;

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
            (
                Target: () => CanShowGizmo() ? Selection.Subject : null,
                Key: () =>
                    String.Join(
                        ",",
                        Selection.Objects.Select(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode)
                    )
                    + "|"
                    + ChangeStamp()
                    + "|"
                    + (inventory?.IsStale),
                Pending: () => Requests.Pending,
                Busy: () =>
                    Requests.Busy
                    || refreshFrame != 0
                    || replayFrame != 0
                    || landingPress
                    || EnteredValues.Typing
                    || inventory?.RefreshInProgress == true
                    || CameraOff
            )
        );
        var enteredEdits = new EnteredEdits(
            feedback,
            row => InspectedGroupPiece(row)?.Center,
            row => ReferenceEquals(row?.Handle, Selected?.Handle) ? CurrentSegments() : Array.Empty<string>(),
            (target, location) => PadBinding.StoredBinding(target, location),
            LandEntered,
            LandEnteredTogether
        );
        var enteredValues = new EnteredValues(
            enteredEdits.Groups,
            () => Selection,
            () => Requests.Busy,
            targets => targets.Updated(row => InventoryPresentationState.CurrentSelection(inventory, row) ?? row),
            targets =>
                feedback.KeepRefusal(
                    targets.Single is { } row
                        ? "Previous object " + (ListedName(row.Identity) ?? row.Identity.Name)
                        : "Previous selection of " + targets.Objects.Count + " objects",
                    left: !ReferenceEquals(targets.Subject, Selection.Subject)
                )
        );
        var enteredFields = new EnteredFields(
            enteredValues,
            kind =>
            {
                if (kind == EnteredKind.TrackLocation)
                    PadBinding.UseFields();
            },
            () =>
            {
                Inspector.Connections.ShowSegmentLength();
                Inspector.ShowMessages();
                presentation?.RequestRefresh();
            }
        );
        var ui = new ScenePatcherUi(
            () => presentation,
            () => Selected,
            () => inventory?.IsStale == true,
            new NativeTrackBindings(),
            () => enteredFields
        );
        var viewer = new MilestoneViewer(steps, () => Milestones.ReadOrder(), MilestoneStepped);
        var stepRow = new MilestoneStepRow(ui, feedback, viewer, () => Inspector.ChoiceBlock);
        void CancelTrackPick()
        {
            if (Interaction.Selection?.Pending?.Purpose == TrackPickPurpose.MilestoneLink)
                CancelSelection();
        }
        var milestoneLinks = new MilestoneLinkPanel(
            ui,
            () => attachment,
            SubmitEdit,
            (
                (linkable, use) =>
                    BeginPick(
                        SelectionKind.TrackSegment,
                        TrackPickPurpose.MilestoneLink,
                        picked => use(picked.Identity.Identifier ?? ""),
                        linkable
                    ),
                CancelTrackPick
            ),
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
                OpenBlock: () => WindowLock.Reason,
                EditBlock: () => Inspector.ChoiceBlock ?? EmptyFileCleanup.CleanupCommandBlock(),
                PickBlock: () => Interaction.Selection == null ? EditReasons.SelectionUnavailable : null,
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
                    Inspector.ShowTab(InspectorTab.Milestone);
                },
                RevealRow: () => Outliner.RevealMilestoneRow(),
                RevealFilteredRow: () => Outliner.RevealFilteredMilestoneRow(),
                RebuildRows: () => Outliner.RebuildRows(),
                ChangeStamp: ChangeStamp
            )
        );
        var outliner = new OutlinerPanel(
            ui,
            () => Selection,
            () => inventory,
            feedback,
            () => UiAccess.HasLastShownTooltip(global::UI.Tooltips.UITooltipController.Shared),
            (
                FileLock: () => new WindowLock(FilePanel.Kind, duplicate: false),
                LeaveCircuitEditor: next => CrossingConnections.LeaveCircuitEditor(next),
                AskBeforeSelecting: (target, name, select) =>
                    Duplicate.AskBeforeOutlinerSelection(target, name, select),
                ClearInspection: ClearInspection,
                Select: SelectTogether,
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
                ChangeStamp: ChangeStamp,
                EditBlock: EditBlock,
                FileLocked: () => FilePanel.Locked,
                Busy: () =>
                    Requests.Busy || refreshFrame != 0 || replayFrame != 0 || inventory?.RefreshInProgress == true
            ),
            (
                ActiveTab: () => Inspector.ActiveTab,
                ShowTab: tab => Inspector.ShowTab(tab),
                ChoiceBlock: () => Inspector.ChoiceBlock,
                PickBlock: () => Inspector.CoveragePickBlock,
                DrawBell: builder => Inspector.DrawCrossingBell(builder)
            ),
            interaction,
            (
                BeginPick: (purpose, use) => BeginPick(SelectionKind.TrackSegment, purpose, use),
                CancelSelection: CancelSelection
            ),
            (
                EndMark: at => CoverageRoutes.EndMark(trackPoses, at),
                Surfaces: (route, owner) => new CircuitSurfaces(route, owner, trackPoses),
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
                    CrossingConnections.CloseForm();
                    Selected = InventoryPresentationState.CurrentSelection(inventory, entry);
                    ReadPlacement();
                },
                ShowTab: tab => Inspector.ShowTab(tab)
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
                Pending: () => Requests.EditPending,
                Busy: () => Requests.Busy,
                FileLocked: () => FilePanel.Locked,
                EndEdits: () =>
                {
                    Interaction.StopSelecting();
                    CancelGizmo();
                    CrossingConnections.CloseForm();
                    MarkerIds.CloseRepair();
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
            enteredEdits.Binding,
            feedback,
            transform,
            (
                ConnectionsOpen: () => Inspector.ActiveTab == InspectorTab.Connections,
                EditBlock: () => EditBlock() ?? SupportedEdits.DuplicateMarkerId(Selected)?.ShortText,
                Busy: () => Requests.Busy || CameraOff,
                Refreshing: () => refreshFrame != 0 || replayFrame != 0,
                ChangeStamp: ChangeStamp,
                FieldEdited: () => EnteredValues.TypingIn(EnteredKind.TrackLocation)
            ),
            (
                ApplyBinding: ApplyPadBinding,
                FieldsShown: () =>
                {
                    EnteredFields.Show();
                    Inspector.Connections.ShowSegmentLength();
                },
                RequestRefresh: () => presentation?.RequestRefresh(),
                GizmoUnavailable: problem => GizmoUnavailable(problem, WindowGuidance.SetBindingByHand)
            )
        );
        var inspector = new InspectorLayout(
            ui,
            Snapshot,
            Actions(interaction),
            feedback,
            enteredEdits,
            outliner,
            filePanel,
            duplicate,
            crossingConnections,
            markerIds,
            milestoneLinks,
            milestones,
            padBinding,
            emptyFileCleanup,
            recovery,
            builder => CompactWindow.Draw(builder)
        );
        var compactWindow = new CompactWindowView(ui, inspector, outliner, () => Selected, interaction);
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
            crossingConnections,
            markerIds,
            milestoneLinks,
            milestones,
            viewer,
            stepRow,
            padBinding,
            (enteredEdits, enteredValues, enteredFields)
        );
    }

    static string? WorldInputProblemOf(PointerInputRouter? router) => router == null ? null : router.WorldInputProblem;

    InspectorSnapshot Snapshot() =>
        new InspectorSnapshot(
            new InspectorSnapshot.SaveState(
                attachment,
                editingStatus,
                Requests.EditPlace?.Name,
                ChangeStamp,
                (
                    Edit: EditBlock(),
                    Modification: IsStarter ? StarterBlock() : ObjectEditBlock(),
                    Footer: FooterEditBlock(),
                    WindowLock: WindowLock
                )
            ),
            new InspectorSnapshot.InspectedState(
                Selection,
                inventory,
                attachment,
                (
                    ScenePatchFilesStale: lastReadFiles.Stale,
                    Editable: Editable,
                    HoldsSegments: HoldsConstructionSegments
                ),
                severalModifications,
                (
                    FocusUnavailable: FocusUnavailable,
                    TrackPoint: InspectedTrackPoint,
                    GroupPiece: InspectedGroupPiece,
                    EditFacts: PlacementFacts,
                    IsEditable: IsEditable,
                    EditBlock: EditBlockOf
                )
            ),
            new WorldState(
                Interaction.Selection,
                Selected,
                (Interaction.GizmoActive, Interaction.GizmoState),
                Interaction.Snap,
                followsTracks: trackPoses != null,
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
            wreck: InspectedWreck,
            edit: SubmitEdit,
            editTogether: (place, action, change) => EditTogether(place, action, change),
            beginPick: (kind, purpose, use) => BeginPick(kind, purpose, use),
            locationOf: LocationOf,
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
                CancelSelection: CancelSelection,
                ToggleSelecting: ToggleSelecting,
                ClearInspection: () => ClearInspection()
            ),
            focus: (Focus, FocusPoint),
            select: SelectEntry,
            chooseInWorld: ChooseInWorld,
            changeObjectMode: ChangeObjectMode
        );

    void OpenMilestones() =>
        CrossingConnections.LeaveCircuitEditor(() =>
        {
            if (Selection.Any)
                ClearInspection();
            if (Selection.Any)
                return;
            Outliner.ClearCrossingNode();
            Milestones.Show();
        });

    void InspectOn(SceneObservation entry, InspectorTab tab)
    {
        CrossingConnections.ResetPreview();
        Selected = entry;
        Inspector.ShowTab(tab);
        feedback.Inspecting(entry.Handle);
        feedback.View(Inspector.FeedbackView());
    }

    void SelectEntry(SceneObservation? entry)
    {
        CancelGizmo();
        CrossingConnections.ResetPreview();
        if (inventory != null)
            Selected = InventoryPresentationState.CurrentSelection(inventory, entry);
        ReadPlacement();
    }

    internal bool Initialized { get; private set; }
    internal SceneObservation? Selected
    {
        get => selection.Single;
        set => Selection = ObjectSelection.Of(value);
    }

    ObjectSelection Selection
    {
        get => selection;
        set
        {
            if (value.Any)
            {
                if (!ReferenceEquals(value.Subject, selection.Subject))
                    DropSelectionProblem();
                Milestones.Close();
            }
            if (value.Several)
            {
                Outliner.ClearCrossingNode();
                MarkerIds.CloseRepair();
            }
            var typing = EnteredValues.Typing;
            EnteredValues.Select(value, () =>
                selection = typing
                    ? value.Updated(entry => InventoryPresentationState.CurrentSelection(inventory, entry) ?? entry)
                    : value
            );
            EnteredFields.Show();
            Interaction.Selection?.Inspect(value.Single);
        }
    }

    void SelectTogether(ObjectSelection next)
    {
        CancelGizmo();
        CrossingConnections.ResetPreview();
        Selection = next.Updated(entry => InventoryPresentationState.CurrentSelection(inventory, entry));
    }

    internal RequestQueue Requests => requests ?? (requests = new RequestQueue(feedback));
    WindowLock WindowLock => new(FilePanel.Kind, Duplicate.Open);

    [MemberNotNullWhen(true, nameof(Selected))]
    bool IsStarter => Selected != null && Selected.Identity.Structure == StarterPlacementScene.Structure;

    [MemberNotNullWhen(true, nameof(Selected))]
    internal bool IsPad => Selected != null && Selected.Identity.Structure == CrossingPadScene.Structure;

    bool IsManaged => Managed(Selected);

    bool Managed(SceneObservation? entry) => entry != null && attachment?.Session.IsManaged(entry) == true;

    [MemberNotNullWhen(true, nameof(Selected))]
    bool Editable => Selected != null && IsEditable(Selected);

    bool IsEditable(SceneObservation entry) =>
        !Managed(entry) && ObjectOperations.EditableStructure(entry.Identity.Structure) && entry.Handle is GameObject;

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
                        presentation?.IsOpen == true
                            ? selection.ResolveInspectionClick(
                                point,
                                presentation.WorldUiBounds(),
                                Requests.Busy,
                                reportsMiss: !Interaction.KeyHoldsSelecting,
                                ClickKeys()
                            )
                            : default;
                    inputRouter.TakesComplexMarkerClick = selection.TakesComplexMarkerClick;
                    inputRouter.ScrollChoiceList = selection.ScrollChoiceList;
                    WorldInputHooks.MarkerDistance = selection.MarkerDistance;
                    WorldInputHooks.ClickAnswered = NativeClickAnswered;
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
                            + ".",
                        ReportTo.PatcherAuthor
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
                            + ".",
                        ReportTo.PatcherAuthor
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
            Report("capability", status + ".", ReportTo.PatcherAuthor);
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
                        PatcherLog
                            .Cause(e, useBaseException: true)
                            .After("The patcher couldn't place spawn points before the new game started: "),
                        ReportTo.PatcherAuthor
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
                        + WindowGuidance.ReloadMap,
                    ReportTo.PatcherAuthor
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
                    + WindowGuidance.ReloadMap,
                ReportTo.PatcherAuthor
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
                if (scenePatchFile.PresentationError is { } unshown)
                    PatcherLog.Warning(Describe(mod, unshown, ReportTo.PatcherAuthor));
                if (scenePatchFile.Result == null)
                {
                    if (mod.Error != null)
                        EditedScenePatchFileDiagnostic(mod, Describe(mod, mod.Error));
                    continue;
                }
                var result = scenePatchFile.Result;
                if (result.Problem is { } problem)
                {
                    if (result.MapEditorOnly)
                        EditedScenePatchFileDiagnostic(mod, Describe(mod, problem));
                    continue;
                }
                foreach (var item in result.Outcomes)
                {
                    if (!item.Value.Applied && item.Value.MapEditorOnly)
                        EditedScenePatchFileDiagnostic(
                            mod,
                            Describe(mod, (item.Value.Problem ?? default).After(item.Key + ": ")),
                            result.EntryOf(item.Key)
                        );
                }
            }
            catch (Exception e)
            {
                PatcherLog.Warning(
                    Describe(
                        mod,
                        PatcherLog
                            .Cause(e, useBaseException: true)
                            .After("The patcher couldn't finish reporting the problems in this scene patch file: "),
                        ReportTo.PatcherAuthor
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
        if (inventory != null && editorToolsEdits != null && kind != EditorToolsKind.Removed)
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

    static string Describe(LoadedMod loaded, ReportableText message, ReportTo reportTo = ReportTo.Nobody) =>
        ScenePatchFileReport.Line(loaded.Source, message, Version, reportTo).Shown;

    internal void ReportWorld(string text, ReportTo reportTo) => Report("world", text, reportTo);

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

    void Report(string key, string text, ReportTo reportTo) => Report(key, new ReportableText(text, reportTo));

    void Report(string key, ReportableText message, string originator = LoadedMod.PatcherId)
    {
        if (!reported.Add(key))
            return;
        status = message.Shown;
        diagnostics.Add(new SessionDiagnostic(status));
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
        DisposePresentation();
        Interaction.Selection?.Cancel();
        selectionProblem = null;
        CrossingConnections.ResetPreview();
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
            attachment.LandEntered = EnteredFields.Land;
            attachment.LandEnteredBefore = EnteredFields.LandBefore;
            attachment.VersionChanged = VersionChanged;
            attachment.SaveRefused = check =>
            {
                feedback.Refuse(SavePlace, FeedbackText.PlaceName, check.Reason);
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
                    + ".",
                ReportTo.PatcherAuthor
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
            presentation.ValueFields = EnteredFields;
            presentation.PartialRefresh = Inspector.TryPartialRefresh;
            presentation.RefreshAroundField = Inspector.RefreshAroundField;
            presentation.ResetRequested = ResetLayout;
            presentation.FieldEntered = Interaction.StopSelecting;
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
                    + WindowGuidance.ReloadMapEditor,
                ReportTo.PatcherAuthor
            );
            PatcherLog.Debug(() => PatcherLog.ExceptionDetail + e);
        }
    }

    void DisposePresentation()
    {
        collaborators?.EnteredValues.Drop();
        presentation?.Dispose();
        presentation = null;
    }

    void WindowClosed()
    {
        EnteredFields.Land();
        CancelSteppedRefresh();
        CancelGizmo();
        EndWorldChoice();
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
        parts?.MilestoneLinks.Reset();
        parts?.Viewer.End();
        milestoneRereadFrame = 0;
        presentation?.SetFileLock(FilePanelState.Kind.None);
        if (parts != null)
            CrossingConnections.ResetPreview();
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
        var picking = Interaction.Selection?.Pending != null || Duplicate.Placing;
        inputRouter.WorldPicking = open && picking;
        inputRouter.WorldInspecting = open && Interaction.Selection?.Selecting != null;
        inputRouter.WorldEditing =
            openWindow != null
            && (
                picking
                || openWindow.FieldEdited
                || openWindow.ListOpen
                || Interaction.GizmoActive
                || PadBinding.Dragging
            );
        WorldInputHooks.MarkersClickable = inputRouter.WorldInspecting;
        WorldInputHooks.PlacementContext(
            open && (CanShowGizmo() || Inspector.ActiveTab == InspectorTab.Connections && IsPad)
                ? Selection.Subject
                : null
        );
    }

    void NativeClickAnswered(NativeClick answer)
    {
        feedback.ClearPlace(NativeClickPlace);
        if (answer == NativeClick.HeldBackWithMessage)
            feedback.AddNotice(
                NativeClickPlace,
                "Click ignored near the gizmo or a marker. Click Clear here or zoom in.",
                StatusTone.Plain
            );
    }

    void ModObjectsChanged()
    {
        feedback.Refreshed();
        OwnChange();
        fullRefresh = true;
        refreshTargets = Array.Empty<SceneObservation>();
        refreshFrame = Time.frameCount + 2;
        inventory?.CancelFreshnessCheck();
    }

    void RefreshAfterEdit(
        EditDrafts? drafts,
        FeedbackPlace? placementPlace = null,
        IReadOnlyList<SceneObservation>? entries = null
    )
    {
        refreshFrame = Time.frameCount + 2;
        refreshTargets = entries ?? Selection.Objects;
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
                CrossingConnections.ResetPreview();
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
        var listed = new HashSet<SceneObservation>(current.Entries);
        var kept = Selection.Updated(entry =>
            ReferenceEquals(entry, before) ? updated
            : listed.Contains(entry) ? entry
            : InventoryPresentationState.CurrentSelection(current, entry)
        );
        if (!kept.IsSame(Selection))
            Selection = kept;
    }

    void FollowMilestoneView()
    {
        var open = presentation is { IsOpen: true };
        var milestone = open ? Inspector.ShownLink.Milestone : null;
        Viewer.Follow(open && Outliner.ShowsMilestones, milestone);
        if (milestone != null && StepRow.Outdated(milestone))
            presentation?.RequestRefresh();
    }

    void MilestoneStepped()
    {
        prepared?.Runtime.UpdateLinkedObjects();
        CancelSteppedRefresh();
        inventory?.CancelFreshnessCheck();
        milestoneRereadFrame = Time.frameCount + 2;
    }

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
        else if (collaborators != null)
            FollowSelectKey(null);
    }

    bool WorldFree => !Duplicate.Open && !Interaction.GizmoActive && !PadBinding.Dragging;

    bool CanUnfoldSelected(NativePresentation? openWindow) =>
        !Duplicate.Open && !PadBinding.Dragging && openWindow is { RepairMode: false, FieldFocused: false };

    bool CanStartSelecting(NativePresentation? openWindow) => CanUnfoldSelected(openWindow) && !Interaction.GizmoActive;

    void FollowSelectKey(NativePresentation? openWindow)
    {
        bool Allowed() =>
            CanStartSelecting(openWindow)
            && !Requests.Busy
            && inventory is { Entries.Count: > 0 }
            && !MapEditorAccess.IgnoresKeys();
        if (
            Interaction.FollowSelectKey(SelectInWorldKey.Held, applicationFocused, Allowed, selection =>
                TryStartSelecting(selection)
            )
        )
            DropSelectionProblem();
    }

    bool RequestReady(double budget)
    {
        if (
            queuedKey != ChangeStamp()
            || inventory is not { IsStale: false } checking
            || queuedCompared
            || checking.CompletedPasses > queuedPasses
        )
            return true;
        Step(checking, budget);
        return checking.IsStale || checking.CompletedPasses > queuedPasses;
    }

    void RunRequest()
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

    void RefreshEdited()
    {
        refreshFrame = 0;
        var targets = refreshTargets;
        refreshTargets = Array.Empty<SceneObservation>();
        var drafts = pendingEditDrafts;
        pendingEditDrafts = null;
        var place = placementFeedbackPlace;
        placementFeedbackPlace = null;
        try
        {
            var reobserved = !fullRefresh && inventory != null && targets.Count != 0;
            foreach (var target in targets)
                reobserved = reobserved && ReobserveEdited(target);
            fullRefresh = false;
            if (!reobserved)
                Inspect(preserveFeedback: true);
            foreach (var target in targets)
                ReportPartMembership(
                    place,
                    target,
                    InventoryPresentationState.CurrentSelection(inventory, target) ?? Selected
                );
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

    bool ReobserveEdited(SceneObservation target)
    {
        if (
            inventory is not { } current
            || InventoryPresentationState.CurrentSelection(current, target) is not { } edited
            || current.ReobserveRelated(edited) is not { } updated
        )
            return false;
        KeepSelection(current, edited, updated);
        ReobserveMarkerIdHolders(edited, updated);
        return true;
    }

    bool LandEntered(
        SceneObservation target,
        FeedbackPlace place,
        FeedbackText action,
        SessionEdit change,
        string[] submitted,
        PlacementEffect effect
    ) =>
        Land(ObjectSelection.Of(target), place, completed =>
            Edit(place, action, change, completed, submitted: submitted, effect: effect, entry: target)
        );

    bool LandEnteredTogether(ObjectSelection targets, FeedbackPlace place, FeedbackText action, SelectionEdit change) =>
        Land(targets, place, completed => EditTogether(place, action, change, targets, completed));

    bool Land(ObjectSelection targets, FeedbackPlace place, Action<Action<bool>> edit)
    {
        var applied = false;
        landing = true;
        HoldPress();
        try
        {
            edit(done => applied = done);
            if (Requests.EditPending)
            {
                while (!RequestReady(Double.PositiveInfinity)) { }
                RunRequest();
            }
            if (applied)
            {
                Interaction.HoldGizmo();
                PadBinding.Cancel();
                RefreshEdited();
                lookAgainAt = targets.Objects;
                lookAgainFrame = Time.frameCount + 2;
                if (!ReferenceEquals(Selection.Subject, targets.Subject))
                    feedback.ClearPlace(place);
            }
        }
        finally
        {
            landing = false;
        }
        return applied;
    }

    void HoldPress()
    {
        if (!Input.GetMouseButton(0))
            return;
        landingPress = true;
        MapEditorEditingHooks.HoldChrome = true;
    }

    void ReleaseLandingPress()
    {
        if (!landingPress || Input.GetMouseButton(0))
            return;
        landingPress = false;
        MapEditorEditingHooks.HoldChrome = false;
    }

    void LookAgainAtEdited()
    {
        if (
            lookAgainAt.Count == 0
            || Time.frameCount < lookAgainFrame
            || landingPress
            || Requests.Busy
            || inventory is not { RefreshInProgress: false } current
        )
            return;
        var targets = lookAgainAt;
        lookAgainAt = Array.Empty<SceneObservation>();
        var drafts = ReadEditDrafts();
        var updated = false;
        foreach (var target in targets)
            updated |= ReobserveEdited(target);
        if (!updated)
            return;
        ReadPlacement();
        RestoreEditDrafts(drafts);
        presentation?.RequestRefresh();
    }

    void ApplyPadBinding()
    {
        if (Selected is not { } pad || EnteredEditValues.TrackLocation(EnteredEdits.Binding) is not { } location)
            return;
        var (action, change) = EnteredEdits.AtTrackLocation(pad, location);
        Edit(BindingPlace, action, change, submitted: EnteredEdits.Binding);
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
                PatcherLog.Cause(e, useBaseException: true),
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
            MarkerIds.CloseRepair();
            CancelGizmo();
            CrossingConnections.ResetPreview();
            Interaction.Selection?.Cancel();
            InterruptRequest(FilePanelState.Reason(fileLock));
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
            GroupWorld.RefreshPartialDisables();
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
        ReleaseLandingPress();
        EnteredFields.ReleaseKeyboard();
        if (Requests.Pending && RequestReady(EditCheckBudgetMs))
            RunRequest();
        if (refreshFrame != 0 && Time.frameCount >= refreshFrame && !Input.GetMouseButton(0))
            RefreshEdited();
        LookAgainAtEdited();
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
            var inspectedBeforeReplay = Selection;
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
            var replayRefreshedSelection = !Selection.IsSame(inspectedBeforeReplay);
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
            if (!Selection.IsSame(inspectedBeforeReplay))
                ReadPlacement();
            if (replayRefreshedSelection)
                CrossingConnections.ReadOpenAfterReplay();
            if (IsManaged)
            {
                Duplicate.End();
                CancelGizmo();
                CancelPick();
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
        var escapable =
            Requests.Busy
            || presentation is { FieldFocused: true } or { DropdownOpen: true }
            || Interaction.Selection?.Choice != null
            || Interaction.GizmoActive
            || PadBinding.Dragging
            || Interaction.GizmoJustEnded
            || EscapeGizmo()
            || Duplicate.Open;
        if (escapable != escapeHeld)
            try
            {
                if (escapable)
                    UiAccess.RegisterTransientEscapeHandler(HandleEscape);
                else
                    UiAccess.UnregisterTransientEscapeHandler(HandleEscape);
                escapeHeld = escapable;
            }
            catch (Exception e)
            {
                escapeHeld = escapable;
                PatcherLog.Debug(
                    "Escape handling for fields, the world choice, and the gizmo is unavailable: "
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
        if (openWindow != null && !Requests.Busy && Interaction.Selection is { Choice: not null } selection)
        {
            Action? choose =
                selection.Selecting != null ? inspectionClick
                : worldClick is Vector2 at ? () => selection.Pick(at, openWindow.WorldUiBounds())
                : null;
            if (choose != null)
                ChooseInWorld(choose);
        }
        if (
            Interaction.Selection is { Choice: null } idle
            && idle.UnfoldsSelected(
                router == null ? null : router.UnclaimedPress,
                openWindow?.WorldUiBounds() ?? Array.Empty<Rect>(),
                CanUnfoldSelected(openWindow) && !Requests.EditPending
            )
        )
            StartSelecting(idle);
        FollowSelectKey(openWindow);
        if (presentation != null && WorldFree && MapEditorAccess.DeselectPressed())
            Inspector.Deselect(EndWorldChoice);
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
                            + WindowGuidance.PlacementKeptUntilReload,
                        ReportTo.PatcherAuthor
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
                        + EditReasons.Sentence(PatcherLog.Reason(e, useBaseException: true)),
                    ReportTo.PatcherAuthor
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
                            + WindowGuidance.PlacementKeptUntilReload,
                        ReportTo.PatcherAuthor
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
                        + EditReasons.Sentence(PatcherLog.Reason(e, useBaseException: true)),
                    ReportTo.PatcherAuthor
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
        EnteredFields.Release();
        ShowEditBusy();
        if (presentation != null)
        {
            if (open)
            {
                CrossingConnections.CheckEditorContext();
                CrossingConnections.FollowForm();
                Recovery.Track();
                Outliner.WithdrawStaleFit();
                if (Outliner.ShowsMilestones)
                    Milestones.FollowMapEditor();
                var snapshot = PresentationSnapshot();
                feedback.Inspecting(Selection.Subject);
                MarkFollowed();
                MarkBound();
                if (Interaction.Arm())
                    BeginGizmo();
                Inspector.ShowLivePlacement(Interaction.GizmoActive);
                Inspector.ShowLiveGizmoDrag(Interaction.GizmoActive);
                Inspector.ShowSelecting(Interaction.Selection?.Selecting != null);
                LogChoiceProblem();
                feedback.View(Inspector.FeedbackView());
                PadBinding.Arm();
                if (
                    presentation.HelpRegion is { } help
                    && help != Inspector.HelpRegionOf(Inspector.ActiveTab)
                    && HelpCatalog.ForInspectorTab(help)
                )
                    presentation.CloseHelp();
                var inventoryChanged = inventoryPresentation.Observe(
                    inventory,
                    Selection,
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
                    "The patcher couldn't update objects that follow or bind to track: " + PatcherLog.Reason(e) + ".",
                    ReportTo.PatcherAuthor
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
        var pending = Interaction.Selection?.Choice;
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
                    + (session.LastSave == null ? "" : SaveItem.Names(session.LastSave.Completed))
                    + "|"
                    + (session.LastSave == null ? "" : SaveItem.Names(session.LastSave.Outstanding))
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
            Inspector.ActiveTab,
            presentation?.HelpRegion,
            Inspector.ObjectMode,
            Requests.EditPlace?.Name,
            status,
            scene?.Status,
            inventory?.IsStale,
            inventory?.StaleReason,
            lastReadFiles.Stale,
            editingStatus,
            feedback.Place?.Name,
            feedback.Result,
            feedback.Messages.Count,
            MarkerIds.RepairOpen,
            scenePatchFileInspection,
            String.Join("\n", ShownDiagnostics()),
            selectionProblem?.Text,
            WorldInputProblemOf(inputRouter),
            pending?.Purpose,
            pending?.Source?.Label,
            pending?.Problem,
            pending?.Candidate?.Label,
            pending == null ? "" : String.Join("\n", pending.Offers.Select(o => o.Label)),
            Interaction.GizmoState,
            PadBinding.Shown,
            outstanding,
            problemStamp,
            reloadRequirement,
            MapEditorReload.UnavailableReason,
            TerrainSnapshot(),
            CrossingConnections.EditorSnapshot,
            Recovery.Snapshot(),
            attachment?.Session.VersionState,
            attachment?.Session.VersionMessage,
            attachment?.Session.SaveRefusal,
            attachment?.Session.ObservedVersion,
            FilePanel.ImportSnapshot(),
            Milestones.Snapshot(),
            Viewer.ResetState,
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
            outstandingText = SaveItem.Names(session.Outstanding(attached.NativeDirty));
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
                            + WindowGuidance.ClickRetry,
                        StatusTone.Bad,
                        MessageAction.Retry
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
                    + WindowGuidance.ClickRetry,
                StatusTone.Warning,
                MessageAction.Retry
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
                    + ". Reload the map to retry cleanup.",
                ReportTo.PatcherAuthor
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
        DisposePresentation();
        attachedMapEditor = null;
        presentationSnapshot = null;
        Detach();
        Interaction.Selection?.Cancel();
        Requests.Interrupt("you left the Map Editor before the request ran");
        refreshFrame = 0;
        replayFrame = 0;
        refreshTargets = Array.Empty<SceneObservation>();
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
                UiAccess.UnregisterTransientEscapeHandler(HandleEscape);
            }
            catch { }
            escapeHeld = false;
        }
        logWindow?.Abandon();
    }

    bool HandleEscape()
    {
        if (presentation?.CloseDropdown() == true)
            return true;
        var escape = WindowInput.Escape(
            presentation is { FieldFocused: true },
            Interaction.Selection?.Choice?.ListOpen == true,
            Interaction.Selection?.Choice != null,
            Interaction.GizmoActive || PadBinding.Dragging,
            EscapeGizmo()
        );
        if (escape == WindowInput.EscapeStep.LeaveField)
        {
            presentation?.LeaveField();
            return true;
        }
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
        if (WindowInput.HandleEscapeChoice(escape, () => Interaction.Selection?.Choice?.CloseList(), EndWorldChoice))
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
                Requests.WithdrawGizmo();
                Interaction.CloseGizmoUntilChange();
                presentation?.RequestRefresh();
                return true;
        }
        if (Duplicate.Open)
        {
            Duplicate.Cancel();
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
        DisposePresentation();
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
            var marked = Outliner.ShowsMilestones ? ObjectSelection.Of(Milestones.ChosenEntry) : Selection;
            var links = Inspector.ShownLink.Tracks;
            selection.KeepUnfolded(marked.Objects, crossingNodeFrame);
            if (selection.Choice == null && !marked.Any && crossingNodeFrame == null && links.Count == 0)
                return;
            DrawInspectedIcon(overlay, marked.Single);
            selection.Draw(
                marked.Objects,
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

    void BeginPick(
        SelectionKind kind,
        TrackPickPurpose purpose,
        Action<PickedTrack> use,
        HashSet<string>? linkable = null
    )
    {
        CompleteSteppedRefresh();
        if (Interaction.Selection?.Pending != null)
            return;
        CancelGizmo();
        CrossingConnections.ResetPreview();
        try
        {
            var selection = Interaction.Selection
                ?? throw new InvalidOperationException("World selection isn't available in this session");
            var current =
                purpose == TrackPickPurpose.ConstructionSegment
                    ? CurrentSegments().Select(id => SelectionIdentity.Graph(kind, id))
                    : Array.Empty<SelectionIdentity>();
            selection.Begin(kind, purpose, Selected, current, linkable, use);
            selectionProblem = null;
            feedback.ChoiceStarted();
        }
        catch (Exception e)
        {
            selectionProblem = SelectionNotStarted(e);
        }
    }

    static (string Text, StatusTone Tone, bool FromMarkings) SelectionNotStarted(Exception e) =>
        (
            "Couldn't start world selection. " + PatcherLog.Reason(e, useBaseException: true).TrimEnd('.', ' ') + ".",
            StatusTone.Bad,
            false
        );

    void ToggleSelecting()
    {
        if (Interaction.Selection is not { Pending: null } selection)
            return;
        if (selection.Selecting != null)
        {
            if (Interaction.KeepSelectingAfterKey())
                return;
            selectionProblem = null;
            Interaction.StopSelecting();
            return;
        }
        StartSelecting(selection);
    }

    void StartSelecting(SpatialSelection selection)
    {
        selectionProblem = null;
        CompleteSteppedRefresh();
        CrossingConnections.ResetPreview();
        if (TryStartSelecting(selection))
            feedback.ChoiceStarted();
    }

    bool TryStartSelecting(SpatialSelection selection)
    {
        try
        {
            selection.StartSelecting();
            return true;
        }
        catch (Exception e)
        {
            selectionProblem = InventoryPresentationState.FoundNoEditableObjects(inventory)
                ? (EditReasons.NothingToSelect, StatusTone.Plain, false)
                : SelectionNotStarted(e);
            return false;
        }
    }

    void ChooseInWorld(Action choose)
    {
        try
        {
            choose();
            selectionProblem = null;
            SelectFromWorld();
            TakePick();
        }
        catch (Exception e)
        {
            Interaction.Selection?.Choice?.ClearOffers();
            selectionProblem = (
                "The patcher couldn't make a selection where you clicked. "
                    + PatcherLog.Reason(e, useBaseException: true).TrimEnd('.', ' ')
                    + ".",
                StatusTone.Bad,
                false
            );
        }
    }

    void TakePick()
    {
        if (Interaction.Selection is not { Pending: { Candidate: { } candidate } pending } selection)
            return;
        var forObject = pending.Source == null ? null : Selected?.Identity.Path;
        if (selection.TakePick())
            PatcherLog.Debug(() => SelectionOffers.PickedLog(forObject, candidate.Label));
    }

    static SelectionKeys ClickKeys() =>
        (global::UI.GameInput.IsShiftDown ? SelectionKeys.Add : SelectionKeys.None)
        | (global::UI.GameInput.IsAltDown ? SelectionKeys.Remove : SelectionKeys.None)
        | (SelectInWorldKey.Held ? SelectionKeys.SelectInWorld : SelectionKeys.None);

    void SelectFromWorld()
    {
        if (Interaction.Selection?.TakeSelected() is not var (observation, standsForGroup, keys))
            return;
        var row = standsForGroup
            ? Inspector.GroupRowOf(observation)
            : InventoryPresentationState.CurrentSelection(inventory, observation);
        switch (ObjectSelection.ClickWith(keys, row != null && Selection.Contains(row)))
        {
            case SelectionClick.Select:
                PatcherLog.Debug(() => SelectionOffers.SelectedLog(observation.Identity.Path));
                if (standsForGroup)
                    Inspector.SelectGroupOf(observation);
                else
                    InspectObservation(observation);
                break;
            case SelectionClick.Add when row != null:
                ChangeSelection(current => current.With(row));
                break;
            case SelectionClick.Remove when row != null:
                ChangeSelection(current => current.Without(row));
                break;
        }
    }

    void ChangeSelection(Func<ObjectSelection, ObjectSelection> change)
    {
        if (change(Selection).IsSame(Selection))
            return;
        CrossingConnections.LeaveCircuitEditor(() =>
        {
            var next = change(Selection);
            if (!next.Any)
            {
                ClearInspection();
                return;
            }
            Outliner.ScrollToNextSelection();
            SelectTogether(next);
            ReadPlacement();
            presentation?.RequestRefresh();
        });
    }

    void EndWorldChoice()
    {
        Interaction.StopSelecting();
        CancelSelection();
    }

    void CancelPick()
    {
        if (Interaction.Selection?.Pending != null)
            CancelSelection();
    }

    void CancelSelection()
    {
        Interaction.Selection?.Cancel();
        selectionProblem = null;
        CrossingConnections.ResetPreview();
    }

    bool EscapeGizmo() => PointerOverPanel() && Interaction.GizmoShown;

    bool PointerOverPanel()
    {
        if (presentation == null || !presentation.IsOpen)
            return false;
        var pointer = Input.mousePosition;
        return presentation.PanelBounds.Contains(new Vector2(pointer.x, Screen.height - pointer.y));
    }

    void ClearInspection()
    {
        var waited = Requests.ReleaseInspection(
            Interaction.Selection?.Pending != null,
            CancelSelection,
            () =>
            {
                Interaction.Selection?.Clear();
                selectionProblem = null;
                CancelGizmo();
                CrossingConnections.CloseForm();
                MarkerIds.CloseRepair();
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
            Inspector.ObjectMode = SupportedEdits.InitialObjectMode(following != null);
        }
        if (Selected != null)
        {
            Inspector.ObjectMode = SupportedEdits.ShownObjectMode(Placement(Selected), Inspector.ObjectMode);
            Inspector.EnsureAvailableTab();
        }
        else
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
        var pending = Interaction.Selection?.Choice;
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

    TrackLocation? LocationOf(PickedTrack picked) =>
        Interaction.Locate(picked, refusal =>
            feedback.Refuse(BindingPlace, "Select track location", refusal.Reason + ". " + WindowGuidance.EnterByHand)
        );

    internal string? EditBlock() =>
        Selection.Several ? EditingBlock() ?? SessionBlock() : ObjectEditBlock() ?? severalModifications;

    string? SessionBlock() =>
        attachment?.Session.Blocked is { } blocked ? blocked + " " + WindowGuidance.OpenRecoveryOptions : null;

    string? EditBlockOf(SceneObservation entry) =>
        Managed(entry)
            ? ManagedObject.Refusal
            : ObjectOperations.InspectorEditBlock(IsEditable(entry), entry)
                ?? (Alive(entry) ? null : ObjectGone)
                ?? SeveralModifications(entry.Identity);

    const string ObjectGone = "The inspected object no longer exists. Refresh the outliner.";

    string? FooterEditBlock() =>
        EditingBlock() ?? SessionBlock() ?? (Selection.Several || Alive(Selected) ? null : DuplicateState.Gone);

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
        : Interaction.Selection?.Pending != null ? "Finish or cancel the track or node pick to edit."
        : IsStarter && StarterBlock() is string starterBlock ? starterBlock
        : IsManaged ? ManagedObject.Refusal
        : ObjectOperations.InspectorEditBlock(Editable, Selected)
            ?? (
                Interaction.GizmoActive || PadBinding.Dragging
                    ? "Release the gizmo to apply, or press Escape to cancel."
                : !Alive(Selected) ? ObjectGone
                : null
            );

    string? StarterBlock() => EditingBlock() ?? (Alive(Selected) ? null : DuplicateState.Gone);

    string? EditingBlock() =>
        attachment == null ? (String.IsNullOrEmpty(editingStatus) ? "Editing is unavailable." : editingStatus)
        : FilePanel.Locked ? FilePanelState.Reason(FilePanel.Kind)
        : Interaction.Selection?.Pending != null ? "Finish or cancel the track or node pick to edit."
        : Interaction.GizmoActive || PadBinding.Dragging ? "Release the gizmo to apply, or press Escape to cancel."
        : null;

    internal static bool Alive(SceneObservation? entry) => entry?.Handle is GameObject live && live != null;

    void ChangeObjectMode(ObjectMode mode)
    {
        Interaction.StopSelecting();
        if (
            Selection.Several
                ? !SupportedEdits.UsesGizmo(mode)
                : Selected != null && SupportedEdits.ShownObjectMode(Placement(Selected), mode) != mode
        )
            return;
        if (SupportedEdits.UsesGizmo(mode) && !Interaction.GizmoShown)
        {
            Interaction.RearmGizmo();
            WorldInputHooks.PlacementAction();
        }
        if (Inspector.ObjectMode == mode)
            return;
        CancelPick();
        Inspector.ObjectMode = mode;
        if (SupportedEdits.UsesGizmo(mode))
        {
            if (Interaction.GizmoShown)
            {
                Interaction.SetGizmoMode(Inspector.GizmoMode);
                WorldInputHooks.PlacementAction();
            }
        }
        else
            Interaction.CloseGizmo();
    }

    SupportedEdits.Edit Placement(SceneObservation entry) => SupportedEdits.Placement(entry, PlacementFacts(entry));

    SupportedEdits.Live PlacementFacts(SceneObservation entry)
    {
        var target = entry.Handle as GameObject;
        return new SupportedEdits.Live
        {
            Present = target != null,
            SharedTarget =
                target != null && ObjectOperations.EditableStructure(entry.Identity.Structure)
                    ? SharedTarget(entry)
                    : null,
            MovesCrossingSetup = crossingCoverageScene?.MovesSetup == true,
            MovesCrossing = crossingObjectScene?.MovesCrossing == true,
        };
    }

    object? sharedOf;
    int sharedFrame = -100;
    Refusal? shared;

    Refusal? SharedTarget(SceneObservation entry)
    {
        if (ReferenceEquals(sharedOf, entry) && Time.frameCount < sharedFrame + 30)
            return shared;
        sharedOf = entry;
        sharedFrame = Time.frameCount;
        try
        {
            var count = prepared?.Capabilities.Matching(entry.Identity).Count ?? 1;
            shared =
                count > 1
                    ? new Refusal(
                        RefusalCode.SharedPath,
                        PatchEngine.InspectedShared(entry.Identity, count).TrimEnd('.')
                    )
                    : null;
        }
        catch
        {
            shared = null;
        }
        return shared;
    }

    bool CanShowGizmo() =>
        Selection.Any
        && Inspector.ActiveTab == InspectorTab.Object
        && !FilePanel.Locked
        && !Duplicate.Open
        && !Milestones.Open
        && !MarkerIds.RepairOpen
        && Interaction.Selection?.Pending == null
        && attachment != null
        && attachment.Session.Blocked == null
        && (
            Selected is { } single
                ? SupportedEdits.UsesGizmo(Inspector.ObjectMode)
                    && !IsManaged
                    && severalModifications == null
                    && Placement(single).Reason == null
                : Inspector.MoveRefusal(Selection) == null
        );

    static bool CameraOff => Camera.main == null;

    void ReadPlacement()
    {
        EnteredValues.Fill();
        MarkerIds.Fields[0] = MarkerIds.CurrentMarkerId();
        EnteredFields.Show();
    }

    EditDrafts? ReadEditDrafts(string[]? submitted = null)
    {
        if (Selected == null)
            return null;
        var groups = EnteredValues
            .Groups.Select(group => (group.Label, Fields: group.Texts, Observed: group.Own(Selection)))
            .Append((Label: "Replacement ID", MarkerIds.Fields, Observed: new[] { MarkerIds.CurrentMarkerId() }))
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
        EnteredFields.Show();
    }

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
        bool editing = EnteredValues.TypingIn(EnteredKind.Placement),
            shown = Interaction.Gizmo != null,
            pending = Requests.Pending || refreshFrame != 0;
        if (editing || shown || pending)
            return;
        var shownPlacement = EnteredEdits.CurrentPlacement(Selected);
        if (!EnteredEditValues.MayFollowGroupMiddle(EnteredEdits.Placement, shownPlacement, editing, shown, pending))
            return;
        var row = Selected;
        groupMarkingPiece = new GroupMarkingGeometry.KeptPiece(row.Handle as GameObject, () => ReadGroupPiece(row));
        Interaction.Selection?.ForgetGroupPiece(row.Handle);
        EnteredEdits.CurrentPlacement(row)?.CopyTo(EnteredEdits.Placement, 0);
        presentation?.RequestRefresh();
    }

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

    void BeginEdit()
    {
        Interaction.StopSelecting();
        presentation?.ClearFocus();
    }

    void QueueRun(
        FeedbackPlace place,
        FeedbackText action,
        Action<Func<SceneObservation, InspectedTarget>> run,
        Action? refused,
        RequestKind kind
    ) => Queue(place, action, (_, pin) => run(pin), refused, kind: kind);

    void SubmitEdit(
        FeedbackPlace place,
        FeedbackText action,
        SessionEdit change,
        bool guarded,
        string[]? submitted,
        string? result,
        Action<bool>? completed,
        PlacementEffect effect
    ) => Edit(place, action, change, completed, guarded, submitted, result, effect);

    void Edit(
        FeedbackPlace place,
        FeedbackText action,
        SessionEdit change,
        Action<bool>? completed = null,
        bool guarded = true,
        string[]? submitted = null,
        string? result = null,
        PlacementEffect effect = PlacementEffect.None,
        SceneObservation? entry = null
    )
    {
        if (landing)
            Interaction.StopSelecting();
        else
            BeginEdit();
        if (submitted == null && effect == PlacementEffect.Fixes)
            submitted = EnteredEdits.Placement;
        Queue(
            place,
            action,
            (attached, pin) =>
            {
                var fixedPlacement = effect == PlacementEffect.Fixes;
                var completion = PadBindingWindow.Completion(
                    IsPad && effect is PlacementEffect.Fixes or PlacementEffect.Follows,
                    action,
                    result
                );
                var current = InventoryPresentationState.CurrentSelection(inventory, entry) ?? entry;
                var edited = current ?? Selected;
                var target = edited?.Identity;
                Func<Outcome?>? guard = guarded && target != null ? () => attached.Session.GuardOutcome(target) : null;
                var drafts = effect == PlacementEffect.Replaces ? null : ReadEditDrafts(submitted);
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
                    OwnChange();
                    RefreshAfterEdit(drafts, fixedPlacement ? place : null, current == null ? null : new[] { current });
                }
                completed?.Invoke(applied);
            },
            () => completed?.Invoke(false)
        );
    }

    void EditTogether(
        FeedbackPlace place,
        FeedbackText action,
        SelectionEdit change,
        ObjectSelection? targets = null,
        Action<bool>? completed = null
    )
    {
        if (landing)
            Interaction.StopSelecting();
        else
            BeginEdit();
        Queue(
            place,
            action,
            (attached, pin) =>
            {
                var edited = targets ?? Selection;
                var drafts = ReadEditDrafts();
                SceneObservation? refused = null;
                string? incomplete = null;
                Outcome? Guard()
                {
                    foreach (var entry in edited.Objects)
                        if (attached.Session.GuardOutcome(entry.Identity) is { } guard)
                        {
                            refused = entry;
                            return guard;
                        }
                    return null;
                }
                Outcome Change(InspectedTarget first)
                {
                    var outcome = change(
                        attached.Session,
                        edited.Objects.Select((entry, i) => (entry, i == 0 ? first : pin(entry))).ToArray()
                    );
                    refused = edited.Objects.FirstOrDefault(entry => ReferenceEquals(entry.Identity, outcome.Target));
                    incomplete = outcome.Notice;
                    return outcome;
                }
                var applied = feedback.Run(
                    place,
                    action,
                    null,
                    inventory,
                    edited.Any ? edited.Objects[0] : null,
                    Change,
                    pin,
                    guard: Guard
                );
                if (applied)
                {
                    OwnChange();
                    RefreshAfterEdit(drafts, entries: edited.Objects);
                }
                else if (edited.Several)
                    ReportNoneChanged(place, refused, incomplete);
                completed?.Invoke(applied);
            },
            () => completed?.Invoke(false)
        );
    }

    void ReportNoneChanged(FeedbackPlace place, SceneObservation? refused, string? incomplete) =>
        feedback.Follow(
            place,
            incomplete
                ?? (
                    refused == null
                        ? "None of the selected objects changed."
                        : "None of the selected objects changed, because "
                            + (ListedName(refused.Identity) ?? refused.DisplayName)
                            + " can't be changed."
                ),
            StatusTone.Bad
        );

    void Queue(
        FeedbackPlace place,
        FeedbackText action,
        Action<MapEditorAttachment, Func<SceneObservation, InspectedTarget>> run,
        Action? refused = null,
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
            Interaction.Selection?.Pending != null ? "a track or node pick is in progress. Finish or cancel it first."
            : Interaction.GizmoActive || PadBinding.Dragging
                ? "the gizmo is being dragged. Release it to apply, or press Escape to cancel."
            : attachment == null ? "editing is unavailable"
            : null;
        if (blocked != null)
        {
            Refuse(blocked);
            return;
        }
        var startsGizmo = kind == RequestKind.Gizmo;
        if (!startsGizmo)
            PostponeGizmo();
        if (RequestQueue.ClearsConnectionsPreviewOnQueue(kind))
            CrossingConnections.ResetPreview();
        var inspectedNow = Selection;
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
                if (startsGizmo && (!inspectedNow.IsSame(Selection) || !CanShowGizmo() || CameraOff))
                {
                    Interaction.RearmGizmo();
                    return;
                }
                if (!inspectedNow.IsSame(Selection))
                {
                    Refuse("you inspected another object before the action could run");
                    return;
                }
                if (ChangeStamp() != queuedKey)
                {
                    inventory?.CancelFreshnessCheck();
                    if (startsGizmo)
                    {
                        Interaction.RearmGizmo();
                        return;
                    }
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
        if (landing || landingPress)
            return;
        Requests.ShowBusyRefusals();
        presentation?.SetEditBusy(Requests.Busy, Requests.WaitingForTerrain, Requests.EditPending);
    }

    void CancelRequest(string reason) => EndRequest(Requests.Cancel, reason);

    void InterruptRequest(string reason) => EndRequest(Requests.Interrupt, reason);

    void EndRequest(Func<string, bool> end, string reason)
    {
        if (!end(reason))
            return;
        inventory?.CancelFreshnessCheck();
        ShowEditBusy();
        presentation?.RequestRefresh();
    }

    void PostponeGizmo()
    {
        if (Requests.WithdrawGizmo())
            Interaction.RearmGizmo();
    }

    void CancelGizmo()
    {
        Requests.WithdrawGizmo();
        Interaction.CloseGizmo();
        PadBinding.Cancel();
    }

    void BeginGizmo()
    {
        Queue(
            EditFeedback.GizmoStartPlace,
            FeedbackText.PlaceName,
            (attached, pin) =>
            {
                var standing = Interaction.Gizmo;
                if (standing == null || !standing.Holding)
                {
                    StartGizmo(Inspector.GizmoMode, attached, pin);
                    return;
                }
                try
                {
                    standing.Rebind(PinSelection(pin));
                    standing.SetMode(Inspector.GizmoMode);
                    feedback.ClearPlace(EditFeedback.GizmoStartPlace);
                }
                catch (Exception e)
                {
                    Interaction.CloseGizmoUntilChange();
                    GizmoUnavailable(e);
                }
            },
            kind: RequestKind.Gizmo
        );
    }

    const string GizmoNeedsObject =
        "To use the gizmo, inspect an object you can edit in the Map Editor. Finish or cancel any track or node pick.";

    (TargetIdentity, InspectedTarget)[] PinSelection(Func<SceneObservation, InspectedTarget> pin) =>
        Selection.Any && Selection.Objects.All(IsEditable)
            ? EditRefusalException.Check(() =>
                Selection.Objects.Select(entry => (entry.Identity, pin(entry))).ToArray()
            )
            : throw new EditRefusalException(GizmoNeedsObject);

    void StartGizmo(
        global::UI.Gizmos.TransformGizmoMode mode,
        MapEditorAttachment attached,
        Func<SceneObservation, InspectedTarget> pin
    )
    {
        try
        {
            if (Interaction.Selection?.Pending != null)
                throw new EditRefusalException(GizmoNeedsObject);
            var edited = Selection;
            var objects = PinSelection(pin);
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
                objects,
                mode,
                trackPlaced,
                () => Requests.Busy || Interaction.ComplexMarkerTakesClick,
                (
                    Begin: () =>
                    {
                        terrainBeforeGizmo = TerrainRevision();
                        drafts = ReadEditDrafts(EnteredEdits.Placement);
                    },
                    Moved: Interaction.StopSelecting
                ),
                (outcome, message) =>
                {
                    if (outcome is { Applied: true, Unchanged: true } && message == null)
                    {
                        Interaction.MarkGizmoEnded();
                        ReadPlacement();
                        RestoreEditDrafts(drafts);
                        return;
                    }
                    Interaction.EndGizmo();
                    if (outcome?.Applied == true)
                        CrossingConnections.ResetPreview();
                    feedback.Report(GizmoPlace, message ?? EditFeedback.GizmoResult(outcome), FeedbackKind.Gizmo);
                    if (edited.Several && outcome is { Applied: false })
                        ReportNoneChanged(
                            GizmoPlace,
                            edited.Objects.FirstOrDefault(entry => ReferenceEquals(entry.Identity, outcome.Target)),
                            outcome.Notice
                        );
                    OwnChange();
                    RefreshAfterEdit(drafts, outcome?.Applied == true && !edited.Several ? GizmoPlace : null);
                    WaitForEditTerrain(terrainBeforeGizmo);
                    attachment?.RefreshChrome();
                }
            );
            feedback.ClearPlace(EditFeedback.GizmoStartPlace);
        }
        catch (Exception e)
        {
            Interaction.CloseGizmoUntilChange();
            GizmoUnavailable(e);
        }
    }

    internal void GizmoUnavailable(Exception e, string? guidance = null)
    {
        var cause = e is EditRefusalException ? e.Message : PatcherLog.Cause(e, useBaseException: true);
        if (!(e is EditRefusalException))
            attachment?.Fault.Fail(
                EditingFailure.GizmoUnavailable,
                cause,
                Selection.Any ? Selection.Objects[0].Identity.Path : null
            );
        feedback.Report(
            EditFeedback.GizmoStartPlace,
            FeedbackText.PlaceName.Then(
                "unavailable: " + (guidance == null ? cause.Shown : EditReasons.FullStop(cause.Shown) + " " + guidance)
            ),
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
                PatcherLog.Debug(() => line, LoadAttempt.Label);
        }
        catch (Exception e)
        {
            PatcherLog.Debug(
                () =>
                    "The patcher couldn't report the scene object checks: "
                    + PatcherLog.Reason(e, useBaseException: true),
                LoadAttempt.Label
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
        CrossingConnections.ResetPreview();
        if (inventory == null)
        {
            AddMapEditorDiagnostic("Inspection is unavailable");
            return;
        }
        NativeSceneObjects.Invalidate();
        Families.Crossings.CrossingDetectionTrack.Invalidate();
        PostponeGizmo();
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
        var inspectedBefore = Selection.Any;
        if (inspectedBefore)
            Selection = Selection.Updated(entry => InventoryPresentationState.CurrentSelection(read, entry));
        lastReadFiles.Read(ModScenePatchFiles.DiscoverEditedMod());
        var activeSession = attachment?.Session is { Blocked: null } s ? s : null;
        scenePatchFileInspection = lastReadFiles.SessionDetails(
            read,
            activeSession?.ModId,
            activeSession?.ScenePatchFileText
        );
        if (NativeSceneObjects.Starters is { Readable: false } unreadable)
            AddMapEditorDiagnostic(StarterPlacements.Unreadable(unreadable.Error));
        status = InventoryPresentationState.InventoryRead(inspectedBefore && !Selection.Any);
    }

    void Inspect(bool preserveFeedback = false)
    {
        CancelSteppedRefresh();
        if (!preserveFeedback)
            feedback.Refreshed();
        CrossingConnections.ResetPreview();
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
                    FeedbackText.PlaceName,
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
                    FeedbackText.PlaceName,
                    EditReasons.Sentence(refusal) + " " + WindowGuidance.RefreshAndInspect
                );
                return;
            }
            FocusPoint(point);
        }
        catch (Exception e)
        {
            feedback.RefuseWithGuidance(FocusPlace, FeedbackText.PlaceName, e, WindowGuidance.FocusFailed);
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
            feedback.RefuseWithGuidance(FocusPlace, FeedbackText.PlaceName, e, WindowGuidance.FocusFailed);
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

    static void JumpTo(Vector3 position)
    {
        var selector = CameraSelector.shared;
        if (selector == null)
            throw new InvalidOperationException("Native camera unavailable");
        selector.JumpToPoint(position, Quaternion.identity, CameraSelector.CameraIdentifier.Strategy);
    }
}
