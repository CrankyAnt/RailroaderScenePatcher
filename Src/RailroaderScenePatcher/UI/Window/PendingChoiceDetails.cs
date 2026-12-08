// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.World;
using UI.Builder;
using UnityEngine;
using UnityEngine.EventSystems;

namespace RailroaderScenePatcher.UI.Window {
    // The pending world choice in the session details window: what is being chosen, the current candidate, and a
    // button for every other object under the click.
    internal sealed class PendingChoiceDetails {
        const int CandidateLabelLength = 60;

        readonly WorldInput input;
        readonly SnapFlow snapping;
        readonly InventoryScan scan;
        readonly PlacementGizmo placementGizmo;
        readonly Inspection inspection;
        readonly ScenePatcherUi ui;

        internal PendingChoiceDetails(
            WorldInput input, SnapFlow snapping, InventoryScan scan, PlacementGizmo placementGizmo, Inspection inspection,
            ScenePatcherUi ui) {
            this.input = input;
            this.snapping = snapping;
            this.scan = scan;
            this.placementGizmo = placementGizmo;
            this.inspection = inspection;
            this.ui = ui;
        }

        // Draws nothing while no world choice is pending.
        internal void Draw(UIPanelBuilder builder) {
            var pending = input.Selection?.Pending;
            if (pending == null) return;
            ui.Section(builder, "World choice", divider: false);
            ui.PlainLabel(builder, $"{(snapping.Choosing ? "Select physical snap target" : pending.Purpose)}.");
            if (pending.Source != null) {
                var source = ReferenceReadout.Selection(pending.Source.Identity, scan.ObservedStatus);
                ui.PlainLabel(builder, ScenePatcherUi.Breakable($"Object: {source}"));
            }
            if (pending.Problem != null) builder.AddLabel(ProblemMarkup(pending.Problem));
            var candidate = input.Selection.Find(pending.Candidate);
            if (candidate == null && pending.Offers.Count == 0) ui.Line(builder, "Select a marking or track in the world.", null, null);
            if (candidate != null) DrawCandidate(builder, pending, candidate);
            DrawOtherOffers(builder, pending);
        }

        static string ProblemMarkup(string problem) {
            var instruction = PendingSelection.IsInstruction(problem);
            return instruction ? ScenePatcherUi.Literal(problem) : ScenePatcherUi.Tint(ScenePatcherUi.Red, problem);
        }

        void DrawCandidate(UIPanelBuilder builder, PendingSelection pending, SpatialCandidate candidate) {
            var offer = candidate.Choice;
            var observation = candidate.Observation;
            var tag = CommandBand.ChoiceTag("Candidate", pending.Number(offer), pending.Offers.Count);
            var label = CommandBand.ChoiceLabel(offer.Label, pending.Offers.Select(o => o.Label), CandidateLabelLength, observation);
            builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Blue, $"{tag}: {label}"));
            ui.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.Selection(offer.Identity, ReferenceStatus.Observed)));
            ui.PlainLabel(builder, candidate.Details);
            var refusal = observation == null ? "Only a scene object can be inspected." : null;
            ui.Button(builder, "Inspect candidate", () => Inspect(observation))
                .Inactive(observation == null)
                .Tooltip("Inspect candidate", CommandBand.Tooltip("Inspect the candidate without confirming it.", refusal));
        }

        void Inspect(SceneObservation observation) {
            if (observation == null) return;
            placementGizmo.Cancel();
            inspection.Inspect(observation);
        }

        // Hovering over a button marks its object in the world.
        void DrawOtherOffers(UIPanelBuilder builder, PendingSelection pending) {
            var labels = pending.Offers.Select(offer => offer.Label).ToArray();
            foreach (var offer in pending.Offers) {
                if (ReferenceEquals(offer, pending.Candidate)) continue;
                var tag = CommandBand.ChoiceTag("Choose", pending.Number(offer), pending.Offers.Count);
                var label = CommandBand.ChoiceLabel(offer.Label, labels, observation: input.Selection.Find(offer)?.Observation);
                var button = ui.Button(builder, $"{tag}: {label}", () => pending.Choose(offer));
                button.Tooltip("Choose this candidate", ReferenceReadout.Selection(offer.Identity, ReferenceStatus.Observed));
                var hover = button.RectTransform.gameObject.AddComponent<HoverReport>();
                hover.Changed = over => {
                    if (over) pending.Highlight = offer;
                    else if (ReferenceEquals(pending.Highlight, offer)) pending.Highlight = null;
                };
            }
        }
    }

    // Tells when the pointer enters and leaves a control; a control that is switched off counts as left.
    internal sealed class HoverReport : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler {
        internal Action<bool> Changed;
        bool over;

        public void OnPointerEnter(PointerEventData data) {
            over = true;
            Changed?.Invoke(true);
        }

        public void OnPointerExit(PointerEventData data) {
            Leave();
        }

        void OnDisable() {
            Leave();
        }

        void Leave() {
            if (!over) return;
            over = false;
            Changed?.Invoke(false);
        }
    }
}
