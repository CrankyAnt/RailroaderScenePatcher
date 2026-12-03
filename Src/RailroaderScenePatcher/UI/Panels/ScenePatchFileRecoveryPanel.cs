// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Panels {
    internal sealed class ScenePatchFileRecoveryPanel {
        internal const string RecoveryPlace = "Scene patch file";
        enum RecoveryStep { None, ReviewReread, ReviewFreshStart }

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        RecoveryStep recoveryStep;
        string freshStartMessage;
        bool freshStartSeen;
        readonly List<string> editedDiagnostics = new List<string>();

        internal ScenePatchFileRecoveryPanel(PatcherBehaviour host, ScenePatcherUi ui) { this.host = host; this.ui = ui; }

        internal void AddEditedDiagnostic(string message) => editedDiagnostics.Add(message);
        internal void ClearEditedDiagnostics() => editedDiagnostics.Clear();

        internal static string FullDiagnosis(PatchEditingSession session) => session.ScenePatchFileDiagnostics.Count == 0 ? (session.VersionMessage ?? "") : String.Join("\n\n",
            session.ScenePatchFileDiagnostics.Select(problem => {
                var location = String.IsNullOrEmpty(problem.Path) ? "Scene patch file" : problem.Path;
                if (problem.StartLine > 0)
                    location += problem.StartLine == problem.EndLine ? ", line " + problem.StartLine : ", lines " + problem.StartLine + " to " + problem.EndLine;
                return location + ": " + CommandBand.Sentence(problem.Message)
                    + (String.IsNullOrEmpty(problem.Fragment) ? "" : "\nText there:\n" + problem.Fragment)
                    + (String.IsNullOrEmpty(problem.Expected) ? "" : "\nExpected: " + problem.Expected)
                    + (String.IsNullOrEmpty(problem.TechnicalDetail) ? "" : "\nTechnical detail: " + problem.TechnicalDetail);
            }));

        internal void ChooseFileVersion(bool useFile) {
            var session = host.Attachment.Session;
            var result = useFile ? session.UseFileVersion() : session.KeepEditorVersion();
            host.Feedback.ObserveFileVersion(session, RecoveryPlace);
            if (!result.Applied) { host.Attachment.Fault.Refuse(result.Error); host.Feedback.Refuse(RecoveryPlace, useFile ? "Use file version" : "Keep editor version", result.Error); }
            else {
                host.Attachment.Fault.Clear();
                if (useFile) { ReplaceDiagnostics(session.LastVersionApplication); host.Inspect(); }
                host.ReadPlacement();
                if (useFile) host.Feedback.Report(RecoveryPlace, FilePanelState.FileVersionApplied(session.LastVersionApplication),
                    FilePanelState.FileVersionApplied(session.LastVersionApplication, diagnostic: true));
                else host.Feedback.Report(RecoveryPlace, "Editor version kept.");
            }
            host.VersionChanged();
            host.Attachment.RefreshChrome();
        }

        internal void Track() {
            var session = host.Attachment?.Session;
            if (session == null) { freshStartSeen = false; return; }
            if (session.FreshStartPending) { freshStartSeen = true; return; }
            if (!freshStartSeen) return;
            freshStartSeen = false;
            if (freshStartMessage != null) { host.Feedback.Withdraw(RecoveryPlace, freshStartMessage); freshStartMessage = null; }
            ReplaceDiagnostics(null);
            host.Inspect();
            host.Presentation?.RequestRefresh();
        }

        void ReplaceDiagnostics(ScenePatchFileResult applied) {
            foreach (var message in editedDiagnostics) host.Diagnostics.Remove(message);
            editedDiagnostics.Clear();
            if (applied == null) return;
            string mod;
            try { mod = ModScenePatchFiles.EditedModId(); } catch { mod = "Edited mod"; }
            var messages = applied.Error != null ? new[] { mod + " scene patch file not applied. " + CommandBand.Sentence(applied.Error) }
                : applied.Outcomes.Where(o => !o.Value.Applied).Select(o => mod + "/" + o.Key + " not applied. " + CommandBand.Sentence(o.Value.WindowError ?? o.Value.Error));
            foreach (var message in messages) { host.AddMapEditorDiagnostic(message); editedDiagnostics.Add(message); }
        }

        internal string Snapshot() {
            var session = host.Attachment?.Session;
            if (session == null) return "";
            return String.Join("|", recoveryStep, session.Blocked, session.LastBackup, session.FreshStartPending, session.CanStartFresh,
                String.Join("\n", session.ScenePatchFileDiagnostics.Select(d => d.Path + d.StartLine + d.Message + d.TechnicalDetail)));
        }

        internal void Draw(UIPanelBuilder builder) {
            var session = host.Attachment?.Session;
            if (session == null) return;
            var problems = session.ScenePatchFileDiagnostics;
            if (session.Blocked == null && problems.Count == 0 && session.LastBackup == null) return;
            ui.Section(builder, "Scene patch file");
            if (session.VersionMessage != null) ui.PlainLabel(builder, session.VersionMessage);
            if (session.Blocked != null) builder.AddLabel(ScenePatcherUi.PathBreaks(ScenePatcherUi.Tint(ScenePatcherUi.Amber, session.Blocked)));
            foreach (var problem in problems) {
                ui.FieldLabel(builder, problem.Path.Length == 0 ? "Scene patch file" : problem.Path);
                builder.AddLabel(ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(problem.Message)));
                if (problem.StartLine > 0)
                    ui.Field(builder, problem.StartLine == problem.EndLine ? "Line" : "Lines",
                        problem.StartLine == problem.EndLine ? problem.StartLine.ToString() : problem.StartLine + " to " + problem.EndLine);
                if (!String.IsNullOrEmpty(problem.Fragment)) ui.Field(builder, "Text there", problem.Fragment);
                if (!String.IsNullOrEmpty(problem.Expected)) ui.Field(builder, "Expected", problem.Expected);
                if (!String.IsNullOrEmpty(problem.TechnicalDetail)) ui.Field(builder, "Technical detail", problem.TechnicalDetail);
            }
            if (problems.Count != 0 || session.Blocked != null) DrawReferenceButtons(builder);
            if (session.LastBackup != null)
                ui.FieldMarkup(builder, "Backup of the original", ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(session.LastBackup + (session.FreshStartPending ? " (Save replaces the original with the new empty scene patch file)" : ""))));
            if (problems.Count != 0)
                ui.Button(builder, "Copy to clipboard", () => GUIUtility.systemCopyBuffer = FullDiagnosis(session))
                    .Tooltip("Copy to clipboard", "Copy the full diagnosis to share or save it.");
            if (session.Blocked == null) { recoveryStep = RecoveryStep.None; return; }
            switch (recoveryStep) {
                case RecoveryStep.ReviewReread:
                    ui.PlainLabel(builder, "The patcher reads the current file and applies its modifications to the objects immediately. You can then edit it in this session. The file is not written. Anything you deleted stays deleted, including content this patcher does not understand.");
                    DrawConfirmation(builder, "Read again", "Click after you finish correcting the file.", () => Recover("Read again", session.Reread(true, host.Attachment.NativeDirty)));
                    break;
                case RecoveryStep.ReviewFreshStart when session.CanStartFresh:
                    ui.PlainLabel(builder, "Start fresh removes all content from the scene patch file, including content this patcher does not understand. The original is first copied to a backup beside it. Save then replaces the original with an empty scene patch file.");
                    DrawConfirmation(builder, "Back up and start fresh", "Click only if you intend to replace the entire file.", () => Recover("Start fresh", session.FreshStart(true, host.Attachment.NativeDirty)));
                    break;
                default:
                    ui.HRow(builder, row => {
                        ui.Button(row, "Read again", () => recoveryStep = RecoveryStep.ReviewReread).Tooltip("Read again", "Review the option to read the scene patch file again after correcting it outside the Map Editor.");
                        if (session.CanStartFresh)
                            ui.Button(row, "Start fresh", () => recoveryStep = RecoveryStep.ReviewFreshStart).Tooltip("Start fresh", "Review the option to back up the original scene patch file and replace it with an empty one.");
                    }, spacer: true);
                    break;
            }
        }

        internal void DrawReferenceButtons(UIPanelBuilder builder) => ui.HRow(builder, row => {
            ui.Button(row, "Format reference", () => Application.OpenURL(ScenePatchFileDiagnostic.FormatReference)).Tooltip("Format reference", "Open in your browser the scene patch file reference. It describes each field and its values.");
            ui.Button(row, "Recovery guide", () => Application.OpenURL(ScenePatchFileDiagnostic.RecoveryReference)).Tooltip("Recovery guide", "Open in your browser the guide to correcting a protected scene patch file.");
        }, spacer: true);

        void DrawConfirmation(UIPanelBuilder builder, string label, string tooltip, Action confirm) => ui.HRow(builder, row => {
            ui.Button(row, label, confirm).Tooltip(label, tooltip);
            ui.Button(row, "Cancel", () => recoveryStep = RecoveryStep.None).Tooltip("Cancel", "Keep the scene patch file protected and change nothing.");
        }, spacer: true);

        void Recover(string action, Outcome outcome) {
            recoveryStep = RecoveryStep.None;
            if (!outcome.Applied) { host.Feedback.Refuse(RecoveryPlace, action, outcome.Error, windowReason: outcome.WindowError); return; }
            var session = host.Attachment.Session;
            host.EditingStatus = "Editing ready for " + CommandBand.ShownPath(host.Attachment.PatchPath, PatcherBehaviour.GameFolder);
            if (session.FreshStartPending) {
                freshStartMessage = "Start fresh completed. The original is backed up at " + session.LastBackup + ". " + WindowGuidance.SaveReplacesWithEmpty;
                host.Feedback.Report(RecoveryPlace, freshStartMessage);
            } else {
                var outcomes = session.LastReread?.Outcomes?.Values.ToArray() ?? Array.Empty<Outcome>();
                var failed = session.LastReread?.Outcomes?.Where(o => !o.Value.Applied).Select(o => o.Key).ToArray() ?? Array.Empty<string>();
                host.Feedback.Report(RecoveryPlace, "Read again completed. " + (session.LastReread?.Error != null ? "The modifications were not applied. " + CommandBand.Sentence(session.LastReread.Error)
                    : (outcomes.Length - failed.Length) + " of " + outcomes.Length + " modifications applied" + (failed.Length == 0 ? "." : ". Not applied: " + String.Join(", ", failed) + ". " + WindowGuidance.SeeDiagnostics)));
                ReplaceDiagnostics(session.LastReread);
                host.Inspect();
            }
            try { host.Attachment.RefreshChrome(); } catch { }
        }
    }
}
