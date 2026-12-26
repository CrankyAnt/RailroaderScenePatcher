// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime;

internal static class ModValues
{
    static bool SameFollowing(FollowingPlacement a, FollowingPlacement b) =>
        FollowAnchor.Same(a.Anchor, b.Anchor)
        && PatchEditingSession.SamePosition(a.Offset, b.Offset)
        && PatchEditingSession.SameRotation(a.Rotation, b.Rotation);

    static bool SamePlacement(ObjectState a, ObjectState b) =>
        a.Following is { } following
            ? b.Following is { } other && SameFollowing(following, other)
            : a.Placement is { } at
                && b.Placement is { } to
                && at.SeparatePart == to.SeparatePart
                && PatchEditingSession.SamePosition(at.Position, to.Position)
                && PatchEditingSession.SameRotation(at.Rotation, to.Rotation);

    internal static IReadOnlyList<ModValueOverlap> Overlaps(
        IReadOnlyList<(PatchSource Mod, ObjectState State)> mods,
        Func<string, string, bool> requires
    )
    {
        var found = new List<ModValueOverlap>();
        Compare(ModValue.Activity, state => state.Active, (a, b) => a == b);
        Compare(ModValue.Placement, state => state.HasPlacement ? state : null, SamePlacement);
        Compare(ModValue.TrackBinding, state => state.Marker, MarkerBinding.Same);
        Compare(ModValue.PadLength, state => state.PadLength, (a, b) => a == b);
        Compare(ModValue.BellSound, state => state.CrossingBell, (a, b) => a == b);
        Compare(ModValue.ConstructionSegments, state => state.Segments, ConstructionSegments.Same);
        Compare(ModValue.MilestoneLink, state => state.Link, MilestoneLink.Same);
        Compare(ModValue.StarterTrackLocation, state => state.Starter?.Track, MarkerBinding.Same);
        Compare(ModValue.StartDerailed, state => state.Starter?.Wreck, (a, b) => a == b);
        foreach (
            var circuit in mods.SelectMany(mod =>
                    mod.State.Coverage?.Circuits ?? Enumerable.Empty<KeyValuePair<CircuitKey, CircuitCoverage>>()
                )
                .Select(circuit => circuit.Key)
                .Distinct()
        )
            Compare(ModValue.DetectionCircuit, state => state.Coverage?[circuit], CircuitCoverage.Same, circuit);
        return found;

        void Compare<T>(ModValue name, Func<ObjectState, T?> read, Func<T, T, bool> same, CircuitKey? circuit = null)
        {
            var set = mods.Select(mod => (mod.Mod, Value: read(mod.State))).Where(mod => mod.Value != null).ToArray();
            if (set.Length < 2)
                return;
            var used = set[set.Length - 1];
            for (var i = 0; i < set.Length - 1; i++)
            {
                var (mod, value) = set[i];
                if (
                    value == null
                    || used.Value == null
                    || same(value, used.Value)
                    || requires(mod.Identifier, used.Mod.Identifier)
                    || set.Skip(i + 1).Any(later => requires(later.Mod.Identifier, mod.Identifier))
                )
                    continue;
                found.Add(new ModValueOverlap(name, circuit, mod, used.Mod));
            }
        }
    }
}
