// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Session {
    // Runs the actions of the window that change the scene. An action waits in the queue until the inventory is
    // known to describe the scene, so it never works on a stale row. Then it runs, and the scene is read again.
    internal sealed class EditQueue {
        // The inventory and the Map Editor history as they were when the waiting action was queued.
        struct SceneCheck {
            internal string ChangeStamp;
            internal int Passes;
            internal bool Compared;
        }

        readonly PatcherBehaviour host;
        SceneCheck queued;

        internal EditQueue(PatcherBehaviour host) {
            this.host = host;
        }

        // True while a queued action runs.
        internal bool Running { get; private set; }

        RequestQueue Requests => host.Requests;

        PatchEditingSession Session() => host.Editor.Attachment.Session;

        // Queues an edit of the inspected object. change makes the edit in the session; completed hears whether it
        // was applied. consumes ends the world choice the edit used; submitted are the fields the edit applies, so
        // they don't count as values the player still has to apply.
        internal void Edit(
            string place, string action, Func<PatchEditingSession, InspectedTarget, Outcome> change, bool consumes = false,
            Action<bool> completed = null, bool guarded = true, string[] submitted = null, string result = null) {
            host.WorldEdit.End();
            host.Window.Presentation?.ClearFocus();
            Queue(place, action, pin => {
                var stopsFollowing = place == FeedbackPlace.Follow && action == "Stop following";
                var fixedPlacement = place == FeedbackPlace.Placement || place == FeedbackPlace.Snap || stopsFollowing;
                var placesPad = host.Inspected.IsPad && (fixedPlacement || place == FeedbackPlace.Follow);
                var padResult = placesPad ? CommandBand.PadPlacement(action) : null;
                var target = host.Inspected.Row?.Identity;
                var guard = guarded && target != null ? () => Session().GuardOutcome(target) : (Func<Outcome>)null;
                var drafts = host.Fields.ReadDrafts(submitted);
                var applied = host.Feedback.Run(
                    place, action, null, host.Scan.Inventory, host.Inspected.Row, inspection => change(Session(), inspection), pin,
                    padResult ?? result, guard);
                if (applied) {
                    if (consumes) host.Input.Selection?.Consume();
                    host.Scan.OwnChange();
                    host.EditRefresh.Schedule(drafts, fixedPlacement ? place : null);
                }
                completed?.Invoke(applied);
            }, () => completed?.Invoke(false));
        }

        // Queues an action on the inspected object. run gets the function that pins a row for the edit; refused
        // runs when the action is turned down before or while it waits.
        internal void Queue(
            string place, string action, Action<Func<SceneObservation, InspectedTarget>> run, Action refused = null,
            bool retryOnHistoryChange = false) {
            host.InventoryRefresh.CompleteStepped();

            void Refuse(string reason) {
                host.Feedback.Refuse(place, action, reason);
                refused?.Invoke();
            }

            if (Requests.RefuseBusyInput(place, action)) {
                refused?.Invoke();
                return;
            }
            var blocked = QueueBlock();
            if (blocked != null) {
                Refuse(blocked);
                return;
            }
            host.Snapping.Reset();
            if (CommandBand.ClearsConnectionsPreviewOnQueue(place)) host.CrossingConnections.ResetPreview();
            var inspectedNow = host.Inspected.Row;
            var compared = host.Scan.Compared();
            if (!compared) host.Scan.Inventory?.CancelFreshnessCheck();
            var check = new SceneCheck {
                Compared = compared,
                Passes = host.Scan.Inventory == null ? 0 : host.Scan.Inventory.CompletedPasses,
                ChangeStamp = host.Editor.ChangeStamp(),
            };
            queued = check;
            Requests.Enqueue(place, action, () => {
                var inventory = host.Scan.Inventory;
                if (!ReferenceEquals(inspectedNow, host.Inspected.Row)) {
                    Refuse("you inspected another object before the action could run");
                    return;
                }
                if (host.Editor.ChangeStamp() != check.ChangeStamp) {
                    inventory?.CancelFreshnessCheck();
                    if (retryOnHistoryChange) return;
                    Refuse($"the Map Editor's history changed during the scene check. {WindowGuidance.SelectActionAgain}");
                    return;
                }
                if (inventory == null) {
                    Refuse("Inspection is unavailable");
                    return;
                }
                run(entry => check.Compared ? inventory.PinCompared(entry) : inventory.PinAfterPass(entry, check.Passes, true));
            });
            ShowBusy();
        }

        string QueueBlock() {
            if (host.Input.Selection?.Pending != null) return "a world selection is pending. Confirm or cancel it first.";
            if (host.PlacementGizmo.Dragging) return "the gizmo is being dragged. Release it to apply, or press Escape to cancel.";
            return host.Editor.Attachment == null ? "editing is unavailable" : null;
        }

        // Runs the waiting action once the scene check allows it.
        internal void RunPending() {
            if (Requests.Pending && !host.Window.Open) CancelRequest("the panel was closed before the request ran");
            if (!Requests.Pending || !SceneChecked()) return;
            Running = true;
            try {
                host.Terrain.TrackEdit(Requests.Run);
            } finally {
                Running = false;
            }
            host.Window.RequestRefresh();
        }

        // True when the action can run: the inventory was compared with the scene since the action was queued, or
        // the action is going to refuse because the scene or the history changed.
        bool SceneChecked() {
            var inventory = host.Scan.Inventory;
            var historyChanged = queued.ChangeStamp != host.Editor.ChangeStamp();
            if (historyChanged || inventory == null || inventory.IsStale || queued.Compared) return true;
            if (inventory.CompletedPasses > queued.Passes) return true;
            host.Scan.Step(InventoryScan.EditCheckBudgetMs);
            return inventory.IsStale || inventory.CompletedPasses > queued.Passes;
        }

        internal void CancelRequest(string reason) {
            var snapPending = Requests.Place == FeedbackPlace.Snap;
            if (!Requests.Cancel(reason)) return;
            if (snapPending) host.WorldEdit.End();
            host.Scan.Inventory?.CancelFreshnessCheck();
            ShowBusy();
            host.Window.RequestRefresh();
        }

        // Shows in the window whether an action waits, runs or waits for terrain.
        internal void ShowBusy() {
            Requests.ShowBusyRefusals();
            host.Window.Presentation?.Busy.Set(Requests.Busy, Requests.WaitingForTerrain, Requests.Pending);
        }
    }
}
