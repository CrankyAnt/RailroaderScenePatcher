// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles;

public enum EmptyFileChoice
{
    Remove,
    Keep,
    Cancel,
}

internal sealed class EmptyFileCleanupCoordinator(IStorage storage, PatcherRequirement requirement)
{
    sealed class EmptyFileRemoval
    {
        internal EmptyFileChoice Choice;
        internal bool Cancelled,
            Completed;
    }

    EmptyFileRemoval? emptyFileRemoval;
    List<Action>? removalActions;
    bool deletedForCleanup;
    string? removedDependency;

    internal bool TryCaptureAction(Action action)
    {
        if (removalActions == null)
            return false;
        removalActions.Add(action);
        return true;
    }

    internal bool CanOffer(bool canChoose, int modificationCount, bool hasDiskFile) =>
        canChoose && modificationCount == 0 && hasDiskFile && !HasPending(modificationCount);

    internal bool HasPending(int modificationCount) =>
        modificationCount == 0
        && emptyFileRemoval?.Choice == EmptyFileChoice.Remove
        && !emptyFileRemoval.Cancelled
        && !emptyFileRemoval.Completed;

    internal bool KeepNewEmptyFile(int modificationCount, bool hasDiskFile) =>
        modificationCount == 0
        && !hasDiskFile
        && emptyFileRemoval?.Choice == EmptyFileChoice.Keep
        && !emptyFileRemoval.Cancelled;

    internal bool PendingFileDeletion(int modificationCount, bool hasDiskFile) =>
        HasPending(modificationCount) && !deletedForCleanup && hasDiskFile;

    internal bool RestoreDeletedFile(int modificationCount) =>
        deletedForCleanup
        && !HasPending(modificationCount)
        && (emptyFileRemoval?.Choice != EmptyFileChoice.Remove || emptyFileRemoval.Cancelled);

    internal string? RemovedDependency => removedDependency;

    internal void CancelIfModificationsPresent(int modificationCount)
    {
        if (emptyFileRemoval != null && modificationCount != 0)
            emptyFileRemoval.Cancelled = true;
    }

    internal void ResetAfterSave()
    {
        deletedForCleanup = false;
        removedDependency = null;
        if (emptyFileRemoval?.Choice == EmptyFileChoice.Keep)
            emptyFileRemoval.Cancelled = true;
    }

    internal static IReadOnlyList<string> UnknownContent(ScenePatchFile? document)
    {
        if (document == null)
            return Array.Empty<string>();
        var sourceMap = document.Root["sourceMap"] as JObject;
        return document
            .Root.Properties()
            .Where(p => p.Name != "formatVersion" && p.Name != "sourceMap" && p.Name != "modifications")
            .Select(p => p.Path)
            .Concat(
                sourceMap?.Properties().Where(p => p.Name != "mapId").Select(p => p.Path) ?? Enumerable.Empty<string>()
            )
            .ToArray();
    }

    internal Outcome RunBatch(
        string name,
        Func<Outcome> remove,
        Action<Action, string, IReadOnlyList<Action>> registerPatchAction,
        Action rollbackSteps
    )
    {
        var actions = new List<Action>();
        removalActions = actions;
        Outcome removed;
        try
        {
            removed = remove();
        }
        finally
        {
            removalActions = null;
        }
        if (!removed.Applied)
        {
            if (actions.Count > 0)
                RunRemovalActions(actions);
            rollbackSteps();
            return removed;
        }
        if (actions.Count > 0)
            registerPatchAction(() => ReplayBatch(name, actions, registerPatchAction), name, actions);
        return removed;
    }

    void ReplayBatch(
        string name,
        List<Action> actions,
        Action<Action, string, IReadOnlyList<Action>> registerPatchAction
    )
    {
        var inverse = RunRemovalActions(actions);
        registerPatchAction(() => ReplayBatch(name, inverse, registerPatchAction), name, inverse);
    }

    internal Outcome ApplyRemoval(
        EmptyFileChoice choice,
        string name,
        Func<Outcome> remove,
        Func<int> versionGeneration,
        Action<Action, string, IReadOnlyList<Action>> registerPatchAction,
        Action? rollbackSteps = null
    )
    {
        var prior = emptyFileRemoval;
        var actions = new List<Action>();
        removalActions = actions;
        Outcome outcome;
        try
        {
            outcome = remove();
        }
        finally
        {
            removalActions = null;
        }
        if (!outcome.Applied)
        {
            if (actions.Count > 0)
                RunRemovalActions(actions);
            rollbackSteps?.Invoke();
            return outcome;
        }
        emptyFileRemoval = new EmptyFileRemoval { Choice = choice };
        var generation = versionGeneration();
        registerPatchAction(
            () => ReplayRemoval(name, actions, prior, generation, versionGeneration, registerPatchAction),
            name,
            actions
        );
        return outcome;
    }

    List<Action> RunRemovalActions(List<Action> actions)
    {
        var inverse = new List<Action>();
        removalActions = inverse;
        try
        {
            for (var i = actions.Count - 1; i >= 0; i--)
                actions[i]();
        }
        finally
        {
            removalActions = null;
        }
        return inverse;
    }

    void ReplayRemoval(
        string name,
        List<Action> actions,
        EmptyFileRemoval? prior,
        int generation,
        Func<int> versionGeneration,
        Action<Action, string, IReadOnlyList<Action>> registerPatchAction
    )
    {
        var inverse = RunRemovalActions(actions);
        var current = emptyFileRemoval;
        if (versionGeneration() == generation)
        {
            emptyFileRemoval = prior;
            if (prior != null && !deletedForCleanup)
                prior.Completed = false;
        }
        registerPatchAction(
            () => ReplayRemoval(name, inverse, current, generation, versionGeneration, registerPatchAction),
            name,
            inverse
        );
    }

    internal void CancelIfFileChanged(int modificationCount, string? text, Func<string?, bool> changedOutside)
    {
        if (HasPending(modificationCount) && changedOutside(text))
            CancelPending(modificationCount);
    }

    internal void CancelPending(int modificationCount)
    {
        if (HasPending(modificationCount) && emptyFileRemoval != null)
            emptyFileRemoval.Cancelled = true;
    }

    internal readonly struct CleanupResult(bool cancelledByExternalChange, bool fileDeleted, bool requirementRemoved)
    {
        internal bool CancelledByExternalChange => cancelledByExternalChange;
        internal bool FileDeleted => fileDeleted;
        internal bool RequirementRemoved => requirementRemoved;
    }

    internal CleanupResult RemoveFileAndRequirement(
        int modificationCount,
        bool hasDiskFile,
        Func<string?, bool> changedOutside
    )
    {
        try
        {
            CancelIfFileChanged(modificationCount, storage.ReadScenePatchFile(), changedOutside);
        }
        catch (Exception e)
        {
            throw FileNotRemoved(e);
        }
        if (!HasPending(modificationCount))
            return new CleanupResult(cancelledByExternalChange: true, fileDeleted: false, requirementRemoved: false);
        string? removed;
        try
        {
            removed = requirement.Remove();
        }
        catch (Exception e)
        {
            throw new InvalidOperationException(RequirementNotRemoved + PatcherLog.Reason(e), e);
        }
        if (hasDiskFile)
        {
            try
            {
                storage.DeleteScenePatchFile();
            }
            catch (Exception e)
            {
                if (removed != null)
                    PutBack(removed);
                throw FileNotRemoved(e);
            }
            deletedForCleanup = true;
        }
        removedDependency = removed ?? removedDependency;
        if (emptyFileRemoval != null)
            emptyFileRemoval.Completed = true;
        return new CleanupResult(
            cancelledByExternalChange: false,
            fileDeleted: hasDiskFile,
            requirementRemoved: removed != null
        );
    }

    static InvalidOperationException FileNotRemoved(Exception e) =>
        new("The patcher couldn't remove the scene patch file. " + PatcherLog.Reason(e), e);

    internal const string RequirementNotRemoved = "The patcher couldn't remove the Scene Patcher dependency. ";

    void PutBack(string removed)
    {
        try
        {
            requirement.Restore(removed);
        }
        catch (Exception e)
        {
            PatcherLog.Warning("The patcher couldn't restore the Scene Patcher dependency.", e);
        }
    }

    internal bool RestoreDependency(string removed)
    {
        try
        {
            var written = requirement.Restore(removed);
            removedDependency = null;
            return written;
        }
        catch (Exception e)
        {
            throw new InvalidOperationException(
                "The patcher couldn't restore the Scene Patcher dependency. " + PatcherLog.Reason(e),
                e
            );
        }
    }
}
