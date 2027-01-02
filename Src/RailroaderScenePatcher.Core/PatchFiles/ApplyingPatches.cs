// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.PatchFiles;

internal sealed class PlacedVariant(
    string key,
    JObject item,
    IReadOnlyList<(string Key, JObject Item)> parts,
    IReadOnlyList<PlacedVariant> added
)
{
    internal string Key => key;
    internal JObject Item => item;
    internal IReadOnlyList<(string Key, JObject Item)> Parts => parts;
    internal IReadOnlyList<PlacedVariant> Added => added;
}

internal sealed class SeveralPlaces(
    string key,
    IReadOnlyList<PlacedVariant> others,
    IReadOnlyList<(string Key, JObject Item)> inOnePlace,
    LastDecides decided
)
{
    internal string Key => key;
    internal IReadOnlyList<PlacedVariant> Others => others;
    internal IReadOnlyList<(string Key, JObject Item)> InOnePlace => inOnePlace;
    internal LastDecides Decided => decided;
}

internal sealed class ApplyingPatches
{
    ApplyingPatches(
        ScenePatchFile file,
        JObject modifications,
        IReadOnlyList<SeveralPlaces> several,
        IReadOnlyList<LastDecides> decided,
        IReadOnlyList<SectionEntry> entries,
        IEnumerable<JObject> declaring
    )
    {
        File = file;
        Modifications = modifications;
        Several = several;
        Decided = decided;
        Entries = entries;
        Declaring = declaring;
    }

    internal ScenePatchFile File { get; }
    internal JObject Modifications { get; }
    internal IReadOnlyList<SeveralPlaces> Several { get; }
    internal IReadOnlyList<LastDecides> Decided { get; }
    internal IReadOnlyList<SectionEntry> Entries { get; }
    internal IEnumerable<JObject> Declaring { get; }

    internal static ApplyingPatches AsShown(ScenePatchFile file) =>
        new(
            file,
            file.Modifications,
            Array.Empty<SeveralPlaces>(),
            Array.Empty<LastDecides>(),
            file.Entries,
            file.Variants.Select(held => held.Item)
        );

    internal static ApplyingPatches With(ScenePatchFile file, ModFeaturesOn on)
    {
        var objects = file.Objects.ToDictionary(held => held.Key, StringComparer.Ordinal);
        var applying = new Dictionary<string, JObject>(StringComparer.Ordinal);
        var several = new List<SeveralPlaces>();
        var inOnePlace = new List<LastDecides>();
        var onForPartsOf = new Dictionary<string, ModFeaturesOn>(StringComparer.Ordinal);
        var targets = objects.ToDictionary(held => held.Key, held => held.Value.Target, StringComparer.Ordinal);
        foreach (var held in objects.Values.OrderBy(held => targets[held.Key]?.Depth))
        {
            if (!onForPartsOf.TryGetValue(held.Key, out var onHere))
                onHere = on;
            var places = held.Places(onHere);
            if (places.Count == 0)
                continue;
            var variants = held.Applying(onHere);
            var decided = held.DecidedByLast(onHere);
            var last = variants[variants.Count - 1];
            var original = last;
            if (decided != null && FeatureInstances.PlacesOf(last.Item) == PlacesInPlay.One)
                inOnePlace.Add(decided);
            else if (decided != null)
            {
                var parts = PartsOf(held);
                var added = objects.Values.Where(other => IsAddedTo(other, targets[held.Key])).ToArray();
                original = places.FirstOrDefault(place => place.IsOfTheObjectItself) ?? places[places.Count - 1];
                several.Add(
                    new SeveralPlaces(
                        held.Key,
                        places
                            .Where(place => place != original)
                            .Select(place => new PlacedVariant(
                                place.Key == held.Key ? original.Key : place.Key,
                                place.Item,
                                InOnePlace(parts, OnAt(place, places, onHere)),
                                added.SelectMany(other => AddedOf(other, OnAt(place, places, onHere))).ToArray()
                            ))
                            .ToArray(),
                        (places.Count > 1 ? InOnePlace(parts.Concat(added), onHere) : Array.Empty<(string, JObject)>())
                            .Prepend((held.Key, last.Item))
                            .ToArray(),
                        decided
                    )
                );
                foreach (var part in parts.Concat(added))
                    onForPartsOf[part.Key] = OnAt(original, places, onHere);
            }
            applying[held.Key] = original.Item;
        }
        LeaveOutWhatCannotExist(objects.Values, applying);
        RepairNeededMarkerIds(objects, applying);
        foreach (var key in applying.Keys.ToArray())
            applying[key] = ModificationJson.UpdateDependencies(
                applying[key],
                null,
                NeededBy(applying[key]).Where(needed => objects.ContainsKey(needed) && !applying.ContainsKey(needed))
            );
        return new ApplyingPatches(
            file,
            new JObject(applying.Select(pair => new JProperty(pair.Key, pair.Value))),
            several.Where(held => applying.ContainsKey(held.Key)).ToArray(),
            inOnePlace,
            file.Entries.Select(entry => entry.With(on))
                .Where(entry => entry.Marked || entry.Link != null || entry.Decided != null || entry.Error != null)
                .ToArray(),
            applying.Values
        );

        ObjectVariants[] PartsOf(ObjectVariants whole) =>
            objects
                .Values.Where(part =>
                    targets[whole.Key] is { } above
                    && targets[part.Key] is { } below
                    && IsPart(below, above)
                    && part.Values.All(item => item[ModObjects.SourceMember] == null)
                )
                .ToArray();

        IEnumerable<PlacedVariant> AddedOf(ObjectVariants added, ModFeaturesOn onAtCrossing)
        {
            var places = added.Places(onAtCrossing);
            return places.Select(place => new PlacedVariant(
                added.Key,
                place.Item,
                InOnePlace(PartsOf(added), OnAt(place, places, onAtCrossing)),
                Array.Empty<PlacedVariant>()
            ));
        }
    }

    internal IReadOnlyList<LastDecides> Settle(
        Func<SeveralPlaces, bool> standsAtEach,
        Action<string, JObject> standsInOnePlace
    )
    {
        var decided = new List<LastDecides>();
        var inOnePlace = new HashSet<string>(StringComparer.Ordinal);
        foreach (var several in Several)
        {
            if (inOnePlace.Contains(several.Key) || standsAtEach(several))
                continue;
            foreach (var (key, last) in several.InOnePlace)
            {
                standsInOnePlace(key, last);
                inOnePlace.Add(key);
            }
            decided.Add(several.Decided);
        }
        return decided;
    }

    internal static IEnumerable<ModFeaturesOn> OnForPartsOf(
        ObjectVariants whole,
        ModFeaturesOn on,
        Func<JObject, bool> standsAtEach
    )
    {
        var places = whole.Places(on);
        return places.Count > 1 && standsAtEach(places[places.Count - 1].Item)
            ? places.Select(place => OnAt(place, places, on))
            : new[] { on };
    }

    static ModFeaturesOn OnAt(VariantPlace place, IReadOnlyList<VariantPlace> places, ModFeaturesOn on) =>
        on.Without(places.Where(other => other != place).SelectMany(PartsOf).Except(PartsOf(place)).ToArray());

    static IEnumerable<ModFeature> PartsOf(VariantPlace place) => place.Features.SelectMany(feature => feature.Parts);

    internal static bool IsPart(TargetIdentity part, TargetIdentity of) =>
        part.IsBelow(of)
        && ModObjects.MarkOf(part.Path) == ModObjects.MarkOf(of.Path)
        && (of.PadMarkerId == null || (part.PadMarkerId ?? part.MarkerId ?? of.PadMarkerId) == of.PadMarkerId);

    internal static bool IsAddedTo(ObjectVariants added, TargetIdentity? crossing) =>
        crossing != null
        && added.Values.Any(item => TargetIdentity.SameTarget(AddedToCrossing.CrossingOf(item), crossing));

    static (string Key, JObject Item)[] InOnePlace(IEnumerable<ObjectVariants> parts, ModFeaturesOn on) =>
        parts.SelectMany(part => part.Places(on).Reverse().Take(1).Select(place => (part.Key, place.Item))).ToArray();

    static void LeaveOutWhatCannotExist(
        IReadOnlyCollection<ObjectVariants> objects,
        Dictionary<string, JObject> applying
    )
    {
        for (var settled = false; !settled; )
        {
            var absent = new HashSet<(string?, string?)>(
                objects
                    .Where(held => !applying.ContainsKey(held.Key))
                    .SelectMany(held => held.Values)
                    .Where(item => item[ModObjects.SourceMember] != null)
                    .SelectMany(item => ModObjectsHolding(item["target"]).Take(1))
            );
            var left = applying
                .Where(pair =>
                    new[] { "target", ModObjects.SourceMember, ModObjects.DestinationControllerMember }
                        .SelectMany(member => ModObjectsHolding(pair.Value[member]))
                        .Any(absent.Contains)
                )
                .Select(pair => pair.Key)
                .ToArray();
            foreach (var key in left)
                applying.Remove(key);
            settled = left.Length == 0;
        }
    }

    static IEnumerable<(string? Scene, string? Mark)> ModObjectsHolding(JToken? target)
    {
        if (target is not JObject named || named["path"]?.Type != JTokenType.String)
            yield break;
        var scene = named["scene"]?.Type == JTokenType.String ? (string?)named["scene"] : null;
        for (var path = ModObjects.RootOf((string?)named["path"]); path != null; path = Above(path))
            yield return (scene, ModObjects.MarkOf(path));

        static string? Above(string root) => ModObjects.RootOf(ModObjects.ParentOf(root));
    }

    static void RepairNeededMarkerIds(Dictionary<string, ObjectVariants> objects, Dictionary<string, JObject> applying)
    {
        foreach (var key in applying.Values.SelectMany(NeededBy).Distinct(StringComparer.Ordinal).ToArray())
        {
            applying.TryGetValue(key, out var item);
            if (
                item?[ReplacementMarkerIds.Member] != null
                || !objects.TryGetValue(key, out var held)
                || held.Values.FirstOrDefault(value =>
                    value[ReplacementMarkerIds.Member] != null && value[ModObjects.SourceMember] == null
                )
                    is not { } repairing
            )
                continue;
            var repaired =
                item == null
                    ? new JObject { ["target"] = repairing["target"]?.DeepClone(), ["dependsOn"] = new JArray() }
                    : PreservingJson.Copy(item);
            repaired[ReplacementMarkerIds.Member] = repairing[ReplacementMarkerIds.Member]?.DeepClone();
            applying[key] = repaired;
        }
    }

    static IEnumerable<string> NeededBy(JObject item) =>
        item["dependsOn"] is JArray needed
            ? needed.Where(id => id.Type == JTokenType.String).Select(id => (string?)id).OfType<string>()
            : Enumerable.Empty<string>();
}
