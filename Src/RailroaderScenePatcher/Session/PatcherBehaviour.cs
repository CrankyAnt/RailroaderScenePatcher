// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.UI.Outliner;
using RailroaderScenePatcher.UI.Panels;
using RailroaderScenePatcher.UI.Window;
using RailroaderScenePatcher.World;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // The patcher's state for one loaded world, as a Unity component: Unity runs its frames and the patcher's
    // lifecycle tells it when the world loads, loads again and unloads. This class creates the parts that do the
    // work and runs them in order every frame; each part owns the state of its subject and reaches the other parts
    // through this class.
    // Development tools find this component and its parts by name (Tools/NativeObservation, Tools/PerformanceProbe).
    public sealed class PatcherBehaviour : MonoBehaviour {
        internal const string Version = "0.5.0";

        SceneObservation selected;
        bool released;

        internal bool Initialized { get; private set; }

        // The inspected object; null when nothing is inspected.
        internal SceneObservation Selected {
            get => selected;
            set {
                selected = value;
                Input.Selection?.Inspect(value);
            }
        }

        // What an action in the window tells the player, and the queue that runs one action at a time.
        internal EditFeedback Feedback { get; } = FeedbackPlace.NewFeedback();
        internal RequestQueue Requests { get; private set; }
        internal InventoryPresentationState InventoryPresentation { get; } = new InventoryPresentationState();
        internal InspectedOutput InspectedOutput { get; } = new InspectedOutput();

        // The world and its scene patch files.
        internal PatcherReports Reports { get; private set; }
        internal WorldRuntime World { get; private set; }
        internal ScenePatchFileLoads Loads { get; private set; }
        internal TerrainOutputs Terrain { get; private set; }

        // The Map Editor, the edited file and the window.
        internal EditorLink Editor { get; private set; }
        internal FileVersionWatch FileVersion { get; private set; }
        internal DefinitionWatch Definitions { get; private set; }
        internal WindowHost Window { get; private set; }
        internal WindowSnapshot Snapshot { get; private set; }
        internal EscapeHandling Escape { get; private set; }

        // The inventory of the scene.
        internal InventoryScan Scan { get; private set; }
        internal InventoryRefresh Refresh { get; private set; }

        // Edits and what follows them.
        internal EditQueue Edits { get; private set; }
        internal EditRefresh AfterEdit { get; private set; }
        internal HistoryReplay Replay { get; private set; }
        internal TrackFollowing TrackFollowing { get; private set; }
        internal EditBlocks Blocks { get; private set; }

        // The inspected object.
        internal Inspection Inspection { get; private set; }
        internal InspectedKind Kind { get; private set; }
        internal EditFields Fields { get; private set; }
        internal GroupPieceRead GroupPiece { get; private set; }
        internal InspectedTerrain InspectedTerrain { get; private set; }
        internal StarterReadouts Starter { get; private set; }
        internal CameraFocus Camera { get; private set; }

        // The world as the window marks and picks it.
        internal WorldInput Input { get; private set; }
        internal WorldEditAction WorldEdit { get; private set; }
        internal WorldChoice Choice { get; private set; }
        internal PickedBinding Picked { get; private set; }
        internal InspectionMarks Marks { get; private set; }
        internal WorldOverlayDrawing Overlay { get; private set; }
        internal SnapFlow Snapping { get; private set; }
        internal PlacementGizmo PlacementGizmo { get; private set; }

        // What the window draws.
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

        void Awake() => EnsureParts();

        void EnsureParts() {
            // The part that is created last tells that all of them exist.
            if (PadBinding != null) return;
            Requests = new RequestQueue(Feedback);
            Reports = new PatcherReports(this);
            World = new WorldRuntime(this);
            Loads = new ScenePatchFileLoads(this);
            Terrain = new TerrainOutputs(this);
            Editor = new EditorLink(this);
            FileVersion = new FileVersionWatch(this);
            Definitions = new DefinitionWatch(this);
            Window = new WindowHost(this);
            Snapshot = new WindowSnapshot(this);
            Escape = new EscapeHandling(this);
            Scan = new InventoryScan(this);
            Refresh = new InventoryRefresh(this);
            Edits = new EditQueue(this);
            AfterEdit = new EditRefresh(this);
            Replay = new HistoryReplay(this);
            TrackFollowing = new TrackFollowing(this);
            Blocks = new EditBlocks(this);
            Inspection = new Inspection(this);
            Kind = new InspectedKind(this);
            Fields = new EditFields(this);
            GroupPiece = new GroupPieceRead(this);
            InspectedTerrain = new InspectedTerrain(this);
            Starter = new StarterReadouts(this);
            Camera = new CameraFocus(this);
            Input = new WorldInput(this);
            WorldEdit = new WorldEditAction(this);
            Choice = new WorldChoice(this);
            Picked = new PickedBinding(this);
            Marks = new InspectionMarks(this);
            Overlay = new WorldOverlayDrawing(this);
            Snapping = new SnapFlow(this);
            PlacementGizmo = new PlacementGizmo(this);
            Ui = new ScenePatcherUi(this);
            Outliner = new OutlinerPanel(this, Ui);
            Inspector = new InspectorLayout(this, Ui);
            CompactRail = new CompactRailView(this, Ui, Inspector);
            FilePanel = new FilePanel(this, Ui);
            EmptyFileCleanup = new EmptyFileCleanupPanel(this, Ui);
            Recovery = new ScenePatchFileRecoveryPanel(this, Ui);
            Duplicate = new DuplicatePanel(this, Ui);
            Guided = new GuidedTaskPanel(this, Ui);
            CrossingConnections = new CrossingConnectionsPanel(this, Ui);
            MarkerIds = new ReplacementMarkerIdPanel(this, Ui);
            PadBinding = new PadBindingController(this);
        }

        // The order matters: a step reads what the steps before it left behind, such as the edit that ran, the Map
        // Editor that opened or the click that was taken.
        void Update() {
            Reports.FlushRows();
            ClickedTooltips.Tick();
            if (!Initialized || World.Engine == null) return;
            WorldActivity.Tick();
            WorldActivity.ReportCulling();
            FileVersion.ObserveFocus(Application.isFocused);
            ChangeScene();
            FollowMapEditor();
            var open = Window.Open;
            Window.ShowEntryStatus(open);
            if (!open) PlacementGizmo.Cancel();
            Input.SyncRegions();
            Duplicate.Tick(open);
            Choice.TakeClick(open);
            WatchScene(open);
            ShowWindow(open);
        }

        // Runs the waiting edit and reads again what edits, Undo and Redo changed.
        void ChangeScene() {
            Edits.RunPending();
            AfterEdit.Tick();
            GroupPiece.FollowModels();
            Replay.Tick();
            Refresh.Tick();
            Escape.Tick();
        }

        void FollowMapEditor() {
            Editor.Follow();
            FileVersion.Tick();
            MapEditorReload.Poll(Editor.Attachment);
            Definitions.ShowWhenOutdated();
            Editor.ReadReloadRequirement();
        }

        // Keeps up with what changes in the scene outside the window's own edits.
        void WatchScene(bool open) {
            Scan.Tick(open);
            TrackFollowing.Tick();
            Input.ClearSurfaceOnChange();
            Terrain.Poll();
        }

        void ShowWindow(bool open) {
            var presentation = Window.Presentation;
            if (presentation == null) return;
            if (open) ShowOpenWindow(presentation);
            presentation.Tick();
            Input.SyncRegions();
        }

        void ShowOpenWindow(NativePresentation presentation) {
            CrossingConnections.CheckEditorContext();
            Recovery.Track();
            var windowChanged = Snapshot.Changed();
            Feedback.Inspecting(Selected?.Handle);
            Marks.Update();
            PlacementGizmo.Arm();
            PadBinding.Arm();
            Inspector.PlacementTab.Gizmo.ShowLivePlacement();
            Inspector.Messages.ShowLiveDrag();
            Choice.LogProblem();
            Feedback.View(Guided.Enabled ? Guided.FeedbackView() : Inspector.FeedbackView());
            var shownHelp = Inspector.HelpRegionOf(Inspector.ActiveTab);
            if (CommandBand.ClosesHelp(presentation.Help.Region, shownHelp, ScenePatcherUi.TabHelpRegions)) presentation.Help.Close();
            var inventoryChanged = InventoryPresentation.Observe(
                Scan.Inventory, Selected, Outliner.SearchText, Outliner.Filter, Editor.ChangeStamp());
            if (windowChanged || inventoryChanged) presentation.RequestRefresh();
            Inspector.BuildDeferredRows();
        }

        void LateUpdate() {
            if (World.Capabilities != null) CrossingMastBells.Update();
            Window.Presentation?.TooltipPause.Tick();
        }

        void OnApplicationFocus(bool focused) => FileVersion.FocusChanged(focused);

        void OnDestroy() => Release();

        // Before the world finishes loading: what the game's early checks need.
        internal void PrepareRuntime() {
            EnsureParts();
            World.Prepare();
        }

        internal string BeforeMarkerCheck(Track.TrackMarker marker) {
            PrepareRuntime();
            return Loads.BeforeMarkerCheck(marker);
        }

        internal int BeforeNewGameStart() {
            PrepareRuntime();
            return Loads.BeforeNewGameStart();
        }

        // The first load of the world that this component is for.
        internal void Initialize() {
            EnsureParts();
            Outliner.LoadStoredWidth();
            Initialized = true;
            Editor.DescribeFeedbackForLog();
            try {
                World.Prepare();
                if (World.InMapEditor) {
                    Scan.Create();
                    Input.SetUp();
                    Overlay.SetUp();
                }
                World.RegisterWorldCapabilities();
                Loads.Apply();
            } catch (Exception e) {
                Reports.Status = $"The patcher couldn't prepare to change scene objects: {PatcherLog.Reason(e, useBaseException: true)}";
                Reports.Report("capability", $"{Reports.Status}. {PatcherLog.ReportToAuthor}");
            }
        }

        // A later load of the same world.
        internal void ApplyScenePatchFiles() => Loads.Apply();

        internal void ReportWorld(string message) => Reports.Report("world", message);

        // The same world starts loading again: what the patcher changed stays, everything about the previous load goes.
        internal void BeginAttempt() {
            if (World.Engine == null) return;
            EndAttempt();
            Loads.StartNewLoad();
            var reentry = World.Reenter();
            Reports.StartNewLoad();
            Recovery.ClearEditedDiagnostics();
            Scan.StartNewLoad();
            Selected = null;
            Choice.ClearProblem();
            Definitions.StartNewLoad();
            Refresh.FillAgain();
            AfterEdit.StartNewLoad();
            InspectedTerrain.Forget();
            Outliner.ForgetSelection();
            CrossingConnections.CloseForm();
            Feedback.Clear();
            Reports.Status = "Checking scene patches against the map that's already loaded";
            var failures = reentry.Failures;
            PatcherLog.Debug(
                $"Reconciled scene patch targets for the retained world: {reentry.Retained} retained, "
                + $"{reentry.Released} released, {failures.Count} cleanup failures.");
            foreach (var failure in failures) {
                var problem = $"The patcher couldn't undo its changes from the previous load of this map: {failure}.";
                Reports.Report($"reentry/{failure}", $"{problem} Reload the map to retry cleanup. {PatcherLog.ReportToAuthor}");
            }
        }

        // The world unloads: everything that waits for the player or the scene ends.
        internal void EndAttempt() {
            Window.Dispose();
            Editor.ForgetMapEditor();
            Snapshot.Forget();
            Editor.Detach();
            Input.Selection?.Cancel();
            Requests.Cancel("you left the Map Editor before the request ran");
            AfterEdit.Cancel();
            Replay.Cancel();
            Refresh.CancelStepped();
            Scan.Inventory?.CancelFreshnessCheck();
            Escape.Release();
            Reports.AbandonRows();
        }

        internal void Release() {
            if (released) return;
            released = true;
            Overlay.Release();
            Window.Dispose();
            Editor.ForgetMapEditor();
            Editor.Detach();
            Input.Release();
            World.Release();
            Scan.Release();
            Selected = null;
            Reports.ReleaseRows();
        }
    }
}
