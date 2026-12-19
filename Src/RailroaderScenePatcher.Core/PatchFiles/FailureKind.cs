// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

namespace RailroaderScenePatcher.Core.PatchFiles;

public enum FailureKind {
    None,
    /// <summary>Refused before mutation; the scene and the file stay unchanged.</summary>
    Refused,
    /// <summary>Skipped because a prerequisite modification failed.</summary>
    DependencyFailed,
    /// <summary>The mutation failed; the captured state was restored and verified.</summary>
    Restored,
    /// <summary>Waiting for terrain regeneration, not an incomplete cleanup; needs no Recheck.</summary>
    AwaitingOutput,
    /// <summary>The restoration couldn't be verified; the target stays blocked until Recheck or a reload.</summary>
    IncompleteCleanup,
    /// <summary>Refused because of an earlier unverified cleanup on this target.</summary>
    Blocked,
    /// <summary>Failed earlier in this load attempt; skipped until the next load.</summary>
    AlreadyFailed
}
public static class FailureLabels {
    public static string Of(FailureKind kind) {
        switch (kind) {
            case FailureKind.Refused: return "Refused";
            case FailureKind.DependencyFailed: return "Not applied because a dependency failed";
            case FailureKind.Restored: return "Failed and restored";
            case FailureKind.AwaitingOutput: return "Failed and waiting for terrain output";
            case FailureKind.IncompleteCleanup: return "Failed with incomplete cleanup";
            case FailureKind.Blocked: return "Blocked by an incomplete cleanup";
            case FailureKind.AlreadyFailed: return "Already failed in this load";
            default: return "Not applied";
        }
    }
    public static bool ShowsAsNotApplied(FailureKind kind) => kind != FailureKind.None && kind != FailureKind.IncompleteCleanup;
}
