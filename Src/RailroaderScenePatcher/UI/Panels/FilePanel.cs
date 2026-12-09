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

        internal FilePanel(PatcherBehaviour host, ScenePatcherUi ui) { this.host = host; this.ui = ui; }

        internal FilePanelState.Kind Kind => FilePanelState.Of(host.Attachment?.Session.FilePanelSnapshot);
        internal bool Locked => Kind != FilePanelState.Kind.None;
        internal string? LockReason => FilePanelState.Reason(Kind);

        internal void Draw(UIPanelBuilder builder) {
            var session = host.Attachment.Session;
            var kind = Kind;
            ScenePatcherUi.Heading(builder, ScenePatcherUi.Literal(FilePanelState.Heading(kind)), null, null).Height(30);
            ui.ScrollBody(builder, ScenePatcherUi.TabBodyMinimumHeight, content => {
                switch (kind) {
                    case FilePanelState.Kind.VersionChoice: DrawVersionChoice(content, session); break;
                    case FilePanelState.Kind.Repair: DrawRepair(content, session); break;
                    case FilePanelState.Kind.Import: DrawImport(content, session); break;
                }
            });
            ui.ActionRow(builder, Acts(kind, session), null);
        }

        static void DrawVersionChoice(UIPanelBuilder builder, PatchEditingSession session) {
            ScenePatcherUi.PlainLabel(builder, EditReasons.Sentence(session.VersionMessage));
            ScenePatcherUi.Field(builder, FilePanelState.UseFile, FilePanelState.UseFileEffect);
            ScenePatcherUi.Field(builder, FilePanelState.KeepEditor, FilePanelState.KeepEditorEffect);
            ScenePatcherUi.Field(builder, FilePanelState.Import, FilePanelState.ImportEffect);
        }

        static void DrawRepair(UIPanelBuilder builder, PatchEditingSession session) {
            ScenePatcherUi.PlainLabel(builder, EditReasons.Sentence(session.VersionMessage));
            foreach (var problem in session.ScenePatchFileDiagnostics.Where(problem => problem.StartLine > 0))
                ScenePatcherUi.Field(builder, problem.StartLine == problem.EndLine ? "Line" : "Lines",
                    problem.StartLine == problem.EndLine ? problem.StartLine.ToString() : problem.StartLine + " to " + problem.EndLine);
            ScenePatcherUi.FieldMarkup(builder, FilePanelState.KeepEditor, ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(FilePanelState.RepairKeepEffect(session.FilePanelSnapshot))));
        }

        void DrawImport(UIPanelBuilder builder, PatchEditingSession session) {
            var import = session.Import;
            ScenePatcherUi.PlainLabel(builder, FilePanelState.ImportIntro);
            ScenePatcherUi.Section(builder, "Changes (" + import.Changes.Count + ")");
            if (import.Changes.Count == 0) ScenePatcherUi.PlainLabel(builder, "No changes without a conflict.");
            foreach (var change in import.Changes)
                builder.AddLabel("<b>" + FilePanelState.KindLabel(change.Kind) + "</b> " + ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(change.Description)));
            ScenePatcherUi.Section(builder, "Conflicts (" + import.Conflicts.Count + ")");
            if (import.Conflicts.Count == 0) ScenePatcherUi.PlainLabel(builder, "No conflicts.");
            foreach (var conflict in import.Conflicts) {
                var number = conflict.Number;
                builder.AddLabel(ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(conflict.Description)));
                ScenePatcherUi.PlainLabel(builder, conflict.EditorSide);
                ScenePatcherUi.PlainLabel(builder, conflict.FileSide);
                ui.TwoSegmentSwitch(builder,
                    FilePanelState.ChoiceLabel(false), conflict.UseFile == false, () => ChooseImportVersion(number, false), "Keep your edits for this conflict.",
                    FilePanelState.ChoiceLabel(true), conflict.UseFile == true, () => ChooseImportVersion(number, true), "Use the file version and discard your edits for this conflict.");
            }
        }

        UiAct[] Acts(FilePanelState.Kind kind, PatchEditingSession session) {
            var version = session.ObservedVersion;
            Action Current(Action run) => () => { if (!FilePanelState.Late(kind, version, host.Attachment?.Session.FilePanelSnapshot)) run(); };
            switch (kind) {
                case FilePanelState.Kind.VersionChoice: return new[] {
                    ScenePatcherUi.Slot(FilePanelState.UseFile, "Use the changes from the file on disk.", null, Current(() => host.Recovery.ChooseFileVersion(true))),
                    ScenePatcherUi.Slot(FilePanelState.KeepEditor, "Continue editing with your current version.", null, Current(() => host.Recovery.ChooseFileVersion(false))),
                    ScenePatcherUi.Slot(FilePanelState.Import, "Review which changes to bring into the editor.", null, Current(OpenImport)) };
                case FilePanelState.Kind.Repair: return new[] {
                    ScenePatcherUi.Slot(FilePanelState.KeepEditor, "Continue editing with your current version.", !session.VersionFileMissing && session.BackupPreview == null ? "The backup path is unavailable." : null, Current(() => host.Recovery.ChooseFileVersion(false))),
                    ScenePatcherUi.Slot(FilePanelState.Details, "Open the session details to read the full diagnosis.", null, () => ui.Presentation.ToggleDetails()),
                    ScenePatcherUi.Slot(FilePanelState.Copy, "Copy the full diagnosis.", null, () => { GUIUtility.systemCopyBuffer = ScenePatchFileRecoveryPanel.FullDiagnosis(session.ScenePatchFileDiagnostics, session.VersionMessage); host.Feedback.Report(ScenePatchFileRecoveryPanel.RecoveryPlace, "Diagnosis copied to the clipboard.", StatusTone.Good); }) };
                case FilePanelState.Kind.Import: return new[] {
                    ScenePatcherUi.Slot(FilePanelState.Import, "Import the listed changes and apply your choices for each conflict.", session.Import?.ApplyRefusal, Current(ApplyImport)),
                    ScenePatcherUi.Slot(FilePanelState.Cancel, "Discard your conflict choices and return to the version options.", null, Current(CancelImport)) };
                default: return Array.Empty<UiAct>();
            }
        }

        void OpenImport() {
            var session = host.Attachment.Session;
            var result = session.OpenImport();
            host.Feedback.ObserveFileVersion(session.FileVersionSnapshot, ScenePatchFileRecoveryPanel.RecoveryPlace);
            if (!result.Applied) host.Feedback.Refuse(ImportPlace, "Import", result.Error);
            else host.Feedback.ClearPlace(ImportPlace);
            host.VersionChanged();
        }

        void ChooseImportVersion(int conflict, bool useFile) {
            try { host.Attachment.Session.ChooseImportVersion(conflict, useFile); }
            catch (Exception e) { host.Feedback.Refuse(ImportPlace, "Conflict choice", PatcherLog.Reason(e)); }
            host.Presentation?.RequestRefresh();
        }

        void ApplyImport() {
            var session = host.Attachment.Session;
            var drafts = host.ReadEditDrafts();
            var result = host.TrackEditTerrain(session.ApplyImport);
            host.Feedback.ObserveFileVersion(session.FileVersionSnapshot, ScenePatchFileRecoveryPanel.RecoveryPlace);
            if (!result.Applied) host.Feedback.Report(ImportPlace, "Import failed. " + EditReasons.Sentence(result.Error), StatusTone.Bad);
            else {
                host.Attachment.Fault.Clear();
                host.Inspect();
                host.ReadPlacement();
                host.Feedback.Report(ImportPlace, FilePanelState.Completed(session.LastImport, session.Outstanding(false).Contains(PatchEditingSession.PatchData)), StatusTone.Good);
                host.RestoreEditDrafts(drafts);
            }
            host.VersionChanged();
        }

        void CancelImport() {
            host.Attachment.Session.CancelImport();
            host.Feedback.Report(ImportPlace, "Import canceled. Nothing changed. Choose a version to continue.", StatusTone.Plain);
            host.VersionChanged();
        }

        internal string ImportSnapshot() {
            var import = host.Attachment?.Session.Import;
            return import == null ? "" : import.GetHashCode() + ":" + String.Join(",", import.Conflicts.Select(c => c.UseFile));
        }

        static string SafeTitle(global::UI.Tooltips.UITooltipProvider provider) {
            try { return String.IsNullOrEmpty(provider?.Title) ? "Unavailable" : provider.Title; }
            catch { return "Unavailable"; }
        }

        internal void LockControls(RectTransform rect, params RectTransform?[] except) => LockControls(rect, false, except);
        internal void LockControls(RectTransform rect, bool keepRows, params RectTransform?[] except) {
            var reason = host.WindowLockReason;
            if (reason == null || rect == null) return;
            var exempt = except.Where(e => e != null).ToArray();
            var tip = EditReasons.Tooltip(null, reason);
            foreach (var selectable in rect.GetComponentsInChildren<Selectable>(true)) {
                if (selectable is Scrollbar || exempt.Any(e => selectable.transform.IsChildOf(e))) continue;
                if (keepRows && selectable.GetComponentInParent<OutlineRowClickHandler>(true) != null) continue;
                selectable.interactable = false;
                foreach (var text in selectable.GetComponentsInChildren<TMP_Text>(true)) text.alpha = InactiveStyle.Alpha;
                var provider = selectable.Ensure<global::UI.Tooltips.UITooltipProvider>();
                var title = SafeTitle(provider);
                provider.DynamicTooltipInfo = () => new TooltipInfo(title, tip);
            }
            if (keepRows) return;
            foreach (var row in rect.GetComponentsInChildren<OutlineRowClickHandler>(true)) {
                if (exempt.Any(e => row.transform.IsChildOf(e))) continue;
                row.enabled = false;
                foreach (var text in row.GetComponentsInChildren<TMP_Text>(true)) text.alpha = InactiveStyle.Alpha;
                var provider = row.GetComponent<global::UI.Tooltips.UITooltipProvider>();
                if (provider == null) continue;
                var title = SafeTitle(provider);
                provider.DynamicTooltipInfo = () => new TooltipInfo(title, tip);
            }
        }
    }
}
