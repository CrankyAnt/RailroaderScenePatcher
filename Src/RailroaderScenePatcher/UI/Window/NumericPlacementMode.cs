// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // Numeric placement: the user types a position and a rotation and applies them.
    internal sealed class NumericPlacementMode : IPlacementMode {
        const string ReadTip = "Fill the fields with the object's current placement.";
        const string ApplyTip = "Apply the entered position and rotation. Placement does not change a track binding.";

        readonly EditFields fields;
        readonly InspectedObject inspected;
        readonly EditFeedback feedback;
        readonly EditQueue edits;
        readonly PlacementValueRows rows;

        internal NumericPlacementMode(
            EditFields fields, InspectedObject inspected, EditFeedback feedback, EditQueue edits,
            PlacementValueRows rows) {
            this.fields = fields;
            this.inspected = inspected;
            this.feedback = feedback;
            this.edits = edits;
            this.rows = rows;
        }

        public string Name => "Numeric";
        public string Tip => "Enter a position in map coordinates and a rotation in degrees.";

        public void Draw(UIPanelBuilder builder, string block) => rows.Draw(builder, block, showTips: true);

        public UiAct[] Acts(string block) {
            var apply = ScenePatcherUi.Typed(ScenePatcherUi.Slot("Apply", ApplyTip, null, Apply), () => ApplyReason(block));
            var readReason = CommandBand.NumericActionReasons(block, null).Read;
            var read = ScenePatcherUi.Slot("Read", ReadTip, readReason, fields.ReadNumericPlacement);
            return new[] { apply, read };
        }

        // Follows the fields as the user types: unchanged or invalid values keep Apply inactive.
        string ApplyReason(string block) {
            var fieldReason = block == null
                ? CommandBand.FieldReason(null, fields.Placement, fields.CurrentPlacement(), CommandBand.SamePlacement)
                : null;
            return CommandBand.NumericActionReasons(block, fieldReason).Apply;
        }

        void Apply() {
            var identity = inspected.Row.Identity;
            var placement = fields.EnteredPlacement(fields.Placement, fields.PlacementValues(), inspected.Row);
            if (placement == null) {
                var problem = $"one or more position or rotation values are invalid. {WindowGuidance.EnterPlacement}";
                feedback.Refuse(FeedbackPlace.Placement, "Placement", problem);
                return;
            }
            edits.Edit(
                FeedbackPlace.Placement,
                "Placement",
                (session, inspection) => session.Placements.Edit(identity, placement, null, inspection, null),
                submitted: fields.Placement);
        }
    }
}
