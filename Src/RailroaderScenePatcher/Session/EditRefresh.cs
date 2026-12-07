// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Shows the scene as an edit left it. Two frames after the edit, once the mouse button is up, the edited object
    // is read again, or the whole scene when the edit added or removed objects. The values the player typed but
    // didn't apply come back into their fields.
    internal sealed class EditRefresh {
        // The game needs a frame to settle what an edit changed.
        internal const int SettleFrames = 2;

        readonly PatcherBehaviour host;
        // The frame at which the scene is read again; 0 when no edit waits.
        int dueFrame;
        SceneObservation edited;
        EditDrafts drafts;
        // Where to tell that the edited part joined or left its group; null when the edit didn't place it.
        string placementPlace;
        bool wholeScene;

        internal EditRefresh(PatcherBehaviour host) {
            this.host = host;
        }

        internal bool Pending => dueFrame != 0;

        internal void Schedule(EditDrafts unapplied, string placedAt = null) {
            dueFrame = Time.frameCount + SettleFrames;
            edited = host.Selected;
            drafts = unapplied;
            placementPlace = placedAt;
            host.Requests.WaitForRefresh();
            host.Scan.Inventory?.CancelFreshnessCheck();
        }

        // An edit added or removed a mod object, so every row may have changed.
        internal void ModObjectsChanged() {
            host.Scan.OwnChange();
            wholeScene = true;
            edited = null;
            dueFrame = Time.frameCount + SettleFrames;
            host.Scan.Inventory?.CancelFreshnessCheck();
        }

        // The next refresh scans the whole scene.
        internal void RequireWholeScene() => wholeScene = true;

        internal void ForgetDrafts() => drafts = null;

        internal void StartNewLoad() => wholeScene = false;

        internal void Cancel() {
            dueFrame = 0;
            edited = null;
            placementPlace = null;
        }

        // Runs every frame.
        internal void Tick() {
            if (dueFrame == 0 || Time.frameCount < dueFrame || Input.GetMouseButton(0)) return;
            dueFrame = 0;
            var target = edited;
            var unapplied = drafts;
            var place = placementPlace;
            edited = null;
            drafts = null;
            placementPlace = null;
            try {
                Show(target, unapplied, place);
            } finally {
                host.Requests.Refreshed();
                host.Window.RequestRefresh();
            }
        }

        void Show(SceneObservation target, EditDrafts unapplied, string place) {
            var readAlone = !wholeScene && host.Scan.Inventory != null && target != null;
            wholeScene = false;
            var updated = readAlone ? host.Scan.ReobserveWithMarkerIdHolders(target) : null;
            if (updated == null) host.Refresh.Inspect(preserveFeedback: target != null);
            ReportPartMembership(place, target, updated ?? host.Selected);
            host.Duplicate.InspectPlaced();
            host.Fields.ReadPlacement();
            host.Fields.RestoreDrafts(unapplied);
        }

        // Tells when placing a part moved it out of its group's range or back into it.
        void ReportPartMembership(string place, SceneObservation before, SceneObservation after) {
            if (place == null || before == null || after == null) return;
            if (!ReferenceEquals(before.Handle, after.Handle) || before.SeparatePart == after.SeparatePart) return;
            var feedback = host.Feedback;
            if (!after.SeparatePart) {
                feedback.AddNotice(place, "This part is within its group's range again. It now belongs to the group.");
                return;
            }
            if (OutlinerGrouping.SplitFromDissolved(host.Scan.Inventory?.Entries, after)) {
                var group = after.SeparateFrom.Substring(after.SeparateFrom.LastIndexOf('/') + 1);
                var dissolved = $"This part is outside its group's range, so {group} is no longer a group.";
                feedback.AddNotice(place, $"{dissolved} Its parts are now listed on their own.");
                return;
            }
            feedback.AddNotice(place, "This part is outside its group's range. Scene Patcher now treats it as a separate part.");
        }
    }
}
