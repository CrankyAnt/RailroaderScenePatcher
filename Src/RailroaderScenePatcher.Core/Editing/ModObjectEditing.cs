// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal static class ModObjectOperations
{
    static readonly Random MarkerIdRandom = new Random();

    internal static (string Key, string Path)? ModObject(ScenePatchFile? document, TargetIdentity? target)
    {
        if (document == null || target == null)
            return null;
        foreach (var item in document.Items)
            if (
                item[ModObjects.SourceMember] != null
                && PatchEditingSession.Targets(item, target)
                && (string?)item["target"]?["path"] is string path
            )
                return (ScenePatchFile.Key(item), path);
        return null;
    }

    internal static string? ModObjectKey(ScenePatchFile? document, TargetIdentity? target) =>
        ModObject(document, target)?.Key;

    internal static TargetIdentity? DuplicateSource(
        ScenePatchFile? document,
        PatchEngine engine,
        string scenePatchFileKey,
        TargetIdentity? target
    ) => target == null ? null : SourceOf(document, engine, scenePatchFileKey, target);

    static TargetIdentity SourceOf(
        ScenePatchFile? document,
        PatchEngine engine,
        string scenePatchFileKey,
        TargetIdentity target
    )
    {
        if (
            document == null
            || ModObjectKey(document, target) is not { } key
            || !(document.Modifications[key] is JObject entry)
        )
            return !ModObjects.Within(target.Path) ? target
                : engine.UnderlyingCreation(target)?.Modification.Source is { } source ? source.Identity
                : new TargetIdentity(target.Scene, ModObjects.Plain(target.Path), target.Component, target.Structure);
        try
        {
            return PatchEngine.Parse(entry, scenePatchFileKey, key).Source?.Identity ?? target;
        }
        catch (InvalidOperationException)
        {
            return target;
        }
    }

    internal static IReadOnlyList<TargetIdentity> MastControllersAt(SceneTargetHandler scene, Placement? placement)
    {
        var world = ModObjects.MastScene(scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);
        var at = PatchEngine.CheckPlacement(placement?.Position, placement?.Rotation);
        return ModObjects.NearestMastControllers(world, at.Position);
    }

    internal static (
        string Key,
        TargetIdentity Identity,
        JObject Value,
        IReadOnlyList<int> PadsOnTakenTrack
    ) PreparePlacement(
        ScenePatchFile document,
        PatchEngine engine,
        string scenePatchFileKey,
        TargetIdentity inspectedObject,
        Placement? placement,
        InspectedTarget? inspected,
        string? group,
        Func<int, int>? next,
        TargetIdentity? mastController,
        Func<TargetIdentity, string, string> newId,
        Func<HashSet<string>> fileMarkerIds
    )
    {
        var scene = engine.Scene;
        if (inspectedObject == null)
            throw new ArgumentNullException(nameof(inspectedObject));
        if (ModObjects.Scene(scene) == null)
            throw new InvalidOperationException(ModObjects.Unavailable);
        var at = PatchEngine.CheckPlacement(placement?.Position, placement?.Rotation);
        var origin = engine.ResolveUnique(inspectedObject);
        inspected?.Validate(scene, inspectedObject, origin);
        if (
            scene is IInspectionScene inspection
            && inspection.Observe(origin, inspectedObject) is { } source
            && DuplicateState.ReasonRefusal(source, inspection.FamiliesBelow(origin)) is { } refusal
        )
            throw new RefusalException(refusal);
        var mastSource = engine.MastCopyOf(origin);
        var from = mastSource?.Source?.Identity ?? SourceOf(document, engine, scenePatchFileKey, inspectedObject);
        var key = newId(
            new TargetIdentity(from.Scene, ModObjects.Plain(from.Path), from.Component),
            ModObjects.KeyPrefix
        );
        if (group == null && ModObjects.StandsBesideHolder(from.Structure))
            group = ModObjects.ParentOf(ModObjects.Plain(from.Path));
        var beside = ModObjects.Beside(
            ModObjects.Within(inspectedObject.Path) && group == null ? inspectedObject.Path : from.Path,
            group
        );
        var identity = new TargetIdentity(
            from.Scene,
            ModObjects.Path(beside, scenePatchFileKey, key),
            from.Component,
            ModObjects.StructureOf(from.Structure)
        );
        TargetIdentity? destination = null;
        if (identity.Structure == ExistingEquipmentScene.MastStructure)
        {
            var nearest = MastControllersAt(scene, at);
            if (nearest.Count == 0)
                throw new InvalidOperationException(ModObjects.NoMastController);
            destination =
                mastController == null && nearest.Count == 1
                    ? nearest[0]
                    : nearest.FirstOrDefault(candidate => TargetIdentity.SameObject(candidate, mastController));
            if (destination == null)
                throw new InvalidOperationException(
                    mastController == null ? ModObjects.ChooseMastController : ModObjects.MastControllerChanged
                );
            var controller = engine.ResolveUnique(destination);
            var masts = (scene as SceneCapabilities)?.MastCapability
                ?? throw new InvalidOperationException(ModObjects.Unavailable);
            at = masts.RecordForController(controller, at);
            identity = new TargetIdentity(
                destination.Scene,
                destination.Path + "/" + ModObjects.Path(ModObjects.NameOf(from.Path), scenePatchFileKey, key),
                from.Component,
                identity.Structure
            );
        }
        var value = new JObject
        {
            ["target"] = identity.ToJson(),
            [ModObjects.SourceMember] = SourceJson(document, engine, inspectedObject, from, origin, mastSource),
        };
        if (destination != null)
            value[ModObjects.DestinationControllerMember] = destination.ToJson();
        var drawn = new HashSet<string>(StringComparer.Ordinal);
        var isMarker = ModObjects.IsSceneMarker(identity.Structure);
        object holder;
        try
        {
            holder = engine.ResolveUnique(from);
        }
        catch (InvalidOperationException)
        {
            holder = origin;
        }
        var parts = ModObjects.Host(scene)?.PartMarkers(holder) ?? Array.Empty<object>();
        var whistleSigns = ModObjects.HasCrossingPads(identity.Structure)
            ? ModObjects.Host(scene)?.WhistleSigns(holder) ?? Array.Empty<object>()
            : Array.Empty<object>();
        if (isMarker || parts.Count != 0 || whistleSigns.Count != 0)
        {
            var file = fileMarkerIds();
            var other = engine.OtherMarkerIdClaims(scenePatchFileKey);
            if (isMarker)
                value[ReplacementMarkerIds.Member] = NewMarkerId(scene, holder, next, drawn, file, other);
            if (parts.Count != 0)
                value[ModObjects.PartMarkerIdsMember] = NewMarkerIds(parts);
            if (whistleSigns.Count != 0)
                value[ModObjects.WhistleSignMarkerIdsMember] = NewMarkerIds(whistleSigns);

            JArray NewMarkerIds(IReadOnlyList<object> markers) =>
                new JArray(
                    markers.Select(marker => (object)NewMarkerId(scene, marker, next, drawn, file, other)).ToArray()
                );
        }
        IReadOnlyList<int> padsOnTakenTrack = Array.Empty<int>();
        if (ModObjects.HasCrossingPads(identity.Structure) && parts.Count != 0)
        {
            var pads = ModObjects.PadScene(scene) ?? throw new InvalidOperationException(ModObjects.Unavailable);
            var tracks = scene as ITrackPoseScene ?? (scene as SceneCapabilities)?.Tracks;
            var copyPads = CrossingCopyPads.At(pads, holder, parts, at);
            var locations = new List<TrackLocation>();
            foreach (var padAt in copyPads.Positions)
                locations.Add(
                    tracks?.TrackAt(padAt) ?? throw new InvalidOperationException(ModObjects.NoCrossingPadTrack)
                );
            value[ModObjects.PartTrackLocationsMember] = new JArray(
                locations.Select(location => (object)PatchEditingSession.LocationJson(location)).ToArray()
            );
            padsOnTakenTrack = copyPads.OnTakenTrack(locations, tracks as IContinuousTrack);
        }
        value["placement"] = PatchEditingSession.FixedJson(at);
        var isPad = identity.Structure == CrossingPadScene.Structure;
        if (isPad || ModObjects.BindsAtPlacement(identity.Structure))
        {
            var track = (scene as ITrackPoseScene ?? (scene as SceneCapabilities)?.Tracks)?.TrackAt(at.Position);
            if (isPad)
            {
                if (track == null)
                    throw new InvalidOperationException(ModObjects.NoPadTrack);
                track = engine.StoredBinding(origin, MarkerBinding.At(track))?.Location ?? track;
            }
            value["relationships"] = new JObject
            {
                ["trackMarker"] =
                    track == null ? new JObject { ["detach"] = true } : PatchEditingSession.LocationJson(track),
            };
        }
        var destinationKey = ModObjectKey(document, destination);
        value["dependsOn"] = destinationKey == null ? new JArray() : new JArray(destinationKey);
        return (key, identity, value, padsOnTakenTrack);
    }

    static string NewMarkerId(
        SceneTargetHandler scene,
        object source,
        Func<int, int>? next,
        HashSet<string> drawn,
        HashSet<string> file,
        IReadOnlyDictionary<string, List<PatchSource>> other
    )
    {
        if (!scene.SupportsMarkerId)
            throw new RefusalException(RefusalCode.Replacement, ReplacementMarkerIds.NotSupported);
        var id = ReplacementMarkerIds.Generate(
            next ?? MarkerIdRandom.Next,
            candidate =>
                drawn.Contains(candidate)
                    ? new MarkerIdProblem(MarkerIdProblemKind.Taken, ReplacementMarkerIds.Shared(candidate))
                    : MarkerIdClaims.Refusal(candidate, file, other) ?? scene.NewMarkerIdRefusal(source, candidate),
            out var reason
        );
        if (id == null)
            throw new InvalidOperationException(reason);
        drawn.Add(id);
        return id;
    }

    static JObject SourceJson(
        ScenePatchFile document,
        PatchEngine engine,
        TargetIdentity inspectedObject,
        TargetIdentity from,
        object origin,
        PatchEngine.Modification? mastSource
    )
    {
        var key = ModObjectKey(document, inspectedObject);
        if (key != null && document.Modifications[key]?[ModObjects.SourceMember] is JObject written)
            return (JObject)written.DeepClone();
        if (engine.UnderlyingCreation(inspectedObject)?.Entry[ModObjects.SourceMember] is JObject underlying)
            return (JObject)underlying.DeepClone();
        var json = from.ToJson();
        var build = mastSource == null ? ModObjects.Host(engine.Scene)?.BuildOf(origin) : mastSource.Source?.Build;
        if (!String.IsNullOrEmpty(build))
            json[ModObjects.BuildMember] = build;
        return json;
    }

    internal static List<string> ModObjectChildKeys(ScenePatchFile document, string key, string path)
    {
        var below = path + "/";
        return document
            .Modifications.Properties()
            .Where(p =>
                p.Name != key
                && p.Value is JObject item
                && item["target"] is JObject target
                && target["path"]?.Type == JTokenType.String
                && (string?)target["path"] is string child
                && child.StartsWith(below, StringComparison.Ordinal)
                && ModObjects.MarkOf(child) == ModObjects.MarkOf(path)
            )
            .Select(p => p.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
    }

    internal static JObject? WithModObjectDependency(ScenePatchFile document, JObject? value, TargetIdentity? target)
    {
        if (value == null || target == null)
            return value;
        var root = ModObjects.RootOf(target.Path);
        if (root == null || root == target.Path)
            return value;
        var owner = document
            .Modifications.Properties()
            .FirstOrDefault(p =>
                p.Value is JObject item
                && item[ModObjects.SourceMember] != null
                && item["target"] is JObject made
                && made["path"]?.Type == JTokenType.String
                && ModObjects.SamePath((string?)made["path"], root)
                && made["scene"]?.Type == JTokenType.String
                && (string?)made["scene"] == target.Scene
            )
            ?.Name;
        return owner == null ? value : PatchEditingSession.UpdateDependencies(value, new[] { owner });
    }
}
