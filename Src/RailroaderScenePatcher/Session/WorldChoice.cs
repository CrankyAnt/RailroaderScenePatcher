// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.UI.Panels;
using RailroaderScenePatcher.UI.Window;
using RailroaderScenePatcher.World;

namespace RailroaderScenePatcher.Session {
    // A choice the player makes in the world: an object to inspect, a track for a binding or a route, or a snap
    // target. The choice starts from the window, takes the player's clicks, and ends when the player confirms or
    // cancels it. What a confirmed choice means depends on what it was started for.
    internal sealed class WorldChoice {
        readonly PatcherBehaviour host;
        string loggedProblem;

        internal WorldChoice(PatcherBehaviour host) {
            this.host = host;
        }

        // Why the last choice or the world marks failed; null when they work. The window shows it in its footer.
        internal string Problem { get; private set; }

        SpatialSelection Selection => host.Input.Selection;

        // coveragePick tells which part of a crossing's circuit route the choice is for.
        internal void Begin(
            SelectionKind kind, SceneObservation origin, CoveragePick? coveragePick = null,
            TrackPickPurpose trackPurpose = TrackPickPurpose.Other) {
            host.InventoryRefresh.CompleteStepped();
            if (Selection?.Pending != null) return;
            host.PlacementGizmo.Cancel();
            host.Snapping.Clear();
            try {
                var inspectOnly = origin == null && kind == SelectionKind.SceneObject;
                Selection.Begin(kind, origin, inspectOnly, Excluded(kind, origin, coveragePick, trackPurpose), Purpose(coveragePick));
                host.CrossingConnections.Choosing = coveragePick;
                Problem = null;
                if (Selection.Pending?.InspectOnly == false) host.WorldEdit.Begin();
                if (Selection.Pending != null) host.Feedback.ChoiceStarted();
            } catch (Exception e) {
                // A map whose scan lists no object has nothing to select; say so instead of a reason about the selection.
                var nothingListed = kind == SelectionKind.SceneObject && origin == null
                    && InventoryPresentationState.EmptyListReason(host.Scan.Inventory) != null;
                var reason = PatcherLog.Reason(e, useBaseException: true).TrimEnd('.', ' ');
                Problem = nothingListed ? CommandBand.NothingToSelect : $"Couldn't start world selection. {reason}.";
            }
        }

        // The track that a pick for the inspected object's own binding may not choose.
        IReadOnlyList<SelectionIdentity> Excluded(
            SelectionKind kind, SceneObservation origin, CoveragePick? coveragePick, TrackPickPurpose trackPurpose) {
            // A circuit route may run over any track, the segments the circuit covers now included.
            if (coveragePick.HasValue) return null;
            var own = kind == SelectionKind.TrackSegment && ReferenceEquals(origin, host.Inspected.Row) && origin != null;
            if (!own) return null;
            return CommandBand.TrackPickExclusions(trackPurpose, host.Fields.CurrentSegments, origin.MarkerLocation?.Segment);
        }

        static string Purpose(CoveragePick? coveragePick) {
            switch (coveragePick) {
                case CoveragePick.Start: return "Select the track where the circuit route starts";
                case CoveragePick.End: return "Select the track where the circuit route ends";
                case CoveragePick.Island: return "Select where the road crosses the circuit route";
                default: return null;
            }
        }

        internal void ClearProblem() => Problem = null;

        // A failure of an action on the choice in progress that the window reports where it reports the choice's own.
        internal void Fail(string problem) => Problem = problem;

        // The world marks failed to draw; the problem stays until they draw again or a choice replaces it.
        internal void MarksFailed() => Problem = WorldMarkingDiagnostics.DrawFailed;

        internal void MarksDrawn() {
            if (Problem == WorldMarkingDiagnostics.DrawFailed) Problem = null;
        }

        internal void Cancel() => Cancel(windowClosed: false);

        internal void Cancel(bool windowClosed) {
            Selection?.Cancel(windowClosed);
            Problem = null;
            host.Snapping.Clear();
        }

        // Hands a click in the world to the choice in progress.
        internal void TakeClick(bool windowOpen) {
            var blocker = host.Input.Blocker;
            var inspectionClick = blocker?.InspectionClick;
            var worldClick = blocker?.WorldClick;
            if (!windowOpen || host.Requests.Busy || !(Selection?.Pending is PendingSelection pending)) return;
            var clicked = pending.InspectOnly ? inspectionClick != null : worldClick.HasValue;
            if (!clicked) return;
            try {
                if (pending.InspectOnly) {
                    inspectionClick();
                } else {
                    Selection.Pick(worldClick.Value, host.Window.Presentation.VisibleUi.WorldBounds());
                }
                Problem = null;
            } catch (Exception e) {
                Selection.Pending?.ClearOffers();
                var reason = PatcherLog.Reason(e, useBaseException: true).TrimEnd('.', ' ');
                Problem = $"The patcher couldn't select at the clicked position. {reason}.";
            }
        }

        // The player confirms the candidate of the choice in progress.
        internal void Confirm() {
            var snapping = host.Snapping.Choosing;
            try {
                var inspectOnly = Selection.Pending?.InspectOnly == true;
                var forObject = Selection.Pending?.Source == null ? null : host.Inspected.Row?.Identity.Path;
                var candidate = Selection.Confirm();
                if (candidate == null) {
                    host.Window.RequestRefresh();
                    return;
                }
                PatcherLog.Debug(() => CommandBand.ChoiceConfirmedLog(forObject, candidate.Choice.Label));
                if (!inspectOnly) host.Feedback.ChoiceConfirmed(host.Editor.Attachment?.Session);
                host.Picked.Clear();
                Problem = null;
                if (snapping) host.Snapping.PrepareFor(candidate);
                if (inspectOnly && candidate.Observation != null) host.Inspection.Inspect(candidate.Observation);
                var picked = Selection.Confirmed;
                host.CrossingConnections.HandleConfirmedPick(candidate, picked);
                var fillsBinding = !snapping && host.Picked.TryFill(candidate, picked);
                var onConnections = host.Inspector.ActiveTab == ScenePatcherUi.ConnectionsTab;
                if (onConnections && !fillsBinding) host.WorldEdit.End();
            } catch (Exception e) {
                if (snapping && Selection.Pending == null) host.WorldEdit.End();
                Selection.Pending?.Offer(Array.Empty<SelectionCandidate>());
                Problem = $"Couldn't confirm the world selection: {PatcherLog.Reason(e, useBaseException: true)}";
            }
        }

        // Writes a new problem of the choice to the debug log once.
        internal void LogProblem() {
            var pending = Selection?.Pending;
            var marksFailed = Problem == WorldMarkingDiagnostics.DrawFailed;
            var problem = pending?.Problem ?? (marksFailed ? null : Problem);
            var line = problem == null ? null : ProblemLine(pending, problem);
            if (line == loggedProblem) return;
            loggedProblem = line;
            if (line != null) PatcherLog.Debug(line);
        }

        string ProblemLine(PendingSelection pending, string problem) {
            var offers = pending?.Offers.Select(offer => offer.Label).ToArray();
            var forObject = pending?.Source == null ? null : host.Inspected.Row?.Identity.Path;
            return CommandBand.ChoiceLog(forObject, problem, offers);
        }
    }
}
