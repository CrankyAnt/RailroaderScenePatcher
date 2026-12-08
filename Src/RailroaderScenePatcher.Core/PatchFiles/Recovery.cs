// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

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
        // IncompleteCleanup keeps its own presentation because the object may still hold partial changes.
        public static bool ShowsAsNotApplied(FailureKind kind) => kind != FailureKind.None && kind != FailureKind.IncompleteCleanup;
    }
    public sealed class NotAppliedModification {
        public NotAppliedModification(FailureKind kind, string reason) {
            Kind = kind; Reason = reason;
        }
        public FailureKind Kind { get; }
        public string Reason { get; }
    }
    internal sealed class AttemptFailure : InvalidOperationException {
        internal AttemptFailure(FailureKind kind, string message, IReadOnlyList<string> remaining = null, bool wasGuarded = false) : base(message) {
            Kind = kind; Remaining = remaining ?? Array.Empty<string>(); WasGuarded = wasGuarded;
        }
        internal bool WasGuarded { get; }
        internal FailureKind Kind { get; }
        internal IReadOnlyList<string> Remaining { get; }
    }
    public static class RemainingState {
        // Reports per-setting diffs, or an uncertainty note when pre/post state couldn't be read or internal checks failed.
        public static IReadOnlyList<string> Describe(ObjectState before, Func<ObjectState> readNow, string reason = null) {
            ObjectState now;
            try { now = readNow(); }
            catch (Exception e) { return new[] { "The patcher couldn't read the object's current settings. Reason: " + PatcherLog.Reason(e) }; }
            if (before == null) return new[] { "The patcher couldn't read the settings before the edit, so it can't tell what changed" };
            var lines = ObjectStateFormatter.RemainingLines(before, now);
            if (lines.Count == 0) lines.Add("The object's settings match their values before the edit. The patcher couldn't verify the related changes" + (String.IsNullOrEmpty(reason) ? "" : ". Reason: " + reason));
            return lines;
        }
    }
    internal static class ObjectStateFormatter {
        static string Numbers(IReadOnlyList<double> values) => values == null ? "unknown" : String.Join(", ", values.Select(ShownNumber.Text));
        static string Activity(bool? active, string whenNull) => active == null ? whenNull : active.Value ? "Yes" : "No";
        static string Binding(MarkerBinding binding) => binding == null ? "none" : binding.IsDetached ? "detached" : binding.Location.Display;

        internal static List<string> RemainingLines(ObjectState before, ObjectState now) {
            var lines = new List<string>();
            var was = before.Placement; var placement = now?.Placement;
            if (was?.Position != null && !PlacementTolerance.SamePosition(was.Position, placement?.Position)) lines.Add("Position: now " + Numbers(placement?.Position) + ", before " + Numbers(was.Position));
            if (was?.Rotation != null && !PlacementTolerance.SameRotation(was.Rotation, placement?.Rotation)) lines.Add("Rotation differs from its value before the edit");
            if (was?.SeparatePart != null && was.SeparatePart != placement?.SeparatePart) lines.Add("Group membership differs from its value before the edit");
            if (before.Active != now?.Active) lines.Add("Enabled: now " + Activity(now?.Active, "group-driven") + ", before " + Activity(before.Active, "group-driven"));
            if (!MarkerBinding.Same(before.Marker, now?.Marker)) lines.Add("Track binding: now " + Binding(now?.Marker) + ", before " + Binding(before.Marker));
            if (before.PadLength != now?.PadLength) lines.Add("Pad length: now " + CrossingPadScene.DisplayLength(now?.PadLength) + ", before " + CrossingPadScene.DisplayLength(before.PadLength) + " m");
            if (before.MarkerId != null && before.MarkerId != now?.MarkerId) lines.Add("Marker ID: now " + (now?.MarkerId ?? "unknown") + ", before " + before.MarkerId);
            if (!CrossingCoverage.Same(before.Coverage, now?.Coverage)) lines.Add("Crossing coverage differs from its value before the edit");
            if (before.Segments != null && !ConstructionSegments.Same(before.Segments, now?.Segments)) lines.Add("Construction segments: now " + (now?.Segments?.Display ?? "none") + ", before " + before.Segments.Display);
            if (now?.Coverage?.Residue?.Count > 0) lines.Add("Owned spans still registered: " + String.Join(", ", now.Coverage.Residue));
            return lines;
        }

        internal static List<string> ChangeLines(ObjectState state, ObjectState before, Placement placement, bool added) {
            var lines = new List<string>();
            if (state == null) return lines;
            // The Changes tab says what the mod sets. Whether a track or ID still exists shows where it is edited, so no suffix here.
            const ReferenceStatus stored = ReferenceStatus.Stored;
            if (placement != null) {
                var was = before?.Placement;
                if (placement.Following != null) lines.Add("Placement: follows " + ReferenceReadout.FollowAnchor(placement.Following.Anchor, stored) + (was?.Position == null ? "" : "; was fixed at " + Numbers(was.Position)));
                else {
                    var moved = placement.Position != null && !PlacementTolerance.SamePosition(placement.Position, was?.Position);
                    var turned = placement.Rotation != null && !PlacementTolerance.SameRotation(placement.Rotation, was?.Rotation);
                    if (moved) lines.Add("Position: from " + Numbers(was?.Position) + " to " + Numbers(placement.Position));
                    if (turned) lines.Add("Rotation: changed");
                    if (!moved && !turned && !added) lines.Add("Placement: restored to its value without this mod");
                }
            }
            AddSettingLines(lines, state, before);
            if (state.Coverage != null) foreach (var circuit in state.Coverage.Circuits)
                lines.Add(ReferenceReadout.Circuit(circuit.Key, stored) + ": " + ReferenceReadout.Coverage(circuit.Value, _ => stored, _ => stored));
            return lines;
        }

        // A setting that matches its value before the mod, such as the own marker ID a mod object was built with, is no change.
        static void AddSettingLines(List<string> lines, ObjectState state, ObjectState before) {
            const ReferenceStatus stored = ReferenceStatus.Stored;
            bool Differs(Func<ObjectState, bool> same) => before == null || !same(before);
            void Add(string setting, string from, string to) => lines.Add($"{setting}: from {from} to {to}");
            string MarkerId(string id) => ReferenceReadout.Id(ReferenceKind.Marker, id, stored, captionNamesKind: true);
            var starter = state.Starter;
            var activity = state.Active.HasValue && Differs(was => was.Active == state.Active);
            var markerId = state.MarkerId != null && Differs(was => was.MarkerId == state.MarkerId);
            var padLength = state.PadLength != null && Differs(was => was.PadLength == state.PadLength);
            var binding = state.Marker != null && Differs(was => MarkerBinding.Same(was.Marker, state.Marker));
            var starterTrack = starter?.Track != null && Differs(was => MarkerBinding.Same(was.Starter?.Track, starter.Track));
            var starterWreck = starter?.Wreck != null && Differs(was => was.Starter?.Wreck == starter.Wreck);
            var segments = state.Segments != null && Differs(was => ConstructionSegments.Same(was.Segments, state.Segments));
            if (activity) {
                var from = before == null ? "unknown" : Activity(before.Active, "controlled by its track group");
                Add("Enabled", from, Activity(state.Active, "unknown"));
            }
            if (markerId) {
                var from = before?.MarkerId == null ? "Unknown" : MarkerId(before.MarkerId);
                Add("Marker ID", from, MarkerId(state.MarkerId));
            }
            if (padLength) {
                var to = CrossingPadScene.DisplayLength(state.PadLength);
                Add("Pad length", CrossingPadScene.DisplayLength(before?.PadLength), $"{to} m");
            }
            if (binding) {
                var from = ReferenceReadout.Binding(before?.Marker, stored);
                Add("Track binding", from, ReferenceReadout.Binding(state.Marker, stored));
            }
            if (starterTrack) {
                var from = ReferenceReadout.Binding(before?.Starter?.Track, stored);
                Add("Track location", from, ReferenceReadout.Binding(starter.Track, stored));
            }
            if (starterWreck) Add("Start derailed", Activity(before?.Starter?.Wreck, "unknown"), Activity(starter.Wreck, "unknown"));
            if (segments) {
                var from = ReferenceReadout.Segments(before?.Segments, stored);
                Add("Construction segments", from, ReferenceReadout.Segments(state.Segments, stored));
            }
        }
    }
    public sealed class Recovery {
        readonly bool wasGuarded;
        internal Recovery(FailureKind kind, string problem, string correction, IReadOnlyList<string> remaining, bool wasGuarded) {
            Kind = kind; Problem = problem; Correction = correction; Remaining = remaining; this.wasGuarded = wasGuarded;
        }
        public FailureKind Kind { get; }
        public string Problem { get; }
        public string Correction { get; }
        public IReadOnlyList<string> Remaining { get; }
        public string Heading {
            get {
                switch (Kind) {
                    case FailureKind.Restored: return "failed and was undone";
                    case FailureKind.AwaitingOutput: return wasGuarded ? "is waiting for terrain" : "was undone. The game is still regenerating terrain";
                    case FailureKind.IncompleteCleanup: return "failed. Cleanup is incomplete";
                    case FailureKind.Blocked: return "is blocked by incomplete cleanup";
                    default: return "refused";
                }
            }
        }
        // Strips internal "Reason: " prefix on restored/incomplete outcomes and formats Remaining lines.
        public string Line(string action, string problem = null) {
            var detail = Kind == FailureKind.Blocked ? "" : problem ?? Problem;
            if (Kind == FailureKind.Restored || Kind == FailureKind.AwaitingOutput || Kind == FailureKind.IncompleteCleanup) {
                const string reason = " Reason: ";
                var start = detail.IndexOf(reason, StringComparison.Ordinal);
                if (start >= 0) detail = detail.Substring(start + reason.Length);
            }
            return action + " " + Heading + "." + (String.IsNullOrEmpty(detail) ? "" : " " + Sentence(detail)) +
                (Remaining.Count == 0 ? "" : " What remains: " + String.Join("; ", Remaining.Select(line => line.TrimEnd('.'))) + ".") +
                (String.IsNullOrEmpty(Correction) ? "" : " " + Correction);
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
            return new Recovery(outcome.Failure == FailureKind.None ? FailureKind.Refused : outcome.Failure, problem, Correction(outcome.Failure, problem), outcome.Remaining, outcome.WasGuarded);
        }
        // Maps FailureKind and known refusal patterns to the matching WindowGuidance action.
        static string Correction(FailureKind kind, string problem) {
            switch (kind) {
                case FailureKind.Restored: return "The scene patch file is unchanged. Correct the cause and try again.";
                case FailureKind.AwaitingOutput: return "Terrain output is still pending. Wait for the terrain to update before editing again, or click Retry on the Changes tab.";
                case FailureKind.IncompleteCleanup:
                case FailureKind.Blocked: return "Cleanup remains unverified. " + WindowGuidance.Recheck;
                case FailureKind.DependencyFailed: return "Correct the modification that this one depends on, then try again.";
            }
            if (Mentions(problem, "Target changed", "inspected", "refresh", "Inspect")) return "Nothing changed. Click Refresh, inspect the object again, then repeat the action.";
            // TargetMissing/TargetAmbiguous already state the problem; append only the action.
            if (Mentions(problem, TargetResolution.TargetAmbiguous)) return "Nothing changed. " + WindowGuidance.UseSpecificTarget;
            if (Mentions(problem, "resolve uniquely", TargetResolution.TargetMissing)) return "Nothing changed. Click Refresh, then inspect the object again.";
            if (Mentions(problem, "protected from overwrite")) return "Nothing changed. This scene patch file cannot be overwritten.";
            if (Mentions(problem, "Reload before", "Reload the Map Editor before")) return "";
            // ReplacementMarkerIds refusals already state the fix; ReplacementMarkerIdTests pins them.
            if (Mentions(problem, "Choose an ID", "Choose another ID", "Remove the space", "Enter an ID")) return "Nothing changed.";
            return "Nothing changed. Correct the problem and try again.";
        }
        static bool Mentions(string text, params string[] words) => words.Any(w => text.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
    }
}
