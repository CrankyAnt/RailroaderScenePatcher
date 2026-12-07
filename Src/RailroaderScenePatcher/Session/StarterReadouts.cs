// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.UI.Window;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // What the window and the world marks show of an inspected starter placement marker: its point on the track,
    // the cut of cars it places, and whether the cut starts derailed. The window asks every frame, so each reading
    // is kept for a few frames.
    internal sealed class StarterReadouts {
        const int CutFrames = 15;
        const int WreckFrames = 10;
        // The world marks draw every sixth point of a cut, and its last.
        const int CutPointStep = 6;
        const int NeverRead = -100;

        readonly PatcherBehaviour host;
        int cutFrame = NeverRead;
        object cutOf;
        IReadOnlyList<double[]> cut;
        int wreckFrame = NeverRead;
        object wreckOf;
        bool? wreck;
        int trackPointFrame = -1;
        object trackPointOf;
        double[] trackPoint;
        string trackPointMissing;

        internal StarterReadouts(PatcherBehaviour host) {
            this.host = host;
        }

        // The points of the cut of cars the marker places; null for another object or an unreadable cut.
        internal IReadOnlyList<double[]> Cut() {
            var attachment = host.Editor.Attachment;
            if (!host.Kind.IsStarter || attachment == null) return null;
            var handle = host.Selected.Handle;
            if (Time.frameCount < cutFrame + CutFrames && ReferenceEquals(cutOf, handle)) return cut;
            cutFrame = Time.frameCount;
            cutOf = handle;
            try {
                var body = attachment.Session.Starters.Cut(host.Selected.Identity, null);
                cut = body.Where((point, index) => index % CutPointStep == 0 || index == body.Count - 1).ToArray();
            } catch {
                cut = null;
            }
            return cut;
        }

        // Whether the cut starts derailed; null for another object or an unreadable setting.
        internal bool? Wreck() {
            var attachment = host.Editor.Attachment;
            if (!host.Kind.IsStarter || attachment == null) return null;
            var handle = host.Selected.Handle;
            if (Time.frameCount < wreckFrame + WreckFrames && ReferenceEquals(wreckOf, handle)) return wreck;
            wreckFrame = Time.frameCount;
            wreckOf = handle;
            try {
                wreck = attachment.Session.Starters.Wreck(host.Selected.Identity);
            } catch {
                wreck = null;
            }
            return wreck;
        }

        // The wreck setting as the window's field shows it; throws with the reason when it can't be read.
        internal string CurrentWreck() {
            var selected = host.Selected;
            var effective = host.Editor.Attachment?.Session.Starters.Wreck(selected.Identity);
            if (effective == null) {
                var readers = selected.Bindings.Where(InspectorLayout.IsReader).ToArray();
                var reason = CommandBand.WreckReason(NativeSceneObjects.StartersError, readers);
                throw new InvalidOperationException(reason ?? "The patcher couldn't read the wreck setting.");
            }
            return effective.Value ? "Yes" : "No";
        }

        // The marker's point on its track, read once per frame; null for another object or a marker without one.
        internal double[] TrackPoint() {
            var selected = host.Selected;
            if (selected == null || selected.Family != StarterPlacements.Family) return null;
            if (trackPointFrame == Time.frameCount && ReferenceEquals(trackPointOf, selected.Handle)) return trackPoint;
            trackPointFrame = Time.frameCount;
            trackPointOf = selected.Handle;
            trackPoint = null;
            if (host.World.TrackPoses == null) {
                trackPointMissing = "The track graph is unavailable in this game build.";
            } else if (!InspectedKind.Alive(selected)) {
                trackPointMissing = $"The inspected object no longer exists. {WindowGuidance.ClickRefreshAndInspect}";
            } else {
                trackPoint = ReadTrackPoint(selected);
                trackPointMissing = trackPoint == null ? StarterPlacements.NoTrackPoint : null;
            }
            return trackPoint;
        }

        double[] ReadTrackPoint(SceneObservation marker) {
            try {
                return TrackPoints(marker)?.FirstOrDefault();
            } catch {
                return null;
            }
        }

        // Why the camera can't focus on the inspected marker; null when it can, or for another object.
        internal string FocusUnavailable() {
            var selected = host.Selected;
            if (selected == null || selected.Family != StarterPlacements.Family) return null;
            return TrackPoint() == null ? trackPointMissing : null;
        }

        // The track points of a starter placement marker: empty without a point, null for another object.
        internal double[][] TrackPoints(SceneObservation entry) {
            var poses = host.World.TrackPoses;
            if (poses == null || !(entry?.Handle is GameObject target) || target == null) return null;
            if (entry.Family != StarterPlacements.Family) return null;
            var point = poses.MarkerPoint(target);
            return point == null ? Array.Empty<double[]>() : new[] { point };
        }
    }
}
