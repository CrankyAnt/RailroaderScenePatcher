// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families;

static class ObservedNumbers
{
    internal static bool Same(double a, double b) =>
        BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b) || (Double.IsNaN(a) && Double.IsNaN(b));

    internal static bool Same(IReadOnlyList<double>? a, IReadOnlyList<double>? b)
    {
        if (a == null || b == null)
            return a == null && b == null;
        if (a.Count != b.Count)
            return false;
        for (var i = 0; i < a.Count; i++)
            if (!Same(a[i], b[i]))
                return false;
        return true;
    }

    internal static bool Same(double? a, double? b) => a is { } x ? b is { } y && Same(x, y) : b == null;

    internal static bool Same<T>(IReadOnlyList<T> a, IReadOnlyList<T> b, Func<T, T, bool> same)
    {
        if (a.Count != b.Count)
            return false;
        for (var i = 0; i < a.Count; i++)
            if (!same(a[i], b[i]))
                return false;
        return true;
    }
}

public sealed class ColliderShape
{
    public ColliderShape(
        string type,
        bool trigger,
        int layer,
        double contactOffset,
        IEnumerable<double>? center = null,
        IEnumerable<double>? size = null,
        double? radius = null,
        double? height = null,
        int? direction = null,
        int? mesh = null,
        int? vertices = null,
        bool? convex = null,
        int? cooking = null
    )
    {
        Type = type ?? "";
        Trigger = trigger;
        Layer = layer;
        ContactOffset = contactOffset;
        Center = center?.ToArray();
        Size = size?.ToArray();
        Radius = radius;
        Height = height;
        Direction = direction;
        Mesh = mesh;
        Vertices = vertices;
        Convex = convex;
        Cooking = cooking;
    }

    public string Type { get; }
    public bool Trigger { get; }
    public int Layer { get; }
    public double ContactOffset { get; }
    public IReadOnlyList<double>? Center { get; }
    public IReadOnlyList<double>? Size { get; }
    public double? Radius { get; }
    public double? Height { get; }
    public int? Direction { get; }
    public int? Mesh { get; }
    public int? Vertices { get; }
    public bool? Convex { get; }
    public int? Cooking { get; }

    internal static bool Same(ColliderShape a, ColliderShape b) =>
        a.Type == b.Type
        && a.Trigger == b.Trigger
        && a.Layer == b.Layer
        && ObservedNumbers.Same(a.ContactOffset, b.ContactOffset)
        && ObservedNumbers.Same(a.Center, b.Center)
        && ObservedNumbers.Same(a.Size, b.Size)
        && ObservedNumbers.Same(a.Radius, b.Radius)
        && ObservedNumbers.Same(a.Height, b.Height)
        && a.Direction == b.Direction
        && a.Mesh == b.Mesh
        && a.Vertices == b.Vertices
        && a.Convex == b.Convex
        && a.Cooking == b.Cooking;
}

public sealed class ColliderState
{
    public ColliderState(
        string id,
        ColliderShape shape,
        bool enabled,
        bool chainActive,
        bool activeInHierarchy,
        IEnumerable<double> rootPosition,
        IEnumerable<double> rootRotation,
        bool boundsFollow
    )
    {
        Id = id ?? throw new ArgumentNullException(nameof(id));
        Shape = shape ?? throw new ArgumentNullException(nameof(shape));
        Enabled = enabled;
        ChainActive = chainActive;
        ActiveInHierarchy = activeInHierarchy;
        RootPosition = rootPosition.ToArray();
        RootRotation = rootRotation.ToArray();
        BoundsFollow = boundsFollow;
    }

    public string Id { get; }
    public ColliderShape Shape { get; }
    public bool Enabled { get; }
    public bool ChainActive { get; }
    public bool ActiveInHierarchy { get; }
    public IReadOnlyList<double> RootPosition { get; }
    public IReadOnlyList<double> RootRotation { get; }
    public bool BoundsFollow { get; }
}

public sealed class TrestleState
{
    public TrestleState(
        int id,
        string path,
        int parent,
        IEnumerable<double> localPosition,
        IEnumerable<double> localRotation,
        IEnumerable<double> localScale,
        bool activeSelf,
        bool activeInHierarchy,
        bool enabled,
        bool generated,
        IEnumerable<IReadOnlyList<double>?>? controlPoints,
        int beams,
        string beamHash
    )
    {
        Id = id;
        Path = path ?? "";
        Parent = parent;
        LocalPosition = localPosition.ToArray();
        LocalRotation = localRotation.ToArray();
        LocalScale = localScale.ToArray();
        ActiveSelf = activeSelf;
        ActiveInHierarchy = activeInHierarchy;
        Enabled = enabled;
        Generated = generated;
        ControlPoints = (controlPoints ?? Enumerable.Empty<IReadOnlyList<double>?>()).ToArray();
        Beams = beams;
        BeamHash = beamHash ?? "";
    }

    public int Id { get; }
    public string Path { get; }
    public int Parent { get; }
    public IReadOnlyList<double> LocalPosition { get; }
    public IReadOnlyList<double> LocalRotation { get; }
    public IReadOnlyList<double> LocalScale { get; }
    public bool ActiveSelf { get; }
    public bool ActiveInHierarchy { get; }
    public bool Enabled { get; }
    public bool Generated { get; }
    public IReadOnlyList<IReadOnlyList<double>?> ControlPoints { get; }
    public int Beams { get; }
    public string BeamHash { get; }

    internal static bool Same(TrestleState? a, TrestleState? b)
    {
        if (a == null || b == null)
            return a == null && b == null;
        return a.Id == b.Id
            && a.Path == b.Path
            && a.Parent == b.Parent
            && ObservedNumbers.Same(a.LocalPosition, b.LocalPosition)
            && ObservedNumbers.Same(a.LocalRotation, b.LocalRotation)
            && ObservedNumbers.Same(a.LocalScale, b.LocalScale)
            && a.ActiveSelf == b.ActiveSelf
            && a.ActiveInHierarchy == b.ActiveInHierarchy
            && a.Enabled == b.Enabled
            && a.Generated == b.Generated
            && ObservedNumbers.Same(a.ControlPoints, b.ControlPoints, ObservedNumbers.Same)
            && a.Beams == b.Beams
            && a.BeamHash == b.BeamHash;
    }
}

public sealed class ConstructionEntryState
{
    public ConstructionEntryState(int state, ConstructionCondition condition, IEnumerable<int?> targets)
    {
        State = state;
        Condition = condition;
        Targets = targets.ToArray();
    }

    public int State { get; }
    public ConstructionCondition Condition { get; }
    public IReadOnlyList<int?> Targets { get; }

    internal static bool Same(ConstructionEntryState a, ConstructionEntryState b) =>
        a.State == b.State && a.Condition == b.Condition && a.Targets.SequenceEqual(b.Targets);
}

public sealed class ConstructionSceneryState
{
    public ConstructionSceneryState(
        int id,
        string path,
        IEnumerable<double> localPosition,
        IEnumerable<double> localRotation,
        bool active,
        bool enabled,
        IEnumerable<string>? segments,
        IEnumerable<ConstructionEntryState> entries
    )
    {
        Id = id;
        Path = path ?? "";
        LocalPosition = localPosition.ToArray();
        LocalRotation = localRotation.ToArray();
        Active = active;
        Enabled = enabled;
        Segments = (segments ?? Enumerable.Empty<string>()).ToArray();
        Entries = entries.ToArray();
    }

    public int Id { get; }
    public string Path { get; }
    public IReadOnlyList<double> LocalPosition { get; }
    public IReadOnlyList<double> LocalRotation { get; }
    public bool Active { get; }
    public bool Enabled { get; }
    public IReadOnlyList<string> Segments { get; }
    public IReadOnlyList<ConstructionEntryState> Entries { get; }

    internal static bool Same(ConstructionSceneryState a, ConstructionSceneryState b) =>
        a.Id == b.Id
        && a.Path == b.Path
        && ObservedNumbers.Same(a.LocalPosition, b.LocalPosition)
        && ObservedNumbers.Same(a.LocalRotation, b.LocalRotation)
        && a.Active == b.Active
        && a.Enabled == b.Enabled
        && a.Segments.SequenceEqual(b.Segments, StringComparer.Ordinal)
        && ObservedNumbers.Same(a.Entries, b.Entries, ConstructionEntryState.Same);
}

public sealed class SeparateScenery
{
    public static readonly SeparateScenery None = new SeparateScenery(null, null);

    public SeparateScenery(IEnumerable<TrestleState?>? trestles, IEnumerable<ConstructionSceneryState>? construction)
    {
        Trestles = (trestles ?? Enumerable.Empty<TrestleState?>()).ToArray();
        Construction = (construction ?? Enumerable.Empty<ConstructionSceneryState>()).ToArray();
    }

    public IReadOnlyList<TrestleState?> Trestles { get; }
    public IReadOnlyList<ConstructionSceneryState> Construction { get; }

    internal static bool Same(SeparateScenery? a, SeparateScenery? b)
    {
        if (a == null || b == null)
            return a == null && b == null;
        return ObservedNumbers.Same(a.Trestles, b.Trestles, TrestleState.Same)
            && ObservedNumbers.Same(a.Construction, b.Construction, ConstructionSceneryState.Same);
    }
}

public sealed class BridgeObservation
{
    public BridgeObservation(
        ObjectState root,
        bool activeInHierarchy,
        IEnumerable<ColliderState> colliders,
        SeparateScenery? separateScenery
    )
    {
        Root = root ?? throw new ArgumentNullException(nameof(root));
        ActiveInHierarchy = activeInHierarchy;
        Colliders = colliders.ToArray();
        SeparateScenery = separateScenery ?? SeparateScenery.None;
    }

    public ObjectState Root { get; }
    public bool ActiveInHierarchy { get; }
    public IReadOnlyList<ColliderState> Colliders { get; }
    public SeparateScenery SeparateScenery { get; }
}

public sealed class BridgeScene : PlacementTargetHandler<BridgeObservation>
{
    public const string Structure = "bridge-colliders-v1";
    readonly Dictionary<object, BridgeObservation> firstObserved = new Dictionary<object, BridgeObservation>();

    public BridgeScene(ITargetWorld<BridgeObservation> world, Capability capability, GroundMasks? masks = null)
        : base(world, capability, masks) { }

    public override FamilyId FamilyId => FamilyId.Bridge;

    protected override ObjectState RootOf(BridgeObservation observation) => observation.Root;

    BridgeObservation Reference(object bridge)
    {
        if (!firstObserved.TryGetValue(bridge, out var value))
            firstObserved.Add(bridge, value = World.Observe(bridge));
        return value;
    }

    protected override void PreflightObserved(object target, BridgeObservation current)
    {
        if (current.Colliders.Count == 0)
            throw new RefusalException(
                RefusalCode.Structure,
                "The patcher can't edit this bridge because it has no colliders"
            );
        var difference = Layout(Reference(target), current);
        if (difference != null)
            throw new RefusalKindException(
                RefusalKind.ReloadRequired,
                "The bridge's collider state has changed since the patcher first checked it during this load: "
                    + difference
                    + ". "
                    + WindowGuidance.ReloadBeforeEditing
            );
    }

    public override object Capture(object target)
    {
        Reference(target);
        return base.Capture(target);
    }

    protected override void BeforeApply(object target) => Reference(target);

    protected override void VerifyAfterApply(
        object target,
        BridgeObservation before,
        Placement? expectedPlacement,
        bool expectedActive,
        BridgeObservation after
    )
    {
        if (VerifyRoot(after.Root, expectedPlacement, expectedActive) != null)
            throw new InvalidOperationException("The bridge's placement or activity didn't match the edit");
        var difference = VerifyExtra(target, before, after, restoring: false);
        if (difference != null)
            throw new InvalidOperationException("The bridge's colliders failed verification: " + difference);
    }

    protected override string? VerifyExtra(
        object target,
        BridgeObservation before,
        BridgeObservation after,
        bool restoring
    )
    {
        if (restoring && after.ActiveInHierarchy != before.ActiveInHierarchy)
            return "the patcher couldn't restore the previous activity of the bridge and its parts";
        return Layout(Reference(target), after)
            ?? Activity(before, after)
            ?? (
                SeparateScenery.Same(after.SeparateScenery, before.SeparateScenery)
                    ? null
                    : "separate track-owned scenery changed"
            );
    }

    static string? Layout(BridgeObservation expected, BridgeObservation current)
    {
        if (!expected.Colliders.Select(c => c.Id).SequenceEqual(current.Colliders.Select(c => c.Id)))
            return "collider identities changed";
        for (var i = 0; i < expected.Colliders.Count; i++)
        {
            var a = expected.Colliders[i];
            var b = current.Colliders[i];
            if (!ColliderShape.Same(a.Shape, b.Shape))
                return "shape of " + b.Id + " changed";
            if (a.Enabled != b.Enabled)
                return "enabled state of " + b.Id + " changed";
            if (
                !PlacementMath.Near(a.RootPosition, b.RootPosition)
                || !PlacementMath.SameRotation(a.RootRotation, b.RootRotation)
            )
                return b.Id + " no longer follows the bridge root";
            if (!b.BoundsFollow)
                return "physics shape of " + b.Id + " does not follow its transform";
        }
        return null;
    }

    static string? Activity(BridgeObservation before, BridgeObservation after)
    {
        for (var i = 0; i < after.Colliders.Count && i < before.Colliders.Count; i++)
        {
            var a = before.Colliders[i];
            var b = after.Colliders[i];
            if (a.ChainActive != b.ChainActive)
                return "activity below the bridge root changed for " + b.Id;
            if (b.ActiveInHierarchy != (after.ActiveInHierarchy && b.ChainActive))
                return "activity of " + b.Id + " does not follow the bridge root";
        }
        return null;
    }
}
