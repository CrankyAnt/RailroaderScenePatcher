// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing;

internal readonly struct FilePanelSnapshot(
    bool hasImport,
    FileVersionState versionState,
    string? observedVersion,
    bool versionFileMissing,
    string? backupPreview,
    DependencyProblem dependency
)
{
    internal bool HasImport => hasImport;
    internal FileVersionState VersionState => versionState;
    internal string? ObservedVersion => observedVersion;
    internal bool VersionFileMissing => versionFileMissing;
    internal string? BackupPreview => backupPreview;
    internal DependencyProblem Dependency => dependency;
}

internal readonly struct WindowLock(FilePanelState.Kind file, bool duplicate)
{
    internal bool Locked => file != FilePanelState.Kind.None || duplicate;
    internal string? Reason =>
        file != FilePanelState.Kind.None ? FilePanelState.Reason(file)
        : duplicate ? DuplicateState.LockReason
        : null;
}

internal static class FilePanelState
{
    internal enum Kind
    {
        None,
        VersionChoice,
        Repair,
        Import,
        MissingDependency,
        UnreadableInfo,
    }

    internal static Kind Of(FilePanelSnapshot? snapshot) =>
        !snapshot.HasValue ? Kind.None
        : snapshot.Value.HasImport ? Kind.Import
        : snapshot.Value.VersionState == FileVersionState.Changed ? Kind.VersionChoice
        : snapshot.Value.VersionState == FileVersionState.Repair ? Kind.Repair
        : snapshot.Value.Dependency == DependencyProblem.Missing ? Kind.MissingDependency
        : snapshot.Value.Dependency == DependencyProblem.Unreadable ? Kind.UnreadableInfo
        : Kind.None;

    internal static string? LateRefusal(Kind drawnFor, string? drawnVersion, FilePanelSnapshot? snapshot) =>
        snapshot.HasValue && !String.Equals(snapshot.Value.ObservedVersion, drawnVersion, StringComparison.Ordinal)
            ? PatchFileVersionAndRecovery.ChangedSinceShown
        : !snapshot.HasValue || Of(snapshot) != drawnFor ? NoLongerShown
        : null;

    internal const string NoLongerShown = "This choice is no longer shown. " + WindowGuidance.ReviewUpdatedChoice;

    internal static string? Heading(Kind kind) =>
        kind == Kind.VersionChoice ? "Version choice"
        : kind == Kind.Repair ? "Repair"
        : kind == Kind.Import ? "Import"
        : kind == Kind.MissingDependency ? "Scene Patcher isn't a required mod"
        : kind == Kind.UnreadableInfo ? "Info.json can't be read"
        : null;

    internal static string Reason(Kind kind) =>
        kind switch
        {
            Kind.VersionChoice => "Choose a version in the Version choice panel.",
            Kind.Repair =>
                "Correct the scene patch file outside Scene Patcher, or click Keep editor version in the Repair panel.",
            Kind.Import => "Complete or cancel Import first.",
            Kind.MissingDependency => "Click " + RestoreDependency + " to continue editing.",
            Kind.UnreadableInfo => "Correct Info.json outside Scene Patcher.",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "An unlocked file panel has no lock reason"),
        };

    internal const string DependencyMissing =
        "Info.json no longer lists Scene Patcher as a required mod. Players won't see any of the changes you made with Scene Patcher.";
    internal const string DependencyChoices =
        "To continue editing, click <b>"
        + RestoreDependency
        + "</b>. To stop using Scene Patcher, restore the dependency, and then remove all modifications.";
    internal const string InfoUnreadable =
        "Scene Patcher can't check whether Info.json lists it as a required mod. To continue editing, correct Info.json outside Scene Patcher.";

    internal const string UseFile = "Use file version",
        KeepEditor = "Keep editor version",
        Import = "Import",
        Details = "Details",
        Copy = "Copy to clipboard",
        Cancel = "Cancel",
        RestoreDependency = "Restore dependency";
    internal const string UseFileEffect =
        "Applies the file immediately and discards your unsaved scene patch edits. Their Undo and Redo steps have no effect. You can still undo and redo other map edits.";
    internal const string KeepEditorEffect = "The next Save replaces the file with the editor version.";
    internal const string ImportEffect =
        "Review changes from the file and choose how to resolve conflicts before applying them. Import keeps your other edits.";

    internal static string RepairKeepEffect(FilePanelSnapshot snapshot) =>
        snapshot.VersionFileMissing ? "The file is missing. The next Save creates it from the editor version."
        : snapshot.BackupPreview == null ? "The backup path is unavailable."
        : "Writes a backup to " + snapshot.BackupPreview + ". " + KeepEditorEffect;

    internal static readonly FeedbackText ImportOutdated = FeedbackText.PlaceName.Then(
        "closed because the file changed again. Review the updated version choice."
    );
    internal const string ImportIntro =
        "Import applies the changes below in one step, using your choices to resolve conflicts. You can't undo the import. Click Save in the Map Editor to write the scene patch file.";

    internal static string KindLabel(ImportChangeKind kind) =>
        kind == ImportChangeKind.New ? "New"
        : kind == ImportChangeKind.Removed ? "Removed"
        : "Changed";

    internal static string ChoiceLabel(bool useFile) => useFile ? "File version" : "Editor version";

    internal static (FeedbackText Text, StatusTone Tone) FileVersionApplied(ScenePatchFileResult? result) =>
        FileApplied("Scene Patcher now uses the file version. ", result);

    internal static (FeedbackText Text, StatusTone Tone) RereadCompleted(ScenePatchFileResult? result) =>
        FileApplied("The patcher read the file again. ", result);

    static (FeedbackText Text, StatusTone Tone) FileApplied(string read, ScenePatchFileResult? result)
    {
        if (result?.Error != null)
            return (read + "The modifications weren't applied. " + EditReasons.Sentence(result.Error), StatusTone.Bad);
        if (result?.Outcomes is not { Count: > 0 } outcomes)
            return (read + "The file has no modifications.", StatusTone.Good);
        var notApplied = outcomes
            .Where(o => !o.Value.Applied)
            .Select(o => new KeyValuePair<string, string?>(o.Key, o.Value.Error))
            .ToArray();
        return (
            read + AppliedCount(outcomes.Count - notApplied.Length, "modification") + "." + NotAppliedList(notApplied),
            notApplied.Length == 0 ? StatusTone.Good : StatusTone.Bad
        );
    }

    static string AppliedCount(int count, string noun) =>
        (count == 0 ? "No " : count + " ") + noun + (count == 1 ? "" : "s") + " applied";

    static string NotAppliedList(IReadOnlyCollection<KeyValuePair<string, string?>> notApplied) =>
        notApplied.Count == 0
            ? ""
            : " Kept in the scene patch file but not applied: "
                + String.Join(
                    "; ",
                    notApplied.Select(item =>
                        item.Key + " (" + ScenePatchFile.WithoutFinalPeriod(EditReasons.Sentence(item.Value)) + ")"
                    )
                )
                + ".";

    internal static (FeedbackText Text, StatusTone Tone) Completed(ImportResult result, bool unsaved)
    {
        var applied = result.Changes + result.FileChoices;
        var parts = new[]
        {
            AppliedCount(applied, "change"),
            result.EditorChoices == 0 ? null
            : result.EditorChoices == 1 ? "1 conflict resolved with the editor version"
            : result.EditorChoices + " conflicts resolved with the editor version",
        }.Where(p => p != null).ToArray();
        return (
            FeedbackText.PlaceName.Then(
                "completed. "
                    + String.Join(", ", parts)
                    + "."
                    + NotAppliedList(result.NotApplied)
                    + (
                        unsaved
                            ? " Click Save in the Map Editor to write the scene patch file."
                            : " Your scene patch edits match the file on disk."
                    )
            ),
            result.NotApplied.Count == 0 ? StatusTone.Good : StatusTone.Bad
        );
    }

    internal static string? ShownPath(string? path, string? gameFolder)
    {
        if (path == null || path.Length == 0)
            return path;
        var parts = path.Split('\\', '/');
        var game = String.IsNullOrEmpty(gameFolder)
            ? Array.Empty<string>()
            : (gameFolder ?? "").TrimEnd('\\', '/').Split('\\', '/');
        if (
            game.Length != 0
            && parts.Length > game.Length
            && game.Select((part, i) => String.Equals(part, parts[i], StringComparison.OrdinalIgnoreCase))
                .All(same => same)
        )
            return String.Join("/", parts.Skip(game.Length));
        var data = Array.FindLastIndex(parts, part => String.Equals(part, "Data", StringComparison.OrdinalIgnoreCase));
        return String.Join("/", parts.Skip(data > 0 ? data - 1 : parts.Length - 1));
    }

    internal static (string Title, string Message)? SaveRefusalAlert(
        bool windowOpen,
        string? reason,
        bool versionChoice = false
    ) =>
        windowOpen
            ? null
            : (
                "Save refused",
                versionChoice
                    ? "Nothing was saved. The scene patch file changed outside the Map Editor. Open Scene Patcher to choose which version to keep."
                    : "Nothing was saved. " + EditReasons.Sentence(reason)
            );
}
