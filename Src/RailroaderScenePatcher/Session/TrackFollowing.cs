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

        readonly PatcherBehaviour host;
        float nextUpdate;

        internal TrackFollowing(PatcherBehaviour host) {
            this.host = host;
        }

        // Runs every frame; updates four times a second while no gizmo is dragged.
        internal void Tick() {
            var attachment = host.Editor.Attachment;
            if (attachment == null || host.PlacementGizmo.Dragging || Time.unscaledTime < nextUpdate) return;
            nextUpdate = Time.unscaledTime + UpdateSeconds;
            try {
                var tracks = attachment.Session.TrackReconciliation;
                if (!tracks.HasTrackUpdates) return;
                foreach (var update in tracks.Run()) {
                    Report(update);
                }
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e);
                if (!host.Reports.FirstTime($"follow/{reason}")) return;
                var problem = $"The patcher couldn't update objects that follow or bind to track: {reason}.";
                PatcherLog.Warning($"{problem} {PatcherLog.ReportToAuthor}");
            }
        }

        void Report(KeyValuePair<string, Outcome> update) {
            var key = update.Key;
            var outcome = update.Value;
            if (outcome.Applied) {
                PatcherLog.Debug(() => PatchEditingSession.FollowLogLine(key, outcome));
                if (outcome.ResolvedTarget != null) host.Replay.Moved(outcome.ResolvedTarget);
                host.Input.Selection?.ClearSurface();
                return;
            }
            if (!host.Reports.FirstTime($"follow/{key}/{outcome.Error}")) return;
            var failed = outcome.UpdatesPadGeometry ? "couldn't rebuild at its bound track location" : "couldn't follow its track";
            host.Reports.Diagnostics.Add($"{key} {failed}: {outcome.Error}");
            PatcherLog.Debug(() => PatchEditingSession.FollowLogLine(key, outcome));
        }
    }
}
