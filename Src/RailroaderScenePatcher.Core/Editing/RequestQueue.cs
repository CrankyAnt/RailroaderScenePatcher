// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;

namespace RailroaderScenePatcher.Core.Editing;

internal sealed class RequestQueue {
    internal static bool ClearsConnectionsPreviewOnQueue(string place) => place != EditFeedback.GizmoPlace;
    readonly EditFeedback feedback;
    (string Place, string Action, Action Run)? pending;
    bool running, refreshing;
    readonly List<(string Place, string Action)> busyRefusals = new List<(string, string)>();
    internal bool WaitingForTerrain { get; private set; }
    internal RequestQueue(EditFeedback feedback) { this.feedback = feedback ?? throw new ArgumentNullException(nameof(feedback)); }
    internal string? Place => pending?.Place;
    internal bool Pending => pending != null;
    internal bool Busy => Pending || running || refreshing || WaitingForTerrain;
    internal void WaitForRefresh() { refreshing = true; }
    internal void Refreshed() { refreshing = false; }
    internal void WaitForTerrain() { WaitingForTerrain = true; }
    internal void ObserveTerrain(bool working) { if (!working) WaitingForTerrain = false; }
    internal bool RefuseBusyInput(string place, string action) {
        if (!Busy) return false;
        busyRefusals.Add((place, action));
        return true;
    }
    internal void ShowBusyRefusals() {
        if (Busy) return;
        const string reason = " refused. Another edit is still running.";
        foreach (var refusal in busyRefusals)
            feedback.AddNotice(refusal.Place, refusal.Action + reason, StatusTone.Bad);
        busyRefusals.Clear();
    }
    internal void Enqueue(string place, string action, Action run) {
        if (Busy) throw new InvalidOperationException("Another edit is still running");
        pending = (place, action, run ?? throw new ArgumentNullException(nameof(run)));
    }
    internal void Run() {
        var request = pending;
        pending = null;
        if (request == null) return;
        running = true;
        try { request.Value.Run(); }
        finally { running = false; }
    }
    internal bool Release(string reason) {
        feedback.Released();
        return Cancel(reason);
    }
    internal bool ReleaseInspection(bool choicePending, Action? cancelChoice, Action? restore, string reason) {
        if (choicePending) cancelChoice?.Invoke();
        restore?.Invoke();
        return Release(reason);
    }
    internal bool Cancel(string reason) {
        if (pending is not { } request) return false;
        pending = null;
        feedback.Refuse(request.Place, request.Action, reason);
        return true;
    }
}
