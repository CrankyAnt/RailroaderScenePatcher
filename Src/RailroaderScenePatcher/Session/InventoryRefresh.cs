// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Families;

namespace RailroaderScenePatcher.Session {
    // Scans the whole scene into the inventory: at once, or in steps spread over frames while the window stays
    // usable. After a scan the selection moves to the new row of the inspected object.
    internal sealed class InventoryRefresh {
        const string Unavailable = "Inspection is unavailable";

        readonly PatcherBehaviour host;
        readonly Stopwatch stepClock = new Stopwatch();
        // What a stepped scan runs when it completes.
        Action afterStepped;
        // The scan that fills the inventory the first time the window opens. When it is cancelled, it starts again.
        bool filled;
        bool fillingInSteps;
        string verdictsLoggedFor;

        internal InventoryRefresh(PatcherBehaviour host) {
            this.host = host;
        }

        SceneInventory Inventory => host.Scan.Inventory;

        internal void FillAgain() => filled = false;

        // Scans the scene at once.
        internal void Inspect(bool preserveFeedback = false) {
            CancelStepped();
            if (!preserveFeedback) host.Feedback.Refreshed();
            host.Snapping.Clear();
            if (Inventory == null) {
                host.Reports.AddMapEditorDiagnostic(Unavailable);
                return;
            }
            try {
                Inventory.Refresh();
                FinishScan();
            } catch (Exception e) {
                host.Reports.AddMapEditorDiagnostic(PatcherLog.Reason(e, useBaseException: true));
            }
        }

        // Starts a scan in steps.
        internal void Begin() => Begin(after: null, filling: false);

        // after runs when the scan completes.
        void Begin(Action after, bool filling) {
            host.Feedback.Refreshed();
            host.Snapping.Clear();
            if (Inventory == null) {
                host.Reports.AddMapEditorDiagnostic(Unavailable);
                return;
            }
            NativeSceneObjects.Invalidate();
            CrossingDetectionTrack.Invalidate();
            afterStepped = after;
            fillingInSteps = filling;
            Inventory.BeginSteppedRefresh();
        }

        // Advances a scan in steps, and starts the first scan once the window is open.
        internal void Tick() {
            if (Inventory != null && Inventory.RefreshInProgress) {
                if (!host.Window.Open) {
                    CancelStepped();
                } else if (!host.Requests.Pending && !host.PlacementGizmo.Dragging) {
                    Step();
                }
            }
            FillOnce();
        }

        void FillOnce() {
            if (filled || host.Editor.Attachment == null || Inventory == null || !host.Window.Open) return;
            if (Inventory.Entries.Count != 0 || host.EditRefresh.Pending || Inventory.RefreshInProgress) return;
            filled = true;
            Begin(after: ShowFilledInventory, filling: true);
        }

        void ShowFilledInventory() {
            host.Duplicate.InspectPlaced();
            host.Fields.ReadPlacement();
        }

        void Step() {
            EndStepped(() => {
                stepClock.Restart();
                return Inventory.AdvanceRefresh(() => stepClock.Elapsed.TotalMilliseconds < InventoryScan.EditCheckBudgetMs);
            });
        }

        // Finishes a scan in steps at once, because the caller needs the inventory now.
        internal void CompleteStepped() {
            EndStepped(() => {
                Inventory.FinishSteppedRefresh();
                return true;
            });
        }

        // advance returns true when the scan is complete.
        void EndStepped(Func<bool> advance) {
            if (Inventory == null || !Inventory.RefreshInProgress) return;
            try {
                if (!advance()) return;
                var after = afterStepped;
                afterStepped = null;
                fillingInSteps = false;
                FinishScan();
                after?.Invoke();
            } catch (Exception e) {
                afterStepped = null;
                fillingInSteps = false;
                host.Reports.AddMapEditorDiagnostic(PatcherLog.Reason(e, useBaseException: true));
            }
            host.Window.RequestRefresh();
        }

        internal void CancelStepped() {
            if (fillingInSteps) filled = false;
            fillingInSteps = false;
            afterStepped = null;
            Inventory?.CancelRefresh();
        }

        void FinishScan() {
            host.Feedback.InventoryCurrent();
            LogGroupVerdicts();
            host.Scan.MarkScanned();
            var inspectedBefore = host.Inspected.Row != null;
            if (inspectedBefore) host.Inspected.Row = host.InventoryPresentation.CurrentSelection(Inventory, host.Inspected.Row);
            host.Definitions.ReadAfterScan();
            if (NativeSceneObjects.StartersError != null) {
                host.Reports.AddMapEditorDiagnostic(StarterPlacements.Unreadable(NativeSceneObjects.StartersError));
            }
            host.Reports.Status = CommandBand.InventoryRead(inspectedBefore && host.Inspected.Row == null);
        }

        // Once per load of a world, in debug mode: how the scene's objects were sorted into groups.
        void LogGroupVerdicts() {
            var load = host.Reports.LoadId;
            if (verdictsLoggedFor == load) return;
            verdictsLoggedFor = load;
            if (!PatcherLog.DebugEnabled) return;
            var entries = Inventory?.Entries;
            try {
                var report = ClassificationReport.Lines((scene, path) => ObjectGroups.IsDissolvedPath(entries, scene, path));
                foreach (var line in SceneObjectChecks.Summary(report)) {
                    PatcherLog.Debug($"{LoadAttempt.Label}: {line}");
                }
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true);
                PatcherLog.Debug($"{LoadAttempt.Label}: The patcher couldn't report the scene object checks: {reason}");
            }
        }
    }
}
