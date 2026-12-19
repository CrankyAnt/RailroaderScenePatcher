// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing;

internal readonly struct FilePanelSnapshot(bool hasImport, FileVersionState versionState, string? observedVersion, bool versionFileMissing, string? backupPreview) {
    internal bool HasImport => hasImport;
    internal FileVersionState VersionState => versionState;
    internal string? ObservedVersion => observedVersion;
    internal bool VersionFileMissing => versionFileMissing;
    internal string? BackupPreview => backupPreview;
}

internal readonly struct WindowLock(FilePanelState.Kind file, bool duplicate) {
    internal bool Locked => file != FilePanelState.Kind.None || duplicate;
    internal string? Reason => file != FilePanelState.Kind.None ? FilePanelState.Reason(file) : duplicate ? DuplicateState.LockReason : null;
}

internal static class FilePanelState {
    internal enum Kind { None, VersionChoice, Repair, Import }

    internal static Kind Of(FilePanelSnapshot? snapshot) =>
        !snapshot.HasValue ? Kind.None
        : snapshot.Value.HasImport ? Kind.Import
        : snapshot.Value.VersionState == FileVersionState.Changed ? Kind.VersionChoice
        : snapshot.Value.VersionState == FileVersionState.Repair ? Kind.Repair
        : Kind.None;

    internal static string? LateRefusal(Kind drawnFor, string? drawnVersion, FilePanelSnapshot? snapshot) =>
        snapshot.HasValue && !String.Equals(snapshot.Value.ObservedVersion, drawnVersion, StringComparison.Ordinal)
            ? PatchFileVersionAndRecovery.ChangedSinceShown
        : !snapshot.HasValue || Of(snapshot) != drawnFor ? NoLongerShown
        : null;
    internal const string NoLongerShown = "This choice is no longer shown. " + WindowGuidance.ReviewUpdatedChoice;

    internal static string? Heading(Kind kind) => kind == Kind.VersionChoice ? "Version choice" : kind == Kind.Repair ? "Repair" : kind == Kind.Import ? "Import" : null;
    internal static string Reason(Kind kind) => kind switch {
        Kind.VersionChoice => "Choose a version in the Version choice panel.",
        Kind.Repair => "Open the Repair panel to fix the scene patch file.",
        Kind.Import => "Complete or cancel Import first.",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "An unlocked file panel has no lock reason"),
    };

    internal const string UseFile = "Use file version", KeepEditor = "Keep editor version", Import = "Import", Details = "Details", Copy = "Copy to clipboard", Cancel = "Cancel";
    internal const string UseFileEffect = "Applies the file immediately and discards your unsaved scene patch edits. Their Undo and Redo steps have no effect. You can still undo and redo other map edits.";
    internal const string KeepEditorEffect = "The next Save replaces the file with the editor version.";
    internal const string ImportEffect = "Review changes from the file and choose how to resolve conflicts before applying them. Import keeps your other edits.";

    internal static string RepairKeepEffect(FilePanelSnapshot snapshot) => snapshot.VersionFileMissing
        ? "The file is missing. The next Save creates it from the editor version."
        : snapshot.BackupPreview == null ? "The backup path is unavailable."
        : "Writes a backup to " + snapshot.BackupPreview + ". " + KeepEditorEffect;

    internal const string ImportOutdated = "Import closed because the file changed again. Review the updated version choice.";
    internal const string ImportIntro = "Import applies the changes below in one step, using your choices to resolve conflicts. You can't undo the import. Click Save in the Map Editor to write the scene patch file.";
    internal static string KindLabel(ImportChangeKind kind) => kind == ImportChangeKind.New ? "New" : kind == ImportChangeKind.Removed ? "Removed" : "Changed";
    internal static string ChoiceLabel(bool useFile) => useFile ? "File version" : "Editor version";

    internal static (string Text, StatusTone Tone) FileVersionApplied(ScenePatchFileResult? result) {
        if (result == null) return (FileVersionApplied(null, 0, Array.Empty<KeyValuePair<string, (FailureKind, string?)>>()), StatusTone.Plain);
        var failed = (result.Outcomes ?? new Dictionary<string, Outcome>()).Where(o => !o.Value.Applied).Select(o =>
            new KeyValuePair<string, (FailureKind, string?)>(o.Key, (o.Value.Failure, o.Value.Error))).ToArray();
        return (FileVersionApplied(result.Error, result.Outcomes?.Count(o => o.Value.Applied) ?? 0, failed), result.Error != null || failed.Length != 0 ? StatusTone.Bad : StatusTone.Plain);
    }

    internal static (string Text, StatusTone Tone) RereadCompleted(ScenePatchFileResult? result) {
        if (result?.Error != null)
            return ("The patcher read the file again. The modifications were not applied. " + EditReasons.Sentence(result.Error), StatusTone.Bad);
        var total = result?.Outcomes?.Count ?? 0;
        var failed = result?.Outcomes?.Where(o => !o.Value.Applied).Select(o => o.Key).ToArray() ?? Array.Empty<string>();
        var applied = total - failed.Length;
        var count = total == 0 ? "It has no modifications." : applied == 0 ? "No modifications applied."
            : total == 1 ? "1 modification applied." : applied + " of " + total + " modifications applied.";
        return ("The patcher read the file again. " + count
            + (failed.Length == 0 ? "" : " Not applied: " + String.Join(", ", failed) + ". See the diagnostics for the reasons."), failed.Length == 0 ? StatusTone.Good : StatusTone.Bad);
    }

    internal static string FileVersionApplied(string? fileError, int applied, IReadOnlyList<KeyValuePair<string, (FailureKind Kind, string? Reason)>> failed) {
        string Plain(string? text) => (text ?? "").Trim().TrimEnd('.').TrimEnd();
        if (fileError != null) return "Scene Patcher now uses the file version, but its modifications weren't applied. " + Plain(fileError) + ".";
        if (failed == null || failed.Count == 0) return "File version applied.";
        string Count(int n) => n == 0 ? "No modifications" : n == 1 ? "1 modification" : n + " modifications";
        string Lower(string label) => Char.ToLowerInvariant(label[0]) + label.Substring(1);
        var groups = failed.GroupBy(f => f.Value.Kind).OrderBy(g => (int)g.Key).ToArray();
        var counts = new[] { Count(applied) + " applied" }.Concat(groups.Select(g => Count(g.Count()) + " " + Lower(FailureLabels.Of(g.Key))));
        var lists = groups.Select(g => (g.Key == FailureKind.Refused ? "Kept in the scene patch file but not applied" : FailureLabels.Of(g.Key)) + ": "
            + String.Join("; ", g.Select(f => f.Key + " (" + Plain(f.Value.Reason) + ")")) + ".");
        return "File version applied. " + String.Join(", ", counts) + ". " + String.Join(" ", lists);
    }

    internal static (string Text, StatusTone Tone) Completed(ImportResult result, bool unsaved) {
        var applied = result.Changes + result.FileChoices;
        var parts = new[] {
            applied == 0 ? "No changes applied" : applied == 1 ? "1 change applied" : applied + " changes applied",
            result.EditorChoices == 0 ? null : result.EditorChoices == 1 ? "1 conflict resolved with the editor version" : result.EditorChoices + " conflicts resolved with the editor version"
        }.Where(p => p != null).ToArray();
        return ("Import completed. " + String.Join(", ", parts) + "."
            + (result.NotApplied.Count == 0 ? "" : " Kept in the scene patch file but not applied: " + String.Join("; ", result.NotApplied) + ".")
            + (unsaved ? " Click Save in the Map Editor to write the scene patch file." : " Your scene patch edits match the file on disk."), result.NotApplied.Count == 0 ? StatusTone.Good : StatusTone.Bad);
    }

    internal static string? ShownPath(string? path, string? gameFolder) {
        if (path == null || path.Length == 0) return path;
        var parts = path.Split('\\', '/');
        var game = String.IsNullOrEmpty(gameFolder) ? Array.Empty<string>() : (gameFolder ?? "").TrimEnd('\\', '/').Split('\\', '/');
        if (game.Length != 0 && parts.Length > game.Length && game.Select((part, i) => String.Equals(part, parts[i], StringComparison.OrdinalIgnoreCase)).All(same => same))
            return String.Join("/", parts.Skip(game.Length));
        var data = Array.FindLastIndex(parts, part => String.Equals(part, "Data", StringComparison.OrdinalIgnoreCase));
        return String.Join("/", parts.Skip(data > 0 ? data - 1 : parts.Length - 1));
    }

    internal static (string Title, string Message)? SaveRefusalAlert(bool windowOpen, string? reason, bool versionChoice = false) =>
        windowOpen ? null : ("Save refused", versionChoice
            ? "Nothing was saved. The scene patch file changed outside the Map Editor. Open Scene Patcher to choose which version to keep."
            : "Nothing was saved. " + EditReasons.Sentence(reason));
}
