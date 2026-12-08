// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Families;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // How far the terrain work of location signs and of ground masks has come; a later revision means new work.
    internal readonly struct TerrainRevision {
        internal readonly long Signs;
        internal readonly long Masks;

        internal TerrainRevision(long signs, long masks) {
            Signs = signs;
            Masks = masks;
        }
    }

    // The terrain the game regenerates after a change to a location sign or a ground mask. Polls that work every
    // frame, reports work that didn't complete, and keeps the window busy while an edit's terrain is regenerated.
    internal sealed class TerrainOutputs {
        readonly WorldRuntime world;
        readonly RequestQueue requests;
        readonly EditQueue edits;
        readonly EditFeedback feedback;
        readonly PatcherReports reports;
        // The terrain as it was before the edit whose terrain the window waits for.
        TerrainRevision awaited;

        internal TerrainOutputs(WorldRuntime world, RequestQueue requests, EditQueue edits, EditFeedback feedback, PatcherReports reports) {
            this.world = world;
            this.requests = requests;
            this.edits = edits;
            this.feedback = feedback;
            this.reports = reports;
        }

        internal static string JoinItems(IReadOnlyList<string> items) => items.Count == 0 ? "none" : String.Join("; ", items);

        internal TerrainRevision Revision() {
            return new TerrainRevision(world.LocationSigns?.TerrainRevision ?? 0, world.GroundMasks?.TerrainRevision ?? 0);
        }

        // Runs an edit; when it started terrain work, the window stays busy until that work ends.
        internal void TrackEdit(Action edit) {
            var before = Revision();
            try {
                edit();
            } finally {
                WaitSince(before);
            }
        }

        internal T TrackEdit<T>(Func<T> edit) {
            var before = Revision();
            try {
                return edit();
            } finally {
                WaitSince(before);
            }
        }

        internal void WaitSince(TerrainRevision before) {
            if (WorkingSince(before)) {
                if (!requests.WaitingForTerrain) awaited = before;
                requests.WaitForTerrain();
            }
            edits.ShowBusy();
        }

        bool WorkingSince(TerrainRevision revision) {
            var signs = world.LocationSigns?.TerrainWorkingSince(revision.Signs) == true;
            return signs || world.GroundMasks?.TerrainWorkingSince(revision.Masks) == true;
        }

        internal void Poll() {
            var signsRead = PollLocationSigns();
            var masksRead = PollGroundMasks();
            var readFailed = !signsRead || !masksRead;
            if (requests.WaitingForTerrain) {
                requests.ObserveTerrain(!readFailed && WorkingSince(awaited));
                if (readFailed) {
                    var notice = $"Couldn't verify the terrain update. {WindowGuidance.ReloadMapBeforeRetrying}";
                    feedback.AddNotice(FeedbackPlace.Terrain, notice);
                }
            }
            edits.ShowBusy();
        }

        // Each poll returns false when the terrain work couldn't be read.
        bool PollLocationSigns() {
            var signs = world.LocationSigns;
            if (signs == null) return true;
            try {
                signs.Poll();
                foreach (var failure in signs.Failures) {
                    ReportIncomplete(LocationSignFamily.Label(failure.Key), failure.Value);
                }
                return true;
            } catch (Exception e) {
                ReportUnreadable("terrain", "the changes", e);
                return false;
            }
        }

        bool PollGroundMasks() {
            var masks = world.GroundMasks;
            if (masks == null) return true;
            try {
                masks.Poll();
                foreach (var failure in masks.Failures) {
                    var moved = failure.Key as GameObject;
                    var label = moved != null ? SceneHierarchy.PathOf(moved.transform) : "an unloaded object";
                    ReportIncomplete(label, failure.Value);
                }
                return true;
            } catch (Exception e) {
                ReportUnreadable("terrain-masks", "a ground mask", e);
                return false;
            }
        }

        void ReportIncomplete(string label, DependentOutput output) {
            var problem = $"Terrain output for {label} didn't complete: {output.Error}.";
            var progress = $"Completed: {JoinItems(output.Completed)}. Outstanding: {JoinItems(output.Outstanding)}.";
            var report = $"{problem} {progress} {WindowGuidance.PlacementKeptUntilReload} {PatcherLog.ReportToAuthor}";
            reports.Report($"terrain/{label}/{output.Error}", report);
        }

        void ReportUnreadable(string key, string affectedBy, Exception e) {
            var problem = $"The patcher couldn't check the terrain affected by {affectedBy}.";
            var reason = CommandBand.Sentence(PatcherLog.Reason(e, useBaseException: true));
            var report = $"{problem} {WindowGuidance.ReloadMapBeforeRetrying} {reason} {PatcherLog.ReportToAuthor}";
            reports.Report(key, report);
        }
    }
}
