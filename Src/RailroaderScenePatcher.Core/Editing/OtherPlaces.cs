// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal sealed class OtherPlace(IReadOnlyList<ModFeature> features, Placement at)
{
    internal IReadOnlyList<ModFeature> Features => features;
    internal Placement At => at;
}

internal sealed class OtherPlaces(
    string key,
    object target,
    TargetIdentity identity,
    int look,
    IReadOnlyList<OtherPlace> places
)
{
    internal string Key => key;
    internal object Target => target;
    internal TargetIdentity Identity => identity;
    internal int Look => look;
    internal IReadOnlyList<OtherPlace> Places => places;
}

internal sealed class OtherPlacesReader(PatchEngine engine)
{
    sealed class Known(ObjectVariants held, TargetIdentity? target, int look)
    {
        internal readonly ObjectVariants Held = held;
        internal readonly TargetIdentity? Target = target;
        internal int Look = look;
        internal bool DependsOnSurroundings;
        internal OtherPlaces? Places;

        internal bool IsStill(ObjectVariants now) =>
            ReferenceEquals(Held, now)
            || !Held.NamesModFeatures && !now.NamesModFeatures && ReferenceEquals(Held.Shown, now.Shown);
    }

    Dictionary<string, Known> known = new(StringComparer.Ordinal);
    (ScenePatchFile File, int Version, string? Surroundings)? readAt;
    IReadOnlyList<OtherPlaces> current = Array.Empty<OtherPlaces>();

    internal IReadOnlyList<OtherPlaces> Read(ScenePatchFile file, string? surroundings)
    {
        if (
            readAt is var (lastFile, lastVersion, lastSurroundings)
            && ReferenceEquals(lastFile, file)
            && lastVersion == file.Version
            && lastSurroundings == surroundings
        )
            return current;
        var first = known.Count == 0;
        var before = known;
        var changed = new List<TargetIdentity>();
        known = new Dictionary<string, Known>(StringComparer.Ordinal);
        foreach (var held in file.Objects)
            known[held.Key] =
                before.TryGetValue(held.Key, out var last) && last.IsStill(held) ? last : Renewed(held, last, changed);
        changed.AddRange(
            before
                .Where(pair => !known.ContainsKey(pair.Key))
                .Select(pair => pair.Value.Target)
                .OfType<TargetIdentity>()
        );
        var places = new List<OtherPlaces>();
        foreach (var item in known.Values)
        {
            if (!item.Held.NamesModFeatures || item.Target is not { } target)
                continue;
            var partChanged = !first && changed.Any(part => part.IsBelow(target));
            if (partChanged)
                item.Look++;
            if (partChanged || item.DependsOnSurroundings || item.Places == null)
                item.Places = PlacesOf(item, target);
            if (item.Places is { Places.Count: not 0 } found)
                places.Add(found);
        }
        readAt = (file, file.Version, surroundings);
        return current = places;
    }

    static Known Renewed(ObjectVariants held, Known? last, List<TargetIdentity> changed)
    {
        var target = PatchEngine.TryParseTarget(held.Values.FirstOrDefault()?["target"] as JObject);
        if (target != null && !ReferenceEquals(last?.Held.Shown, held.Shown))
            changed.Add(target);
        return new Known(
            held,
            target,
            last == null ? 0
                : last.Held.SameVariants(held) ? last.Look
                : last.Look + 1
        );
    }

    OtherPlaces? PlacesOf(Known item, TargetIdentity target)
    {
        item.DependsOnSurroundings = false;
        if (ModObjects.HasCrossingPads(target.Structure))
            return null;
        object resolved;
        try
        {
            resolved = engine.ResolveUnique(target);
        }
        catch (InvalidOperationException)
        {
            item.DependsOnSurroundings = true;
            return null;
        }
        var shown = PlaceOf(item, item.Held.Shown, resolved);
        var places = new List<OtherPlace>();
        foreach (var (features, value) in item.Held.NotShown)
            if (
                PlaceOf(item, value, resolved) is { } at
                && !PlacementMath.SamePlacement(shown, at)
                && !places.Any(other => PlacementMath.SamePlacement(other.At, at))
            )
                places.Add(new OtherPlace(features, at));
        return new OtherPlaces(item.Held.Key, resolved, target, item.Look, places);
    }

    Placement? PlaceOf(Known item, JObject? value, object target)
    {
        try
        {
            var (place, dependsOnSurroundings) = engine.PlaceWith(value, target);
            item.DependsOnSurroundings |= dependsOnSurroundings;
            return place;
        }
        catch (InvalidOperationException)
        {
            item.DependsOnSurroundings = true;
            return null;
        }
    }
}
