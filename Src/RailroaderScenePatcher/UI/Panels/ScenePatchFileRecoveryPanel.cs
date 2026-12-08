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

        internal ScenePatchFileRecoveryPanel(PatcherBehaviour host, ScenePatcherUi ui) {
            this.host = host;
            this.ui = ui;
        }

        internal void AddEditedDiagnostic(string message) => editedDiagnostics.Add(message);
        internal void ClearEditedDiagnostics() => editedDiagnostics.Clear();

        internal static string FullDiagnosis(PatchEditingSession session) {
            var recovery = session.VersionRecovery;
            var problems = recovery.ScenePatchFileDiagnostics;
            if (problems.Count == 0) return recovery.VersionMessage ?? "";
            return String.Join("\n\n", problems.Select(Diagnosis));
        }

        static string Diagnosis(ScenePatchFileDiagnostic problem) {
            var location = String.IsNullOrEmpty(problem.Path) ? "Scene patch file" : problem.Path;
            if (problem.StartLine > 0)
                location += problem.StartLine == problem.EndLine ? $", line {problem.StartLine}" : $", lines {LinesText(problem)}";
            static string Part(string caption, string value) => String.IsNullOrEmpty(value) ? "" : caption + value;
            return $"{location}: {CommandBand.Sentence(problem.Message)}" + Part("\nText there:\n", problem.Fragment)
                + Part("\nExpected: ", problem.Expected) + Part("\nTechnical detail: ", problem.TechnicalDetail);
        }

        static string LinesText(ScenePatchFileDiagnostic problem) =>
            problem.StartLine == problem.EndLine ? problem.StartLine.ToString() : $"{problem.StartLine} to {problem.EndLine}";

        // The line or lines of the scene patch file where a problem is.
        internal static void DrawLines(ScenePatcherUi ui, UIPanelBuilder builder, ScenePatchFileDiagnostic problem) =>
            ui.Field(builder, problem.StartLine == problem.EndLine ? "Line" : "Lines", LinesText(problem));

        internal void ChooseFileVersion(bool useFile) {
            var session = host.Editor.Attachment.Session;
            var recovery = session.VersionRecovery;
            var result = useFile ? recovery.UseFileVersion() : recovery.KeepEditorVersion();
            host.Feedback.ObserveFileVersion(session, RecoveryPlace);
            if (!result.Applied) {
                host.Editor.Attachment.Fault.Refuse(result.Error);
                host.Feedback.Refuse(RecoveryPlace, useFile ? "Use file version" : "Keep editor version", result.Error);
            } else {
                host.Editor.Attachment.Fault.Clear();
                if (useFile) {
                    ReplaceDiagnostics(recovery.LastVersionApplication);
                    host.InventoryRefresh.Inspect();
                }
                host.Fields.ReadPlacement();
                if (useFile) host.Feedback.Report(RecoveryPlace, FilePanelState.FileVersionApplied(recovery.LastVersionApplication));
                else host.Feedback.Report(RecoveryPlace, "Kept the editor version.");
            }
            host.FileVersion.Changed();
            host.Editor.Attachment.RefreshChrome();
        }

        internal void Track() {
            var session = host.Editor.Attachment?.Session;
            if (session == null || session.VersionRecovery.FreshStartPending) {
                freshStartSeen = session != null;
                return;
            }
            if (!freshStartSeen) return;
            freshStartSeen = false;
            if (freshStartMessage != null) {
                host.Feedback.Withdraw(RecoveryPlace, freshStartMessage);
                freshStartMessage = null;
            }
            ReplaceDiagnostics(null);
            host.InventoryRefresh.Inspect();
            host.Window.Presentation?.RequestRefresh();
        }

        void ReplaceDiagnostics(ScenePatchFileResult applied) {
            foreach (var message in editedDiagnostics) host.Reports.Diagnostics.Remove(message);
            editedDiagnostics.Clear();
            if (applied == null) return;
            string mod;
            try {
                mod = ModScenePatchFiles.EditedModId();
            } catch {
                mod = "Edited mod";
            }
            var messages = applied.Error != null
                ? new[] { $"{mod} scene patch file not applied. {CommandBand.Sentence(applied.Error)}" }
                : applied.Outcomes
                    .Where(o => !o.Value.Applied)
                    .Select(o => $"{mod}/{o.Key} not applied. {CommandBand.Sentence(o.Value.Error)}");
            foreach (var message in messages) {
                host.Reports.AddMapEditorDiagnostic(message);
                editedDiagnostics.Add(message);
            }
        }

        internal string Snapshot() {
            var session = host.Editor.Attachment?.Session;
            if (session == null) return "";
            var recovery = session.VersionRecovery;
            var diagnostics = recovery.ScenePatchFileDiagnostics.Select(d => d.Path + d.StartLine + d.Message + d.TechnicalDetail);
            return String.Join("|", recoveryStep, session.Blocked, recovery.LastBackup, recovery.FreshStartPending,
                recovery.CanStartFresh, String.Join("\n", diagnostics));
        }

        internal void Draw(UIPanelBuilder builder) {
            var session = host.Editor.Attachment?.Session;
            if (session == null) return;
            var recovery = session.VersionRecovery;
            var problems = recovery.ScenePatchFileDiagnostics;
            if (session.Blocked == null && problems.Count == 0 && recovery.LastBackup == null) return;
            ui.Section(builder, "Scene patch file");
            if (recovery.VersionMessage != null) ui.PlainLabel(builder, recovery.VersionMessage);
            if (session.Blocked != null)
                builder.AddLabel(ScenePatcherUi.PathBreaks(ScenePatcherUi.Tint(ScenePatcherUi.Amber, session.Blocked)));
            foreach (var problem in problems) {
                ui.FieldLabel(builder, problem.Path.Length == 0 ? "Scene patch file" : problem.Path);
                builder.AddLabel(ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(problem.Message)));
                if (problem.StartLine > 0) DrawLines(ui, builder, problem);
                if (!String.IsNullOrEmpty(problem.Fragment)) ui.Field(builder, "Text there", problem.Fragment);
                if (!String.IsNullOrEmpty(problem.Expected)) ui.Field(builder, "Expected", problem.Expected);
                if (!String.IsNullOrEmpty(problem.TechnicalDetail)) ui.Field(builder, "Technical detail", problem.TechnicalDetail);
            }
            if (problems.Count != 0 || session.Blocked != null) DrawReferenceButtons(builder);
            if (recovery.LastBackup != null) {
                var pending = recovery.FreshStartPending ? " (Save replaces the original with the new empty scene patch file)" : "";
                var backup = ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(recovery.LastBackup + pending));
                ui.FieldMarkup(builder, "Backup of the original", backup);
            }
            if (problems.Count != 0)
                ui.Button(builder, "Copy to clipboard", () => GUIUtility.systemCopyBuffer = FullDiagnosis(session))
                    .Tooltip("Copy to clipboard", "Copy the full diagnosis.");
            if (session.Blocked == null) {
                recoveryStep = RecoveryStep.None;
                return;
            }
            switch (recoveryStep) {
                case RecoveryStep.ReviewReread:
                    ui.PlainLabel(builder, "The patcher reads the current file and applies its modifications immediately. "
                        + "You can then edit the scene patch again. Read again leaves the file as it is, "
                        + "including any deletions of content the patcher doesn't recognize.");
                    DrawConfirmation(builder, "Read again", "Click after you finish correcting the file.",
                        () => Recover("Read again", recovery.Reread(true, host.Editor.Attachment.NativeDirty)));
                    break;
                case RecoveryStep.ReviewFreshStart when recovery.CanStartFresh:
                    ui.PlainLabel(builder, "Start fresh discards all content, including content the patcher doesn't recognize. "
                        + "The patcher makes a backup beside the original. "
                        + "The next Save replaces the original with an empty scene patch file.");
                    DrawConfirmation(builder, "Back up and start fresh", "Click only if you intend to replace the entire file.",
                        () => Recover("Start fresh", recovery.FreshStart(true, host.Editor.Attachment.NativeDirty)));
                    break;
                default:
                    ui.HRow(builder, row => {
                        ui.Button(row, "Read again", () => recoveryStep = RecoveryStep.ReviewReread).Tooltip("Read again",
                            "Review what happens when you read the file again after correcting it outside the Map Editor.");
                        if (!recovery.CanStartFresh) return;
                        ui.Button(row, "Start fresh", () => recoveryStep = RecoveryStep.ReviewFreshStart).Tooltip("Start fresh",
                            "Review the steps to back up the scene patch file and replace it with an empty one.");
                    }, spacer: true);
                    break;
            }
        }

        internal void DrawReferenceButtons(UIPanelBuilder builder) => ui.HRow(builder, row => {
            ui.Button(row, "Format reference", () => GuideLinks.Open(GuideLinks.FormatReference)).Tooltip("Format reference",
                "Open the scene patch file reference in your browser to check fields and values.");
            ui.Button(row, "Recovery guide", () => GuideLinks.Open(GuideLinks.Recovery)).Tooltip("Recovery guide",
                "Open the guide to correcting a protected scene patch file in your browser.");
        }, spacer: true);

        void DrawConfirmation(UIPanelBuilder builder, string label, string tooltip, Action confirm) => ui.HRow(builder, row => {
            ui.Button(row, label, confirm).Tooltip(label, tooltip);
            ui.Button(row, "Cancel", () => recoveryStep = RecoveryStep.None)
                .Tooltip("Cancel", "Close the confirmation and keep the file protected.");
        }, spacer: true);

        void Recover(string action, Outcome outcome) {
            recoveryStep = RecoveryStep.None;
            if (!outcome.Applied) {
                host.Feedback.Refuse(RecoveryPlace, action, outcome.Error);
                return;
            }
            var session = host.Editor.Attachment.Session;
            var recovery = session.VersionRecovery;
            var shownPath = CommandBand.ShownPath(host.Editor.Attachment.PatchPath, EditorLink.GameFolder);
            host.Editor.EditingStatus = $"Editing ready for {shownPath}";
            if (recovery.FreshStartPending) {
                freshStartMessage = $"Start fresh completed. The original is backed up at {recovery.LastBackup}. "
                    + "Save replaces it with an empty scene patch file.";
                host.Feedback.Report(RecoveryPlace, freshStartMessage);
            } else {
                host.Feedback.Report(RecoveryPlace, $"Read again completed. {RereadResult(recovery.LastReread)}");
                ReplaceDiagnostics(recovery.LastReread);
                host.InventoryRefresh.Inspect();
            }
            try { host.Editor.Attachment.RefreshChrome(); } catch { }
        }

        static string RereadResult(ScenePatchFileResult reread) {
            if (reread?.Error != null) return $"The modifications were not applied. {CommandBand.Sentence(reread.Error)}";
            var outcomes = reread?.Outcomes?.Values.ToArray() ?? Array.Empty<Outcome>();
            var failed = reread?.Outcomes?.Where(o => !o.Value.Applied).Select(o => o.Key).ToArray() ?? Array.Empty<string>();
            var applied = $"{outcomes.Length - failed.Length} of {outcomes.Length} modifications applied";
            if (failed.Length == 0) return $"{applied}.";
            return $"{applied}. Not applied: {String.Join(", ", failed)}. See the diagnostics for the reasons.";
        }
    }
}
