// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System;
using Game.Events;
using Newtonsoft.Json.Linq;
using Railroader.Modding;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.UI.Outliner;
using RailroaderScenePatcher.UI.Panels;
using RailroaderScenePatcher.UI.Window;
using RailroaderScenePatcher.World.Overlay;
using RailroaderScenePatcher.World;
using TMPro;
using UnityEngine;

namespace RailroaderScenePatcher.Session;

internal sealed class PatcherBehaviour : MonoBehaviour, IDisposable {
    internal const string Version = "0.5.0";
    internal static readonly FeedbackPlace BindingPlace = new("Track binding"), PlacementPlace = new("Placement"), GizmoPlace = EditFeedback.GizmoPlace,
        SnapPlace = new("Snap"), ActivityPlace = new("Activity"), ModificationPlace = new("Modification", general: true),
        SavePlace = new("Save", general: true, fileLevel: true), TerrainPlace = new("Terrain output"), CoveragePlace = new("Crossing coverage"),
        WreckPlace = new("Start derailed"), SegmentsPlace = new("Construction segments"), FollowPlace = new("Follow"), FocusPlace = new("Focus");
    const double InventoryCheckBudgetMs = 2, EditCheckBudgetMs = 8;
    const float ComparedSeconds = 120;

    sealed class NativeOverlapNotices(Func<NativeRows> rows) : IOverlapNotices {
        public void Notice(OverlapNotice notice) => rows().Notice(notice.Key, notice.Target.Scene + "/" + notice.Target.Path, notice.Message);
    }

    internal sealed class PreparedRuntime(PatchEngine engine, NativeInventory native, SceneCapabilities capabilities, NativePatchDiagnostics diagnostics,
        TrackMarkerWorld? markerWorld, TrackMarkerScene? markerScene) {
        internal PatchEngine Engine { get; } = engine;
        internal NativeInventory Native { get; } = native;
        internal SceneCapabilities Capabilities { get; } = capabilities;
        internal NativePatchDiagnostics Diagnostics { get; } = diagnostics;
        internal TrackMarkerWorld? MarkerWorld { get; } = markerWorld;
        internal TrackMarkerScene? MarkerScene { get; } = markerScene;
        internal PatchRuntime Runtime { get; private set; } = new PatchRuntime(engine, diagnostics, Version, Application.version);

        internal ReentryResult Reenter() {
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
    NativeRows? rows;
    NativeRows Rows => rows ?? (rows = new NativeRows(new NativeRowOutput(() => loadId)));
    bool markerChecksFinished;
    InspectionInputBlocker? inputBlocker;
    OverlayCanvas? worldOverlay;
    WorldMapIcon? inspectedIcon;
    bool marksFailed;
    bool worldEditActionOpen, urgentCheck, inMapEditor, staleLogged = true, presentationFailed, fullRefresh, filled, initialSteppedRefresh, escapeHeld, running, applicationFocused, fileCheckAfterFocus, released;
    Action? afterSteppedRefresh;
    (string Text, StatusTone Tone, bool FromMarkings)? selectionProblem;
    string? presentationSnapshot, reloadRequirement, severalModifications;
    InspectorTab? worldEditActionTab;
    string scenePatchFileInspection = "", status = "Initializing", editingStatus = "";
    string loadId = Guid.NewGuid().ToString("N");
    string? idleKey, comparedKey, passKey, surfaceStamp, outstandingKey, outstandingText, lastWorldMarkingException, loggedChoiceProblem, queuedKey, loggedVerdicts;
    int worldEditActionMode, numericEditFocusFrame, refreshFrame, replayFrame, queuedPasses, trackPointFrame = -1, cutFrame = -100, wreckFrame = -100;
    float nextInventoryCheck, nextDefinitionCheck, nextReloadCheck, nextTrackUpdate, comparedAt, nextFileVersionCheck, outstandingUntil;
    object? worldEditActionTarget, attachedMapEditor, refusedMapEditor, outstandingOwner, terrainFor, followedOf, modeOf, trackPointOf, cutOf, wreckOf;
    bool queuedCompared;
    bool? wreck;
    double[]? trackPoint;
    string? trackPointMissing;
    IReadOnlyList<double[]>? cut;
    TMP_InputField? numericEditField;
    SceneObservation? inspected, refreshTarget, groupPlacementRead;
    GroupPlacement.KeptPiece? groupPlacementPiece;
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

    readonly SuppliedDefinitions definitions = new SuppliedDefinitions();
    readonly System.Diagnostics.Stopwatch inventoryCheckClock = new System.Diagnostics.Stopwatch();
    readonly HashSet<string> reported = new HashSet<string>();
    readonly List<string> diagnostics = new List<string>(), editedDiagnostics = new List<string>();
    readonly InventoryPresentationState inventoryPresentation = new InventoryPresentationState();
    readonly EditFeedback feedback = new EditFeedback();
    readonly string[] placementFields = { "", "", "", "", "", "" };
    readonly string[] binding = { "", "a", "" };
    readonly string[] segmentFields = { "" };
    readonly string[] padLengthFields = { "" };
    readonly List<TargetIdentity> replayed = new List<TargetIdentity>();
    readonly List<object> moved = new List<object>();

    sealed class Collaborators(WorldChoice choice, ScenePatcherUi ui, OutlinerPanel outliner, InspectorLayout inspector, CompactRailView compactRail, FilePanel filePanel,
        EmptyFileCleanupPanel emptyFileCleanup, ScenePatchFileRecoveryPanel recovery, DuplicatePanel duplicate, GuidedTaskPanel guided,
        CrossingConnectionsPanel crossingConnections, ReplacementMarkerIdPanel markerIds, PadBindingController padBinding) {
        internal WorldChoice Choice { get; } = choice;
        internal ScenePatcherUi Ui { get; } = ui;
        internal OutlinerPanel Outliner { get; } = outliner;
        internal InspectorLayout Inspector { get; } = inspector;
        internal CompactRailView CompactRail { get; } = compactRail;
        internal FilePanel FilePanel { get; } = filePanel;
        internal EmptyFileCleanupPanel EmptyFileCleanup { get; } = emptyFileCleanup;
        internal ScenePatchFileRecoveryPanel Recovery { get; } = recovery;
        internal DuplicatePanel Duplicate { get; } = duplicate;
        internal GuidedTaskPanel Guided { get; } = guided;
        internal CrossingConnectionsPanel CrossingConnections { get; } = crossingConnections;
        internal ReplacementMarkerIdPanel MarkerIds { get; } = markerIds;
        internal PadBindingController PadBinding { get; } = padBinding;
    }

    Collaborators? collaborators;
    Collaborators Parts => collaborators ?? throw new InvalidOperationException("The patcher behaviour isn't awake yet.");
    WorldChoice Choice => Parts.Choice;
    ScenePatcherUi Ui => Parts.Ui;
    OutlinerPanel Outliner => Parts.Outliner;
    InspectorLayout Inspector => Parts.Inspector;
    CompactRailView CompactRail => Parts.CompactRail;
    FilePanel FilePanel => Parts.FilePanel;
    EmptyFileCleanupPanel EmptyFileCleanup => Parts.EmptyFileCleanup;
    ScenePatchFileRecoveryPanel Recovery => Parts.Recovery;
    DuplicatePanel Duplicate => Parts.Duplicate;
    GuidedTaskPanel Guided => Parts.Guided;
    CrossingConnectionsPanel CrossingConnections => Parts.CrossingConnections;
    ReplacementMarkerIdPanel MarkerIds => Parts.MarkerIds;
    PadBindingController PadBinding => Parts.PadBinding;

    void Awake() => EnsureCollaborators();
    void EnsureCollaborators() {
        if (collaborators != null) return;
        collaborators = BuildCollaborators();
    }
    Collaborators BuildCollaborators() {
        var choice = new WorldChoice(() => trackPoses, () => { CrossingConnections.ResetPreview(); EndWorldEditAction(); },
            (Target: () => !Guided.Enabled && Selected != null && Inspector.ActiveTab == InspectorTab.Placement && Inspector.PlacementMode == SupportedEdits.GizmoMode && !IsPad
                    && Choice.Selection?.Pending == null && Editable && attachment != null && (GameObject)Selected.Handle != null ? Selected.Handle : null,
                Key: () => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Selected) + "|" + ChangeStamp() + "|" + (inventory?.IsStale),
                Pending: () => Requests.Pending,
                Busy: () => Requests.Busy || refreshFrame != 0 || replayFrame != 0 || inventory?.RefreshInProgress == true));
        var ui = new ScenePatcherUi(() => presentation, () => Selected, () => inventory?.IsStale == true,
            (Placement: placementFields, Binding: binding, BindingChanged: () => PadBinding.UseFields(), BindInput: (index, field) => Inspector.BindInput(index, field),
                BeginNumericEdit: BeginNumericWorldEdit));
        var outliner = new OutlinerPanel(ui, () => Selected, () => inventory, feedback,
            () => UiAccess.HasLastShownTooltip(global::UI.Tooltips.UITooltipController.Shared),
            (FileLocked: () => FilePanel.Locked, LeaveCircuitEditor: next => CrossingConnections.LeaveCircuitEditor(next),
                AskBeforeSelecting: (target, name, select) => Duplicate.AskBeforeOutlinerSelection(target, name, select), GuidedSelect: observation => Guided.Select(observation),
                ClearInspection: ClearInspection, Select: observation => {
                    CancelGizmo(); Choice.ClearSnap();
                    Selected = InventoryPresentationState.CurrentSelection(inventory, observation);
                }, ReadPlacement: ReadPlacement, TrackPoints: TrackPoints),
            (DrawLeftBand: builder => Inspector.DrawLeftBandSection(builder), IsChanged: entry => Inspector.IsChanged(entry), IsAdded: entry => Inspector.IsAdded(entry),
                FailureOf: entry => Inspector.FailureOf(entry), EditedModId: () => Inspector.EditedModId));
        var recovery = new ScenePatchFileRecoveryPanel(ui, () => attachment, feedback,
            (Inspect: () => Inspect(), ReadPlacement: ReadPlacement, VersionChanged: VersionChanged, EditingReady: editor => editingStatus = ReadyStatus(editor), ReplaceDiagnostics: ReplaceEditedDiagnostics));
        var filePanel = new FilePanel(ui, () => attachment, feedback, recovery, (VersionChanged: VersionChanged, Inspect: () => Inspect(), ReadPlacement: ReadPlacement,
            ReadDrafts: () => ReadEditDrafts(), RestoreDrafts: RestoreEditDrafts, TrackTerrain: TrackEditTerrain));
        var emptyFileCleanup = new EmptyFileCleanupPanel(ui, () => attachment, feedback, (WindowLock: () => WindowLock, EditingBlock: EditingBlock,
            Busy: () => Requests.Busy, ChangeStamp: ChangeStamp, InventoryStale: () => inventory?.IsStale != false, Queue: QueueRun, BeginEdit: BeginEdit,
            ReadDrafts: () => ReadEditDrafts(), RemovedAll: drafts => {
                CrossingConnections.CloseForm(); Outliner.ClearCrossingNode();
                OwnChange(); fullRefresh = true; RefreshAfterEdit(drafts);
            }));
        var crossingConnections = new CrossingConnectionsPanel(ui, () => Selected, () => inventory, () => attachment, () => crossingCoverageScene, feedback,
            (Edit: SubmitEdit, Queue: QueueRun, ChangeStamp: ChangeStamp, EditBlock: EditBlock, FileLocked: () => FilePanel.Locked, Guided: () => Guided.Enabled),
            (ActiveTab: () => Inspector.ActiveTab, ShowTab: tab => Inspector.ActiveTab = tab, ChoiceBlock: () => Inspector.ChoiceBlock, PickBlock: () => Inspector.CoveragePickBlock,
                DrawBell: builder => Inspector.DrawCrossingBell(builder)),
            choice, (BeginPick: pick => BeginSelection(SelectionKind.TrackSegment, Selected, pick), CancelSelection: CancelSelection),
            (EndMark: at => CoverageRoutes.EndMark(trackPoses, at), Propose: (route, owner) => CircuitRouteWorld.Propose(route, owner, trackPoses),
                Warnings: (route, ranges, owner) => CircuitRouteWorld.Warnings(route, ranges, owner, trackPoses)));
        var blocks = (Edit: (Func<string?>)EditBlock, Starter: (Func<string?>)StarterEditBlock, Unavailable: (Func<string, string?>)(edit => Inspector.EditUnavailable(edit)));
        var markerIds = new ReplacementMarkerIdPanel(ui, () => Selected, () => inventory, () => attachment, feedback, SubmitEdit, blocks,
            (Select: entry => {
                    CancelGizmo(); Choice.ClearSnap();
                    CrossingConnections.ClearCircuitSelection();
                    Selected = InventoryPresentationState.CurrentSelection(inventory, entry);
                    ReadPlacement();
                }, ShowTab: tab => Inspector.ActiveTab = tab,
                GuidedBlock: kind => Guided.Block(kind), StartGuided: kind => Guided.Start(kind)));
        var guided = new GuidedTaskPanel(ui, () => Selected, () => inventory, () => attachment, () => prepared?.Capabilities, feedback, markerIds,
            (Edit: SubmitEdit, Queue: QueueRun, Pending: () => Requests.Pending, CancelRequest: CancelRequest, EditBlock: blocks.Edit, StarterBlock: blocks.Starter,
                ReadPlacement: ReadPlacement, Reselect: entry => { Selected = InventoryPresentationState.CurrentSelection(inventory, entry); ReadPlacement(); }),
            (ActiveTab: () => Inspector.ActiveTab, ShowTab: tab => Inspector.ActiveTab = tab, FeedbackView: () => Inspector.FeedbackView(), ChoiceBlock: () => Inspector.ChoiceBlock,
                Unavailable: blocks.Unavailable, BindingUnavailable: () => Inspector.BindingUnavailable(), EnteredPlacement: (fields, own, observation) => Inspector.EnteredPlacement(fields, own, observation)),
            choice, (BeginSelection: (kind, origin, purpose) => BeginSelection(kind, origin, trackPurpose: purpose), CancelSelection: CancelSelection, BeginSnap: BeginSnap,
                CancelGizmo: CancelGizmo),
            (PlacementValues: PlacementValues, CurrentPlacement: CurrentPlacement, CurrentBinding: CurrentBinding, CurrentWreck: CurrentWreck, StoredBinding: location => location == null ? null : PadBinding.StoredBinding(location)));
        var duplicate = new DuplicatePanel(ui, () => Selected, () => inventory, () => attachment, feedback, outliner, emptyFileCleanup, markerIds.Random.Next,
            (InspectOn: InspectOn, EditingBlock: EditingBlock, Pending: () => Requests.Pending, Busy: () => Requests.Busy, FileLocked: () => FilePanel.Locked,
                EndEdits: () => { CancelGizmo(); Choice.ClearSnap(); CrossingConnections.CloseForm(); EndWorldEditAction(); }, TrackTerrain: TrackEditTerrain,
                ModObjectsChanged: ModObjectsChanged, WorldClick: () => inputBlocker?.WorldClick));
        var padBinding = new PadBindingController(choice, () => attachment, () => prepared?.Capabilities, () => Selected, binding, feedback, transform,
            (ConnectionsOpen: () => Inspector.ActiveTab == InspectorTab.Connections, EditBlock: EditBlock, Guided: () => Guided.Enabled, Busy: () => Requests.Busy,
                Refreshing: () => refreshFrame != 0 || replayFrame != 0, ChangeStamp: ChangeStamp, FieldEdited: () => Inspector.FieldEdited),
            (ApplyBinding: () => Inspector.ApplyBinding(), FieldsShown: () => Inspector.ShowBindingFields(), RequestRefresh: () => presentation?.RequestRefresh(),
                GizmoUnavailable: GizmoUnavailable));
        var inspector = new InspectorLayout(ui, Snapshot, Actions(choice), feedback, (placementFields, binding, segmentFields, padLengthFields), outliner, filePanel, duplicate,
            guided, crossingConnections, markerIds, padBinding, emptyFileCleanup, recovery, builder => CompactRail.Draw(builder));
        var compactRail = new CompactRailView(ui, inspector, outliner, guided, crossingConnections, () => Duplicate.CrossingNodeLabel(), () => Selected, () => inventory, () => attachment,
            choice, () => binding,
            (CurrentPlacement: CurrentPlacement, HoldsConstructionSegments: () => HoldsConstructionSegments, GroupCenter: () => InspectedGroupPiece(Selected) != null,
                TrackPoint: InspectedTrackPoint, FocusUnavailable: FocusUnavailable, Pending: () => Requests.Pending, EditBlock: EditBlock));
        return new Collaborators(choice, ui, outliner, inspector, compactRail, filePanel, emptyFileCleanup, recovery, duplicate, guided, crossingConnections, markerIds, padBinding);
    }

    InspectorSnapshot Snapshot() => new InspectorSnapshot(
        new InspectorSnapshot.SaveState(attachment, editingStatus, Requests.Place?.Name, ChangeStamp,
            (Edit: EditBlock(), Modification: IsStarter ? StarterBlock() : ObjectEditBlock(), Footer: FooterEditBlock(), WindowLock: WindowLock)),
        new InspectorSnapshot.InspectedState(Selected, inventory, attachment, prepared?.Capabilities, (DefinitionsStale: definitions.Stale, Editable: Editable, HoldsSegments: HoldsConstructionSegments,
            MovesCrossingSetup: crossingCoverageScene?.MovesSetup == true, MovesCrossing: crossingObjectScene?.MovesCrossing == true), severalModifications,
            (FocusUnavailable: FocusUnavailable, TrackPoint: InspectedTrackPoint, Segments: CurrentSegments, GroupPiece: InspectedGroupPiece)),
        new WorldState(Choice.Selection, Selected, (Choice.GizmoActive, Choice.GizmoState), Choice.Snap, Choice.PreparedSnap, (ChoosingSnap: Choice.ChoosingSnap, PickedBinding: Choice.HasPickedBinding, FollowsTracks: trackPoses != null),
            selectionProblem, inputBlocker?.WorldInputProblem));

    InspectorActions Actions(WorldChoice choice) => new InspectorActions(
        attachment: () => attachment, worldChoice: choice,
        capabilities: () => prepared?.Capabilities, poses: () => trackPoses, trackTerrain: TrackEditTerrain,
        selected: () => Selected, inventory: () => inventory, currentPlacement: CurrentPlacement, currentBinding: CurrentBinding,
        placementValues: PlacementValues, wreck: InspectedWreck, groupPiece: InspectedGroupPiece,
        edit: SubmitEdit,
        beginSelection: (kind, origin, purpose) => BeginSelection(kind, origin, trackPurpose: purpose),
        commands: (Refresh: () => { CheckFileVersion(); if (!FilePanel.Locked) { OutlinerGrouping.InvalidatePlaces(); BeginInspectRefresh(); } },
            RefreshSeveralModifications: () => severalModifications = SeveralModifications(Selected?.Identity), Inspect: () => Inspect(),
            ConfirmSelection: () => ConfirmSelection(), CancelSelection: () => CancelSelection(), ClearInspection: () => ClearInspection(),
            ConsumeChoice: () => { Choice.Selection?.Consume(); EndWorldEditAction(); }, CancelPickedBinding: () => CancelPickedBinding(),
            DiscardSnap: () => DiscardSnap(), ReadNumericPlacement: () => ReadNumericPlacement()),
        inspectCandidate: observation => { CancelGizmo(); InspectObservation(observation); }, focus: Focus,
        select: SelectEntry,
        beginSnap: BeginSnap, changePlacementMode: ChangePlacementMode, reportSelectionProblem: text => selectionProblem = (text, StatusTone.Bad, false),
        setGizmoTool: tool => { if (Choice.Selection?.Pending != null) return false; Choice.SetGizmoMode(tool); WorldInputHooks.PlacementAction(); return true; });

    void InspectOn(SceneObservation entry, InspectorTab tab) {
        Choice.ClearSnap();
        Selected = entry;
        Inspector.ActiveTab = tab;
        feedback.Inspecting(entry.Handle);
        feedback.View(Inspector.FeedbackView());
    }

    void SelectEntry(SceneObservation? entry) {
        CancelGizmo(); Choice.ClearSnap();
        if (inventory != null) Selected = InventoryPresentationState.CurrentSelection(inventory, entry);
        ReadPlacement();
    }

    internal bool Initialized { get; private set; }
    internal SceneObservation? Selected {
        get => inspected;
        set { inspected = value; Choice.Selection?.Inspect(value); }
    }
    internal RequestQueue Requests => requests ?? (requests = new RequestQueue(feedback));
    WindowLock WindowLock => new(FilePanel.Kind, Duplicate.Open);
    [MemberNotNullWhen(true, nameof(Selected))]
    bool IsStarter => Selected != null && Selected.Identity.Structure == StarterPlacementScene.Structure;
    [MemberNotNullWhen(true, nameof(Selected))]
    internal bool IsPad => Selected != null && Selected.Identity.Structure == CrossingPadScene.Structure;
    [MemberNotNullWhen(true, nameof(Selected))]
    bool Editable => Selected != null && ObjectOperations.EditableStructure(Selected.Identity.Structure) && Selected.Handle is GameObject;
    [MemberNotNullWhen(true, nameof(Selected))]
    bool HoldsConstructionSegments => Selected != null && (Selected.Identity.Structure == ConstructionSceneryScene.Structure
        || (Selected.Identity.Structure == SceneObjects.Structure && Selected.Handle is GameObject root && ConstructionSegmentNative.On(root) != null));

    internal void Initialize(IModContext value) {
        EnsureCollaborators();
        Outliner.LoadStoredWidth();
        Initialized = true;
        feedback.Describe = message => {
            var outstanding = "";
            try { if (attachment != null) outstanding = " Outstanding: " + attachment.Outstanding(); } catch { }
            string? file = null;
            try { file = attachment?.FileLabel; } catch { }
            return feedback.LogLine(message, Selected?.Identity.Path, file) + outstanding;
        };
        try {
            inMapEditor = ModScenePatchFiles.IsMapEditor;
            var parts = PrepareRuntime(value);
            if (inMapEditor) {
                inventory = NewInventory(parts.Native);
                var selection = new SpatialSelection(parts.Native, () => inventory?.Entries, row =>
                    row != null && Selected != null && ReferenceEquals(row.Handle, Selected.Handle) && TargetIdentity.SameObject(row.Identity, Selected.Identity)
                        ? InspectedGroupPiece(Selected) : ReadGroupPiece(row));
                Choice.Start(selection);
                try {
                    inputBlocker = gameObject.AddComponent<InspectionInputBlocker>();
                    inputBlocker.Initialize(selection.WorldInput);
                    inputBlocker.RefreshRegions = SyncInputRegions;
                    inputBlocker.ResolveInspectionClick = point => presentation?.IsOpen == true && !Requests.Busy
                        ? selection.ResolveInspectionClick(point, presentation.WorldUiBounds()) : default;
                    inputBlocker.ScrollChoiceList = selection.ScrollChoiceList;
                } catch (Exception e) {
                    inputBlocker?.Release(); inputBlocker = null;
                    Report("inspection-input", "The patcher couldn't set up world selection: " + PatcherLog.Reason(e, useBaseException: true) + ". " + PatcherLog.ReportToAuthor);
                }
                try { worldOverlay = OverlayCanvas.Create(transform, DrawWorldOverlay); }
                catch (Exception e) {
                    Report("world-overlay", "The patcher couldn't set up world markers and frames: " + PatcherLog.Reason(e, useBaseException: true) + ". " + PatcherLog.ReportToAuthor);
                }
            }
            parts.Capabilities.Live = (target, identity) => target is GameObject live && live != null && live.scene.IsValid() && live.scene.isLoaded &&
                live.scene.name == identity.Scene && SceneHierarchy.PathOf(live.transform) == identity.Path;
            var registration = new FamilyRegistrationContext(parts.Capabilities, trackPlaced) {
                KnownReferrers = KnownReferrers, MarkerScene = parts.MarkerScene,
                MaskHandlers = maskHandlers, Report = (key, message) => Report(key, message),
                SetStatus = message => status = message,
            };
            maskHandlers.AddRange(ModFamilyRegistry.RegisterWorldCapabilities(registration));
            terrainWorld = registration.TerrainWorld; scene = registration.LocationSigns;
            groundMasks = registration.GroundMasks; groundMaskWorld = registration.GroundMaskWorld;
            crossingCoverageScene = registration.CrossingCoverageScene;
            crossingObjectScene = registration.CrossingObjectScene;
            try { parts.Capabilities.Tracks = trackPoses = new NativeTrackPoses(); }
            catch (Exception e) { PatcherLog.Debug("The patcher couldn't prepare to place objects along tracks: " + PatcherLog.Reason(e, useBaseException: true)); }
            PatcherLog.Debug("Finished checking which changes the patcher can make in game version " + Application.version + ".");
            ApplyScenePatchFiles();
        } catch (Exception e) {
            status = "The patcher couldn't prepare to change scene objects: " + PatcherLog.Reason(e, useBaseException: true);
            Report("capability", status + ". " + PatcherLog.ReportToAuthor);
        }
    }

    internal PreparedRuntime PrepareRuntime(IModContext value) {
        EnsureCollaborators();
        if (prepared != null) return prepared;
        inMapEditor = ModScenePatchFiles.IsMapEditor;
        var native = new NativeInventory(() => scene != null);
        OutlinerGrouping.Scene = new OutlinerScene();
        var capabilities = new SceneCapabilities(ModScenePatchFiles.MapIds, native) { MapPatches = ModScenePatchFiles.MapPatchIds, Keys = TargetKeyCache.Of, Resolved = target => TargetKeyCache.Of(target), ModObjectWorld = new ModObjectWorld() };
        var early = new FamilyRegistrationContext(capabilities, trackPlaced) { GroundMasks = groundMasks, KnownReferrers = KnownReferrers };
        maskHandlers.AddRange(ModFamilyRegistry.RegisterEarlyCapabilities(early));
        var engine = new PatchEngine(capabilities);
        if (inMapEditor) engine.AdditionalMarkerClaimSources = ModScenePatchFiles.DiscoverMarkerClaimSources;
        return prepared = new PreparedRuntime(engine, native, capabilities, new NativePatchDiagnostics(Report), early.MarkerWorld, early.MarkerScene);
    }

    internal MarkerCheckWatch BeforeMarkerCheck(IModContext value, Track.TrackMarker marker) {
        var parts = PrepareRuntime(value);
        if (markerChecksFinished) return MarkerCheckWatch.None;
        if (parts.MarkerWorld == null) return MarkerCheckWatch.Because("The patcher couldn't prepare track marker changes before the game's marker check");
        var component = SceneHierarchy.Get(marker.gameObject, TrackMarkerWorld.Milepost) == null ? TrackMarkerWorld.MarkerType : MilepostScene.Component;
        var identity = new TargetIdentity(marker.gameObject.scene.name, SceneHierarchy.PathOf(marker.transform), component);
        return TrackMarkerWorld.DuringEnable(marker.gameObject, () => {
            var result = parts.Runtime.BeforeNativeCheck(ModScenePatchFiles.Discover, identity, marker.gameObject);
            if (result?.EarlyRouteUnavailable != null) PatcherLog.Debug(() => identity.Label + ". " + result.EarlyRouteUnavailable);
            return result == null ? MarkerCheckWatch.Because("No applicable early marker modification") : MarkerCheckWatch.None;
        });
    }

    internal int BeforeNewGameStart(IModContext value) {
        var parts = PrepareRuntime(value);
        var applied = 0;
        foreach (var mod in ModScenePatchFiles.Discover()) {
            if (mod == null || mod.Error != null || !mod.Applicable) continue;
            try { applied += parts.Runtime.BeforeNewGameStart(mod.Json, mod.Source).Outcomes.Values.Count(o => o.Applied); }
            catch (Exception e) { PatcherLog.Warning(Describe(mod, "The patcher couldn't place spawn points before the new game started: " + PatcherLog.Reason(e, useBaseException: true), toMaintainer: true)); }
        }
        return applied;
    }

    internal void ApplyScenePatchFiles() {
        if (prepared is not { } parts) return;
        markerChecksFinished = true;
        if (terrainWorld != null) {
            try { terrainWorld.Rebind(); }
            catch (Exception e) { Report("terrain-rebind", "The patcher couldn't reconnect location signs to the loaded terrain: " + PatcherLog.Reason(e, useBaseException: true) + ". " + WindowGuidance.ReloadMap + " " + PatcherLog.ReportToAuthor); }
        }
        IReadOnlyList<LoadedScenePatchFile> scenePatchFiles;
        try { scenePatchFiles = parts.Runtime.ApplyLoaded(ModScenePatchFiles.Discover(), overlapNotices ?? (overlapNotices = new NativeOverlapNotices(() => Rows))); }
        catch (Exception e) { Report("discovery", "The patcher couldn't finish reading or applying the loaded mods' scene patch files: " + PatcherLog.Reason(e, useBaseException: true).TrimEnd('.') + ". " + WindowGuidance.ReloadMap + " " + PatcherLog.ReportToAuthor); return; }
        string[]? maps = null;
        try { maps = ModScenePatchFiles.MapIds(); } catch { }
        foreach (var scenePatchFile in scenePatchFiles) {
            var mod = scenePatchFile.Mod;
            try { scenePatchFile.WriteLog(LoadAttempt.Number, maps); } catch { }
            try {
                if (scenePatchFile.PresentationError != null) PatcherLog.Warning(Describe(mod, scenePatchFile.PresentationError, toMaintainer: true));
                if (scenePatchFile.Result == null) { if (mod.Error != null) EditedScenePatchFileDiagnostic(mod, Describe(mod, mod.Error)); continue; }
                var result = scenePatchFile.Result;
                if (result.Error != null) { if (result.MapEditorOnly) EditedScenePatchFileDiagnostic(mod, Describe(mod, result.Error)); continue; }
                foreach (var item in result.Outcomes) {
                    if (!item.Value.Applied) {
                        var error = Describe(mod, item.Key + ": " + item.Value.Error);
                        if (item.Value.MapEditorOnly) EditedScenePatchFileDiagnostic(mod, error);
                    } else ReconcileMarkerWarning(parts, mod, item.Key, item.Value);
                }
            } catch (Exception e) { PatcherLog.Warning(Describe(mod, "The patcher couldn't finish checking the game's warnings for this scene patch file: " + PatcherLog.Reason(e, useBaseException: true), toMaintainer: true)); }
        }
        status = "Scene patch files processed. " + (scene?.Status ?? "");
    }

    static void ReconcileMarkerWarning(PreparedRuntime parts, LoadedMod mod, string operation, Outcome outcome) {
        if (parts.MarkerWorld is not { } markerWorld || !mod.Applicable || !(outcome.ResolvedTarget is GameObject target) || target == null || outcome.Target is not { } identity) return;
        var scenePatchFile = JObject.Parse(mod.Json);
        var entry = scenePatchFile["modifications"]?[operation] as JObject ?? throw new InvalidOperationException("The scene patch file has no modification " + operation);
        if (entry["relationships"]?["trackMarker"] is not JObject bindingToken || bindingToken["segment"]?.Type != JTokenType.String) return;
        foreach (var attribution in NativeRepairHooks.Warnings.Where(w => ReferenceEquals(w.Target, target))) {
            if (parts.Runtime.Reconcile(mod.Source, operation, attribution, parts.Diagnostics, () => {
                if (target == null) return false;
                var matches = parts.Capabilities.Resolve(identity);
                if (matches.Count != 1 || !ReferenceEquals(matches[0], target)) return false;
                parts.Capabilities.Preflight(target);
                var actual = markerWorld.Location(target);
                var mapId = (string?)scenePatchFile["sourceMap"]?["mapId"];
                return mapId != null && ModScenePatchFiles.MapIds().Contains(mapId, StringComparer.Ordinal) && actual != null && actual.Segment == (string?)bindingToken["segment"]
                    && actual.End == (string?)bindingToken["end"] && bindingToken["distance"] is { } distance && Math.Abs(actual.Distance - (double)distance) <= 0.001
                    && markerWorld.DependentProblem(target) == null;
            })) PatcherLog.Debug("Removed the verified track marker warning for " + identity.Path + "; early repair unavailable: " + attribution.EarlyRouteUnavailable);
        }
    }

    static string Describe(LoadedMod loaded, string message, bool toMaintainer = false) => ScenePatchFileReport.Line(loaded.Source, message, Version, toMaintainer);
    internal void ReportWorld(string message) => Report("world", message);
    void AddMapEditorDiagnostic(string message) { if (inMapEditor && !diagnostics.Contains(message)) diagnostics.Add(message); }
    void EditedScenePatchFileDiagnostic(LoadedMod mod, string message) {
        AddMapEditorDiagnostic(message);
        if (mod.EditTarget && inMapEditor) editedDiagnostics.Add(message);
    }
    void ReplaceEditedDiagnostics(ScenePatchFileResult? applied) {
        foreach (var message in editedDiagnostics) diagnostics.Remove(message);
        editedDiagnostics.Clear();
        if (applied == null) return;
        string mod;
        try { mod = ModScenePatchFiles.EditedModId(); } catch { mod = "Edited mod"; }
        var messages = applied.Error != null ? new[] { mod + " scene patch file not applied. " + EditReasons.Sentence(applied.Error) }
            : applied.Outcomes.Where(o => !o.Value.Applied).Select(o => mod + "/" + o.Key + " not applied. " + EditReasons.Sentence(o.Value.Error));
        foreach (var message in messages) { AddMapEditorDiagnostic(message); editedDiagnostics.Add(message); }
    }
    void Report(string key, string message, string originator = LoadedMod.PatcherId) {
        if (!reported.Add(key)) return;
        diagnostics.Add(message); status = message;
        Rows.Warning(key, originator, message);
    }

    void Attach() {
        if (!inMapEditor || prepared is not { } parts) return;
        var controller = Game.MapEditor.MapEditorController.Shared;
        var found = controller == null ? null : controller.MapEditor;
        if (ReferenceEquals(found, attachedMapEditor)) { if (found != null) Present(); return; }
        presentation?.Dispose(); presentation = null;
        Choice.Selection?.Cancel(); selectionProblem = null; Choice.ClearSnap();
        Detach(); attachedMapEditor = found; refusedMapEditor = null; presentationSnapshot = null; presentationFailed = false;
        if (found == null) return;
        Present();
        if (MapEditorEditingHooks.Installation.HasFailed) { refusedMapEditor = found; editingStatus = MapEditorEditingHooks.Installation.Reason; return; }
        try {
            attachment = new MapEditorAttachment(parts.Engine, found); MapEditorEditingHooks.Attach(found, attachment.Manager, attachment);
            attachment.VersionChanged = VersionChanged;
            attachment.SaveRefused = check => {
                feedback.Refuse(SavePlace, "Save", check.Reason);
                var alert = FilePanelState.SaveRefusalAlert(presentation != null && presentation.IsOpen, check.Reason, check.FileVersion && attachment.Session.VersionState == FileVersionState.Changed);
                if (alert != null) global::UI.Common.ModalAlertController.PresentOkay(alert.Value.Title, alert.Value.Message);
            };
            attachment.Session.Replayed = identity => replayed.Add(identity);
            attachment.Session.HistoryNotice = feedback.QueueHistoryNotice;
            attachment.Session.ModObjectsChanged = ModObjectsChanged;
            ModScenePatchFiles.Written = text => definitions.Written(ModScenePatchFiles.EditedModId(), text);
            filled = false;
            Choice.Attach(new SnapController(attachment.Session, parts.Capabilities, new NativeSnapScene(parts.Native)));
            editingStatus = attachment.Session.BlockedState ?? ReadyStatus(attachment);
            attachment.RefreshChrome();
        } catch (Exception e) { refusedMapEditor = found; editingStatus = "Editing unavailable: " + PatcherLog.Reason(e, useBaseException: true); }
    }

    static string ReadyStatus(MapEditorAttachment attached) => "Editing ready for " + FilePanelState.ShownPath(attached.PatchPath, System.IO.Path.GetDirectoryName(Application.dataPath));

    void Present() {
        if (inputBlocker == null || presentation != null || presentationFailed) return;
        inputBlocker.Renew();
        if (inputBlocker.RenewProblem != null)
            Report("inspection-input-renew", "The patcher couldn't set up world selection after the Map Editor reloaded: " + inputBlocker.RenewProblem + ". " + PatcherLog.ReportToAuthor);
        if (presentation != null || !inputBlocker.Available || presentationFailed) return;
        try {
            presentation = new NativePresentation(Inspector.DrawWindow, WindowClosed, new NativeUiAccess(UiAccess.LoadImage, UiAccess.TooltipCalloutGroup,
                UiAccess.IsTooltipVisible, window => UiAccess.TryNotifyWindowPositioned(window, out _), ClickedTooltips.Own, ClickedTooltips.Release));
            presentation.PartialRefresh = Inspector.TryPartialRefresh;
            presentation.ResetRequested = ResetLayout;
            presentation.CancelEdit = () => CancelRequest("you cancelled before the edit ran");
            presentation.CompactSwitched = CompactRail.LogSwitch;
            presentation.AutoOpenReady = SessionReady;
            presentation.Logged = line => PatcherLog.Debug(line);
            presentation.Details = builder => presentation.Scroll(builder, 120, content => {
                content.ConfigureLayout(4f); Inspector.DrawSession(content, (status, scene?.Status, reloadRequirement, scenePatchFileInspection, diagnostics));
            }, false);
            presentation.Help = (builder, region) => presentation.Scroll(builder, 80, content => { content.ConfigureLayout(4f); HelpCatalog.Draw(content, region, Ui, ResetLayout); }, false);
            if (presentation.TitleIconProblem != null) PatcherLog.Debug("Scene Patcher title bar icon setup failed for Reset layout or Session details: " + presentation.TitleIconProblem);
            if (presentation.TitleHelpProblem != null) PatcherLog.Debug("Scene Patcher title bar help button setup failed: " + presentation.TitleHelpProblem);
            if (attachment != null) presentation.SetFileLock(FilePanel.Kind);
        } catch (Exception e) {
            presentation = null; presentationFailed = true;
            Report("inspection-presentation", "The Scene Patcher window couldn't open: " + PatcherLog.Reason(e, useBaseException: true).TrimEnd('.') + ". " + WindowGuidance.ReloadMapEditor + " " + PatcherLog.ReportToAuthor);
            PatcherLog.Debug(() => PatcherLog.ExceptionDetail + e);
        }
    }

    void WindowClosed() {
        CancelSteppedRefresh();
        Guided.Cancel();
        CancelGizmo();
        CancelSelection(windowClosed: true);
        CancelRequest("the panel was closed before the request ran");
    }

    static bool SessionReady() {
        try { var state = Game.State.StateManager.Shared; return state == null || state.IsSessionReady; }
        catch { return true; }
    }

    void Detach() {
        CancelSteppedRefresh();
        reloadRequirement = null;
        var parts = collaborators;
        parts?.Duplicate.Detach();
        presentation?.SetFileLock(FilePanelState.Kind.None);
        parts?.Guided.Cancel();
        parts?.Choice.Detach();
        parts?.PadBinding.Cancel();
        CancelRequest("you left the Map Editor before the request ran");
        Requests.ObserveTerrain(false);
        Requests.Refreshed();
        pendingEditDrafts = null;
        ShowEditBusy();
        ModScenePatchFiles.Written = null;
        if (attachment == null) return;
        MapEditorEditingHooks.Detach(attachment);
        attachment.Dispose(); attachment = null;
    }

    void SyncInputRegions() {
        if (inputBlocker == null) return;
        var openWindow = presentation is { IsOpen: true } window ? window : null;
        var open = openWindow != null;
        inputBlocker.SetRegions(open, openWindow?.PanelBounds ?? Rect.zero, presentation == null ? Rect.zero : presentation.EntryBounds);
        inputBlocker.ChoiceListBounds = open && !Requests.Busy && Choice.Selection != null ? Choice.Selection.ChoiceListBounds : default;
        var pendingInspectOnly = Choice.Selection?.Pending?.InspectOnly == true;
        var pendingEdit = Choice.Selection?.Pending != null && !pendingInspectOnly;
        var padBlocks = open && PadBinding.EditBlocks();
        PadDistanceGizmo.Blocking = padBlocks;
        var gizmoShown = Choice.GizmoShown || padBlocks;
        if (worldEditActionOpen && (!open || worldEditActionTab != Inspector.ActiveTab || worldEditActionMode != Inspector.PlacementMode || !ReferenceEquals(worldEditActionTarget, Selected?.Handle)))
            EndWorldEditAction();
        ReleaseUnchangedNumericEdit();
        var placing = Duplicate.Placing;
        inputBlocker.WorldPicking = open && (pendingEdit || placing);
        inputBlocker.WorldInspecting = open && pendingInspectOnly;
        inputBlocker.WorldEditing = open && (Requests.Busy || pendingEdit || worldEditActionOpen || placing);
        inputBlocker.GizmoShown = open && gizmoShown;
        var placement = Inspector.ActiveTab == InspectorTab.Placement;
        var connections = Inspector.ActiveTab == InspectorTab.Connections;
        var recheckingStandingGizmo = Choice.GizmoHolding && Requests.Kind == RequestKind.Gizmo;
        WorldInputHooks.GizmoEditOpen = open && (placement || connections) &&
            (pendingEdit || worldEditActionOpen || placing || Requests.Busy && !recheckingStandingGizmo || connections && Inspector.FieldEdited);
        var gizmoTarget = open && !Guided.Enabled && Selected != null &&
            (placement && Inspector.PlacementMode == SupportedEdits.GizmoMode && !IsPad || connections && IsPad) ? Selected.Handle : null;
        WorldInputHooks.PlacementContext(gizmoTarget);
    }

    void BeginWorldEditAction() {
        worldEditActionOpen = true;
        worldEditActionTab = Inspector.ActiveTab;
        worldEditActionMode = Inspector.PlacementMode;
        worldEditActionTarget = Selected?.Handle;
    }
    void EndWorldEditAction() {
        worldEditActionOpen = false; worldEditActionTab = null; worldEditActionTarget = null; numericEditField = null;
    }
    internal void BeginNumericWorldEdit(TMP_InputField field) {
        BeginWorldEditAction();
        numericEditField = field;
        numericEditFocusFrame = Time.frameCount;
    }
    void ReleaseUnchangedNumericEdit() {
        if (ReferenceEquals(numericEditField, null)) return;
        var focused = numericEditField != null && (numericEditField.isFocused || numericEditFocusFrame == Time.frameCount);
        if (!WindowInput.NumericEditBlocksWorld(focused, placementFields, focused ? null : CurrentPlacement())) EndWorldEditAction();
        if (!focused) numericEditField = null;
    }

    void ModObjectsChanged() {
        OwnChange();
        fullRefresh = true; refreshTarget = null; refreshFrame = Time.frameCount + 2;
        inventory?.CancelFreshnessCheck();
    }
    void RefreshAfterEdit(EditDrafts? drafts, FeedbackPlace? placementPlace = null) {
        refreshFrame = Time.frameCount + 2; refreshTarget = Selected; pendingEditDrafts = drafts;
        placementFeedbackPlace = placementPlace;
        Requests.WaitForRefresh();
        inventory?.CancelFreshnessCheck();
    }
    void ReportPartMembership(FeedbackPlace? place, SceneObservation? before, SceneObservation? after) {
        if (place == null || before == null || after == null || !ReferenceEquals(before.Handle, after.Handle) || before.SeparatePart == after.SeparatePart) return;
        var entries = inventory?.Entries;
        if (after.SeparatePart && after.SeparateFrom is { } from && OutlinerGrouping.SplitFromDissolved(entries, after)) {
            var group = from.Substring(from.LastIndexOf('/') + 1);
            feedback.AddNotice(place, "This part is outside its group's range, so " + group + " is no longer a group. Its parts are now listed on their own.", StatusTone.Plain);
            return;
        }
        feedback.AddNotice(place, after.SeparatePart
            ? "This part is outside its group's range. Scene Patcher now treats it as a separate part."
            : "This part is within its group's range again. It now belongs to the group.", StatusTone.Plain);
    }

    ReferenceScan? KnownReferrers() => inMapEditor && inventory != null && !inventory.IsStale && (running || Compared()) ? NativeInventory.LastReferrers : null;

    void InspectObservation(SceneObservation observation) {
        if (!Guided.Select(observation)) return;
        var entry = inventory == null ? null : inventory.Entries.Any(e => ReferenceEquals(e, observation)) ? observation : InventoryPresentationState.CurrentSelection(inventory, observation);
        void InspectIt() {
            Outliner?.ScrollToNextSelection();
            presentation?.RequestRefresh();
            if (entry != null) { Choice.ClearSnap(); Selected = entry; }
            else { Selected = observation; Inspect(); }
            ReadPlacement();
        }
        if (ReferenceEquals(Selected?.Handle, observation.Handle)) InspectIt();
        else CrossingConnections.LeaveCircuitEditor(InspectIt);
    }

    bool Compared() => inventory != null && !inventory.IsStale && comparedKey != null && comparedKey == ChangeStamp() && Time.unscaledTime - comparedAt < ComparedSeconds;

    void Step(SceneInventory checkedInventory, double budget) {
        if (!checkedInventory.CheckInProgress) passKey = ChangeStamp();
        var before = checkedInventory.CompletedPasses;
        inventoryCheckClock.Restart();
        checkedInventory.AdvanceFreshnessCheck(() => inventoryCheckClock.Elapsed.TotalMilliseconds < budget);
        if (checkedInventory.CompletedPasses != before) { comparedKey = passKey; comparedAt = Time.unscaledTime; }
    }

    void OwnChange() {
        var now = ChangeStamp();
        if (comparedKey != null && comparedKey == idleKey) comparedKey = now;
        idleKey = now;
        definitions.Edited();
    }

    void ReobserveMarkerIdHolders(SceneObservation before, SceneObservation after) {
        if (inventory == null) return;
        foreach (var holder in InventoryPresentationState.OtherMarkerIdHolders(inventory.Entries, before, after)) {
            if (!inventory.Entries.Any(e => ReferenceEquals(e, holder))) continue;
            var updated = inventory.ReobserveRelated(holder);
            if (updated != null) KeepSelection(inventory, holder, updated);
        }
    }

    void KeepSelection(SceneInventory current, SceneObservation before, SceneObservation updated) {
        if (ReferenceEquals(Selected, before)) Selected = updated;
        else if (Selected != null && !current.Entries.Any(e => ReferenceEquals(e, Selected))) Selected = InventoryPresentationState.CurrentSelection(current, Selected);
    }

    void LateUpdate() {
        if (prepared != null) CrossingMastBells.Update();
        presentation?.PauseTooltip();
    }

    void OnApplicationFocus(bool focused) {
        applicationFocused = focused;
        if (focused) fileCheckAfterFocus = true;
    }

    void CheckFileVersion() {
        if (attachment == null) return;
        try {
            var session = attachment.Session;
            session.CheckFileVersion();
            var changed = feedback.ObserveFileVersion(session.FileVersionSnapshot, ScenePatchFileRecoveryPanel.RecoveryPlace);
            if (session.ImportOutdated) { session.ImportOutdated = false; feedback.Report(FilePanel.ImportPlace, FilePanelState.ImportOutdated, StatusTone.Plain); changed = true; }
            if (changed) VersionChanged();
        } catch (Exception e) { attachment.Fault.Fail(EditingFailure.FileCheck, PatcherLog.Reason(e, useBaseException: true), attachment.FileLabel); }
    }

    void VersionChanged() {
        if (attachment != null) feedback.ObserveFileVersion(attachment.Session.FileVersionSnapshot, ScenePatchFileRecoveryPanel.RecoveryPlace);
        var fileLock = FilePanel.Kind;
        if (fileLock != FilePanelState.Kind.None) {
            Duplicate.End();
            CancelGizmo(); Choice.ClearSnap();
            Choice.Selection?.Cancel();
            CancelRequest(FilePanelState.Reason(fileLock));
            EndWorldEditAction();
            presentation?.ClearFocus();
            ReadPlacement();
        }
        presentation?.SetFileLock(fileLock);
        attachment?.RefreshChrome();
        presentation?.RequestRefresh();
    }

    void Update() {
        rows?.Flush();
        ClickedTooltips.Tick();
        LogQueuedVerdicts();
        if (!Initialized || prepared == null) return;
        GroupWorld.Tick();
        GroupWorld.ReportCulling();
        var focused = Application.isFocused;
        if (focused && !applicationFocused) fileCheckAfterFocus = true;
        applicationFocused = focused;
        if (Requests.Pending && !(presentation != null && presentation.IsOpen)) CancelRequest("the panel was closed before the request ran");
        if (Requests.Pending) {
            bool ready;
            if (queuedKey != ChangeStamp() || inventory is not { IsStale: false } checking || queuedCompared || checking.CompletedPasses > queuedPasses) ready = true;
            else { Step(checking, EditCheckBudgetMs); ready = checking.IsStale || checking.CompletedPasses > queuedPasses; }
            if (ready) {
                running = true;
                try { TrackEditTerrain(Requests.Run); } finally { running = false; }
                presentation?.RequestRefresh();
            }
        }
        if (refreshFrame != 0 && Time.frameCount >= refreshFrame && !Input.GetMouseButton(0)) {
            refreshFrame = 0;
            var edited = refreshTarget; refreshTarget = null;
            var drafts = pendingEditDrafts; pendingEditDrafts = null;
            var place = placementFeedbackPlace; placementFeedbackPlace = null;
            try {
                SceneObservation? updated = null;
                if (!fullRefresh && inventory is { } current && edited != null) {
                    updated = current.ReobserveRelated(edited);
                    if (updated != null) { KeepSelection(current, edited, updated); ReobserveMarkerIdHolders(edited, updated); }
                }
                fullRefresh = false;
                if (updated == null) Inspect(preserveFeedback: Requests.Refreshing);
                ReportPartMembership(place, edited, updated ?? Selected);
                Duplicate.InspectPlaced();
                ReadPlacement();
                RestoreEditDrafts(drafts);
            } finally { Requests.Refreshed(); presentation?.RequestRefresh(); }
        }
        FollowGroupModels();
        if ((replayed.Count != 0 || moved.Count != 0) && replayFrame == 0) {
            replayFrame = Time.frameCount + 2; OwnChange(); inventory?.CancelFreshnessCheck();
            if (replayed.Count != 0) feedback.HistoryMoved();
        }
        if (replayFrame != 0 && Time.frameCount >= replayFrame) {
            replayFrame = 0;
            var inspectedBeforeReplay = Selected;
            if (inventory != null) foreach (var identity in replayed.ToArray()) {
                var entry = inventory.Entries.FirstOrDefault(e => TargetIdentity.SameObject(e.Identity, identity));
                if (entry == null) continue;
                var updated = inventory.ReobserveRelated(entry);
                if (updated != null) { KeepSelection(inventory, entry, updated); ReobserveMarkerIdHolders(entry, updated); }
            }
            var replayRefreshedSelection = !ReferenceEquals(Selected, inspectedBeforeReplay);
            if (inventory != null) foreach (var handle in moved.ToArray())
                foreach (var entry in inventory.Entries.Where(e => ReferenceEquals(e.Handle, handle)).ToArray()) {
                    if (!inventory.Entries.Any(e => ReferenceEquals(e, entry))) continue;
                    var updated = inventory.ReobserveRelated(entry);
                    if (updated != null) KeepSelection(inventory, entry, updated);
                }
            if (!ReferenceEquals(Selected, inspectedBeforeReplay)) ReadPlacement();
            if (replayRefreshedSelection) CrossingConnections.ReadOpenAfterReplay();
            replayed.Clear(); moved.Clear(); presentation?.RequestRefresh();
        }
        if (inventory != null && inventory.RefreshInProgress) {
            if (presentation == null || !presentation.IsOpen) CancelSteppedRefresh();
            else if (!Requests.Pending && !Choice.GizmoActive && !PadBinding.Dragging) StepRefresh(EditCheckBudgetMs);
        }
        if (!filled && attachment != null && inventory != null && presentation != null && presentation.IsOpen && inventory.Entries.Count == 0 && refreshFrame == 0 && !inventory.RefreshInProgress) {
            filled = true;
            BeginInspectRefresh(preserveFeedback: false, after: () => { Duplicate.InspectPlaced(); ReadPlacement(); }, initial: true);
        }
        var fieldFocused = presentation != null && presentation.FieldFocused;
        var escapable = Requests.Busy || !fieldFocused && (Choice.Selection?.Pending != null
            || Choice.GizmoActive || PadBinding.Dragging || Choice.GizmoJustEnded
            || EscapeGizmo() || EscapeSnap() || Duplicate.Placing);
        if (escapable != escapeHeld) try {
            if (escapable) UiAccess.RegisterTransientEscapeHandler(HandleEscape);
            else UiAccess.UnregisterTransientEscapeHandler();
            escapeHeld = escapable;
        } catch (Exception e) {
            escapeHeld = escapable;
            PatcherLog.Debug("Escape handling for the world choice and the gizmo is unavailable: " + PatcherLog.Reason(e, useBaseException: true));
        }
        try { Attach(); } catch (Exception e) { editingStatus = "Editing unavailable: " + PatcherLog.Reason(e, useBaseException: true); }
        if (fileCheckAfterFocus && applicationFocused && attachment != null) { fileCheckAfterFocus = false; CheckFileVersion(); }
        if (attachment != null && Time.unscaledTime >= nextFileVersionCheck) { nextFileVersionCheck = Time.unscaledTime + 2f; CheckFileVersion(); }
        MapEditorReload.Poll(attachment);
        UpdateShownDefinitions();
        if (attachment != null && Time.unscaledTime >= nextReloadCheck) { reloadRequirement = attachment.Session.ReloadRequirement; nextReloadCheck = Time.unscaledTime + 1f; }
        var openWindow = presentation is { IsOpen: true } openNow ? openNow : null;
        bool open = openWindow != null;
        var entryStatus = ReloadAdvisor.EntryStatus(open, reloadRequirement);
        presentation?.SetEntryStatus(entryStatus.Caption, entryStatus.Reason);
        if (!open) CancelGizmo();
        SyncInputRegions();
        Duplicate.Tick(open);
        var inspectionClick = inputBlocker?.InspectionClick;
        var worldClick = inputBlocker?.WorldClick;
        if (openWindow != null && !Requests.Busy && Choice.Selection is { Pending: PendingSelection pending } selection) {
            Action? choose = pending.InspectOnly ? inspectionClick : worldClick is Vector2 at ? () => selection.Pick(at, openWindow.WorldUiBounds()) : null;
            if (choose != null) try {
                choose();
                selectionProblem = null;
            } catch (Exception e) {
                selection.Pending?.ClearOffers();
                selectionProblem = ("The patcher couldn't select at the clicked position. " + PatcherLog.Reason(e, useBaseException: true).TrimEnd('.', ' ') + ".", StatusTone.Bad, false);
            }
        }
        if (inMapEditor && open && inventory != null) {
            var key = ChangeStamp();
            if (key != idleKey) { idleKey = key; urgentCheck = true; nextInventoryCheck = 0; feedback.HistoryMoved(); }
            feedback.FlushHistoryNotice();
            var previewing = Choice.GizmoActive || PadBinding.Dragging;
            if (previewing) inventory.CancelFreshnessCheck();
            if (!Requests.Pending && !previewing && refreshFrame == 0 && replayFrame == 0 && !inventory.RefreshInProgress && (inventory.CheckInProgress || Time.unscaledTime >= nextInventoryCheck) && (urgentCheck || Time.frameCount % 3 == 0)) {
                Step(inventory, urgentCheck ? EditCheckBudgetMs : InventoryCheckBudgetMs);
                if (!inventory.CheckInProgress) { nextInventoryCheck = Time.unscaledTime + 5f; urgentCheck = false; }
            }
            if (Time.unscaledTime >= nextDefinitionCheck) {
                nextDefinitionCheck = Time.unscaledTime + 2f;
                try { definitions.Compare(ModScenePatchFiles.Discover()); } catch { definitions.Unreadable(); }
            }
        } else inventory?.CancelFreshnessCheck();
        if (inventory != null && inventory.IsStale != staleLogged) {
            staleLogged = inventory.IsStale;
            if (staleLogged) PatcherLog.Debug("Scene inventory became stale: " + inventory.StaleReason);
        }
        UpdateFollowingAndPads();
        var surfaceKey = ChangeStamp();
        if (surfaceKey != surfaceStamp) { surfaceStamp = surfaceKey; Choice.Selection?.ClearSurface(); }
        var terrainReadFailed = false;
        if (scene != null) try {
            scene.Poll();
            foreach (var failure in scene.Failures)
                Report("terrain/" + LocationSignFamily.Label(failure.Key) + "/" + failure.Value.Error, "Terrain output for " + LocationSignFamily.Label(failure.Key) + " didn't complete: " + failure.Value.Error + ". Completed: " + JoinItems(failure.Value.Completed) + ". Outstanding: " + JoinItems(failure.Value.Outstanding) + ". " + WindowGuidance.PlacementKeptUntilReload + " " + PatcherLog.ReportToAuthor);
        } catch (Exception e) {
            terrainReadFailed = true;
            Report("terrain", "The patcher couldn't check the terrain affected by the changes. " + WindowGuidance.ReloadMapBeforeRetrying + " " + EditReasons.Sentence(PatcherLog.Reason(e, useBaseException: true)) + " " + PatcherLog.ReportToAuthor);
        }
        if (groundMasks != null) try {
            groundMasks.Poll();
            foreach (var failure in groundMasks.Failures) {
                var label = failure.Key is GameObject movedObj && movedObj != null ? SceneHierarchy.PathOf(movedObj.transform) : "an unloaded object";
                Report("terrain/" + label + "/" + failure.Value.Error, "Terrain output for " + label + " didn't complete: " + failure.Value.Error + ". Completed: " + JoinItems(failure.Value.Completed) + ". Outstanding: " + JoinItems(failure.Value.Outstanding) + ". " + WindowGuidance.PlacementKeptUntilReload + " " + PatcherLog.ReportToAuthor);
            }
        } catch (Exception e) {
            terrainReadFailed = true;
            Report("terrain-masks", "The patcher couldn't check the terrain affected by a ground mask. " + WindowGuidance.ReloadMapBeforeRetrying + " " + EditReasons.Sentence(PatcherLog.Reason(e, useBaseException: true)) + " " + PatcherLog.ReportToAuthor);
        }
        if (Requests.WaitingForTerrain) {
            Requests.ObserveTerrain(!terrainReadFailed && TerrainWorkingSince(editTerrain));
            if (terrainReadFailed) feedback.AddNotice(TerrainPlace, "Couldn't verify the terrain update. " + WindowGuidance.ReloadMapBeforeRetrying, StatusTone.Plain);
        }
        ShowEditBusy();
        if (presentation != null) {
            if (open) {
                CrossingConnections.CheckEditorContext();
                Recovery.Track();
                var snapshot = PresentationSnapshot();
                feedback.Inspecting(Selected?.Handle);
                MarkFollowed();
                MarkBound();
                if (Choice.Arm()) BeginGizmo(Inspector.GizmoTool);
                PadBinding.Arm();
                Inspector.ShowLivePlacement();
                Inspector.ShowLiveGizmoDrag(Choice.GizmoActive);
                LogChoiceProblem();
                feedback.View(Guided.Enabled ? Guided.FeedbackView() : Inspector.FeedbackView());
                if (presentation.HelpRegion is { } help && help != Inspector.HelpRegionOf(Inspector.ActiveTab) && HelpCatalog.ForInspectorTab(help))
                    presentation.CloseHelp();
                var inventoryChanged = inventoryPresentation.Observe(inventory, Selected, Outliner.SearchText, Outliner.Filter, ChangeStamp());
                if (snapshot != presentationSnapshot || inventoryChanged) { presentationSnapshot = snapshot; presentation.RequestRefresh(); }
                Inspector.BuildDeferredRows();
            }
            presentation.Tick(); SyncInputRegions();
        }
    }

    void UpdateFollowingAndPads() {
        if (attachment == null || Choice.GizmoActive || PadBinding.Dragging || Time.unscaledTime < nextTrackUpdate) return;
        nextTrackUpdate = Time.unscaledTime + 0.25f;
        try {
            if (!attachment.Session.HasTrackUpdates) return;
            foreach (var item in attachment.Session.ReconcileFollowingAndPads())
                if (item.Value.Applied) {
                    PatcherLog.Debug(() => PatchEditingSession.FollowLogLine(item.Key, item.Value));
                    if (item.Value.ResolvedTarget != null && !moved.Any(known => ReferenceEquals(known, item.Value.ResolvedTarget))) moved.Add(item.Value.ResolvedTarget);
                    Choice.Selection?.ClearSurface();
                } else if (reported.Add("follow/" + item.Key + "/" + item.Value.Error)) {
                    diagnostics.Add(item.Key + (item.Value.UpdatesPadGeometry ? " couldn't rebuild at its bound track location: " : " couldn't follow its track: ") + item.Value.Error);
                    PatcherLog.Debug(() => PatchEditingSession.FollowLogLine(item.Key, item.Value));
                }
        } catch (Exception e) { if (reported.Add("follow/" + PatcherLog.Reason(e))) PatcherLog.Warning("The patcher couldn't update objects that follow or bind to track: " + PatcherLog.Reason(e) + ". " + PatcherLog.ReportToAuthor); }
    }

    internal string? ChangeStamp() { try { return attachment?.ChangeKey; } catch { return null; } }

    string PresentationSnapshot() {
        var pending = Choice.Selection?.Pending;
        string outstanding = "";
        try {
            if (attachment != null) {
                var session = attachment.Session;
                outstanding = OutstandingSnapshot(attachment) + "|" +
                    session.LastSave?.Error + "|" + (session.LastSave == null ? "" : String.Join(", ", session.LastSave.Completed)) + "|" +
                    (session.LastSave == null ? "" : String.Join(", ", session.LastSave.Outstanding)) + "|" +
                    session.IncompleteOperation + "|" + attachment.Fault.Text;
            }
        } catch (Exception e) { outstanding = PatcherLog.Reason(e, useBaseException: true); }
        return String.Join("|", Guided.Enabled, Guided.Step, Guided.Kind, Guided.Message, Guided.Recovery, Inspector.ActiveTab, presentation?.HelpRegion, Inspector.CandidateDetails, Inspector.GizmoTool, Requests.Place?.Name, status, scene?.Status, inventory?.IsStale, inventory?.StaleReason, definitions.Stale, editingStatus, feedback.Place?.Name, feedback.Result,
            scenePatchFileInspection, String.Join("\n", diagnostics), selectionProblem?.Text, inputBlocker?.WorldInputProblem,
            pending?.Purpose, pending?.Source?.Label, pending?.Problem, pending?.Candidate?.Label,
            pending == null ? "" : String.Join("\n", pending.Offers.Select(o => o.Label)),
            Choice.Selection?.Confirmed?.Identity, Choice.PreparedSnap?.Identity, Choice.ChoosingSnap, Choice.GizmoState, PadBinding.Shown, outstanding, reloadRequirement, MapEditorReload.UnavailableReason, TerrainSnapshot(),
            CrossingConnections.EditorOpen, CrossingConnections.PreviewSnapshot, Recovery.Snapshot(), attachment?.Session.VersionState, attachment?.Session.VersionMessage, attachment?.Session.ObservedVersion, FilePanel.ImportSnapshot(),
            attachment?.Session.ModificationCount, attachment?.Session.HasPendingEmptyFileCleanup, attachment?.Session.CanOfferEmptyFileCleanup, Requests.Busy);
    }

    string? OutstandingSnapshot(MapEditorAttachment attached) {
        var session = attached.Session;
        var key = attached.ChangeKey + "|" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(session.LastSave) + "|" + session.IncompleteOperation + "|" + session.Blocked;
        if (!ReferenceEquals(outstandingOwner, attached) || key != outstandingKey || Time.unscaledTime >= outstandingUntil) {
            outstandingText = String.Join(", ", session.Outstanding(attached.NativeDirty));
            outstandingOwner = attached; outstandingKey = key; outstandingUntil = Time.unscaledTime + 1f;
        }
        return outstandingText;
    }

    enum TerrainFollow { Unknown, Stopped, Outstanding, Complete, None }

    const int TerrainOverdueSeconds = 5;
    float? terrainOverdueAt;
    string? terrainChangeKey;
    TerrainFollow? terrainState;

    string TerrainSnapshot() {
        if (attachment == null || Selected == null || !Editable) { terrainFor = null; return ""; }
        var output = attachment.Session.InspectedOutput(Selected, out var problem);
        var state = problem != null ? TerrainFollow.Unknown : output.Error != null ? TerrainFollow.Stopped : output.Outstanding.Count != 0 ? TerrainFollow.Outstanding
            : output.Completed.Count != 0 ? TerrainFollow.Complete : TerrainFollow.None;
        var changeKey = state == TerrainFollow.Outstanding ? attachment.ChangeKey : null;
        if (!ReferenceEquals(terrainFor, Selected.Handle)) { terrainFor = Selected.Handle; terrainState = state; terrainOverdueAt = null; }
        else if (state != terrainState) {
            var was = terrainState;
            terrainState = state; terrainOverdueAt = null;
            if (state == TerrainFollow.Outstanding) { feedback.Follow(TerrainPlace, "Updating terrain…", StatusTone.Plain); terrainOverdueAt = Time.unscaledTime + TerrainOverdueSeconds; }
            else if (state == TerrainFollow.None && was == TerrainFollow.Outstanding) feedback.Follow(TerrainPlace, "Terrain unchanged.", StatusTone.Plain);
            else if (state == TerrainFollow.Complete) { feedback.Follow(TerrainPlace, "Terrain updated.", StatusTone.Good); Choice.Selection?.ClearSurface(); }
            else if (state == TerrainFollow.Stopped) feedback.Follow(TerrainPlace, "Terrain update stopped: " + (output.Error ?? "").TrimEnd('.') + ". " + WindowGuidance.RetryOnChanges, StatusTone.Bad);
        }
        else if (state == TerrainFollow.Outstanding && changeKey != terrainChangeKey) terrainOverdueAt = Time.unscaledTime + TerrainOverdueSeconds;
        terrainChangeKey = changeKey;
        if (state == TerrainFollow.Outstanding && terrainOverdueAt is float due && Time.unscaledTime >= due) {
            terrainOverdueAt = null;
            feedback.Follow(TerrainPlace, "The terrain update is taking longer than " + TerrainOverdueSeconds + " seconds. " + WindowGuidance.RetryOnChanges, StatusTone.Warning);
        }
        return problem ?? String.Join("|", String.Join(";", output.Completed), String.Join(";", output.Outstanding), output.Error);
    }

    internal void BeginAttempt() {
        if (prepared is not { } parts) return;
        EndAttempt();
        markerChecksFinished = false;
        var reentry = parts.Reenter();
        overlapNotices = null;
        rows?.Abandon(); rows = null;
        reported.Clear(); diagnostics.Clear(); editedDiagnostics.Clear();
        loadId = Guid.NewGuid().ToString("N");
        if (inventory != null) { inventory = NewInventory(parts.Native); staleLogged = true; }
        Selected = null; selectionProblem = null; scenePatchFileInspection = "";
        definitions.Reset();
        comparedKey = null; passKey = null; idleKey = null; urgentCheck = false; filled = false; fullRefresh = false;
        terrainFor = null; Outliner.ForgetSelection();
        CrossingConnections.CloseForm();
        feedback.Clear();
        status = "Checking scene patches against the map that's already loaded";
        PatcherLog.Debug("Reconciled scene patch targets for the retained world: " + reentry.Retained + " retained, " + reentry.Released + " released, " + reentry.Failures.Count + " cleanup failures.");
        foreach (var failure in reentry.Failures)
            Report("reentry/" + failure, "The patcher couldn't undo its changes from the previous load of this map: " + failure + ". Reload the map to retry cleanup." + " " + PatcherLog.ReportToAuthor);
    }

    internal void EndAttempt() {
        FlushVerdicts();
        presentation?.Dispose(); presentation = null; attachedMapEditor = null; refusedMapEditor = null; presentationSnapshot = null;
        Detach(); Choice.Selection?.Cancel();
        Requests.Cancel("you left the Map Editor before the request ran"); refreshFrame = 0; replayFrame = 0; refreshTarget = null; placementFeedbackPlace = null;
        replayed.Clear(); moved.Clear();
        CancelSteppedRefresh();
        inventory?.CancelFreshnessCheck();
        if (escapeHeld) {
            try { UiAccess.UnregisterTransientEscapeHandler(); } catch { }
            escapeHeld = false;
        }
        rows?.Abandon();
    }

    bool HandleEscape() {
        if (Requests.Busy) { CancelRequest("you cancelled before the edit ran"); return true; }
        if (Duplicate.ReleasePlacing()) { presentation?.RequestRefresh(); return true; }
        var escape = WindowInput.Escape(
            presentation != null && presentation.FieldFocused,
            Choice.Selection?.Pending?.ListOpen == true,
            Choice.Selection?.Pending != null,
            Choice.GizmoActive || PadBinding.Dragging,
            EscapeGizmo(),
            EscapeSnap());
        if (WindowInput.HandleEscapeChoice(escape, () => Choice.Selection?.Pending?.CloseList(), CancelSelection)) {
            selectionProblem = null;
            presentation?.RequestRefresh();
            return true;
        }
        switch (escape) {
            case WindowInput.EscapeStep.CancelDrag:
                if (PadBinding.Dragging) PadBinding.CancelDrag(); else Choice.CancelGizmoDrag();
                presentation?.RequestRefresh();
                return true;
            case WindowInput.EscapeStep.CancelGizmo:
                if (Requests.Kind == RequestKind.Gizmo) CancelRequest("you cancelled the gizmo before the action could run");
                CancelGizmo();
                presentation?.RequestRefresh();
                return true;
            case WindowInput.EscapeStep.CancelSnap:
                DiscardSnap();
                presentation?.RequestRefresh();
                return true;
        }
        return Choice.GizmoJustEnded;
    }

    internal void Release() { if (released) return; released = true; ReleaseParts(); }
    void ReleaseParts() {
        FlushVerdicts();
        verdictUnloadWatch?.Dispose(); verdictUnloadWatch = null;
        worldOverlay?.Release(); worldOverlay = null;
        presentation?.Dispose(); presentation = null; attachedMapEditor = null;
        Detach(); inputBlocker?.Release(); inputBlocker = null; collaborators?.Choice.Release();
        prepared?.Capabilities.Dispose();
        groundMasks?.Dispose(); groundMasks = null; GroundMaskWorld.Release(groundMaskWorld); groundMaskWorld = null; scene?.Dispose(); scene = null; terrainWorld?.Dispose(); terrainWorld = null; maskHandlers.Clear(); prepared = null; crossingCoverageScene = null; inventory = null; Selected = null;
        rows?.Abandon(); rows = null; overlapNotices = null;
    }

    internal static string JoinItems(IReadOnlyList<string> items) => items.Count == 0 ? "none" : String.Join("; ", items);
    void OnDestroy() { Release(); }
    public void Dispose() => Release();

    void DrawWorldOverlay(OverlayCanvas overlay) {
        if (!isActiveAndEnabled || presentation == null || !presentation.IsOpen) return;
        try { Duplicate.DrawPlacingMark(overlay); }
        catch (Exception e) {
            overlay.Layer(OverlayLayerId.PlacingMark).Hide();
            PatcherLog.Debug("The pointer mark for placing a mod object is unavailable: " + PatcherLog.Reason(e, useBaseException: true));
        }
        if (Choice.Selection is not { } selection) return;
        try {
            var crossingNodeFrame = Duplicate.CrossingNodeFrame();
            if (selection.Pending == null && Selected == null && crossingNodeFrame == null) return;
            DrawInspectedIcon(overlay);
            selection.Draw(Selected, presentation.WorldUiBounds(), overlay, InspectedTrackPoint(), InspectedCut(), crossingNodeFrame, PadBinding.MarkedEnds(), CrossingConnections.ShownRoutes());
            WorldMarkingDrawn(ref marksFailed, null);
        } catch (Exception e) {
            overlay.Layer(OverlayLayerId.MapIcon).Hide();
            selection.HideMarks(overlay);
            WorldMarkingDrawn(ref marksFailed, e);
        }
    }

    void DrawInspectedIcon(OverlayCanvas overlay) {
        if (Selected is not { } shown || !StationMapIconRules.ShowsMapIcon(shown) || !(shown.Handle is GameObject icon) || icon == null) return;
        var layer = overlay.Layer(OverlayLayerId.MapIcon);
        layer.Show();
        if (inspectedIcon?.On(overlay) != true) inspectedIcon = new WorldMapIcon(overlay, layer.Root, "Inspected icon");
        if (!inspectedIcon.Show(icon, icon.transform.position)) layer.Hide();
    }

    void WorldMarkingDrawn(ref bool failed, Exception? e) {
        failed = e != null;
        if (e == null) {
            lastWorldMarkingException = null;
            if (selectionProblem?.FromMarkings == true) selectionProblem = null;
            return;
        }
        selectionProblem = (WorldMarkingDiagnostics.DrawFailed, StatusTone.Bad, true);
        if (!PatcherLog.DebugEnabled) return;
        var detail = e.ToString();
        if (detail != lastWorldMarkingException) { lastWorldMarkingException = detail; PatcherLog.Debug(WorldMarkingDiagnostics.DrawFailed + " " + detail); }
    }

    void BeginSelection(SelectionKind kind, SceneObservation? origin, CoveragePick? coveragePick = null, TrackPickPurpose trackPurpose = TrackPickPurpose.Other) {
        CompleteSteppedRefresh();
        if (Choice.Selection?.Pending != null) return;
        CancelGizmo(); Choice.ClearSnap();
        try {
            var selection = Choice.Selection ?? throw new InvalidOperationException("World selection isn't available in this session");
            IReadOnlyList<SelectionIdentity>? excluded = !coveragePick.HasValue && kind == SelectionKind.TrackSegment && origin != null && ReferenceEquals(origin, Selected)
                ? SelectionOffers.TrackPickExclusions(trackPurpose, CurrentSegments, origin.MarkerLocation?.Segment) : null;
            string? purpose = null;
            switch (coveragePick) {
                case CoveragePick.Start: purpose = "Select the track where the circuit route starts"; break;
                case CoveragePick.End: purpose = "Select the track where the circuit route ends"; break;
                case CoveragePick.Island: purpose = "Select where the road crosses the circuit route"; break;
            }
            selection.Begin(kind, origin, origin == null && kind == SelectionKind.SceneObject, excluded, purpose);
            CrossingConnections.Choosing = coveragePick;
            selectionProblem = null;
            if (selection.Pending?.InspectOnly == false) BeginWorldEditAction();
            if (selection.Pending != null) feedback.ChoiceStarted();
        } catch (Exception e) {
            selectionProblem = kind == SelectionKind.SceneObject && origin == null && InventoryPresentationState.FoundNoEditableObjects(inventory)
                ? (EditReasons.NothingToSelect, StatusTone.Plain, false)
                : ("Couldn't start world selection. " + PatcherLog.Reason(e, useBaseException: true).TrimEnd('.', ' ') + ".", StatusTone.Bad, false);
        }
    }

    void CancelSelection() => CancelSelection(windowClosed: false);
    void CancelSelection(bool windowClosed) { Choice.Selection?.Cancel(windowClosed); selectionProblem = null; Choice.ClearSnap(); }

    bool EscapeGizmo() => PointerOverPanel() && (Choice.GizmoShown || Requests.Kind == RequestKind.Gizmo);
    bool EscapeSnap() => PointerOverPanel() && (Choice.PreparedSnap != null || Requests.Kind == RequestKind.Snap);
    bool PointerOverPanel() {
        if (presentation == null || !presentation.IsOpen) return false;
        var pointer = Input.mousePosition;
        return presentation.PanelBounds.Contains(new Vector2(pointer.x, Screen.height - pointer.y));
    }

    void ClearInspection() {
        if (Guided.Enabled && (Guided.Step == GuidedTaskStep.Values || Guided.Step == GuidedTaskStep.Review) && Choice.Selection?.Pending != null) {
            CancelSelection(); presentation?.RequestRefresh(); return;
        }
        if (!Guided.Select(null)) return;
        Guided.Cancel();
        var waited = Requests.ReleaseInspection(Choice.Selection?.Pending != null, CancelSelection,
            () => { Choice.Selection?.Clear(); selectionProblem = null; CancelGizmo(); Choice.ClearSnap(); CrossingConnections.CloseForm(); Selected = null; },
            "the inspection was cleared before the request ran");
        if (waited) inventory?.CancelFreshnessCheck();
        presentation?.RequestRefresh();
    }

    void MarkFollowed() {
        var key = Selected == null ? null : ChangeStamp();
        if (ReferenceEquals(followedOf, Selected?.Handle) && key == followedKey) return;
        followedOf = Selected?.Handle; followedKey = key;
        FollowingPlacement? following = null;
        try { if (Selected != null && attachment != null) following = attachment.Session.FollowingOf(Selected.Identity); } catch { }
        if (Selected != null && !ReferenceEquals(modeOf, Selected.Handle)) { modeOf = Selected.Handle; Inspector.PlacementMode = SupportedEdits.PlacementMode(following != null); }
        if (Selected == null) modeOf = null;
        Choice.Selection?.Follows(Selected?.Handle, FollowingPlacement.Followed(following));
    }

    string? followedKey;
    (int Selected, string? Stamp, CircuitKey? Circuit)? bound;
    SelectionIdentity[] BoundIdentities(SceneObservation inspectedRow) {
        try {
            var segments = inspectedRow.Identity.Structure == CrossingCoverageScene.Structure
                ? crossingCoverageScene?.CoveredSegments(inspectedRow.Handle, CrossingConnections.SelectedCircuit) ?? Array.Empty<string>()
                : inspectedRow.BoundSegmentIds;
            return segments.Where(id => !String.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal)
                .Select(id => SelectionIdentity.Graph(SelectionKind.TrackSegment, id)).ToArray();
        } catch { }
        return Array.Empty<SelectionIdentity>();
    }

    void MarkBound() {
        if (Choice.Selection == null) return;
        var shown = Selected != null && Inspector.ActiveTab == InspectorTab.Connections ? Selected : null;
        var circuit = ObjectOperations.EditsCoverage(Selected?.Identity) ? CrossingConnections.SelectedCircuit : null;
        (int Selected, string? Stamp, CircuitKey? Circuit)? key = shown != null ? (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(shown), ChangeStamp(), circuit) : null;
        if (key == bound) return;
        bound = key;
        Choice.Selection.Binds(shown?.Handle, shown == null ? Array.Empty<SelectionIdentity>() : BoundIdentities(shown));
    }

    void LogChoiceProblem() {
        var pending = Choice.Selection?.Pending;
        var problem = pending?.Problem ?? (selectionProblem?.FromMarkings == true ? null : selectionProblem?.Text);
        var offers = pending?.Offers;
        var forObject = pending?.Source == null ? null : Selected?.Identity.Path;
        var line = problem == null ? null : SelectionOffers.ChoiceLog(forObject, problem, offers);
        if (line == loggedChoiceProblem) return;
        loggedChoiceProblem = line;
        if (line != null) PatcherLog.Debug(line);
    }

    void ResetLayout() { Outliner.ResetWidth(); presentation?.ResetLayout(); }

    SceneInventory NewInventory(NativeInventory native) => new SceneInventory(native, entries => OutlinerGrouping.Prepared(entries, Outliner.TrackPoint));

    void ConfirmSelection() {
        if (Choice.Selection is not { } selection) return;
        var snapping = Choice.ChoosingSnap;
        try {
            var inspectOnly = selection.Pending?.InspectOnly == true;
            var forObject = selection.Pending?.Source == null ? null : Selected?.Identity.Path;
            var candidate = selection.Confirm();
            if (candidate == null) { presentation?.RequestRefresh(); return; }
            PatcherLog.Debug(() => SelectionOffers.ChoiceConfirmedLog(forObject, candidate.Choice.Label));
            if (!inspectOnly) feedback.ChoiceConfirmed(attachment?.Session.FileVersionSnapshot);
            Choice.ClearPickedTrack();
            selectionProblem = null;
            if (snapping) {
                var snapped = Selected ?? throw new InvalidOperationException("no object is inspected to snap");
                var confirmed = selection.Confirmed; var choice = candidate.Choice;
                Choice.EndSnapChoice();
                Queue(SnapPlace, "Snap target", (_, pin) => {
                    try { Choice.PrepareSnap(snapped.Identity, pin(snapped), confirmed, choice); }
                    catch (Exception e) { EndWorldEditAction(); feedback.RefuseWithGuidance(SnapPlace, "Snap target", e, "Select a track or endpoint again and click Confirm."); }
                }, EndWorldEditAction, kind: RequestKind.Snap);
            }
            if (inspectOnly && candidate.Observation != null) InspectObservation(candidate.Observation);
            var picked = selection.Confirmed;
            CrossingConnections.HandleConfirmedPick(candidate, picked);
            var fillsBinding = false;
            if (!snapping && picked is { Identity: { Kind: SelectionKind.TrackSegment, Identifier: { } segment } } && Inspector.ActiveTab == InspectorTab.Connections &&
                Selected != null && (IsStarter || Selected.Identity.Structure == TrackMarkerScene.Structure || Selected.Identity.Structure == CrossingPadScene.Structure || Selected.Identity.Structure == MilepostScene.Structure) &&
                picked.Source != null && picked.Source.Equals(SelectionIdentity.SceneObject(Selected.Identity))) {
                fillsBinding = true;
                Choice.PickTrack(picked);
                binding[0] = segment;
                PadBinding.UseFields();
                PlaceAtClick(candidate, segment);
            }
            if (Inspector.ActiveTab == InspectorTab.Connections && !fillsBinding) EndWorldEditAction();
        } catch (Exception e) {
            if (snapping && selection.Pending == null) EndWorldEditAction();
            selection.Pending?.Offer(Array.Empty<SelectionCandidate>());
            PatcherLog.Debug(() => "Confirming the world selection: " + PatcherLog.Reason(e, useBaseException: true));
            selectionProblem = ("Couldn't confirm the world selection. " + WindowGuidance.CancelAndStartAgain, StatusTone.Bad, false);
        }
    }


    void PlaceAtClick(SpatialCandidate candidate, string segment) {
        const string action = "Select track location";
        if (trackPoses == null) { feedback.Refuse(BindingPlace, action, "the track graph is unavailable in this game build. " + WindowGuidance.EnterByHand); return; }
        try {
            var (at, found) = Choice.Locate(candidate, segment);
            if (!found) { feedback.Refuse(BindingPlace, action, "the patcher couldn't find the clicked point on the track segment. " + WindowGuidance.EnterByHand); return; }
            if (!EnteredEditValues.FillTrackLocation(binding, at)) { feedback.Refuse(BindingPlace, action, "The track location has an invalid segment ID, end, or distance. " + WindowGuidance.EnterTrackLocation); return; }
            Choice.PlaceTrack(at);
        } catch (Exception e) { RefuseClickLocation(BindingPlace, action, e); }
    }

    void RefuseClickLocation(FeedbackPlace place, string action, Exception exception) =>
        feedback.Refuse(place, action, PatcherLog.Reason(exception, useBaseException: true).TrimEnd('.') + ". " + WindowGuidance.EnterByHand);

    internal string? EditBlock() => ObjectEditBlock() ?? severalModifications;
    string? FooterEditBlock() => EditingBlock()
        ?? (attachment?.Session.Blocked is { } blocked ? blocked + " Open Session details for recovery options." : null)
        ?? (Alive(Selected) ? null : DuplicateState.Gone);
    string? StarterEditBlock() => StarterBlock() ?? severalModifications;
    string? SeveralModifications(TargetIdentity? identity) {
        if (attachment == null || identity == null) return null;
        try { return attachment.Session.SeveralModificationsBlock(identity); } catch (InvalidOperationException) { return null; }
    }
    string? ObjectEditBlock() =>
        attachment == null ? (String.IsNullOrEmpty(editingStatus) ? "Editing is unavailable." : editingStatus)
        : FilePanel.Locked ? FilePanelState.Reason(FilePanel.Kind)
        : attachment.Session.Blocked != null ? attachment.Session.Blocked + " Open Session details for recovery options."
        : Choice.Selection?.Pending != null ? "Confirm or cancel the world selection to edit."
        : IsStarter && StarterBlock() is string starterBlock ? starterBlock
        : ObjectOperations.InspectorEditBlock(Editable, Selected)
        ?? (Choice.GizmoActive || PadBinding.Dragging ? "Release the gizmo to apply, or press Escape to cancel."
        : !Alive(Selected) ? "The inspected object no longer exists. Refresh the inventory." : null);
    string? StarterBlock() => EditingBlock() ?? (Alive(Selected) ? null : DuplicateState.Gone);
    string? EditingBlock() =>
        attachment == null ? (String.IsNullOrEmpty(editingStatus) ? "Editing is unavailable." : editingStatus)
        : FilePanel.Locked ? FilePanelState.Reason(FilePanel.Kind)
        : Choice.Selection?.Pending != null ? "Confirm or cancel the world selection to edit."
        : Choice.GizmoActive || PadBinding.Dragging ? "Release the gizmo to apply, or press Escape to cancel." : null;
    internal static bool Alive(SceneObservation? entry) => entry?.Handle is GameObject live && live != null;

    void DiscardSnap() {
        if (Requests.Kind == RequestKind.Snap) CancelRequest("you cancelled the snap before the action could run");
        if (Choice.DiscardSnap()) selectionProblem = null;
        EndWorldEditAction();
    }
    void ChangePlacementMode(int mode) {
        if (Inspector.PlacementMode == mode) return;
        if (Inspector.PlacementMode == SupportedEdits.SnapMode && (Choice.ChoosingSnap || Choice.PreparedSnap != null || Requests.Kind == RequestKind.Snap)) DiscardSnap();
        Inspector.PlacementMode = mode;
    }
    void BeginSnap(SelectionKind kind) {
        BeginSelection(kind, Selected, trackPurpose: TrackPickPurpose.Snap);
        Choice.ChooseSnap();
    }

    void ReadPlacement() {
        var current = CurrentPlacement();
        if (current == null) return;
        for (var i = 0; i < 6; i++) placementFields[i] = current[i];
        ReadBinding();
    }
    EditDrafts? ReadEditDrafts(string[]? submitted = null) {
        if (Selected == null) return null;
        var groups = new[] {
            (Label: "Placement", Fields: placementFields, Observed: CurrentPlacement()),
            (Label: "Track location", Fields: binding, Observed: CurrentBinding()),
            (Label: "Segments", Fields: segmentFields, Observed: new[] { ConstructionSegmentEditing.SegmentText(CurrentSegments()) }),
            (Label: "Replacement ID", Fields: MarkerIds.Fields, Observed: new[] { MarkerIds.CurrentMarkerId() }),
            (Label: "Pad length", Fields: padLengthFields, Observed: new[] { PadLengthText() })
        }.Where(group => EnteredEditValues.IsDraft(group.Fields, group.Observed, submitted))
            .Select(group => (group.Label, group.Fields, (string[])group.Fields.Clone())).ToArray();
        return new EditDrafts(Selected, groups);
    }
    void RestoreEditDrafts(EditDrafts? drafts) {
        if (drafts == null) return;
        var sameTarget = Selected != null && ReferenceEquals(drafts.Target.Handle, Selected.Handle) && TargetIdentity.SameObject(drafts.Target.Identity, Selected.Identity);
        feedback.Inspecting(Selected?.Handle, preserve: true);
        foreach (var draft in drafts.Groups) {
            if (sameTarget) Array.Copy(draft.Draft, draft.Fields, draft.Fields.Length);
            else feedback.AddNotice(ModificationPlace, "Cleared unapplied values for " + draft.Label + " (" + String.Join(" / ", draft.Draft) + ").", StatusTone.Plain);
        }
    }
    void ReadNumericPlacement() { EndWorldEditAction(); presentation?.ClearFocus(); ReadPlacement(); }
    void CancelPickedBinding() { Choice.ClearPickedTrack(); Choice.Selection?.Consume(); ReadBinding(); EndWorldEditAction(); }

    string[]? CurrentPlacement() {
        var values = PlacementValues();
        return values == null ? null : values.Select(ShownNumber.Text).ToArray();
    }
    double[]? PlacementValues() {
        if (Selected == null || Selected.Position.Count != 3 || Selected.Rotation.Count != 4) return null;
        var angles = new Quaternion((float)Selected.Rotation[0], (float)Selected.Rotation[1], (float)Selected.Rotation[2], (float)Selected.Rotation[3]).eulerAngles;
        var middle = InspectedGroupPiece(Selected)?.Center;
        var position = middle.HasValue
            ? GizmoDrag.AtMiddle(new Placement(Selected.Position.ToArray(), Selected.Rotation.ToArray()), middle.Value).Position
            : Selected.Position;
        return new[] { position[0], position[1], position[2], angles.x, angles.y, angles.z };
    }
    ObjectMarkingGroupPiece? ReadGroupPiece(SceneObservation? row) => row == null ? null : GroupPlacement.Read(row.Handle as GameObject, row.Identity, trackPlaced);
    ObjectMarkingGroupPiece? InspectedGroupPiece(SceneObservation? row) {
        if (!ReferenceEquals(groupPlacementRead, row)) {
            var sameObject = row != null && groupPlacementRead != null && ReferenceEquals(row.Handle, groupPlacementRead.Handle)
                && TargetIdentity.SameObject(row.Identity, groupPlacementRead.Identity);
            if (!EnteredEditValues.CarriesGroupPiece(sameObject, groupPlacementPiece?.Current != false))
                groupPlacementPiece = new GroupPlacement.KeptPiece(row?.Handle as GameObject, () => ReadGroupPiece(row));
            groupPlacementRead = row;
        }
        return groupPlacementPiece?.Piece;
    }
    void FollowGroupModels() {
        if (Selected == null || groupPlacementPiece == null || !ReferenceEquals(groupPlacementRead, Selected) || groupPlacementPiece.Current) return;
        bool editing = !ReferenceEquals(numericEditField, null), shown = Choice.Gizmo != null, guided = Guided.Enabled, pending = Requests.Pending || refreshFrame != 0;
        if (editing || shown || guided || pending) return;
        if (!EnteredEditValues.MayFollowGroupMiddle(placementFields, CurrentPlacement(), editing, shown, guided, pending)) return;
        var row = Selected;
        groupPlacementPiece = new GroupPlacement.KeptPiece(row.Handle as GameObject, () => ReadGroupPiece(row));
        Choice.Selection?.ForgetGroupPiece(row.Handle);
        var current = CurrentPlacement();
        if (current != null) for (var i = 0; i < 6; i++) placementFields[i] = current[i];
        presentation?.RequestRefresh();
    }
    void ReadBinding() {
        var current = CurrentBinding();
        for (var i = 0; i < 3; i++) binding[i] = current[i];
        segmentFields[0] = ConstructionSegmentEditing.SegmentText(CurrentSegments());
        MarkerIds.Fields[0] = MarkerIds.CurrentMarkerId();
        padLengthFields[0] = PadLengthText();
    }
    string PadLengthText() => Selected?.PadLength is double length ? CrossingPadScene.DisplayLength(length) : "";
    IReadOnlyList<string> CurrentSegments() {
        if (!HoldsConstructionSegments || attachment == null) return Array.Empty<string>();
        try { return attachment.Session.ConstructionSegmentsOf(Selected.Identity)?.Ids ?? (IReadOnlyList<string>)Array.Empty<string>(); } catch { return Array.Empty<string>(); }
    }
    string[] CurrentBinding() {
        var at = Selected?.MarkerLocation;
        return at == null ? new[] { "", "a", "" } : new[] { at.Segment ?? "", at.End, ShownNumber.Text(at.Distance) };
    }

    void BeginEdit() { EndWorldEditAction(); presentation?.ClearFocus(); }
    void QueueRun(FeedbackPlace place, string action, Action<Func<SceneObservation, InspectedTarget>> run, Action? refused, RequestKind kind) => Queue(place, action, (_, pin) => run(pin), refused, kind: kind);

    void SubmitEdit(FeedbackPlace place, string action, SessionEdit change, bool consumes, bool guarded, string[]? submitted, string? result, RequestKind kind, Action<bool>? completed,
        PlacementEffect effect) =>
        Edit(place, action, change, consumes, completed, guarded, submitted, result, kind, effect);

    void Edit(FeedbackPlace place, string action, SessionEdit change, bool consumes = false, Action<bool>? completed = null, bool guarded = true, string[]? submitted = null, string? result = null, RequestKind kind = RequestKind.Other,
        PlacementEffect effect = PlacementEffect.None) {
        BeginEdit();
        Queue(place, action, (attached, pin) => {
            var fixedPlacement = effect == PlacementEffect.Fixes;
            var completion = PadBindingWindow.Completion(IsPad && effect != PlacementEffect.None, action, result);
            var target = Selected?.Identity;
            Func<Outcome?>? guard = guarded && target != null ? () => attached.Session.GuardOutcome(target) : null;
            var drafts = ReadEditDrafts(submitted);
            var applied = feedback.Run(place, action, null, inventory, Selected, inspection => change(attached.Session, inspection), pin, completion.Text, guard, completion.Tone);
            if (applied) {
                if (consumes) Choice.Selection?.Consume();
                OwnChange(); RefreshAfterEdit(drafts, fixedPlacement ? place : null);
            }
            completed?.Invoke(applied);
        }, () => completed?.Invoke(false), kind: kind);
    }

    void Queue(FeedbackPlace place, string action, Action<MapEditorAttachment, Func<SceneObservation, InspectedTarget>> run, Action? refused = null, bool retryOnHistoryChange = false, RequestKind kind = RequestKind.Other) {
        CompleteSteppedRefresh();
        void Refuse(string reason) { feedback.Refuse(place, action, reason, RequestQueue.FeedbackKindFor(kind)); refused?.Invoke(); }
        if (Requests.RefuseBusyInput(place, action)) { refused?.Invoke(); return; }
        var blocked = Choice.Selection?.Pending != null ? "a world selection is pending. Confirm or cancel it first."
            : Choice.GizmoActive || PadBinding.Dragging ? "the gizmo is being dragged. Release it to apply, or press Escape to cancel."
            : attachment == null ? "editing is unavailable" : null;
        if (blocked != null) { Refuse(blocked); return; }
        Choice.ResetSnap();
        if (RequestQueue.ClearsConnectionsPreviewOnQueue(kind)) CrossingConnections.ResetPreview();
        var inspectedNow = Selected;
        queuedCompared = Compared();
        if (!queuedCompared) inventory?.CancelFreshnessCheck();
        queuedPasses = inventory == null ? 0 : inventory.CompletedPasses;
        queuedKey = ChangeStamp();
        Requests.Enqueue(place, action, () => {
            if (!ReferenceEquals(inspectedNow, Selected)) { Refuse("you inspected another object before the action could run"); return; }
            if (ChangeStamp() != queuedKey) {
                inventory?.CancelFreshnessCheck();
                if (!retryOnHistoryChange) Refuse("the Map Editor's history changed during the scene check. " + WindowGuidance.SelectActionAgain);
                return;
            }
            if (inventory == null) { Refuse("Inspection is unavailable"); return; }
            if (attachment is not { } attached) { Refuse("editing is unavailable"); return; }
            var passes = queuedPasses; var compared = queuedCompared;
            run(attached, entry => compared ? inventory.PinCompared(entry) : inventory.PinAfterPass(entry, passes, true));
        }, kind);
        ShowEditBusy();
    }

    (long Signs, long Masks) TerrainRevision() => (scene?.TerrainRevision ?? 0, groundMasks?.TerrainRevision ?? 0);
    bool TerrainWorkingSince((long Signs, long Masks) revision) => scene?.TerrainWorkingSince(revision.Signs) == true || groundMasks?.TerrainWorkingSince(revision.Masks) == true;
    void WaitForEditTerrain((long Signs, long Masks) revision) {
        if (TerrainWorkingSince(revision)) { if (!Requests.WaitingForTerrain) editTerrain = revision; Requests.WaitForTerrain(); }
        ShowEditBusy();
    }
    void TrackEditTerrain(Action edit) { var revision = TerrainRevision(); try { edit(); } finally { WaitForEditTerrain(revision); } }
    T TrackEditTerrain<T>(Func<T> edit) { var revision = TerrainRevision(); try { return edit(); } finally { WaitForEditTerrain(revision); } }
    void ShowEditBusy() { Requests.ShowBusyRefusals(); presentation?.SetEditBusy(Requests.Busy, Requests.WaitingForTerrain, Requests.Pending); }
    void CancelRequest(string reason) {
        var snapPending = Requests.Kind == RequestKind.Snap;
        if (!Requests.Cancel(reason)) return;
        if (snapPending) EndWorldEditAction();
        inventory?.CancelFreshnessCheck();
        ShowEditBusy();
        presentation?.RequestRefresh();
    }

    void CancelGizmo() { Choice.CloseGizmo(); PadBinding.Cancel(); }

    void BeginGizmo(global::UI.Gizmos.TransformGizmoMode mode) {
        if (!Choice.GizmoHolding) Choice.CloseGizmo();
        Queue(GizmoPlace, "Gizmo", (attached, pin) => {
            var standing = Choice.Gizmo;
            if (standing == null || !standing.Holding) { StartGizmo(mode, attached, pin); return; }
            try {
                var held = Selected ?? throw new EditRefusalException(GizmoNeedsObject);
                standing.Rebind(EditRefusalException.Check(() => pin(held))); standing.SetMode(mode);
            }
            catch (Exception e) { Choice.CloseGizmo(); GizmoUnavailable(e); }
        }, retryOnHistoryChange: true, kind: RequestKind.Gizmo);
    }

    const string GizmoNeedsObject = "To use the gizmo, inspect an object you can edit in the Map Editor. Confirm or cancel any pending world selection.";

    void StartGizmo(global::UI.Gizmos.TransformGizmoMode mode, MapEditorAttachment attached, Func<SceneObservation, InspectedTarget> pin) {
        try {
            if (!Editable || Choice.Selection?.Pending != null) throw new EditRefusalException(GizmoNeedsObject);
            var edited = Selected;
            var inspection = EditRefusalException.Check(() => pin(edited));
            var root = new GameObject("CrankyAnt Scene Patcher transform gizmo");
            root.transform.SetParent(transform, false);
            var opened = Choice.OpenGizmo(root);
            var terrainBeforeGizmo = TerrainRevision();
            EditDrafts? drafts = null;
            var engine = attached.Session.Engine;
            opened.Initialize(engine, engine.Scene, attached, edited.Identity, inspection, mode, trackPlaced, () => Requests.Busy, () => {
                terrainBeforeGizmo = TerrainRevision(); drafts = ReadEditDrafts();
            }, (outcome, message) => {
                Choice.EndGizmo();
                if (outcome?.Applied == true && !outcome.Unchanged) CrossingConnections.ResetPreview();
                feedback.Report(GizmoPlace, message ?? EditFeedback.GizmoResult(outcome, IsPad), FeedbackKind.Gizmo);
                OwnChange(); RefreshAfterEdit(drafts, outcome?.Applied == true && !outcome.Unchanged ? GizmoPlace : null);
                WaitForEditTerrain(terrainBeforeGizmo);
                attachment?.RefreshChrome();
            });
        } catch (Exception e) { Choice.DropGizmo(); GizmoUnavailable(e); }
    }

    internal void GizmoUnavailable(Exception e) {
        var reason = e is EditRefusalException ? e.Message : PatcherLog.Reason(e, useBaseException: true);
        if (!(e is EditRefusalException)) attachment?.Fault.Fail(EditingFailure.GizmoUnavailable, reason, Selected?.Identity.Path);
        feedback.Report(GizmoPlace, "Gizmo unavailable: " + reason, StatusTone.Bad, FeedbackKind.Gizmo, Refusal.CodeOf(e));
    }

    const int VerdictLinesPerFrame = 4;
    const double VerdictMillisecondsPerFrame = 2;
    readonly Queue<string> verdictLines = new Queue<string>();
    IReadOnlyList<SceneObservation>? verdictEntries;
    IReadOnlyList<NativeSceneObjects.ReportFact>? verdictFacts;
    SceneObjectSummary? verdictSummary;
    IEnumerator<string>? verdictSummaryLines;
    IDisposable? verdictUnloadWatch;
    bool verdictCapturePending;
    string verdictLabel = "";
    int verdictsFrom, verdictNext;

    void LogGroupVerdicts() {
        if (loggedVerdicts == loadId) return;
        loggedVerdicts = loadId;
        FlushVerdicts();
        if (!PatcherLog.DebugEnabled) return;
        verdictUnloadWatch ??= EventBus.Subscribe<MapWillUnloadEvent>(_ => FlushVerdicts());
        verdictEntries = inventory?.Entries;
        verdictLabel = LoadAttempt.Label + ": ";
        verdictsFrom = Time.frameCount + 1;
        verdictCapturePending = true;
    }

    void StepVerdicts() {
        if (Time.frameCount >= verdictsFrom) StepVerdicts(VerdictMillisecondsPerFrame);
    }

    internal void FlushVerdicts() {
        StepVerdicts(Double.PositiveInfinity);
        while (verdictLines.Count != 0) PatcherLog.Debug(verdictLines.Dequeue());
    }

    void StepVerdicts(double milliseconds) {
        if (!verdictCapturePending && verdictFacts == null && verdictSummaryLines == null) return;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try {
            if (verdictCapturePending) CaptureVerdicts();
            while (clock.Elapsed.TotalMilliseconds < milliseconds) {
                if (verdictFacts != null && verdictSummary != null) {
                    if (verdictNext < verdictFacts.Count) {
                        var line = NativeSceneObjects.Describe(verdictFacts[verdictNext++]);
                        verdictSummary.Add(line.Key, line.Value);
                        continue;
                    }
                    verdictSummaryLines = verdictSummary.Lines().GetEnumerator();
                    verdictFacts = null; verdictSummary = null;
                } else if (verdictSummaryLines != null && verdictSummaryLines.MoveNext())
                    verdictLines.Enqueue(verdictLabel + verdictSummaryLines.Current);
                else { StopVerdicts(); return; }
            }
        } catch (Exception e) {
            StopVerdicts();
            var reason = PatcherLog.Reason(e, useBaseException: true);
            verdictLines.Enqueue(verdictLabel + "The patcher couldn't report the scene object checks: " + reason);
        }
    }

    void CaptureVerdicts() {
        verdictCapturePending = false;
        var entries = verdictEntries;
        verdictEntries = null;
        verdictFacts = NativeSceneObjects.CaptureReport((scene, path) => OutlinerGrouping.IsDissolvedPath(entries, scene, path));
        verdictSummary = new SceneObjectSummary();
        verdictNext = 0;
    }

    void StopVerdicts() {
        verdictCapturePending = false; verdictEntries = null;
        verdictFacts = null; verdictSummary = null; verdictNext = 0;
        verdictSummaryLines?.Dispose(); verdictSummaryLines = null;
    }

    void LogQueuedVerdicts() {
        StepVerdicts();
        for (var i = 0; i < VerdictLinesPerFrame && verdictLines.Count != 0; i++) PatcherLog.Debug(verdictLines.Dequeue());
    }

    void BeginInspectRefresh(bool preserveFeedback = false, Action? after = null, bool initial = false) {
        if (!preserveFeedback) feedback.Refreshed();
        Choice.ClearSnap();
        if (inventory == null) { AddMapEditorDiagnostic("Inspection is unavailable"); return; }
        NativeSceneObjects.Invalidate();
        Families.Crossings.CrossingDetectionTrack.Invalidate();
        afterSteppedRefresh = after;
        initialSteppedRefresh = initial;
        inventory.BeginSteppedRefresh();
    }

    void StepRefresh(double budget) {
        if (inventory is not { RefreshInProgress: true } refreshing) return;
        try {
            inventoryCheckClock.Restart();
            if (!refreshing.AdvanceRefresh(() => inventoryCheckClock.Elapsed.TotalMilliseconds < budget)) return;
            var after = afterSteppedRefresh; afterSteppedRefresh = null; initialSteppedRefresh = false;
            FinishInspectPostSteps(refreshing);
            after?.Invoke();
            presentation?.RequestRefresh();
        } catch (Exception e) {
            afterSteppedRefresh = null; initialSteppedRefresh = false;
            AddMapEditorDiagnostic(PatcherLog.Reason(e, useBaseException: true));
            presentation?.RequestRefresh();
        }
    }

    void CompleteSteppedRefresh() {
        if (inventory is not { RefreshInProgress: true } refreshing) return;
        try {
            refreshing.FinishSteppedRefresh();
            var after = afterSteppedRefresh; afterSteppedRefresh = null; initialSteppedRefresh = false;
            FinishInspectPostSteps(refreshing);
            after?.Invoke();
            presentation?.RequestRefresh();
        } catch (Exception e) {
            afterSteppedRefresh = null; initialSteppedRefresh = false;
            AddMapEditorDiagnostic(PatcherLog.Reason(e, useBaseException: true));
            presentation?.RequestRefresh();
        }
    }

    void CancelSteppedRefresh() {
        if (initialSteppedRefresh) filled = false;
        initialSteppedRefresh = false;
        afterSteppedRefresh = null;
        inventory?.CancelRefresh();
    }

    void FinishInspectPostSteps(SceneInventory read) {
        feedback.InventoryCurrent();
        LogGroupVerdicts();
        comparedKey = idleKey = ChangeStamp(); comparedAt = Time.unscaledTime;
        urgentCheck = false; nextInventoryCheck = Time.unscaledTime + 5f;
        var inspectedBefore = Selected != null;
        if (Selected != null) Selected = InventoryPresentationState.CurrentSelection(read, Selected);
        definitions.Read(ModScenePatchFiles.Discover());
        var activeSession = attachment?.Session is { Blocked: null } s ? s : null;
        scenePatchFileInspection = definitions.SessionDetails(read, activeSession?.ModId, activeSession?.ScenePatchFileText);
        if (NativeSceneObjects.Starters is { Readable: false } unreadable) AddMapEditorDiagnostic(StarterPlacements.Unreadable(unreadable.Error));
        status = InventoryPresentationState.InventoryRead(inspectedBefore && Selected == null);
    }

    void Inspect(bool preserveFeedback = false) {
        CancelSteppedRefresh();
        if (!preserveFeedback) feedback.Refreshed();
        Choice.ClearSnap();
        try {
            var read = inventory ?? throw new InvalidOperationException("Inspection is unavailable");
            read.Refresh();
            FinishInspectPostSteps(read);
        } catch (Exception e) { AddMapEditorDiagnostic(PatcherLog.Reason(e, useBaseException: true)); }
    }

    void UpdateShownDefinitions() {
        if (!definitions.ShownOutdated || inventory == null || refreshFrame != 0 || replayFrame != 0 || inventory.RefreshInProgress) return;
        definitions.Shown();
        var activeSession = attachment?.Session is { Blocked: null } s ? s : null;
        try { scenePatchFileInspection = definitions.SessionDetails(inventory, activeSession?.ModId, activeSession?.ScenePatchFileText); }
        catch (Exception e) { AddMapEditorDiagnostic(PatcherLog.Reason(e, useBaseException: true)); }
        presentation?.RequestRefresh();
    }

    void Focus(SceneObservation entry) {
        try {
            if (!(entry.Handle is GameObject target) || target == null) { feedback.Refuse(FocusPlace, "Focus", "The inspected object no longer exists. " + WindowGuidance.RefreshAndInspect); return; }
            var map = (entry.Family == StarterPlacements.Family ? null : Choice.Selection?.FrameMiddle(entry)) ?? NativeInventory.MapPosition(target.transform);
            var point = FocusTarget.Point(entry.Family, new double[] { map.x, map.y, map.z }, TrackPoints(entry), out var refusal);
            if (point == null) { feedback.Refuse(FocusPlace, "Focus", EditReasons.Sentence(refusal) + " " + WindowGuidance.RefreshAndInspect); return; }
            JumpTo(new Vector3((float)point[0], (float)point[1], (float)point[2]));
        } catch (Exception e) { feedback.RefuseWithGuidance(FocusPlace, "Focus", e, WindowGuidance.FocusFailed); }
    }

    double[][]? TrackPoints(SceneObservation entry) {
        if (trackPoses == null || !(entry?.Handle is GameObject target) || target == null) return null;
        if (entry.Family != StarterPlacements.Family) return null;
        var point = NativeTrackPoses.MarkerPoint(target);
        return point == null ? Array.Empty<double[]>() : new[] { point };
    }

    IReadOnlyList<double[]>? InspectedCut() {
        if (!IsStarter || attachment == null) return null;
        if (Time.frameCount < cutFrame + 15 && ReferenceEquals(cutOf, Selected.Handle)) return cut;
        cutFrame = Time.frameCount; cutOf = Selected.Handle;
        try { var body = attachment.Session.StarterCut(Selected.Identity, null); cut = body.Where((p, i) => i % 6 == 0 || i == body.Count - 1).ToArray(); }
        catch { cut = null; }
        return cut;
    }

    bool? InspectedWreck() {
        if (!IsStarter || attachment == null) return null;
        if (Time.frameCount < wreckFrame + 10 && ReferenceEquals(wreckOf, Selected.Handle)) return wreck;
        wreckFrame = Time.frameCount; wreckOf = Selected.Handle;
        try { wreck = attachment.Session.StarterWreck(Selected.Identity); } catch { wreck = null; }
        return wreck;
    }

    bool CurrentWreck() {
        const string unread = "The patcher couldn't read the wreck setting.";
        var starter = Selected ?? throw new InvalidOperationException(unread);
        var effective = attachment?.Session.StarterWreck(starter.Identity);
        if (effective == null) throw new InvalidOperationException(StarterPlacements.WreckReason(NativeSceneObjects.Starters, starter.SetupReaders.ToArray()) ?? unread);
        return effective.Value;
    }

    double[]? InspectedTrackPoint() {
        if (Selected == null || Selected.Family != StarterPlacements.Family) return null;
        if (trackPointFrame != Time.frameCount || !ReferenceEquals(trackPointOf, Selected.Handle)) {
            trackPointFrame = Time.frameCount; trackPointOf = Selected.Handle;
            trackPoint = null;
            if (trackPoses == null) trackPointMissing = "The track graph is unavailable in this game build.";
            else if (!(Selected.Handle is GameObject target) || target == null) trackPointMissing = "The inspected object no longer exists. " + WindowGuidance.RefreshAndInspect;
            else {
                try { trackPoint = TrackPoints(Selected)?.FirstOrDefault(); } catch { trackPoint = null; }
                trackPointMissing = trackPoint == null ? StarterPlacements.NoTrackPoint : null;
            }
        }
        return trackPoint;
    }

    string? FocusUnavailable() {
        if (Selected == null || Selected.Family != StarterPlacements.Family) return null;
        return InspectedTrackPoint() == null ? trackPointMissing : null;
    }

    internal static void JumpTo(Vector3 position) {
        var selector = CameraSelector.shared ?? throw new InvalidOperationException("Native camera unavailable");
        selector.JumpToPoint(position, Quaternion.identity, CameraSelector.CameraIdentifier.Strategy);
    }
}
