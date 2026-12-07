// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.UI.Window;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // The order in which the parts of the session run in one frame. The order matters: a step reads what the steps
    // before it left behind, such as the edit that ran, the Map Editor that opened or the click that was taken.
    internal sealed class SessionFrame {
        readonly PatcherBehaviour host;

        internal SessionFrame(PatcherBehaviour host) {
            this.host = host;
        }

        internal void Run() {
            host.Reports.FlushRows();
            ClickedTooltips.Tick();
            if (!host.Initialized || host.World.Engine == null) return;
            WorldActivity.Tick();
            WorldActivity.ReportCulling();
            host.FileVersion.ObserveFocus(Application.isFocused);
            ChangeScene();
            FollowMapEditor();
            var open = host.Window.Open;
            host.Window.ShowEntryStatus(open);
            if (!open) host.PlacementGizmo.Cancel();
            host.Input.SyncRegions();
            host.Duplicate.Tick(open);
            host.Choice.TakeClick(open);
            WatchScene(open);
            ShowWindow(open);
        }

        // Runs the waiting edit and reads again what edits, Undo and Redo changed.
        void ChangeScene() {
            host.Edits.RunPending();
            host.AfterEdit.Tick();
            host.GroupPiece.FollowModels();
            host.Replay.Tick();
            host.Refresh.Tick();
            host.Escape.Tick();
        }

        void FollowMapEditor() {
            host.Editor.Follow();
            host.FileVersion.Tick();
            MapEditorReload.Poll(host.Editor.Attachment);
            host.Definitions.ShowWhenOutdated();
            host.Editor.ReadReloadRequirement();
        }

        // Keeps up with what changes in the scene outside the window's own edits.
        void WatchScene(bool open) {
            host.Scan.Tick(open);
            host.TrackFollowing.Tick();
            host.Input.ClearSurfaceOnChange();
            host.Terrain.Poll();
        }

        void ShowWindow(bool open) {
            var presentation = host.Window.Presentation;
            if (presentation == null) return;
            if (open) ShowOpenWindow(presentation);
            presentation.Tick();
            host.Input.SyncRegions();
        }

        void ShowOpenWindow(NativePresentation presentation) {
            var inspector = host.Inspector;
            var guided = host.Guided;
            host.CrossingConnections.CheckEditorContext();
            host.Recovery.Track();
            var windowChanged = host.Snapshot.Changed();
            host.Feedback.Inspecting(host.Selected?.Handle);
            host.Marks.Update();
            host.PlacementGizmo.Arm();
            host.PadBinding.Arm();
            inspector.PlacementTab.Gizmo.ShowLivePlacement();
            inspector.Messages.ShowLiveDrag();
            host.Choice.LogProblem();
            host.Feedback.View(guided.Enabled ? guided.FeedbackView() : inspector.FeedbackView());
            var shownHelp = inspector.HelpRegionOf(inspector.ActiveTab);
            if (CommandBand.ClosesHelp(presentation.Help.Region, shownHelp, ScenePatcherUi.TabHelpRegions)) presentation.Help.Close();
            var outliner = host.Outliner;
            var inventoryChanged = host.InventoryPresentation.Observe(
                host.Scan.Inventory, host.Selected, outliner.SearchText, outliner.Filter, host.Editor.ChangeStamp());
            if (windowChanged || inventoryChanged) presentation.RequestRefresh();
            inspector.BuildDeferredRows();
        }
    }
}
