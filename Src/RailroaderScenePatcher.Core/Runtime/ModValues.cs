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
    static readonly (string Name, Func<ObjectState, object?> Read, Func<object, object, bool> Same)[] Single =
    {
        ("activity", state => state.Active, Equals),
        (
            "placement",
            state => state.Following ?? (object?)state.Placement,
            (a, b) =>
                a is FollowingPlacement following
                    ? b is FollowingPlacement other && SameFollowing(following, other)
                    : a is Placement at && b is Placement to && SamePlacement(at, to)
        ),
        ("track binding", state => state.Marker, (a, b) => MarkerBinding.Same((MarkerBinding)a, (MarkerBinding)b)),
        ("pad length", state => state.PadLength, Equals),
        ("bell sound", state => state.CrossingBell, Equals),
        (
            "construction segments",
            state => state.Segments,
            (a, b) => ConstructionSegments.Same((ConstructionSegments)a, (ConstructionSegments)b)
        ),
        (
            "track location",
            state => state.Starter?.Track,
            (a, b) => MarkerBinding.Same((MarkerBinding)a, (MarkerBinding)b)
        ),
        ("Start derailed setting", state => state.Starter?.Wreck, Equals),
    };

    static bool SameFollowing(FollowingPlacement a, FollowingPlacement b) =>
        FollowAnchor.Same(a.Anchor, b.Anchor)
        && PatchEditingSession.SamePosition(a.Offset, b.Offset)
        && PatchEditingSession.SameRotation(a.Rotation, b.Rotation);

    static bool SamePlacement(Placement a, Placement b) =>
        a.SeparatePart == b.SeparatePart
        && PatchEditingSession.SamePosition(a.Position, b.Position)
        && PatchEditingSession.SameRotation(a.Rotation, b.Rotation);

    internal static IReadOnlyList<ModValueOverlap> Overlaps(
        IReadOnlyList<(PatchSource Mod, ObjectState State)> mods,
        Func<string, string, bool> requires
    )
    {
        var found = new List<ModValueOverlap>();
        foreach (var (name, read, same) in Single)
            Compare(name, read, same);
        foreach (
            var circuit in mods.SelectMany(mod =>
                    mod.State.Coverage?.Circuits ?? Enumerable.Empty<KeyValuePair<CircuitKey, CircuitCoverage>>()
                )
                .Select(circuit => circuit.Key)
                .Distinct()
        )
            Compare(
                "detection circuit " + circuit.Id,
                state => state.Coverage?[circuit],
                (a, b) => CircuitCoverage.Same((CircuitCoverage)a, (CircuitCoverage)b)
            );
        return found;

        void Compare(string name, Func<ObjectState, object?> read, Func<object, object, bool> same)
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
                found.Add(new ModValueOverlap(name, mod, used.Mod));
            }
        }
    }
}
