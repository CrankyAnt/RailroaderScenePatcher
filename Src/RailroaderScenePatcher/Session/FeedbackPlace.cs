// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.UI.Panels;

namespace RailroaderScenePatcher.Session {
    // The places in the window where the result of an action appears.
    internal static class FeedbackPlace {
        internal const string Binding = "Track binding";
        internal const string Placement = "Placement";
        internal const string Gizmo = CommandBand.GizmoPlace;
        internal const string Snap = "Snap";
        internal const string Activity = "Activity";
        internal const string Modification = "Modification";
        internal const string Save = "Save";
        internal const string Terrain = "Terrain output";
        internal const string Coverage = "Crossing coverage";
        internal const string Wreck = "Start derailed";
        internal const string Segments = "Construction segments";
        internal const string Follow = "Follow";

        // The feedback of one session, told which places belong to the whole window and which to the file.
        internal static EditFeedback NewFeedback() {
            var feedback = new EditFeedback();
            foreach (var place in new[] { Modification, Save, EditFeedback.CopyIdPlace, "Fit" }) {
                feedback.GeneralPlaces.Add(place);
            }
            var filePlaces = new[] {
                Save, FilePanel.ImportPlace, ScenePatchFileRecoveryPanel.RecoveryPlace, EditFeedback.HistoryPlace,
            };
            foreach (var place in filePlaces) {
                feedback.FilePlaces.Add(place);
            }
            return feedback;
        }
    }
}
