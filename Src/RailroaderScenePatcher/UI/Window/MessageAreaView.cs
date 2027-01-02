// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Panels;
using RailroaderScenePatcher.World;
using TMPro;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window;

internal sealed class MessageAreaView(
    ScenePatcherUi ui,
    InspectorActions act,
    EditFeedback feedback,
    FilePanel filePanel,
    PadBindingController padBinding
)
{
    const float FullWindowHeight = 90;

    GameObject? gizmoDragMessage,
        padDragMessage;
    UIPanel? section;

    internal static string PickPrompt(PendingSelection pending) =>
        pending.Purpose switch
        {
            null => "Choose an object",
            TrackPickPurpose.CircuitStart => "Select the track where the circuit route starts",
            TrackPickPurpose.CircuitEnd => "Select the track where the circuit route ends",
            TrackPickPurpose.CircuitIsland => "Select where the road crosses the circuit route",
            TrackPickPurpose.Snap => "Choose the snap target",
            _ => pending.Kind == SelectionKind.TrackSegment ? "Choose a track" : "Choose an endpoint",
        };

    internal void ResetLiveDragVisuals()
    {
        gizmoDragMessage = null;
        padDragMessage = null;
        section = null;
    }

    internal void ShowLiveGizmoDrag(bool dragging)
    {
        if (gizmoDragMessage != null && gizmoDragMessage.activeSelf != dragging)
            gizmoDragMessage.SetActive(dragging);
        var padDragging = padBinding.Dragging;
        if (padDragMessage != null && padDragMessage.activeSelf != padDragging)
            padDragMessage.SetActive(padDragging);
    }

    internal void Draw(
        UIPanelBuilder builder,
        float takenAbove,
        Func<(InspectorSnapshot View, bool Stale, bool HasTerrain, string? ModificationBlock)> read
    )
    {
        builder.AddHRule();
        var height = (ui.LivePresentation.Compact ? CompactWindowLayout.MessageHeight : FullWindowHeight) - takenAbove;
        var messageArea = ui.LivePresentation.Scroll(
            builder,
            height,
            lines => section = lines.AddRebuildableSection(DrawLines),
            false
        );
        void DrawLines(UIPanelBuilder lines)
        {
            lines.ConfigureLayout(CompactWindowLayout.Spacing);
            var (view, stale, hasTerrain, modificationBlock) = read();
            DrawMessages(lines, view, stale, hasTerrain, modificationBlock);
        }
        ScenePatcherUi.EnsureViewportMask(messageArea.GetComponent<ScrollRect>().viewport);
        var area = messageArea.GetComponent<LayoutElement>();
        area.preferredHeight = height;
        area.flexibleHeight = 0;
    }

    internal void Refresh() => section?.SetNeedsRebuild();

    void DrawMessages(
        UIPanelBuilder lines,
        InspectorSnapshot view,
        bool stale,
        bool hasTerrain,
        string? modificationBlock
    )
    {
        var save = view.Save;
        var inspected = view.Inspected;
        var world = view.World;
        var pending = world.ReportedChoice;
        string? source = null,
            state = "";
        var stateActions = MessageAction.None;
        var messages = feedback.Messages;
        var version = save.FileVersion;
        var primary = EditFeedback.Primary(version, save.WorkingPlace != null, pending != null);
        var selectionProblemMarkup = world.SelectionProblem is { } problem
            ? ScenePatcherUi.ToneMarkup(problem.Text, problem.Tone)
            : "";
        if (primary == EditFeedback.PrimaryMessage.Working)
        {
            source = save.WorkingPlace;
            state = "In progress...";
        }
        else if (primary == EditFeedback.PrimaryMessage.WorldChoice && pending != null && world.SelectionAvailable)
        {
            source = "World choice";
            state = WorldChoiceMarkup(pending, world, selectionProblemMarkup);
        }
        else if (primary == EditFeedback.PrimaryMessage.BackupDiagnosis)
        {
            source = ScenePatchFileRecoveryPanel.RecoveryPlace.Name;
            state = ScenePatcherUi.Literal(EditFeedback.BackupNotice(version));
        }
        else if (world.SelectionProblem != null)
        {
            source = world.SelectionProblem?.FromMarkings == true ? null : "World choice";
            state = selectionProblemMarkup;
        }
        else if (inspected.Managed != null)
        {
            state = null;
        }
        else if (inspected.Selection.Any && save.FooterEditBlock is string block)
        {
            source = "Editing";
            state = ScenePatcherUi.Tint(ScenePatcherUi.Amber, EditReasons.EditingLine(block));
        }
        else if (
            feedback.Recovery?.Kind != FailureKind.IncompleteCleanup
            && feedback.Recovery?.Kind != FailureKind.Blocked
            && inspected.CleanupState is string cleanup
        )
        {
            source = "Editing";
            state = ScenePatcherUi.Tint(ScenePatcherUi.Amber, cleanup);
            if (!inspected.CleanupNeedsReload)
                stateActions = MessageAction.Recheck;
        }
        else if (
            !messages.Any(message => message.Actions.HasFlag(MessageAction.Retry))
            && StoppedTerrainMessage(inspected, hasTerrain) is string stoppedTerrain
        )
        {
            source = PatcherBehaviour.TerrainPlace.Name;
            state = ScenePatcherUi.Tint(ScenePatcherUi.Red, stoppedTerrain);
            stateActions = MessageAction.Retry;
        }

        UiAct Recheck() => RecheckAct(inspected, modificationBlock);
        UiAct Retry() => RetryTerrainAct(save, inspected, hasTerrain);

        gizmoDragMessage = ScenePatcherUi
            .MessageSlot(
                lines,
                PatcherBehaviour.GizmoPlace.Name,
                ScenePatcherUi.Literal(WorldState.GizmoDragging),
                false
            )
            .gameObject;
        padDragMessage = ScenePatcherUi
            .MessageSlot(
                lines,
                PatcherBehaviour.BindingPlace.Name,
                ScenePatcherUi.Literal(PadBindingWindow.PadGizmoDragging),
                false
            )
            .gameObject;
        ShowLiveGizmoDrag(world.GizmoActive);
        var shownFeatures = save.ShownFeatures is { IsActive: true } active ? active : null;
        var confirmationsLast =
            shownFeatures != null && inspected.HiddenInView && messages.All(message => message.Tone == StatusTone.Good);
        if (state is { Length: > 0 })
        {
            ScenePatcherUi.MessageSlot(lines, source, state, false);
            DrawActions(lines, stateActions, Recheck, Retry);
        }
        if (!confirmationsLast)
            ReportSlots();
        if (stale && !filePanel.Locked && messages.All(message => message.RefusalCode != RefusalCode.StaleInventory))
            ScenePatcherUi.MessageSlot(
                lines,
                InventoryPresentationState.StaleWord,
                ScenePatcherUi.Tint(ScenePatcherUi.Amber, InventoryPresentationState.StaleNotice),
                false
            );

        if (save.ModSettings.Problem != null)
            ScenePatcherUi.MessageSlot(
                lines,
                "Mod settings",
                ScenePatcherUi.Tint(ScenePatcherUi.Amber, ModFeatureRow.SettingsNotice(save.ModSettings.State)),
                false
            );

        if (shownFeatures != null)
            ScenePatcherUi.MessageSlot(
                lines,
                FeatureViewList.Title,
                ScenePatcherUi.Tint(
                    ScenePatcherUi.Amber,
                    FeatureViewList.Notice(shownFeatures, inspected.HiddenInView)
                ),
                false
            );
        if (confirmationsLast)
            ReportSlots();

        void ReportSlots()
        {
            for (var i = 0; i < messages.Count; i++)
                ReportSlot(i);
        }

        void ReportSlot(int i)
        {
            var message = messages[i];
            var older = i > 0;
            var tone = ScenePatcherUi.ToneColor(message.Tone);
            var text = message.BesideSource;
            var slot = ScenePatcherUi
                .MessageSlot(
                    lines,
                    message.Source.Name,
                    ScenePatcherUi.PathBreaks(
                        tone == null
                            ? ScenePatcherUi.Literal(text)
                            : ScenePatcherUi.Tint(tone + (older ? "80" : ""), text)
                    ),
                    older
                )
                .GetComponentInChildren<TMP_Text>(true);
            var actionRow = DrawActions(lines, message.Actions, Recheck, Retry);
            ui.AddTyped(() =>
            {
                if (slot != null && !feedback.Messages.Contains(message))
                {
                    slot.text = "";
                    if (actionRow != null)
                        actionRow.gameObject.SetActive(false);
                }
            });
        }
    }

    static string WorldChoiceMarkup(PendingSelection pending, WorldState world, string selectionProblemMarkup)
    {
        var intro = pending.ListOpen
            ? ScenePatcherUi.Tint(ScenePatcherUi.Blue, pending.OfferCountText + " ")
                + ScenePatcherUi.Literal(PendingSelection.SeveralOffers)
            : ScenePatcherUi.Literal(PickPrompt(pending) + " in the world.");
        var paused = pending.InspectOnly
            ? ""
            : ScenePatcherUi.Literal(" Map Editor selection is paused. Click Cancel to resume it.");
        var problem =
            pending.Problem == null || pending.ListOpen
                ? ""
                : " " + ScenePatcherUi.ToneMarkup(pending.Problem, pending.ProblemTone);
        var blocker =
            world.InputProblem == null ? "" : " " + ScenePatcherUi.Tint(ScenePatcherUi.Red, world.InputProblem);
        var selectionError = world.SelectionProblem == null ? "" : " " + selectionProblemMarkup;
        return intro + paused + problem + blocker + selectionError;
    }

    RectTransform? DrawActions(UIPanelBuilder builder, MessageAction actions, Func<UiAct> recheck, Func<UiAct> retry)
    {
        if (actions == MessageAction.None)
            return null;
        var row = new List<UiAct>(3);
        if (actions.HasFlag(MessageAction.Recheck))
            row.Add(recheck());
        if (actions.HasFlag(MessageAction.Retry))
            row.Add(retry());
        if (actions.HasFlag(MessageAction.Guide))
            row.Add(GuideAct());
        return row.Count == 0 ? null : ui.ActionRow(builder, row.ToArray(), null);
    }

    UiAct RecheckAct(InspectorSnapshot.InspectedState inspected, string? modificationBlock)
    {
        var identity = inspected.Selected?.Identity;
        var block = inspected.CleanupNeedsReload
            ? ModObjects.UnfinishedRemoval + " " + WindowGuidance.ReloadMapEditor
            : modificationBlock;
        return ScenePatcherUi.Slot(
            "Recheck",
            "Compare the object with the scene patch file after a failed edit. Apply the file's settings wherever they differ.",
            block,
            () =>
            {
                if (identity == null)
                    return;
                act.Inspect();
                act.Edit(
                    PatcherBehaviour.ModificationPlace,
                    "Recheck",
                    SessionEdits.Recheck(identity),
                    new() { Unguarded = true }
                );
            }
        );
    }

    static UiAct GuideAct() =>
        ScenePatcherUi.Slot(
            "Guide",
            "Open the guide for the failed action.",
            null,
            () => GuideLinks.Open(GuideLinks.FailedAction),
            "Guide for the failed action"
        );

    static (TargetIdentity? Target, DependentOutput? Output) PendingTerrain(
        InspectorSnapshot.InspectedState inspected,
        bool hasTerrain
    )
    {
        if (!hasTerrain || !inspected.Editable || inspected.Selected is not { } selected)
            return (null, null);
        if (inspected.Output(selected, out _) is not { } output)
            return (null, null);
        if (output.Outstanding.Count != 0)
            return (selected.Identity, output);
        var dissolved = OutlinerGrouping.DissolvedGroupOf(inspected.Inventory?.Entries, selected);
        if (dissolved != null && inspected.Output(dissolved, out _, group: true) is { Outstanding.Count: > 0 } held)
            return (dissolved.Identity, held);
        return (null, output);
    }

    static string? StoppedTerrainMessage(InspectorSnapshot.InspectedState inspected, bool hasTerrain) =>
        PendingTerrain(inspected, hasTerrain) is { Target: not null, Output.Error: { } error }
            ? "Terrain update stopped: " + error.TrimEnd('.') + ". " + WindowGuidance.ClickRetry
            : null;

    UiAct RetryTerrainAct(InspectorSnapshot.SaveState save, InspectorSnapshot.InspectedState inspected, bool hasTerrain)
    {
        var block = EditReasons.NeedsOneObject(inspected.Selection) ?? save.EditBlock;
        var (retried, _) = PendingTerrain(inspected, hasTerrain);
        var idle = block ?? (retried == null ? "No terrain output is pending." : null);
        return ScenePatcherUi.Slot(
            "Retry",
            "Ask the game to rebuild the pending terrain output.",
            idle,
            () =>
            {
                if (retried == null || act.RetryTerrain(retried) is not { } outcome)
                    return;
                feedback.Report(
                    PatcherBehaviour.TerrainPlace,
                    outcome.Applied ? "Terrain requested again." : "Terrain retry refused: " + outcome.Error,
                    outcome.Applied ? StatusTone.Good : StatusTone.Bad
                );
            },
            "Retry terrain output"
        );
    }
}
