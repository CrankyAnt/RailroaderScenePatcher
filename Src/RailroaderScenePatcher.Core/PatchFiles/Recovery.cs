// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles {
    public enum FailureKind {
        None,
        // Refused before mutation; scene and file remain unchanged.
        Refused,
        // Skipped because a prerequisite modification failed.
        DependencyFailed,
        // Mutation failed; captured state was restored and verified.
        Restored,
        // Waiting on terrain regeneration, not incomplete cleanup; needs no Recheck.
        AwaitingOutput,
        // Restoration could not be verified; target stays blocked until Recheck or reload.
        IncompleteCleanup,
        // Refused due to an earlier unverified cleanup on this target.
        Blocked,
        // Failed earlier in this load attempt; skipped until next load.
        AlreadyFailed
    }
    public static class FailureLabels {
        public static string Of(FailureKind kind) => kind switch {
            FailureKind.Refused => "Refused",
            FailureKind.DependencyFailed => "Not applied because a dependency failed",
            FailureKind.Restored => "Failed and restored",
            FailureKind.AwaitingOutput => "Failed and waiting for terrain output",
            FailureKind.IncompleteCleanup => "Failed with incomplete cleanup",
            FailureKind.Blocked => "Blocked by an incomplete cleanup",
            FailureKind.AlreadyFailed => "Already failed in this load",
            _ => "Not applied"
        };
        // IncompleteCleanup keeps its own presentation because the object may still hold partial changes.
        public static bool ShowsAsNotApplied(FailureKind kind) => kind != FailureKind.None && kind != FailureKind.IncompleteCleanup;
    }
    public sealed class NotAppliedModification {
        public NotAppliedModification(FailureKind kind, string reason) => (Kind, Reason) = (kind, reason);
        public FailureKind Kind { get; }
        public string Reason { get; }
    }
    internal sealed class AttemptFailure : InvalidOperationException {
        internal AttemptFailure(FailureKind kind, string message, IReadOnlyList<string> remaining = null, bool wasGuarded = false)
            : base(message) => (Kind, Remaining, WasGuarded) = (kind, remaining ?? Array.Empty<string>(), wasGuarded);
        internal bool WasGuarded { get; }
        internal FailureKind Kind { get; }
        internal IReadOnlyList<string> Remaining { get; }
    }
    public sealed class Recovery {
        const string ReasonPrefix = " Reason: ";
        readonly bool wasGuarded;
        internal Recovery(FailureKind kind, string problem, string correction, IReadOnlyList<string> remaining, bool wasGuarded) =>
            (Kind, Problem, Correction, Remaining, this.wasGuarded) = (kind, problem, correction, remaining, wasGuarded);
        public FailureKind Kind { get; }
        public string Problem { get; }
        public string Correction { get; }
        public IReadOnlyList<string> Remaining { get; }
        public string Heading => Kind switch {
            FailureKind.Restored => "failed and was undone",
            FailureKind.AwaitingOutput => wasGuarded ? "is waiting for terrain" : "was undone. The game is still regenerating terrain",
            FailureKind.IncompleteCleanup => "failed. Cleanup is incomplete",
            FailureKind.Blocked => "is blocked by incomplete cleanup",
            _ => "refused"
        };
        // Strips internal "Reason: " prefix on restored/incomplete outcomes and formats Remaining lines.
        public string Line(string action, string problem = null) {
            var detail = Kind == FailureKind.Blocked ? "" : problem ?? Problem;
            if (Kind is FailureKind.Restored or FailureKind.AwaitingOutput or FailureKind.IncompleteCleanup) {
                var start = detail.IndexOf(ReasonPrefix, StringComparison.Ordinal);
                if (start >= 0) detail = detail.Substring(start + ReasonPrefix.Length);
            }
            var problemText = String.IsNullOrEmpty(detail) ? "" : " " + Sentence(detail);
            var remaining = Remaining.Count == 0 ? "" : $" What remains: {String.Join("; ", Remaining.Select(l => l.TrimEnd('.')))}.";
            var correction = String.IsNullOrEmpty(Correction) ? "" : " " + Correction;
            return $"{action} {Heading}.{problemText}{remaining}{correction}";
        }
        static string Sentence(string text) {
            text = (text ?? "").Trim();
            if (text.Length == 0) return text;
            text = Char.ToUpperInvariant(text[0]) + text.Substring(1);
            return text.EndsWith(".", StringComparison.Ordinal) ? text : text + ".";
        }
    }
    public static class RecoveryGuidance {
        public const string DetectionAddition = "Detection addition";
        public static Recovery For(Outcome outcome) {
            if (outcome == null || outcome.Applied) return null;
            var problem = String.IsNullOrWhiteSpace(outcome.Error) ? "the patcher has no reason for the failure" : outcome.Error;
            var kind = outcome.Failure == FailureKind.None ? FailureKind.Refused : outcome.Failure;
            return new Recovery(kind, problem, Correction(outcome.Failure, problem), outcome.Remaining, outcome.WasGuarded);
        }
        // Maps FailureKind and known refusal patterns to the matching WindowGuidance action.
        static string Correction(FailureKind kind, string problem) => kind switch {
            FailureKind.Restored => "The scene patch file is unchanged. Correct the cause and try again.",
            FailureKind.AwaitingOutput =>
                "Terrain output is still pending. Wait for the terrain to update before editing again, or click Retry on the Changes tab.",
            FailureKind.IncompleteCleanup or FailureKind.Blocked => "Cleanup remains unverified. " + WindowGuidance.Recheck,
            FailureKind.DependencyFailed => "Correct the modification that this one depends on, then try again.",
            _ => RefusalCorrection(problem)
        };
        static string RefusalCorrection(string problem) {
            if (Mentions(problem, "Target changed", "inspected", "refresh", "Inspect"))
                return "Nothing changed. Click Refresh, inspect the object again, then repeat the action.";
            // TargetMissing/TargetAmbiguous already state the problem; append only the action.
            if (Mentions(problem, TargetResolution.TargetAmbiguous)) return "Nothing changed. " + WindowGuidance.UseSpecificTarget;
            if (Mentions(problem, "resolve uniquely", TargetResolution.TargetMissing))
                return "Nothing changed. Click Refresh, then inspect the object again.";
            if (Mentions(problem, "protected from overwrite")) return "Nothing changed. This scene patch file cannot be overwritten.";
            if (Mentions(problem, "Reload before", "Reload the Map Editor before")) return "";
            // ReplacementMarkerIds refusals already state the fix; ReplacementMarkerIdTests pins them.
            if (Mentions(problem, "Choose an ID", "Choose another ID", "Remove the space", "Enter an ID")) return "Nothing changed.";
            return "Nothing changed. Correct the problem and try again.";
        }
        static bool Mentions(string text, params string[] words) =>
            words.Any(w => text.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
    }
}
