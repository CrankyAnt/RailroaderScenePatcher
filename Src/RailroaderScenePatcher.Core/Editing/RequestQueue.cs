// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Editing;

internal enum RequestKind
{
    Other,
    Gizmo,
}

internal sealed class RequestQueue
{
    internal static bool ClearsConnectionsPreviewOnQueue(RequestKind kind) => kind != RequestKind.Gizmo;

    internal static FeedbackKind FeedbackKindFor(RequestKind kind) =>
        kind == RequestKind.Gizmo ? FeedbackKind.Gizmo : FeedbackKind.Normal;

    readonly EditFeedback feedback;
    (RequestKind Kind, FeedbackPlace Place, FeedbackText Action, Action Run)? pending;
    bool running;
    readonly List<(FeedbackPlace Place, FeedbackText Action)> busyRefusals = new List<(FeedbackPlace, FeedbackText)>();
    internal bool Refreshing { get; private set; }
    internal bool WaitingForTerrain { get; private set; }

    internal RequestQueue(EditFeedback feedback)
    {
        this.feedback = feedback ?? throw new ArgumentNullException(nameof(feedback));
    }

    internal bool Pending => pending != null;
    internal bool EditPending => pending is { Kind: not RequestKind.Gizmo };
    internal FeedbackPlace? EditPlace => EditPending ? pending?.Place : null;
    internal bool Busy => EditPending || running || Refreshing || WaitingForTerrain;

    internal void WaitForRefresh()
    {
        Refreshing = true;
    }

    internal void Refreshed()
    {
        Refreshing = false;
    }

    internal void WaitForTerrain()
    {
        WaitingForTerrain = true;
    }

    internal void ObserveTerrain(bool working)
    {
        if (!working)
            WaitingForTerrain = false;
    }

    internal bool RefuseBusyInput(FeedbackPlace place, FeedbackText action)
    {
        if (!Busy)
            return false;
        busyRefusals.Add((place, action));
        return true;
    }

    internal void ShowBusyRefusals()
    {
        if (Busy)
            return;
        const string reason = "refused. Another edit is still running.";
        foreach (var refusal in busyRefusals)
            feedback.AddNotice(refusal.Place, refusal.Action.Then(reason), StatusTone.Bad);
        busyRefusals.Clear();
    }

    internal void Enqueue(FeedbackPlace place, FeedbackText action, Action run, RequestKind kind = RequestKind.Other)
    {
        if (Busy)
            throw new InvalidOperationException("Another edit is still running");
        pending = (kind, place, action, run ?? throw new ArgumentNullException(nameof(run)));
    }

    internal void Run()
    {
        var request = pending;
        pending = null;
        if (request == null)
            return;
        running = true;
        try
        {
            request.Value.Run();
        }
        finally
        {
            running = false;
        }
    }

    internal bool Release(string reason)
    {
        feedback.Released();
        return Interrupt(reason);
    }

    internal bool ReleaseInspection(bool choicePending, Action? cancelChoice, Action? restore, string reason)
    {
        if (choicePending)
            cancelChoice?.Invoke();
        restore?.Invoke();
        return Release(reason);
    }

    internal bool Cancel(string reason)
    {
        if (pending is not { Kind: not RequestKind.Gizmo } request)
            return false;
        pending = null;
        feedback.Refuse(request.Place, request.Action, reason);
        return true;
    }

    internal bool Interrupt(string reason)
    {
        if (WithdrawGizmo())
            return true;
        if (pending is not { } request)
            return false;
        pending = null;
        feedback.RefuseInterrupted(request.Place, request.Action, reason);
        return true;
    }

    internal bool WithdrawGizmo()
    {
        if (pending is not { Kind: RequestKind.Gizmo })
            return false;
        pending = null;
        return true;
    }
}
