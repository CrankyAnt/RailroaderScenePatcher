// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Text;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles;

public enum RequirementProblem
{
    None,
    Missing,
    Unreadable,
}

internal sealed class PatcherRequirement(IStorage storage, string patcherId)
{
    string? known;

    internal RequirementProblem Problem { get; private set; }
    internal string? UnreadableReason { get; private set; }

    internal void Check(bool needed)
    {
        Problem = RequirementProblem.None;
        UnreadableReason = null;
        try
        {
            var info = storage.ReadModInfo();
            if (DependencyMetadata.Lists(info, patcherId) || !needed)
                known = info;
            else
                Problem = RequirementProblem.Missing;
        }
        catch (Exception e)
        {
            if (!needed)
                return;
            Problem = RequirementProblem.Unreadable;
            UnreadableReason =
                e is DecoderFallbackException ? "The mod's Info.json is not valid UTF-8 text" : PatcherLog.Reason(e);
        }
    }

    internal bool Outstanding(string minimum)
    {
        try
        {
            return DependencyMetadata.Raise(known, patcherId, minimum) != null;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    internal void CheckRaise(string minimum) => DependencyMetadata.Raise(storage.ReadModInfo(), patcherId, minimum);

    internal void CheckRemove() => DependencyMetadata.Remove(storage.ReadModInfo(), patcherId, out _);

    internal bool Raise(string minimum) => Change(info => DependencyMetadata.Raise(info, patcherId, minimum));

    internal bool Restore(string entry) => Change(info => DependencyMetadata.Restore(info, patcherId, entry));

    internal string? Remove()
    {
        string? removed = null;
        Change(info => DependencyMetadata.Remove(info, patcherId, out removed));
        return removed;
    }

    bool Change(Func<string?, string?> change)
    {
        var fresh = storage.ReadModInfo();
        var next = change(fresh);
        if (next != null)
            storage.WriteModInfo(next);
        known = next ?? fresh;
        return next != null;
    }
}
