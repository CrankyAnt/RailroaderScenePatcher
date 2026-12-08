// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Panels;
using RailroaderScenePatcher.World;

namespace RailroaderScenePatcher.UI.Window {
    // The footer while a world choice is pending: the message that says what to click and which candidate is
    // offered, and the actions that confirm or cancel the choice.
    internal sealed class PendingChoiceFooter {
        const string ConfirmTip = "Confirm the current candidate. This leaves the scene unchanged.";
        const string DetailsTip = "Show or hide details about the current candidate in the message area.";
        const string Paused = " Map Editor selection is paused. Click Cancel to resume it.";

        readonly WorldChoice choice;
        readonly WorldInput input;
        readonly CrossingConnectionsPanel crossingConnections;
        readonly SnapFlow snapping;
        readonly GuidedTaskPanel guided;
        readonly InventoryScan scan;

        internal PendingChoiceFooter(
            WorldChoice choice, WorldInput input, CrossingConnectionsPanel crossingConnections, SnapFlow snapping, GuidedTaskPanel guided,
            InventoryScan scan) {
            this.choice = choice;
            this.input = input;
            this.crossingConnections = crossingConnections;
            this.snapping = snapping;
            this.guided = guided;
            this.scan = scan;
        }

        // Whether the message also shows the candidate's kind and details. Starts over with every world choice.
        internal bool ShowsDetails { get; private set; }

        internal void ChoiceEnded() {
            ShowsDetails = false;
        }

        // An empty map is a plain fact, not a failure, so its line keeps the neutral status style.
        internal string SelectionProblemMarkup {
            get {
                var problem = choice.Problem;
                var plainFact = problem == CommandBand.NothingToSelect;
                return plainFact ? ScenePatcherUi.Literal(problem) : ScenePatcherUi.Tint(ScenePatcherUi.Red, problem);
            }
        }

        internal string Message(PendingSelection pending) {
            var candidate = input.Selection.Find(pending.Candidate);
            var paused = pending.InspectOnly ? "" : ScenePatcherUi.Literal(Paused);
            var inputProblem = input.Blocker.WorldInputProblem;
            var blocker = inputProblem == null ? "" : $" {ScenePatcherUi.Tint(ScenePatcherUi.Red, inputProblem)}";
            var selectionError = choice.Problem == null ? "" : $" {SelectionProblemMarkup}";
            var candidateLine = candidate == null ? "" : CandidateLine(pending, candidate);
            var details = candidate != null && ShowsDetails ? CandidateDetails(candidate) : "";
            return $"{Intro(pending)}{paused}{ProblemMarkup(pending)}{blocker}{selectionError}{candidateLine}{details}";
        }

        internal UiAct[] Acts(PendingSelection pending) {
            var candidate = input.Selection.Find(pending.Candidate);
            var none = candidate == null ? "Click a marking or track in the world first." : null;
            var detailsReason = CommandBand.CandidateDetailsReason(pending.Offers.Count);
            return new[] {
                ScenePatcherUi.Slot("Confirm", ConfirmTip, none, choice.Confirm),
                ScenePatcherUi.Slot("Cancel", "Cancel the world choice.", null, choice.Cancel),
                ScenePatcherUi.Slot("Focus", "Move the camera to the candidate.", none, () => Focus(candidate)),
                ScenePatcherUi.Slot("Details", DetailsTip, detailsReason, () => ShowsDetails = !ShowsDetails, "Candidate details"),
            };
        }

        // With several objects under the click, the message counts them and says how to choose from the list.
        string Intro(PendingSelection pending) {
            if (!pending.ListOpen) return ScenePatcherUi.Literal($"{Purpose(pending)} in the world.");
            var count = ScenePatcherUi.Tint(ScenePatcherUi.Blue, $"{pending.OfferCountText} ");
            return $"{count}{ScenePatcherUi.Literal(pending.OfferListInstruction)}";
        }

        string Purpose(PendingSelection pending) {
            if (crossingConnections.Choosing.HasValue) return pending.Purpose;
            if (snapping.Choosing) return "Choose the snap target";
            return pending.Kind switch {
                SelectionKind.SceneObject => "Choose an object",
                SelectionKind.TrackSegment => "Choose a track",
                _ => "Choose an endpoint",
            };
        }

        // An instruction reads as plain text; anything else is a problem and shows in red.
        static string ProblemMarkup(PendingSelection pending) {
            var problem = pending.Problem;
            if (problem == null || problem == PendingSelection.SeveralOffers) return "";
            var instruction = PendingSelection.IsInstruction(problem);
            return $" {(instruction ? ScenePatcherUi.Literal(problem) : ScenePatcherUi.Tint(ScenePatcherUi.Red, problem))}";
        }

        string CandidateLine(PendingSelection pending, SpatialCandidate candidate) {
            var noun = pending.Kind == SelectionKind.SceneObject ? "Object" : "Candidate";
            var offer = candidate.Choice;
            var line = CommandBand.ChoiceLine(noun, pending.Number(offer), pending.Offers.Count, offer.Identity);
            var choiceMarkup = ScenePatcherUi.Tint(ScenePatcherUi.Blue, ScenePatcherUi.Breakable(line));
            return $"\n{choiceMarkup}{ScenePatcherUi.Literal(NextStep(pending))}";
        }

        string NextStep(PendingSelection pending) {
            if (snapping.Choosing) {
                return guided.Enabled
                    ? " Click Confirm to choose this target, then click Next to review the snap."
                    : " Click Confirm to choose this target. Click Apply to move the object.";
            }
            return pending.InspectOnly ? " Click Confirm to inspect this object." : " Click Confirm to select this target.";
        }

        string CandidateDetails(SpatialCandidate candidate) {
            var details = "";
            var observation = candidate.Observation;
            if (observation != null) {
                var standsAlone = ObjectGroups.StandsAlone(scan.Inventory?.Entries, observation);
                var family = CommandBand.ShownFamily(observation, standsAlone);
                details += $"\n{ScenePatcherUi.Literal(observation.Active ? family : $"{family} (inactive)")}";
            }
            if (!String.IsNullOrEmpty(candidate.Details)) details += $"\n{ScenePatcherUi.Literal(candidate.Details)}";
            return details;
        }

        void Focus(SpatialCandidate candidate) {
            try {
                if (candidate != null) CameraFocus.JumpTo(candidate.Position);
            } catch (Exception e) {
                choice.Fail($"Camera focus unavailable: {PatcherLog.Reason(e, useBaseException: true)}");
            }
        }
    }
}
