// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families;

public sealed class TrackMarkerScene : MarkerTargetHandler
{
    public const string Structure = "track-marker-v1",
        RequiredVersion = "0.5.0",
        EnabledFollowerVersion = "1.2.0";
    static readonly Placement Origin = new Placement(new double[3], new double[] { 0, 0, 0, 1 });

    sealed class Grouping
    {
        internal Grouping(IGroupWorld world, PartHolds holds)
        {
            World = world;
            Holds = holds;
        }

        internal IGroupWorld World { get; }
        internal PartHolds Holds { get; }
    }

    readonly TrackPlacedObjects? placed;
    Grouping? grouping;

    public TrackMarkerScene(
        ITrackMarkerWorld world,
        Capability capability,
        GroundMasks? masks = null,
        TrackPlacedObjects? placed = null
    )
        : base(world, Structure, null, capability, masks)
    {
        this.placed = placed;
    }

    public override FamilyId FamilyId => FamilyId.TrackMarker;
    protected override bool GenericMarker => true;

    public void UseGroups(IGroupWorld world, PartHolds partHolds) => grouping = new Grouping(world, partHolds);

    internal object? GroupOf(object target) => grouping?.World.MarkerGroup(target);

    internal override object? MarkerGroup(object target) => GroupOf(target);

    internal override object? HomeGroup(object target) => grouping is { } wired ? PartGroupOf(wired, target) : null;

    public override bool SupportsSeparatePart => true;

    static object? PartGroupOf(Grouping wired, object target) =>
        wired.World.PartGroup(target) ?? wired.World.MarkerGroup(target);

    public override Placement? FramePlacement(object target) =>
        grouping is { } wired && PartGroupOf(wired, target) != null ? wired.World.MarkerParentPlacement(target) : null;

    public override Placement Recorded(object target, Placement inMap) =>
        grouping is { } wired && PartGroupOf(wired, target) is { } group
            ? OwnPlacement.Recorded(wired.World, wired.Holds, target, group, inMap, wired.World.IsSeparatePart(target))
                ?? inMap
            : inMap;

    public override Placement InMap(object target, Placement recorded)
    {
        if (grouping is not { } wired)
            return recorded;
        var group = recorded.SeparatePart == false ? PartGroupOf(wired, target) : wired.World.MarkerGroup(target);
        return group == null || placed?.Contains(target) == true
            ? recorded
            : OwnPlacement.InMap(wired.World, wired.Holds, group, recorded) ?? recorded;
    }

    public override void CheckRelationships(object target, ObjectState state)
    {
        base.CheckRelationships(target, state);
        OwnPlacement.CheckMembership(grouping?.World, target, state.Placement);
    }

    internal override void CheckEarlyRelationships(
        object target,
        ObjectState state,
        IReadOnlyDictionary<object, string> priorRenames
    ) => StateEditor.CheckRelationships(target, state, priorRenames);

    sealed class Taken
    {
        internal Taken(
            object inner,
            bool placed,
            object? group,
            Placement? held,
            Placement? serialized,
            bool? membership
        )
        {
            Inner = inner;
            Placed = placed;
            Group = group;
            Held = held;
            Serialized = serialized;
            Membership = membership;
        }

        internal object Inner { get; }
        internal bool Placed { get; }
        internal object? Group { get; }
        internal Placement? Held { get; }
        internal Placement? Serialized { get; }
        internal bool? Membership { get; }
    }

    public override object Capture(object target) =>
        new Taken(
            StateEditor.Capture(target),
            placed?.Contains(target) == true,
            grouping?.Holds.GroupOf(target),
            grouping?.Holds.Of(target),
            grouping?.Holds.SerializedOf(target),
            grouping?.World.PartMembership(target)
        );

    public override ObjectState Read(object target)
    {
        var state = StateEditor.Read(target);
        var wired = grouping;
        var group = GroupOf(target);
        if (placed?.Contains(target) == true)
            return state;
        var placement =
            wired == null || group == null
                ? state.Placement
                : OwnPlacement.Read(
                    wired.World,
                    wired.Holds,
                    target,
                    group,
                    state.Placement,
                    wired.World.MarkerParentPlacement(target)
                );
        return state.At(
            wired == null
                ? placement
                : OwnPlacement.WithMembership(
                    wired.World,
                    wired.Holds,
                    target,
                    placement,
                    wired.World.IsSeparatePart(target)
                )
        );
    }

    public override void Apply(object target, ObjectState state)
    {
        var desired = state.Placement;
        var wired = grouping;
        OwnPlacement.ApplyMembership(wired?.World, target, desired);
        var group = desired == null || wired == null ? null : PartGroupOf(wired, target);
        var separate = wired?.World.IsSeparatePart(target) == true;
        Placement? serialized = null;
        if (
            wired != null
            && group != null
            && desired != null
            && desired.Frame == null
            && desired.Following == null
            && !desired.SerializedPart
            && wired.World.MarkerParentPlacement(target) is { } parent
        )
        {
            serialized = wired.Holds.SerializedOf(target)
                ?? GroupChecks.Carried(parent, Origin, wired.World.PlacementOf(target));
            if (!separate)
                state = state.At(OwnPlacement.InMap(wired.World, wired.Holds, group, desired));
        }
        Masks.Write(target, () => StateEditor.Apply(target, state));
        if (desired == null)
            return;
        wired?.Holds.Set(target, serialized == null ? null : desired, group, serialized, separatePart: separate);
        placed?.Set(target, World, desired.Following != null);
    }

    public override void ApplyFollowUpdate(object target, ObjectState state)
    {
        base.ApplyFollowUpdate(target, state);
        placed?.Set(target, World, state.Placement?.Following != null);
    }

    public override bool Restore(object target, object snapshot)
    {
        var taken = (Taken)snapshot;
        var wired = grouping;
        wired?.World.SetPartMembership(target, taken.Membership);
        var restored = Masks.Restore(target, () => StateEditor.Restore(target, taken.Inner));
        if (wired != null)
            wired.Holds.Set(
                target,
                taken.Held,
                taken.Group,
                taken.Serialized,
                separatePart: wired.World.IsSeparatePart(target)
            );
        placed?.Set(target, World, taken.Placed);
        return restored;
    }

    public override void Release(object target)
    {
        base.Release(target);
        grouping?.World.SetPartMembership(target, null);
        grouping?.Holds.Set(target, null);
        placed?.Set(target, World, false);
    }
}
