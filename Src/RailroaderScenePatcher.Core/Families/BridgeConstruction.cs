// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families;

public sealed class ConstructionSegments
{
    ConstructionSegments(IReadOnlyList<string> ids, bool detached, bool observed = false)
    {
        Ids = ids;
        IsDetached = detached;
        IsObserved = observed;
    }

    public static readonly ConstructionSegments Detached = new ConstructionSegments(Array.Empty<string>(), true);

    public static ConstructionSegments Of(IEnumerable<string> ids) =>
        new ConstructionSegments((ids ?? throw new ArgumentNullException(nameof(ids))).ToArray(), false);

    internal static ConstructionSegments Observed(IEnumerable<string> ids) => new(ids.ToArray(), false, true);

    public IReadOnlyList<string> Ids { get; }
    public bool IsDetached { get; }
    internal bool IsObserved { get; }
    public IReadOnlyList<string> Sorted => Ids.OrderBy(id => id, StringComparer.Ordinal).ToArray();
    public string Display =>
        IsDetached ? "detached"
        : Ids.Count == 0 ? "none"
        : String.Join(", ", Sorted);

    public static bool Same(ConstructionSegments? a, ConstructionSegments? b)
    {
        if (a == null || b == null)
            return a == b;
        if (a.IsDetached || b.IsDetached)
            return a.IsDetached == b.IsDetached;
        return new HashSet<string>(a.Ids, StringComparer.Ordinal).SetEquals(b.Ids);
    }

    public static ConstructionSegments? Overlay(ConstructionSegments? under, ConstructionSegments? mod) => mod ?? under;
}

public interface IConstructionSegmentWorld
{
    IReadOnlyList<string>? ConstructionSegments(object target);
    IReadOnlyList<string>? NativeConstructionSegments(object target);
    int SegmentMatches(string id);
    void SetConstructionSegments(object target, IReadOnlyList<string> ids);
}

public enum ConstructionCondition
{
    Other,
    Equal,
    NoOverlap,
}

public static class ConstructionSegmentRule
{
    public const string RequiredVersion = "0.5.0";
    public const string NoDetach =
        "A rail bridge needs construction segments. Select segments on its track, or clear this mod's value to restore the underlying segments.";
    public const string NoRelationship = "The patcher can't edit construction segments on this object.";

    public static bool ShownWhenComplete(ConstructionCondition condition, int state) =>
        condition == ConstructionCondition.NoOverlap || (condition == ConstructionCondition.Equal && state == 0);

    internal static string Missing(string id) =>
        "Construction segment " + id + " is missing on the loaded track. No other segment is used.";

    internal static string Ambiguous(string id) =>
        "Construction segment " + id + " matches more than one segment on the loaded track. No other segment is used.";

    public static void Check(IConstructionSegmentWorld? world, object target, ConstructionSegments? desired)
    {
        if (desired == null)
            return;
        if (world?.ConstructionSegments(target) == null)
            throw new InvalidPatchDefinitionException(NoRelationship);
        if (desired.IsDetached)
            throw new InvalidPatchDefinitionException(NoDetach);
        var native = world.NativeConstructionSegments(target);
        if (desired.IsObserved && native != null && ConstructionSegments.Same(desired, ConstructionSegments.Of(native)))
            return;
        if (Problem(world, desired) is { } problem)
            throw new InvalidPatchDefinitionException(problem);
    }

    static string? Problem(IConstructionSegmentWorld world, ConstructionSegments desired) =>
        desired
            .Sorted.Select(id =>
                world.SegmentMatches(id) switch
                {
                    0 => Missing(id),
                    1 => null,
                    _ => Ambiguous(id),
                }
            )
            .FirstOrDefault(problem => problem != null);

    internal static bool Lost(IConstructionSegmentWorld? world, object target, ConstructionSegments desired) =>
        world?.NativeConstructionSegments(target) != null && Problem(world, desired) != null;

    public static ConstructionSegments? Read(IConstructionSegmentWorld? world, object target)
    {
        var ids = world?.ConstructionSegments(target);
        return ids == null ? null : ConstructionSegments.Observed(ids);
    }

    public static void Apply(IConstructionSegmentWorld? world, object target, ConstructionSegments? desired)
    {
        if (desired == null || world == null)
            return;
        if (desired.IsDetached)
            throw new InvalidOperationException(NoDetach);
        if (ConstructionSegments.Same(Read(world, target), desired))
            return;
        world.SetConstructionSegments(target, desired.Sorted);
    }

    public static bool Verified(
        IConstructionSegmentWorld? world,
        object target,
        ConstructionSegments? desired,
        out string problem
    )
    {
        problem = "";
        if (desired == null || world == null)
            return true;
        var now = Read(world, target);
        if (ConstructionSegments.Same(now, desired))
            return true;
        problem = "the patcher read " + (now?.Display ?? "none") + " instead of " + desired.Display;
        return false;
    }
}

public sealed class ConstructionSceneryScene : SceneTargetHandler
{
    public const string Structure = "bridge-construction-scenery-v1",
        ComponentType = "Game.Mow.TrackConstructionScenery";
    public const string NoActivity =
        "Disabling this controller would stop the objects it controls from following construction state. To hide the bridge, disable the bridge or its parts.";

    readonly ITargetWorld<ObjectState> world;
    readonly IConstructionSegmentWorld segments;

    public ConstructionSceneryScene(
        ITargetWorld<ObjectState> world,
        IConstructionSegmentWorld? segments = null,
        Capability capability = Capability.Unchecked
    )
    {
        this.world = world ?? throw new ArgumentNullException(nameof(world));
        this.segments = segments
            ?? world as IConstructionSegmentWorld
            ?? throw new ArgumentException(
                "Construction scenery world must implement IConstructionSegmentWorld.",
                nameof(world)
            );
        Capability = capability;
    }

    public override bool SupportsConstructionSegments => true;
    public override IEnumerable<string> MapIds => world.MapIds;
    public override Capability Capability { get; }

    public override IReadOnlyList<object> Resolve(TargetIdentity identity)
    {
        if (
            identity == null
            || identity.Component != ComponentType
            || (identity.Structure != null && identity.Structure != Structure)
        )
            return Array.Empty<object>();
        return world.Resolve(identity) ?? Array.Empty<object>();
    }

    public override void Preflight(object target)
    {
        world.Preflight(target);
        if (segments.ConstructionSegments(target) == null)
            throw new InvalidOperationException("The object no longer has a construction controller.");
    }

    public override void CheckRelationships(object target, ObjectState state)
    {
        base.CheckRelationships(target, state);
        if (state?.Active != null)
            throw new InvalidPatchDefinitionException(NoActivity, refusalCode: RefusalCode.ControllerNoActivity);
        ConstructionSegmentRule.Check(segments, target, state?.Segments);
    }

    internal override bool LostSegments(object target, ConstructionSegments desired) =>
        ConstructionSegmentRule.Lost(segments, target, desired);

    public override object Capture(object target) => Read(target);

    public override ObjectState Read(object target) =>
        world.Observe(target).WithSegments(ConstructionSegmentRule.Read(segments, target));

    public override void Apply(object target, ObjectState state)
    {
        var placement = state?.Placement;
        if (placement != null)
        {
            PlacementMath.Check(placement);
            if (!PlacementMath.SamePlacement(world.Observe(target).Placement, placement))
                world.SetPlacement(target, placement);
        }
        ConstructionSegmentRule.Apply(segments, target, state?.Segments);
        if (placement != null && !PlacementMath.SamePlacement(world.Observe(target).Placement, placement))
            throw new InvalidOperationException("The construction controller's placement didn't match the edit.");
        if (!ConstructionSegmentRule.Verified(segments, target, state?.Segments, out var problem))
            throw new InvalidOperationException("The construction segments didn't match the edit: " + problem);
    }

    public override bool Restore(object target, object snapshot)
    {
        try
        {
            Apply(target, (ObjectState)snapshot);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public override FamilyId FamilyId => FamilyId.BridgeConstruction;
}

internal static class ConstructionSegmentEditing
{
    internal const string ClearSegments = "Clear segments";
    internal const string ConstructionSegmentsEffect =
        "The game shows or hides parts of this bridge, such as its steel and abutments, based on the construction "
        + "state of these track segments. Setting other segments changes which parts the game shows. The bridge stays in place.";
    internal const string RepairConstructionSegments = "Repair construction segments";
    internal const string RepairConstructionSegmentsTip =
        "Open the Connections tab to select the segments of the bridge's track.";
    internal const string SegmentDetachReason =
        "A construction controller can't be detached. It needs its construction segments to show or hide parts of the bridge.";
    const string ConstructionRecovery =
        " On the Connections tab, click Track to add each segment of the bridge's track, or enter segment IDs and click Set.";
    static readonly char[] SegmentSeparators = { ',', ' ', '\t' };

    internal static (IReadOnlyList<InspectionProblem> Problems, string? Note) ConstructionSegmentFindings(
        IEnumerable<string>? ids,
        ICollection<string>? known,
        string? graphError
    )
    {
        var all = (ids ?? Enumerable.Empty<string>()).ToArray();
        var problems = all.Where(id => String.IsNullOrWhiteSpace(id) || (known != null && !known.Contains(id)))
            .Select(id =>
                (
                    String.IsNullOrWhiteSpace(id)
                        ? "A construction segment has no ID."
                        : "Construction segment "
                            + ReferenceReadout.Id(
                                ReferenceKind.Segment,
                                id,
                                ReferenceStatus.Missing,
                                captionNamesKind: true
                            )
                            + "."
                ) + ConstructionRecovery
            )
            .Distinct(StringComparer.Ordinal)
            .Select(text => new InspectionProblem(text, InspectionProblemKind.ConstructionSegments))
            .ToArray();
        return (
            problems,
            all.Length != 0 && known == null
                ? "The patcher couldn't verify the construction segments: " + graphError
                : null
        );
    }

    internal static (IReadOnlyList<InspectionProblem> Problems, string? Note) RepairableConstructionFindings(
        string? structure,
        IEnumerable<string>? ids,
        ICollection<string>? known,
        string? graphError
    ) =>
        structure == SceneObjects.Structure || structure == ConstructionSceneryScene.Structure
            ? ConstructionSegmentFindings(ids, known, graphError)
            : (Array.Empty<InspectionProblem>(), null);

    internal static bool OffersConstructionRepair(IEnumerable<InspectionProblem> problems) =>
        problems.Any(problem => problem.Kind == InspectionProblemKind.ConstructionSegments);

    internal static IReadOnlyList<string> SegmentIds(string? text) =>
        (text ?? "")
            .Split(SegmentSeparators, StringSplitOptions.RemoveEmptyEntries)
            .Select(id => id.Trim())
            .Where(id => id.Length != 0)
            .ToArray();

    internal static string SegmentText(IEnumerable<string>? ids) =>
        String.Join(", ", (ids ?? Enumerable.Empty<string>()).OrderBy(id => id, StringComparer.Ordinal));

    internal static string AddSegment(string? text, string? id, IEnumerable<string>? missing = null)
    {
        var gone = new HashSet<string>(missing ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
        var ids = SegmentIds(text).Where(existing => !gone.Contains(existing)).ToList();
        var picked = id?.Trim();
        if (picked is { Length: > 0 } && !ids.Contains(picked, StringComparer.Ordinal))
            ids.Add(picked);
        return String.Join(", ", ids);
    }

    internal static string? SegmentsReason(string? block, string? text, IReadOnlyList<string>? current)
    {
        if (block != null)
            return block;
        var ids = SegmentIds(text);
        if (ids.Count == 0)
            return "Enter at least one segment ID.";
        return current != null && new HashSet<string>(ids, StringComparer.Ordinal).SetEquals(current)
            ? "The field already lists the current construction segments."
            : null;
    }

    internal static string? ClearSegmentsReason(bool hasValue) =>
        EditReasons.NothingToClear(hasValue, "construction segments for this object");
}
