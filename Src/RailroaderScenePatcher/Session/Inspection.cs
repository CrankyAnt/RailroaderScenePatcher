// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Session {
    // Changes which object the window inspects: to an object the player chose, or to none.
    internal sealed class Inspection {
        readonly PatcherBehaviour host;

        internal Inspection(PatcherBehaviour host) {
            this.host = host;
        }

        // Inspects an object chosen in the world or in the list. A guided task or an open circuit editor can refuse.
        internal void Inspect(SceneObservation observation) {
            if (!host.Guided.Select(observation)) return;
            var entry = ListedRow(observation);

            void Show() {
                // Chosen outside the outliner: open its row's group and scroll the row into view.
                host.Outliner?.ScrollToNextSelection();
                host.Window.RequestRefresh();
                if (entry != null) {
                    host.Snapping.Clear();
                    host.Inspected.Row = entry;
                } else {
                    host.Inspected.Row = observation;
                    host.InventoryRefresh.Inspect();
                }
                host.Fields.ReadPlacement();
            }

            if (ReferenceEquals(host.Inspected.Row?.Handle, observation.Handle)) {
                Show();
            } else {
                host.CrossingConnections.LeaveCircuitEditor(Show);
            }
        }

        // The inventory's row of the object; null when the inventory doesn't list it.
        SceneObservation ListedRow(SceneObservation observation) {
            var scan = host.Scan;
            if (scan.Inventory == null) return null;
            if (scan.Lists(observation)) return observation;
            return host.InventoryPresentation.CurrentSelection(scan.Inventory, observation);
        }

        // Ends the inspection. In a guided task that waits for a world choice, it ends only that choice.
        internal void Clear() {
            var guided = host.Guided;
            var selection = host.Input.Selection;
            var choosingForTask = guided.Step == GuidedTaskStep.Values || guided.Step == GuidedTaskStep.Review;
            if (guided.Enabled && choosingForTask && selection?.Pending != null) {
                host.Choice.Cancel();
                host.Window.RequestRefresh();
                return;
            }
            if (!guided.Select(null)) return;
            guided.Cancel();
            var requestReleased = host.Requests.ReleaseInspection(
                selection?.Pending != null, host.Choice.Cancel, Forget, "the inspection was cleared before the request ran");
            if (requestReleased) host.Scan.Inventory?.CancelFreshnessCheck();
            host.Window.RequestRefresh();
        }

        void Forget() {
            host.Input.Selection?.Clear();
            host.Choice.ClearProblem();
            host.PlacementGizmo.Cancel();
            host.Snapping.Clear();
            host.CrossingConnections.CloseForm();
            host.Inspected.Row = null;
        }
    }
}
