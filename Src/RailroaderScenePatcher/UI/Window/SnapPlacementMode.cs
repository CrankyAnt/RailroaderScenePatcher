// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // Snap placement: the user picks a track or an endpoint in the world, and Apply moves the object onto it once.
    internal sealed class SnapPlacementMode : IPlacementMode {
        const string NotPrepared = "Choose a track or endpoint and confirm it first.";
        const string ApplyTip = "Move the object once to the snap position. Rotation and binding stay.";
        const string DiscardTip = "Discard the prepared snap. The object stays where it is.";

        readonly SnapFlow snapping;
        readonly WorldInput input;
        readonly EditQueue edits;
        readonly ScenePatcherUi ui;

        internal SnapPlacementMode(SnapFlow snapping, WorldInput input, EditQueue edits, ScenePatcherUi ui) {
            this.snapping = snapping;
            this.input = input;
            this.edits = edits;
            this.ui = ui;
        }

        public string Name => "Snap";
        public string Tip => "Move the object once onto a chosen track or endpoint.";

        // The rows show the prepared snap, or the candidate the user has clicked but not confirmed.
        public void Draw(UIPanelBuilder builder, string block) {
            var prepared = snapping.Prepared;
            var choosing = snapping.Choosing && input.Selection?.Pending != null;
            var offered = choosing ? input.Selection.Find(input.Selection.Pending.Candidate) : null;
            string target;
            string next;
            if (prepared != null) {
                target = ReferenceReadout.Selection(prepared.Identity, ReferenceStatus.Observed);
                next = "Click Apply to move the object to this position.";
            } else if (offered != null) {
                target = $"Candidate: {ReferenceReadout.Selection(offered.Choice.Identity, ReferenceStatus.Observed)}";
                next = "Click Confirm to select this candidate, then click Apply to move the object.";
            } else {
                target = "None";
                next = snapping.Choosing
                    ? "Select a track or endpoint in the world."
                    : "Click Track or Node and select it in the world. Click Confirm, then Apply.";
            }
            var position = prepared == null ? "None" : String.Join(", ", prepared.Placement.Position.Select(CommandBand.Number));
            ui.Field(builder, "Target", target);
            ui.Field(builder, "Position", position);
            ScenePatcherUi.WrappedLine(builder, $"<style=Footnote>{next}</style>");
        }

        public UiAct[] Acts(string block) {
            var unavailable = block ?? (snapping.Controller == null ? "Snapping is unavailable." : null);
            var unprepared = unavailable ?? (snapping.Prepared == null ? NotPrepared : null);
            return new[] {
                ScenePatcherUi.Slot("Track", "Choose the track to snap to.", unavailable, () => Pick(SelectionKind.TrackSegment)),
                ScenePatcherUi.Slot("Node", "Choose the endpoint to snap to.", unavailable, () => Pick(SelectionKind.TrackNode)),
                ScenePatcherUi.Slot("Apply", ApplyTip, unprepared, Apply),
                ScenePatcherUi.Slot(CommandBand.DiscardPrepared, DiscardTip, unprepared, snapping.Discard, "Discard prepared snap"),
            };
        }

        void Pick(SelectionKind kind) => snapping.Begin(kind);

        void Apply() {
            var request = snapping.Prepared;
            edits.Edit(
                FeedbackPlace.Snap,
                "Physical snap",
                (session, inspection) => snapping.Controller.Apply(request),
                consumes: true);
        }
    }
}
