// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles;

public enum EmptyFileChoice { Remove, Keep, Cancel }

internal sealed class EmptyFileCleanupCoordinator {
    sealed class EmptyFileRemoval {
        internal EmptyFileChoice Choice;
        internal bool Cancelled, Completed;
    }

    readonly IStorage storage;
    readonly string patcherId;
    EmptyFileRemoval? emptyFileRemoval;
    List<Action>? removalActions;
    bool deletedForCleanup;
    string? removedDependency;

    internal EmptyFileCleanupCoordinator(IStorage storage, string patcherId) {
        this.storage = storage;
        this.patcherId = patcherId;
    }

    internal bool TryCaptureAction(Action action) {
        if (removalActions == null) return false;
        removalActions.Add(action);
        return true;
    }

    internal bool CanOffer(bool canChoose, int modificationCount, bool hasDiskFile) =>
        canChoose && modificationCount == 0 && hasDiskFile && !HasPending(modificationCount);

    internal bool HasPending(int modificationCount) =>
        modificationCount == 0 && emptyFileRemoval?.Choice == EmptyFileChoice.Remove && !emptyFileRemoval.Cancelled && !emptyFileRemoval.Completed;

    internal bool KeepNewEmptyFile(int modificationCount, bool hasDiskFile) =>
        modificationCount == 0 && !hasDiskFile && emptyFileRemoval?.Choice == EmptyFileChoice.Keep && !emptyFileRemoval.Cancelled;

    internal bool PendingFileDeletion(int modificationCount, bool hasDiskFile) =>
        HasPending(modificationCount) && !deletedForCleanup && hasDiskFile;

    internal bool RestoreDeletedFile(int modificationCount) =>
        deletedForCleanup && !HasPending(modificationCount) && (emptyFileRemoval?.Choice != EmptyFileChoice.Remove || emptyFileRemoval.Cancelled);

    internal bool HasRemovedDependency => removedDependency != null;

    internal void CancelIfModificationsPresent(int modificationCount) {
        if (emptyFileRemoval != null && modificationCount != 0) emptyFileRemoval.Cancelled = true;
    }

    internal void ResetAfterSave() {
        deletedForCleanup = false;
        removedDependency = null;
        if (emptyFileRemoval?.Choice == EmptyFileChoice.Keep) emptyFileRemoval.Cancelled = true;
    }

    internal static IReadOnlyList<string> UnknownContent(ScenePatchFile? document) {
        if (document == null) return Array.Empty<string>();
        var sourceMap = document.Root["sourceMap"] as JObject;
        return document.Root.Properties().Where(p => p.Name != "formatVersion" && p.Name != "sourceMap" && p.Name != "modifications")
            .Select(p => p.Path)
            .Concat(sourceMap?.Properties().Where(p => p.Name != "mapId").Select(p => p.Path) ?? Enumerable.Empty<string>())
            .ToArray();
    }

    internal Outcome RunBatch(string name, Func<Outcome> remove, Action<Action, string> registerPatchAction, Action rollbackSteps) {
        var actions = new List<Action>();
        removalActions = actions;
        Outcome removed;
        try { removed = remove(); }
        finally { removalActions = null; }
        if (!removed.Applied) {
            if (actions.Count > 0) RunRemovalActions(actions);
            rollbackSteps();
            return removed;
        }
        if (actions.Count > 0) registerPatchAction(() => ReplayBatch(name, actions, registerPatchAction), name);
        return removed;
    }

    void ReplayBatch(string name, List<Action> actions, Action<Action, string> registerPatchAction) {
        var inverse = RunRemovalActions(actions);
        registerPatchAction(() => ReplayBatch(name, inverse, registerPatchAction), name);
    }

    internal Outcome ApplyRemoval(EmptyFileChoice choice, string name, Func<Outcome> remove, Func<int> versionGeneration, Action<Action, string> registerPatchAction, Action? rollbackSteps = null) {
        var prior = emptyFileRemoval;
        var actions = new List<Action>();
        removalActions = actions;
        Outcome outcome;
        try { outcome = remove(); }
        finally { removalActions = null; }
        if (!outcome.Applied) {
            if (actions.Count > 0) RunRemovalActions(actions);
            rollbackSteps?.Invoke();
            return outcome;
        }
        emptyFileRemoval = new EmptyFileRemoval { Choice = choice };
        var generation = versionGeneration();
        registerPatchAction(() => ReplayRemoval(name, actions, prior, generation, versionGeneration, registerPatchAction), name);
        return outcome;
    }

    List<Action> RunRemovalActions(List<Action> actions) {
        var inverse = new List<Action>();
        removalActions = inverse;
        try {
            for (var i = actions.Count - 1; i >= 0; i--) actions[i]();
        } finally { removalActions = null; }
        return inverse;
    }

    void ReplayRemoval(string name, List<Action> actions, EmptyFileRemoval? prior, int generation, Func<int> versionGeneration, Action<Action, string> registerPatchAction) {
        var inverse = RunRemovalActions(actions);
        var current = emptyFileRemoval;
        if (versionGeneration() == generation) {
            emptyFileRemoval = prior;
            if (prior != null && !deletedForCleanup) prior.Completed = false;
        }
        registerPatchAction(() => ReplayRemoval(name, inverse, current, generation, versionGeneration, registerPatchAction), name);
    }

    internal void CancelIfFileChanged(int modificationCount, string? text, Func<string?, bool> changedOutside) {
        if (HasPending(modificationCount) && changedOutside(text)) CancelPending(modificationCount);
    }

    internal void CancelPending(int modificationCount) {
        if (HasPending(modificationCount) && emptyFileRemoval != null) emptyFileRemoval.Cancelled = true;
    }

    internal void SaveCleanup(int modificationCount, string? infoText, bool hasDiskFile, Func<string?, bool> changedOutside, Action checkFileVersion, Action<string> addWritten, Action clearSavedText, Action<string?> setInfoText) {
        if (!HasPending(modificationCount)) return;
        if (!deletedForCleanup) {
            try {
                var fresh = ReadCleanupInfo();
                if (String.Equals(infoText, fresh, StringComparison.Ordinal)) DependencyMetadata.Remove(fresh, patcherId, out _);
                CancelIfFileChanged(modificationCount, storage.ReadScenePatchFile(), changedOutside);
                if (!HasPending(modificationCount)) {
                    checkFileVersion();
                    throw new InvalidOperationException("The patcher canceled removal because the scene patch file changed outside scene patch editing.");
                }
                if (hasDiskFile) { storage.DeleteScenePatchFile(); addWritten(PatchEditingSession.PatchData); }
                deletedForCleanup = hasDiskFile;
                clearSavedText();
            } catch (Exception e) { throw new InvalidOperationException("The patcher couldn't remove the scene patch file. " + PatcherLog.Reason(e), e); }
        }
        try {
            var fresh = ReadCleanupInfo();
            if (String.Equals(infoText, fresh, StringComparison.Ordinal)) {
                var next = DependencyMetadata.Remove(fresh, patcherId, out var removed);
                if (next != null) { storage.WriteModInfo(next); setInfoText(next); removedDependency = removed; addWritten(PatchEditingSession.Metadata); }
            }
            if (emptyFileRemoval != null) emptyFileRemoval.Completed = true;
        } catch (Exception e) { throw new InvalidOperationException("The patcher couldn't remove the Scene Patcher dependency. " + PatcherLog.Reason(e), e); }
    }

    string? ReadCleanupInfo() {
        try { return storage.ReadModInfo(); }
        catch (System.IO.IOException) { return null; }
        catch (System.Text.DecoderFallbackException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    internal void RestoreDependency(Action<string> addWritten, Action<string?> setInfoText) {
        try {
            var fresh = storage.ReadModInfo();
            var next = DependencyMetadata.Restore(fresh, patcherId, removedDependency!);
            if (next != null) { storage.WriteModInfo(next); addWritten(PatchEditingSession.Metadata); }
            setInfoText(next ?? fresh);
            removedDependency = null;
        } catch (Exception e) { throw new InvalidOperationException("The patcher couldn't restore the Scene Patcher dependency. " + PatcherLog.Reason(e), e); }
    }
}
