// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using TMPro;
using UI.Builder;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Panels {
    internal sealed class FilePanel {
        internal const string ImportPlace = "Import";
        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;

        internal FilePanel(PatcherBehaviour host, ScenePatcherUi ui) {
            this.host = host;
            this.ui = ui;
        }

        internal FilePanelState.Kind Kind => FilePanelState.Of(host.Editor.Attachment?.Session);
        internal bool Locked => Kind != FilePanelState.Kind.None;
        internal string LockReason => FilePanelState.Reason(Kind);

        internal void Draw(UIPanelBuilder builder) {
            var session = host.Editor.Attachment.Session;
            var kind = Kind;
            ui.Heading(builder, ScenePatcherUi.Literal(FilePanelState.Heading(kind)), null, null).Height(30);
            ui.ScrollBody(builder, ScenePatcherUi.TabBodyMinimumHeight, content => {
                switch (kind) {
                    case FilePanelState.Kind.VersionChoice:
                        DrawVersionChoice(content, session);
                        break;
                    case FilePanelState.Kind.Repair:
                        DrawRepair(content, session);
                        break;
                    case FilePanelState.Kind.Import:
                        DrawImport(content, session);
                        break;
                }
            });
            ui.ActionRow(builder, Acts(kind, session), null);
        }

        void DrawVersionChoice(UIPanelBuilder builder, PatchEditingSession session) {
            ui.PlainLabel(builder, CommandBand.Sentence(session.VersionRecovery.VersionMessage));
            ui.Field(builder, FilePanelState.UseFile, FilePanelState.UseFileEffect);
            ui.Field(builder, FilePanelState.KeepEditor, FilePanelState.KeepEditorEffect);
            ui.Field(builder, FilePanelState.Import, FilePanelState.ImportEffect);
        }

        void DrawRepair(UIPanelBuilder builder, PatchEditingSession session) {
            ui.PlainLabel(builder, CommandBand.Sentence(session.VersionRecovery.VersionMessage));
            foreach (var problem in session.VersionRecovery.ScenePatchFileDiagnostics.Where(problem => problem.StartLine > 0))
                ScenePatchFileRecoveryPanel.DrawLines(ui, builder, problem);
            var keepEffect = ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(FilePanelState.RepairKeepEffect(session)));
            ui.FieldMarkup(builder, FilePanelState.KeepEditor, keepEffect);
        }

        void DrawImport(UIPanelBuilder builder, PatchEditingSession session) {
            var import = session.Imports.Import;
            ui.PlainLabel(builder, FilePanelState.ImportIntro);
            ui.Section(builder, $"Changes ({import.Changes.Count})");
            if (import.Changes.Count == 0) ui.PlainLabel(builder, "No changes without a conflict.");
            foreach (var change in import.Changes) {
                var description = ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(change.Description));
                builder.AddLabel($"<b>{FilePanelState.KindLabel(change.Kind)}</b> {description}");
            }
            ui.Section(builder, $"Conflicts ({import.Conflicts.Count})");
            if (import.Conflicts.Count == 0) ui.PlainLabel(builder, "No conflicts.");
            foreach (var conflict in import.Conflicts) {
                var number = conflict.Number;
                builder.AddLabel(ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(conflict.Description)));
                ui.PlainLabel(builder, conflict.EditorSide);
                ui.PlainLabel(builder, conflict.FileSide);
                ui.TwoSegmentSwitch(builder,
                    FilePanelState.ChoiceLabel(false), conflict.UseFile == false, () => ChooseImportVersion(number, false),
                    "Keep your edits for this conflict.",
                    FilePanelState.ChoiceLabel(true), conflict.UseFile == true, () => ChooseImportVersion(number, true),
                    "Use the file version and discard your edits for this conflict.");
            }
        }

        UiAct[] Acts(FilePanelState.Kind kind, PatchEditingSession session) {
            var version = session.VersionRecovery.ObservedVersion;
            Action Current(Action run) => () => {
                if (!FilePanelState.Late(kind, version, host.Editor.Attachment?.Session)) run();
            };
            const string keepTip = "Continue editing with your current version.";
            var keep = Current(() => host.Recovery.ChooseFileVersion(false));
            switch (kind) {
                case FilePanelState.Kind.VersionChoice: return new[] {
                    ScenePatcherUi.Slot(FilePanelState.UseFile, "Use the changes from the file on disk.", null,
                        Current(() => host.Recovery.ChooseFileVersion(true))),
                    ScenePatcherUi.Slot(FilePanelState.KeepEditor, keepTip, null, keep),
                    ScenePatcherUi.Slot(FilePanelState.Import, "Review which changes to bring into the editor.", null,
                        Current(OpenImport)) };
                case FilePanelState.Kind.Repair:
                    var recovery = session.VersionRecovery;
                    var noBackup = !recovery.VersionFileMissing && recovery.BackupPreview == null
                        ? "The backup path is unavailable." : null;
                    return new[] {
                        ScenePatcherUi.Slot(FilePanelState.KeepEditor, keepTip, noBackup, keep),
                        ScenePatcherUi.Slot(FilePanelState.Details, "Open the session details to read the full diagnosis.", null,
                            () => ui.Presentation.Details.Toggle()),
                        ScenePatcherUi.Slot(FilePanelState.Copy, "Copy the full diagnosis.", null, () => CopyDiagnosis(session)) };
                case FilePanelState.Kind.Import: return new[] {
                    ScenePatcherUi.Slot(FilePanelState.Import, "Import the listed changes and apply your choices for each conflict.",
                        session.Imports.Import?.ApplyRefusal, Current(ApplyImport)),
                    ScenePatcherUi.Slot(FilePanelState.Cancel, "Discard your conflict choices and return to the version options.", null,
                        Current(CancelImport)) };
                default: return Array.Empty<UiAct>();
            }
        }

        void CopyDiagnosis(PatchEditingSession session) {
            GUIUtility.systemCopyBuffer = ScenePatchFileRecoveryPanel.FullDiagnosis(session);
            host.Feedback.Report(ScenePatchFileRecoveryPanel.RecoveryPlace, "Diagnosis copied to the clipboard.");
        }

        void OpenImport() {
            var session = host.Editor.Attachment.Session;
            var result = session.Imports.OpenImport();
            host.Feedback.ObserveFileVersion(session, ScenePatchFileRecoveryPanel.RecoveryPlace);
            if (!result.Applied) host.Feedback.Refuse(ImportPlace, "Import", result.Error);
            else host.Feedback.ClearPlace(ImportPlace);
            host.FileVersion.Changed();
        }

        void ChooseImportVersion(int conflict, bool useFile) {
            try { host.Editor.Attachment.Session.Imports.ChooseImportVersion(conflict, useFile); }
            catch (Exception e) { host.Feedback.Refuse(ImportPlace, "Conflict choice", PatcherLog.Reason(e)); }
            host.Window.Presentation?.RequestRefresh();
        }

        void ApplyImport() {
            var session = host.Editor.Attachment.Session;
            var drafts = host.Fields.ReadDrafts();
            var result = host.Terrain.TrackEdit(session.Imports.ApplyImport);
            host.Feedback.ObserveFileVersion(session, ScenePatchFileRecoveryPanel.RecoveryPlace);
            if (!result.Applied) host.Feedback.Report(ImportPlace, "Import failed. " + CommandBand.Sentence(result.Error));
            else {
                host.Editor.Attachment.Fault.Clear();
                host.InventoryRefresh.Inspect();
                host.Fields.ReadPlacement();
                var unsaved = session.Saving.Outstanding(false).Contains(PatchEditingSession.PatchData);
                host.Feedback.Report(ImportPlace, FilePanelState.Completed(session.Imports.LastImport, unsaved));
                host.Fields.RestoreDrafts(drafts);
            }
            host.FileVersion.Changed();
        }

        void CancelImport() {
            host.Editor.Attachment.Session.Imports.CancelImport();
            host.Feedback.Report(ImportPlace, "Import canceled. Nothing changed. Choose a version to continue.");
            host.FileVersion.Changed();
        }

        internal string ImportSnapshot() {
            var import = host.Editor.Attachment?.Session.Imports.Import;
            return import == null ? "" : $"{import.GetHashCode()}:{String.Join(",", import.Conflicts.Select(c => c.UseFile))}";
        }

        static string SafeTitle(global::UI.Tooltips.UITooltipProvider provider) {
            try { return String.IsNullOrEmpty(provider?.Title) ? "Unavailable" : provider.Title; }
            catch { return "Unavailable"; }
        }

        internal void LockControls(RectTransform rect, params RectTransform[] except) => LockControls(rect, false, except);

        internal void LockControls(RectTransform rect, bool keepRows, params RectTransform[] except) {
            var reason = host.Window.LockReason;
            if (reason == null || rect == null) return;
            var exempt = except.Where(e => e != null).ToArray();
            var tip = CommandBand.Tooltip(null, reason);
            foreach (var selectable in rect.GetComponentsInChildren<Selectable>(true)) {
                if (selectable is Scrollbar || exempt.Any(e => selectable.transform.IsChildOf(e))) continue;
                if (keepRows && selectable.GetComponentInParent<OutlineRowClickHandler>(true) != null) continue;
                selectable.interactable = false;
                Dim(selectable, selectable.Ensure<global::UI.Tooltips.UITooltipProvider>(), tip);
            }
            if (keepRows) return;
            foreach (var row in rect.GetComponentsInChildren<OutlineRowClickHandler>(true)) {
                if (exempt.Any(e => row.transform.IsChildOf(e))) continue;
                row.enabled = false;
                Dim(row, row.GetComponent<global::UI.Tooltips.UITooltipProvider>(), tip);
            }
        }

        // Greys out a locked control's text and makes its tooltip give the lock reason under the control's own title.
        static void Dim(Component control, global::UI.Tooltips.UITooltipProvider provider, string tip) {
            foreach (var text in control.GetComponentsInChildren<TMP_Text>(true)) text.alpha = CommandBand.InactiveAlpha;
            if (provider == null) return;
            var title = SafeTitle(provider);
            provider.DynamicTooltipInfo = () => new TooltipInfo(title, tip);
        }
    }
}
