// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.World;

namespace RailroaderScenePatcher.Session {
    // The steps of a snap: the player chooses a snap target in the world, the patcher prepares the snap to it, and
    // the player applies or discards the prepared snap.
    internal sealed class SnapFlow {
        const string TargetAction = "Snap target";

        readonly PatcherBehaviour host;

        internal SnapFlow(PatcherBehaviour host) {
            this.host = host;
        }

        // Null while no editing session is attached.
        internal SnapController Controller { get; private set; }
        // The snap that waits for Apply; null when none is prepared.
        internal SnapRequest Prepared { get; set; }
        // True while the world choice in progress chooses a snap target.
        internal bool Choosing { get; private set; }

        internal void Attach(PatchEditingSession session) {
            Controller = new SnapController(session, host.World.Capabilities, new NativeSnapScene(host.World.Native));
        }

        internal void Detach() {
            Clear();
            Controller = null;
        }

        internal void Begin(SelectionKind kind) {
            host.Choice.Begin(kind, host.Inspected.Row, trackPurpose: TrackPickPurpose.Snap);
            Choosing = host.Input.Selection?.Pending != null;
        }

        // The player confirmed the snap target: prepares the snap once the scene is checked.
        internal void PrepareFor(SpatialCandidate target) {
            var identity = host.Inspected.Row.Identity;
            var confirmed = host.Input.Selection.Confirmed;
            var choice = target.Choice;
            Choosing = false;
            host.Edits.Queue(FeedbackPlace.Snap, TargetAction, pin => {
                try {
                    Prepared = Controller.Prepare(identity, pin(host.Inspected.Row), confirmed, choice);
                } catch (Exception e) {
                    host.WorldEdit.End();
                    host.Feedback.Refuse(FeedbackPlace.Snap, TargetAction, PatcherLog.Reason(e, useBaseException: true));
                }
            }, host.WorldEdit.End);
        }

        // Forgets the prepared snap and the choice of a target; a world choice in progress stays.
        internal void Reset() {
            Prepared = null;
            Choosing = false;
        }

        internal void Clear() {
            Reset();
            host.CrossingConnections.ResetPreview();
            host.WorldEdit.End();
        }

        // The player backs out of the snap, wherever it stands.
        internal void Discard() {
            if (host.Requests.Place == FeedbackPlace.Snap) {
                host.Edits.CancelRequest("you cancelled the snap before the action could run");
            }
            if (Choosing) {
                host.Input.Selection?.Cancel();
                host.Choice.ClearProblem();
            }
            host.Input.Selection?.Consume();
            Reset();
            host.WorldEdit.End();
        }

        // Leaving snap mode discards a snap in progress.
        internal void ChangePlacementMode(int mode) {
            var inspector = host.Inspector;
            if (inspector.PlacementTab.Mode == mode) return;
            var snapInProgress = Choosing || Prepared != null || host.Requests.Place == FeedbackPlace.Snap;
            if (inspector.PlacementTab.Mode == CommandBand.SnapMode && snapInProgress) Discard();
            inspector.PlacementTab.Mode = mode;
        }
    }
}
