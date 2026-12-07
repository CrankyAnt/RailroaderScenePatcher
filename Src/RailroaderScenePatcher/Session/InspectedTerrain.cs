// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Follows the terrain output of the inspected object and tells the player when it starts, ends, stops or takes
    // long. Terrain output is what the game regenerates after a change, such as the ground under a moved object.
    internal sealed class InspectedTerrain {
        const int OverdueSeconds = 5;

        enum State { None, Unknown, Stopped, Outstanding, Complete }

        readonly PatcherBehaviour host;
        // The object whose terrain is followed; null while nothing editable is inspected.
        object followed;
        State state;
        // When to tell that the update takes long; null when that is told or nothing is outstanding.
        float? overdueAt;
        string changeKey;

        internal InspectedTerrain(PatcherBehaviour host) {
            this.host = host;
        }

        internal void Forget() => followed = null;

        // Reads the terrain output of the inspected object, reports a change of its state and returns the output as
        // one text for the window's snapshot.
        internal string Snapshot() {
            var attachment = host.Editor.Attachment;
            var selected = host.Selected;
            if (attachment == null || selected == null || !host.Kind.Editable) {
                followed = null;
                return "";
            }
            var output = host.InspectedOutput.Of(attachment.Session, selected, out var problem);
            var current = StateOf(output, problem);
            // Read only while outstanding: the key is built from strings and this runs every frame.
            var currentKey = current == State.Outstanding ? attachment.ChangeKey : null;
            if (!ReferenceEquals(followed, selected.Handle)) {
                followed = selected.Handle;
                state = current;
                overdueAt = null;
            } else if (current != state) {
                var previous = state;
                state = current;
                overdueAt = null;
                ReportChange(previous, output);
            } else if (current == State.Outstanding && currentKey != changeKey) {
                // A new edit or Undo while still outstanding starts a new regeneration, so the wait starts again.
                overdueAt = Time.unscaledTime + OverdueSeconds;
            }
            changeKey = currentKey;
            ReportOverdue();
            if (problem != null) return problem;
            return $"{String.Join(";", output.Completed)}|{String.Join(";", output.Outstanding)}|{output.Error}";
        }

        static State StateOf(DependentOutput output, string problem) {
            if (problem != null) return State.Unknown;
            if (output.Error != null) return State.Stopped;
            if (output.Outstanding.Count != 0) return State.Outstanding;
            return output.Completed.Count != 0 ? State.Complete : State.None;
        }

        void ReportChange(State previous, DependentOutput output) {
            var feedback = host.Feedback;
            switch (state) {
                case State.Outstanding:
                    feedback.Follow(FeedbackPlace.Terrain, "Updating terrain…");
                    overdueAt = Time.unscaledTime + OverdueSeconds;
                    break;
                case State.None when previous == State.Outstanding:
                    feedback.Follow(FeedbackPlace.Terrain, "Terrain unchanged.");
                    break;
                case State.Complete:
                    feedback.Follow(FeedbackPlace.Terrain, "Terrain updated.");
                    host.Input.Selection?.ClearSurface();
                    break;
                case State.Stopped:
                    var error = (output.Error ?? "").TrimEnd('.');
                    feedback.Follow(FeedbackPlace.Terrain, $"Terrain update stopped: {error}. {WindowGuidance.RetryOnChanges}");
                    break;
            }
        }

        // Regeneration normally settles within about a second; advise Retry only once it clearly lingers.
        void ReportOverdue() {
            if (state != State.Outstanding || !(overdueAt is float due) || Time.unscaledTime < due) return;
            overdueAt = null;
            var problem = $"The terrain update is taking longer than {OverdueSeconds} seconds.";
            host.Feedback.Follow(FeedbackPlace.Terrain, $"{problem} {WindowGuidance.RetryOnChanges}");
        }
    }
}
