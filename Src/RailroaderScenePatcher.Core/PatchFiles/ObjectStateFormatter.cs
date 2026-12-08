// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.PatchFiles {
    public static class RemainingState {
        // Reports per-setting diffs, or an uncertainty note when pre/post state couldn't be read or internal checks failed.
        public static IReadOnlyList<string> Describe(ObjectState before, Func<ObjectState> readNow, string reason = null) {
            ObjectState now;
            try {
                now = readNow();
            } catch (Exception e) {
                return new[] { "The patcher couldn't read the object's current settings. Reason: " + PatcherLog.Reason(e) };
            }
            if (before == null) return new[] { "The patcher couldn't read the settings before the edit, so it can't tell what changed" };
            var lines = ObjectStateFormatter.RemainingLines(before, now);
            if (lines.Count == 0) {
                lines.Add("The object's settings match their values before the edit. The patcher couldn't verify the related changes"
                    + (String.IsNullOrEmpty(reason) ? "" : ". Reason: " + reason));
            }
            return lines;
        }
    }
    internal static class ObjectStateFormatter {
        // The Changes tab says what the mod sets. Whether a track or ID still exists shows where it is edited, so no suffix here.
        const ReferenceStatus Stored = ReferenceStatus.Stored;
        static string Numbers(IReadOnlyList<double> values) =>
            values == null ? "unknown" : String.Join(", ", values.Select(ShownNumber.Text));
        static string Activity(bool? active, string whenNull) => active switch { null => whenNull, true => "Yes", false => "No" };
        static string Binding(MarkerBinding binding) => binding switch {
            null => "none",
            { IsDetached: true } => "detached",
            _ => binding.Location.Display
        };
        static string MarkerId(string id) => ReferenceReadout.Id(ReferenceKind.Marker, id, Stored, captionNamesKind: true);
        static string Bound(MarkerBinding binding) => ReferenceReadout.Binding(binding, Stored);
        static string PadLength(double? length) => CrossingPadScene.DisplayLength(length) + " m";
        // A remaining line compares a setting now with its value before the edit; a change line names what the mod sets.
        static string Difference(string setting, string now, string before) => $"{setting}: now {now}, before {before}";
        static string Change(string setting, string from, string to) => $"{setting}: from {from} to {to}";

        internal static List<string> RemainingLines(ObjectState before, ObjectState now) {
            var lines = new List<string>();
            var was = before.Placement;
            var placement = now?.Placement;
            if (was?.Position != null && !PlacementTolerance.SamePosition(was.Position, placement?.Position))
                lines.Add(Difference("Position", Numbers(placement?.Position), Numbers(was.Position)));
            if (was?.Rotation != null && !PlacementTolerance.SameRotation(was.Rotation, placement?.Rotation))
                lines.Add("Rotation differs from its value before the edit");
            if (was?.SeparatePart != null && was.SeparatePart != placement?.SeparatePart)
                lines.Add("Group membership differs from its value before the edit");
            if (before.Active != now?.Active)
                lines.Add(Difference("Enabled", Activity(now?.Active, "group-driven"), Activity(before.Active, "group-driven")));
            if (!MarkerBinding.Same(before.Marker, now?.Marker))
                lines.Add(Difference("Track binding", Binding(now?.Marker), Binding(before.Marker)));
            if (before.PadLength != now?.PadLength)
                lines.Add(Difference("Pad length", CrossingPadScene.DisplayLength(now?.PadLength), PadLength(before.PadLength)));
            if (before.MarkerId != null && before.MarkerId != now?.MarkerId)
                lines.Add(Difference("Marker ID", now?.MarkerId ?? "unknown", before.MarkerId));
            if (!CrossingCoverage.Same(before.Coverage, now?.Coverage))
                lines.Add("Crossing coverage differs from its value before the edit");
            if (before.Segments != null && !ConstructionSegments.Same(before.Segments, now?.Segments))
                lines.Add(Difference("Construction segments", now?.Segments?.Display ?? "none", before.Segments.Display));
            if (now?.Coverage?.Residue?.Count > 0) lines.Add("Owned spans still registered: " + String.Join(", ", now.Coverage.Residue));
            return lines;
        }

        internal static List<string> ChangeLines(ObjectState state, ObjectState before, Placement placement, bool added) {
            var lines = new List<string>();
            if (state == null) return lines;
            if (placement != null) AddPlacementLines(lines, placement, before?.Placement, added);
            // A setting that matches its value before the mod, such as the own marker ID a mod object was built with, is no change.
            bool Differs(Func<ObjectState, bool> same) => before == null || !same(before);
            var starter = state.Starter;
            if (state.Active.HasValue && Differs(was => was.Active == state.Active)) {
                var from = before == null ? "unknown" : Activity(before.Active, "controlled by its track group");
                lines.Add(Change("Enabled", from, Activity(state.Active, "unknown")));
            }
            if (state.MarkerId != null && Differs(was => was.MarkerId == state.MarkerId))
                lines.Add(Change("Marker ID", before?.MarkerId == null ? "Unknown" : MarkerId(before.MarkerId), MarkerId(state.MarkerId)));
            if (state.PadLength != null && Differs(was => was.PadLength == state.PadLength))
                lines.Add(Change("Pad length", CrossingPadScene.DisplayLength(before?.PadLength), PadLength(state.PadLength)));
            if (state.Marker != null && Differs(was => MarkerBinding.Same(was.Marker, state.Marker)))
                lines.Add(Change("Track binding", Bound(before?.Marker), Bound(state.Marker)));
            if (starter?.Track != null && Differs(was => MarkerBinding.Same(was.Starter?.Track, starter.Track)))
                lines.Add(Change("Track location", Bound(before?.Starter?.Track), Bound(starter.Track)));
            if (starter?.Wreck != null && Differs(was => was.Starter?.Wreck == starter.Wreck))
                lines.Add(Change("Start derailed", Activity(before?.Starter?.Wreck, "unknown"), Activity(starter.Wreck, "unknown")));
            if (state.Segments != null && Differs(was => ConstructionSegments.Same(was.Segments, state.Segments))) {
                lines.Add(Change("Construction segments",
                    ReferenceReadout.Segments(before?.Segments, Stored), ReferenceReadout.Segments(state.Segments, Stored)));
            }
            if (state.Coverage == null) return lines;
            foreach (var circuit in state.Coverage.Circuits) {
                lines.Add(ReferenceReadout.Circuit(circuit.Key, Stored) + ": "
                    + ReferenceReadout.Coverage(circuit.Value, _ => Stored, _ => Stored));
            }
            return lines;
        }

        static void AddPlacementLines(List<string> lines, Placement placement, Placement was, bool added) {
            if (placement.Following != null) {
                var wasFixed = was?.Position == null ? "" : "; was fixed at " + Numbers(was.Position);
                lines.Add($"Placement: follows {ReferenceReadout.FollowAnchor(placement.Following.Anchor, Stored)}{wasFixed}");
                return;
            }
            var moved = placement.Position != null && !PlacementTolerance.SamePosition(placement.Position, was?.Position);
            var turned = placement.Rotation != null && !PlacementTolerance.SameRotation(placement.Rotation, was?.Rotation);
            if (moved) lines.Add(Change("Position", Numbers(was?.Position), Numbers(placement.Position)));
            if (turned) lines.Add("Rotation: changed");
            if (!moved && !turned && !added) lines.Add("Placement: restored to its value without this mod");
        }
    }
}
