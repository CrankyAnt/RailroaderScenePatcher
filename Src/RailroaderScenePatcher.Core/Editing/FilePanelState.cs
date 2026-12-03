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
            if (session.Import != null) return Kind.Import;
            switch (session.VersionState) {
                case FileVersionState.Changed: return Kind.VersionChoice;
                case FileVersionState.Repair: return Kind.Repair;
                default: return Kind.None;
            }
        }
        internal static string RowTitle(string tooltip, string label) {
            var first = (tooltip ?? "").Split('\n')[0].Trim();
            return first.Length != 0 ? first : (label ?? "").Trim();
        }
        // Ignores late clicks arriving after a slow frame already closed or replaced the panel.
        internal static bool Late(Kind drawnFor, string drawnVersion, PatchEditingSession session) =>
            session == null || Of(session) != drawnFor || !String.Equals(session.ObservedVersion, drawnVersion, StringComparison.Ordinal);
        internal static string Heading(Kind kind) => kind == Kind.VersionChoice ? "Version choice" : kind == Kind.Repair ? "Repair" : kind == Kind.Import ? "Import" : null;
        internal static string Reason(Kind kind) =>
            kind == Kind.VersionChoice ? "Choose a version in the Version choice panel first."
            : kind == Kind.Repair ? "The scene patch file needs repair. Use the Repair panel first."
            : kind == Kind.Import ? "Complete or cancel Import first."
            : null;
        internal const string UseFile = "Use file version", KeepEditor = "Keep editor version", Import = "Import", Details = "Details", Copy = "Copy to clipboard", Cancel = "Cancel";
        internal const string UseFileEffect = "Applies the file immediately and discards your unsaved scene patch edits. Their steps remain in Undo and Redo but no longer change anything. Your other map edits stay as they are. No reload is needed.";
        internal const string KeepEditorEffect = "The next Save replaces the file with the editor version.";
        internal const string ImportEffect = "Shows the file's changes and any conflicts with your edits before applying anything. Your other edits keep their values.";
        internal static string RepairKeepEffect(PatchEditingSession session) => session.VersionFileMissing
            ? "There is no file to back up. The next Save creates the file from the editor version."
            : session.BackupPreview == null ? "The backup path is unavailable."
            : "Writes a backup to " + session.BackupPreview + ". " + KeepEditorEffect;
        internal const string ImportOutdated = "Import closed because the file changed again. Review the updated version choice.";
        internal const string ImportIntro = "Import applies all changes below and your choices for all conflicts together. It adds no Undo step. Nothing is written until you click Save in the Map Editor.";
        internal static string KindLabel(ImportChangeKind kind) => kind == ImportChangeKind.New ? "New" : kind == ImportChangeKind.Removed ? "Removed" : "Changed";
        internal static string ChoiceLabel(bool useFile) => useFile ? "File version" : "Editor version";
        // Distinguishes Refused (kept in file) from other failures like incomplete cleanup.
        internal static string FileVersionApplied(ScenePatchFileResult result, bool diagnostic = false) =>
            result == null ? FileVersionApplied(null, 0, Array.Empty<KeyValuePair<string, (FailureKind, string)>>())
            : FileVersionApplied(result.Error, result.Outcomes?.Count(o => o.Value.Applied) ?? 0,
                (result.Outcomes ?? new Dictionary<string, Outcome>()).Where(o => !o.Value.Applied).Select(o =>
                    new KeyValuePair<string, (FailureKind, string)>(o.Key, (o.Value.Failure, diagnostic ? o.Value.Error : o.Value.WindowError ?? o.Value.Error))).ToArray());
        internal static string FileVersionApplied(string fileError, int applied, IReadOnlyList<KeyValuePair<string, (FailureKind Kind, string Reason)>> failed) {
            string Plain(string text) => (text ?? "").Trim().TrimEnd('.').TrimEnd();
            if (fileError != null) return "File version applied. Its modifications weren't applied: " + Plain(fileError) + ".";
            if (failed == null || failed.Count == 0) return "File version applied.";
            string Count(int n) => n == 0 ? "No modifications" : n == 1 ? "1 modification" : n + " modifications";
            string Lower(string label) => Char.ToLowerInvariant(label[0]) + label.Substring(1);
            var groups = failed.GroupBy(f => f.Value.Kind).OrderBy(g => (int)g.Key).ToArray();
            var counts = new[] { Count(applied) + " applied" }.Concat(groups.Select(g => Count(g.Count()) + " " + Lower(FailureLabels.Of(g.Key))));
            var lists = groups.Select(g => (g.Key == FailureKind.Refused ? "Kept in the scene patch file but not applied" : FailureLabels.Of(g.Key)) + ": "
                + String.Join("; ", g.Select(f => f.Key + " (" + Plain(f.Value.Reason) + ")")) + ".");
            return "File version applied. " + String.Join(", ", counts) + ". " + String.Join(" ", lists);
        }
        internal static string Completed(ImportResult result, bool unsaved) {
            var applied = result.Changes + result.FileChoices;
            var parts = new[] {
                applied == 0 ? "No changes applied" : applied == 1 ? "1 change applied" : applied + " changes applied",
                result.EditorChoices == 0 ? null : result.EditorChoices == 1 ? "1 conflict kept at the editor version" : result.EditorChoices + " conflicts kept at the editor version"
            }.Where(p => p != null).ToArray();
            return "Import completed. " + String.Join(", ", parts) + "."
                + (result.NotApplied.Count == 0 ? "" : " Kept in the scene patch file but not applied: " + String.Join("; ", result.NotApplied) + ".")
                + (unsaved ? " Click Save in the Map Editor to write the scene patch file." : " Your scene patch edits match the file on disk.");
        }
    }
}
