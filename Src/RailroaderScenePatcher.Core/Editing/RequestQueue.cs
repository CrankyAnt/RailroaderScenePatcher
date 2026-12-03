// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;

namespace RailroaderScenePatcher.Core.Editing {
    // Single pending request waiting on scene sync; cancelled with a refusal on close or navigation.
    internal sealed class RequestQueue {
        readonly EditFeedback feedback;
        Action run;
        string action, windowAction;
        bool running, refreshing;
        readonly List<(string Place, string Action, string WindowAction)> busyRefusals = new List<(string, string, string)>();
        internal bool WaitingForTerrain { get; private set; }
        internal RequestQueue(EditFeedback feedback) { this.feedback = feedback ?? throw new ArgumentNullException(nameof(feedback)); }
        internal string Place { get; private set; }
        internal bool Pending => run != null;
        internal bool Busy => Pending || running || refreshing || WaitingForTerrain;
        internal void WaitForRefresh() { refreshing = true; }
        internal void Refreshed() { refreshing = false; }
        internal void WaitForTerrain() { WaitingForTerrain = true; }
        internal void ObserveTerrain(bool working) { if (!working) WaitingForTerrain = false; }
        internal bool RefuseBusyInput(string place, string action, string windowAction = null) {
            if (!Busy) return false;
            busyRefusals.Add((place, action, windowAction));
            return true;
        }
        internal void ShowBusyRefusals() {
            if (Busy) return;
            const string reason = " refused. Another edit is still running.";
            foreach (var refusal in busyRefusals)
                feedback.AddNotice(refusal.Place, (refusal.WindowAction ?? refusal.Action) + reason,
                    refusal.WindowAction == null ? null : refusal.Action + reason);
            busyRefusals.Clear();
        }
        internal void Enqueue(string place, string action, Action run, string windowAction = null) {
            if (Busy) throw new InvalidOperationException("Another edit is still running");
            this.run = run ?? throw new ArgumentNullException(nameof(run)); Place = place; this.action = action; this.windowAction = windowAction;
        }
        internal void Run() {
            var request = run;
            run = null; Place = null; action = null; windowAction = null;
            if (request == null) return;
            running = true;
            try { request(); }
            finally { running = false; }
        }
        // Release feedback before cancelling so the cancellation refusal remains visible.
        internal bool Release(string reason) {
            feedback.Released();
            return Cancel(reason);
        }
        // End world choice and restore previews before releasing so the final refusal sticks.
        internal bool ReleaseInspection(bool choicePending, Action cancelChoice, Action restore, string reason) {
            if (choicePending) cancelChoice?.Invoke();
            restore?.Invoke();
            return Release(reason);
        }
        internal bool Cancel(string reason) {
            if (!Pending) return false;
            var place = Place; var name = action; var shown = windowAction;
            run = null; Place = null; action = null; windowAction = null;
            feedback.Refuse(place, name, reason, windowAction: shown);
            return true;
        }
    }
}
