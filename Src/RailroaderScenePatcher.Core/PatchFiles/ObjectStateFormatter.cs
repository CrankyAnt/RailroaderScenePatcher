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

namespace RailroaderScenePatcher.Core.PatchFiles;

internal static class ObjectStateFormatter
{
    static string Numbers(IReadOnlyList<double>? values) =>
        values == null ? "unknown" : EnteredEditValues.PositionLine(values);

    static string Activity(bool? active, string whenNull) =>
        active == null ? whenNull
        : active.Value ? "Yes"
        : "No";

    static string Binding(MarkerBinding? binding) => binding == null ? "none" : binding.Location?.Display ?? "detached";

    internal static List<string> RemainingLines(ObjectState before, ObjectState? now)
    {
        var lines = new List<string>();
        var was = before.Placement;
        var placement = now?.Placement;
        if (was != null && !PatchEditingSession.SamePosition(was.Position, placement?.Position))
            lines.Add("Position: now " + Numbers(placement?.Position) + ", before " + Numbers(was.Position));
        if (was != null && !PatchEditingSession.SameRotation(was.Rotation, placement?.Rotation))
            lines.Add("Rotation differs from its value before the edit");
        if (was?.SeparatePart != null && was.SeparatePart != placement?.SeparatePart)
            lines.Add("Group membership differs from its value before the edit");
        if (before.Active != now?.Active)
            lines.Add(
                "Enabled: now "
                    + Activity(now?.Active, "group-driven")
                    + ", before "
                    + Activity(before.Active, "group-driven")
            );
        if (!MarkerBinding.Same(before.Marker, now?.Marker))
            lines.Add("Track binding: now " + Binding(now?.Marker) + ", before " + Binding(before.Marker));
        if (before.PadLength != now?.PadLength)
            lines.Add(
                "Pad length: now "
                    + CrossingPadScene.DisplayLength(now?.PadLength)
                    + ", before "
                    + CrossingPadScene.DisplayLength(before.PadLength)
                    + " m"
            );
        if (before.MarkerId != null && before.MarkerId != now?.MarkerId)
            lines.Add("Marker ID: now " + (now?.MarkerId ?? "unknown") + ", before " + before.MarkerId);
        if (!CrossingCoverage.Same(before.Coverage, now?.Coverage))
            lines.Add("Crossing coverage differs from its value before the edit");
        if (before.Segments != null && !ConstructionSegments.Same(before.Segments, now?.Segments))
            lines.Add(
                "Construction segments: now "
                    + (now?.Segments?.Display ?? "none")
                    + ", before "
                    + before.Segments.Display
            );
        if (now?.Coverage?.Residue?.Count > 0)
            lines.Add("Owned spans still registered: " + String.Join(", ", now.Coverage.Residue));
        return lines;
    }

    internal static List<string> ChangeLines(
        ObjectState? state,
        ObjectState? before,
        Placement? placement,
        FollowingPlacement? following,
        bool added,
        PositionName position = PositionName.Position,
        Func<string, string>? milestoneName = null
    )
    {
        var lines = new List<string>();
        if (state == null)
            return lines;
        const ReferenceStatus stored = ReferenceStatus.Stored;
        var was = before?.Placement;
        var followed = was?.Following;
        if (following != null)
            lines.Add(
                "Placement: follows "
                    + ReferenceReadout.FollowAnchor(following.Anchor, stored)
                    + (
                        followed == null ? (was == null ? "" : "; was fixed at " + Numbers(was.Position))
                        : FollowAnchor.Same(following.Anchor, followed.Anchor) ? "; changed offset or rotation"
                        : "; followed " + ReferenceReadout.FollowAnchor(followed.Anchor, stored)
                    )
            );
        else if (placement != null)
        {
            var moved = !PatchEditingSession.SamePosition(placement.Position, was?.Position);
            var turned = !PatchEditingSession.SameRotation(placement.Rotation, was?.Rotation);
            if (followed != null)
                lines.Add("Placement: no longer follows " + ReferenceReadout.FollowAnchor(followed.Anchor, stored));
            if (moved)
                lines.Add(
                    EnteredEditValues.PositionCaption(position)
                        + ": from "
                        + Numbers(was?.Position)
                        + " to "
                        + Numbers(placement.Position)
                );
            if (turned)
                lines.Add("Rotation: changed");
            if (!moved && !turned && !added && followed == null)
                lines.Add("Placement: restored to its value without this mod");
        }
        AddSettingLines(lines, state, before, milestoneName);
        if (state.Coverage != null)
            foreach (var circuit in state.Coverage.Circuits)
                lines.Add(
                    ReferenceReadout.Circuit(circuit.Key)
                        + ": "
                        + ReferenceReadout.Coverage(circuit.Value, _ => stored, _ => stored)
                );
        return lines;
    }

    static void AddSettingLines(
        List<string> lines,
        ObjectState state,
        ObjectState? before,
        Func<string, string>? milestoneName
    )
    {
        const ReferenceStatus stored = ReferenceStatus.Stored;
        bool Differs(Func<ObjectState, bool> same) => before == null || !same(before);
        void Add(string setting, string from, string to) => lines.Add($"{setting}: from {from} to {to}");
        string MarkerId(string id) => ReferenceReadout.Id(ReferenceKind.Marker, id, stored, captionNamesKind: true);
        var starter = state.Starter;
        if (state.Active.HasValue && Differs(was => was.Active == state.Active))
        {
            var from = before == null ? "unknown" : Activity(before.Active, "controlled by its track group");
            Add("Enabled", from, Activity(state.Active, "unknown"));
        }
        if (state.MarkerId is { } markerId && Differs(was => was.MarkerId == markerId))
        {
            var from = before?.MarkerId == null ? "Unknown" : MarkerId(before.MarkerId);
            Add("Marker ID", from, MarkerId(markerId));
        }
        if (state.PadLength != null && Differs(was => was.PadLength == state.PadLength))
        {
            var to = CrossingPadScene.DisplayLength(state.PadLength);
            Add("Pad length", CrossingPadScene.DisplayLength(before?.PadLength), $"{to} m");
        }
        if (state.Marker is { } binding && Differs(was => MarkerBinding.Same(was.Marker, binding)))
        {
            var from = ReferenceReadout.Binding(before?.Marker, stored);
            Add("Track binding", from, ReferenceReadout.Binding(binding, stored));
        }
        if (starter?.Track is { } starterTrack && Differs(was => MarkerBinding.Same(was.Starter?.Track, starterTrack)))
        {
            var from = ReferenceReadout.Binding(before?.Starter?.Track, stored);
            Add("Track location", from, ReferenceReadout.Binding(starterTrack, stored));
        }
        if (starter?.Wreck is { } starterWreck && Differs(was => was.Starter?.Wreck == starterWreck))
            Add("Start derailed", Activity(before?.Starter?.Wreck, "unknown"), Activity(starterWreck, "unknown"));
        if (state.Segments is { } segments && Differs(was => ConstructionSegments.Same(was.Segments, segments)))
        {
            var from = ReferenceReadout.Segments(before?.Segments, stored);
            Add("Construction segments", from, ReferenceReadout.Segments(segments, stored));
        }
        if (state.Link is { } link && Differs(was => MilestoneLink.Same(was.Link, link)))
            Add("Milestone link", before?.Link?.Describe(milestoneName) ?? "none", link.Describe(milestoneName));
    }
}
