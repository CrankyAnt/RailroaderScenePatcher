// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Runtime;

internal sealed class FeatureInstances(
    PatchEngine engine,
    string owner,
    IReadOnlyCollection<JObject> variants,
    Func<string, bool> applies
)
{
    internal sealed class Original(
        string key,
        PatchEngine.Modification modification,
        object template,
        TargetIdentity? mastController
    )
    {
        internal string Key => key;
        internal TargetIdentity Identity => modification.Identity;
        internal bool IsModObject => modification.Source != null;
        internal object Template => template;
        internal TargetIdentity? MastController => mastController;
    }

    readonly HashSet<string> markerIds = new(variants.SelectMany(MarkerIdClaims.Declarations), StringComparer.Ordinal);
    readonly HashSet<string> detectionIds = new(variants.SelectMany(PatchEngine.AdditionIds), StringComparer.Ordinal);
    readonly Dictionary<string, string[]> padIds = new(StringComparer.Ordinal);
    readonly Dictionary<string, IReadOnlyList<int>> padsOnTakenTrack = new(StringComparer.Ordinal);

    SceneTargetHandler Scene => engine.Scene;

    internal Original? OriginalOf(string key, JObject item)
    {
        try
        {
            return OriginalIn(engine, owner, key, item);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    internal static bool? InOnePlaceOnly(PatchEngine engine, string owner, string key, JObject item)
    {
        if (!ApplyingPatches.CanStandInSeveralPlaces(item))
            return true;
        try
        {
            return OriginalIn(engine, owner, key, item) == null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    static Original? OriginalIn(PatchEngine engine, string owner, string key, JObject item)
    {
        var scene = engine.Scene;
        if (ModObjects.Scene(scene) == null)
            return null;
        var modification = PatchEngine.Parse(item, owner, key);
        var template = modification.Source is { } source
            ? engine.TemplateOf(modification, source)
            : engine.ResolveUnique(modification.Identity);
        var structure = modification.Identity.Structure;
        var mast = structure == ExistingEquipmentScene.MastStructure;
        var controller = mast
            ? modification.DestinationController ?? ControllerAbove(scene, modification.Identity)
            : null;
        return
            FamilyDescriptors.ByStructure(structure) is { } family
            && DuplicateState.FamilyRefusal(family.Id, (scene as IInspectionScene)?.FamiliesBelow(template)) == null
            && (!mast || controller != null)
            && (structure != CrossingPadScene.Structure || ModObjects.PadScene(scene) != null)
            ? new Original(key, modification, template, controller)
            : null;
    }

    static TargetIdentity? ControllerAbove(SceneTargetHandler scene, TargetIdentity mast) =>
        ModObjects
            .MastScene(scene)
            ?.MastControllers()
            .Select(controller => controller.Identity)
            .Where(mast.IsBelow)
            .OrderByDescending(controller => controller.Depth)
            .FirstOrDefault();

    internal JObject ItemOf(Original original, PlacedVariant variant)
    {
        var item = Copied(variant.Item, null, null);
        var from = original.Identity;
        var parent = ParentFor(original);
        var name = ModObjects.Path(ModObjects.NameOf(from.Path), owner, variant.Key);
        item["target"] = new TargetIdentity(
            from.Scene,
            parent == null ? name : parent + "/" + name,
            from.Component,
            ModObjects.StructureOf(from.Structure)
        ).ToJson();
        if (!original.IsModObject)
        {
            item[ModObjects.SourceMember] = from.ToJson();
            if (original.MastController is { } controller)
                item[ModObjects.DestinationControllerMember] = controller.ToJson();
            if (FixedPlaceOf(original, PatchEngine.Parse(variant.Item).State) is { } place)
                item["placement"] = PatchEditingSession.FixedJson(place);
            if (
                item["active"] == null
                && !ModObjects.HasCrossingPads(from.Structure)
                && Scene.Read(original.Template).Active == false
            )
                item["active"] = false;
        }
        item.Remove(ReplacementMarkerIds.Member);
        var random = RandomFor(variant.Key);
        if (ModObjects.IsSceneMarker(from.Structure))
            item[ReplacementMarkerIds.Member] = NewMarkerId(original.Template, random);
        if (ModObjects.HasCrossingPads(from.Structure))
        {
            SetPads(original, variant, item, random);
            SetDetection(original, variant, item);
        }
        return item;
    }

    void SetPads(Original original, PlacedVariant variant, JObject item, Random random)
    {
        if (
            ModObjects.PadScene(Scene) is not { } host
            || host.PartMarkers(original.Template) is not { Count: > 0 } pads
        )
            return;
        var ids = pads.Select(pad => NewMarkerId(pad, random)).ToArray();
        padIds[variant.Key] = ids;
        item[ModObjects.PartMarkerIdsMember] = new JArray(ids.Cast<object>().ToArray());
        if (original.IsModObject)
            return;
        var state = PatchEngine.Parse(item).State;
        var place = engine.Evaluate(state, state.Following?.LastPlace).Placement
            ?? throw new InvalidOperationException(ModObjects.NeedsPlacement);
        var edited = variant
            .Parts.Select(part => PatchEngine.Parse(part.Item))
            .Where(part => part.Identity.Structure == CrossingPadScene.Structure)
            .ToLookup(part => engine.ResolveOrNull(part.Identity), part => part.State.Marker?.Location);
        var copies = CrossingCopyPads.At(host, original.Template, pads, place);
        var tracks = engine.SceneTracks;
        var locations = pads.Select(
                (pad, i) =>
                    edited[pad].LastOrDefault(location => location != null)
                    ?? tracks?.TrackAt(copies.Positions[i])
                    ?? throw new InvalidOperationException(ModObjects.NoPadTrack)
            )
            .ToArray();
        item[ModObjects.PartTrackLocationsMember] = new JArray(
            locations.Select(location => (object)PatchEditingSession.LocationJson(location)).ToArray()
        );
        padsOnTakenTrack[variant.Key] = copies
            .OnTakenTrack(locations, tracks as IContinuousTrack)
            .Where(index => !edited.Contains(pads[index]))
            .ToArray();
    }

    void SetDetection(Original original, PlacedVariant variant, JObject item)
    {
        var own = PatchEngine.Parse(variant.Item).State.Coverage;
        var coverage = original.IsModObject
            ? own
            : CrossingCoverage.Overlay(engine.Underlying(original.Template).Coverage, own);
        var additions = new JObject();
        foreach (var circuit in coverage?.Circuits ?? Array.Empty<KeyValuePair<CircuitKey, CircuitCoverage>>())
            if (
                circuit.Value.CurrentRanges is { } ranges
                && !ranges.Any(range => TrackLocation.Same(range.From, range.To))
            )
                additions[NewDetectionId(circuit.Key.Id + "-" + variant.Key)] = PatchEditingSession.CircuitJson(
                    CircuitCoverage.Added(ranges[0], ranges[1], ranges[2])
                );
        CrossingCoverage.Write(item, additions.Count == 0 ? null : new JObject { ["additions"] = additions });
    }

    string? PadIdOf(Original original, PlacedVariant variant, TargetIdentity pad)
    {
        if (!padIds.TryGetValue(variant.Key, out var ids))
            return null;
        var index = original.IsModObject
            ? Array.IndexOf(PatchEngine.Parse(variant.Item).PartMarkerIds, pad.MarkerId)
            : ModObjects.Host(Scene)?.PartMarkers(original.Template).ToList().IndexOf(engine.ResolveUnique(pad)) ?? -1;
        return index < 0 ? null : ids[index];
    }

    string NewDetectionId(string id) => detectionIds.Add(id) ? id : NewDetectionId(id + "-2");

    internal IReadOnlyList<int> PadsOnTakenTrack(string instanceKey) =>
        padsOnTakenTrack.TryGetValue(instanceKey, out var pads) ? pads : Array.Empty<int>();

    internal JObject DisabledPad(int index, string instanceKey, TargetIdentity instance, object built)
    {
        var host = ModObjects.PadScene(Scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);
        var path = host.PartPath(built, host.PartMarkers(built)[index])
            ?? throw new InvalidOperationException(ModObjects.Unavailable);
        return new JObject
        {
            ["target"] = ModObjects.PadOf(instance, path).ToJson(),
            ["active"] = false,
            ["dependsOn"] = new JArray(instanceKey),
        };
    }

    JObject Copied(JObject item, string? without, string? with)
    {
        var copy = PreservingJson.Copy(item);
        ModFeature.Write(copy, Array.Empty<ModFeature>());
        var needed = (copy["dependsOn"] as JArray ?? new JArray())
            .Select(id => (string?)id)
            .OfType<string>()
            .Where(id => id != without && applies(id));
        copy["dependsOn"] = new JArray((with == null ? needed : needed.Append(with)).Cast<object>().ToArray());
        return copy;
    }

    string? ParentFor(Original original)
    {
        var path = original.Identity.Path;
        var parent = ModObjects.ParentOf(path);
        if (original.MastController is { } controller)
            return controller.Path;
        if (original.IsModObject)
            return parent;
        var group = ModObjects.StandsBesideHolder(original.Identity.Structure) ? parent : GroupOf(original);
        return group == null ? parent : ModObjects.ParentOf(group);
    }

    string? GroupOf(Original original)
    {
        var path = original.Identity.Path;
        return
            Scene.HomeGroup(original.Template) is { } group
            && !ReferenceEquals(group, original.Template)
            && ModObjects.Host(Scene)?.PartPath(group, original.Template) is { } relative
            && path.EndsWith("/" + relative, StringComparison.Ordinal)
            ? path.Substring(0, path.Length - relative.Length - 1)
            : null;
    }

    Placement? FixedPlaceOf(Original original, ObjectState state)
    {
        if (original.Identity.Structure == CrossingPadScene.Structure)
            return
                state.Marker?.Location is { } location
                && engine.SceneTracks is { } tracks
                && FollowAnchor.At(location) is var anchor
                && TrackLocationRule.Problem(tracks, anchor) == null
                && engine.TrackPose(anchor) is var pose
                ? new Placement(pose.Position, pose.Rotation)
                : PlaceInMap(original.Template);
        if (state.Placement is not { } recorded)
            return null;
        var place = Plain(Scene.InMap(original.Template, recorded));
        return original.MastController is { } controller && (Scene as SceneCapabilities)?.MastCapability is { } masts
            ? Plain(masts.RecordForController(engine.ResolveUnique(controller), place))
            : place;
    }

    static Placement Plain(Placement placement) => new(placement.Position, placement.Rotation);

    Placement PlaceInMap(object target) =>
        Scene.Read(target).Placement is { } placement
            ? Plain(Scene.InMap(target, placement))
            : throw new InvalidOperationException("Map coordinates are unavailable");

    Random RandomFor(string key) =>
        new((owner + "\n" + key).Aggregate(17, (hash, letter) => unchecked(hash * 31 + letter)));

    string NewMarkerId(object marker, Random random) =>
        ModObjectOperations.NewMarkerId(
            Scene,
            marker,
            random.Next,
            markerIds,
            markerIds,
            engine.OtherMarkerIdClaims(owner)
        );

    internal JObject MastOf(
        Original crossing,
        PlacedVariant mast,
        string key,
        PlacedVariant variant,
        TargetIdentity instance,
        object built
    )
    {
        var item = Copied(mast.Item, crossing.Key, variant.Key);
        var modification = PatchEngine.Parse(item);
        var from = modification.Identity;
        item["target"] = new TargetIdentity(
            from.Scene,
            instance.Path + "/" + ModObjects.Path(ModObjects.NameOf(from.Path), owner, key),
            from.Component,
            from.Structure
        ).ToJson();
        item[ModObjects.DestinationControllerMember] = instance.ToJson();
        if (crossing.IsModObject)
            return item;
        var masts = (Scene as SceneCapabilities)?.MastCapability
            ?? throw new InvalidOperationException(ModObjects.Unavailable);
        var recorded = engine.Evaluate(modification.State, modification.State.Following?.LastPlace).Placement
            ?? throw new InvalidOperationException(ModObjects.NeedsPlacement);
        var carried = GroupChecks.Carried(
            PlaceInMap(crossing.Template),
            PlaceInMap(built),
            masts.MapForController(crossing.Template, Plain(recorded))
        );
        item["placement"] = PatchEditingSession.FixedJson(Plain(masts.RecordForController(built, carried)));
        return item;
    }

    internal JObject PartOfMast(PlacedVariant mast, JObject part, string key, TargetIdentity instance)
    {
        var item = Copied(part, mast.Key, key);
        var whole = PatchEngine.ParseTarget(mast.Item["target"] as JObject);
        item["target"] = Below(PatchEngine.ParseTarget(item["target"] as JObject), whole, instance).ToJson();
        return item;
    }

    static TargetIdentity Below(TargetIdentity part, TargetIdentity whole, TargetIdentity instance) =>
        part.At(instance.Path + ModObjects.Canonical(part.Path).Substring(ModObjects.Canonical(whole.Path).Length));

    internal JObject? PartOf(
        Original original,
        JObject part,
        PlacedVariant variant,
        TargetIdentity instance,
        object built
    )
    {
        var item = Copied(part, original.Key, variant.Key);
        item.Remove(ReplacementMarkerIds.Member);
        if (PatchEditingSession.Empty(item))
            return null;
        var from = PatchEngine.ParseTarget(item["target"] as JObject);
        var target = Below(from, original.Identity, instance);
        target.PadMarkerId = null;
        if (target.MarkerId != null)
            target.MarkerId = PadIdOf(original, variant, from) ?? target.MarkerId;
        if (!original.IsModObject)
        {
            var source = engine.ResolveUnique(from);
            Placement before = PlaceInMap(original.Template),
                now = PlaceInMap(built);
            if (target.MapPosition != null)
            {
                var at = GroupChecks.Carried(before, now, PlaceInMap(source)).Position;
                target.MapPosition = new[] { at[0], at[2] };
            }
            if (
                PatchEngine.Parse(item).State.Placement is { } recorded
                && !(recorded.SeparatePart ?? Scene.Read(source).Placement?.SeparatePart ?? false)
            )
                item["placement"] = PatchEditingSession.FixedJson(
                    Scene.Recorded(
                        engine.ResolveUnique(target),
                        GroupChecks.Carried(before, now, Plain(Scene.InMap(source, recorded)))
                    )
                );
        }
        item["target"] = target.ToJson();
        return item;
    }
}
