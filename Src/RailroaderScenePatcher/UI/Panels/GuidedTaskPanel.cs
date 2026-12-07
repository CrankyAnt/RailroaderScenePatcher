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

        internal GuidedTaskPanel(PatcherBehaviour host, ScenePatcherUi ui) { this.host = host; this.ui = ui; }

        internal bool Enabled => guided.Enabled;
        internal GuidedTaskStep Step => guided.Step;
        internal GuidedTaskKind? Kind => guided.Kind;
        internal string Message => guided.Message;
        internal string Recovery => guided.Recovery;
        internal string[] DraftFields => guidedFields;
        internal bool SnapValues => guided.Step == GuidedTaskStep.Values && guided.Kind == GuidedTaskKind.Snap;
        internal bool TrackValues => guided.Step == GuidedTaskStep.Values && (guided.Kind == GuidedTaskKind.Binding || guided.Kind == GuidedTaskKind.StarterPlacement);
        internal string FeedbackView() => GuidedPlace + "/" + guided.Step;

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
            host.PlacementGizmo.Cancel(); host.Snapping.Clear();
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
            guidedInspectorTab = null; choiceBeforeGuided = null;
            guided.Cancel(); guidedInspection = null; guidedSnap = null;
            guidedFields = guidedBefore = Array.Empty<string>(); guidedPlacement = null;
        }

        internal void Leave() {
            if (!guided.Enabled) return;
            host.Edits.CancelRequest("you cancelled the guided task before the action could run");
            Cancel(); host.Fields.ReadPlacement();
        }

        void ReleaseChoice() {
            if (host.Input.Selection?.Pending != null) host.Choice.Cancel();
            host.Input.Selection?.Consume();
            host.Snapping.Clear();
            host.Picked.Clear();
        }

        internal static string Name(GuidedTaskKind kind) {
            switch (kind) {
                case GuidedTaskKind.Placement: return "Move or rotate";
                case GuidedTaskKind.Snap: return "Snap to track or endpoint";
                case GuidedTaskKind.Activity: return "Enable or disable";
                case GuidedTaskKind.Binding: return "Set track binding";
                case GuidedTaskKind.DetachBinding: return "Detach track binding";
                case GuidedTaskKind.MarkerId: return "Set replacement ID";
                case GuidedTaskKind.Wreck: return "Start derailed";
                default: return "Place starter on track";
            }
        }

        internal string Block(GuidedTaskKind kind) {
            var selected = host.Selected;
            if (selected == null) return "Inspect an object first.";
            var block = (host.Kind.IsStarter ? host.Blocks.StarterEditBlock() : host.Blocks.EditBlock()) ?? GuidedTaskState.TargetBlock(kind, selected.Identity);
            if (block != null) return block;
            switch (kind) {
                case GuidedTaskKind.Placement: return host.Inspector.Edits.Unavailable(SupportedEdits.Move);
                case GuidedTaskKind.Snap: return host.Inspector.Edits.Unavailable(SupportedEdits.Move) ?? (host.Snapping.Controller == null ? "Snapping is unavailable." : null);
                case GuidedTaskKind.Activity: return host.Inspector.Edits.Unavailable(SupportedEdits.Activity);
                case GuidedTaskKind.StarterPlacement: return host.Kind.IsStarter ? null : "This object is not a starter placement marker.";
                case GuidedTaskKind.Wreck: return CommandBand.WreckTaskReason(host.Kind.IsStarter, NativeSceneObjects.StartersError, selected.Bindings.Where(StarterReaders.IsReader).ToArray());
                case GuidedTaskKind.MarkerId: return host.MarkerIds.MarkerIdBlock();
                case GuidedTaskKind.DetachBinding:
                    if (host.Kind.IsPad) return "A crossing pad can't be detached. Disable it on the Object tab to hide it.";
                    if (host.Kind.IsStarter) return StarterPlacements.NoDetach;
                    return selected.Identity.Structure != TrackMarkerScene.Structure ? host.Inspector.ConnectionsTab.Binding.Unavailable() : null;
                default: return GuidedTaskState.BindingTaskBlock(selected, host.Inspector.ConnectionsTab.Binding.Unavailable);
            }
        }

        internal void Start(GuidedTaskKind kind) {
            var reason = Block(kind);
            if (reason != null) { host.Feedback.Refuse(GuidedPlace, Name(kind), reason); return; }
            var fromInspector = !guided.Enabled;
            if (fromInspector) EndInspectorWork();
            host.Edits.Queue(GuidedPlace, "Target", pin => {
                try {
                    guidedInspection = pin(host.Selected);
                    guidedInspection.Validate(host.World.Capabilities, host.Selected.Identity, host.Selected.Handle);
                    guidedPlacement = host.Fields.PlacementValues();
                    if (guidedPlacement == null) throw new InvalidOperationException("This object has no placement.");
                    guidedBefore = kind == GuidedTaskKind.Placement || kind == GuidedTaskKind.Snap ? host.Fields.CurrentPlacement()
                        : kind == GuidedTaskKind.Activity ? new[] { ObjectActivity.Own(host.Selected) ? "Yes" : "No" }
                        : kind == GuidedTaskKind.MarkerId ? new[] { host.MarkerIds.CurrentMarkerId() }
                        : kind == GuidedTaskKind.Wreck ? new[] { host.Starter.CurrentWreck() } : host.Fields.CurrentBinding();
                    if (fromInspector) KeepInspectorReturn();
                    guided.Start(kind, host.Selected, guidedBefore);
                    host.Feedback.View(FeedbackView());
                    guidedFields = guided.Draft;
                    guidedSnap = null;
                } catch (Exception e) { host.Feedback.Refuse(GuidedPlace, "Target", PatcherLog.Reason(e, useBaseException: true)); }
                host.Window.Presentation?.RequestRefresh();
            });
        }

        internal void DrawProblemTasks(UIPanelBuilder builder) {
            var selected = host.Selected;
            if (CommandBand.OffersConstructionRepair(selected.ProblemDetails))
                ui.ProblemButton(builder, CommandBand.RepairConstructionSegments, () => host.Inspector.ActiveTab = ScenePatcherUi.ConnectionsTab)
                    .Tooltip(CommandBand.RepairConstructionSegments, CommandBand.RepairConstructionSegmentsTip);
            if (!CommandBand.OffersBindingRepair(selected.ProblemDetails)) return;
            var kind = host.Kind.IsStarter ? GuidedTaskKind.StarterPlacement : GuidedTaskKind.Binding;
            var reason = Block(kind);
            ui.ProblemButton(builder, "Repair with guided task", () => Start(kind)).Inactive(reason != null)
                .Tooltip("Repair with guided task", CommandBand.Tooltip("Start a guided task to repair this track binding problem.", reason));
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
                body.AddLabel("<style=Footnote>" + (guided.Kind == null ? "Choose one task for the inspected object." : ScenePatcherUi.Literal(Name(guided.Kind.Value))) + "</style>")
                    .TextWrap(TMPro.TextOverflowModes.Ellipsis, TMPro.TextWrappingModes.Normal).Height(32);
                if (guided.Step == GuidedTaskStep.Target) {
                    foreach (var kind in GuidedTaskState.Tasks) {
                        var task = kind; var reason = Block(task);
                        ui.Button(body, Name(task), () => Start(task)).Inactive(reason != null)
                            .Tooltip(Name(task), CommandBand.Tooltip("Start this task for the inspected object.", reason));
                    }
                } else if (guided.Step == GuidedTaskStep.Values) DrawValues(body);
                else if (guided.Step == GuidedTaskStep.Review) DrawReview(body);
                else ui.PlainLabel(body, guided.AppliedText(StepOf));
            }, addMask: false);
            ui.ActionRow(builder, Array.Empty<UiAct>(), null);
        }

        HistoryStep StepOf(long state) { try { return host.Editor.Attachment?.Session.History.StepOf(state) ?? HistoryStep.Stands; } catch { return HistoryStep.Stands; } }
        long? HistoryState() { try { return host.Editor.Attachment?.Session.History.Current; } catch { return null; } }

        void DrawValues(UIPanelBuilder builder) {
            var choiceBlock = host.Inspector.ChoiceBlock;
            ui.Field(builder, "Target", ScenePatcherUi.Breakable(ReferenceReadout.Target(guided.Target.Identity, ReferenceReadout.Current(ReferenceStatus.Observed, host.Scan.Inventory?.IsStale == true))));
            switch (guided.Kind) {
                case GuidedTaskKind.Placement:
                    for (var group = 0; group < 2; group++)
                        ui.ValueRow(builder, CommandBand.PlacementGroups[group], CommandBand.PlacementUnits[group], CommandBand.Axes, guidedFields, group * 3, choiceBlock, group == 0 ? "Map coordinates" : "Rotation in degrees", column => true);
                    break;
                case GuidedTaskKind.Snap:
                    ui.Field(builder, "Snap target", host.Snapping.Prepared == null ? "Select a track or endpoint in the world and click Confirm."
                        : ScenePatcherUi.Breakable(ReferenceReadout.Selection(host.Snapping.Prepared.Identity, ReferenceStatus.Observed)));
                    if (host.Snapping.Prepared != null) ui.Field(builder, "Position", String.Join(", ", host.Snapping.Prepared.Placement.Position.Select(CommandBand.Number)));
                    break;
                case GuidedTaskKind.Activity:
                    ui.TwoSegmentSwitch(builder, "Enabled", guidedFields[0] == "Yes", () => guidedFields[0] = "Yes", null,
                        "Disabled", guidedFields[0] == "No", () => guidedFields[0] = "No", null, compact: true);
                    break;
                case GuidedTaskKind.Wreck:
                    ui.FieldLabel(builder, "Start derailed");
                    ui.TwoSegmentSwitch(builder, "Yes", guidedFields[0] == "Yes", () => guidedFields[0] = "Yes", null,
                        "No", guidedFields[0] == "No", () => guidedFields[0] = "No", null, compact: true);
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
                    ui.ValueRow(builder, "Track location", "m", new[] { "Segment", "End", "Distance" }, guidedFields, 0, choiceBlock, "Enter the segment ID, end a or b, and distance in meters.", column => column == 2);
                    ui.DrawBindingProposal(builder, guidedFields, choiceBlock);
                    break;
            }
        }

        void UsePicked() {
            if (PickedTarget() == null) return;
            EnteredEditValues.FillTrackLocation(guidedFields, host.Picked.Location);
        }

        ConfirmedSelection PickedTarget() {
            var choice = host.Input.Selection?.Confirmed;
            return choice?.Identity.Kind == SelectionKind.TrackSegment && ReferenceEquals(choice, host.Picked.Selection) && host.Picked.Location != null && choice.Source != null && guided.Target != null &&
                choice.Source.Equals(SelectionIdentity.SceneObject(guided.Target.Identity)) ? choice : null;
        }

        string ValuesBlock() {
            if (guided.Kind == GuidedTaskKind.Snap) {
                var request = guided.Step == GuidedTaskStep.Review ? guidedSnap : host.Snapping.Prepared;
                return request == null ? "Choose a track or endpoint and click Confirm." : null;
            }
            if (guided.Kind == GuidedTaskKind.Placement) return host.Inspector.PlacementTab.Numeric.Entered(guidedFields, guidedPlacement, guided.Target) == null ? "One or more position or rotation values are invalid. " + WindowGuidance.EnterPlacement
                : CommandBand.FieldReason(null, guidedFields, guidedBefore, CommandBand.SamePlacement);
            if (guided.Kind == GuidedTaskKind.Binding || guided.Kind == GuidedTaskKind.StarterPlacement) {
                return EnteredEditValues.TrackLocation(guidedFields) == null ? "One or more track location values are missing or invalid. " + WindowGuidance.EnterTrackLocation
                    : CommandBand.FieldReason(null, guidedFields, guidedBefore, guided.Kind == GuidedTaskKind.StarterPlacement ? CommandBand.SameLocation : CommandBand.SameBinding, CommandBand.BindingIds);
            }
            if (guided.Kind == GuidedTaskKind.DetachBinding) return String.IsNullOrWhiteSpace(guidedBefore[0]) ? CommandBand.AlreadyDetached : null;
            if (guided.Kind == GuidedTaskKind.Activity) return CommandBand.FieldReason(null, guidedFields, guidedBefore, CommandBand.SameActivity);
            if (guided.Kind == GuidedTaskKind.Wreck) return CommandBand.FieldReason(null, guidedFields, guidedBefore, CommandBand.SameWreck);
            if (guided.Kind == GuidedTaskKind.MarkerId) return CommandBand.MarkerIdSetReason(null, guidedFields[0], guidedBefore[0]);
            return null;
        }

        string Unchanged() {
            var follow = host.Editor.Attachment?.Session.Placements.FollowingOf(guided.Target.Identity) != null;
            const string track = " The object keeps the same follow anchor at the new offset.";
            switch (guided.Kind) {
                case GuidedTaskKind.Placement: return "Activity and logical bindings." + (follow ? track : "");
                case GuidedTaskKind.Snap: return "Rotation, activity, and logical bindings." + (follow ? track : "");
                case GuidedTaskKind.Activity: return "Placement and logical bindings.";
                case GuidedTaskKind.StarterPlacement: return "The marker's position and activity, the wreck setting, and other car placements.";
                case GuidedTaskKind.Wreck: return "Other car placements and the marker's position, activity, and track location.";
                case GuidedTaskKind.MarkerId: return "Placement, activity, and track binding. Every other scene marker that uses the old ID keeps its registration.";
                default: return host.Kind.IsPad ? "Activity. The patcher rebuilds the pad at the new track location." : "Physical placement and activity.";
            }
        }

        void DrawReview(UIPanelBuilder builder) {
            ui.Field(builder, "Target", ScenePatcherUi.Breakable(ReferenceReadout.Target(guided.Target.Identity, ReferenceReadout.Current(ReferenceStatus.Observed, host.Scan.Inventory?.IsStale == true))));
            builder.HStack(row => {
                row.VStack(column => { ui.Section(column, "Inspected state"); DrawSummary(column, guidedBefore, false); }).FlexibleWidth();
                row.VStack(column => { ui.Section(column, "Proposed changes"); DrawSummary(column, guidedFields, true); }).FlexibleWidth();
            });
            ui.Field(builder, "Unchanged", Unchanged());
        }

        void DrawSummary(UIPanelBuilder builder, string[] values, bool intended) {
            if (guided.Kind == GuidedTaskKind.Activity) { ui.Field(builder, "Enabled", values[0]); return; }
            if (guided.Kind == GuidedTaskKind.MarkerId) {
                var status = intended ? ReferenceStatus.Unverified : ui.MarkerIdReadoutStatus();
                ui.Field(builder, "Marker ID", ScenePatcherUi.Breakable(ReferenceReadout.Id(ReferenceKind.Marker, values[0], status, captionNamesKind: true)));
                return;
            }
            if (guided.Kind == GuidedTaskKind.Wreck) { ui.Field(builder, "Start derailed", values[0]); return; }
            if (intended && guided.Kind == GuidedTaskKind.DetachBinding) { ui.Field(builder, "Track binding", "Detached"); return; }
            if (guided.Kind == GuidedTaskKind.Placement || guided.Kind == GuidedTaskKind.Snap) {
                ui.Field(builder, "Position X, Y, Z (m)", intended && guided.Kind == GuidedTaskKind.Snap
                    ? guidedSnap == null ? "No snap target" : String.Join(", ", guidedSnap.Placement.Position.Select(CommandBand.Number))
                    : String.Join(", ", values.Take(3)));
                ui.Field(builder, "Rotation X, Y, Z (deg)", String.Join(", ", values.Skip(3)));
                if (intended && guided.Kind == GuidedTaskKind.Snap) ui.Field(builder, "Snap target", ScenePatcherUi.Breakable(ReferenceReadout.Selection(guidedSnap?.Identity, ReferenceStatus.Observed)));
                return;
            }
            ui.Field(builder, "Track location", ScenePatcherUi.Breakable(intended ? CompactRail.LocationText(values, ReferenceStatus.Unverified, "Detached") : ui.StoredBindingReadout()));
        }

        void Review() {
            var block = ValuesBlock();
            if (block != null) { host.Feedback.Refuse(GuidedPlace, "Review", block); return; }
            guided.SetValues(guidedFields); guidedSnap = host.Snapping.Prepared;
            guided.Review();
            host.Feedback.View(FeedbackView());
            host.Edits.Queue(GuidedPlace, "Review", pin => {
                try {
                    pin(host.Selected).Validate(host.World.Capabilities, guided.Target.Identity, guided.Target.Handle);
                    guidedInspection.Validate(host.World.Capabilities, guided.Target.Identity, guided.Target.Handle);
                    guided.Review();
                    var session = host.Editor.Attachment?.Session;
                    var refusal = guided.CheckReview(session == null ? null : (Func<TargetIdentity, string, string>)session.MarkerIds.Refusal, GuidedValuesRecovery);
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
            ReleaseChoice(); guided.Open(); guidedInspection = null; guidedSnap = null;
            host.Feedback.View(FeedbackView());
            guidedFields = guidedBefore = Array.Empty<string>(); guidedPlacement = null;
        }

        internal UiAct[] Acts() {
            var wait = host.Requests.Pending ? "Wait for the scene check to finish." : null;
            if (guided.Step == GuidedTaskStep.Applied) return new[] {
                ScenePatcherUi.Slot("Back to inspector", "Return to Inspector with the same object selected.", null, () => {
                    var target = guided.BackToInspector(); Cancel();
                    host.Selected = host.InventoryPresentation.CurrentSelection(host.Scan.Inventory, target); host.Fields.ReadPlacement();
                }), ScenePatcherUi.Slot("Another guided task", "Return to the task list.", null, ResetTarget) };
            if (guided.Step == GuidedTaskStep.Target) return new[] { ScenePatcherUi.Slot("Inspector", "Leave Guided mode and return to Inspector.", wait, Leave, "Return to Inspector") };
            if (guided.Step == GuidedTaskStep.Values) {
                var back = ScenePatcherUi.Slot("Back", "Discard the entered values and return to Target.", wait, ResetTarget);
                var next = ScenePatcherUi.Typed(ScenePatcherUi.Slot("Next", "Review your changes without applying them.", wait, Review), () => (host.Requests.Pending ? "Wait for the scene check to finish." : null) ?? ValuesBlock());
                return new[] { back }.Concat(WorldActs(wait, () => host.Inspector.ActiveTab = ScenePatcherUi.ConnectionsTab)).Concat(new[] { next }).ToArray();
            }
            return new[] {
                ScenePatcherUi.Slot("Back", "Return to Values and keep the draft.", wait, () => { guided.Back(); host.Feedback.View(FeedbackView()); guidedFields = guided.Draft; if (guided.Kind == GuidedTaskKind.Snap) host.Snapping.Prepared = guidedSnap; }),
                ScenePatcherUi.Typed(ScenePatcherUi.Slot("Apply", "Apply the reviewed changes.", wait, Apply), () => (host.Requests.Pending ? "Wait for the scene check to finish." : null) ?? guided.ApplyBlock ?? ValuesBlock()),
                ScenePatcherUi.Slot("Target", "Discard the entered values and return to Target.", wait, ResetTarget) };
        }

        internal UiAct[] WorldActsInPlace(string wait) => WorldActs(wait, null);

        UiAct[] WorldActs(string wait, Action beforeSegment) {
            if (SnapValues) return new[] {
                ScenePatcherUi.Slot("Track", "Choose the track to snap to.", wait, () => host.Snapping.Begin(SelectionKind.TrackSegment)),
                ScenePatcherUi.Slot("Node", "Choose the endpoint to snap to.", wait, () => host.Snapping.Begin(SelectionKind.TrackNode)) };
            if (TrackValues) return new[] {
                ScenePatcherUi.Slot("Segment", "Choose a track segment in the world.", wait, () => {
                    beforeSegment?.Invoke();
                    host.Choice.Begin(SelectionKind.TrackSegment, host.Selected, trackPurpose: guided.Kind == GuidedTaskKind.Binding ? TrackPickPurpose.MarkerBinding : TrackPickPurpose.Other);
                }),
                ScenePatcherUi.Slot("Picked", "Fill the fields from the confirmed track location.", wait ?? (PickedTarget() != null ? null : "Select a track segment and click Confirm."), UsePicked) };
            return Array.Empty<UiAct>();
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
                    if (location == null) throw new InvalidOperationException("One or more track location values are missing or invalid. " + WindowGuidance.EnterTrackLocation);
                    return guided.Kind == GuidedTaskKind.StarterPlacement ? session.Starters.Place(identity, location, guidedInspection) : session.Settings.Bind(identity, MarkerBinding.At(location), guidedInspection);
                default:
                    var placement = host.Inspector.PlacementTab.Numeric.Entered(guidedFields, guidedPlacement, guided.Target);
                    if (placement == null) throw new InvalidOperationException("One or more position or rotation values are invalid. " + WindowGuidance.EnterPlacement);
                    return session.Placements.Edit(identity, placement, null, guidedInspection);
            }
        }

        void Apply() {
            string place, action; bool consumes;
            var location = EnteredEditValues.TrackLocation(guidedFields);
            var markerId = guided.Kind == GuidedTaskKind.MarkerId ? guidedFields[0] : null;
            switch (guided.Kind) {
                case GuidedTaskKind.Snap: place = FeedbackPlace.Snap; action = "Physical snap"; consumes = true; break;
                case GuidedTaskKind.Activity: place = FeedbackPlace.Activity; action = guidedFields[0] == "Yes" ? "Enable" : "Disable"; consumes = false; break;
                case GuidedTaskKind.DetachBinding: place = FeedbackPlace.Binding; action = "Track detachment"; consumes = false; break;
                case GuidedTaskKind.MarkerId: place = ReplacementMarkerIdPanel.MarkerIdPlace; action = "Set marker ID " + markerId; consumes = false; break;
                case GuidedTaskKind.Wreck: place = FeedbackPlace.Wreck; action = CommandBand.WreckAction(guidedFields[0] == "Yes"); consumes = false; break;
                case GuidedTaskKind.Binding: place = FeedbackPlace.Binding; location = host.PadBinding.StoredBinding(location); action = location == null ? "Track binding" : CommandBand.BindingAction(location.Segment, location.End, location.Distance); consumes = true; break;
                case GuidedTaskKind.StarterPlacement: place = FeedbackPlace.Binding; action = location == null ? "Track location" : CommandBand.StarterAction(location.Segment, location.End, location.Distance); consumes = true; break;
                default: place = FeedbackPlace.Placement; action = "Placement"; consumes = false; break;
            }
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
                var cleanup = !applied && guided.Target != null && host.Editor.Attachment?.Session.CleanupUnverified(guided.Target.Identity) == true;
                var step = applied ? HistoryState() : null;
                guided.Complete(applied, null, applied ? null : cleanup ? "Return to Inspector and click Recheck before trying again." : checkedTarget ? GuidedValuesRecovery : GuidedRecovery, step);
                host.Feedback.View(FeedbackView(), preserve: true);
                host.Window.Presentation?.RequestRefresh();
            });
        }
    }
}
