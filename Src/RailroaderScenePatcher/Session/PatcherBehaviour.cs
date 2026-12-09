// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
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

namespace RailroaderScenePatcher.Session {
    // Non-partial MonoBehaviour host for world runtime, editing session, selection, gizmos, and UI collaborators.
    // Preserves reflection-targeted members (engine, inventory, ApplyScenePatchFiles, PresentationSnapshot, TerrainSnapshot, Inspect, Step).
    public sealed class PatcherBehaviour : MonoBehaviour {
        internal const string Version = "0.5.0";
        internal const string BindingPlace = "Track binding", PlacementPlace = "Placement", GizmoPlace = EditFeedback.GizmoPlace, SnapPlace = "Snap",
            ActivityPlace = "Activity", ModificationPlace = "Modification", SavePlace = "Save", TerrainPlace = "Terrain output",
            CoveragePlace = "Crossing coverage", WreckPlace = "Start derailed", SegmentsPlace = "Construction segments", FollowPlace = "Follow";
        const double InventoryCheckBudgetMs = 2, EditCheckBudgetMs = 8;
        const float ComparedSeconds = 120;

        sealed class NativeOverlapNotices : IOverlapNotices {
            readonly PatcherBehaviour owner;
            internal NativeOverlapNotices(PatcherBehaviour owner) { this.owner = owner; }
            public void Notice(OverlapNotice notice) => owner.Rows.Notice(notice.Key, notice.Target.Scene + "/" + notice.Target.Path, notice.Message);
        }

        // Reflection-targeted private fields (read by Tools/NativeObservation).
        PatchEngine engine;
        SceneInventory inventory;

        NativeTerrainWorld terrainWorld;
        LocationSigns scene;
        readonly List<SceneTargetHandler> maskHandlers = new List<SceneTargetHandler>();
        GroundMasks groundMasks;
        readonly TrackPlacedObjects trackPlaced = new TrackPlacedObjects();
        GroundMaskWorld groundMaskWorld;
        NativeInventory native;
        SceneCapabilities capabilities;
        PatchRuntime runtime;
        NativePatchDiagnostics nativeDiagnostics;
        NativeRows rows;
        NativeRows Rows => rows ?? (rows = new NativeRows(new NativeRowOutput(() => loadId)));
        TrackMarkerWorld markerWorld;
        bool markerChecksFinished;
        TrackMarkerScene markerScene;
        InspectionInputBlocker inputBlocker;
        OverlayCanvas worldOverlay;
        WorldMapIcon inspectedIcon;
        bool marksFailed;
        SpatialSelection selection;
        SnapController snap;
        SnapRequest preparedSnap;
        bool choosingSnap, worldEditActionOpen, urgentCheck, inMapEditor, staleLogged = true, presentationFailed, fullRefresh, filled, initialSteppedRefresh, escapeHeld, running, applicationFocused, fileCheckAfterFocus, released;
        Action afterSteppedRefresh;
        (string Text, StatusTone Tone, bool FromMarkings)? selectionProblem;
        string worldEditActionTab, scenePatchFileInspection = "", status = "Initializing", presentationSnapshot, reloadRequirement, editingStatus = "", severalModifications;
        string loadId = Guid.NewGuid().ToString("N"), idleKey, comparedKey, passKey, surfaceStamp, outstandingKey, outstandingText, terrainState, lastWorldMarkingException, gizmoArmKey, boundKey, loggedChoiceProblem, queuedKey, loggedVerdicts;
        int worldEditActionMode, numericEditFocusFrame, refreshFrame, replayFrame, queuedPasses, gizmoEnded = -10, trackPointFrame = -1, cutFrame = -100, wreckFrame = -100;
        float nextInventoryCheck, nextDefinitionCheck, nextReloadCheck, nextTrackUpdate, comparedAt, nextFileVersionCheck, outstandingUntil;
        object worldEditActionTarget, attachedMapEditor, refusedMapEditor, outstandingOwner, terrainFor, followedOf, modeOf, gizmoHandle, trackPointOf, cutOf, wreckOf;
        bool queuedCompared;
        bool? wreck;
        double[] trackPoint;
        string trackPointMissing;
        IReadOnlyList<double[]> cut;
        TMP_InputField numericEditField;
        GizmoController gizmo;
        SceneObservation inspected, refreshTarget, groupPlacementRead;
        GroupPlacement.KeptPiece groupPlacementPiece;
        NativePresentation presentation;
        MapEditorAttachment attachment;
        NativeTrackPoses trackPoses;
        CrossingCoverageScene crossingCoverageScene;
        CrossingObjectScene crossingObjectScene;
        TrackLocation pickedTrackLocation;
        ConfirmedSelection pickedTrackSelection;
        NativeOverlapNotices overlapNotices;
        EditDrafts pendingEditDrafts;
        string placementFeedbackPlace;
        RequestQueue requests;
        (long Signs, long Masks) editTerrain;

        readonly SuppliedDefinitions definitions = new SuppliedDefinitions();
        readonly System.Diagnostics.Stopwatch inventoryCheckClock = new System.Diagnostics.Stopwatch();
        readonly HashSet<string> reported = new HashSet<string>();
        readonly List<string> diagnostics = new List<string>(), editedDiagnostics = new List<string>();
        readonly InventoryPresentationState inventoryPresentation = new InventoryPresentationState();
        readonly EditFeedback feedback = NewFeedback();
        readonly string[] placementFields = { "", "", "", "", "", "" };
        readonly string[] binding = { "", "a", "" };
        readonly string[] segmentFields = { "" };
        readonly string[] padLengthFields = { "" };
        readonly List<TargetIdentity> replayed = new List<TargetIdentity>();
        readonly List<object> moved = new List<object>();

        // Explicit collaborators (zero partials, zero extra interfaces).
        internal ScenePatcherUi Ui { get; private set; }
        internal OutlinerPanel Outliner { get; private set; }
        internal InspectorLayout Inspector { get; private set; }
        internal CompactRailView CompactRail { get; private set; }
        internal FilePanel FilePanel { get; private set; }
        internal EmptyFileCleanupPanel EmptyFileCleanup { get; private set; }
        internal ScenePatchFileRecoveryPanel Recovery { get; private set; }
        internal DuplicatePanel Duplicate { get; private set; }
        internal GuidedTaskPanel Guided { get; private set; }
        internal CrossingConnectionsPanel CrossingConnections { get; private set; }
        internal ReplacementMarkerIdPanel MarkerIds { get; private set; }
        internal PadBindingController PadBinding { get; private set; }

        void Awake() => EnsureCollaborators();
        void EnsureCollaborators() {
            if (Ui != null) return;
            Ui = new ScenePatcherUi(this);
            Outliner = new OutlinerPanel(Ui, () => Selected, () => inventory, feedback,
                () => UiAccess.HasLastShownTooltip(global::UI.Tooltips.UITooltipController.Shared),
                (FileLocked: () => FilePanel.Locked, LeaveCircuitEditor: next => CrossingConnections.LeaveCircuitEditor(next),
                    AskBeforeSelecting: (target, name, select) => Duplicate.AskBeforeOutlinerSelection(target, name, select), GuidedSelect: observation => Guided.Select(observation),
                    ClearInspection: ClearInspection, Select: observation => {
                        CancelGizmo(); ClearSnap();
                        Selected = InventoryPresentationState.CurrentSelection(inventory, observation);
                        ReadPlacement();
                    }, TrackPoints: TrackPoints),
                (DrawLeftBand: builder => Inspector.DrawLeftBandSection(builder), IsChanged: entry => Inspector.IsChanged(entry), IsAdded: entry => Inspector.IsAdded(entry),
                    FailureOf: entry => Inspector.FailureOf(entry), EditedModId: () => Inspector.EditedModId));
            Recovery = new ScenePatchFileRecoveryPanel(Ui, () => attachment, feedback,
                (Inspect: () => Inspect(), ReadPlacement: ReadPlacement, VersionChanged: VersionChanged, EditingReady: () => editingStatus = ReadyStatus(), ReplaceDiagnostics: ReplaceEditedDiagnostics));
            FilePanel = new FilePanel(Ui, () => attachment, feedback, Recovery, (VersionChanged: VersionChanged, Inspect: () => Inspect(), ReadPlacement: ReadPlacement,
                ReadDrafts: () => ReadEditDrafts(), RestoreDrafts: RestoreEditDrafts, TrackTerrain: TrackEditTerrain));
            EmptyFileCleanup = new EmptyFileCleanupPanel(Ui, () => attachment, feedback, (WindowLock: () => WindowLockReason, EditingBlock: EditingBlock,
                Busy: () => Requests.Busy, ChangeStamp: ChangeStamp, InventoryStale: () => inventory.IsStale, Queue: QueueRun, BeginEdit: BeginEdit,
                ReadDrafts: () => ReadEditDrafts(), RemovedAll: drafts => {
                    CrossingConnections.CloseForm(); Outliner.ClearCrossingNode();
                    OwnChange(); fullRefresh = true; RefreshAfterEdit(drafts);
                }));
            CrossingConnections = new CrossingConnectionsPanel(Ui, () => Selected, () => inventory, () => attachment, () => crossingCoverageScene, feedback,
                (Edit: SubmitEdit, Queue: QueueRun, ChangeStamp: ChangeStamp, EditBlock: EditBlock, FileLocked: () => FilePanel.Locked, Guided: () => Guided.Enabled),
                (ActiveTab: () => Inspector.ActiveTab, ShowTab: tab => Inspector.ActiveTab = tab, ChoiceBlock: () => Inspector.ChoiceBlock, PickBlock: () => Inspector.CoveragePickBlock,
                    DrawBell: builder => Inspector.DrawCrossingBell(builder)),
                (Selection: () => selection, BeginPick: pick => BeginSelection(SelectionKind.TrackSegment, Selected, pick), CancelSelection: CancelSelection, Locate: LocateClick),
                (EndMark: at => CoverageRoutes.EndMark(trackPoses, at), Propose: (route, owner) => CircuitRouteWorld.Propose(route, owner, trackPoses),
                    Warnings: (route, ranges, owner) => CircuitRouteWorld.Warnings(route, ranges, owner, trackPoses)));
            var blocks = (Edit: (Func<string>)EditBlock, Starter: (Func<string>)StarterEditBlock, Unavailable: (Func<string, string>)(edit => Inspector.EditUnavailable(edit)));
            MarkerIds = new ReplacementMarkerIdPanel(Ui, () => Selected, () => inventory, () => attachment, feedback, SubmitEdit, blocks,
                (Select: SelectEntry, ShowTab: tab => Inspector.ActiveTab = tab, ClearCircuit: () => CrossingConnections.ClearCircuitSelection(),
                    GuidedBlock: kind => Guided.Block(kind), StartGuided: kind => Guided.Start(kind)));
            Guided = new GuidedTaskPanel(Ui, () => Selected, () => inventory, () => attachment, () => capabilities, feedback, MarkerIds,
                (Edit: SubmitEdit, Queue: QueueRun, Pending: () => Requests.Pending, CancelRequest: CancelRequest, EditBlock: blocks.Edit, StarterBlock: blocks.Starter,
                    ReadPlacement: ReadPlacement, Reselect: entry => { Selected = InventoryPresentationState.CurrentSelection(inventory, entry); ReadPlacement(); }),
                (ActiveTab: () => Inspector.ActiveTab, ShowTab: tab => Inspector.ActiveTab = tab, FeedbackView: () => Inspector.FeedbackView(), ChoiceBlock: () => Inspector.ChoiceBlock,
                    Unavailable: blocks.Unavailable, BindingUnavailable: () => Inspector.BindingUnavailable(), EnteredPlacement: (fields, own, observation) => Inspector.EnteredPlacement(fields, own, observation)),
                (Selection: () => selection, BeginSelection: (kind, origin, purpose) => BeginSelection(kind, origin, trackPurpose: purpose), CancelSelection: CancelSelection,
                    BeginSnap: BeginSnap, Snap: () => snap, Prepared: () => preparedSnap, SetPrepared: request => preparedSnap = request, ClearSnap: ClearSnap, CancelGizmo: CancelGizmo,
                    Picked: () => (pickedTrackLocation, pickedTrackSelection), ClearPicked: ClearPickedTrack),
                (PlacementValues: PlacementValues, CurrentPlacement: CurrentPlacement, CurrentBinding: CurrentBinding, CurrentWreck: CurrentWreck, StoredBinding: location => PadBinding.StoredBinding(location)));
            Duplicate = new DuplicatePanel(Ui, () => Selected, () => inventory, () => attachment, feedback, Outliner, EmptyFileCleanup, MarkerIds.Random.Next,
                (InspectOn: InspectOn, EditingBlock: EditingBlock, Pending: () => Requests.Pending, Busy: () => Requests.Busy, FileLocked: () => FilePanel.Locked,
                    EndEdits: () => { CancelGizmo(); ClearSnap(); CrossingConnections.CloseForm(); EndWorldEditAction(); }, TrackTerrain: TrackEditTerrain,
                    ModObjectsChanged: ModObjectsChanged, WorldClick: () => inputBlocker?.WorldClick));
            PadBinding = new PadBindingController(this);
            Inspector = new InspectorLayout(Ui, Snapshot, Actions(), feedback, (placementFields, binding, segmentFields, padLengthFields), Outliner, FilePanel, Duplicate,
                Guided, CrossingConnections, MarkerIds, PadBinding, EmptyFileCleanup, Recovery, builder => CompactRail.Draw(builder));
            CompactRail = new CompactRailView(Ui, Inspector, Outliner, Guided, CrossingConnections, () => Duplicate.CrossingNodeLabel(), () => Selected, () => inventory, () => attachment,
                (Selection: () => selection, GizmoActive: () => gizmo?.Active == true, PreparedSnap: () => preparedSnap, HasPickedBinding: () => HasPickedBinding, BindingFields: () => binding),
                (CurrentPlacement: CurrentPlacement, HoldsConstructionSegments: () => HoldsConstructionSegments, GroupCenter: () => InspectedGroupPiece(Selected) != null,
                    TrackPoint: InspectedTrackPoint, FocusUnavailable: FocusUnavailable, Pending: () => Requests.Pending, EditBlock: EditBlock));
        }

        InspectorSnapshot Snapshot() => new InspectorSnapshot(
            new SaveState(attachment, editingStatus, Requests.Place, ChangeStamp,
                (Edit: EditBlock(), Modification: IsStarter ? StarterBlock() : ObjectEditBlock(), Footer: FooterEditBlock(), WindowLock: WindowLockReason)),
            new InspectedState(Selected, inventory, attachment, capabilities, (DefinitionsStale: definitions.Stale, Editable: Editable, HoldsSegments: HoldsConstructionSegments,
                MovesCrossingSetup: crossingCoverageScene?.MovesSetup == true, MovesCrossing: crossingObjectScene?.MovesCrossing == true), severalModifications,
                (FocusUnavailable: FocusUnavailable, TrackPoint: InspectedTrackPoint, Segments: CurrentSegments, GroupPiece: InspectedGroupPiece)),
            new WorldState(selection, Selected, gizmo, snap, preparedSnap, (ChoosingSnap: choosingSnap, PickedBinding: HasPickedBinding, FollowsTracks: trackPoses != null),
                selectionProblem, inputBlocker?.WorldInputProblem));

        InspectorActions Actions() => new InspectorActions(
            attachment: () => attachment, selection: () => selection, gizmo: () => gizmo, snap: () => snap, prepared: () => preparedSnap,
            capabilities: () => capabilities, poses: () => trackPoses, trackTerrain: TrackEditTerrain,
            selected: () => Selected, inventory: () => inventory, currentPlacement: CurrentPlacement, currentBinding: CurrentBinding,
            placementValues: PlacementValues, wreck: InspectedWreck, groupPiece: InspectedGroupPiece,
            edit: SubmitEdit,
            beginSelection: (kind, origin, purpose) => BeginSelection(kind, origin, trackPurpose: purpose),
            commands: (Refresh: () => { CheckFileVersion(); if (!FilePanel.Locked) { OutlinerGrouping.InvalidatePlaces(); BeginInspectRefresh(); } },
                RefreshSeveralModifications: () => severalModifications = SeveralModifications(Selected?.Identity), Inspect: () => Inspect(),
                ConfirmSelection: () => ConfirmSelection(), CancelSelection: () => CancelSelection(), ClearInspection: () => ClearInspection(),
                ConsumeChoice: () => { selection?.Consume(); EndWorldEditAction(); }, CancelPickedBinding: () => CancelPickedBinding(),
                DiscardSnap: () => DiscardSnap(), ReadNumericPlacement: () => ReadNumericPlacement()),
            inspectCandidate: observation => { CancelGizmo(); InspectObservation(observation); }, focus: Focus,
            select: SelectEntry,
            beginSnap: BeginSnap, changePlacementMode: ChangePlacementMode, reportSelectionProblem: text => selectionProblem = (text, StatusTone.Bad, false),
            setGizmoTool: tool => { if (selection?.Pending != null) return false; gizmo?.SetMode(tool); WorldInputHooks.PlacementAction(); return true; });

        void InspectOn(SceneObservation entry, string tab) {
            ClearSnap();
            Selected = entry;
            Inspector.ActiveTab = tab;
            feedback.Inspecting(entry.Handle);
            feedback.View(Inspector.FeedbackView());
        }

        void SelectEntry(SceneObservation? entry) {
            CancelGizmo(); ClearSnap();
            if (inventory != null) Selected = InventoryPresentationState.CurrentSelection(inventory, entry);
            ReadPlacement();
        }

        internal bool Initialized { get; private set; }
        internal SceneObservation? Selected {
            get => inspected;
            set { inspected = value; selection?.Inspect(value); }
        }
        internal SceneInventory Inventory => inventory;
        internal NativePresentation Presentation => presentation;
        internal MapEditorAttachment Attachment => attachment;
        internal SpatialSelection Selection => selection;
        internal InspectionInputBlocker InputBlocker => inputBlocker;
        internal SnapController Snap => snap;
        internal SnapRequest PreparedSnap => preparedSnap;
        internal void SetPreparedSnap(SnapRequest request) => preparedSnap = request;
        internal GizmoController Gizmo => gizmo;
        internal EditFeedback Feedback => feedback;
        internal RequestQueue Requests => requests ?? (requests = new RequestQueue(feedback));
        internal SceneCapabilities Capabilities => capabilities;
        internal NativeTrackPoses TrackPoses => trackPoses;
        internal CrossingCoverageScene CrossingCoverageScene => crossingCoverageScene;
        internal CrossingObjectScene CrossingObjectScene => crossingObjectScene;
        internal List<string> Diagnostics => diagnostics;
        internal string EditingStatus { get => editingStatus; set => editingStatus = value; }
        internal string ReloadRequirement => reloadRequirement;
        internal string[] PlacementFields => placementFields;
        internal string[] BindingFields => binding;
        internal TrackLocation PickedTrackLocation => pickedTrackLocation;
        internal ConfirmedSelection PickedTrackSelection => pickedTrackSelection;
        internal bool HasPickedBinding => pickedTrackSelection != null && ReferenceEquals(pickedTrackSelection, selection?.Confirmed);
        internal bool HasPendingRefreshOrReplay => refreshFrame != 0 || replayFrame != 0;
        internal string WindowLockReason => FilePanel.LockReason ?? (Duplicate.Open ? DuplicateState.LockReason : null);
        internal bool IsStarter => Selected != null && Selected.Identity.Structure == StarterPlacementScene.Structure;
        internal bool IsPad => Selected != null && Selected.Identity.Structure == CrossingPadScene.Structure;
        internal bool Editable => Selected != null && ObjectOperations.EditableStructure(Selected.Identity.Structure) && Selected.Handle is GameObject;
        internal bool HoldsConstructionSegments => Selected != null && (Selected.Identity.Structure == ConstructionSceneryScene.Structure
            || (Selected.Identity.Structure == SceneObjects.Structure && Selected.Handle is GameObject root && ConstructionSegmentNative.On(root) != null));
        internal void MarkGizmoEnded() { gizmoEnded = Time.frameCount; }
        internal void ClearPickedTrack() { pickedTrackLocation = null; pickedTrackSelection = null; }

        static EditFeedback NewFeedback() {
            var created = new EditFeedback();
            foreach (var place in new[] { ModificationPlace, SavePlace, EditFeedback.CopyIdPlace, "Fit" }) created.GeneralPlaces.Add(place);
            foreach (var place in new[] { SavePlace, FilePanel.ImportPlace, ScenePatchFileRecoveryPanel.RecoveryPlace, EditFeedback.HistoryPlace }) created.FilePlaces.Add(place);
            return created;
        }

        internal void Initialize(IModContext value) {
            EnsureCollaborators();
            Outliner.LoadStoredWidth();
            Initialized = true;
            feedback.Describe = message => {
                var outstanding = "";
                try { if (attachment != null) outstanding = " Outstanding: " + attachment.Outstanding(); } catch { }
                string file = null;
                try { file = attachment?.FileLabel; } catch { }
                return feedback.LogLine(message, Selected?.Identity.Path, file) + outstanding;
            };
            try {
                inMapEditor = ModScenePatchFiles.IsMapEditor;
                PrepareRuntime(value);
                if (inMapEditor) {
                    inventory = NewInventory();
                    selection = new SpatialSelection(native, () => inventory?.Entries, row =>
                        row != null && Selected != null && ReferenceEquals(row.Handle, Selected.Handle) && TargetIdentity.SameObject(row.Identity, Selected.Identity)
                            ? InspectedGroupPiece(Selected) : ReadGroupPiece(row));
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
                    // A lambda keeps DrawWorldOverlay a direct call that Harmony timing probes can patch after the delegate exists.
                    try { worldOverlay = OverlayCanvas.Create(transform, () => DrawWorldOverlay()); }
                    catch (Exception e) {
                        Report("world-overlay", "The patcher couldn't set up world markers and frames: " + PatcherLog.Reason(e, useBaseException: true) + ". " + PatcherLog.ReportToAuthor);
                    }
                }
                capabilities.Live = (target, identity) => target is GameObject live && live != null && live.scene.IsValid() && live.scene.isLoaded &&
                    live.scene.name == identity.Scene && SceneHierarchy.PathOf(live.transform) == identity.Path;
                var registration = new FamilyRegistrationContext {
                    Capabilities = capabilities, KnownReferrers = KnownReferrers, TrackPlaced = trackPlaced, MarkerScene = markerScene,
                    MaskHandlers = maskHandlers, Report = (key, message) => Report(key, message),
                    SetStatus = message => status = message,
                };
                maskHandlers.AddRange(ModFamilyRegistry.RegisterWorldCapabilities(registration));
                terrainWorld = registration.TerrainWorld; scene = registration.LocationSigns;
                groundMasks = registration.GroundMasks; groundMaskWorld = registration.GroundMaskWorld;
                crossingCoverageScene = registration.CrossingCoverageScene;
                crossingObjectScene = registration.CrossingObjectScene;
                try { capabilities.Tracks = trackPoses = new NativeTrackPoses(); }
                catch (Exception e) { PatcherLog.Debug("The patcher couldn't prepare to place objects along tracks: " + PatcherLog.Reason(e, useBaseException: true)); }
                PatcherLog.Debug("Finished checking which changes the patcher can make in game version " + Application.version + ".");
                ApplyScenePatchFiles();
            } catch (Exception e) {
                status = "The patcher couldn't prepare to change scene objects: " + PatcherLog.Reason(e, useBaseException: true);
                Report("capability", status + ". " + PatcherLog.ReportToAuthor);
            }
        }

        internal void PrepareRuntime(IModContext value) {
            EnsureCollaborators();
            if (engine != null) return;
            inMapEditor = ModScenePatchFiles.IsMapEditor;
            native = new NativeInventory(() => scene != null);
            OutlinerGrouping.Scene = new OutlinerScene();
            capabilities = new SceneCapabilities(ModScenePatchFiles.MapIds, native) { MapPatches = ModScenePatchFiles.MapPatchIds, Keys = TargetKeyCache.Of, Resolved = target => TargetKeyCache.Of(target), ModObjectWorld = new ModObjectWorld() };
            var early = new FamilyRegistrationContext { Capabilities = capabilities, GroundMasks = groundMasks, KnownReferrers = KnownReferrers, TrackPlaced = trackPlaced };
            maskHandlers.AddRange(ModFamilyRegistry.RegisterEarlyCapabilities(early));
            markerWorld = early.MarkerWorld; markerScene = early.MarkerScene;
            engine = new PatchEngine(capabilities);
            if (inMapEditor) engine.AdditionalMarkerClaimSources = ModScenePatchFiles.DiscoverMarkerClaimSources;
            nativeDiagnostics = new NativePatchDiagnostics(Report);
            runtime = new PatchRuntime(engine, nativeDiagnostics, Version, Application.version);
        }

        internal string BeforeMarkerCheck(IModContext value, Track.TrackMarker marker) {
            PrepareRuntime(value);
            if (markerChecksFinished) return null;
            if (markerWorld == null) return "The patcher couldn't prepare track marker changes before the game's marker check";
            var component = SceneHierarchy.Get(marker.gameObject, TrackMarkerWorld.Milepost) == null ? TrackMarkerWorld.MarkerType : MilepostScene.Component;
            var identity = new TargetIdentity(marker.gameObject.scene.name, SceneHierarchy.PathOf(marker.transform), component);
            return markerWorld.DuringEnable(marker.gameObject, () => {
                var result = runtime.BeforeNativeCheck(ModScenePatchFiles.Discover, identity, marker.gameObject);
                if (result?.EarlyRouteUnavailable != null) PatcherLog.Debug(() => identity.Label + ". " + result.EarlyRouteUnavailable);
                return result == null ? "No applicable early marker modification" : null;
            });
        }

        internal int BeforeNewGameStart(IModContext value) {
            PrepareRuntime(value);
            var applied = 0;
            foreach (var mod in ModScenePatchFiles.Discover()) {
                if (mod == null || mod.Error != null || !mod.Applicable) continue;
                try { applied += runtime.BeforeNewGameStart(mod.Json, mod.Source).Outcomes.Values.Count(o => o.Applied); }
                catch (Exception e) { PatcherLog.Warning(Describe(mod, "The patcher couldn't place spawn points before the new game started: " + PatcherLog.Reason(e, useBaseException: true), toMaintainer: true)); }
            }
            return applied;
        }

        internal void ApplyScenePatchFiles() {
            if (engine == null) return;
            markerChecksFinished = true;
            if (terrainWorld != null) {
                try { terrainWorld.Rebind(); }
                catch (Exception e) { Report("terrain-rebind", "The patcher couldn't reconnect location signs to the loaded terrain: " + PatcherLog.Reason(e, useBaseException: true) + ". " + WindowGuidance.ReloadMap + " " + PatcherLog.ReportToAuthor); }
            }
            IReadOnlyList<LoadedScenePatchFile> scenePatchFiles;
            try { scenePatchFiles = runtime.ApplyLoaded(ModScenePatchFiles.Discover(), overlapNotices ?? (overlapNotices = new NativeOverlapNotices(this))); }
            catch (Exception e) { Report("discovery", "The patcher couldn't finish reading or applying the loaded mods' scene patch files: " + PatcherLog.Reason(e, useBaseException: true).TrimEnd('.') + ". " + WindowGuidance.ReloadMap + " " + PatcherLog.ReportToAuthor); return; }
            string[] maps = null;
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
                        } else ReconcileMarkerWarning(mod, item.Key, item.Value);
                    }
                } catch (Exception e) { PatcherLog.Warning(Describe(mod, "The patcher couldn't finish checking the game's warnings for this scene patch file: " + PatcherLog.Reason(e, useBaseException: true), toMaintainer: true)); }
            }
            status = "Scene patch files processed. " + (scene?.Status ?? "");
        }

        void ReconcileMarkerWarning(LoadedMod mod, string operation, Outcome outcome) {
            if (markerWorld == null || !(outcome.ResolvedTarget is GameObject target) || target == null) return;
            var scenePatchFile = JObject.Parse(mod.Json);
            var entry = (JObject)scenePatchFile["modifications"][operation];
            var bindingToken = entry["relationships"]?["trackMarker"] as JObject;
            if (bindingToken == null || bindingToken["segment"]?.Type != JTokenType.String) return;
            foreach (var attribution in NativeRepairHooks.Warnings.Where(w => ReferenceEquals(w.Target, target))) {
                if (runtime.Reconcile(mod.Source, operation, attribution, nativeDiagnostics, () => {
                    if (target == null) return false;
                    var matches = capabilities.Resolve(outcome.Target);
                    if (matches.Count != 1 || !ReferenceEquals(matches[0], target)) return false;
                    capabilities.Preflight(target);
                    var actual = markerWorld.Location(target);
                    return ModScenePatchFiles.MapIds().Contains((string)scenePatchFile["sourceMap"]["mapId"], StringComparer.Ordinal) && actual != null && actual.Segment == (string)bindingToken["segment"] && actual.End == (string)bindingToken["end"] && Math.Abs(actual.Distance - (double)bindingToken["distance"]) <= 0.001 && markerWorld.DependentProblem(target) == null;
                })) PatcherLog.Debug("Removed the verified track marker warning for " + outcome.Target?.Path + "; early repair unavailable: " + attribution.EarlyRouteUnavailable);
            }
        }

        static string Describe(LoadedMod loaded, string message, bool toMaintainer = false) => ScenePatchFileReport.Line(loaded.Source, message, Version, toMaintainer);
        internal void ReportWorld(string message) => Report("world", message);
        internal void AddMapEditorDiagnostic(string message) { if (inMapEditor && !diagnostics.Contains(message)) diagnostics.Add(message); }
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
            if (!inMapEditor || engine == null) return;
            var controller = Game.MapEditor.MapEditorController.Shared;
            var found = controller == null ? null : controller.MapEditor;
            if (ReferenceEquals(found, attachedMapEditor)) { if (found != null) Present(); return; }
            presentation?.Dispose(); presentation = null;
            selection?.Cancel(); selectionProblem = null; ClearSnap();
            Detach(); attachedMapEditor = found; refusedMapEditor = null; presentationSnapshot = null; presentationFailed = false;
            if (found == null) return;
            Present();
            if (Hooks.Error != null) { refusedMapEditor = found; editingStatus = Hooks.Error; return; }
            try {
                attachment = new MapEditorAttachment(engine, found); Hooks.Current = attachment;
                attachment.VersionChanged = VersionChanged;
                attachment.SaveRefused = reason => {
                    feedback.Refuse(SavePlace, "Save", reason);
                    var alert = FilePanelState.SaveRefusalAlert(presentation != null && presentation.IsOpen, reason, attachment.Session.VersionState == FileVersionState.Changed && reason == attachment.Session.SaveRefusal);
                    if (alert != null) global::UI.Common.ModalAlertController.PresentOkay(alert.Value.Title, alert.Value.Message);
                };
                attachment.Session.Replayed = identity => replayed.Add(identity);
                attachment.Session.HistoryNotice = feedback.QueueHistoryNotice;
                attachment.Session.ModObjectsChanged = ModObjectsChanged;
                // ModStorage logs a failure here and announces the write again before its next read.
                ModScenePatchFiles.Written = text => definitions.Written(ModScenePatchFiles.EditedModId(), text);
                filled = false;
                snap = new SnapController(attachment.Session, capabilities, new NativeSnapScene(native));
                editingStatus = attachment.Session.Blocked ?? ReadyStatus();
                attachment.RefreshChrome();
            } catch (Exception e) { refusedMapEditor = found; editingStatus = "Editing unavailable: " + PatcherLog.Reason(e, useBaseException: true); }
        }

        string ReadyStatus() => "Editing ready for " + FilePanelState.ShownPath(attachment.PatchPath, System.IO.Path.GetDirectoryName(Application.dataPath));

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
                if (attachment != null) presentation.SetFileLock(FilePanel.LockReason);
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
            Duplicate.Detach();
            presentation?.SetFileLock(null);
            Guided.Cancel();
            ClearPickedTrack();
            ClearSnap(); snap = null;
            CancelGizmo();
            CancelRequest("you left the Map Editor before the request ran");
            Requests.ObserveTerrain(false);
            Requests.Refreshed();
            pendingEditDrafts = null;
            ShowEditBusy();
            ModScenePatchFiles.Written = null;
            if (attachment == null) return;
            if (ReferenceEquals(Hooks.Current, attachment)) Hooks.Current = null;
            attachment.Dispose(); attachment = null;
        }

        void SyncInputRegions() {
            if (inputBlocker == null) return;
            var open = presentation != null && presentation.IsOpen;
            inputBlocker.SetRegions(open, open ? presentation.PanelBounds : Rect.zero, presentation == null ? Rect.zero : presentation.EntryBounds);
            inputBlocker.ChoiceListBounds = open && !Requests.Busy && selection != null ? selection.ChoiceListBounds : default;
            var pendingInspectOnly = selection?.Pending?.InspectOnly == true;
            var pendingEdit = selection?.Pending != null && !pendingInspectOnly;
            var padBlocks = open && PadBinding.EditBlocks();
            PadDistanceGizmo.Blocking = padBlocks;
            var gizmoShown = gizmo?.Shown == true || padBlocks;
            if (worldEditActionOpen && (!open || worldEditActionTab != Inspector.ActiveTab || worldEditActionMode != Inspector.PlacementMode || !ReferenceEquals(worldEditActionTarget, Selected?.Handle)))
                EndWorldEditAction();
            ReleaseUnchangedNumericEdit();
            var placing = Duplicate.Placing;
            inputBlocker.WorldPicking = open && (pendingEdit || placing);
            inputBlocker.WorldInspecting = open && pendingInspectOnly;
            inputBlocker.WorldEditing = open && (Requests.Busy || pendingEdit || worldEditActionOpen || placing);
            inputBlocker.GizmoShown = open && gizmoShown;
            var placement = Inspector.ActiveTab == ScenePatcherUi.PlacementTab;
            var connections = Inspector.ActiveTab == ScenePatcherUi.ConnectionsTab;
            var recheckingStandingGizmo = gizmo?.Holding == true && Requests.Kind == RequestKind.Gizmo;
            WorldInputHooks.GizmoEditOpen = open && (placement || connections) &&
                (pendingEdit || worldEditActionOpen || placing || Requests.Busy && !recheckingStandingGizmo || connections && PadBinding.FieldEdited);
            var gizmoContext = open && !Guided.Enabled && Selected != null &&
                (placement && Inspector.PlacementMode == SupportedEdits.GizmoMode && !IsPad || connections && IsPad);
            WorldInputHooks.PlacementContext(gizmoContext ? Selected.Handle : null);
        }

        void BeginWorldEditAction() {
            worldEditActionOpen = true;
            worldEditActionTab = Inspector.ActiveTab;
            worldEditActionMode = Inspector.PlacementMode;
            worldEditActionTarget = Selected?.Handle;
        }
        internal void EndWorldEditAction() {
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

        internal void ModObjectsChanged() {
            OwnChange();
            fullRefresh = true; refreshTarget = null; refreshFrame = Time.frameCount + 2;
            inventory?.CancelFreshnessCheck();
        }
        internal void RefreshAfterEdit(EditDrafts drafts, string placementPlace = null) {
            refreshFrame = Time.frameCount + 2; refreshTarget = Selected; pendingEditDrafts = drafts;
            placementFeedbackPlace = placementPlace;
            Requests.WaitForRefresh();
            inventory?.CancelFreshnessCheck();
        }
        void ReportPartMembership(string place, SceneObservation before, SceneObservation after) {
            if (place == null || before == null || after == null || !ReferenceEquals(before.Handle, after.Handle) || before.SeparatePart == after.SeparatePart) return;
            var entries = inventory?.Entries;
            if (after.SeparatePart && OutlinerGrouping.SplitFromDissolved(entries, after)) {
                var group = after.SeparateFrom.Substring(after.SeparateFrom.LastIndexOf('/') + 1);
                feedback.AddNotice(place, "This part is outside its group's range, so " + group + " is no longer a group. Its parts are now listed on their own.", StatusTone.Plain);
                return;
            }
            feedback.AddNotice(place, after.SeparatePart
                ? "This part is outside its group's range. Scene Patcher now treats it as a separate part."
                : "This part is within its group's range again. It now belongs to the group.", StatusTone.Plain);
        }

        ReferenceScan KnownReferrers() => inMapEditor && inventory != null && !inventory.IsStale && (running || Compared()) ? NativeInventory.LastReferrers : null;

        internal void InspectObservation(SceneObservation observation) {
            if (!Guided.Select(observation)) return;
            var entry = inventory == null ? null : inventory.Entries.Any(e => ReferenceEquals(e, observation)) ? observation : InventoryPresentationState.CurrentSelection(inventory, observation);
            void InspectIt() {
                // Chosen outside the outliner: open its row's group and scroll the row into view.
                Outliner?.ScrollToNextSelection();
                presentation?.RequestRefresh();
                if (entry != null) { ClearSnap(); Selected = entry; }
                else { Selected = observation; Inspect(); }
                ReadPlacement();
            }
            if (ReferenceEquals(Selected?.Handle, observation.Handle)) InspectIt();
            else CrossingConnections.LeaveCircuitEditor(InspectIt);
        }

        bool Compared() => inventory != null && !inventory.IsStale && comparedKey != null && comparedKey == ChangeStamp() && Time.unscaledTime - comparedAt < ComparedSeconds;

        void Step(double budget) {
            if (!inventory.CheckInProgress) passKey = ChangeStamp();
            var before = inventory.CompletedPasses;
            inventoryCheckClock.Restart();
            inventory.AdvanceFreshnessCheck(() => inventoryCheckClock.Elapsed.TotalMilliseconds < budget);
            if (inventory.CompletedPasses != before) { comparedKey = passKey; comparedAt = Time.unscaledTime; }
        }

        internal void OwnChange() {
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
                if (updated != null) KeepSelection(holder, updated);
            }
        }

        void KeepSelection(SceneObservation before, SceneObservation updated) {
            if (ReferenceEquals(Selected, before)) Selected = updated;
            else if (Selected != null && !inventory.Entries.Any(e => ReferenceEquals(e, Selected))) Selected = InventoryPresentationState.CurrentSelection(inventory, Selected);
        }

        void LateUpdate() {
            if (capabilities != null) CrossingMastBells.Update();
            presentation?.PauseTooltip();
        }

        void OnApplicationFocus(bool focused) {
            applicationFocused = focused;
            if (focused) fileCheckAfterFocus = true;
        }

        internal void CheckFileVersion() {
            if (attachment == null) return;
            try {
                var session = attachment.Session;
                session.CheckFileVersion();
                var changed = feedback.ObserveFileVersion(session.FileVersionSnapshot, ScenePatchFileRecoveryPanel.RecoveryPlace);
                if (session.ImportOutdated) { session.ImportOutdated = false; feedback.Report(FilePanel.ImportPlace, FilePanelState.ImportOutdated, StatusTone.Plain); changed = true; }
                if (changed) VersionChanged();
            } catch (Exception e) { attachment.Fault.Fail(EditingFailure.FileCheck, PatcherLog.Reason(e, useBaseException: true), attachment.FileLabel); }
        }

        internal void VersionChanged() {
            if (attachment != null) feedback.ObserveFileVersion(attachment.Session.FileVersionSnapshot, ScenePatchFileRecoveryPanel.RecoveryPlace);
            var reason = FilePanel.LockReason;
            if (reason != null) {
                Duplicate.End();
                CancelGizmo(); ClearSnap();
                selection?.Cancel();
                CancelRequest(reason);
                EndWorldEditAction();
                presentation?.ClearFocus();
                ReadPlacement();
            }
            presentation?.SetFileLock(reason);
            attachment?.RefreshChrome();
            presentation?.RequestRefresh();
        }

        void Update() {
            rows?.Flush();
            ClickedTooltips.Tick();
            if (!Initialized || engine == null) return;
            GroupWorld.Tick();
            GroupWorld.ReportCulling();
            var focused = Application.isFocused;
            if (focused && !applicationFocused) fileCheckAfterFocus = true;
            applicationFocused = focused;
            if (Requests.Pending && !(presentation != null && presentation.IsOpen)) CancelRequest("the panel was closed before the request ran");
            if (Requests.Pending) {
                var ready = queuedKey != ChangeStamp() || inventory == null || inventory.IsStale || queuedCompared || inventory.CompletedPasses > queuedPasses;
                if (!ready) { Step(EditCheckBudgetMs); ready = inventory.IsStale || inventory.CompletedPasses > queuedPasses; }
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
                    var updated = fullRefresh || inventory == null || edited == null ? null : inventory.ReobserveRelated(edited);
                    fullRefresh = false;
                    if (updated != null) { KeepSelection(edited, updated); ReobserveMarkerIdHolders(edited, updated); } else Inspect(preserveFeedback: edited != null);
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
                    var updated = entry == null ? null : inventory.ReobserveRelated(entry);
                    if (updated != null) { KeepSelection(entry, updated); ReobserveMarkerIdHolders(entry, updated); }
                }
                var replayRefreshedSelection = !ReferenceEquals(Selected, inspectedBeforeReplay);
                if (inventory != null) foreach (var handle in moved.ToArray())
                    foreach (var entry in inventory.Entries.Where(e => ReferenceEquals(e.Handle, handle)).ToArray()) {
                        if (!inventory.Entries.Any(e => ReferenceEquals(e, entry))) continue;
                        var updated = inventory.ReobserveRelated(entry);
                        if (updated != null) KeepSelection(entry, updated);
                    }
                if (!ReferenceEquals(Selected, inspectedBeforeReplay)) ReadPlacement();
                if (replayRefreshedSelection) CrossingConnections.ReadOpenAfterReplay();
                replayed.Clear(); moved.Clear(); presentation?.RequestRefresh();
            }
            if (inventory != null && inventory.RefreshInProgress) {
                if (presentation == null || !presentation.IsOpen) CancelSteppedRefresh();
                else if (!Requests.Pending && gizmo?.Active != true && !PadBinding.Dragging) StepRefresh(EditCheckBudgetMs);
            }
            if (!filled && attachment != null && inventory != null && presentation != null && presentation.IsOpen && inventory.Entries.Count == 0 && refreshFrame == 0 && !inventory.RefreshInProgress) {
                filled = true;
                BeginInspectRefresh(preserveFeedback: false, after: () => { Duplicate.InspectPlaced(); ReadPlacement(); }, initial: true);
            }
            var fieldFocused = presentation != null && presentation.FieldFocused;
            var escapable = Requests.Busy || !fieldFocused && (selection?.Pending != null
                || gizmo?.Active == true || PadBinding.Dragging || Time.frameCount <= gizmoEnded + 1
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
            bool open = presentation != null && presentation.IsOpen;
            var entryStatus = ReloadAdvisor.EntryStatus(open, reloadRequirement);
            presentation?.SetEntryStatus(entryStatus.Caption, entryStatus.Reason);
            if (!open) CancelGizmo();
            SyncInputRegions();
            Duplicate.Tick(open);
            var inspectionClick = inputBlocker?.InspectionClick;
            var worldClick = inputBlocker?.WorldClick;
            if (open && !Requests.Busy && selection?.Pending is PendingSelection pending && (pending.InspectOnly ? inspectionClick != null : worldClick.HasValue)) {
                try {
                    if (pending.InspectOnly) inspectionClick();
                    else selection.Pick(worldClick.Value, presentation.WorldUiBounds());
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
                var previewing = gizmo?.Active == true || PadBinding.Dragging;
                if (previewing) inventory.CancelFreshnessCheck();
                if (!Requests.Pending && !previewing && refreshFrame == 0 && replayFrame == 0 && !inventory.RefreshInProgress && (inventory.CheckInProgress || Time.unscaledTime >= nextInventoryCheck) && (urgentCheck || Time.frameCount % 3 == 0)) {
                    Step(urgentCheck ? EditCheckBudgetMs : InventoryCheckBudgetMs);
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
            if (surfaceKey != surfaceStamp) { surfaceStamp = surfaceKey; selection?.ClearSurface(); }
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
                    ArmGizmo();
                    PadBinding.Arm();
                    Inspector.ShowLivePlacement();
                    Inspector.ShowLiveGizmoDrag(gizmo?.Active == true);
                    LogChoiceProblem();
                    feedback.View(Guided.Enabled ? Guided.FeedbackView() : Inspector.FeedbackView());
                    if (presentation.HelpRegion is string help && help != Inspector.HelpRegionOf(Inspector.ActiveTab) && ScenePatcherUi.TabHelpRegions.Contains(help))
                        presentation.CloseHelp();
                    var inventoryChanged = inventoryPresentation.Observe(inventory, Selected, Outliner.SearchText, Outliner.Filter, ChangeStamp());
                    if (snapshot != presentationSnapshot || inventoryChanged) { presentationSnapshot = snapshot; presentation.RequestRefresh(); }
                    Inspector.BuildDeferredRows();
                }
                presentation.Tick(); SyncInputRegions();
            }
        }

        void UpdateFollowingAndPads() {
            if (attachment == null || gizmo?.Active == true || PadBinding.Dragging || Time.unscaledTime < nextTrackUpdate) return;
            nextTrackUpdate = Time.unscaledTime + 0.25f;
            try {
                if (!attachment.Session.HasTrackUpdates) return;
                foreach (var item in attachment.Session.ReconcileFollowingAndPads())
                    if (item.Value.Applied) {
                        PatcherLog.Debug(() => PatchEditingSession.FollowLogLine(item.Key, item.Value));
                        if (item.Value.ResolvedTarget != null && !moved.Any(known => ReferenceEquals(known, item.Value.ResolvedTarget))) moved.Add(item.Value.ResolvedTarget);
                        selection?.ClearSurface();
                    } else if (reported.Add("follow/" + item.Key + "/" + item.Value.Error)) {
                        diagnostics.Add(item.Key + (item.Value.UpdatesPadGeometry ? " couldn't rebuild at its bound track location: " : " couldn't follow its track: ") + item.Value.Error);
                        PatcherLog.Debug(() => PatchEditingSession.FollowLogLine(item.Key, item.Value));
                    }
            } catch (Exception e) { if (reported.Add("follow/" + PatcherLog.Reason(e))) PatcherLog.Warning("The patcher couldn't update objects that follow or bind to track: " + PatcherLog.Reason(e) + ". " + PatcherLog.ReportToAuthor); }
        }

        internal string ChangeStamp() { try { return attachment?.ChangeKey; } catch { return null; } }

        string PresentationSnapshot() {
            var pending = selection?.Pending;
            string outstanding = "";
            try {
                if (attachment != null) {
                    var session = attachment.Session;
                    outstanding = OutstandingSnapshot() + "|" +
                        session.LastSave?.Error + "|" + (session.LastSave == null ? "" : String.Join(", ", session.LastSave.Completed)) + "|" +
                        (session.LastSave == null ? "" : String.Join(", ", session.LastSave.Outstanding)) + "|" +
                        session.IncompleteOperation + "|" + attachment.Fault.Text;
                }
            } catch (Exception e) { outstanding = PatcherLog.Reason(e, useBaseException: true); }
            return String.Join("|", Guided.Enabled, Guided.Step, Guided.Kind, Guided.Message, Guided.Recovery, Inspector.ActiveTab, presentation?.HelpRegion, Inspector.CandidateDetails, Inspector.GizmoTool, Requests.Place, status, scene?.Status, inventory?.IsStale, inventory?.StaleReason, definitions.Stale, editingStatus, feedback.Place, feedback.Result,
                scenePatchFileInspection, String.Join("\n", diagnostics), selectionProblem?.Text, inputBlocker?.WorldInputProblem,
                pending?.Purpose, pending?.Source?.Label, pending?.Problem, pending?.Candidate?.Label,
                pending == null ? "" : String.Join("\n", pending.Offers.Select(o => o.Label)),
                selection?.Confirmed?.Identity, preparedSnap?.Identity, choosingSnap, gizmo?.State, PadBinding.Shown, outstanding, reloadRequirement, MapEditorReload.Error, TerrainSnapshot(),
                CrossingConnections.ActiveCircuit, CrossingConnections.PreviewSnapshot, Recovery.Snapshot(), attachment?.Session.VersionState, attachment?.Session.VersionMessage, attachment?.Session.ObservedVersion, FilePanel.ImportSnapshot(),
                attachment?.Session.ModificationCount, attachment?.Session.HasPendingEmptyFileCleanup, attachment?.Session.CanOfferEmptyFileCleanup, Requests.Busy);
        }

        string OutstandingSnapshot() {
            var session = attachment.Session;
            var key = attachment.ChangeKey + "|" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(session.LastSave) + "|" + session.IncompleteOperation + "|" + session.Blocked;
            if (!ReferenceEquals(outstandingOwner, attachment) || key != outstandingKey || Time.unscaledTime >= outstandingUntil) {
                outstandingText = String.Join(", ", session.Outstanding(attachment.NativeDirty));
                outstandingOwner = attachment; outstandingKey = key; outstandingUntil = Time.unscaledTime + 1f;
            }
            return outstandingText;
        }

        const int TerrainOverdueSeconds = 5;
        float? terrainOverdueAt;
        string terrainChangeKey;

        string TerrainSnapshot() {
            if (attachment == null || Selected == null || !Editable) { terrainFor = null; return ""; }
            var output = attachment.Session.InspectedOutput(Selected, out var problem);
            var state = problem != null ? "unknown" : output.Error != null ? "stopped" : output.Outstanding.Count != 0 ? "outstanding" : output.Completed.Count != 0 ? "complete" : "none";
            // Read only while outstanding: the key is built from strings and this runs every frame.
            var changeKey = state == "outstanding" ? attachment.ChangeKey : null;
            if (!ReferenceEquals(terrainFor, Selected.Handle)) { terrainFor = Selected.Handle; terrainState = state; terrainOverdueAt = null; }
            else if (state != terrainState) {
                var was = terrainState;
                terrainState = state; terrainOverdueAt = null;
                if (state == "outstanding") { feedback.Follow(TerrainPlace, "Updating terrain…", StatusTone.Plain); terrainOverdueAt = Time.unscaledTime + TerrainOverdueSeconds; }
                else if (state == "none" && was == "outstanding") feedback.Follow(TerrainPlace, "Terrain unchanged.", StatusTone.Plain);
                else if (state == "complete") { feedback.Follow(TerrainPlace, "Terrain updated.", StatusTone.Good); selection?.ClearSurface(); }
                else if (state == "stopped") feedback.Follow(TerrainPlace, "Terrain update stopped: " + (output.Error ?? "").TrimEnd('.') + ". " + WindowGuidance.RetryOnChanges, StatusTone.Bad);
            }
            // A new edit or Undo while still outstanding starts a new regeneration, so the wait starts again.
            else if (state == "outstanding" && changeKey != terrainChangeKey) terrainOverdueAt = Time.unscaledTime + TerrainOverdueSeconds;
            terrainChangeKey = changeKey;
            // Regeneration normally settles within about a second; advise Retry only once it clearly lingers.
            if (state == "outstanding" && terrainOverdueAt is float due && Time.unscaledTime >= due) {
                terrainOverdueAt = null;
                feedback.Follow(TerrainPlace, "The terrain update is taking longer than " + TerrainOverdueSeconds + " seconds. " + WindowGuidance.RetryOnChanges, StatusTone.Warning);
            }
            return problem ?? String.Join("|", String.Join(";", output.Completed), String.Join(";", output.Outstanding), output.Error);
        }

        internal void BeginAttempt() {
            if (engine == null) return;
            EndAttempt();
            markerChecksFinished = false;
            var reentry = engine.Reenter();
            runtime = new PatchRuntime(engine, nativeDiagnostics, Version, Application.version);
            overlapNotices = null;
            rows?.Abandon(); rows = null;
            reported.Clear(); diagnostics.Clear(); editedDiagnostics.Clear();
            loadId = Guid.NewGuid().ToString("N");
            if (inventory != null) { inventory = NewInventory(); staleLogged = true; }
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
            presentation?.Dispose(); presentation = null; attachedMapEditor = null; refusedMapEditor = null; presentationSnapshot = null;
            Detach(); selection?.Cancel();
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
                selection?.Pending?.ListOpen == true,
                selection?.Pending != null,
                gizmo?.Active == true || PadBinding.Dragging,
                EscapeGizmo(),
                EscapeSnap());
            if (WindowInput.HandleEscapeChoice(escape, () => selection.Pending.CloseList(), CancelSelection)) {
                selectionProblem = null;
                presentation?.RequestRefresh();
                return true;
            }
            switch (escape) {
                case WindowInput.EscapeStep.CancelDrag:
                    if (PadBinding.Dragging) PadBinding.CancelDrag(); else gizmo.Cancel();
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
            return Time.frameCount <= gizmoEnded + 1;
        }

        internal void Release() { if (released) return; released = true; ReleaseParts(); }
        void ReleaseParts() {
            worldOverlay?.Release(); worldOverlay = null;
            presentation?.Dispose(); presentation = null; attachedMapEditor = null;
            Detach(); inputBlocker?.Release(); inputBlocker = null; selection?.Release(); selection = null;
            capabilities?.Dispose();
            groundMasks?.Dispose(); groundMasks = null; GroundMaskWorld.Release(groundMaskWorld); groundMaskWorld = null; scene?.Dispose(); scene = null; terrainWorld?.Dispose(); terrainWorld = null; maskHandlers.Clear(); capabilities = null; crossingCoverageScene = null; engine = null; inventory = null; native = null; Selected = null;
            runtime = null; markerWorld = null; markerScene = null; nativeDiagnostics = null; rows?.Abandon(); rows = null; overlapNotices = null;
        }

        internal static string JoinItems(IReadOnlyList<string> items) => items.Count == 0 ? "none" : String.Join("; ", items);
        void OnDestroy() { Release(); }

        // Fills the overlay canvas with this frame's placing mark, station icon, markers, labels, frames and ribbons; the canvas hides what a frame leaves out.
        void DrawWorldOverlay() {
            if (!isActiveAndEnabled || presentation == null || !presentation.IsOpen) return;
            try { Duplicate.DrawPlacingMark(worldOverlay); }
            catch (Exception e) {
                worldOverlay.Layer(OverlayLayerId.PlacingMark).Hide();
                PatcherLog.Debug("The pointer mark for placing a mod object is unavailable: " + PatcherLog.Reason(e, useBaseException: true));
            }
            if (selection == null) return;
            try {
                var crossingNodeFrame = Duplicate.CrossingNodeFrame();
                if (selection.Pending == null && Selected == null && crossingNodeFrame == null) return;
                DrawInspectedIcon();
                selection.Draw(Selected, presentation.WorldUiBounds(), worldOverlay, InspectedTrackPoint(), InspectedCut(), crossingNodeFrame, PadBinding.MarkedEnds(), CrossingConnections.ShownRoutes());
                WorldMarkingDrawn(ref marksFailed, null);
            } catch (Exception e) {
                worldOverlay.Layer(OverlayLayerId.MapIcon).Hide();
                SpatialSelection.HideMarks(worldOverlay);
                WorldMarkingDrawn(ref marksFailed, e);
            }
        }

        // The inspected station map icon; native windows above the overlay canvas cover it where they overlap.
        void DrawInspectedIcon() {
            if (!StationMapIconRules.ShowsMapIcon(Selected) || !(Selected.Handle is GameObject icon) || icon == null) return;
            var layer = worldOverlay.Layer(OverlayLayerId.MapIcon);
            layer.Show();
            if (inspectedIcon?.On(worldOverlay) != true) inspectedIcon = new WorldMapIcon(worldOverlay, layer.Root, "Inspected icon");
            if (!inspectedIcon.Show(icon, icon.transform.position)) layer.Hide();
        }

        void WorldMarkingDrawn(ref bool failed, Exception e) {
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

        internal void BeginSelection(SelectionKind kind, SceneObservation origin, CoveragePick? coveragePick = null, TrackPickPurpose trackPurpose = TrackPickPurpose.Other) {
            CompleteSteppedRefresh();
            if (selection?.Pending != null) return;
            CancelGizmo(); ClearSnap();
            try {
                var own = kind == SelectionKind.TrackSegment && ReferenceEquals(origin, Selected) && origin != null;
                // A circuit route may run over any track, the segments the circuit covers now included.
                IReadOnlyList<SelectionIdentity> excluded = coveragePick.HasValue ? null
                    : own ? SelectionOffers.TrackPickExclusions(trackPurpose, CurrentSegments, origin.MarkerLocation?.Segment) : null;
                string purpose = null;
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
                selectionProblem = kind == SelectionKind.SceneObject && origin == null && InventoryPresentationState.EmptyListReason(inventory) != null
                    ? (EditReasons.NothingToSelect, StatusTone.Plain, false)
                    : ("Couldn't start world selection. " + PatcherLog.Reason(e, useBaseException: true).TrimEnd('.', ' ') + ".", StatusTone.Bad, false);
            }
        }

        internal void CancelSelection() => CancelSelection(windowClosed: false);
        void CancelSelection(bool windowClosed) { selection?.Cancel(windowClosed); selectionProblem = null; ClearSnap(); }

        bool EscapeGizmo() => PointerOverPanel() && (gizmo?.Shown == true || Requests.Kind == RequestKind.Gizmo);
        bool EscapeSnap() => PointerOverPanel() && (preparedSnap != null || Requests.Kind == RequestKind.Snap);
        bool PointerOverPanel() {
            if (presentation == null || !presentation.IsOpen) return false;
            var pointer = Input.mousePosition;
            return presentation.PanelBounds.Contains(new Vector2(pointer.x, Screen.height - pointer.y));
        }

        internal void ClearInspection() {
            if (Guided.Enabled && (Guided.Step == GuidedTaskStep.Values || Guided.Step == GuidedTaskStep.Review) && selection?.Pending != null) {
                CancelSelection(); presentation?.RequestRefresh(); return;
            }
            if (!Guided.Select(null)) return;
            Guided.Cancel();
            var waited = Requests.ReleaseInspection(selection?.Pending != null, CancelSelection,
                () => { selection?.Clear(); selectionProblem = null; CancelGizmo(); ClearSnap(); CrossingConnections.CloseForm(); Selected = null; },
                "the inspection was cleared before the request ran");
            if (waited) inventory?.CancelFreshnessCheck();
            presentation?.RequestRefresh();
        }

        void MarkFollowed() {
            var key = Selected == null ? null : ChangeStamp();
            if (ReferenceEquals(followedOf, Selected?.Handle) && key == followedKey) return;
            followedOf = Selected?.Handle; followedKey = key;
            FollowingPlacement following = null;
            try { if (Selected != null && attachment != null) following = attachment.Session.FollowingOf(Selected.Identity); } catch { }
            if (Selected != null && !ReferenceEquals(modeOf, Selected.Handle)) { modeOf = Selected.Handle; Inspector.PlacementMode = SupportedEdits.PlacementMode(following != null); }
            if (Selected == null) modeOf = null;
            selection?.Follows(Selected?.Handle, FollowingPlacement.Followed(following));
        }

        string followedKey;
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
            if (selection == null) return;
            var shown = Selected != null && Inspector.ActiveTab == ScenePatcherUi.ConnectionsTab;
            var circuit = ObjectOperations.EditsCoverage(Selected?.Identity) ? CrossingConnections.SelectedCircuit : null;
            var key = shown ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Selected) + "|" + ChangeStamp() + "|" + circuit : null;
            if (key == boundKey) return;
            boundKey = key;
            selection.Binds(shown ? Selected.Handle : null, shown ? BoundIdentities(Selected) : Array.Empty<SelectionIdentity>());
        }

        void ArmGizmo() {
            if (gizmo != null && gizmo.Closed) gizmo = null;
            var wanted = !Guided.Enabled && Selected != null && Inspector.ActiveTab == ScenePatcherUi.PlacementTab && Inspector.PlacementMode == SupportedEdits.GizmoMode && !IsPad && selection?.Pending == null && Editable && attachment != null && (GameObject)Selected.Handle != null;
            if (!wanted) { if (gizmo != null && !gizmo.Active) CancelPlacementGizmo(); gizmoArmKey = null; return; }
            var key = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Selected) + "|" + ChangeStamp() + "|" + (inventory?.IsStale);
            if (gizmo != null) {
                if (gizmo.Active) return;
                if (key == gizmoArmKey) { if (gizmo.Holding && !Requests.Pending) CancelPlacementGizmo(); return; }
                if (ReferenceEquals(gizmoHandle, Selected.Handle)) gizmo.Hold(); else CancelPlacementGizmo();
            } else if (key == gizmoArmKey) return;
            if (Requests.Busy || refreshFrame != 0 || replayFrame != 0 || inventory?.RefreshInProgress == true) return;
            gizmoArmKey = key; gizmoHandle = Selected.Handle;
            BeginGizmo(Inspector.GizmoTool);
        }

        void LogChoiceProblem() {
            var pending = selection?.Pending;
            var problem = pending?.Problem ?? (selectionProblem?.FromMarkings == true ? null : selectionProblem?.Text);
            var offers = pending?.Offers;
            var forObject = pending?.Source == null ? null : Selected?.Identity.Path;
            var line = problem == null ? null : SelectionOffers.ChoiceLog(forObject, problem, offers);
            if (line == loggedChoiceProblem) return;
            loggedChoiceProblem = line;
            if (line != null) PatcherLog.Debug(line);
        }

        void ResetLayout() { Outliner.ResetWidth(); presentation?.ResetLayout(); }

        // A stepped scan builds the outliner of its entries before it shows them, so the first draw after the scan doesn't.
        SceneInventory NewInventory() => new SceneInventory(native, entries => OutlinerGrouping.Prepared(entries, Outliner.TrackPoint));

        void ConfirmSelection() {
            var snapping = choosingSnap;
            try {
                var inspectOnly = selection.Pending?.InspectOnly == true;
                var forObject = selection.Pending?.Source == null ? null : Selected?.Identity.Path;
                var candidate = selection.Confirm();
                if (candidate == null) { presentation?.RequestRefresh(); return; }
                PatcherLog.Debug(() => SelectionOffers.ChoiceConfirmedLog(forObject, candidate.Choice.Label));
                if (!inspectOnly) feedback.ChoiceConfirmed(attachment?.Session.FileVersionSnapshot);
                ClearPickedTrack();
                selectionProblem = null;
                if (snapping) {
                    var identity = Selected.Identity; var confirmed = selection.Confirmed; var choice = candidate.Choice;
                    choosingSnap = false;
                    Queue(SnapPlace, "Snap target", pin => {
                        try { preparedSnap = snap.Prepare(identity, pin(Selected), confirmed, choice); }
                        catch (Exception e) { EndWorldEditAction(); feedback.Refuse(SnapPlace, "Snap target", e, useBaseException: true); }
                    }, EndWorldEditAction, kind: RequestKind.Snap);
                }
                if (inspectOnly && candidate.Observation != null) InspectObservation(candidate.Observation);
                var picked = selection.Confirmed;
                CrossingConnections.HandleConfirmedPick(candidate, picked);
                var fillsBinding = !snapping && picked?.Identity.Kind == SelectionKind.TrackSegment && Inspector.ActiveTab == ScenePatcherUi.ConnectionsTab &&
                    Selected != null && (IsStarter || Selected.Identity.Structure == TrackMarkerScene.Structure || Selected.Identity.Structure == CrossingPadScene.Structure || Selected.Identity.Structure == MilepostScene.Structure) &&
                    picked.Source != null && picked.Source.Equals(SelectionIdentity.SceneObject(Selected.Identity));
                if (fillsBinding) {
                    pickedTrackSelection = picked;
                    binding[0] = picked.Identity.Identifier;
                    PadBinding.UseFields();
                    PlaceAtClick(candidate, picked);
                }
                if (Inspector.ActiveTab == ScenePatcherUi.ConnectionsTab && !fillsBinding) EndWorldEditAction();
            } catch (Exception e) {
                if (snapping && selection.Pending == null) EndWorldEditAction();
                selection.Pending?.Offer(Array.Empty<SelectionCandidate>());
                selectionProblem = ("Couldn't confirm the world selection: " + PatcherLog.Reason(e, useBaseException: true), StatusTone.Bad, false);
            }
        }

        (TrackLocation? At, TrackClick Problem) LocateClick(SpatialCandidate candidate, string segment) {
            if (trackPoses == null) return (null, TrackClick.NoTrackGraph);
            var point = selection.ClickedPoint(candidate);
            if (point == null) return (null, TrackClick.NoPoint);
            return (trackPoses.Nearest(segment, SceneCoordinates.ToScene(point.Value)), TrackClick.None);
        }

        void PlaceAtClick(SpatialCandidate candidate, ConfirmedSelection picked) {
            const string action = "Select track location";
            try {
                var (at, problem) = LocateClick(candidate, picked.Identity.Identifier);
                if (problem == TrackClick.NoTrackGraph) { feedback.Refuse(BindingPlace, action, "the track graph is unavailable in this game build. " + WindowGuidance.EnterByHand); return; }
                if (problem == TrackClick.NoPoint) { feedback.Refuse(BindingPlace, action, "the patcher couldn't find the clicked point on the track segment. " + WindowGuidance.EnterByHand); return; }
                if (!EnteredEditValues.FillTrackLocation(binding, at)) { feedback.Refuse(BindingPlace, action, "The track location has an invalid segment ID, end, or distance. " + WindowGuidance.EnterTrackLocation); return; }
                pickedTrackLocation = at;
            } catch (Exception e) { RefuseClickLocation(BindingPlace, action, e); }
        }

        internal void RefuseClickLocation(string place, string action, Exception exception) =>
            feedback.Refuse(place, action, PatcherLog.Reason(exception, useBaseException: true).TrimEnd('.') + ". " + WindowGuidance.EnterByHand);

        internal string EditBlock() => ObjectEditBlock() ?? severalModifications;
        string FooterEditBlock() => EditingBlock()
            ?? (attachment.Session.Blocked != null ? attachment.Session.Blocked + " Open Session details for recovery options." : null)
            ?? (Alive(Selected) ? null : DuplicateState.Gone);
        internal string StarterEditBlock() => StarterBlock() ?? severalModifications;
        string SeveralModifications(TargetIdentity identity) {
            if (attachment == null || identity == null) return null;
            try { return attachment.Session.SeveralModificationsBlock(identity); } catch (InvalidOperationException) { return null; }
        }
        internal string ObjectEditBlock() =>
            attachment == null ? (String.IsNullOrEmpty(editingStatus) ? "Editing is unavailable." : editingStatus)
            : FilePanel.LockReason != null ? FilePanel.LockReason
            : attachment.Session.Blocked != null ? attachment.Session.Blocked + " Open Session details for recovery options."
            : selection?.Pending != null ? "Confirm or cancel the world selection to edit."
            : IsStarter && StarterBlock() is string starterBlock ? starterBlock
            : ObjectOperations.InspectorEditBlock(Editable, Selected)
            ?? (gizmo?.Active == true || PadBinding.Dragging ? "Release the gizmo to apply, or press Escape to cancel."
            : (GameObject)Selected.Handle == null ? "The inspected object no longer exists. Refresh the inventory." : null);
        internal string StarterBlock() => EditingBlock() ?? (Alive(Selected) ? null : DuplicateState.Gone);
        internal string EditingBlock() =>
            attachment == null ? (String.IsNullOrEmpty(editingStatus) ? "Editing is unavailable." : editingStatus)
            : FilePanel.LockReason != null ? FilePanel.LockReason
            : selection?.Pending != null ? "Confirm or cancel the world selection to edit."
            : gizmo?.Active == true || PadBinding.Dragging ? "Release the gizmo to apply, or press Escape to cancel." : null;
        internal static bool Alive(SceneObservation entry) => entry?.Handle is GameObject live && live != null;

        void ResetSnapState() { preparedSnap = null; choosingSnap = false; }
        internal void ClearSnap() { ResetSnapState(); CrossingConnections.ResetPreview(); EndWorldEditAction(); }
        internal void DiscardSnap() {
            if (Requests.Kind == RequestKind.Snap) CancelRequest("you cancelled the snap before the action could run");
            if (choosingSnap) { selection?.Cancel(); selectionProblem = null; }
            selection?.Consume();
            ResetSnapState();
            EndWorldEditAction();
        }
        void ChangePlacementMode(int mode) {
            if (Inspector.PlacementMode == mode) return;
            if (Inspector.PlacementMode == SupportedEdits.SnapMode && (choosingSnap || preparedSnap != null || Requests.Kind == RequestKind.Snap)) DiscardSnap();
            Inspector.PlacementMode = mode;
        }
        internal void BeginSnap(SelectionKind kind) {
            BeginSelection(kind, Selected, trackPurpose: TrackPickPurpose.Snap);
            choosingSnap = selection?.Pending != null;
        }

        internal void ReadPlacement() {
            var current = CurrentPlacement();
            if (current == null) return;
            for (var i = 0; i < 6; i++) placementFields[i] = current[i];
            ReadBinding();
        }
        internal EditDrafts ReadEditDrafts(string[] submitted = null) {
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
        internal void RestoreEditDrafts(EditDrafts? drafts) {
            if (drafts == null) return;
            var sameTarget = Selected != null && ReferenceEquals(drafts.Target.Handle, Selected.Handle) && TargetIdentity.SameObject(drafts.Target.Identity, Selected.Identity);
            feedback.Inspecting(Selected?.Handle, preserve: true);
            foreach (var draft in drafts.Groups) {
                if (sameTarget) Array.Copy(draft.Draft, draft.Fields, draft.Fields.Length);
                else feedback.AddNotice(ModificationPlace, "Cleared unapplied values for " + draft.Label + " (" + String.Join(" / ", draft.Draft) + ").", StatusTone.Plain);
            }
        }
        void ReadNumericPlacement() { EndWorldEditAction(); presentation?.ClearFocus(); ReadPlacement(); }
        void CancelPickedBinding() { ClearPickedTrack(); selection?.Consume(); ReadBinding(); EndWorldEditAction(); }

        internal string[] CurrentPlacement() {
            var values = PlacementValues();
            return values == null ? null : values.Select(ShownNumber.Text).ToArray();
        }
        internal double[] PlacementValues() {
            if (Selected == null || Selected.Position.Count != 3 || Selected.Rotation.Count != 4) return null;
            var angles = new Quaternion((float)Selected.Rotation[0], (float)Selected.Rotation[1], (float)Selected.Rotation[2], (float)Selected.Rotation[3]).eulerAngles;
            var middle = InspectedGroupPiece(Selected)?.Center;
            var position = middle.HasValue
                ? GizmoDrag.AtMiddle(new Placement(Selected.Position.ToArray(), Selected.Rotation.ToArray()), middle.Value).Position
                : Selected.Position;
            return new[] { position[0], position[1], position[2], angles.x, angles.y, angles.z };
        }
        ObjectMarkingGroupPiece ReadGroupPiece(SceneObservation row) => GroupPlacement.Read(row?.Handle as GameObject, row?.Identity, trackPlaced);
        internal ObjectMarkingGroupPiece InspectedGroupPiece(SceneObservation? row) {
            if (!ReferenceEquals(groupPlacementRead, row)) {
                var sameObject = row != null && groupPlacementRead != null && ReferenceEquals(row.Handle, groupPlacementRead.Handle)
                    && TargetIdentity.SameObject(row.Identity, groupPlacementRead.Identity);
                if (!EnteredEditValues.CarriesGroupPiece(sameObject, groupPlacementPiece?.Current != false))
                    groupPlacementPiece = new GroupPlacement.KeptPiece(row?.Handle as GameObject, () => ReadGroupPiece(row));
                groupPlacementRead = row;
            }
            return groupPlacementPiece.Piece;
        }
        // The inspected group's frame and middle change when one of its props loads or unloads its model near the camera.
        // Read the piece again only while no entry depends on the old middle, and show the placement from the new one.
        void FollowGroupModels() {
            if (Selected == null || groupPlacementPiece == null || !ReferenceEquals(groupPlacementRead, Selected) || groupPlacementPiece.Current) return;
            // Check the flags first; reading the shown placement allocates, and a blocked follow repeats every frame.
            bool editing = !ReferenceEquals(numericEditField, null), shown = gizmo != null, guided = Guided.Enabled, pending = Requests.Pending || refreshFrame != 0;
            if (editing || shown || guided || pending) return;
            if (!EnteredEditValues.MayFollowGroupMiddle(placementFields, CurrentPlacement(), editing, shown, guided, pending)) return;
            var row = Selected;
            groupPlacementPiece = new GroupPlacement.KeptPiece(row.Handle as GameObject, () => ReadGroupPiece(row));
            selection?.ForgetGroupPiece(row.Handle);
            var current = CurrentPlacement();
            if (current != null) for (var i = 0; i < 6; i++) placementFields[i] = current[i];
            // The fields take their text only when the panel is built, so rebuild it; else a typed value would start from the old middle.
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
        internal IReadOnlyList<string> CurrentSegments() {
            if (!HoldsConstructionSegments || attachment == null) return Array.Empty<string>();
            try { return attachment.Session.ConstructionSegmentsOf(Selected.Identity)?.Ids ?? (IReadOnlyList<string>)Array.Empty<string>(); } catch { return Array.Empty<string>(); }
        }
        internal string[] CurrentBinding() {
            var at = Selected?.MarkerLocation;
            return at == null ? new[] { "", "a", "" } : new[] { at.Segment ?? "", at.End, ShownNumber.Text(at.Distance) };
        }

        void BeginEdit() { EndWorldEditAction(); presentation?.ClearFocus(); }
        void QueueRun(string place, string action, Action<Func<SceneObservation, InspectedTarget>> run, Action? refused, RequestKind kind) => Queue(place, action, run, refused, kind: kind);

        void SubmitEdit(string place, string action, SessionEdit change, bool consumes, bool guarded, string[]? submitted, string? result, RequestKind kind, Action<bool>? completed) =>
            Edit(place, action, change, consumes, completed, guarded, submitted, result, kind);

        internal void Edit(string place, string action, SessionEdit change, bool consumes = false, Action<bool> completed = null, bool guarded = true, string[] submitted = null, string result = null, RequestKind kind = RequestKind.Other) {
            BeginEdit();
            Queue(place, action, pin => {
                var fixedPlacement = place == PlacementPlace || place == SnapPlace || (place == FollowPlace && action == "Stop following");
                var completion = PadBindingWindow.Completion(IsPad && (fixedPlacement || place == FollowPlace), action, result);
                var target = Selected?.Identity;
                Func<Outcome> guard = guarded && target != null ? () => attachment.Session.GuardOutcome(target) : (Func<Outcome>)null;
                var drafts = ReadEditDrafts(submitted);
                var applied = feedback.Run(place, action, null, inventory, Selected, inspection => change(attachment.Session, inspection), pin, completion.Text, guard, completion.Tone);
                if (applied) {
                    if (consumes) selection?.Consume();
                    OwnChange(); RefreshAfterEdit(drafts, fixedPlacement ? place : null);
                }
                completed?.Invoke(applied);
            }, () => completed?.Invoke(false), kind: kind);
        }

        internal void Queue(string place, string action, Action<Func<SceneObservation, InspectedTarget>> run, Action refused = null, bool retryOnHistoryChange = false, RequestKind kind = RequestKind.Other) {
            CompleteSteppedRefresh();
            void Refuse(string reason) { feedback.Refuse(place, action, reason, RequestQueue.FeedbackKindFor(kind)); refused?.Invoke(); }
            if (Requests.RefuseBusyInput(place, action)) { refused?.Invoke(); return; }
            var blocked = selection?.Pending != null ? "a world selection is pending. Confirm or cancel it first."
                : gizmo?.Active == true || PadBinding.Dragging ? "the gizmo is being dragged. Release it to apply, or press Escape to cancel."
                : attachment == null ? "editing is unavailable" : null;
            if (blocked != null) { Refuse(blocked); return; }
            ResetSnapState();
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
                var passes = queuedPasses; var compared = queuedCompared;
                run(entry => compared ? inventory.PinCompared(entry) : inventory.PinAfterPass(entry, passes, true));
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
        internal T TrackEditTerrain<T>(Func<T> edit) { var revision = TerrainRevision(); try { return edit(); } finally { WaitForEditTerrain(revision); } }
        void ShowEditBusy() { Requests.ShowBusyRefusals(); presentation?.SetEditBusy(Requests.Busy, Requests.WaitingForTerrain, Requests.Pending); }
        internal void CancelRequest(string reason) {
            var snapPending = Requests.Kind == RequestKind.Snap;
            if (!Requests.Cancel(reason)) return;
            if (snapPending) EndWorldEditAction();
            inventory?.CancelFreshnessCheck();
            ShowEditBusy();
            presentation?.RequestRefresh();
        }

        internal void CancelGizmo() { CancelPlacementGizmo(); PadBinding.Cancel(); }
        void CancelPlacementGizmo() { var pending = gizmo; gizmo = null; pending?.Close(); }

        void BeginGizmo(global::UI.Gizmos.TransformGizmoMode mode) {
            if (gizmo == null || !gizmo.Holding) CancelPlacementGizmo();
            Queue(GizmoPlace, "Gizmo", pin => {
                var standing = gizmo;
                if (standing == null || !standing.Holding) { StartGizmo(mode, pin); return; }
                try { standing.Rebind(EditRefusal.Check(() => pin(Selected))); standing.SetMode(mode); }
                catch (Exception e) { CancelPlacementGizmo(); GizmoUnavailable(e); }
            }, retryOnHistoryChange: true, kind: RequestKind.Gizmo);
        }

        void StartGizmo(global::UI.Gizmos.TransformGizmoMode mode, Func<SceneObservation, InspectedTarget> pin) {
            try {
                if (!Editable || selection?.Pending != null || attachment == null) throw new EditRefusal("To use the gizmo, inspect an object you can edit in the Map Editor. Confirm or cancel any pending world selection.");
                var inspection = EditRefusal.Check(() => pin(Selected));
                var root = new GameObject("CrankyAnt Scene Patcher transform gizmo");
                root.transform.SetParent(transform, false);
                gizmo = root.AddComponent<GizmoController>();
                var terrainBeforeGizmo = TerrainRevision();
                EditDrafts drafts = null;
                gizmo.Initialize(engine, capabilities, attachment, Selected.Identity, inspection, mode, trackPlaced, () => Requests.Busy, () => {
                    terrainBeforeGizmo = TerrainRevision(); drafts = ReadEditDrafts();
                }, (outcome, message) => {
                    gizmo = null; gizmoEnded = Time.frameCount; gizmoArmKey = null;
                    if (outcome?.Applied == true && !outcome.Unchanged) CrossingConnections.ResetPreview();
                    feedback.Report(GizmoPlace, message ?? EditFeedback.GizmoResult(outcome, IsPad), FeedbackKind.Gizmo);
                    OwnChange(); RefreshAfterEdit(drafts, outcome?.Applied == true && !outcome.Unchanged ? GizmoPlace : null);
                    WaitForEditTerrain(terrainBeforeGizmo);
                    attachment?.RefreshChrome();
                });
            } catch (Exception e) { gizmo = null; GizmoUnavailable(e); }
        }

        internal void GizmoUnavailable(Exception e) {
            var reason = e is EditRefusal ? e.Message : PatcherLog.Reason(e, useBaseException: true);
            if (!(e is EditRefusal)) attachment?.Fault.Fail(EditingFailure.GizmoUnavailable, reason, Selected?.Identity.Path);
            feedback.Report(GizmoPlace, "Gizmo unavailable: " + reason, StatusTone.Bad, FeedbackKind.Gizmo, Refusal.CodeOf(e));
        }

        void LogGroupVerdicts() {
            if (loggedVerdicts == loadId) return;
            loggedVerdicts = loadId;
            if (!PatcherLog.DebugEnabled) return;
            var entries = inventory?.Entries;
            try { foreach (var line in SceneObjectChecks.Summary(NativeSceneObjects.Report((scene, path) => OutlinerGrouping.IsDissolvedPath(entries, scene, path)))) PatcherLog.Debug(LoadAttempt.Label + ": " + line); }
            catch (Exception e) { PatcherLog.Debug(LoadAttempt.Label + ": The patcher couldn't report the scene object checks: " + PatcherLog.Reason(e, useBaseException: true)); }
        }

        internal void BeginInspectRefresh(bool preserveFeedback = false, Action after = null, bool initial = false) {
            if (!preserveFeedback) feedback.Refreshed();
            ClearSnap();
            if (inventory == null) { AddMapEditorDiagnostic("Inspection is unavailable"); return; }
            NativeSceneObjects.Invalidate();
            Families.Crossings.CrossingDetectionTrack.Invalidate();
            afterSteppedRefresh = after;
            initialSteppedRefresh = initial;
            inventory.BeginSteppedRefresh();
        }

        void StepRefresh(double budget) {
            if (inventory == null || !inventory.RefreshInProgress) return;
            try {
                inventoryCheckClock.Restart();
                if (!inventory.AdvanceRefresh(() => inventoryCheckClock.Elapsed.TotalMilliseconds < budget)) return;
                var after = afterSteppedRefresh; afterSteppedRefresh = null; initialSteppedRefresh = false;
                FinishInspectPostSteps();
                after?.Invoke();
                presentation?.RequestRefresh();
            } catch (Exception e) {
                afterSteppedRefresh = null; initialSteppedRefresh = false;
                AddMapEditorDiagnostic(PatcherLog.Reason(e, useBaseException: true));
                presentation?.RequestRefresh();
            }
        }

        void CompleteSteppedRefresh() {
            if (inventory == null || !inventory.RefreshInProgress) return;
            try {
                inventory.FinishSteppedRefresh();
                var after = afterSteppedRefresh; afterSteppedRefresh = null; initialSteppedRefresh = false;
                FinishInspectPostSteps();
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

        void FinishInspectPostSteps() {
            feedback.InventoryCurrent();
            LogGroupVerdicts();
            comparedKey = idleKey = ChangeStamp(); comparedAt = Time.unscaledTime;
            urgentCheck = false; nextInventoryCheck = Time.unscaledTime + 5f;
            var inspectedBefore = Selected != null;
            if (Selected != null) Selected = InventoryPresentationState.CurrentSelection(inventory, Selected);
            definitions.Read(ModScenePatchFiles.Discover());
            var activeSession = attachment?.Session is { Blocked: null } s ? s : null;
            scenePatchFileInspection = definitions.SessionDetails(inventory, activeSession?.ModId, activeSession?.ScenePatchFileText);
            if (NativeSceneObjects.StartersError != null) AddMapEditorDiagnostic(StarterPlacements.Unreadable(NativeSceneObjects.StartersError));
            status = InventoryPresentationState.InventoryRead(inspectedBefore && Selected == null);
        }

        internal void Inspect(bool preserveFeedback = false) {
            CancelSteppedRefresh();
            if (!preserveFeedback) feedback.Refreshed();
            ClearSnap();
            try {
                if (inventory == null) throw new InvalidOperationException("Inspection is unavailable");
                inventory.Refresh();
                FinishInspectPostSteps();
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

        internal void Focus(SceneObservation entry) {
            try {
                if (!(entry.Handle is GameObject target) || target == null) throw new InvalidOperationException("The inspected object no longer exists. " + WindowGuidance.ClickRefreshAndInspect);
                // Focus on the middle of what the frame shows; a pivot can lie hundreds of metres from it.
                var map = (entry.Family == StarterPlacements.Family ? null : selection?.FrameMiddle(entry)) ?? NativeInventory.MapPosition(target.transform);
                var point = FocusTarget.Point(entry.Family, new double[] { map.x, map.y, map.z }, TrackPoints(entry), out var refusal);
                if (point == null) throw new InvalidOperationException(refusal);
                JumpTo(new Vector3((float)point[0], (float)point[1], (float)point[2]));
            } catch (Exception e) { feedback.Report("Focus", "Focus refused: " + PatcherLog.Reason(e, useBaseException: true), StatusTone.Bad); }
        }

        internal double[][] TrackPoints(SceneObservation entry) {
            if (trackPoses == null || !(entry?.Handle is GameObject target) || target == null) return null;
            if (entry.Family != StarterPlacements.Family) return null;
            var point = trackPoses.MarkerPoint(target);
            return point == null ? Array.Empty<double[]>() : new[] { point };
        }

        internal IReadOnlyList<double[]> InspectedCut() {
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

        internal string CurrentWreck() {
            var effective = attachment?.Session.StarterWreck(Selected.Identity);
            if (effective == null) throw new InvalidOperationException(StarterPlacements.WreckReason(NativeSceneObjects.StartersError, Selected.SetupReaders.ToArray()) ?? "The patcher couldn't read the wreck setting.");
            return effective.Value ? "Yes" : "No";
        }

        internal double[] InspectedTrackPoint() {
            if (Selected == null || Selected.Family != StarterPlacements.Family) return null;
            if (trackPointFrame != Time.frameCount || !ReferenceEquals(trackPointOf, Selected.Handle)) {
                trackPointFrame = Time.frameCount; trackPointOf = Selected.Handle;
                trackPoint = null;
                if (trackPoses == null) trackPointMissing = "The track graph is unavailable in this game build.";
                else if (!(Selected.Handle is GameObject target) || target == null) trackPointMissing = "The inspected object no longer exists. " + WindowGuidance.ClickRefreshAndInspect;
                else {
                    try { trackPoint = TrackPoints(Selected)?.FirstOrDefault(); } catch { trackPoint = null; }
                    trackPointMissing = trackPoint == null ? StarterPlacements.NoTrackPoint : null;
                }
            }
            return trackPoint;
        }

        internal string FocusUnavailable() {
            if (Selected == null || Selected.Family != StarterPlacements.Family) return null;
            return InspectedTrackPoint() == null ? trackPointMissing : null;
        }

        internal static void JumpTo(Vector3 position) {
            var selector = CameraSelector.shared ?? throw new InvalidOperationException("Native camera unavailable");
            selector.JumpToPoint(position, Quaternion.identity, CameraSelector.CameraIdentifier.Strategy);
        }
    }
}
