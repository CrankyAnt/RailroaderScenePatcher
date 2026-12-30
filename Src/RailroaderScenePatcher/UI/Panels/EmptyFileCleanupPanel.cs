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
using RailroaderScenePatcher.UI.Window;
using TMPro;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Panels;

internal sealed class EmptyFileCleanupPanel(
    ScenePatcherUi ui,
    Func<MapEditorAttachment?> attachment,
    EditFeedback feedback,
    (
        Func<WindowLock> WindowLock,
        Func<string?> EditingBlock,
        Func<bool> Busy,
        Func<string?> ChangeStamp,
        Func<bool> InventoryStale,
        QueueRun Queue,
        Action BeginEdit,
        Func<EditDrafts?> ReadDrafts,
        Action<EditDrafts?> RemovedAll
    ) session
)
{
    const string RemoveAllModifications = "Remove all modifications";
    const string RemoveEmptyFile = "Remove empty scene patch file";
    const string CleanupPending = "Save will remove the empty scene patch file and the Scene Patcher dependency.";
    const string ReviewRemoval = "Check the scene patch file in Session details. " + WindowGuidance.SelectActionAgain;
    const string NoEditing = "editing is unavailable";
    static readonly FeedbackPlace RecoveryPlace = ScenePatchFileRecoveryPanel.RecoveryPlace;

    internal string? CleanupCommandBlock() =>
        session.WindowLock().Reason
        ?? session.EditingBlock()
        ?? (
            attachment()?.Session.Blocked is string blocked
                ? blocked + " See Session details for recovery options."
                : null
        )
        ?? (session.Busy() ? "Wait for the current edit to finish." : null);

    internal void RemoveWithCleanup(
        TargetIdentity identity,
        FeedbackPlace place,
        Func<bool> sameTarget,
        Action<EmptyFileChoice?, Action?> remove
    ) => RemoveWithCleanup(new[] { identity }, place, sameTarget, remove);

    internal void RemoveWithCleanup(
        IReadOnlyList<TargetIdentity> targets,
        FeedbackPlace place,
        Func<bool> sameTarget,
        Action<EmptyFileChoice?, Action?> remove
    )
    {
        var count = attachment()?.Session.ModificationCount ?? 0;
        Review(
            place,
            InspectorLayout.RemoveModification,
            count > 1
                ? "Removing these " + count + " modifications leaves the scene patch file empty."
                : "Removing this modification leaves the scene patch file empty.",
            editor => editor.Session.CleanupForRemoval(targets),
            sameTarget,
            (_, choice, _, validate) => remove(choice, validate),
            () => remove(null, null)
        );
    }

    void Review(
        FeedbackPlace place,
        string action,
        string introduction,
        Func<MapEditorAttachment, IReadOnlyList<string>?> content,
        Func<bool> sameTarget,
        Action<MapEditorAttachment, EmptyFileChoice, string?, Action> apply,
        Action? proceedWithoutQuestion = null
    )
    {
        if (CleanupCommandBlock() is string reason)
        {
            feedback.Refuse(place, action, reason);
            return;
        }
        if (attachment() is not { } editor)
        {
            feedback.Refuse(place, action, NoEditing);
            return;
        }
        session.BeginEdit();
        var current = editor.Session;
        try
        {
            var unknown = content(editor);
            if (unknown == null)
            {
                if (sameTarget())
                    proceedWithoutQuestion?.Invoke();
                return;
            }
            var history = current.HistoryState;
            var stamp = session.ChangeStamp();
            var fileVersion = current.VersionState;
            var observedVersion = current.ObservedVersion;
            var document = current.ScenePatchFileText;
            void ValidateReview()
            {
                if (
                    !ReferenceEquals(editor, attachment())
                    || ui.Presentation?.IsOpen != true
                    || !sameTarget()
                    || current.HistoryState != history
                    || session.ChangeStamp() != stamp
                    || current.VersionState != fileVersion
                    || current.ObservedVersion != observedVersion
                    || current.ScenePatchFileText != document
                    || !(content(editor)?.SequenceEqual(unknown, StringComparer.Ordinal) ?? false)
                )
                    throw new InvalidOperationException(
                        "The editing session changed. " + WindowGuidance.SelectActionAgain
                    );
            }
            var answered = false;
            void Choose(EmptyFileChoice choice, Action dismiss)
            {
                if (answered)
                    return;
                answered = true;
                dismiss();
                if (
                    choice == EmptyFileChoice.Cancel
                    || !ReferenceEquals(editor, attachment())
                    || ui.Presentation?.IsOpen != true
                )
                    return;
                try
                {
                    if (CleanupCommandBlock() is string blocked)
                    {
                        feedback.Refuse(place, action, blocked);
                        return;
                    }
                    ValidateReview();
                    apply(editor, choice, observedVersion, ValidateReview);
                }
                catch (Exception e)
                {
                    feedback.RefuseWithGuidance(place, action, e, ReviewRemoval);
                }
            }
            ConfirmDialog.Show(
                RemoveEmptyFile + "?",
                introduction + "\nRemove the empty scene patch file and the Scene Patcher dependency on the next Save?",
                600,
                (buttons, dismiss) =>
                {
                    buttons.AddButtonMedium("Cancel", () => Choose(EmptyFileChoice.Cancel, dismiss));
                    buttons.AddButtonMedium("Keep", () => Choose(EmptyFileChoice.Keep, dismiss));
                    buttons.AddButtonMedium("Remove on Save", () => Choose(EmptyFileChoice.Remove, dismiss));
                },
                onCancel: dismiss => Choose(EmptyFileChoice.Cancel, dismiss),
                extraContent: unknown.Count == 0
                    ? null
                    : builder =>
                    {
                        ScenePatcherUi.PlainLabel(
                            builder,
                            "Deleting the file also discards these unrecognized fields."
                        );
                        var fields = String.Join("\n", unknown);
                        if (unknown.Count == 1 && fields.Length <= 60)
                            ScenePatcherUi.PlainLabel(builder, fields);
                        else
                        {
                            var view = ui.LivePresentation.Scroll(
                                builder,
                                0,
                                body => ScenePatcherUi.PlainLabel(body, fields),
                                keepPosition: false
                            );
                            var scroll = view.GetComponent<ScrollRect>();
                            var label = scroll.content.GetComponentInChildren<TMP_Text>();
                            var layout = view.GetComponent<LayoutElement>();
                            layout.minHeight = layout.preferredHeight = Mathf.Min(
                                100f,
                                label.GetPreferredValues(fields, 480f, 0).y + 12f
                            );
                            layout.flexibleHeight = 0;
                        }
                    }
            );
        }
        catch (Exception e)
        {
            feedback.RefuseWithGuidance(place, action, e, ReviewRemoval);
        }
    }

    internal void Draw(UIPanelBuilder builder)
    {
        if (attachment()?.Session is not { } current)
            return;
        if (current.HasPendingEmptyFileCleanup)
        {
            ScenePatcherUi.PlainLabel(builder, CleanupPending);
            return;
        }
        if (current.Blocked != null || current.VersionState != FileVersionState.None)
            return;
        var blocked = CleanupCommandBlock();
        if (current.ModificationCount > 0)
        {
            const string tip =
                "Remove every modification in the edited mod's scene patch file. If that would leave an empty file, Scene Patcher asks what to do with it before removing anything.";
            ui.Button(builder, RemoveAllModifications, () =>
                    Review(
                        RecoveryPlace,
                        RemoveAllModifications,
                        "Removing all modifications leaves the scene patch file empty.",
                        editor => editor.Session.CleanupForRemoveAll(),
                        () => ui.LivePresentation.DetailsOpen,
                        (_, choice, shownVersion, validate) => RemoveAllWithCleanup(choice, shownVersion, validate),
                        () => RemoveAllWithCleanup(null, current.ObservedVersion, null)
                    )
                )
                .Disable(blocked != null)
                .Tooltip(RemoveAllModifications, EditReasons.Tooltip(tip, blocked));
        }
        else if (current.CanOfferEmptyFileCleanup)
        {
            const string tip =
                "Choose whether to remove the empty scene patch file and the Scene Patcher dependency the next time you click Save.";
            ui.Button(builder, RemoveEmptyFile, () =>
                    Review(
                        RecoveryPlace,
                        RemoveEmptyFile,
                        "The scene patch file has no modifications.",
                        editor => editor.Session.CanOfferEmptyFileCleanup ? editor.Session.CleanupUnknownContent : null,
                        () => ui.LivePresentation.DetailsOpen,
                        (editor, choice, shownVersion, _) => ChooseEmptyFileCleanup(editor, choice, shownVersion)
                    )
                )
                .Disable(blocked != null)
                .Tooltip(RemoveEmptyFile, EditReasons.Tooltip(tip, blocked));
        }
    }

    void RemoveAllWithCleanup(EmptyFileChoice? choice, string? shownVersion, Action? validateReview)
    {
        session.BeginEdit();
        session.Queue(RecoveryPlace, RemoveAllModifications, _ =>
        {
            if (session.InventoryStale())
            {
                feedback.Refuse(
                    RecoveryPlace,
                    RemoveAllModifications,
                    new Refusal(
                        RefusalCode.StaleInventory,
                        SceneInventory.StaleRefusal + ". " + WindowGuidance.RefreshAction + " and try again."
                    )
                );
                return;
            }
            try
            {
                validateReview?.Invoke();
                if (attachment() is not { } editor)
                    throw new InvalidOperationException(NoEditing);
                var drafts = session.ReadDrafts();
                var outcome = editor.Session.RemoveAll(choice, shownVersion);
                if (!outcome.Applied)
                {
                    RemovalFailed(RemoveAllModifications, outcome);
                    return;
                }
                session.RemovedAll(drafts);
                feedback.Report(
                    RecoveryPlace,
                    outcome.Notice
                        ?? (
                            editor.Session.Milestones.HasOwnLinksOrMarks
                                ? "All scene object modifications removed. Links of props and structures and milestone marks stay in the file. Clear them under Milestones."
                                : "All modifications removed."
                        ),
                    StatusTone.Plain
                );
                editor.RefreshChrome();
            }
            catch (Exception e)
            {
                feedback.RefuseWithGuidance(RecoveryPlace, RemoveAllModifications, e, ReviewRemoval);
            }
        });
    }

    void RemovalFailed(string action, Outcome outcome)
    {
        PatcherLog.Debug(() => action + ": " + outcome.Error);
        if (outcome.Failure == FailureKind.None)
            feedback.Refuse(RecoveryPlace, action, ReviewRemoval);
        else if (outcome.Failure == FailureKind.Refused)
            feedback.Refuse(
                RecoveryPlace,
                action,
                "Check the affected modifications on the Changes tab. " + WindowGuidance.RecheckBeforeEditing
            );
        else
            feedback.ReportFailure(
                RecoveryPlace,
                action,
                outcome,
                "Check the affected modifications in Session details."
            );
    }

    void ChooseEmptyFileCleanup(MapEditorAttachment editor, EmptyFileChoice choice, string? shownVersion)
    {
        var outcome = editor.Session.ChooseEmptyFileCleanup(choice, shownVersion);
        if (!outcome.Applied)
        {
            RemovalFailed(RemoveEmptyFile, outcome);
            return;
        }
        editor.RefreshChrome();
        ui.Presentation?.RequestRefresh();
    }
}
