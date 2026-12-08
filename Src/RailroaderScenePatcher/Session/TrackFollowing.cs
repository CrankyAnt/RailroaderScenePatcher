// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Keeps objects with their track while the track is edited in the Map Editor: an object that follows a track
    // moves along, and a crossing pad is rebuilt at its bound track location.
    internal sealed class TrackFollowing {
        const float UpdateSeconds = 0.25f;

        readonly EditorLink editor;
        readonly PlacementGizmo placementGizmo;
        readonly PatcherReports reports;
        readonly HistoryReplay replay;
        readonly WorldInput input;
        float nextUpdate;

        internal TrackFollowing(
            EditorLink editor, PlacementGizmo placementGizmo, PatcherReports reports, HistoryReplay replay, WorldInput input) {
            this.editor = editor;
            this.placementGizmo = placementGizmo;
            this.reports = reports;
            this.replay = replay;
            this.input = input;
        }

        // Updates four times a second while no gizmo is dragged.
        internal void Tick() {
            var attachment = editor.Attachment;
            if (attachment == null || placementGizmo.Dragging || Time.unscaledTime < nextUpdate) return;
            nextUpdate = Time.unscaledTime + UpdateSeconds;
            try {
                var tracks = attachment.Session.TrackReconciliation;
                if (!tracks.HasTrackUpdates) return;
                foreach (var update in tracks.Run()) {
                    Report(update);
                }
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e);
                if (!reports.FirstTime($"follow/{reason}")) return;
                var problem = $"The patcher couldn't update objects that follow or bind to track: {reason}.";
                PatcherLog.Warning($"{problem} {PatcherLog.ReportToAuthor}");
            }
        }

        void Report(KeyValuePair<string, Outcome> update) {
            var key = update.Key;
            var outcome = update.Value;
            if (outcome.Applied) {
                PatcherLog.Debug(() => TrackReconciliation.FollowLogLine(key, outcome));
                if (outcome.ResolvedTarget != null) replay.Moved(outcome.ResolvedTarget);
                input.Selection?.ClearSurface();
                return;
            }
            if (!reports.FirstTime($"follow/{key}/{outcome.Error}")) return;
            var failed = outcome.UpdatesPadGeometry ? "couldn't rebuild at its bound track location" : "couldn't follow its track";
            reports.AddMapEditorDiagnostic($"{key} {failed}: {outcome.Error}");
            PatcherLog.Debug(() => TrackReconciliation.FollowLogLine(key, outcome));
        }
    }
}
