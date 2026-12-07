// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using TMPro;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // The Connections tab of an object with a marker: the track location its marker is registered at. A crossing pad
    // is rebuilt at that location; a track marker or milepost stays where it is. An object without a binding of its
    // own shows only the bindings the inventory observed.
    internal sealed class MarkerBindingSection : ITrackConnection {
        const string PadLocationTip = "Click Set to rebuild the visible pad at the entered track location. The scene object's " +
            "position stays the same. Enter a or b in End. Enter the distance from that end in meters. The patcher saves the " +
            "distance from end a. You can also drag the gizmo to move the pad along the segment.";
        const string MarkerLocationTip = "The marker's registered track location. Enter a or b in End. " +
            "Changing the binding leaves the object in place.";
        const string PadSetTip = "Register the pad's marker at the entered track location and regenerate the pad there.";
        const string MarkerSetTip = "Register the marker at the entered track location. The object does not move.";
        const string PadNoDetach = "A crossing pad can't be detached. To hide it, disable it on the Object tab.";
        const string ClearTip = "Clear this mod's binding to restore the marker's binding without this setting.";
        const string NoBindingOfItsOwn = "This object doesn't take a track binding. " +
            "Replacement targets are only for crossing pads, track markers, and mileposts.";
        const string PickTip = "Select a track segment in the world and click Confirm.";

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly InspectorLayout inspector;
        readonly ConnectionsTab tab;
        readonly PadLengthRow padLength;

        internal MarkerBindingSection(PatcherBehaviour host, ScenePatcherUi ui, InspectorLayout inspector, ConnectionsTab tab) {
            this.host = host;
            this.ui = ui;
            this.inspector = inspector;
            this.tab = tab;
            padLength = new PadLengthRow(host, ui, inspector);
        }

        // True for the families whose marker the patcher can bind to a track location.
        internal bool HoldsBinding => SupportedEdits.HoldsBinding(host.Selected?.Family);

        // Why the binding can't be edited now; never null for an object the patcher can't bind.
        internal string Unavailable() => inspector.Edits.Unavailable(SupportedEdits.Binding) ?? CommandBand.NoTrackBinding;

        public void Draw(UIPanelBuilder builder) {
            var selected = host.Selected;
            if (HoldsBinding) DrawBinding(builder);
            if (IsPad) padLength.Draw(builder);
            if (IsMarker) host.MarkerIds.Draw(builder);
            var others = selected.Bindings.Where(line => !IsMarkerLine(line) && !StarterReaders.IsReader(line));
            // An object that only reads a marker shows that marker's binding among what was observed.
            var readsMarker = !HoldsBinding && selected.MarkerId != null;
            var markerBinding = readsMarker ? (Action)(() => ui.CurrentMarkerBinding(builder, "Track binding")) : null;
            ui.ObservedBindings(builder, selected.ConnectionReferences, others, showNoneIfEmpty: true, beforeReferences: markerBinding);
        }

        public UiAct[] ReplacementActs() {
            var selected = host.Selected;
            var reason = ReplacementBlock(selected);
            var purpose = IsMarker ? TrackPickPurpose.MarkerBinding : TrackPickPurpose.Other;
            var pickObject = ScenePatcherUi.Slot(
                "Object",
                "Select a replacement object in the world and click Confirm.",
                reason,
                () => host.Choice.Begin(SelectionKind.SceneObject, selected),
                "Replacement object");
            var pickSegment = ScenePatcherUi.Slot(
                "Segment",
                PickTip,
                reason,
                () => host.Choice.Begin(SelectionKind.TrackSegment, selected, trackPurpose: purpose),
                "Replacement segment");
            var pickNode = ScenePatcherUi.Slot(
                "Node",
                "Select a track node in the world and click Confirm.",
                reason,
                () => host.Choice.Begin(SelectionKind.TrackNode, selected),
                "Replacement node");
            // A crossing pad is bound only to track, so no scene object can stand in for its binding.
            return IsPad ? new[] { pickSegment, pickNode } : new[] { pickObject, pickSegment, pickNode };
        }

        public TrackLocationRow LocationActs(string block) {
            var identity = host.Selected?.Identity;
            var pad = IsPad;
            var unavailable = IsMarker || host.Selected == null ? block : Unavailable();
            var set = ScenePatcherUi.Typed(
                ScenePatcherUi.Slot("Set", pad ? PadSetTip : MarkerSetTip, null, Apply, "Set binding"),
                () => SetReason(unavailable));
            var detach = ScenePatcherUi.Slot(
                "Detach",
                "Detach the marker from its track.",
                unavailable ?? NoDetachReason(pad),
                () => Detach(identity),
                "Detach binding");
            var cannotClear = unavailable ?? CommandBand.ClearBindingReason(HasValue(identity));
            var clear = ScenePatcherUi.Slot(CommandBand.ClearBinding, ClearTip, cannotClear, () => Clear(identity));
            var pick = tab.PickedSegmentAct(
                unavailable, "Restore the current binding in the fields.", "Choose a replacement segment and confirm it first.");
            return new TrackLocationRow(set, detach, clear, pick);
        }

        // Registers the marker at the entered track location. Also the end of a drag of the pad along its segment.
        internal void Apply() {
            var identity = host.Selected.Identity;
            var entered = EnteredEditValues.TrackLocation(host.Fields.Binding);
            if (entered == null) {
                host.Feedback.Refuse(FeedbackPlace.Binding, "Track binding", ConnectionsTab.InvalidLocation);
                return;
            }
            var location = host.PadBinding.StoredBinding(entered);
            var binding = MarkerBinding.At(location);
            host.Edits.Edit(
                FeedbackPlace.Binding,
                CommandBand.BindingAction(location.Segment, location.End, location.Distance),
                (session, inspection) => session.Settings.Bind(identity, binding, inspection),
                consumes: true,
                submitted: host.Fields.Binding);
        }

        // The marker's own lines show in the binding section, not among the observed bindings.
        static bool IsMarkerLine(string bindingLine) => bindingLine.StartsWith("Marker", StringComparison.Ordinal);

        string Structure => host.Selected?.Identity.Structure;

        bool IsPad => Structure == CrossingPadScene.Structure;

        // The structures that hold a marker of their own.
        bool IsMarker => IsPad || Structure == TrackMarkerScene.Structure || Structure == MilepostScene.Structure;

        void DrawBinding(UIPanelBuilder builder) {
            var pad = IsPad;
            var block = IsMarker ? host.Blocks.EditBlock() : Unavailable();
            var fields = host.Fields.Binding;
            ui.Section(builder, "Replacement targets");
            ui.ActionRow(builder, ReplacementActs(), null);
            ui.Section(builder, pad ? "Crossing pad binding" : "Track binding");
            ui.ValueRow(
                builder, "Track location", "m", ConnectionsTab.LocationLabels, fields, 0, block,
                pad ? PadLocationTip : MarkerLocationTip, column => column == 2, pad ? DrawSegmentLength : (Action<UIPanelBuilder>)null);
            if (pad) DrawPadNotes(builder);
            ui.DrawBindingProposal(builder, fields, block);
            ui.CurrentMarkerBinding(builder, pad ? "Track binding" : null);
        }

        // Which end the pad's distance counts from, kept current while the user types, and the state of the pad's gizmo.
        void DrawPadNotes(UIPanelBuilder builder) {
            var endNote = ui.Line(builder, Footnote(host.PadBinding.PadEndNoteNow()), null, null);
            host.PadBinding.SetPadEndNote(endNote.GetComponentInChildren<TMP_Text>(true));
            if (host.PadBinding.Shown) ScenePatcherUi.WrappedLine(builder, Footnote(CommandBand.PadGizmoState(false)));
        }

        static string Footnote(string text) => $"<style=Footnote>{ScenePatcherUi.Literal(text)}</style>";

        // The length of the entered segment, beside the row's caption and kept current while the user types.
        void DrawSegmentLength(UIPanelBuilder row) {
            var markup = $"<style=FieldLabel>{ScenePatcherUi.Literal(host.PadBinding.SegmentLengthNow() ?? "")}</style>";
            var label = row.AddLabel(markup, text => text.verticalAlignment = VerticalAlignmentOptions.Bottom);
            label.Tooltip("Segment length", CommandBand.SegmentLengthTip);
            host.PadBinding.SetSegmentLengthText(label.GetComponentInChildren<TMP_Text>(true));
            ui.AddTyped(host.PadBinding.ShowSegmentLength);
        }

        string ReplacementBlock(SceneObservation selected) {
            if (selected.FamilyId == FamilyId.StarterPlacement) return "Set this marker's track location with Set track location.";
            if (IsMarker) return tab.WorldPickBlock;
            return HoldsBinding ? Unavailable() : NoBindingOfItsOwn;
        }

        // Follows the fields as the user types: unchanged or invalid values keep Set inactive.
        string SetReason(string unavailable) {
            var current = host.Fields.CurrentBinding();
            return CommandBand.FieldReason(unavailable, host.Fields.Binding, current, CommandBand.SameBinding, CommandBand.BindingIds);
        }

        string NoDetachReason(bool pad) {
            if (pad) return PadNoDetach;
            return host.Fields.CurrentBinding()[0].Length == 0 ? CommandBand.AlreadyDetached : null;
        }

        bool HasValue(TargetIdentity identity) => inspector.ModChanges.Holds(identity, session => session.HasTrackBinding(identity));

        void Detach(TargetIdentity identity) {
            host.Edits.Edit(
                FeedbackPlace.Binding,
                "Track detachment",
                (session, inspection) => session.Settings.Bind(identity, MarkerBinding.Detached, inspection));
        }

        void Clear(TargetIdentity identity) {
            host.Edits.Edit(
                FeedbackPlace.Binding,
                "Clearing the binding's mod value",
                (session, inspection) => session.Settings.Bind(identity, null, inspection));
        }
    }
}
