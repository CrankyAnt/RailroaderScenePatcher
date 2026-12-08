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
            host.Feedback.Report(GuidedPlace, guided.Message, StatusTone.Plain);
            host.Presentation?.RequestRefresh();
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
            choiceBeforeGuided = host.Selection?.Confirmed;
        }

        void EndInspectorWork() {
            host.CancelGizmo(); host.ClearSnap();
            if (host.Selection?.Pending != null) host.CancelSelection();
            host.CancelRequest("you switched to Guided before the action could run");
        }

        internal void Cancel() {
            if (guidedInspectorTab != null) {
                if (!ReferenceEquals(host.Selection?.Confirmed, choiceBeforeGuided)) ReleaseChoice();
                else if (host.Selection?.Pending != null) host.CancelSelection();
                else host.ClearSnap();
                host.Inspector.ActiveTab = guidedInspectorTab;
                host.Feedback.View(host.Inspector.FeedbackView(), preserve: true);
            }
            guidedInspectorTab = null; choiceBeforeGuided = null;
            guided.Cancel(); guidedInspection = null; guidedSnap = null;
            guidedFields = guidedBefore = Array.Empty<string>(); guidedPlacement = null;
        }

        internal void Leave() {
            if (!guided.Enabled) return;
            host.CancelRequest("you cancelled the guided task before the action could run");
            Cancel(); host.ReadPlacement();
        }

        void ReleaseChoice() {
            if (host.Selection?.Pending != null) host.CancelSelection();
            host.Selection?.Consume();
            host.ClearSnap();
            host.ClearPickedTrack();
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
            var block = (host.IsStarter ? host.StarterEditBlock() : host.EditBlock()) ?? GuidedTaskState.TargetBlock(kind, selected.Identity);
            if (block != null) return block;
            switch (kind) {
                case GuidedTaskKind.Placement: return host.Inspector.EditUnavailable(SupportedEdits.Move);
                case GuidedTaskKind.Snap: return host.Inspector.EditUnavailable(SupportedEdits.Move) ?? (host.Snap == null ? "Snapping is unavailable." : null);
                case GuidedTaskKind.Activity: return host.Inspector.EditUnavailable(SupportedEdits.Activity);
                case GuidedTaskKind.StarterPlacement: return host.IsStarter ? null : "This object is not a starter placement marker.";
                case GuidedTaskKind.Wreck: return StarterPlacements.WreckTaskReason(host.IsStarter, NativeSceneObjects.StartersError, selected.Bindings.Where(InspectorLayout.IsReader).ToArray());
                case GuidedTaskKind.MarkerId: return host.MarkerIds.MarkerIdBlock();
                case GuidedTaskKind.DetachBinding:
                    if (host.IsPad) return "A crossing pad can't be detached. Disable it on the Object tab to hide it.";
                    if (host.IsStarter) return StarterPlacements.NoDetach;
                    return selected.Identity.Structure != TrackMarkerScene.Structure ? host.Inspector.BindingUnavailable() : null;
                default: return GuidedTaskState.BindingTaskBlock(selected, host.Inspector.BindingUnavailable);
            }
        }

        internal void Start(GuidedTaskKind kind) {
            var reason = Block(kind);
            if (reason != null) { host.Feedback.Refuse(GuidedPlace, Name(kind), reason); return; }
            var fromInspector = !guided.Enabled;
            if (fromInspector) EndInspectorWork();
            host.Queue(GuidedPlace, "Target", pin => {
                try {
                    guidedInspection = pin(host.Selected);
                    guidedInspection.Validate(host.Capabilities, host.Selected.Identity, host.Selected.Handle);
                    guidedPlacement = host.PlacementValues();
                    if (guidedPlacement == null) throw new InvalidOperationException("This object has no placement.");
                    guidedBefore = kind == GuidedTaskKind.Placement || kind == GuidedTaskKind.Snap ? host.CurrentPlacement()
                        : kind == GuidedTaskKind.Activity ? new[] { InspectorLayout.OwnActivity(host.Selected) ? "Yes" : "No" }
                        : kind == GuidedTaskKind.MarkerId ? new[] { host.MarkerIds.CurrentMarkerId() }
                        : kind == GuidedTaskKind.Wreck ? new[] { host.CurrentWreck() } : host.CurrentBinding();
                    if (fromInspector) KeepInspectorReturn();
                    guided.Start(kind, host.Selected, guidedBefore);
                    host.Feedback.View(FeedbackView());
                    guidedFields = guided.Draft;
                    guidedSnap = null;
                } catch (Exception e) { host.Feedback.Refuse(GuidedPlace, "Target", PatcherLog.Reason(e, useBaseException: true)); }
                host.Presentation?.RequestRefresh();
            });
        }

        internal void DrawProblemTasks(UIPanelBuilder builder) {
            if (host.Selected is not { } selected) return;
            if (ConstructionSegmentEditing.OffersConstructionRepair(selected.ProblemDetails))
                ui.ProblemButton(builder, ConstructionSegmentEditing.RepairConstructionSegments, () => host.Inspector.ActiveTab = ScenePatcherUi.ConnectionsTab)
                    .Tooltip(ConstructionSegmentEditing.RepairConstructionSegments, ConstructionSegmentEditing.RepairConstructionSegmentsTip);
            if (!GuidedTaskState.OffersBindingRepair(selected.ProblemDetails)) return;
            var kind = host.IsStarter ? GuidedTaskKind.StarterPlacement : GuidedTaskKind.Binding;
            var reason = Block(kind);
            ui.ProblemButton(builder, "Repair with guided task", () => Start(kind)).Inactive(reason != null)
                .Tooltip("Repair with guided task", EditReasons.Tooltip("Start a guided task to repair this track binding problem.", reason));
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
                            .Tooltip(Name(task), EditReasons.Tooltip("Start this task for the inspected object.", reason));
                    }
                } else if (guided.Step == GuidedTaskStep.Values) DrawValues(body);
                else if (guided.Step == GuidedTaskStep.Review) DrawReview(body);
                else ScenePatcherUi.PlainLabel(body, guided.AppliedText(StepOf));
            }, addMask: false);
            ui.ActionRow(builder, Array.Empty<UiAct>(), null);
        }

        HistoryStep StepOf(long state) { try { return host.Attachment?.Session.StepOf(state) ?? HistoryStep.Stands; } catch { return HistoryStep.Stands; } }
        long? HistoryState() { try { return host.Attachment?.Session.HistoryState; } catch { return null; } }

        void DrawValues(UIPanelBuilder builder) {
            var choiceBlock = host.Inspector.ChoiceBlock;
            ScenePatcherUi.Field(builder, "Target", ScenePatcherUi.Breakable(ReferenceReadout.Target(guided.TaskTarget.Identity, ReferenceReadout.Current(ReferenceStatus.Observed, host.Inventory?.IsStale == true))));
            switch (guided.Kind) {
                case GuidedTaskKind.Placement:
                    for (var group = 0; group < 2; group++)
                        ui.ValueRow(builder, EnteredEditValues.PlacementGroups[group], EnteredEditValues.PlacementUnits[group], EnteredEditValues.Axes, guidedFields, group * 3, choiceBlock, group == 0 ? "Map coordinates" : "Rotation in degrees", column => true);
                    break;
                case GuidedTaskKind.Snap:
                    ScenePatcherUi.Field(builder, "Snap target", host.PreparedSnap == null ? "Select a track or endpoint in the world and click Confirm."
                        : ScenePatcherUi.Breakable(ReferenceReadout.Selection(host.PreparedSnap.Identity, ReferenceStatus.Observed)));
                    if (host.PreparedSnap != null) ScenePatcherUi.Field(builder, "Position", String.Join(", ", host.PreparedSnap.Placement.Position.Select(ShownNumber.Text)));
                    break;
                case GuidedTaskKind.Activity:
                    ui.TwoSegmentSwitch(builder, "Enabled", guidedFields[0] == "Yes", () => guidedFields[0] = "Yes", null,
                        "Disabled", guidedFields[0] == "No", () => guidedFields[0] = "No", null, compact: true);
                    break;
                case GuidedTaskKind.Wreck:
                    ScenePatcherUi.FieldLabel(builder, "Start derailed");
                    ui.TwoSegmentSwitch(builder, "Yes", guidedFields[0] == "Yes", () => guidedFields[0] = "Yes", null,
                        "No", guidedFields[0] == "No", () => guidedFields[0] = "No", null, compact: true);
                    ScenePatcherUi.PlainLabel(builder, StarterPlacements.WreckValuesHelp);
                    break;
                case GuidedTaskKind.DetachBinding:
                    ScenePatcherUi.PlainLabel(builder, "Remove the logical track binding without changing the object's placement or activity.");
                    break;
                case GuidedTaskKind.MarkerId:
                    host.MarkerIds.DrawRow(builder, guidedFields, choiceBlock, guided.Target?.Identity);
                    if (choiceBlock == null) ScenePatcherUi.PlainLabel(builder, ReplacementMarkerIdState.ReplacementIdInstruction);
                    break;
                default:
                    ui.ValueRow(builder, "Track location", "m", new[] { "Segment", "End", "Distance" }, guidedFields, 0, choiceBlock, "Enter the segment ID, end a or b, and distance in meters.", column => column == 2);
                    ui.DrawBindingProposal(builder, guidedFields, choiceBlock);
                    break;
            }
        }

        void UsePicked() {
            if (PickedTarget() == null) return;
            EnteredEditValues.FillTrackLocation(guidedFields, host.PickedTrackLocation);
        }

        ConfirmedSelection PickedTarget() {
            var choice = host.Selection?.Confirmed;
            return choice?.Identity.Kind == SelectionKind.TrackSegment && ReferenceEquals(choice, host.PickedTrackSelection) && host.PickedTrackLocation != null && choice.Source != null && guided.Target != null &&
                choice.Source.Equals(SelectionIdentity.SceneObject(guided.TaskTarget.Identity)) ? choice : null;
        }

        string ValuesBlock() {
            if (guided.Kind == GuidedTaskKind.Snap) {
                var request = guided.Step == GuidedTaskStep.Review ? guidedSnap : host.PreparedSnap;
                return request == null ? "Choose a track or endpoint and click Confirm." : null;
            }
            if (guided.Kind == GuidedTaskKind.Placement) return host.Inspector.EnteredPlacement(guidedFields, guidedPlacement, guided.Target) == null ? "One or more position or rotation values are invalid. " + WindowGuidance.EnterPlacement
                : EnteredEditValues.FieldReason(null, guidedFields, guidedBefore, EnteredEditValues.SamePlacement);
            if (guided.Kind == GuidedTaskKind.Binding || guided.Kind == GuidedTaskKind.StarterPlacement) {
                return EnteredEditValues.TrackLocation(guidedFields) == null ? "One or more track location values are missing or invalid. " + WindowGuidance.EnterTrackLocation
                    : EnteredEditValues.FieldReason(null, guidedFields, guidedBefore, guided.Kind == GuidedTaskKind.StarterPlacement ? EnteredEditValues.SameLocation : EnteredEditValues.SameBinding, EnteredEditValues.BindingIds);
            }
            if (guided.Kind == GuidedTaskKind.DetachBinding) return String.IsNullOrWhiteSpace(guidedBefore[0]) ? EnteredEditValues.AlreadyDetached : null;
            if (guided.Kind == GuidedTaskKind.Activity) return EnteredEditValues.FieldReason(null, guidedFields, guidedBefore, EnteredEditValues.SameActivity);
            if (guided.Kind == GuidedTaskKind.Wreck) return EnteredEditValues.FieldReason(null, guidedFields, guidedBefore, StarterPlacements.SameWreck);
            if (guided.Kind == GuidedTaskKind.MarkerId) return ReplacementMarkerIdState.MarkerIdSetReason(null, guidedFields[0], guidedBefore[0]);
            return null;
        }

        string Unchanged() {
            var follow = host.Attachment?.Session.FollowingOf(guided.TaskTarget.Identity) != null;
            const string track = " The object keeps the same follow anchor at the new offset.";
            switch (guided.Kind) {
                case GuidedTaskKind.Placement: return "Activity and logical bindings." + (follow ? track : "");
                case GuidedTaskKind.Snap: return "Rotation, activity, and logical bindings." + (follow ? track : "");
                case GuidedTaskKind.Activity: return "Placement and logical bindings.";
                case GuidedTaskKind.StarterPlacement: return "The marker's position and activity, the wreck setting, and other car placements.";
                case GuidedTaskKind.Wreck: return "Other car placements and the marker's position, activity, and track location.";
                case GuidedTaskKind.MarkerId: return "Placement, activity, and track binding. Every other scene marker that uses the old ID keeps its registration.";
                default: return host.IsPad ? "Activity. The patcher rebuilds the pad at the new track location." : "Physical placement and activity.";
            }
        }

        void DrawReview(UIPanelBuilder builder) {
            ScenePatcherUi.Field(builder, "Target", ScenePatcherUi.Breakable(ReferenceReadout.Target(guided.TaskTarget.Identity, ReferenceReadout.Current(ReferenceStatus.Observed, host.Inventory?.IsStale == true))));
            builder.HStack(row => {
                row.VStack(column => { ScenePatcherUi.Section(column, "Inspected state"); DrawSummary(column, guidedBefore, false); }).FlexibleWidth();
                row.VStack(column => { ScenePatcherUi.Section(column, "Proposed changes"); DrawSummary(column, guidedFields, true); }).FlexibleWidth();
            });
            ScenePatcherUi.Field(builder, "Unchanged", Unchanged());
        }

        void DrawSummary(UIPanelBuilder builder, string[] values, bool intended) {
            if (guided.Kind == GuidedTaskKind.Activity) { ScenePatcherUi.Field(builder, "Enabled", values[0]); return; }
            if (guided.Kind == GuidedTaskKind.MarkerId) {
                var status = intended ? ReferenceStatus.Unverified : ui.MarkerIdReadoutStatus();
                ScenePatcherUi.Field(builder, "Marker ID", ScenePatcherUi.Breakable(ReferenceReadout.Id(ReferenceKind.Marker, values[0], status, captionNamesKind: true)));
                return;
            }
            if (guided.Kind == GuidedTaskKind.Wreck) { ScenePatcherUi.Field(builder, "Start derailed", values[0]); return; }
            if (intended && guided.Kind == GuidedTaskKind.DetachBinding) { ScenePatcherUi.Field(builder, "Track binding", "Detached"); return; }
            if (guided.Kind == GuidedTaskKind.Placement || guided.Kind == GuidedTaskKind.Snap) {
                ScenePatcherUi.Field(builder, "Position X, Y, Z (m)", intended && guided.Kind == GuidedTaskKind.Snap
                    ? guidedSnap == null ? "No snap target" : String.Join(", ", guidedSnap.Placement.Position.Select(ShownNumber.Text))
                    : String.Join(", ", values.Take(3)));
                ScenePatcherUi.Field(builder, "Rotation X, Y, Z (deg)", String.Join(", ", values.Skip(3)));
                if (intended && guided.Kind == GuidedTaskKind.Snap) ScenePatcherUi.Field(builder, "Snap target", ScenePatcherUi.Breakable(ReferenceReadout.Selection(guidedSnap?.Identity, ReferenceStatus.Observed)));
                return;
            }
            ScenePatcherUi.Field(builder, "Track location", ScenePatcherUi.Breakable(intended ? CompactRail.LocationText(values, ReferenceStatus.Unverified, "Detached") : ui.StoredBindingReadout()));
        }

        void Review() {
            var block = ValuesBlock();
            if (block != null) { host.Feedback.Refuse(GuidedPlace, "Review", block); return; }
            guided.SetValues(guidedFields); guidedSnap = host.PreparedSnap;
            guided.Review();
            host.Feedback.View(FeedbackView());
            host.Queue(GuidedPlace, "Review", pin => {
                try {
                    pin(host.Selected).Validate(host.Capabilities, guided.TaskTarget.Identity, guided.TaskTarget.Handle);
                    guidedInspection.Validate(host.Capabilities, guided.TaskTarget.Identity, guided.TaskTarget.Handle);
                    guided.Review();
                    var session = host.Attachment?.Session;
                    var refusal = guided.CheckReview(session == null ? null : (Func<TargetIdentity, string?, string?>)session.MarkerIdRefusal, GuidedValuesRecovery);
                    if (refusal != null) host.Feedback.Refuse(GuidedPlace, "Review", refusal);
                } catch (Exception e) {
                    host.Feedback.Refuse(GuidedPlace, "Review", PatcherLog.Reason(e, useBaseException: true));
                    guided.Review(null, GuidedRecovery);
                }
                host.Presentation?.RequestRefresh();
            }, () => guided.Review(null, GuidedRecovery));
        }

        void ResetTarget() {
            host.CancelRequest("you released the task's target before the action could run");
            ReleaseChoice(); guided.Open(); guidedInspection = null; guidedSnap = null;
            host.Feedback.View(FeedbackView());
            guidedFields = guidedBefore = Array.Empty<string>(); guidedPlacement = null;
        }

        internal UiAct[] Acts() {
            var wait = host.Requests.Pending ? "Wait for the scene check to finish." : null;
            if (guided.Step == GuidedTaskStep.Applied) return new[] {
                ScenePatcherUi.Slot("Back to inspector", "Return to Inspector with the same object selected.", null, () => {
                    var target = guided.BackToInspector(); Cancel();
                    host.Selected = InventoryPresentationState.CurrentSelection(host.Inventory, target); host.ReadPlacement();
                }), ScenePatcherUi.Slot("Another guided task", "Return to the task list.", null, ResetTarget) };
            if (guided.Step == GuidedTaskStep.Target) return new[] { ScenePatcherUi.Slot("Inspector", "Leave Guided mode and return to Inspector.", wait, Leave, "Return to Inspector") };
            if (guided.Step == GuidedTaskStep.Values) {
                var back = ScenePatcherUi.Slot("Back", "Discard the entered values and return to Target.", wait, ResetTarget);
                var next = ScenePatcherUi.Typed(ScenePatcherUi.Slot("Next", "Review your changes without applying them.", wait, Review), () => (host.Requests.Pending ? "Wait for the scene check to finish." : null) ?? ValuesBlock());
                return new[] { back }.Concat(WorldActs(wait, () => host.Inspector.ActiveTab = ScenePatcherUi.ConnectionsTab)).Concat(new[] { next }).ToArray();
            }
            return new[] {
                ScenePatcherUi.Slot("Back", "Return to Values and keep the draft.", wait, () => { guided.Back(); host.Feedback.View(FeedbackView()); guidedFields = guided.Draft; if (guided.Kind == GuidedTaskKind.Snap) host.SetPreparedSnap(guidedSnap); }),
                ScenePatcherUi.Typed(ScenePatcherUi.Slot("Apply", "Apply the reviewed changes.", wait, Apply), () => (host.Requests.Pending ? "Wait for the scene check to finish." : null) ?? guided.ApplyBlock ?? ValuesBlock()),
                ScenePatcherUi.Slot("Target", "Discard the entered values and return to Target.", wait, ResetTarget) };
        }

        internal UiAct[] WorldActsInPlace(string wait) => WorldActs(wait, null);

        UiAct[] WorldActs(string wait, Action beforeSegment) {
            if (SnapValues) return new[] {
                ScenePatcherUi.Slot("Track", "Choose the track to snap to.", wait, () => host.BeginSnap(SelectionKind.TrackSegment)),
                ScenePatcherUi.Slot("Node", "Choose the endpoint to snap to.", wait, () => host.BeginSnap(SelectionKind.TrackNode)) };
            if (TrackValues) return new[] {
                ScenePatcherUi.Slot("Segment", "Choose a track segment in the world.", wait, () => {
                    beforeSegment?.Invoke();
                    host.BeginSelection(SelectionKind.TrackSegment, host.Selected, trackPurpose: guided.Kind == GuidedTaskKind.Binding ? TrackPickPurpose.MarkerBinding : TrackPickPurpose.Other);
                }),
                ScenePatcherUi.Slot("Picked", "Fill the fields from the confirmed track location.", wait ?? (PickedTarget() != null ? null : "Select a track segment and click Confirm."), UsePicked) };
            return Array.Empty<UiAct>();
        }

        Outcome Operation(PatchEditingSession session) {
            var identity = guided.TaskTarget.Identity;
            switch (guided.Kind) {
                case GuidedTaskKind.Snap: return host.Snap.Apply(guidedSnap);
                case GuidedTaskKind.Activity: return session.Edit(identity, null, guidedFields[0] == "Yes", guidedInspection);
                case GuidedTaskKind.DetachBinding: return session.Bind(identity, MarkerBinding.Detached, guidedInspection);
                case GuidedTaskKind.MarkerId: return session.SetMarkerId(identity, guidedFields[0], guidedInspection);
                case GuidedTaskKind.Wreck: return session.SetStarterWreck(identity, guidedFields[0] == "Yes", guidedInspection);
                case GuidedTaskKind.Binding:
                case GuidedTaskKind.StarterPlacement:
                    var location = EnteredEditValues.TrackLocation(guidedFields);
                    if (location == null) throw new InvalidOperationException("One or more track location values are missing or invalid. " + WindowGuidance.EnterTrackLocation);
                    return guided.Kind == GuidedTaskKind.StarterPlacement ? session.PlaceStarter(identity, location, guidedInspection) : session.Bind(identity, MarkerBinding.At(location), guidedInspection);
                default:
                    var placement = host.Inspector.EnteredPlacement(guidedFields, guidedPlacement, guided.Target);
                    if (placement == null) throw new InvalidOperationException("One or more position or rotation values are invalid. " + WindowGuidance.EnterPlacement);
                    return session.Edit(identity, placement, null, guidedInspection);
            }
        }

        void Apply() {
            string place, action; bool consumes; var requestKind = RequestKind.Other;
            var location = EnteredEditValues.TrackLocation(guidedFields);
            var markerId = guided.Kind == GuidedTaskKind.MarkerId ? guidedFields[0] : null;
            switch (guided.Kind) {
                case GuidedTaskKind.Snap: place = PatcherBehaviour.SnapPlace; action = "Physical snap"; consumes = true; requestKind = RequestKind.Snap; break;
                case GuidedTaskKind.Activity: place = PatcherBehaviour.ActivityPlace; action = guidedFields[0] == "Yes" ? "Enable" : "Disable"; consumes = false; break;
                case GuidedTaskKind.DetachBinding: place = PatcherBehaviour.BindingPlace; action = "Track detachment"; consumes = false; break;
                case GuidedTaskKind.MarkerId: place = ReplacementMarkerIdPanel.MarkerIdPlace; action = "Set marker ID " + markerId; consumes = false; break;
                case GuidedTaskKind.Wreck: place = PatcherBehaviour.WreckPlace; action = StarterPlacements.WreckAction(guidedFields[0] == "Yes"); consumes = false; break;
                case GuidedTaskKind.Binding: place = PatcherBehaviour.BindingPlace; location = host.PadBinding.StoredBinding(location); action = location == null ? "Track binding" : EnteredEditValues.BindingAction(location.Segment, location.End, location.Distance); consumes = true; break;
                case GuidedTaskKind.StarterPlacement: place = PatcherBehaviour.BindingPlace; action = location == null ? "Track location" : EnteredEditValues.StarterAction(location.Segment, location.End, location.Distance); consumes = true; break;
                default: place = PatcherBehaviour.PlacementPlace; action = "Placement"; consumes = false; break;
            }
            var block = ValuesBlock();
            if (block != null) {
                host.Feedback.Refuse(place, action, block);
                guided.Complete(false, null, GuidedValuesRecovery);
                return;
            }
            guided.Complete(false, null, null);
            var checkedTarget = false;
            host.Edit(place, action, (session, inspection) => {
                guidedInspection.Validate(host.Capabilities, guided.TaskTarget.Identity, guided.TaskTarget.Handle);
                checkedTarget = true;
                return Operation(session);
            }, consumes, applied => {
                var cleanup = !applied && guided.Target != null && host.Attachment?.Session.CleanupUnverified(guided.TaskTarget.Identity) == true;
                var step = applied ? HistoryState() : null;
                guided.Complete(applied, null, applied ? null : cleanup ? "Return to Inspector and click Recheck before trying again." : checkedTarget ? GuidedValuesRecovery : GuidedRecovery, step);
                host.Feedback.View(FeedbackView(), preserve: true);
                host.Presentation?.RequestRefresh();
            }, kind: requestKind);
        }
    }
}
