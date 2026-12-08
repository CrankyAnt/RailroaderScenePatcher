// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Session;
using TMPro;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // The Connections tab of a starter placement marker: the track location where the start setup places the front
    // of the marker's car cut, and whether the cut starts derailed.
    internal sealed class StarterLocation : ITrackConnection {
        const string PickTip = "Click the track where the front of the car cut belongs and confirm the segment. " +
            "The fields take the segment and the distance of the click from end a.";
        const string LocationTip = "The front of the car cut starts at this track location. The cut extends toward the end " +
            "you enter (a or b). When you click Set, the patcher uses the game's placement rule to check this cut with " +
            "the setup's other cuts.";
        const string WreckTip = "Start this car cut derailed. To remove the mod's value, choose the setting the car cut has " +
            "without this mod.";
        const string SetTip = "Set where the front of the car cut starts. The patcher checks the whole cut first. " +
            "The marker object stays in place.";
        const string ClearTip = "Clear this mod's track location to restore the marker's location without it.";

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly InspectedEdits inspectedEdits;
        readonly ModChangeState modChanges;
        readonly ConnectionsTab tab;

        internal StarterLocation(
            PatcherBehaviour host, ScenePatcherUi ui, InspectedEdits inspectedEdits, ModChangeState modChanges, ConnectionsTab tab) {
            this.host = host;
            this.ui = ui;
            this.inspectedEdits = inspectedEdits;
            this.modChanges = modChanges;
            this.tab = tab;
        }

        public void Draw(UIPanelBuilder builder) {
            var selected = host.Inspected.Row;
            var block = host.Blocks.EditBlock();
            ui.Section(builder, "Place on the track");
            ui.ActionRow(builder, ReplacementActs(), null);
            ui.Section(builder, "Track location");
            var fields = host.Fields.Binding;
            var labels = ConnectionsTab.LocationLabels;
            ui.ValueRow(builder, "Track location", "m", labels, fields, 0, block, LocationTip, column => column == 2);
            ui.DrawBindingProposal(builder, fields, block);
            ui.CurrentMarkerBinding(builder, "Current track location");
            foreach (var reference in selected.ConnectionReferences) {
                ui.ReferenceField(builder, reference);
            }
            host.MarkerIds.Draw(builder);
            ui.Section(builder, "Starting cars");
            DrawWreck(builder, selected.Identity, inspectedEdits.Unavailable(SupportedEdits.Wreck) ?? block);
            StarterReaders.DrawUsedBy(ui, builder, selected);
        }

        public UiAct[] ReplacementActs() {
            var selected = host.Inspected.Row;
            var busy = host.Blocks.EditBlock() ?? tab.WorldPickBlock;
            var pick = ScenePatcherUi.Slot(
                "Segment", PickTip, busy, () => host.Choice.Begin(SelectionKind.TrackSegment, selected), "Place on a segment");
            return new[] { pick };
        }

        public TrackLocationRow LocationActs(string block) {
            var identity = host.Inspected.Row?.Identity;
            var set = ScenePatcherUi.Typed(ScenePatcherUi.Slot("Set", SetTip, null, Apply, "Set track location"), () => SetReason(block));
            // The setup can't place its cars without the location, so Detach only shows why it is refused.
            var detach = ScenePatcherUi.Slot(
                "Detach",
                "Detach the marker from its track.",
                block ?? StarterPlacements.NoDetach,
                () => { },
                "Detach track location");
            var hasValue = modChanges.Holds(identity, session => session.HasStarterTrack(identity));
            var cannotClear = block ?? CommandBand.ClearLocationReason(hasValue);
            var clear = ScenePatcherUi.Slot(CommandBand.ClearLocation, ClearTip, cannotClear, () => Clear(identity));
            var pick = tab.PickedSegmentAct(
                block, "Restore the current track location in the fields.", "Choose a segment with Segment and confirm it first.");
            return new TrackLocationRow(set, detach, clear, pick);
        }

        // Follows the fields as the user types: unchanged or invalid values keep Set inactive.
        string SetReason(string block) {
            var current = host.Fields.CurrentBinding();
            return CommandBand.FieldReason(block, host.Fields.Binding, current, CommandBand.SameLocation, CommandBand.BindingIds);
        }

        // The toggle shows the setting in the scene, and a change of it is an edit.
        void DrawWreck(UIPanelBuilder builder, TargetIdentity identity, string block) {
            var row = builder.HStack(parts => {
                parts.AddToggle(() => host.Starter.Wreck() == true, wreck => SetWreck(identity, wreck), block == null);
                parts.AddLabel("Start derailed");
            }).Height(ScenePatcherUi.RowHeight);
            if (block != null) {
                foreach (var text in row.GetComponentsInChildren<TMP_Text>(true)) {
                    text.alpha = CommandBand.InactiveAlpha;
                }
            }
            row.Tooltip("Start derailed", CommandBand.Tooltip(WreckTip, block));
        }

        void SetWreck(TargetIdentity identity, bool wreck) {
            host.Edits.Edit(
                FeedbackPlace.Wreck,
                CommandBand.WreckAction(wreck),
                (session, inspection) => session.Starters.SetWreck(identity, wreck, inspection));
        }

        void Apply() {
            var identity = host.Inspected.Row.Identity;
            var location = EnteredEditValues.TrackLocation(host.Fields.Binding);
            if (location == null) {
                host.Feedback.Refuse(FeedbackPlace.Binding, "Track location", ConnectionsTab.InvalidLocation);
                return;
            }
            host.Edits.Edit(
                FeedbackPlace.Binding,
                CommandBand.StarterAction(location.Segment, location.End, location.Distance),
                (session, inspection) => session.Starters.Place(identity, location, inspection),
                consumes: true,
                submitted: host.Fields.Binding);
        }

        void Clear(TargetIdentity identity) {
            host.Edits.Edit(
                FeedbackPlace.Binding,
                "Clearing the track location's mod value",
                (session, inspection) => session.Starters.ClearTrack(identity, inspection));
        }
    }
}
