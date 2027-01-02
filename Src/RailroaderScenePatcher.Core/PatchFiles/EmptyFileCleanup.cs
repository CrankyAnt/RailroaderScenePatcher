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

internal sealed class EmptyFileCleanupCoordinator(IStorage storage, InfoDependencies dependency, EditBatch batch)
{
    sealed class EmptyFileRemoval
    {
        internal EmptyFileChoice Choice;
        internal bool Cancelled,
            Completed;
    }

    EmptyFileRemoval? emptyFileRemoval;
    bool deletedForCleanup;
    string? removedDependency;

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
        var (outcome, actions) = batch.Run(remove, rollbackSteps);
        if (!outcome.Applied)
            return outcome;
        emptyFileRemoval = new EmptyFileRemoval { Choice = choice };
        var generation = versionGeneration();
        registerPatchAction(
            () => ReplayRemoval(name, actions, prior, generation, versionGeneration, registerPatchAction),
            name,
            actions
        );
        return outcome;
    }

    void ReplayRemoval(
        string name,
        IReadOnlyList<Action> actions,
        EmptyFileRemoval? prior,
        int generation,
        Func<int> versionGeneration,
        Action<Action, string, IReadOnlyList<Action>> registerPatchAction
    )
    {
        var inverse = batch.Reverse(actions);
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

    internal void RemoveFileAndDependency(bool hasDiskFile, Action dependencyRemoved)
    {
        string? removed;
        try
        {
            removed = dependency.Remove();
        }
        catch (Exception e)
        {
            throw new InvalidOperationException(DependencyNotRemoved + PatcherLog.Reason(e), e);
        }
        if (hasDiskFile)
        {
            try
            {
                storage.DeleteScenePatchFile();
            }
            catch (Exception e)
            {
                if (removed == null || PutBack(removed))
                    throw new InvalidOperationException(
                        "The patcher couldn't remove the scene patch file. " + PatcherLog.Reason(e),
                        e
                    );
                removedDependency = removed;
                dependencyRemoved();
                throw new InvalidOperationException(
                    "The patcher couldn't remove the scene patch file, and Info.json no longer lists Scene Patcher as a required mod. "
                        + PatcherLog.Reason(e),
                    e
                );
            }
            deletedForCleanup = true;
        }
        if (removed != null)
        {
            removedDependency = removed;
            dependencyRemoved();
        }
        if (emptyFileRemoval != null)
            emptyFileRemoval.Completed = true;
    }

    internal const string DependencyNotRemoved = "The patcher couldn't remove the Scene Patcher dependency. ";

    bool PutBack(string removed)
    {
        try
        {
            dependency.Restore(removed);
            return true;
        }
        catch (Exception e)
        {
            PatcherLog.Warning("The patcher couldn't restore the Scene Patcher dependency.", e);
            return false;
        }
    }

    internal bool RestoreDependency(string removed)
    {
        try
        {
            var written = dependency.Restore(removed);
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
