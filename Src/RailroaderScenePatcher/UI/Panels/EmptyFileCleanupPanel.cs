// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using TMPro;
using UI.Builder;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Panels {
    internal sealed class EmptyFileCleanupPanel {
        const string RemoveAllModifications = "Remove all modifications";
        const string RemoveEmptyFile = "Remove empty scene patch file";
        const string CleanupPending = "Save will remove the empty scene patch file and the Scene Patcher dependency.";

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;

        internal EmptyFileCleanupPanel(PatcherBehaviour host, ScenePatcherUi ui) {
            this.host = host;
            this.ui = ui;
        }

        internal string CleanupCommandBlock() => host.Window.LockReason ?? host.Blocks.EditingBlock()
            ?? (host.Editor.Attachment?.Session.Blocked is string blocked
                ? $"{blocked} The recovery choices are in the session details." : null)
            ?? (host.Requests.Busy ? "Wait for the current edit to finish." : null);

        internal void RemoveWithCleanup(
            TargetIdentity identity, string place, Func<bool> sameTarget, Action<EmptyFileChoice?, Action> remove) =>
            RemoveWithCleanup(new[] { identity }, place, sameTarget, remove);

        // Removes modifications, first asking what to do with the scene patch file when the removal leaves it empty.
        internal void RemoveWithCleanup(
            IReadOnlyList<TargetIdentity> targets, string place, Func<bool> sameTarget, Action<EmptyFileChoice?, Action> remove) {
            Review(place, CommandBand.RemoveModification, "Removing this modification leaves the scene patch file empty.",
                session => session.Cleanup.CleanupForRemoval(targets), sameTarget, (choice, validate) => remove(choice, validate),
                () => remove(null, null));
        }

        internal static Outcome RemoveModification(
            PatchEditingSession session, TargetIdentity target, InspectedTarget inspected, EmptyFileChoice? choice) =>
            choice.HasValue ? session.Cleanup.Remove(target, inspected, choice.Value) : session.Settings.Remove(target, inspected);

        void Review(string place, string action, string introduction,
            Func<PatchEditingSession, IReadOnlyList<string>> content, Func<bool> sameTarget, Action<EmptyFileChoice, Action> apply,
            Action proceedWithoutQuestion = null) {
            if (CleanupCommandBlock() is string reason) {
                host.Feedback.Refuse(place, action, reason);
                return;
            }
            var editor = host.Editor.Attachment;
            var session = editor.Session;
            try {
                var unknown = content(session);
                if (unknown == null) {
                    if (sameTarget()) proceedWithoutQuestion?.Invoke();
                    return;
                }
                var history = session.History.Current;
                var stamp = host.Editor.ChangeStamp();
                var fileVersion = session.VersionRecovery.VersionState;
                var observedVersion = session.VersionRecovery.ObservedVersion;
                var document = session.ScenePatchFileText;
                void ValidateReview() {
                    if (!ReferenceEquals(editor, host.Editor.Attachment) || host.Window.Presentation?.IsOpen != true || !sameTarget()
                        || session.History.Current != history || host.Editor.ChangeStamp() != stamp
                        || session.VersionRecovery.VersionState != fileVersion || session.VersionRecovery.ObservedVersion != observedVersion
                        || session.ScenePatchFileText != document
                        || !(content(session)?.SequenceEqual(unknown, StringComparer.Ordinal) ?? false))
                        throw new InvalidOperationException("The editing session changed. " + WindowGuidance.SelectActionAgain);
                }
                var answered = false;
                void Choose(EmptyFileChoice choice, Action dismiss) {
                    if (answered) return;
                    answered = true;
                    dismiss();
                    var open = ReferenceEquals(editor, host.Editor.Attachment) && host.Window.Presentation?.IsOpen == true;
                    if (choice == EmptyFileChoice.Cancel || !open) return;
                    try {
                        if (CleanupCommandBlock() is string blocked) {
                            host.Feedback.Refuse(place, action, blocked);
                            return;
                        }
                        ValidateReview();
                        apply(choice, ValidateReview);
                    } catch (Exception e) { host.Feedback.Refuse(place, action, PatcherLog.Reason(e)); }
                }
                ConfirmDialog.Show(
                    RemoveEmptyFile + "?",
                    $"{introduction}\nRemove the empty scene patch file and the Scene Patcher dependency on the next Save?",
                    600,
                    (buttons, dismiss) => {
                        buttons.AddButtonMedium("Cancel", () => Choose(EmptyFileChoice.Cancel, dismiss));
                        buttons.AddButtonMedium("Keep", () => Choose(EmptyFileChoice.Keep, dismiss));
                        buttons.AddButtonMedium("Remove on Save", () => Choose(EmptyFileChoice.Remove, dismiss));
                    },
                    onCancel: dismiss => Choose(EmptyFileChoice.Cancel, dismiss),
                    extraContent: unknown.Count == 0 ? (Action<UIPanelBuilder>)null : builder => DrawUnknown(builder, unknown));
            } catch (Exception e) { host.Feedback.Refuse(place, action, PatcherLog.Reason(e)); }
        }

        // The unrecognized fields that deleting the file discards: on one line when short, else in a short scroll view.
        void DrawUnknown(UIPanelBuilder builder, IReadOnlyList<string> unknown) {
            ui.PlainLabel(builder, "Deleting the file also discards these unrecognized fields.");
            var fields = String.Join("\n", unknown);
            if (unknown.Count == 1 && fields.Length <= 60) {
                ui.PlainLabel(builder, fields);
                return;
            }
            var view = ui.Presentation.Scroll(builder, 0, body => ui.PlainLabel(body, fields), keepPosition: false);
            var label = view.GetComponent<ScrollRect>().content.GetComponentInChildren<TMP_Text>();
            var layout = view.GetComponent<LayoutElement>();
            layout.minHeight = layout.preferredHeight = Mathf.Min(100f, label.GetPreferredValues(fields, 480f, 0).y + 12f);
            layout.flexibleHeight = 0;
        }

        internal void Draw(UIPanelBuilder builder, PatchEditingSession session) {
            if (session.Cleanup.HasPendingEmptyFileCleanup) {
                ui.PlainLabel(builder, CleanupPending);
                return;
            }
            if (session.Blocked != null || session.VersionRecovery.VersionState != FileVersionState.None) return;
            var blocked = CleanupCommandBlock();
            if (session.ModificationCount > 0) {
                const string tip = "Remove every modification in the edited mod's scene patch file. "
                    + "Choose what to do with the empty file before removing anything.";
                ui.Button(builder, RemoveAllModifications, () => Review(ScenePatchFileRecoveryPanel.RecoveryPlace, RemoveAllModifications,
                    "Removing all modifications leaves the scene patch file empty.",
                    current => current.ModificationCount > 0 ? current.Cleanup.CleanupUnknownContent : null,
                    () => ui.Presentation.Details.Open,
                    RemoveAllWithCleanup))
                    .Disable(blocked != null).Tooltip(RemoveAllModifications, CommandBand.Tooltip(tip, blocked));
            } else if (session.Cleanup.CanOfferEmptyFileCleanup) {
                const string tip = "Choose whether to remove the empty scene patch file and the Scene Patcher dependency "
                    + "the next time you click Save.";
                ui.Button(builder, RemoveEmptyFile, () => Review(ScenePatchFileRecoveryPanel.RecoveryPlace, RemoveEmptyFile,
                    "The scene patch file has no modifications.",
                    current => current.Cleanup.CanOfferEmptyFileCleanup ? current.Cleanup.CleanupUnknownContent : null,
                    () => ui.Presentation.Details.Open,
                    (choice, _) => ChooseEmptyFileCleanup(choice)))
                    .Disable(blocked != null).Tooltip(RemoveEmptyFile, CommandBand.Tooltip(tip, blocked));
            }
        }

        void RemoveAllWithCleanup(EmptyFileChoice choice, Action validateReview) {
            host.WorldEdit.End();
            host.Window.Presentation?.ClearFocus();
            const string place = ScenePatchFileRecoveryPanel.RecoveryPlace;
            host.Edits.Queue(place, RemoveAllModifications, _ => {
                if (host.Scan.Inventory.IsStale) {
                    host.Feedback.Refuse(place, RemoveAllModifications, $"{SceneInventory.StaleRefusal}. Click Refresh and try again.");
                    return;
                }
                try {
                    validateReview();
                    var drafts = host.Fields.ReadDrafts();
                    var outcome = host.Editor.Attachment.Session.Cleanup.RemoveAll(choice);
                    if (!outcome.Applied) {
                        host.Feedback.Refuse(place, RemoveAllModifications, outcome.Error);
                        return;
                    }
                    host.CrossingConnections.CloseForm();
                    host.Outliner.ClearCrossingNode();
                    host.Scan.OwnChange();
                    host.EditRefresh.RequireWholeScene();
                    host.EditRefresh.Schedule(drafts);
                    host.Feedback.Report(place, "All modifications removed.");
                    host.Editor.Attachment.RefreshChrome();
                } catch (Exception e) { host.Feedback.Refuse(place, RemoveAllModifications, PatcherLog.Reason(e)); }
            });
        }

        void ChooseEmptyFileCleanup(EmptyFileChoice choice) {
            var outcome = host.Editor.Attachment.Session.Cleanup.ChooseEmptyFileCleanup(choice);
            if (!outcome.Applied) {
                host.Feedback.Refuse(ScenePatchFileRecoveryPanel.RecoveryPlace, RemoveEmptyFile, outcome.Error);
                return;
            }
            host.Editor.Attachment.RefreshChrome();
            host.Window.Presentation?.RequestRefresh();
        }
    }
}
