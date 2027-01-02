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

internal enum PlacesInPlay
{
    Unknown,
    One,
    Several,
}

internal sealed class FeatureInstances
{
    sealed class Original(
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

    sealed class Pads(IReadOnlyList<string> ids, IReadOnlyList<int> onTakenTrack)
    {
        internal static readonly Pads None = new(Array.Empty<string>(), Array.Empty<int>());
        internal IReadOnlyList<string> Ids => ids;
        internal IReadOnlyList<int> OnTakenTrack => onTakenTrack;
    }

    sealed class Instance(string key, TargetIdentity identity, object built)
    {
        internal string Key => key;
        internal TargetIdentity Identity => identity;
        internal object Built => built;
    }

    readonly PatchEngine engine;
    readonly PatchEngine.RunContext run;
    readonly string owner;
    readonly HashSet<string> markerIds,
        detectionIds,
        standingApart = new(StringComparer.Ordinal);

    FeatureInstances(PatchEngine engine, PatchEngine.RunContext run, IReadOnlyCollection<JObject> variants)
    {
        this.engine = engine;
        this.run = run;
        owner = run.FileKey;
        markerIds = new(variants.SelectMany(MarkerIdClaims.Declarations), StringComparer.Ordinal);
        detectionIds = new(variants.SelectMany(PatchEngine.AdditionIds), StringComparer.Ordinal);
    }

    SceneTargetHandler Scene => engine.Scene;

    internal static PlacesInPlay PlacesOf(JObject item) =>
        CanBeDuplicated(PatchEngine.TryParseTarget(item["target"] as JObject)?.Structure, null)
            ? PlacesInPlay.Unknown
            : PlacesInPlay.One;

    internal static PlacesInPlay PlacesOf(PatchEngine engine, string owner, string key, JObject item)
    {
        if (PlacesOf(item) == PlacesInPlay.One)
            return PlacesInPlay.One;
        try
        {
            return OriginalIn(engine, owner, key, item) == null ? PlacesInPlay.One : PlacesInPlay.Several;
        }
        catch (InvalidOperationException)
        {
            return PlacesInPlay.Unknown;
        }
    }

    static bool CanBeDuplicated(string? structure, IReadOnlyList<FamilyId>? below) =>
        FamilyDescriptors.ByStructure(structure) is { } family
        && DuplicateState.FamilyRefusal(family.Id, below) == null;

    internal static IReadOnlyList<LastDecides> Place(
        PatchEngine engine,
        PatchEngine.RunContext run,
        ApplyingPatches patches
    )
    {
        if (patches.Several.Count == 0)
            return Array.Empty<LastDecides>();
        var instances = new FeatureInstances(engine, run, patches.File.Variants.Select(held => held.Item).ToArray());
        return patches.Settle(
            several =>
            {
                if (!run.Entries.TryGetValue(several.Key, out var item))
                    return true;
                instances.ExecuteAbove(item);
                if (instances.OriginalOf(several.Key, item) is not { } original)
                    return false;
                foreach (var variant in several.Others)
                    instances.Make(original, variant);
                return true;
            },
            run.Add
        );
    }

    void ExecuteAbove(JObject item)
    {
        if (PatchEngine.TryParseTarget(item["target"] as JObject) is not { } target)
            return;
        foreach (
            var above in run
                .Entries.Where(entry =>
                    PatchEngine.TryParseTarget(entry.Value["target"] as JObject) is { } holder && target.IsBelow(holder)
                )
                .Select(entry => entry.Key)
                .ToArray()
        )
            engine.Execute(above, run);
    }

    void Make(Original original, PlacedVariant variant)
    {
        var pads = Pads.None;
        var follows = original.IsModObject ? null : original.Template;
        if (Built(variant.Key, () => ItemOf(original, variant, out pads), follows) is not { } instance)
            return;
        foreach (var (key, part) in variant.Parts)
            Add(Free(key + "-" + variant.Key), () => PartOf(original, part, variant, pads, instance));
        foreach (var added in variant.Added)
        {
            var key = Free(added.Key + "-" + variant.Key);
            if (Built(key, () => ItemOfAdded(original, added, key, instance), null) is not { } builtAdded)
                continue;
            foreach (var (partKey, part) in added.Parts)
                Add(Free(partKey + "-" + variant.Key), () => PartOfAdded(added, part, builtAdded));
        }
        foreach (var pad in pads.OnTakenTrack)
            Add(Free("pad-" + variant.Key), () => DisabledPad(pad, instance));
    }

    Instance? Built(string key, Func<JObject?> make, object? follows)
    {
        if (
            !Add(key, make)
            || engine.Execute(key, run) is not { Applied: true, ResolvedTarget: { } built, Target: { } identity }
        )
            return null;
        ModObjects.Host(Scene)?.HoldAsFeatureInstance(built, follows);
        return new Instance(key, identity, built);
    }

    bool Add(string key, Func<JObject?> make)
    {
        try
        {
            if (make() is not { } item)
                return false;
            run.Add(key, item);
            return true;
        }
        catch (InvalidOperationException e)
        {
            run.Refuse(key, e);
            return false;
        }
    }

    string Free(string key) => run.Entries.ContainsKey(key) ? Free(key + "-part") : key;

    Original? OriginalOf(string key, JObject item)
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
            CanBeDuplicated(structure, (scene as IInspectionScene)?.FamiliesBelow(template))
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

    JObject ItemOf(Original original, PlacedVariant variant, out Pads pads)
    {
        pads = Pads.None;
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
                item["placement"] = ModificationJson.FixedJson(place);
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
            pads = SetPads(original, variant, item, random);
            SetDetection(original, variant, item);
        }
        return item;
    }

    Pads SetPads(Original original, PlacedVariant variant, JObject item, Random random)
    {
        if (
            ModObjects.PadScene(Scene) is not { } host
            || host.PartMarkers(original.Template) is not { Count: > 0 } pads
        )
            return Pads.None;
        var ids = pads.Select(pad => NewMarkerId(pad, random)).ToArray();
        item[ModObjects.PartMarkerIdsMember] = new JArray(ids.Cast<object>().ToArray());
        if (original.IsModObject)
            return new Pads(ids, Array.Empty<int>());
        var state = PatchEngine.Parse(item).State;
        var place = engine.Evaluate(state, state.Following?.LastPlace).Placement
            ?? throw new InvalidOperationException(ModObjects.NeedsPlacement);
        var (locations, onTakenTrack) = PadTracks(
            engine,
            host,
            original.Template,
            place,
            variant.Parts.Select(part => part.Item)
        );
        item[ModObjects.PartTrackLocationsMember] = new JArray(
            locations.Select(location => (object)ModificationJson.LocationJson(location)).ToArray()
        );
        return new Pads(ids, onTakenTrack);
    }

    internal static (IReadOnlyList<TrackLocation> Locations, IReadOnlyList<int> OnTakenTrack) PadTracks(
        PatchEngine engine,
        ModObjectHost host,
        object crossing,
        Placement place,
        IEnumerable<JObject> parts
    )
    {
        var pads = host.PartMarkers(crossing);
        var edited = parts
            .Select(part => PatchEngine.Parse(part))
            .Where(part => part.Identity.Structure == CrossingPadScene.Structure)
            .ToLookup(part => engine.ResolveOrNull(part.Identity), part => part.State.Marker?.Location);
        var copies = CrossingCopyPads.At(host, crossing, pads, place);
        var tracks = engine.SceneTracks;
        var locations = pads.Select(
                (pad, i) =>
                    edited[pad].LastOrDefault(location => location != null)
                    ?? tracks?.TrackAt(copies.Positions[i])
                    ?? throw new InvalidOperationException(ModObjects.NoPadTrack)
            )
            .ToArray();
        return (
            locations,
            copies
                .OnTakenTrack(locations, tracks as IContinuousTrack)
                .Where(index => !edited.Contains(pads[index]))
                .ToArray()
        );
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
                additions[NewDetectionId(circuit.Key.Id + "-" + variant.Key)] = ModificationJson.CircuitJson(
                    CircuitCoverage.Added(ranges[0], ranges[1], ranges[2])
                );
        CrossingCoverage.Write(item, additions.Count == 0 ? null : new JObject { ["additions"] = additions });
    }

    string? PadIdOf(Original original, PlacedVariant variant, Pads pads, TargetIdentity pad)
    {
        if (pads.Ids.Count == 0)
            return null;
        var index = original.IsModObject
            ? Array.IndexOf(PatchEngine.Parse(variant.Item).PartMarkerIds, pad.MarkerId)
            : ModObjects.Host(Scene)?.PartMarkers(original.Template).ToList().IndexOf(engine.ResolveUnique(pad)) ?? -1;
        return index < 0 ? null : pads.Ids[index];
    }

    string NewDetectionId(string id) => detectionIds.Add(id) ? id : NewDetectionId(id + "-2");

    JObject DisabledPad(int index, Instance instance)
    {
        var host = ModObjects.PadScene(Scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);
        var path = host.PartPath(instance.Built, host.PartMarkers(instance.Built)[index])
            ?? throw new InvalidOperationException(ModObjects.Unavailable);
        return new JObject
        {
            ["target"] = ModObjects.PadOf(instance.Identity, path).ToJson(),
            ["active"] = false,
            ["dependsOn"] = new JArray(instance.Key),
        };
    }

    JObject Copied(JObject item, string? without, string? with)
    {
        var copy = PreservingJson.Copy(item);
        ModFeature.Write(copy, Array.Empty<ModFeature>());
        var needed = (copy["dependsOn"] as JArray ?? new JArray())
            .Select(id => (string?)id)
            .OfType<string>()
            .Where(id => id != without && run.Entries.ContainsKey(id));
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

    JObject? ItemOfAdded(Original crossing, PlacedVariant added, string key, Instance instance)
    {
        var item = Copied(added.Item, crossing.Key, instance.Key);
        var modification = PatchEngine.Parse(item);
        var from = modification.Identity;
        item["target"] = new TargetIdentity(
            from.Scene,
            instance.Identity.Path + "/" + ModObjects.Path(ModObjects.NameOf(from.Path), owner, key),
            from.Component,
            from.Structure
        ).ToJson();
        if (
            modification.Source is { Identity: var source }
            && AddedToCrossing.CrossingOfCrossbuck(from, source) != null
        )
            return CrossbuckOf(crossing, added, modification, item, source, instance);
        item[ModObjects.DestinationControllerMember] = instance.Identity.ToJson();
        if (crossing.IsModObject)
            return item;
        var masts = (Scene as SceneCapabilities)?.MastCapability
            ?? throw new InvalidOperationException(ModObjects.Unavailable);
        var recorded = engine.Evaluate(modification.State, modification.State.Following?.LastPlace).Placement
            ?? throw new InvalidOperationException(ModObjects.NeedsPlacement);
        var carried = GroupChecks.Carried(
            PlaceInMap(crossing.Template),
            PlaceInMap(instance.Built),
            masts.MapForController(crossing.Template, Plain(recorded))
        );
        item["placement"] = ModificationJson.FixedJson(Plain(masts.RecordForController(instance.Built, carried)));
        return item;
    }

    JObject? CrossbuckOf(
        Original crossing,
        PlacedVariant added,
        PatchEngine.Modification crossbuck,
        JObject item,
        TargetIdentity source,
        Instance instance
    )
    {
        var sourceAtInstance = Below(source, crossing.Identity, instance.Identity);
        sourceAtInstance.PadMarkerId = null;
        item[ModObjects.SourceMember] = sourceAtInstance.ToJson();
        var template = engine.ResolveUnique(source);
        if (crossbuck.State.Placement is { } recorded && StandsWithCrossing(template, recorded))
        {
            item["placement"] = ModificationJson.FixedJson(
                RecordedAt(crossing, instance, template, engine.ResolveUnique(sourceAtInstance), recorded)
            );
            return item;
        }
        var placement = added.Item["placement"];
        if (
            run.Entries.TryGetValue(added.Key, out var standing) && JToken.DeepEquals(standing["placement"], placement)
            || !standingApart.Add(added.Key + "\n" + placement)
        )
            return null;
        if (crossbuck.State.Placement is { Following: null } apart)
            item["placement"] = ModificationJson.FixedJson(apart.Position, apart.Rotation, true);
        return item;
    }

    bool StandsWithCrossing(object template, Placement recorded) =>
        recorded.Following == null
        && (
            recorded.SeparatePart is { } separate
                ? !separate
                : SceneObjectRules.WithinGroupRange(
                    Scene.InMap(template, recorded).Position,
                    PlaceInMap(template).Position
                )
        );

    Placement RecordedAt(Original crossing, Instance instance, object template, object target, Placement recorded) =>
        Scene.Recorded(
            target,
            GroupChecks.Carried(
                PlaceInMap(crossing.Template),
                PlaceInMap(instance.Built),
                Plain(Scene.InMap(template, recorded))
            )
        );

    JObject PartOfAdded(PlacedVariant added, JObject part, Instance instance)
    {
        var item = Copied(part, added.Key, instance.Key);
        var whole = PatchEngine.ParseTarget(added.Item["target"] as JObject);
        item["target"] = Below(PatchEngine.ParseTarget(item["target"] as JObject), whole, instance.Identity).ToJson();
        return item;
    }

    static TargetIdentity Below(TargetIdentity part, TargetIdentity whole, TargetIdentity instance) =>
        part.At(instance.Path + ModObjects.Canonical(part.Path).Substring(ModObjects.Canonical(whole.Path).Length));

    JObject? PartOf(Original original, JObject part, PlacedVariant variant, Pads pads, Instance instance)
    {
        var item = Copied(part, original.Key, instance.Key);
        item.Remove(ReplacementMarkerIds.Member);
        if (ModificationJson.Empty(item))
            return null;
        var from = PatchEngine.ParseTarget(item["target"] as JObject);
        var target = Below(from, original.Identity, instance.Identity);
        target.PadMarkerId = null;
        if (target.MarkerId != null)
            target.MarkerId = PadIdOf(original, variant, pads, from) ?? target.MarkerId;
        if (!original.IsModObject)
        {
            var source = engine.ResolveUnique(from);
            if (target.MapPosition != null)
            {
                var at = GroupChecks
                    .Carried(PlaceInMap(original.Template), PlaceInMap(instance.Built), PlaceInMap(source))
                    .Position;
                target.MapPosition = new[] { at[0], at[2] };
            }
            if (PatchEngine.Parse(item).State.Placement is { } recorded && !engine.IsSeparatePart(recorded, source))
                item["placement"] = ModificationJson.FixedJson(
                    RecordedAt(original, instance, source, engine.ResolveUnique(target), recorded)
                );
        }
        item["target"] = target.ToJson();
        return item;
    }
}
