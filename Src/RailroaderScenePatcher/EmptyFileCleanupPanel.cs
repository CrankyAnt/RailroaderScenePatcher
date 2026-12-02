// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core;
using TMPro;
using UI.Builder;
using UI.Common;
using UnityEngine.UI;

namespace RailroaderScenePatcher {
    public sealed partial class PatcherBehaviour {
        const string RemoveAllModifications = "Remove all modifications";
        const string RemoveEmptyFile = "Remove empty scene patch file";
        const string CleanupPending = "Save will remove the empty scene patch file and the Scene Patcher dependency.";

        string CleanupCommandBlock() => WindowLockReason ?? EditingBlock()
            ?? (attachment?.Session.Blocked is string blocked ? blocked + " The recovery choices are in the session details." : null)
            ?? (Requests.Busy ? "Wait for the current edit to finish." : null);

        void RemoveWithCleanup(TargetIdentity identity, string place, Func<bool> sameTarget, Action<EmptyFileChoice?, Action> remove) {
            ReviewEmptyFileCleanup(place, CommandBand.RemoveModification, "Removing this modification leaves the scene patch file empty.",
                session => session.CleanupForRemoval(identity), sameTarget, (choice, validate) => remove(choice, validate), () => remove(null, null));
        }

        static Outcome RemoveModification(PatchEditingSession session, TargetIdentity target, InspectedTarget inspected, EmptyFileChoice? choice) =>
            choice.HasValue ? session.Remove(target, inspected, choice.Value) : session.Remove(target, inspected);

        void ReviewEmptyFileCleanup(string place, string action, string introduction,
            Func<PatchEditingSession, IReadOnlyList<string>> content, Func<bool> sameTarget, Action<EmptyFileChoice, Action> apply,
            Action proceedWithoutQuestion = null) {
            if (CleanupCommandBlock() is string reason) {
                feedback.Refuse(place, action, reason);
                return;
            }
            var editor = attachment;
            var session = editor.Session;
            try {
                var unknown = content(session);
                if (unknown == null) {
                    if (sameTarget()) proceedWithoutQuestion?.Invoke();
                    return;
                }
                var history = session.HistoryState;
                var stamp = ChangeStamp();
                var fileVersion = session.VersionState;
                var observedVersion = session.ObservedVersion;
                var document = session.ScenePatchFileText;
                void ValidateReview() {
                    if (!ReferenceEquals(editor, attachment) || presentation?.IsOpen != true || !sameTarget()
                        || session.HistoryState != history || ChangeStamp() != stamp
                        || session.VersionState != fileVersion || session.ObservedVersion != observedVersion
                        || session.ScenePatchFileText != document
                        || !(content(session)?.SequenceEqual(unknown, StringComparer.Ordinal) ?? false))
                        throw new InvalidOperationException("The editing session changed. " + WindowGuidance.SelectActionAgain);
                }
                var answered = false;
                void Choose(EmptyFileChoice choice, Action dismiss) {
                    if (answered) return;
                    answered = true;
                    dismiss();
                    if (choice == EmptyFileChoice.Cancel || !ReferenceEquals(editor, attachment) || presentation?.IsOpen != true) return;
                    try {
                        if (CleanupCommandBlock() is string blocked) {
                            feedback.Refuse(place, action, blocked);
                            return;
                        }
                        ValidateReview();
                        apply(choice, ValidateReview);
                    } catch (Exception e) { feedback.Refuse(place, action, PatcherLog.Reason(e)); }
                }
                ModalAlertController.Present((builder, dismiss) => {
                    builder.ConfigureLayout(16f);
                    builder.AddLabel(RemoveEmptyFile + "?", text => {
                        text.fontSize = 22f;
                        text.horizontalAlignment = HorizontalAlignmentOptions.Center;
                    });
                    builder.AddLabel(introduction + "\nRemove the empty scene patch file and the Scene Patcher dependency on the next Save?", text => {
                        text.fontSize = 18f;
                        text.horizontalAlignment = HorizontalAlignmentOptions.Center;
                    });
                    if (unknown.Count != 0) {
                        PlainLabel(builder, "Deleting the file also discards these unrecognized fields.");
                        var fields = String.Join("\n", unknown);
                        if (unknown.Count == 1 && fields.Length <= 60) PlainLabel(builder, fields);
                        else {
                            var view = presentation.Scroll(builder, 0, body => PlainLabel(body, fields), keepPosition: false);
                            var scroll = view.GetComponent<ScrollRect>();
                            var label = scroll.content.GetComponentInChildren<TMP_Text>();
                            var layout = view.GetComponent<LayoutElement>();
                            layout.minHeight = layout.preferredHeight = UnityEngine.Mathf.Min(100f, label.GetPreferredValues(fields, 480f, 0).y + 12f);
                            layout.flexibleHeight = 0;
                        }
                    }
                    builder.AlertButtons(buttons => {
                        buttons.AddButtonMedium("Cancel", () => Choose(EmptyFileChoice.Cancel, dismiss));
                        buttons.AddButtonMedium("Keep", () => Choose(EmptyFileChoice.Keep, dismiss));
                        buttons.AddButtonMedium("Remove on Save", () => Choose(EmptyFileChoice.Remove, dismiss));
                    });
                }, escapeDismisses: true, width: 600, onCancel: dismiss => Choose(EmptyFileChoice.Cancel, dismiss));
            } catch (Exception e) { feedback.Refuse(place, action, PatcherLog.Reason(e)); }
        }

        void DrawEmptyFileCleanup(UIPanelBuilder builder, PatchEditingSession session) {
            if (session.HasPendingEmptyFileCleanup) {
                PlainLabel(builder, CleanupPending);
                return;
            }
            if (session.Blocked != null || session.VersionState != FileVersionState.None) return;
            var blocked = CleanupCommandBlock();
            if (session.ModificationCount > 0) {
                const string tip = "Remove every modification in the edited mod's scene patch file. Choose what to do with the empty file before removing anything.";
                Button(builder, RemoveAllModifications, () => ReviewEmptyFileCleanup(RecoveryPlace, RemoveAllModifications,
                    "Removing all modifications leaves the scene patch file empty.",
                    current => current.ModificationCount > 0 ? current.CleanupUnknownContent : null, () => presentation.DetailsOpen,
                    RemoveAllWithCleanup))
                    .Disable(blocked != null).Tooltip(RemoveAllModifications, CommandBand.Tooltip(tip, blocked));
            } else if (session.CanOfferEmptyFileCleanup) {
                const string tip = "Review whether to remove the empty scene patch file and the Scene Patcher dependency on the next Save.";
                Button(builder, RemoveEmptyFile, () => ReviewEmptyFileCleanup(RecoveryPlace, RemoveEmptyFile,
                    "The scene patch file has no modifications.",
                    current => current.CanOfferEmptyFileCleanup ? current.CleanupUnknownContent : null, () => presentation.DetailsOpen,
                    (choice, _) => ChooseEmptyFileCleanup(choice)))
                    .Disable(blocked != null).Tooltip(RemoveEmptyFile, CommandBand.Tooltip(tip, blocked));
            }
        }

        void RemoveAllWithCleanup(EmptyFileChoice choice, Action validateReview) {
            EndWorldEditAction();
            presentation?.ClearFocusForEdit();
            Queue(RecoveryPlace, RemoveAllModifications, _ => {
                if (inventory.IsStale) {
                    feedback.Refuse(RecoveryPlace, RemoveAllModifications, SceneInventory.StaleRefusal + ". " + WindowGuidance.ClickRefreshAndRetry);
                    return;
                }
                try {
                    validateReview();
                    var drafts = ReadEditDrafts();
                    var outcome = attachment.Session.RemoveAll(choice);
                    if (!outcome.Applied) {
                        feedback.Refuse(RecoveryPlace, RemoveAllModifications, outcome.Error);
                        return;
                    }
                    CloseCoverageForm();

                    crossingNodeKey = null;
                    crossingNode = null;
                    OwnChange();
                    fullRefresh = true;
                    RefreshAfterEdit(drafts);
                    feedback.Report(RecoveryPlace, "All modifications removed.");
                    attachment.RefreshChrome();
                } catch (Exception e) { feedback.Refuse(RecoveryPlace, RemoveAllModifications, PatcherLog.Reason(e)); }
            });
        }

        void ChooseEmptyFileCleanup(EmptyFileChoice choice) {
            var outcome = attachment.Session.ChooseEmptyFileCleanup(choice);
            if (!outcome.Applied) {
                feedback.Refuse(RecoveryPlace, RemoveEmptyFile, outcome.Error);
                return;
            }
            attachment.RefreshChrome();
            presentation?.RequestRefresh();
        }
    }
}
