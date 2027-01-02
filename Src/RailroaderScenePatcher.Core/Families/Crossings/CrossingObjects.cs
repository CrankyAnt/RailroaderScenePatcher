// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Families.Crossings;

public interface ICrossingObjectWorld
{
    IEnumerable<string> MapIds { get; }
    IReadOnlyList<object> Find(string scene, string path);
    IReadOnlyList<string> PadMarkerIds(object crossing);
    double[] Position(object crossing);
    double[] Rotation(object crossing);
    bool Active(object crossing);
}

internal static class AddedToCrossing
{
    internal static TargetIdentity? CrossingOf(JObject item) =>
        PatchEngine.TryParseTarget(item[ModObjects.DestinationControllerMember] as JObject)
        ?? (
            item["placement"] is JObject placement
            && placement[Placement.SeparatePartMember] is not JValue { Value: true }
            && PatchEngine.TryParseTarget(item["target"] as JObject) is { } target
            && PatchEngine.TryParseSource(item[ModObjects.SourceMember] as JObject) is { } source
                ? CrossingOfCrossbuck(target, source.Identity)
                : null
        );

    internal static TargetIdentity? CrossingOfCrossbuck(TargetIdentity target, TargetIdentity source) =>
        target.Structure == SceneObjects.Structure
        && source.Structure == SceneObjects.Structure
        && ModObjects.ParentOf(source.Path) is { } crossing
        && crossing == ModObjects.ParentOf(target.Path)
            ? CrossingObjectScene.Identity(source.Scene, crossing, source.PadMarkerId)
            : null;
}

public sealed class CrossingObjectScene : SceneTargetHandler
{
    public const string Structure = "crossing-object-v1",
        ComponentType = "UnityEngine.Transform",
        RequiredVersion = "0.5.0";
    public const string NoEdits =
        "You can't edit this crossing as a whole. Edit its crossbucks and crossing pads separately.";
    public const string NoRelationships =
        "A crossing without signals doesn't support relationships. Edit the track bindings of its crossing pads separately.";
    public const string NoActivity =
        "Disabling this crossing would take its pads off the track. Enable or disable its crossbucks separately.";
    readonly ICrossingObjectWorld world;
    static readonly object Unmoved = new object();
    readonly WholeMove? crossing;

    public CrossingObjectScene(ICrossingObjectWorld world, Capability capability, WholeMove? crossing = null)
    {
        this.world = world ?? throw new ArgumentNullException(nameof(world));
        Capability = capability;
        this.crossing = crossing;
    }

    public bool MovesCrossing => crossing != null;

    public override DependentOutput Output(object target) => crossing?.Output(target) ?? DependentOutput.None;

    public override void RetryOutput(object target) => crossing?.RetryOutput(target);

    public static TargetIdentity Identity(string scene, string path, string? padMarkerId = null) =>
        new TargetIdentity(
            scene,
            path,
            ComponentType,
            Structure,
            String.IsNullOrEmpty(padMarkerId) ? null : padMarkerId
        );

    public static int CountObserved(
        IEnumerable<SceneObservation> entries,
        TargetIdentity target,
        Func<object, object?>? holderOf = null
    )
    {
        if (entries == null || target == null || target.Component != ComponentType || target.Structure != Structure)
            return 0;
        var below = ModObjects.Canonical(target.Path) + "/";
        var members = entries
            .Where(e =>
                e.Identity.Scene == target.Scene
                && ModObjects.Canonical(e.Identity.Path) is string path
                && path.StartsWith(below, StringComparison.Ordinal)
                && path.IndexOf('/', below.Length) < 0
            )
            .ToArray();
        var crossings = new Dictionary<object, List<string>>();
        foreach (var pad in members.Where(e => e.FamilyId == FamilyId.CrossingPad))
        {
            var holder = holderOf == null ? below : holderOf(pad.Handle);
            if (holder == null)
                continue;
            if (!crossings.TryGetValue(holder, out var ids))
                crossings[holder] = ids = new List<string>();
            var id = pad.OriginalPadMarkerId ?? pad.MarkerId;
            if (id is { Length: > 0 })
                ids.Add(id);
        }
        if (crossings.Count == 0 && ModObjects.IsRootPath(target.Path) && members.Length != 0)
            crossings[below] = new List<string>();
        return target.PadMarkerId == null
            ? crossings.Count
            : crossings.Values.Count(ids => ids.Contains(target.PadMarkerId, StringComparer.Ordinal));
    }

    public override IEnumerable<string> MapIds => world.MapIds;
    public override Capability Capability { get; }
    public override bool AcceptsPadMarkerId => true;

    public override IReadOnlyList<object> Resolve(TargetIdentity identity)
    {
        if (identity.Component != ComponentType || identity.Structure != Structure)
            return Array.Empty<object>();
        var found = world.Find(identity.Scene, identity.Path) ?? Array.Empty<object>();
        return identity.PadMarkerId == null
            ? found
            : found
                .Where(crossing =>
                    (world.PadMarkerIds(crossing) ?? Array.Empty<string>()).Contains(
                        identity.PadMarkerId,
                        StringComparer.Ordinal
                    )
                )
                .ToArray();
    }

    public override PadMarkerProblem? PadMarkerRefusal(TargetIdentity identity) =>
        identity.PadMarkerId == null || (identity.Component == ComponentType && identity.Structure == Structure)
            ? null
            : PadMarkerProblem.NotAccepted;

    public override FamilyId FamilyId => FamilyId.CrossingObject;

    public override void Preflight(object target) { }

    Placement Placed(object target) => new Placement(world.Position(target), world.Rotation(target));

    public override void CheckRelationships(object target, ObjectState state)
    {
        if (state == null)
            return;
        if (
            state.Marker != null
            || state.Coverage != null
            || state.Starter != null
            || state.Segments != null
            || state.MarkerId != null
        )
            throw new InvalidPatchDefinitionException(NoRelationships);
        if (crossing == null)
        {
            if (state.Active != null)
                throw new InvalidPatchDefinitionException(NoEdits);
            if (state.Follows || state.Placement != null && !Placements.Same(state.Placement, Placed(target)))
                throw new InvalidPatchDefinitionException(NoEdits);
            return;
        }
        if (state.Active != null)
            throw new InvalidPatchDefinitionException(NoActivity, refusalCode: RefusalCode.CrossingObjectActivity);
        var refusal = state.HasPlacement ? crossing.Refusal(target) : null;
        if (refusal != null)
            throw new RefusalException(refusal);
    }

    public override object Capture(object target) => crossing?.Capture(target) ?? Unmoved;

    public override ObjectState Read(object target) =>
        new ObjectState(Placed(target), world.Active(target), null, null);

    public override void Apply(object target, ObjectState state)
    {
        if (state?.Active != null && state.Active.Value != world.Active(target))
            throw new InvalidOperationException(crossing == null ? NoEdits : NoActivity);
        if (state?.Placement == null)
            return;
        if (crossing == null)
        {
            if (!Placements.Same(state.Placement, Placed(target)))
                throw new InvalidOperationException(NoEdits);
            return;
        }
        if (!crossing.At(target, state.Placement))
            crossing.Move(target, state.Placement);
    }

    public override bool Restore(object target, object snapshot) =>
        crossing == null || crossing.Restore(target, snapshot);
}
