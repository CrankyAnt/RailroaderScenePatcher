// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles;

public sealed class NotAppliedModification
{
    public NotAppliedModification(FailureKind kind, string reason)
    {
        Kind = kind;
        Reason = reason;
    }

    public FailureKind Kind { get; }
    public string Reason { get; }
}

internal sealed class AttemptFailure : InvalidOperationException
{
    internal AttemptFailure(
        FailureKind kind,
        string message,
        IReadOnlyList<string>? remaining = null,
        bool wasGuarded = false
    )
        : base(message)
    {
        Kind = kind;
        Remaining = remaining ?? Array.Empty<string>();
        WasGuarded = wasGuarded;
    }

    internal AttemptFailure(FailureKind kind, string prefix, Exception cause, IReadOnlyList<string>? remaining = null)
        : this(kind, prefix + PatcherLog.Reason(cause), remaining)
    {
        Reason = PatcherLog.Reason(cause);
    }

    internal bool WasGuarded { get; }
    internal FailureKind Kind { get; }
    internal IReadOnlyList<string> Remaining { get; }
    internal string? Reason { get; }
}

public static class RemainingState
{
    public static IReadOnlyList<string> Describe(ObjectState? before, Func<ObjectState> readNow, string? reason = null)
    {
        if (!String.IsNullOrEmpty(reason))
            PatcherLog.Debug(() => "Checking related changes after restoration: " + reason);
        ObjectState now;
        try
        {
            now = readNow();
        }
        catch (Exception e)
        {
            PatcherLog.Debug(() => "Reading the current settings after restoration: " + PatcherLog.Reason(e));
            return new[] { "The patcher couldn't read the object's current settings" };
        }
        if (before == null)
            return new[] { "The patcher couldn't read the settings before the edit, so it can't tell what changed" };
        var lines = ObjectStateFormatter.RemainingLines(before, now);
        if (lines.Count == 0)
            lines.Add(
                "The object's settings match their values before the edit. The patcher couldn't verify the related changes"
            );
        return lines;
    }
}

public sealed class Recovery
{
    readonly bool wasGuarded;
    readonly string? reason;

    internal Recovery(
        FailureKind kind,
        string problem,
        string? reason,
        string correction,
        IReadOnlyList<string> remaining,
        bool wasGuarded
    )
    {
        Kind = kind;
        Problem = problem;
        this.reason = reason;
        Correction = correction;
        Remaining = remaining;
        this.wasGuarded = wasGuarded;
    }

    public FailureKind Kind { get; }
    public string Problem { get; }
    public string Correction { get; }
    public IReadOnlyList<string> Remaining { get; }
    public string Heading
    {
        get
        {
            switch (Kind)
            {
                case FailureKind.Restored:
                    return "failed and was undone";
                case FailureKind.AwaitingOutput:
                    return wasGuarded ? "is waiting for terrain" : "was undone. The game is still regenerating terrain";
                case FailureKind.IncompleteCleanup:
                    return "failed. Cleanup is incomplete";
                case FailureKind.Blocked:
                    return "is blocked by incomplete cleanup";
                default:
                    return "refused";
            }
        }
    }

    public string Line(string action, string? problem = null)
    {
        var detail =
            Kind == FailureKind.Blocked
                ? ""
                : problem
                    ?? (
                        Kind is FailureKind.Restored or FailureKind.AwaitingOutput or FailureKind.IncompleteCleanup
                            ? reason
                            : null
                    )
                    ?? Problem;
        return action
            + " "
            + Heading
            + "."
            + (String.IsNullOrEmpty(detail) ? "" : " " + Sentence(detail))
            + (
                Remaining.Count == 0
                    ? ""
                    : " What remains: " + String.Join("; ", Remaining.Select(line => line.TrimEnd('.'))) + "."
            )
            + (String.IsNullOrEmpty(Correction) ? "" : " " + Correction);
    }

    static string Sentence(string? text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0)
            return text;
        text = Char.ToUpperInvariant(text[0]) + text.Substring(1);
        return text.EndsWith(".", StringComparison.Ordinal) ? text : text + ".";
    }
}

public static class RecoveryGuidance
{
    public const string DetectionAddition = "Detection addition";

    public static Recovery? For(Outcome? outcome)
    {
        if (outcome == null || outcome.Applied)
            return null;
        var problem =
            outcome.Error is { } error && !String.IsNullOrWhiteSpace(error)
                ? error
                : "the patcher has no reason for the failure";
        return new Recovery(
            outcome.Failure == FailureKind.None ? FailureKind.Refused : outcome.Failure,
            problem,
            outcome.Reason,
            Correction(outcome.Failure, outcome.RefusalKind),
            outcome.Remaining,
            outcome.WasGuarded
        );
    }

    static string Correction(FailureKind kind, RefusalKind refusal)
    {
        switch (kind)
        {
            case FailureKind.Restored:
                return "The scene patch file is unchanged. Fix the problem and try again.";
            case FailureKind.AwaitingOutput:
                return "Terrain output is still pending. Wait for the terrain to update before editing again, or click Retry on the Changes tab.";
            case FailureKind.IncompleteCleanup:
            case FailureKind.Blocked:
                return "Cleanup remains unverified. " + WindowGuidance.Recheck;
            case FailureKind.DependencyFailed:
                return "Correct the modification that this one depends on, then try again.";
        }
        switch (refusal)
        {
            case RefusalKind.AmbiguousTarget:
                return "Nothing changed. " + WindowGuidance.UseSpecificTarget;
            case RefusalKind.MissingTarget:
                return "Nothing changed. " + WindowGuidance.RefreshAndInspect;
            case RefusalKind.OutdatedTarget:
            case RefusalKind.ProtectedFile:
            case RefusalKind.InvalidId:
                return "Nothing changed.";
            case RefusalKind.ReloadRequired:
                return "";
            default:
                return "Nothing changed. Correct the problem and try again.";
        }
    }
}
