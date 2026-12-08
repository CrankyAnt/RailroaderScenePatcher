// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Panels {
    internal sealed class GuidedTaskPanel {
        internal const string GuidedPlace = "Guided task";
        const string GuidedRecovery = "Click Target to discard the draft. Click Refresh, then inspect the object and start again.";
        const string GuidedValuesRecovery = "Click Back to correct the values or click Target to start again.";
        const string InvalidPlacement = "One or more position or rotation values are invalid. ";
        const string InvalidTrackLocation = "One or more track location values are missing or invalid. ";

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly GuidedTaskState guided = new GuidedTaskState();
        readonly UIState<string> guidedTab = new UIState<string>("Target");
        InspectedTarget guidedInspection;
        string[] guidedFields = Array.Empty<string>(), guidedBefore = Array.Empty<string>();
        double[] guidedPlacement;
        SnapRequest guidedSnap;
        string guidedInspectorTab;
        ConfirmedSelection choiceBeforeGuided;

        internal GuidedTaskPanel(PatcherBehaviour host, ScenePatcherUi ui) {
            this.host = host;
            this.ui = ui;
        }

        internal bool Enabled => guided.Enabled;
        internal GuidedTaskStep Step => guided.Step;
        internal GuidedTaskKind? Kind => guided.Kind;
        internal string Message => guided.Message;
        internal string Recovery => guided.Recovery;
        internal string[] DraftFields => guidedFields;
        internal bool SnapValues => guided.Step == GuidedTaskStep.Values && guided.Kind == GuidedTaskKind.Snap;
        internal bool TrackValues => guided.Step == GuidedTaskStep.Values
            && (guided.Kind == GuidedTaskKind.Binding || guided.Kind == GuidedTaskKind.StarterPlacement);
        internal string FeedbackView() => $"{GuidedPlace}/{guided.Step}";

        internal bool Select(SceneObservation observation) {
            if (guided.Select(observation)) return true;
            host.Feedback.Report(GuidedPlace, guided.Message);
            host.Window.Presentation?.RequestRefresh();
            return false;
        }

        internal void Open() {
            if (guided.Enabled) return;
            KeepInspectorReturn();
            EndInspectorWork();
            guided.Open();
            host.Feedback.View(FeedbackView());
        }

        void KeepInspectorReturn() {
            guidedInspectorTab = host.Inspector.ActiveTab;
            choiceBeforeGuided = host.Input.Selection?.Confirmed;
        }

        void EndInspectorWork() {
            host.PlacementGizmo.Cancel();
            host.Snapping.Clear();
            if (host.Input.Selection?.Pending != null) host.Choice.Cancel();
            host.Edits.CancelRequest("you switched to Guided before the action could run");
        }

        internal void Cancel() {
            if (guidedInspectorTab != null) {
                if (!ReferenceEquals(host.Input.Selection?.Confirmed, choiceBeforeGuided)) ReleaseChoice();
                else if (host.Input.Selection?.Pending != null) host.Choice.Cancel();
                else host.Snapping.Clear();
                host.Inspector.ActiveTab = guidedInspectorTab;
                host.Feedback.View(host.Inspector.FeedbackView(), preserve: true);
            }
            guidedInspectorTab = null;
            choiceBeforeGuided = null;
            guided.Cancel();
            ClearDraft();
        }

        void ClearDraft() {
            guidedInspection = null;
            guidedSnap = null;
            guidedFields = guidedBefore = Array.Empty<string>();
            guidedPlacement = null;
        }

        internal void Leave() {
            if (!guided.Enabled) return;
            host.Edits.CancelRequest("you cancelled the guided task before the action could run");
            Cancel();
            host.Fields.ReadPlacement();
        }

        void ReleaseChoice() {
            if (host.Input.Selection?.Pending != null) host.Choice.Cancel();
            host.Input.Selection?.Consume();
            host.Snapping.Clear();
            host.Picked.Clear();
        }

        internal static string Name(GuidedTaskKind kind) => kind switch {
            GuidedTaskKind.Placement => "Move or rotate",
            GuidedTaskKind.Snap => "Snap to track or endpoint",
            GuidedTaskKind.Activity => "Enable or disable",
            GuidedTaskKind.Binding => "Set track binding",
            GuidedTaskKind.DetachBinding => "Detach track binding",
            GuidedTaskKind.MarkerId => "Set replacement ID",
            GuidedTaskKind.Wreck => "Start derailed",
            _ => "Place starter on track",
        };

        internal string Block(GuidedTaskKind kind) {
            var selected = host.Inspected.Row;
            if (selected == null) return "Inspect an object first.";
            var editBlock = host.Inspected.IsStarter ? host.Blocks.StarterEditBlock() : host.Blocks.EditBlock();
            var block = editBlock ?? GuidedTaskState.TargetBlock(kind, selected.Identity);
            if (block != null) return block;
            switch (kind) {
                case GuidedTaskKind.Placement: return host.Inspector.InspectedEdits.Unavailable(SupportedEdits.Move);
                case GuidedTaskKind.Snap:
                    var snapping = host.Snapping.Controller == null ? "Snapping is unavailable." : null;
                    return host.Inspector.InspectedEdits.Unavailable(SupportedEdits.Move) ?? snapping;
                case GuidedTaskKind.Activity: return host.Inspector.InspectedEdits.Unavailable(SupportedEdits.Activity);
                case GuidedTaskKind.StarterPlacement:
                    return host.Inspected.IsStarter ? null : "This object is not a starter placement marker.";
                case GuidedTaskKind.Wreck:
                    var readers = selected.Bindings.Where(StarterReaders.IsReader).ToArray();
                    return CommandBand.WreckTaskReason(host.Inspected.IsStarter, NativeSceneObjects.StartersError, readers);
                case GuidedTaskKind.MarkerId: return host.MarkerIds.MarkerIdBlock();
                case GuidedTaskKind.DetachBinding:
                    if (host.Inspected.IsPad) return "A crossing pad can't be detached. Disable it on the Object tab to hide it.";
                    if (host.Inspected.IsStarter) return StarterPlacements.NoDetach;
                    var marker = selected.Identity.Structure == TrackMarkerScene.Structure;
                    return marker ? null : host.Inspector.InspectedEdits.BindingUnavailable();
                default: return GuidedTaskState.BindingTaskBlock(selected, host.Inspector.InspectedEdits.BindingUnavailable);
            }
        }

        internal void Start(GuidedTaskKind kind) {
            var reason = Block(kind);
            if (reason != null) {
                host.Feedback.Refuse(GuidedPlace, Name(kind), reason);
                return;
            }
            var fromInspector = !guided.Enabled;
            if (fromInspector) EndInspectorWork();
            host.Edits.Queue(GuidedPlace, "Target", pin => {
                try {
                    guidedInspection = pin(host.Inspected.Row);
                    guidedInspection.Validate(host.World.Capabilities, host.Inspected.Row.Identity, host.Inspected.Row.Handle);
                    guidedPlacement = host.Fields.PlacementValues();
                    if (guidedPlacement == null) throw new InvalidOperationException("This object has no placement.");
                    guidedBefore = kind switch {
                        GuidedTaskKind.Placement or GuidedTaskKind.Snap => host.Fields.CurrentPlacement(),
                        GuidedTaskKind.Activity => new[] { ObjectActivity.Own(host.Inspected.Row) ? "Yes" : "No" },
                        GuidedTaskKind.MarkerId => new[] { host.MarkerIds.CurrentMarkerId() },
                        GuidedTaskKind.Wreck => new[] { host.Starter.CurrentWreck() },
                        _ => host.Fields.CurrentBinding(),
                    };
                    if (fromInspector) KeepInspectorReturn();
                    guided.Start(kind, host.Inspected.Row, guidedBefore);
                    host.Feedback.View(FeedbackView());
                    guidedFields = guided.Draft;
                    guidedSnap = null;
                } catch (Exception e) { host.Feedback.Refuse(GuidedPlace, "Target", PatcherLog.Reason(e, useBaseException: true)); }
                host.Window.Presentation?.RequestRefresh();
            });
        }

        internal void DrawProblemTasks(UIPanelBuilder builder) {
            var selected = host.Inspected.Row;
            if (CommandBand.OffersConstructionRepair(selected.ProblemDetails)) {
                ui.ProblemButton(builder, CommandBand.RepairConstructionSegments,
                        () => host.Inspector.ActiveTab = ScenePatcherUi.ConnectionsTab)
                    .Tooltip(CommandBand.RepairConstructionSegments, CommandBand.RepairConstructionSegmentsTip);
            }
            if (!CommandBand.OffersBindingRepair(selected.ProblemDetails)) return;
            var kind = host.Inspected.IsStarter ? GuidedTaskKind.StarterPlacement : GuidedTaskKind.Binding;
            var reason = Block(kind);
            ui.ProblemButton(builder, "Repair with guided task", () => Start(kind)).Inactive(reason != null)
                .Tooltip("Repair with guided task",
                    CommandBand.Tooltip("Start a guided task to repair this track binding problem.", reason));
        }

        internal void Draw(UIPanelBuilder builder) {
            guidedTab.Value = guided.Step == GuidedTaskStep.Applied ? "Apply" : guided.Step.ToString();
            builder.AddTabbedPanels(guidedTab, tabs => {
                foreach (var name in new[] { "Target", "Values", "Review", "Apply" })
                    tabs.AddTab(name, name, DrawBody);
            });
        }

        void DrawBody(UIPanelBuilder builder) {
            ui.ScrollBody(builder, ScenePatcherUi.TabBodyMinimumHeight, body => {
                var task = guided.Kind == null ? "Choose one task for the inspected object."
                    : ScenePatcherUi.Literal(Name(guided.Kind.Value));
                body.AddLabel($"<style=Footnote>{task}</style>")
                    .TextWrap(TMPro.TextOverflowModes.Ellipsis, TMPro.TextWrappingModes.Normal).Height(32);
                if (guided.Step == GuidedTaskStep.Target) {
                    foreach (var kind in GuidedTaskState.Tasks) {
                        var reason = Block(kind);
                        ui.Button(body, Name(kind), () => Start(kind)).Inactive(reason != null)
                            .Tooltip(Name(kind), CommandBand.Tooltip("Start this task for the inspected object.", reason));
                    }
                } else if (guided.Step == GuidedTaskStep.Values) DrawValues(body);
                else if (guided.Step == GuidedTaskStep.Review) DrawReview(body);
                else ui.PlainLabel(body, guided.AppliedText(StepOf));
            }, addMask: false);
            ui.ActionRow(builder, Array.Empty<UiAct>(), null);
        }

        HistoryStep StepOf(long state) {
            try {
                return host.Editor.Attachment?.Session.History.StepOf(state) ?? HistoryStep.Stands;
            } catch {
                return HistoryStep.Stands;
            }
        }

        long? HistoryState() {
            try {
                return host.Editor.Attachment?.Session.History.Current;
            } catch {
                return null;
            }
        }

        void DrawTarget(UIPanelBuilder builder) {
            var status = ReferenceReadout.Current(ReferenceStatus.Observed, host.Scan.Inventory?.IsStale == true);
            ui.Field(builder, "Target", ScenePatcherUi.Breakable(ReferenceReadout.Target(guided.Target.Identity, status)));
        }

        void DrawValues(UIPanelBuilder builder) {
            var choiceBlock = host.Blocks.ChoiceBlock;
            DrawTarget(builder);
            switch (guided.Kind) {
                case GuidedTaskKind.Placement:
                    for (var group = 0; group < 2; group++) {
                        ui.ValueRow(builder, CommandBand.PlacementGroups[group], CommandBand.PlacementUnits[group], CommandBand.Axes,
                            guidedFields, group * 3, choiceBlock, group == 0 ? "Map coordinates" : "Rotation in degrees", column => true);
                    }
                    break;
                case GuidedTaskKind.Snap:
                    var prepared = host.Snapping.Prepared;
                    ui.Field(builder, "Snap target", prepared == null ? "Select a track or endpoint in the world and click Confirm."
                        : ScenePatcherUi.Breakable(ReferenceReadout.Selection(prepared.Identity, ReferenceStatus.Observed)));
                    if (prepared != null) ui.Field(builder, "Position", Position(prepared));
                    break;
                case GuidedTaskKind.Activity:
                    DrawYesNo(builder, "Enabled", "Disabled");
                    break;
                case GuidedTaskKind.Wreck:
                    ui.FieldLabel(builder, "Start derailed");
                    DrawYesNo(builder, "Yes", "No");
                    ui.PlainLabel(builder, CommandBand.WreckValuesHelp);
                    break;
                case GuidedTaskKind.DetachBinding:
                    ui.PlainLabel(builder, "Remove the logical track binding without changing the object's placement or activity.");
                    break;
                case GuidedTaskKind.MarkerId:
                    host.MarkerIds.DrawRow(builder, guidedFields, choiceBlock, guided.Target?.Identity);
                    if (choiceBlock == null) ui.PlainLabel(builder, CommandBand.ReplacementIdInstruction);
                    break;
                default:
                    ui.ValueRow(builder, "Track location", "m", new[] { "Segment", "End", "Distance" }, guidedFields, 0, choiceBlock,
                        "Enter the segment ID, end a or b, and distance in meters.", column => column == 2);
                    ui.DrawBindingProposal(builder, guidedFields, choiceBlock);
                    break;
            }
        }

        void DrawYesNo(UIPanelBuilder builder, string yes, string no) =>
            ui.TwoSegmentSwitch(builder, yes, guidedFields[0] == "Yes", () => guidedFields[0] = "Yes", null,
                no, guidedFields[0] == "No", () => guidedFields[0] = "No", null, compact: true);

        ConfirmedSelection PickedTarget() {
            var choice = host.Input.Selection?.Confirmed;
            return choice?.Identity.Kind == SelectionKind.TrackSegment && ReferenceEquals(choice, host.Picked.Selection)
                && host.Picked.Location != null && choice.Source != null && guided.Target != null
                && choice.Source.Equals(SelectionIdentity.SceneObject(guided.Target.Identity)) ? choice : null;
        }

        string ValuesBlock() {
            switch (guided.Kind) {
                case GuidedTaskKind.Snap:
                    var request = guided.Step == GuidedTaskStep.Review ? guidedSnap : host.Snapping.Prepared;
                    return request == null ? "Choose a track or endpoint and click Confirm." : null;
                case GuidedTaskKind.Placement:
                    if (host.Fields.EnteredPlacement(guidedFields, guidedPlacement, guided.Target) == null)
                        return InvalidPlacement + WindowGuidance.EnterPlacement;
                    return CommandBand.FieldReason(null, guidedFields, guidedBefore, CommandBand.SamePlacement);
                case GuidedTaskKind.Binding:
                case GuidedTaskKind.StarterPlacement:
                    if (EnteredEditValues.TrackLocation(guidedFields) == null)
                        return InvalidTrackLocation + WindowGuidance.EnterTrackLocation;
                    var same = guided.Kind == GuidedTaskKind.StarterPlacement ? CommandBand.SameLocation : CommandBand.SameBinding;
                    return CommandBand.FieldReason(null, guidedFields, guidedBefore, same, CommandBand.BindingIds);
                case GuidedTaskKind.DetachBinding: return String.IsNullOrWhiteSpace(guidedBefore[0]) ? CommandBand.AlreadyDetached : null;
                case GuidedTaskKind.Activity: return CommandBand.FieldReason(null, guidedFields, guidedBefore, CommandBand.SameActivity);
                case GuidedTaskKind.Wreck: return CommandBand.FieldReason(null, guidedFields, guidedBefore, CommandBand.SameWreck);
                case GuidedTaskKind.MarkerId: return CommandBand.MarkerIdSetReason(null, guidedFields[0], guidedBefore[0]);
                default: return null;
            }
        }

        string Unchanged() {
            var follow = host.Editor.Attachment?.Session.Placements.FollowingOf(guided.Target.Identity) != null;
            var track = follow ? " The object keeps the same follow anchor at the new offset." : "";
            return guided.Kind switch {
                GuidedTaskKind.Placement => $"Activity and logical bindings.{track}",
                GuidedTaskKind.Snap => $"Rotation, activity, and logical bindings.{track}",
                GuidedTaskKind.Activity => "Placement and logical bindings.",
                GuidedTaskKind.StarterPlacement => "The marker's position and activity, the wreck setting, and other car placements.",
                GuidedTaskKind.Wreck => "Other car placements and the marker's position, activity, and track location.",
                GuidedTaskKind.MarkerId => "Placement, activity, and track binding. "
                    + "Every other scene marker that uses the old ID keeps its registration.",
                _ => host.Inspected.IsPad ? "Activity. The patcher rebuilds the pad at the new track location."
                    : "Physical placement and activity.",
            };
        }

        void DrawReview(UIPanelBuilder builder) {
            DrawTarget(builder);
            builder.HStack(row => {
                row.VStack(column => DrawSide(column, "Inspected state", guidedBefore, false)).FlexibleWidth();
                row.VStack(column => DrawSide(column, "Proposed changes", guidedFields, true)).FlexibleWidth();
            });
            ui.Field(builder, "Unchanged", Unchanged());
        }

        static string Position(SnapRequest snap) => String.Join(", ", snap.Placement.Position.Select(CommandBand.Number));

        void DrawSide(UIPanelBuilder column, string title, string[] values, bool intended) {
            ui.Section(column, title);
            DrawSummary(column, values, intended);
        }

        void DrawSummary(UIPanelBuilder builder, string[] values, bool intended) {
            var kind = guided.Kind;
            if (kind == GuidedTaskKind.Activity) {
                ui.Field(builder, "Enabled", values[0]);
                return;
            }
            if (kind == GuidedTaskKind.MarkerId) {
                var status = intended ? ReferenceStatus.Unverified : ui.MarkerIdReadoutStatus();
                var id = ReferenceReadout.Id(ReferenceKind.Marker, values[0], status, captionNamesKind: true);
                ui.Field(builder, "Marker ID", ScenePatcherUi.Breakable(id));
                return;
            }
            if (kind == GuidedTaskKind.Wreck) {
                ui.Field(builder, "Start derailed", values[0]);
                return;
            }
            if (intended && kind == GuidedTaskKind.DetachBinding) {
                ui.Field(builder, "Track binding", "Detached");
                return;
            }
            if (kind == GuidedTaskKind.Placement || kind == GuidedTaskKind.Snap) {
                var snapped = intended && kind == GuidedTaskKind.Snap;
                var position = String.Join(", ", values.Take(3));
                if (snapped) position = guidedSnap == null ? "No snap target" : Position(guidedSnap);
                ui.Field(builder, "Position X, Y, Z (m)", position);
                ui.Field(builder, "Rotation X, Y, Z (deg)", String.Join(", ", values.Skip(3)));
                if (snapped) {
                    var snapTarget = ReferenceReadout.Selection(guidedSnap?.Identity, ReferenceStatus.Observed);
                    ui.Field(builder, "Snap target", ScenePatcherUi.Breakable(snapTarget));
                }
                return;
            }
            var location = intended ? CompactRail.LocationText(values, ReferenceStatus.Unverified, "Detached") : ui.StoredBindingReadout();
            ui.Field(builder, "Track location", ScenePatcherUi.Breakable(location));
        }

        void Review() {
            var block = ValuesBlock();
            if (block != null) {
                host.Feedback.Refuse(GuidedPlace, "Review", block);
                return;
            }
            guided.SetValues(guidedFields);
            guidedSnap = host.Snapping.Prepared;
            guided.Review();
            host.Feedback.View(FeedbackView());
            host.Edits.Queue(GuidedPlace, "Review", pin => {
                try {
                    pin(host.Inspected.Row).Validate(host.World.Capabilities, guided.Target.Identity, guided.Target.Handle);
                    guidedInspection.Validate(host.World.Capabilities, guided.Target.Identity, guided.Target.Handle);
                    guided.Review();
                    var session = host.Editor.Attachment?.Session;
                    var markerIdRefusal = session == null ? null : (Func<TargetIdentity, string, string>)session.MarkerIds.Refusal;
                    var refusal = guided.CheckReview(markerIdRefusal, GuidedValuesRecovery);
                    if (refusal != null) host.Feedback.Refuse(GuidedPlace, "Review", refusal);
                } catch (Exception e) {
                    host.Feedback.Refuse(GuidedPlace, "Review", PatcherLog.Reason(e, useBaseException: true));
                    guided.Review(null, GuidedRecovery);
                }
                host.Window.Presentation?.RequestRefresh();
            }, () => guided.Review(null, GuidedRecovery));
        }

        void ResetTarget() {
            host.Edits.CancelRequest("you released the task's target before the action could run");
            ReleaseChoice();
            guided.Open();
            host.Feedback.View(FeedbackView());
            ClearDraft();
        }

        void BackToInspector() {
            var target = guided.BackToInspector();
            Cancel();
            host.Inspected.Row = host.InventoryPresentation.CurrentSelection(host.Scan.Inventory, target);
            host.Fields.ReadPlacement();
        }

        void BackToValues() {
            guided.Back();
            host.Feedback.View(FeedbackView());
            guidedFields = guided.Draft;
            if (guided.Kind == GuidedTaskKind.Snap) host.Snapping.Prepared = guidedSnap;
        }

        internal UiAct[] Acts() {
            string Wait() => host.Requests.Pending ? "Wait for the scene check to finish." : null;
            var wait = Wait();
            switch (guided.Step) {
                case GuidedTaskStep.Applied: return new[] {
                    ScenePatcherUi.Slot("Back to inspector", "Return to Inspector with the same object selected.", null, BackToInspector),
                    ScenePatcherUi.Slot("Another guided task", "Return to the task list.", null, ResetTarget) };
                case GuidedTaskStep.Target:
                    var inspector = ScenePatcherUi.Slot("Inspector", "Leave Guided mode and return to Inspector.", wait, Leave,
                        "Return to Inspector");
                    return new[] { inspector };
                case GuidedTaskStep.Values:
                    var back = ScenePatcherUi.Slot("Back", "Discard the entered values and return to Target.", wait, ResetTarget);
                    var next = ScenePatcherUi.Slot("Next", "Review your changes without applying them.", wait, Review);
                    var world = WorldActs(wait, () => host.Inspector.ActiveTab = ScenePatcherUi.ConnectionsTab);
                    var typedNext = ScenePatcherUi.Typed(next, () => Wait() ?? ValuesBlock());
                    return new[] { back }.Concat(world).Concat(new[] { typedNext }).ToArray();
                default: return new[] {
                    ScenePatcherUi.Slot("Back", "Return to Values and keep the draft.", wait, BackToValues),
                    ScenePatcherUi.Typed(ScenePatcherUi.Slot("Apply", "Apply the reviewed changes.", wait, Apply),
                        () => Wait() ?? guided.ApplyBlock ?? ValuesBlock()),
                    ScenePatcherUi.Slot("Target", "Discard the entered values and return to Target.", wait, ResetTarget) };
            }
        }

        internal UiAct[] WorldActsInPlace(string wait) => WorldActs(wait, null);

        UiAct[] WorldActs(string wait, Action beforeSegment) {
            if (SnapValues) return new[] {
                ScenePatcherUi.Slot("Track", "Choose the track to snap to.", wait, () => host.Snapping.Begin(SelectionKind.TrackSegment)),
                ScenePatcherUi.Slot("Node", "Choose the endpoint to snap to.", wait, () => host.Snapping.Begin(SelectionKind.TrackNode)) };
            if (!TrackValues) return Array.Empty<UiAct>();
            var picked = wait ?? (PickedTarget() != null ? null : "Select a track segment and click Confirm.");
            return new[] {
                ScenePatcherUi.Slot("Segment", "Choose a track segment in the world.", wait, () => {
                    beforeSegment?.Invoke();
                    var purpose = guided.Kind == GuidedTaskKind.Binding ? TrackPickPurpose.MarkerBinding : TrackPickPurpose.Other;
                    host.Choice.Begin(SelectionKind.TrackSegment, host.Inspected.Row, trackPurpose: purpose);
                }),
                ScenePatcherUi.Slot("Picked", "Fill the fields from the confirmed track location.", picked, () => {
                    if (PickedTarget() != null) EnteredEditValues.FillTrackLocation(guidedFields, host.Picked.Location);
                }) };
        }

        Outcome Operation(PatchEditingSession session) {
            var identity = guided.Target.Identity;
            switch (guided.Kind) {
                case GuidedTaskKind.Snap: return host.Snapping.Controller.Apply(guidedSnap);
                case GuidedTaskKind.Activity: return session.Placements.Edit(identity, null, guidedFields[0] == "Yes", guidedInspection);
                case GuidedTaskKind.DetachBinding: return session.Settings.Bind(identity, MarkerBinding.Detached, guidedInspection);
                case GuidedTaskKind.MarkerId: return session.MarkerIds.Set(identity, guidedFields[0], guidedInspection);
                case GuidedTaskKind.Wreck: return session.Starters.SetWreck(identity, guidedFields[0] == "Yes", guidedInspection);
                case GuidedTaskKind.Binding:
                case GuidedTaskKind.StarterPlacement:
                    var location = EnteredEditValues.TrackLocation(guidedFields);
                    if (location == null) throw new InvalidOperationException(InvalidTrackLocation + WindowGuidance.EnterTrackLocation);
                    if (guided.Kind == GuidedTaskKind.StarterPlacement) return session.Starters.Place(identity, location, guidedInspection);
                    return session.Settings.Bind(identity, MarkerBinding.At(location), guidedInspection);
                default:
                    var placement = host.Fields.EnteredPlacement(guidedFields, guidedPlacement, guided.Target);
                    if (placement == null) throw new InvalidOperationException(InvalidPlacement + WindowGuidance.EnterPlacement);
                    return session.Placements.Edit(identity, placement, null, guidedInspection);
            }
        }

        void Apply() {
            var location = EnteredEditValues.TrackLocation(guidedFields);
            if (guided.Kind == GuidedTaskKind.Binding) location = host.PadBinding.StoredBinding(location);
            var (place, action, consumes) = guided.Kind switch {
                GuidedTaskKind.Snap => (FeedbackPlace.Snap, "Physical snap", true),
                GuidedTaskKind.Activity => (FeedbackPlace.Activity, guidedFields[0] == "Yes" ? "Enable" : "Disable", false),
                GuidedTaskKind.DetachBinding => (FeedbackPlace.Binding, "Track detachment", false),
                GuidedTaskKind.MarkerId => (ReplacementMarkerIdPanel.MarkerIdPlace, $"Set marker ID {guidedFields[0]}", false),
                GuidedTaskKind.Wreck => (FeedbackPlace.Wreck, CommandBand.WreckAction(guidedFields[0] == "Yes"), false),
                GuidedTaskKind.Binding => (FeedbackPlace.Binding, location == null ? "Track binding"
                    : CommandBand.BindingAction(location.Segment, location.End, location.Distance), true),
                GuidedTaskKind.StarterPlacement => (FeedbackPlace.Binding, location == null ? "Track location"
                    : CommandBand.StarterAction(location.Segment, location.End, location.Distance), true),
                _ => (FeedbackPlace.Placement, "Placement", false),
            };
            var block = ValuesBlock();
            if (block != null) {
                host.Feedback.Refuse(place, action, block);
                guided.Complete(false, null, GuidedValuesRecovery);
                return;
            }
            guided.Complete(false, null, null);
            var checkedTarget = false;
            host.Edits.Edit(place, action, (session, inspection) => {
                guidedInspection.Validate(host.World.Capabilities, guided.Target.Identity, guided.Target.Handle);
                checkedTarget = true;
                return Operation(session);
            }, consumes, applied => {
                var cleanup = !applied && guided.Target != null
                    && host.Editor.Attachment?.Session.CleanupUnverified(guided.Target.Identity) == true;
                string recovery = null;
                if (cleanup) recovery = "Return to Inspector and click Recheck before trying again.";
                else if (!applied) recovery = checkedTarget ? GuidedValuesRecovery : GuidedRecovery;
                guided.Complete(applied, null, recovery, applied ? HistoryState() : null);
                host.Feedback.View(FeedbackView(), preserve: true);
                host.Window.Presentation?.RequestRefresh();
            });
        }
    }
}
