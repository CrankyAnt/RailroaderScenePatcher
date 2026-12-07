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

        readonly PatcherBehaviour host;
        readonly PlacementValueRows rows;

        internal NumericPlacementMode(PatcherBehaviour host, PlacementValueRows rows) {
            this.host = host;
            this.rows = rows;
        }

        public string Name => "Numeric";
        public string Tip => "Enter a position in map coordinates and a rotation in degrees.";

        public void Draw(UIPanelBuilder builder, string block) => rows.Draw(builder, block, showTips: true);

        public UiAct[] Acts(string block) {
            var apply = ScenePatcherUi.Typed(ScenePatcherUi.Slot("Apply", ApplyTip, null, Apply), () => ApplyReason(block));
            var readReason = CommandBand.NumericActionReasons(block, null).Read;
            var read = ScenePatcherUi.Slot("Read", ReadTip, readReason, host.Fields.ReadNumericPlacement);
            return new[] { apply, read };
        }

        // The placement that the fields describe; null when a value is missing or invalid. The fields of a member of
        // a group hold the centre of its group, so its placement is taken back to the member's own root.
        internal Placement Entered(string[] fields, double[] own, SceneObservation observation) {
            var entered = EnteredEditValues.Placement(fields, own, observation?.Rotation, EnteredRotation);
            var middle = host.GroupPiece.Inspected(observation)?.Center;
            return entered != null && middle.HasValue ? GizmoDrag.AtRoot(entered, middle.Value) : entered;
        }

        // Follows the fields as the user types: unchanged or invalid values keep Apply inactive.
        string ApplyReason(string block) {
            var fieldReason = block == null
                ? CommandBand.FieldReason(null, host.Fields.Placement, host.Fields.CurrentPlacement(), CommandBand.SamePlacement)
                : null;
            return CommandBand.NumericActionReasons(block, fieldReason).Apply;
        }

        void Apply() {
            var identity = host.Selected.Identity;
            var placement = Entered(host.Fields.Placement, host.Fields.PlacementValues(), host.Selected);
            if (placement == null) {
                var problem = $"one or more position or rotation values are invalid. {WindowGuidance.EnterPlacement}";
                host.Feedback.Refuse(FeedbackPlace.Placement, "Placement", problem);
                return;
            }
            host.Edits.Edit(
                FeedbackPlace.Placement,
                "Placement",
                (session, inspection) => session.Placements.Edit(identity, placement, null, inspection, null),
                submitted: host.Fields.Placement);
        }

        static double[] EnteredRotation(double x, double y, double z) {
            var rotation = Quaternion.Euler((float)x, (float)y, (float)z);
            return new double[] { rotation.x, rotation.y, rotation.z, rotation.w };
        }
    }
}
