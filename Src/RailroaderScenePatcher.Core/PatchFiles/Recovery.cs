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
            catch (Exception e) { return new[] { "The object's current state could not be read. Every setting is uncertain. Reason: " + PatcherLog.Reason(e) }; }
            if (before == null) return new[] { "The state before the attempt could not be read. No comparison is possible, so every setting is uncertain" };
            var lines = ObjectStateFormatter.RemainingLines(before, now);
            if (lines.Count == 0) lines.Add("The settings match their values before the attempt. The patcher could not verify the related changes" + (String.IsNullOrEmpty(reason) ? "" : ". Reason: " + reason));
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
            if (was?.Position != null && !PatchEditingSession.SamePosition(was.Position, placement?.Position)) lines.Add("Position: now " + Numbers(placement?.Position) + ", before " + Numbers(was.Position));
            if (was?.Rotation != null && !PatchEditingSession.SameRotation(was.Rotation, placement?.Rotation)) lines.Add("Rotation: does not match its value before the attempt");
            if (was?.SeparatePart != null && was.SeparatePart != placement?.SeparatePart) lines.Add("Group membership: does not match its value before the attempt");
            if (before.Active != now?.Active) lines.Add("Enabled: now " + Activity(now?.Active, "group-driven") + ", before " + Activity(before.Active, "group-driven"));
            if (!MarkerBinding.Same(before.Marker, now?.Marker)) lines.Add("Track binding: now " + Binding(now?.Marker) + ", before " + Binding(before.Marker));
            if (before.PadLength != now?.PadLength) lines.Add("Pad length: now " + CrossingPadScene.DisplayLength(now?.PadLength) + ", before " + CrossingPadScene.DisplayLength(before.PadLength) + " m");
            if (before.MarkerId != null && before.MarkerId != now?.MarkerId) lines.Add("Marker ID: now " + (now?.MarkerId ?? "unknown") + ", before " + before.MarkerId);
            if (!CrossingCoverage.Same(before.Coverage, now?.Coverage)) lines.Add("Crossing coverage: does not match its value before the attempt");
            if (before.Segments != null && !ConstructionSegments.Same(before.Segments, now?.Segments)) lines.Add("Construction segments: now " + (now?.Segments?.Display ?? "none") + ", before " + before.Segments.Display);
            if (now?.Coverage?.Residue?.Count > 0) lines.Add("Owned spans still registered: " + String.Join(", ", now.Coverage.Residue));
            return lines;
        }

        internal static List<string> ChangeLines(ObjectState state, ObjectState before, Placement placement, bool added) {
            var lines = new List<string>();
            if (state == null) return lines;
            const ReferenceStatus stored = ReferenceStatus.Unverified;
            if (placement != null) {
                var was = before?.Placement;
                if (placement.Following != null) lines.Add("Placement: follows " + ReferenceReadout.Anchor(placement.Following.Anchor, stored) + (was?.Position == null ? "" : "; was fixed at " + Numbers(was.Position)));
                else {
                    var moved = placement.Position != null && !PatchEditingSession.SamePosition(placement.Position, was?.Position);
                    var turned = placement.Rotation != null && !PatchEditingSession.SameRotation(placement.Rotation, was?.Rotation);
                    if (moved) lines.Add("Position: from " + Numbers(was?.Position) + " to " + Numbers(placement.Position));
                    if (turned) lines.Add("Rotation: changed");
                    if (!moved && !turned && !added) lines.Add("Placement: set to the placement the object has without this mod");
                }
            }
            if (state.Active.HasValue) lines.Add("Enabled: from " + (before == null ? "unknown" : Activity(before.Active, "controlled by its track group")) + " to " + Activity(state.Active, "unknown"));
            if (state.MarkerId != null) lines.Add("Marker ID: from " + (before?.MarkerId == null ? "Unknown" : ReferenceReadout.Id(ReferenceKind.Marker, before.MarkerId, stored, captionNamesKind: true))
                + " to " + ReferenceReadout.Id(ReferenceKind.Marker, state.MarkerId, stored, captionNamesKind: true));
            if (state.PadLength != null) lines.Add("Pad length: from " + CrossingPadScene.DisplayLength(before?.PadLength) + " to " + CrossingPadScene.DisplayLength(state.PadLength) + " m");
            if (state.Marker != null) lines.Add("Track binding: from " + ReferenceReadout.Binding(before?.Marker, stored) + " to " + ReferenceReadout.Binding(state.Marker, stored));
            if (state.Starter?.Track != null) lines.Add("Track location: from " + ReferenceReadout.Binding(before?.Starter?.Track, stored) + " to " + ReferenceReadout.Binding(state.Starter.Track, stored));
            if (state.Starter?.Wreck != null) lines.Add("Start derailed: from " + Activity(before?.Starter?.Wreck, "unknown") + " to " + Activity(state.Starter.Wreck, "unknown"));
            if (state.Segments != null) lines.Add("Construction segments: from " + ReferenceReadout.Segments(before?.Segments, stored) + " to " + ReferenceReadout.Segments(state.Segments, stored));
            if (state.Coverage != null) foreach (var circuit in state.Coverage.Circuits)
                lines.Add(ReferenceReadout.Circuit(circuit.Key, stored) + ": " + ReferenceReadout.Coverage(circuit.Value, _ => stored, _ => stored));
            return lines;
        }
    }
    public sealed class Recovery {
        readonly bool wasGuarded;
        internal Recovery(FailureKind kind, string problem, string correction, string guide, string guideTitle, IReadOnlyList<string> remaining, bool wasGuarded) {
            Kind = kind; Problem = problem; Correction = correction; Guide = guide; GuideTitle = guideTitle; Remaining = remaining; this.wasGuarded = wasGuarded;
        }
        public FailureKind Kind { get; }
        public string Problem { get; }
        public string Correction { get; }
        public string Guide { get; }
        public string GuideTitle { get; }
        public IReadOnlyList<string> Remaining { get; }
        public string Heading {
            get {
                switch (Kind) {
                    case FailureKind.Restored: return "failed and was undone";
                    case FailureKind.AwaitingOutput: return wasGuarded ? "is waiting for terrain" : "was undone; waiting for terrain";
                    case FailureKind.IncompleteCleanup: return "failed; cleanup is incomplete";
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
        public const string EditingGuide = "editing-placement-in-the-map-editor.md";
        public const string NumericPlacementGuide = EditingGuide + "#set-a-numeric-placement";
        public static KeyValuePair<string, string> Guide(string place, string action, string structure) {
            if (action == DetectionAddition) return Pair("Crossing detection", "adding-crossing-detection.md");
            switch (place) {
                case "Placement": return Pair("Fixed placement", NumericPlacementGuide);
                case "Gizmo": return Pair("Transform gizmos", "using-transform-gizmos.md");
                case "Snap": return Pair("Snapping", "snapping-to-track.md");
                case "Follow": return Pair("Following a track", "following-track.md");
                case "Track binding":
                    if (structure == CrossingPadScene.Structure) return Pair("Crossing pads", "rebinding-crossing-pads.md");
                    if (structure == StarterPlacementScene.Structure) return Pair("Starter placement", "placing-starter-markers.md");
                    if (structure == MilepostScene.Structure) return Pair("Mileposts", "repositioning-mileposts.md");
                    return Pair("Track bindings", "repairing-track-bindings.md");
                case "Start derailed": return Pair("Starter placement", "placing-starter-markers.md");
                case "Crossing coverage": return Pair("Crossing coverage", "correcting-crossing-coverage.md");
                case "Construction segments": return Pair("Construction segments", "repairing-construction-segments.md");
                case "Marker ID": return Pair("Marker IDs", "repairing-duplicate-marker-ids.md");
            }
            if (structure == ConstructionSceneryScene.Structure) return Pair("Construction segments", "repairing-construction-segments.md");
            if (structure == LocationSigns.Structure) return Pair("Location signs", "moving-location-signs.md");
            if (structure == BridgeScene.Structure) return Pair("Bridges", "placing-bridges.md");
            if (structure == StationMapIconRules.Structure) return Pair("Station map icons", "moving-station-map-icons.md");
            if (structure == TrackMarkerScene.Structure) return Pair("Track bindings", "repairing-track-bindings.md");
            if (structure == CrossingPadScene.Structure) return Pair("Crossing pads", "rebinding-crossing-pads.md");
            if (structure == CrossingCoverageScene.Structure) return Pair("Crossing coverage", "correcting-crossing-coverage.md");
            if (structure == SpawnPoints.Structure) return Pair("Spawn points", "moving-spawn-points.md");
            if (structure == StarterPlacementScene.Structure) return Pair("Starter placement", "placing-starter-markers.md");
            if (structure == MilepostScene.Structure) return Pair("Mileposts", "repositioning-mileposts.md");
            if (structure == ExistingEquipmentScene.MastStructure || structure == ExistingEquipmentScene.BellStructure)
                return Pair("Existing crossing equipment", "moving-crossing-equipment.md");
            if (structure == SceneObjects.Structure || structure == ChildObjects.Structure)
                return Pair("Groups and parts", "moving-scene-objects.md");
            return Pair("Editing in the Map Editor", EditingGuide);
        }
        static KeyValuePair<string, string> Pair(string title, string file) => new KeyValuePair<string, string>(title, file);
        public const string DetectionAddition = "Detection addition";
        public static Recovery For(Outcome outcome, string place, string action, string structure) {
            if (outcome == null || outcome.Applied) return null;
            var guide = Guide(place, action, structure);
            var problem = String.IsNullOrWhiteSpace(outcome.Error) ? "no reason was reported for the failure" : outcome.Error;
            return new Recovery(outcome.Failure == FailureKind.None ? FailureKind.Refused : outcome.Failure, problem, Correction(outcome.Failure, problem), guide.Value, guide.Key, outcome.Remaining, outcome.WasGuarded);
        }
        // Maps FailureKind and known refusal patterns to the matching WindowGuidance action.
        static string Correction(FailureKind kind, string problem) {
            switch (kind) {
                case FailureKind.Restored: return "The scene patch file is unchanged. Correct the cause and try again.";
                case FailureKind.AwaitingOutput: return "Terrain output is still pending. Wait for the terrain to update before editing again, or click Retry on the Changes tab.";
                case FailureKind.IncompleteCleanup:
                case FailureKind.Blocked: return "Cleanup remains unverified. " + WindowGuidance.Recheck;
                case FailureKind.DependencyFailed: return "The prerequisite modification failed. First correct the modification that this one depends on.";
            }
            if (Mentions(problem, "Target changed", "inspected", "refresh", "Inspect")) return "Nothing changed. Click Refresh, inspect the object again, then repeat the action.";
            // TargetMissing/TargetAmbiguous already state the problem; append only the action.
            if (Mentions(problem, PatchEngine.TargetAmbiguous)) return "Nothing changed. " + WindowGuidance.UseSpecificTarget;
            if (Mentions(problem, "resolve uniquely", PatchEngine.TargetMissing)) return "Nothing changed. Click Refresh, then inspect the object again.";
            if (Mentions(problem, "protected from overwrite")) return "Nothing changed. This scene patch file cannot be overwritten.";
            if (Mentions(problem, "Reload before", "Reload the Map Editor before")) return "";
            // ReplacementMarkerIds refusals already state the fix; ReplacementMarkerIdTests pins them.
            if (Mentions(problem, "Choose an ID", "Choose another ID", "Remove the space", "Enter an ID")) return "Nothing changed.";
            return "Nothing changed. Correct the problem and try again.";
        }
        static bool Mentions(string text, params string[] words) => words.Any(w => text.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
    }
}
