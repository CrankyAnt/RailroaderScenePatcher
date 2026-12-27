// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using RailroaderScenePatcher.World;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Panels;

internal sealed class GuidedTaskPanel(
    ScenePatcherUi ui,
    Func<SceneObservation?> selected,
    Func<SceneInventory?> inventory,
    Func<MapEditorAttachment?> attachment,
    Func<SceneCapabilities?> capabilities,
    EditFeedback feedback,
    ReplacementMarkerIdPanel markerIds,
    (
        EditSubmit Edit,
        QueueRun Queue,
        Func<bool> Pending,
        Action<string> CancelRequest,
        Func<string?> EditBlock,
        Func<string?> StarterBlock,
        Action ReadPlacement,
        Action<SceneObservation?> Reselect
    ) session,
    (
        Func<InspectorTab> ActiveTab,
        Action<InspectorTab> ShowTab,
        Func<FeedbackView> FeedbackView,
        Func<string?> ChoiceBlock,
        Func<EditKind, string?> Unavailable,
        Func<string> BindingUnavailable,
        Func<string[], double[]?, SceneObservation?, Placement?> EnteredPlacement
    ) inspector,
    WorldInteraction worldInteraction,
    (SelectionStart BeginSelection, Action CancelSelection, Action<SelectionKind> BeginSnap, Action CancelGizmo) world,
    (
        Func<double[]?> PlacementValues,
        Func<string[]?> CurrentPlacement,
        Func<string[]> CurrentBinding,
        Func<bool> CurrentWreck,
        Func<TrackLocation?, TrackLocation?> StoredBinding,
        Func<bool> GroupCenter,
        Func<Placement, double[]> ShownPosition
    ) reads
)
{
    internal static readonly FeedbackPlace GuidedPlace = new("Guided task");
    const string GuidedRecovery = "Click Target to discard the draft and start again.";
    const string GuidedValuesRecovery = "Click Back to correct the values or click Target to start again.";
    const string WaitForCheck = "Wait for the scene check to finish.";
    const string NoPlacement = "This object has no placement.",
        SnapUnavailable = "Snapping is unavailable.",
        ChooseSnapTarget = "Choose a track or endpoint and click Confirm.";
    static readonly string[] StepTabs = ((GuidedTaskStep[])Enum.GetValues(typeof(GuidedTaskStep)))
        .Select(StepTab)
        .ToArray();

    readonly GuidedTaskState guided = new GuidedTaskState();
    readonly UIState<string> guidedTab = new UIState<string>(StepTab(GuidedTaskStep.Target));
    InspectedTarget? guidedInspection;
    string[] guidedFields = Array.Empty<string>(),
        guidedBefore = Array.Empty<string>();
    double[]? guidedPlacement;
    bool guidedFlag,
        guidedFlagBefore;
    SnapRequest? guidedSnap;
    InspectorTab? guidedInspectorTab;
    ConfirmedSelection? choiceBeforeGuided;

    internal bool Enabled => guided.Enabled;
    internal GuidedTaskStep Step => guided.Step;
    internal GuidedTaskKind? Kind => guided.Kind;
    internal string? Message => guided.Message;
    internal string? Recovery => guided.Recovery;
    internal string? AppliedText => guided.AppliedText(StepOf);

    internal static string StepTab(GuidedTaskStep step) => step == GuidedTaskStep.Applied ? "Apply" : step.ToString();

    internal string[] DraftFields => guidedFields;
    internal bool SnapValues => guided.Step == GuidedTaskStep.Values && guided.Kind == GuidedTaskKind.Snap;
    internal bool TrackValues =>
        guided.Step == GuidedTaskStep.Values
        && (guided.Kind == GuidedTaskKind.Binding || guided.Kind == GuidedTaskKind.StarterPlacement);

    internal FeedbackView FeedbackView() => Core.Editing.FeedbackView.Guided(guided.Step);

    bool IsStarter => selected()?.Identity.Structure == StarterPlacementScene.Structure;
    bool IsPad => selected()?.Identity.Structure == CrossingPadScene.Structure;

    string? Wait() => session.Pending() ? WaitForCheck : null;

    InspectedTarget GuidedInspection =>
        guidedInspection ?? throw new InvalidOperationException("The guided task has no target yet");

    internal bool Select(SceneObservation? observation)
    {
        if (guided.Select(observation))
            return true;
        feedback.Report(GuidedPlace, guided.Message, StatusTone.Plain);
        ui.Presentation?.RequestRefresh();
        return false;
    }

    internal void Open()
    {
        if (guided.Enabled)
            return;
        KeepInspectorReturn();
        EndInspectorWork();
        guided.Open();
        feedback.View(FeedbackView());
    }

    void KeepInspectorReturn()
    {
        guidedInspectorTab = inspector.ActiveTab();
        choiceBeforeGuided = worldInteraction.Selection?.Confirmed;
    }

    void EndInspectorWork()
    {
        world.CancelGizmo();
        worldInteraction.ClearSnap();
        if (worldInteraction.Selection?.Pending != null)
            world.CancelSelection();
        session.CancelRequest("you switched to Guided before the action could run");
    }

    internal void Cancel()
    {
        if (guidedInspectorTab is { } before)
        {
            if (!ReferenceEquals(worldInteraction.Selection?.Confirmed, choiceBeforeGuided))
                ReleaseChoice();
            else if (worldInteraction.Selection?.Pending != null)
                world.CancelSelection();
            else
                worldInteraction.ClearSnap();
            inspector.ShowTab(before);
            feedback.View(inspector.FeedbackView(), preserve: true);
        }
        feedback.ClearPlace(GuidedPlace);
        guidedInspectorTab = null;
        choiceBeforeGuided = null;
        guided.Cancel();
        guidedInspection = null;
        guidedSnap = null;
        guidedFields = guidedBefore = Array.Empty<string>();
        guidedPlacement = null;
    }

    internal void Leave()
    {
        if (!guided.Enabled)
            return;
        session.CancelRequest("you canceled the guided task before the action could run");
        Cancel();
        session.ReadPlacement();
    }

    void ReleaseChoice()
    {
        if (worldInteraction.Selection?.Pending != null)
            world.CancelSelection();
        worldInteraction.Selection?.Consume();
        worldInteraction.ClearSnap();
        worldInteraction.ClearPickedTrack();
    }

    internal static string Name(GuidedTaskKind kind)
    {
        switch (kind)
        {
            case GuidedTaskKind.Placement:
                return "Move or rotate";
            case GuidedTaskKind.Snap:
                return "Snap to track or endpoint";
            case GuidedTaskKind.Activity:
                return "Enable or disable";
            case GuidedTaskKind.Binding:
                return "Set track binding";
            case GuidedTaskKind.DetachBinding:
                return "Detach track binding";
            case GuidedTaskKind.MarkerId:
                return "Set replacement ID";
            case GuidedTaskKind.Wreck:
                return "Start derailed";
            default:
                return "Place starter on track";
        }
    }

    internal string? Block(GuidedTaskKind kind)
    {
        if (selected() is not { } current)
            return "Inspect an object first.";
        var block = (IsStarter ? session.StarterBlock() : session.EditBlock())
            ?? GuidedTaskState.TargetBlock(kind, current.Identity);
        if (block != null)
            return block;
        switch (kind)
        {
            case GuidedTaskKind.Placement:
                return inspector.Unavailable(EditKind.Move);
            case GuidedTaskKind.Snap:
                return inspector.Unavailable(EditKind.Move) ?? (worldInteraction.Snap == null ? SnapUnavailable : null);
            case GuidedTaskKind.Activity:
                return inspector.Unavailable(EditKind.Activity);
            case GuidedTaskKind.StarterPlacement:
                return IsStarter ? null : "This object is not a starter placement marker.";
            case GuidedTaskKind.Wreck:
                return StarterPlacements.WreckTaskReason(
                    IsStarter,
                    LiveSceneReads.Starters,
                    current.SetupReaders.ToArray()
                );
            case GuidedTaskKind.MarkerId:
                return markerIds.MarkerIdBlock();
            case GuidedTaskKind.DetachBinding:
                if (IsPad)
                    return "A crossing pad can't be detached. Disable it on the Object tab to hide it.";
                if (IsStarter)
                    return StarterPlacements.NoDetach;
                return GuidedTaskState.BindingTaskBlock(current, inspector.BindingUnavailable);
            default:
                return GuidedTaskState.BindingTaskBlock(current, inspector.BindingUnavailable);
        }
    }

    internal void Start(GuidedTaskKind kind)
    {
        var reason = Block(kind);
        if (reason != null)
        {
            feedback.Refuse(GuidedPlace, Name(kind), reason);
            return;
        }
        var fromInspector = !guided.Enabled;
        if (fromInspector)
            EndInspectorWork();
        session.Queue(GuidedPlace, "Target", pin =>
        {
            try
            {
                if (selected() is not { } current)
                    throw new InvalidOperationException(EditReasons.InspectFirst);
                guidedInspection = pin(current);
                guidedInspection.Validate(capabilities(), current.Identity, current.Handle);
                guidedPlacement = reads.PlacementValues();
                if (guidedPlacement == null)
                    throw new InvalidOperationException(NoPlacement);
                var flag =
                    kind == GuidedTaskKind.Activity
                        ? LiveSceneReads.OwnActivity(current)
                        : kind == GuidedTaskKind.Wreck && reads.CurrentWreck();
                guidedBefore =
                    kind == GuidedTaskKind.Placement || kind == GuidedTaskKind.Snap
                        ? reads.CurrentPlacement() ?? throw new InvalidOperationException(NoPlacement)
                    : kind == GuidedTaskKind.Activity || kind == GuidedTaskKind.Wreck ? new[] { YesNo(flag) }
                    : kind == GuidedTaskKind.MarkerId ? new[] { markerIds.CurrentMarkerId() }
                    : reads.CurrentBinding();
                if (fromInspector)
                    KeepInspectorReturn();
                guided.Start(kind, current, guidedBefore);
                feedback.View(FeedbackView());
                feedback.ClearPlace(GuidedPlace);
                guidedFields = guided.Draft;
                guidedFlag = guidedFlagBefore = flag;
                guidedSnap = null;
            }
            catch (Exception e)
            {
                feedback.Refuse(GuidedPlace, "Target", e, useBaseException: true);
            }
            ui.Presentation?.RequestRefresh();
        });
    }

    internal void DrawProblemTasks(UIPanelBuilder builder)
    {
        if (selected() is not { } current)
            return;
        if (ConstructionSegmentEditing.OffersConstructionRepair(current.ProblemDetails))
            ui.ProblemButton(builder, ConstructionSegmentEditing.RepairConstructionSegments, () =>
                    inspector.ShowTab(InspectorTab.Connections)
                )
                .Tooltip(
                    ConstructionSegmentEditing.RepairConstructionSegments,
                    ConstructionSegmentEditing.RepairConstructionSegmentsTip
                );
        if (!GuidedTaskState.OffersBindingRepair(current.ProblemDetails))
            return;
        var kind = IsStarter ? GuidedTaskKind.StarterPlacement : GuidedTaskKind.Binding;
        var reason = Block(kind);
        ui.ProblemButton(builder, "Repair with guided task", () => Start(kind))
            .Inactive(reason != null)
            .Tooltip(
                "Repair with guided task",
                EditReasons.Tooltip("Start a guided task to repair this track binding problem.", reason)
            );
    }

    internal void Draw(UIPanelBuilder builder)
    {
        guidedTab.Value = StepTab(guided.Step);
        builder.AddTabbedPanels(guidedTab, tabs =>
        {
            foreach (var name in StepTabs)
                tabs.AddTab(name, name, DrawBody);
        });
    }

    void DrawBody(UIPanelBuilder builder)
    {
        ui.ScrollBody(
            builder,
            ScenePatcherUi.TabBodyMinimumHeight,
            body =>
            {
                body.AddLabel(
                        "<style=Footnote>"
                            + (
                                guided.Kind == null
                                    ? "Choose one task for the inspected object."
                                    : ScenePatcherUi.Literal(Name(guided.Kind.Value))
                            )
                            + "</style>"
                    )
                    .TextWrap(TMPro.TextOverflowModes.Ellipsis, TMPro.TextWrappingModes.Normal)
                    .Height(32);
                if (guided.Step == GuidedTaskStep.Target)
                {
                    foreach (var kind in GuidedTaskState.Tasks)
                    {
                        var task = kind;
                        var reason = Block(task);
                        ui.Button(body, Name(task), () => Start(task))
                            .Inactive(reason != null)
                            .Tooltip(
                                Name(task),
                                EditReasons.Tooltip("Start this task for the inspected object.", reason)
                            );
                    }
                }
                else if (guided.Step == GuidedTaskStep.Values)
                    DrawValues(body);
                else if (guided.Step == GuidedTaskStep.Review)
                    DrawReview(body);
                else if (AppliedText is { } applied)
                    ScenePatcherUi.PlainLabel(body, applied);
            },
            addMask: false
        );
        ui.ActionRow(builder, Array.Empty<UiAct>(), null);
    }

    HistoryStep StepOf(long state)
    {
        try
        {
            return attachment()?.Session.StepOf(state) ?? HistoryStep.Stands;
        }
        catch
        {
            return HistoryStep.Stands;
        }
    }

    long? HistoryState()
    {
        try
        {
            return attachment()?.Session.HistoryState;
        }
        catch
        {
            return null;
        }
    }

    string TargetText() =>
        ScenePatcherUi.Breakable(
            ReferenceReadout.SceneObject(
                guided.TaskTarget.Identity,
                ReferenceReadout.Current(ReferenceStatus.Observed, inventory()?.IsStale == true)
            )
        );

    string PositionCaption => EnteredEditValues.PositionCaption(reads.GroupCenter());

    string SnapPosition(SnapRequest snap) => EnteredEditValues.PositionLine(reads.ShownPosition(snap.Placement));

    void DrawValues(UIPanelBuilder builder)
    {
        var choiceBlock = inspector.ChoiceBlock();
        ScenePatcherUi.Field(builder, "Target", TargetText());
        switch (guided.Kind)
        {
            case GuidedTaskKind.Placement:
                for (var group = 0; group < 2; group++)
                {
                    ui.ValueRow(
                        builder,
                        group == 0 ? PositionCaption : EnteredEditValues.PlacementGroups[group],
                        EnteredEditValues.PlacementUnits[group],
                        EnteredEditValues.AxisColumns,
                        guidedFields,
                        group * 3,
                        choiceBlock,
                        group != 0 ? "Rotation in degrees"
                            : reads.GroupCenter() ? EnteredEditValues.GroupCenterTip
                            : "Map coordinates",
                        column => true
                    );
                    if (group == 0)
                        ScenePatcherUi.StarterPositionNote(builder, IsStarter);
                }
                break;
            case GuidedTaskKind.Snap:
                var prepared = worldInteraction.PreparedSnap;
                ScenePatcherUi.Field(
                    builder,
                    "Snap target",
                    prepared == null
                        ? "Select a track or endpoint in the world and click Confirm."
                        : ScenePatcherUi.Breakable(
                            ReferenceReadout.Selection(prepared.Identity, ReferenceStatus.Observed)
                        )
                );
                if (prepared != null)
                {
                    ScenePatcherUi.Field(builder, PositionCaption, SnapPosition(prepared));
                    ScenePatcherUi.StarterPositionNote(builder, IsStarter);
                }
                break;
            case GuidedTaskKind.Activity:
                ui.TwoSegmentSwitch(
                    builder,
                    "Enabled",
                    guidedFlag,
                    () => SetFlag(true),
                    null,
                    "Disabled",
                    !guidedFlag,
                    () => SetFlag(false),
                    null,
                    compact: true
                );
                break;
            case GuidedTaskKind.Wreck:
                ScenePatcherUi.FieldLabel(builder, "Start derailed");
                ui.TwoSegmentSwitch(
                    builder,
                    YesNo(true),
                    guidedFlag,
                    () => SetFlag(true),
                    null,
                    YesNo(false),
                    !guidedFlag,
                    () => SetFlag(false),
                    null,
                    compact: true
                );
                ScenePatcherUi.PlainLabel(builder, StarterPlacements.WreckValuesHelp);
                break;
            case GuidedTaskKind.DetachBinding:
                ScenePatcherUi.PlainLabel(
                    builder,
                    "Remove the logical track binding without changing the object's placement or activity."
                );
                break;
            case GuidedTaskKind.MarkerId:
                markerIds.DrawRow(builder, guidedFields, choiceBlock, guided.Target?.Identity);
                if (choiceBlock == null)
                    ScenePatcherUi.PlainLabel(builder, ReplacementMarkerIdState.ReplacementIdInstruction);
                break;
            default:
                ui.ValueRow(
                    builder,
                    "Track location",
                    "m",
                    EnteredEditValues.TrackLocationColumns,
                    guidedFields,
                    0,
                    choiceBlock,
                    "Enter the segment ID, the end (a or b), and the distance in meters.",
                    column => column == 2
                );
                ui.DrawBindingProposal(builder, guidedFields, choiceBlock);
                break;
        }
    }

    static string YesNo(bool value) => value ? "Yes" : "No";

    void SetFlag(bool value)
    {
        guidedFlag = value;
    }

    void UsePicked()
    {
        if (PickedTarget() == null)
            return;
        EnteredEditValues.FillTrackLocation(guidedFields, worldInteraction.PickedTrackLocation);
    }

    ConfirmedSelection? PickedTarget()
    {
        var choice = worldInteraction.Selection?.Confirmed;
        var picked = (At: worldInteraction.PickedTrackLocation, Choice: worldInteraction.PickedTrackSelection);
        return
            choice?.Identity.Kind == SelectionKind.TrackSegment
            && ReferenceEquals(choice, picked.Choice)
            && picked.At != null
            && choice.Source != null
            && guided.Target != null
            && choice.Source.Equals(SelectionIdentity.SceneObject(guided.TaskTarget.Identity))
            ? choice
            : null;
    }

    string? ValuesBlock()
    {
        if (guided.Kind == GuidedTaskKind.Snap)
        {
            var request = guided.Step == GuidedTaskStep.Review ? guidedSnap : worldInteraction.PreparedSnap;
            return request == null ? ChooseSnapTarget : null;
        }
        if (guided.Kind == GuidedTaskKind.Placement)
            return inspector.EnteredPlacement(guidedFields, guidedPlacement, guided.Target) == null
                ? "One or more position or rotation values are invalid. " + WindowGuidance.EnterPlacement
                : EnteredEditValues.FieldReason(null, guidedFields, guidedBefore, EnteredEditValues.SamePlacement);
        if (guided.Kind == GuidedTaskKind.Binding || guided.Kind == GuidedTaskKind.StarterPlacement)
        {
            return EnteredEditValues.TrackLocation(guidedFields) == null
                ? "One or more track location values are missing or invalid. " + WindowGuidance.EnterTrackLocation
                : EnteredEditValues.FieldReason(
                    null,
                    guidedFields,
                    guidedBefore,
                    guided.Kind == GuidedTaskKind.StarterPlacement
                        ? EnteredEditValues.SameLocation
                        : EnteredEditValues.SameBinding,
                    EnteredEditValues.BindingIds
                );
        }
        if (guided.Kind == GuidedTaskKind.DetachBinding)
            return String.IsNullOrWhiteSpace(guidedBefore[0]) ? EnteredEditValues.AlreadyDetached : null;
        if (guided.Kind == GuidedTaskKind.Activity)
            return guidedFlag == guidedFlagBefore ? EnteredEditValues.SameActivity : null;
        if (guided.Kind == GuidedTaskKind.Wreck)
            return guidedFlag == guidedFlagBefore ? StarterPlacements.SameWreck : null;
        if (guided.Kind == GuidedTaskKind.MarkerId)
            return ReplacementMarkerIdState.MarkerIdSetReason(null, guidedFields[0], guidedBefore[0]);
        return null;
    }

    string Unchanged()
    {
        var follow = attachment()?.Session.FollowingOf(guided.TaskTarget.Identity) != null;
        const string track = " The object keeps following the same track or endpoint at the new offset.";
        switch (guided.Kind)
        {
            case GuidedTaskKind.Placement:
                return "Activity and logical bindings." + (follow ? track : "");
            case GuidedTaskKind.Snap:
                return "Rotation, activity, and logical bindings." + (follow ? track : "");
            case GuidedTaskKind.Activity:
                return "Placement and logical bindings.";
            case GuidedTaskKind.StarterPlacement:
                return "The marker's position and activity, the wreck setting, and other car placements.";
            case GuidedTaskKind.Wreck:
                return "Other car placements and the marker's position, activity, and track location.";
            case GuidedTaskKind.MarkerId:
                return "Placement, activity, and track binding. Every other scene marker that uses the old ID keeps its registration.";
            default:
                return IsPad ? "Activity." : "Physical placement and activity.";
        }
    }

    void DrawReview(UIPanelBuilder builder)
    {
        ScenePatcherUi.Field(builder, "Target", TargetText());
        builder.HStack(row =>
        {
            row.VStack(column =>
                {
                    ScenePatcherUi.Section(column, "Inspected state");
                    DrawSummary(column, guidedBefore, false);
                })
                .FlexibleWidth();
            row.VStack(column =>
                {
                    ScenePatcherUi.Section(column, "Proposed changes");
                    DrawSummary(column, guidedFields, true);
                })
                .FlexibleWidth();
        });
        if (IsPad && guided.Kind == GuidedTaskKind.Binding)
            ScenePatcherUi.PlainLabel(builder, "The patcher rebuilds the pad at the new track location.");
        ScenePatcherUi.Field(builder, "Unchanged", Unchanged());
    }

    void DrawSummary(UIPanelBuilder builder, string[] values, bool intended)
    {
        if (guided.Kind == GuidedTaskKind.Activity)
        {
            ScenePatcherUi.Field(builder, "Enabled", values[0]);
            return;
        }
        if (guided.Kind == GuidedTaskKind.MarkerId)
        {
            var status = intended ? ReferenceStatus.Stored : ui.MarkerIdReadoutStatus();
            ScenePatcherUi.Field(
                builder,
                intended ? "Replacement ID" : "Marker ID",
                ScenePatcherUi.Breakable(
                    ReferenceReadout.Id(ReferenceKind.Marker, values[0], status, captionNamesKind: true)
                )
            );
            return;
        }
        if (guided.Kind == GuidedTaskKind.Wreck)
        {
            ScenePatcherUi.Field(builder, "Start derailed", values[0]);
            return;
        }
        if (intended && guided.Kind == GuidedTaskKind.DetachBinding)
        {
            ScenePatcherUi.Field(builder, "Track binding", "Detached");
            return;
        }
        if (guided.Kind == GuidedTaskKind.Placement || guided.Kind == GuidedTaskKind.Snap)
        {
            ScenePatcherUi.Field(
                builder,
                PositionCaption,
                intended && guided.Kind == GuidedTaskKind.Snap
                    ? guidedSnap == null
                        ? "No snap target"
                        : SnapPosition(guidedSnap)
                    : EnteredEditValues.RunningLine(
                        EnteredEditValues.Axes,
                        values.Take(3).ToArray(),
                        EnteredEditValues.PlacementUnits[0]
                    )
            );
            ScenePatcherUi.Field(
                builder,
                EnteredEditValues.PlacementGroups[1],
                EnteredEditValues.RunningLine(
                    EnteredEditValues.Axes,
                    values.Skip(3).ToArray(),
                    EnteredEditValues.PlacementUnits[1]
                )
            );
            if (intended && guided.Kind == GuidedTaskKind.Snap)
                ScenePatcherUi.Field(
                    builder,
                    "Snap target",
                    ScenePatcherUi.Breakable(ReferenceReadout.Selection(guidedSnap?.Identity, ReferenceStatus.Observed))
                );
            return;
        }
        ScenePatcherUi.Field(
            builder,
            "Track location",
            ScenePatcherUi.Breakable(
                intended
                    ? CompactWindowLayout.LocationText(values, ReferenceStatus.Stored, "Detached")
                    : ui.StoredBindingReadout()
            )
        );
    }

    void Review()
    {
        var block = ValuesBlock();
        if (block != null)
        {
            feedback.Refuse(GuidedPlace, "Review", block);
            return;
        }
        if (guided.Kind == GuidedTaskKind.Activity || guided.Kind == GuidedTaskKind.Wreck)
            guidedFields[0] = YesNo(guidedFlag);
        guided.SetValues(guidedFields);
        guidedSnap = worldInteraction.PreparedSnap;
        guided.Review();
        feedback.View(FeedbackView());
        session.Queue(
            GuidedPlace,
            "Review",
            pin =>
            {
                try
                {
                    if (selected() is not { } inspected)
                        throw new InvalidOperationException(EditReasons.InspectFirst);
                    pin(inspected).Validate(capabilities(), guided.TaskTarget.Identity, guided.TaskTarget.Handle);
                    GuidedInspection.Validate(capabilities(), guided.TaskTarget.Identity, guided.TaskTarget.Handle);
                    guided.Review();
                    var current = attachment()?.Session;
                    var refusal = guided.CheckReview(
                        current == null ? null : (Func<TargetIdentity, string?, string?>)current.MarkerIdRefusal,
                        GuidedValuesRecovery
                    );
                    if (refusal != null)
                        feedback.Refuse(GuidedPlace, "Review", refusal);
                    else
                        feedback.ClearPlace(GuidedPlace);
                }
                catch (Exception e)
                {
                    feedback.Refuse(GuidedPlace, "Review", e, useBaseException: true);
                    guided.Review(null, GuidedRecovery);
                }
                ui.Presentation?.RequestRefresh();
            },
            () => guided.Review(null, GuidedRecovery)
        );
    }

    void ResetTarget()
    {
        session.CancelRequest("you released the task's target before the action could run");
        ReleaseChoice();
        guided.Open();
        guidedInspection = null;
        guidedSnap = null;
        feedback.View(FeedbackView());
        guidedFields = guidedBefore = Array.Empty<string>();
        guidedPlacement = null;
    }

    internal UiAct[] Acts()
    {
        var wait = Wait();
        if (guided.Step == GuidedTaskStep.Applied)
            return new[]
            {
                ScenePatcherUi.Slot(
                    "Back to inspector",
                    "Return to Inspector with the same object selected.",
                    null,
                    () =>
                    {
                        var target = guided.BackToInspector();
                        Cancel();
                        session.Reselect(target);
                    }
                ),
                ScenePatcherUi.Slot("Another guided task", "Return to the task list.", null, ResetTarget),
            };
        if (guided.Step == GuidedTaskStep.Target)
            return new[]
            {
                ScenePatcherUi.Slot(
                    "Inspector",
                    "Leave Guided mode and return to Inspector.",
                    wait,
                    Leave,
                    "Return to Inspector"
                ),
            };
        if (guided.Step == GuidedTaskStep.Values)
        {
            var back = ScenePatcherUi.Slot(
                "Back",
                "Discard the entered values and return to Target.",
                wait,
                ResetTarget
            );
            var next = ScenePatcherUi.Typed(
                ScenePatcherUi.Slot("Next", "Review your changes without applying them.", wait, Review),
                () => Wait() ?? ValuesBlock()
            );
            return new[] { back }
                .Concat(WorldActs(wait, () => inspector.ShowTab(InspectorTab.Connections)))
                .Concat(new[] { next })
                .ToArray();
        }
        return new[] { ScenePatcherUi.Slot("Back", "Return to Values and keep the draft.", wait, () =>
            {
                guided.Back();
                feedback.View(FeedbackView());
                guidedFields = guided.Draft;
                if (guided.Kind == GuidedTaskKind.Snap)
                    worldInteraction.RestoreSnap(guidedSnap);
            }), ScenePatcherUi.Typed(ScenePatcherUi.Slot("Apply", "Apply the reviewed changes.", wait, Apply), () => Wait() ?? guided.ApplyBlock ?? ValuesBlock()), ScenePatcherUi.Slot("Target", "Discard the entered values and return to Target.", wait, ResetTarget) };
    }

    internal UiAct[] WorldActsInPlace(string? wait) => WorldActs(wait, null);

    UiAct[] WorldActs(string? wait, Action? beforeSegment)
    {
        if (SnapValues)
            return new[]
            {
                ScenePatcherUi.Slot("Track", "Choose the track to snap to.", wait, () =>
                    world.BeginSnap(SelectionKind.TrackSegment)
                ),
                ScenePatcherUi.Slot("Node", "Choose the endpoint to snap to.", wait, () =>
                    world.BeginSnap(SelectionKind.TrackNode)
                ),
            };
        if (TrackValues)
            return new[] { ScenePatcherUi.Slot("Segment", "Choose a track segment in the world.", wait, () =>
                {
                    beforeSegment?.Invoke();
                    world.BeginSelection(
                        SelectionKind.TrackSegment,
                        selected(),
                        trackPurpose: guided.Kind == GuidedTaskKind.Binding
                            ? TrackPickPurpose.MarkerBinding
                            : TrackPickPurpose.Other
                    );
                }), ScenePatcherUi.Slot("Picked", "Fill the fields from the confirmed track location.", wait ?? (PickedTarget() != null ? null : "Select a track segment and click Confirm."), UsePicked) };
        return Array.Empty<UiAct>();
    }

    SessionEdit Operation()
    {
        var identity = guided.TaskTarget.Identity;
        switch (guided.Kind)
        {
            case GuidedTaskKind.Snap:
                return (_, _) =>
                    (worldInteraction.Snap ?? throw new InvalidOperationException(SnapUnavailable)).Apply(guidedSnap);
            case GuidedTaskKind.Activity:
                return SessionEdits.Edit(identity, null, guidedFlag);
            case GuidedTaskKind.DetachBinding:
                return SessionEdits.Bind(identity, MarkerBinding.Detached);
            case GuidedTaskKind.MarkerId:
                return SessionEdits.SetMarkerId(identity, guidedFields[0]);
            case GuidedTaskKind.Wreck:
                return SessionEdits.SetStarterWreck(identity, guidedFlag);
            case GuidedTaskKind.Binding:
            case GuidedTaskKind.StarterPlacement:
                var location = EnteredEditValues.TrackLocation(guidedFields)
                    ?? throw new InvalidOperationException(
                        "One or more track location values are missing or invalid. " + WindowGuidance.EnterTrackLocation
                    );
                return guided.Kind == GuidedTaskKind.StarterPlacement
                    ? SessionEdits.PlaceStarter(identity, location)
                    : SessionEdits.Bind(identity, MarkerBinding.At(location));
            default:
                var placement = inspector.EnteredPlacement(guidedFields, guidedPlacement, guided.Target)
                    ?? throw new InvalidOperationException(
                        "One or more position or rotation values are invalid. " + WindowGuidance.EnterPlacement
                    );
                return SessionEdits.Edit(identity, placement, null);
        }
    }

    void Apply()
    {
        FeedbackPlace place;
        string action;
        bool consumes;
        var requestKind = RequestKind.Other;
        var effect = PlacementEffect.None;
        var location = EnteredEditValues.TrackLocation(guidedFields);
        var markerId = guided.Kind == GuidedTaskKind.MarkerId ? guidedFields[0] : null;
        switch (guided.Kind)
        {
            case GuidedTaskKind.Snap:
                place = PatcherBehaviour.SnapPlace;
                action = "Physical snap";
                consumes = true;
                requestKind = RequestKind.Snap;
                effect = PlacementEffect.Fixes;
                break;
            case GuidedTaskKind.Activity:
                place = PatcherBehaviour.ActivityPlace;
                action = guidedFlag ? "Enable" : "Disable";
                consumes = false;
                break;
            case GuidedTaskKind.DetachBinding:
                place = PatcherBehaviour.BindingPlace;
                action = "Track detachment";
                consumes = false;
                break;
            case GuidedTaskKind.MarkerId:
                place = ReplacementMarkerIdPanel.MarkerIdPlace;
                action = ReplacementMarkerIdState.SetMarkerId + " " + markerId;
                consumes = false;
                break;
            case GuidedTaskKind.Wreck:
                place = PatcherBehaviour.WreckPlace;
                action = StarterPlacements.WreckAction(guidedFlag);
                consumes = false;
                break;
            case GuidedTaskKind.Binding:
                place = PatcherBehaviour.BindingPlace;
                location = reads.StoredBinding(location);
                action =
                    location == null
                        ? "Track binding"
                        : EnteredEditValues.BindingAction(location.Segment, location.End, location.Distance);
                consumes = true;
                break;
            case GuidedTaskKind.StarterPlacement:
                place = PatcherBehaviour.BindingPlace;
                action =
                    location == null
                        ? "Track location"
                        : EnteredEditValues.StarterAction(location.Segment, location.End, location.Distance);
                consumes = true;
                break;
            default:
                place = PatcherBehaviour.PlacementPlace;
                action = "Placement";
                consumes = false;
                effect = PlacementEffect.Fixes;
                break;
        }
        var block = ValuesBlock();
        if (block != null)
        {
            feedback.Refuse(place, action, block);
            guided.Complete(false, null, GuidedValuesRecovery);
            return;
        }
        guided.Complete(false, null, null);
        var checkedTarget = false;
        session.Edit(
            place,
            action,
            (current, inspection) =>
            {
                var target = GuidedInspection;
                target.Validate(capabilities(), guided.TaskTarget.Identity, guided.TaskTarget.Handle);
                checkedTarget = true;
                return Operation()(current, target);
            },
            consumes,
            kind: requestKind,
            effect: effect,
            completed: applied =>
            {
                var cleanup =
                    !applied
                    && guided.Target != null
                    && attachment()?.Session.CleanupUnverified(guided.TaskTarget.Identity) == true;
                var step = applied ? HistoryState() : null;
                guided.Complete(
                    applied,
                    null,
                    applied ? null
                        : cleanup ? "Return to Inspector and click Recheck before trying again."
                        : checkedTarget ? GuidedValuesRecovery
                        : GuidedRecovery,
                    step
                );
                feedback.View(FeedbackView(), preserve: true);
                ui.Presentation?.RequestRefresh();
            }
        );
    }
}
