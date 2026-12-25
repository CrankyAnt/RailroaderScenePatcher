// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

namespace RailroaderScenePatcher.Core.PatchFiles;

public enum FailureKind
{
    None,
    Refused,
    DependencyFailed,
    Restored,
    AwaitingOutput,
    IncompleteCleanup,
    Blocked,
    AlreadyFailed,
}

public static class FailureLabels
{
    public static string Of(FailureKind kind)
    {
        switch (kind)
        {
            case FailureKind.Refused:
                return "Refused";
            case FailureKind.DependencyFailed:
                return "Not applied because a dependency failed";
            case FailureKind.Restored:
                return "Failed and restored";
            case FailureKind.AwaitingOutput:
                return "Failed and waiting for terrain output";
            case FailureKind.IncompleteCleanup:
                return "Failed with incomplete cleanup";
            case FailureKind.Blocked:
                return "Blocked by an incomplete cleanup";
            case FailureKind.AlreadyFailed:
                return "Already failed in this load";
            default:
                return "Not applied";
        }
    }

    public static bool ShowsAsNotApplied(FailureKind kind) =>
        kind != FailureKind.None && kind != FailureKind.IncompleteCleanup;
}
