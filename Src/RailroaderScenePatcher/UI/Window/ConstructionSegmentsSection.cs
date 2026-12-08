// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Session;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // The Connections tab of a construction controller: the track segments whose construction state decides which
    // bridge parts the game shows.
    internal sealed class ConstructionSegmentsSection : ITrackConnection {
        const string Action = "Construction segments";
        const string PickTip = "Select a track segment in the world and click Confirm. Click Picked to add it to the " +
            "construction segments that control which bridge parts the game shows.";
        const string FieldTip = "The game uses these segments' construction state to show or hide bridge parts. " +
            "Enter segment IDs separated by commas and click Set. The bridge stays in place.";
        const string SetTip = "Use the entered segments' construction state to show or hide bridge parts. The bridge stays in place.";
        const string ClearTip = "Clear this mod's construction segments to restore the segments the bridge uses without this setting.";
        const string PickedTip = "Add the confirmed segment to the segments field and remove segments that no longer exist.";
        const string NoIds = "the segment ID list is empty. Enter at least one segment ID.";

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly ModChangeState modChanges;
        readonly ConnectionsTab tab;

        internal ConstructionSegmentsSection(PatcherBehaviour host, ScenePatcherUi ui, ModChangeState modChanges, ConnectionsTab tab) {
            this.host = host;
            this.ui = ui;
            this.modChanges = modChanges;
            this.tab = tab;
        }

        public void Draw(UIPanelBuilder builder) {
            var selected = host.Inspected.Row;
            var block = host.Blocks.EditBlock();
            ui.Section(builder, "Replacement targets");
            ui.ActionRow(builder, ReplacementActs(), null);
            ui.Section(builder, "Construction segments");
            ui.PlainLabel(builder, CommandBand.ConstructionSegmentsEffect);
            ui.ValueRow(builder, "Segments", null, new[] { "IDs" }, host.Fields.Segments, 0, block, FieldTip, column => false);
            var bindings = selected.Bindings.Where(line => !StarterReaders.IsReader(line));
            ui.ObservedBindings(builder, selected.ConnectionReferences, bindings, showNoneIfEmpty: true);
        }

        public UiAct[] ReplacementActs() {
            var selected = host.Inspected.Row;
            var busy = host.Blocks.EditBlock() ?? tab.WorldPickBlock;
            var pick = ScenePatcherUi.Slot(
                "Segment",
                PickTip,
                busy,
                () => host.Choice.Begin(SelectionKind.TrackSegment, selected, trackPurpose: TrackPickPurpose.ConstructionBinding),
                "Replacement segment");
            return new[] { pick };
        }

        public TrackLocationRow LocationActs(string block) {
            var identity = host.Inspected.Row?.Identity;
            var current = host.Fields.CurrentSegments();
            var set = ScenePatcherUi.Typed(
                ScenePatcherUi.Slot("Set", SetTip, null, Apply, "Set construction segments"),
                () => CommandBand.SegmentsReason(block, host.Fields.Segments[0], current));
            var detach = ScenePatcherUi.Slot(
                "Detach",
                "Detach the construction from its segments.",
                block ?? CommandBand.SegmentDetachReason,
                () => { },
                "Detach construction segments");
            var hasValue = modChanges.Holds(identity, session => session.HasConstructionSegments(identity));
            var cannotClear = block ?? CommandBand.ClearSegmentsReason(hasValue);
            var clear = ScenePatcherUi.Slot(CommandBand.ClearSegments, ClearTip, cannotClear, () => Clear(identity));
            return new TrackLocationRow(set, detach, clear, PickedAct(block));
        }

        UiAct PickedAct(string block) {
            var confirmed = tab.ConfirmedChoice();
            var isSegment = confirmed != null && confirmed.Kind == SelectionKind.TrackSegment;
            var reason = block ?? (isSegment ? null : "Click Segment to choose a segment, then confirm it.");
            return ScenePatcherUi.Slot("Picked", PickedTip, reason, () => {
                var missing = host.Inspected.Row?.MissingConstructionSegments;
                host.Fields.Segments[0] = CommandBand.AddSegment(host.Fields.Segments[0], confirmed.Identifier, missing);
                ui.FieldsChanged();
            }, "Picked segment");
        }

        void Apply() {
            var identity = host.Inspected.Row.Identity;
            var ids = CommandBand.SegmentIds(host.Fields.Segments[0]);
            if (ids.Count == 0) {
                host.Feedback.Refuse(FeedbackPlace.Segments, Action, NoIds);
                return;
            }
            host.Edits.Edit(
                FeedbackPlace.Segments,
                Action,
                (session, inspection) => session.Settings.SetConstructionSegments(identity, ids, inspection, detach: false),
                consumes: true,
                submitted: host.Fields.Segments);
        }

        void Clear(TargetIdentity identity) {
            host.Edits.Edit(
                FeedbackPlace.Segments,
                "Clearing the construction segments value",
                (session, inspection) => session.Settings.SetConstructionSegments(identity, null, inspection, detach: false));
        }
    }
}
