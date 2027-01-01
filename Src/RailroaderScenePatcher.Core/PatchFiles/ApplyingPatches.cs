// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.PatchFiles;

internal sealed class ApplyingPatches
{
    ApplyingPatches(
        ScenePatchFile file,
        JObject modifications,
        IReadOnlyList<SectionEntry> entries,
        IEnumerable<JObject> declaring
    )
    {
        File = file;
        Modifications = modifications;
        Entries = entries;
        Declaring = declaring;
    }

    internal ScenePatchFile File { get; }
    internal JObject Modifications { get; }
    internal IReadOnlyList<SectionEntry> Entries { get; }
    internal IEnumerable<JObject> Declaring { get; }

    internal static ApplyingPatches AsShown(ScenePatchFile file) =>
        new(file, file.Modifications, file.Entries, file.Variants.Select(held => held.Item));

    internal static ApplyingPatches With(ScenePatchFile file, ModFeaturesOn on)
    {
        var objects = file.Objects.ToDictionary(held => held.Key, StringComparer.Ordinal);
        var applying = new Dictionary<string, JObject>(StringComparer.Ordinal);
        foreach (var held in objects.Values)
            if (held.Applying(on) is { } item)
                applying[held.Key] = item;
        LeaveOutWhatCannotExist(objects.Values, applying);
        RepairNeededMarkerIds(objects, applying);
        foreach (var key in applying.Keys.ToArray())
            applying[key] = PatchEditingSession.UpdateDependencies(
                applying[key],
                null,
                NeededBy(applying[key]).Where(needed => objects.ContainsKey(needed) && !applying.ContainsKey(needed))
            );
        return new ApplyingPatches(
            file,
            new JObject(applying.Select(pair => new JProperty(pair.Key, pair.Value))),
            file.Entries.Select(entry => on.Applies(entry.MarkModFeatures) ? entry : entry.WithoutMark())
                .Where(entry => entry.Marked || entry.Link != null || entry.Error != null)
                .ToArray(),
            applying.Values
        );
    }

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
