// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing {
    // Replaces inspector tabs while version choice, repair, or import is active.
    internal static class FilePanelState {
        internal enum Kind { None, VersionChoice, Repair, Import }
        internal static Kind Of(PatchEditingSession session) {
            if (session == null) return Kind.None;
            if (session.Imports.Import != null) return Kind.Import;
            switch (session.VersionRecovery.VersionState) {
                case FileVersionState.Changed: return Kind.VersionChoice;
                case FileVersionState.Repair: return Kind.Repair;
                default: return Kind.None;
            }
        }
        // Ignores late clicks arriving after a slow frame already closed or replaced the panel.
        internal static bool Late(Kind drawnFor, string drawnVersion, PatchEditingSession session) =>
            session == null || Of(session) != drawnFor
            || !String.Equals(session.VersionRecovery.ObservedVersion, drawnVersion, StringComparison.Ordinal);
        internal static string Heading(Kind kind) => kind switch {
            Kind.VersionChoice => "Version choice",
            Kind.Repair => "Repair",
            Kind.Import => "Import",
            _ => null
        };
        internal static string Reason(Kind kind) => kind switch {
            Kind.VersionChoice => "In the Version choice panel, choose which version to use.",
            Kind.Repair => "Open the Repair panel to fix the scene patch file.",
            Kind.Import => "Complete or cancel Import first.",
            _ => null
        };
        internal const string UseFile = "Use file version", KeepEditor = "Keep editor version", Import = "Import", Details = "Details",
            Copy = "Copy to clipboard", Cancel = "Cancel";
        internal const string UseFileEffect = "Applies the file immediately and discards your unsaved scene patch edits. "
            + "Their Undo and Redo steps have no effect. You can still undo and redo other map edits.";
        internal const string KeepEditorEffect = "The next Save replaces the file with the editor version.";
        internal const string ImportEffect = "Review changes from the file and choose how to resolve conflicts before applying them. "
            + "Import keeps your other edits.";
        internal static string RepairKeepEffect(PatchEditingSession session) => session.VersionRecovery.VersionFileMissing
            ? "The file is missing. The next Save creates it from the editor version."
            : session.VersionRecovery.BackupPreview == null ? "The backup path is unavailable."
            : "Writes a backup to " + session.VersionRecovery.BackupPreview + ". " + KeepEditorEffect;
        internal const string ImportOutdated = "Import closed because the file changed again. Review the updated version choice.";
        internal const string ImportIntro = "Import applies the changes below and your conflict choices in one step. "
            + "You can't undo the import. Click Save in the Map Editor to write the scene patch file.";
        internal static string KindLabel(ImportChangeKind kind) => kind switch {
            ImportChangeKind.New => "New",
            ImportChangeKind.Removed => "Removed",
            _ => "Changed"
        };
        internal static string ChoiceLabel(bool useFile) => useFile ? "File version" : "Editor version";
        // Distinguishes Refused (kept in file) from other failures like incomplete cleanup.
        internal static string FileVersionApplied(ScenePatchFileResult result) =>
            result == null ? FileVersionApplied(null, 0, Array.Empty<KeyValuePair<string, (FailureKind, string)>>())
            : FileVersionApplied(result.Error, result.Outcomes?.Count(o => o.Value.Applied) ?? 0,
                (result.Outcomes ?? new Dictionary<string, Outcome>()).Where(o => !o.Value.Applied).Select(o =>
                    new KeyValuePair<string, (FailureKind, string)>(o.Key, (o.Value.Failure, o.Value.Error))).ToArray());
        internal static string FileVersionApplied(
            string fileError, int applied, IReadOnlyList<KeyValuePair<string, (FailureKind Kind, string Reason)>> failed) {
            string Plain(string text) => (text ?? "").Trim().TrimEnd('.').TrimEnd();
            if (fileError != null) return "File version applied. Its modifications weren't applied: " + Plain(fileError) + ".";
            if (failed == null || failed.Count == 0) return "File version applied.";
            string Count(int n) => n == 0 ? "No modifications" : n == 1 ? "1 modification" : n + " modifications";
            string Lower(string label) => Char.ToLowerInvariant(label[0]) + label.Substring(1);
            var groups = failed.GroupBy(f => f.Value.Kind).OrderBy(g => (int)g.Key).ToArray();
            string Label(FailureKind kind) =>
                kind == FailureKind.Refused ? "Kept in the scene patch file but not applied" : FailureLabels.Of(kind);
            var counts = new[] { Count(applied) + " applied" }
                .Concat(groups.Select(g => Count(g.Count()) + " " + Lower(FailureLabels.Of(g.Key))));
            var lists = groups.Select(g => $"{Label(g.Key)}: {String.Join("; ", g.Select(f => $"{f.Key} ({Plain(f.Value.Reason)})"))}.");
            return "File version applied. " + String.Join(", ", counts) + ". " + String.Join(" ", lists);
        }
        internal static string Completed(ImportResult result, bool unsaved) {
            var applied = result.Changes + result.FileChoices;
            var choices = result.EditorChoices;
            var parts = new[] {
                applied == 0 ? "No changes applied" : applied == 1 ? "1 change applied" : applied + " changes applied",
                choices == 0 ? null : (choices == 1 ? "1 conflict" : choices + " conflicts") + " resolved with the editor version"
            }.Where(p => p != null).ToArray();
            var notApplied = result.NotApplied.Count == 0 ? ""
                : " Kept in the scene patch file but not applied: " + String.Join("; ", result.NotApplied) + ".";
            var next = unsaved
                ? " Click Save in the Map Editor to write the scene patch file."
                : " Your scene patch edits match the file on disk.";
            return "Import completed. " + String.Join(", ", parts) + "." + notApplied + next;
        }
    }
}
