// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing;

public enum ReloadChoice
{
    Cancel,
    Save,
    Discard,
}

public interface ITerrainEdits
{
    int UnsavedTiles { get; }
    void Save();
}

public sealed class ReloadStop
{
    readonly bool correctableBeforeWriting;

    internal ReloadStop(ReportableText problem, bool correctable)
    {
        correctableBeforeWriting = correctable;
        Report = problem.After("Reload canceled. ");
    }

    internal ReloadStop(SaveReport writes)
    {
        Report =
            "Reload canceled. " + ScenePatchFile.WithoutFinalPeriod(writes.Error ?? "") + ". " + writes.WriteStatus;
        Writes = writes;
    }

    public ReportableText Report { get; }
    public string Message => Report.Shown;
    public bool Correctable => Writes?.Correctable ?? correctableBeforeWriting;
    public SaveReport? Writes { get; }
}

public readonly struct SaveCheck
{
    readonly string? reason;

    SaveCheck(bool allowed, string reason, bool fileVersion)
    {
        Allowed = allowed;
        this.reason = reason;
        FileVersion = fileVersion;
    }

    public static readonly SaveCheck Allow = new(true, "", false);

    public static SaveCheck Refuse(string reason) => new(false, reason, false);

    internal static SaveCheck RefuseFileVersion(string reason) => new(false, reason, true);

    public bool Allowed { get; }
    public bool FileVersion { get; }
    public string Reason => reason ?? "";
}

public readonly struct ExitCheck
{
    readonly string? prompt;

    ExitCheck(bool confirms, string prompt)
    {
        Confirms = confirms;
        this.prompt = prompt;
    }

    public static readonly ExitCheck Free = new(false, "");

    public static ExitCheck Confirm(string prompt) => new(true, prompt);

    public bool Confirms { get; }
    public string Prompt => prompt ?? "";
}

internal readonly struct ReloadState(
    IReadOnlyList<string> outstanding,
    bool canSaveForReload,
    string? saveRefusal,
    string? incompleteOperation,
    FileVersionState versionState,
    bool historyUnrecovered
)
{
    internal IReadOnlyList<string> Outstanding => outstanding;
    internal bool CanSaveForReload => canSaveForReload;
    internal string? SaveRefusal => saveRefusal;
    internal string? IncompleteOperation => incompleteOperation;
    internal FileVersionState VersionState => versionState;
    internal bool HistoryUnrecovered => historyUnrecovered;
}

internal static class ReloadAdvisor
{
    internal const string SaveThenDiscard =
        "If you haven't saved your latest changes, click Cancel and save them. The map data stays listed as unsaved after that Save, because the patcher can't check the Undo history. Then open this prompt again and click Discard and Reload.";

    internal static (string Caption, string Reason) EntryStatus(bool open, string? reloadRequirement) =>
        reloadRequirement != null
            ? ("Scene Patcher: reload", reloadRequirement)
            : ("Scene Patcher", open ? "Close the Scene Patcher window." : "Open the Scene Patcher window.");

    internal static string ReloadPrompt(ReloadState state)
    {
        var warning = ReloadWarning(state, out var changes) ?? "All changes are saved.";
        var choices =
            state.VersionState == FileVersionState.Repair
                ? warning + " " + FilePanelState.Reason(FilePanelState.Kind.Repair)
            : state.VersionState == FileVersionState.Changed
                ? warning + " Choose which version of the scene patch file to keep before saving."
            : !state.CanSaveForReload ? warning
            : changes == null ? warning
            : state.HistoryUnrecovered ? warning + " " + SaveThenDiscard
            : "Click Save and Reload to save changes to the " + changes + " before reloading. " + warning;
        return "Reload the Map Editor? Reloading clears the Map Editor's Undo and Redo history. "
            + choices
            + " Click Cancel to keep editing. If you reload, Scene Patcher will try to return you to your working location.";
    }

    static string? ReloadWarning(ReloadState state, out string? changes)
    {
        changes = state.Outstanding.Count == 0 ? null : PatchEditingSession.OutstandingWriteList(state.Outstanding);
        if (changes == null)
            return state.SaveRefusal;
        var warning = "If you click Discard and Reload, you lose unsaved changes to the " + changes + ".";
        if (state.IncompleteOperation != null)
            warning += " " + state.IncompleteOperation;
        if (state.SaveRefusal != null)
            warning += " " + state.SaveRefusal;
        return warning;
    }

    internal static ExitCheck CheckExit(ReloadState state)
    {
        var unsaved = state.Outstanding.Count != 0;
        if (!unsaved && state.VersionState == FileVersionState.None)
            return ExitCheck.Free;
        var incomplete =
            unsaved && state.IncompleteOperation != null
                ? " " + ScenePatchFile.WithoutFinalPeriod(state.IncompleteOperation) + "."
                : "";
        var pending =
            state.VersionState == FileVersionState.Changed ? " You still need to choose a file version."
            : state.VersionState == FileVersionState.Repair ? " The scene patch file still needs repair."
            : "";
        var consequence = unsaved
            ? " If you click Exit, you lose unsaved changes to the "
                + PatchEditingSession.OutstandingWriteList(state.Outstanding)
                + "."
            : " You have no unsaved changes, but if you click Exit, you can no longer keep the editor version.";
        return ExitCheck.Confirm("Exit the Map Editor?" + incomplete + pending + consequence);
    }
}
