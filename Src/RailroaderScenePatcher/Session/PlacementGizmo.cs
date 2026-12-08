// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Runtime.CompilerServices;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.UI.Window;
using RailroaderScenePatcher.World;
using UnityEngine;
using GizmoMode = UI.Gizmos.TransformGizmoMode;

namespace RailroaderScenePatcher.Session {
    // The gizmo that moves or turns the inspected object in the world. It shows by itself while the Placement tab
    // is in gizmo mode on an object that can be edited. After each change of the scene it is bound again to the
    // object as the scene check found it.
    internal sealed class PlacementGizmo {
        const int NeverEnded = -10;

        readonly PatcherBehaviour host;
        int endedFrame = NeverEnded;
        // The inspected object and scene state the gizmo was last armed for; null when it has to be armed again.
        string armKey;
        object armedHandle;

        internal PlacementGizmo(PatcherBehaviour host) {
            this.host = host;
        }

        // Null while no gizmo shows.
        internal GizmoController Controller { get; private set; }
        // True while the player drags this gizmo or the gizmo of a crossing pad's binding.
        internal bool Dragging => Controller?.Active == true || host.PadBinding.Dragging;
        // True in the frame a drag ended and the frame after it.
        internal bool EndedRecently => Time.frameCount <= endedFrame + 1;

        internal void MarkEnded() => endedFrame = Time.frameCount;

        // Removes this gizmo and the gizmo of a crossing pad's binding.
        internal void Cancel() {
            Close();
            host.PadBinding.Cancel();
        }

        void Close() {
            var shown = Controller;
            Controller = null;
            shown?.Close();
        }

        // Shows, rebinds or removes the gizmo as the window's state asks.
        internal void Arm() {
            if (Controller != null && Controller.Closed) Controller = null;
            if (!Wanted()) {
                if (Controller != null && !Controller.Active) Close();
                armKey = null;
                return;
            }
            var selected = host.Inspected.Row;
            var inventory = host.Scan.Inventory;
            var key = $"{RuntimeHelpers.GetHashCode(selected)}|{host.Editor.ChangeStamp()}|{inventory?.IsStale}";
            if (Controller == null) {
                if (key == armKey) return;
            } else {
                if (Controller.Active) return;
                if (key == armKey) {
                    if (Controller.Holding && !host.Requests.Pending) Close();
                    return;
                }
                if (ReferenceEquals(armedHandle, selected.Handle)) {
                    Controller.Hold();
                } else {
                    Close();
                }
            }
            var sceneBusy = host.Requests.Busy || host.EditRefresh.Pending || host.Replay.Pending
                || inventory?.RefreshInProgress == true;
            if (sceneBusy) return;
            armKey = key;
            armedHandle = selected.Handle;
            Begin(host.Inspector.PlacementTab.Gizmo.Tool);
        }

        bool Wanted() {
            var selected = host.Inspected.Row;
            var inspector = host.Inspector;
            if (host.Guided.Enabled || selected == null) return false;
            var gizmoMode = inspector.ActiveTab == ScenePatcherUi.PlacementTab && inspector.PlacementTab.Mode == CommandBand.GizmoMode;
            if (!gizmoMode || host.Inspected.IsPad || host.Input.Selection?.Pending != null) return false;
            return host.Inspected.Editable && host.Editor.Attachment != null && (GameObject)selected.Handle != null;
        }

        // Queues the scene check that a new gizmo, or the rebind of a standing one, needs.
        void Begin(GizmoMode mode) {
            if (Controller == null || !Controller.Holding) Close();
            host.Edits.Queue(FeedbackPlace.Gizmo, "Gizmo", pin => {
                var standing = Controller;
                if (standing == null || !standing.Holding) {
                    Start(mode, pin);
                    return;
                }
                try {
                    standing.Rebind(EditRefusal.Check(() => pin(host.Inspected.Row)));
                    standing.SetMode(mode);
                } catch (Exception e) {
                    Close();
                    Unavailable(e);
                }
            }, retryOnHistoryChange: true);
        }

        void Start(GizmoMode mode, Func<SceneObservation, InspectedTarget> pin) {
            try {
                var attachment = host.Editor.Attachment;
                if (!host.Inspected.Editable || host.Input.Selection?.Pending != null || attachment == null) {
                    throw new EditRefusal(
                        "To use the gizmo, inspect an object you can edit in the Map Editor. "
                        + "Confirm or cancel any pending world selection.");
                }
                var inspection = EditRefusal.Check(() => pin(host.Inspected.Row));
                var root = new GameObject("CrankyAnt Scene Patcher transform gizmo");
                root.transform.SetParent(host.transform, false);
                Controller = root.AddComponent<GizmoController>();
                var terrainBefore = host.Terrain.Revision();
                EditDrafts drafts = null;
                var world = host.World;
                Controller.Initialize(
                    world.Engine, world.Capabilities, attachment, host.Inspected.Row.Identity, inspection, mode, world.TrackPlaced,
                    () => host.Requests.Busy,
                    () => {
                        terrainBefore = host.Terrain.Revision();
                        drafts = host.Fields.ReadDrafts();
                    },
                    (outcome, message) => DragEnded(outcome, message, drafts, terrainBefore));
            } catch (Exception e) {
                Controller = null;
                Unavailable(e);
            }
        }

        void DragEnded(Outcome outcome, string message, EditDrafts drafts, TerrainRevision terrainBefore) {
            Controller = null;
            endedFrame = Time.frameCount;
            armKey = null;
            var moved = outcome?.Applied == true && !outcome.Unchanged;
            if (moved) host.CrossingConnections.ResetPreview();
            host.Feedback.Report(FeedbackPlace.Gizmo, message ?? ResultOf(outcome));
            host.Scan.OwnChange();
            host.EditRefresh.Schedule(drafts, moved ? FeedbackPlace.Gizmo : null);
            host.Terrain.WaitSince(terrainBefore);
            host.Editor.Attachment?.RefreshChrome();
        }

        string ResultOf(Outcome outcome) {
            if (outcome?.Applied != true) return $"Gizmo placement refused: {outcome?.Error}";
            if (outcome.Unchanged) return "Placement unchanged.";
            return host.Inspected.IsPad ? CommandBand.PadPlacement("Gizmo placement") : "Placement completed.";
        }

        // An edit refusal is the player's to solve; anything else is a fault of the editing session.
        internal void Unavailable(Exception e) {
            var refused = e is EditRefusal;
            var reason = refused ? e.Message : PatcherLog.Reason(e, useBaseException: true);
            if (!refused) {
                host.Editor.Attachment?.Fault.Fail(EditingFailure.GizmoUnavailable, reason, host.Inspected.Row?.Identity.Path);
            }
            host.Feedback.Report(FeedbackPlace.Gizmo, $"Gizmo unavailable: {reason}");
        }
    }
}
