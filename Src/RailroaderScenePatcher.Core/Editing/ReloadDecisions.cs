// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Editing;

public enum ReloadChoice { Cancel, Save, Discard }

/// <summary>Whether Save may write, and the reason shown when it may not.</summary>
public readonly struct SaveCheck {
    readonly string? reason;
    SaveCheck(bool allowed, string reason, bool fileVersion) { Allowed = allowed; this.reason = reason; FileVersion = fileVersion; }
    public static readonly SaveCheck Allow = new(true, "", false);
    public static SaveCheck Refuse(string reason) => new(false, reason, false);
    internal static SaveCheck RefuseFileVersion(string reason) => new(false, reason, true);
    public bool Allowed { get; }
    /// <summary>Whether the file version check refused Save, so the reason is the file version message.</summary>
    public bool FileVersion { get; }
    /// <summary>The refusal shown to the user; empty when Save may write.</summary>
    public string Reason => reason ?? "";
}

/// <summary>Whether leaving the Map Editor needs confirmation, and the prompt to show when it does.</summary>
public readonly struct ExitCheck {
    readonly string? prompt;
    ExitCheck(bool confirms, string prompt) { Confirms = confirms; this.prompt = prompt; }
    public static readonly ExitCheck Free = new(false, "");
    public static ExitCheck Confirm(string prompt) => new(true, prompt);
    public bool Confirms { get; }
    /// <summary>The confirmation prompt; empty when exit needs none.</summary>
    public string Prompt => prompt ?? "";
}

internal readonly struct ReloadState(IReadOnlyList<string> outstanding, bool canSaveForReload, string? saveRefusal, string? incompleteOperation, FileVersionState versionState) {
    internal IReadOnlyList<string> Outstanding => outstanding;
    internal bool CanSaveForReload => canSaveForReload;
    internal string? SaveRefusal => saveRefusal;
    internal string? IncompleteOperation => incompleteOperation;
    internal FileVersionState VersionState => versionState;
}

internal static class ReloadAdvisor {
    internal static (string Caption, string Reason) EntryStatus(bool open, string? reloadRequirement) =>
        reloadRequirement != null ? ("Scene Patcher: reload", reloadRequirement)
            : ("Scene Patcher", open ? "Close the Scene Patcher window." : "Open the Scene Patcher window.");

    internal static string ReloadPrompt(ReloadState state) {
        var warning = ReloadWarning(state, out var changes) ?? "All changes are saved.";
        var choices = !state.CanSaveForReload ? warning + " Choose which version of the scene patch file to keep before saving."
            : changes == null ? warning
            : "Click Save and Reload to save changes to the " + changes + " before reloading. " + warning;
        return "Reload the Map Editor? Reloading clears the Map Editor's Undo and Redo history. "
            + choices + " Click Cancel to keep editing. If you reload, Scene Patcher will try to return you to your working location.";
    }

    static string? ReloadWarning(ReloadState state, out string? changes) {
        changes = state.Outstanding.Count == 0 ? null : PatchEditingSession.OutstandingWriteList(state.Outstanding);
        if (changes == null) return state.SaveRefusal;
        var warning = "If you click Discard and Reload, you lose unsaved changes to the " + changes + ".";
        if (state.IncompleteOperation != null) warning += " " + state.IncompleteOperation;
        if (state.SaveRefusal != null) warning += " " + state.SaveRefusal;
        return warning;
    }

    internal static ExitCheck CheckExit(ReloadState state) {
        var unsaved = state.Outstanding.Count != 0;
        if (!unsaved && state.CanSaveForReload) return ExitCheck.Free;
        var incomplete = unsaved && state.IncompleteOperation != null ? " " + ScenePatchFile.WithoutFinalPeriod(state.IncompleteOperation) + "." : "";
        var pending = state.VersionState == FileVersionState.Changed ? " You still need to choose a file version."
            : state.VersionState == FileVersionState.Repair ? " The scene patch file still needs repair." : "";
        var consequence = unsaved ? " If you click Exit, you lose unsaved changes to the " + PatchEditingSession.OutstandingWriteList(state.Outstanding) + "."
            : " You have no unsaved changes, but if you click Exit, you can no longer keep the editor version.";
        return ExitCheck.Confirm("Exit the Map Editor?" + incomplete + pending + consequence);
    }
}
