// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core.PatchFiles;

public sealed class DividedMap
{
    public const string Segments = "graph.segments",
        Turntables = "graph.turntables";
    const string SplitFile = "MapSplit.json",
        CompositionFile = "MapComposition.json",
        MapFile = "Data/Map.json",
        SegmentCondition = "seg:",
        NodeCondition = "node:";

    record struct Condition(string Setting, IReadOnlyList<string>? Options, bool On);

    record struct Part(int Order, IReadOnlyList<Condition> Conditions);

    readonly ModFeatureCatalogue catalogue;
    readonly Dictionary<string, Part> parts = new(StringComparer.Ordinal);
    readonly Dictionary<string, Dictionary<string, string[]>> assigned,
        removed;
    readonly HashSet<string> changedInPlace = new(StringComparer.Ordinal);

    DividedMap(ModFeatureCatalogue catalogue, JObject? split, string? problem = null)
    {
        this.catalogue = catalogue;
        assigned = Members(split?["assignments"]);
        removed = Members(split?["removals"]);
        Problem = problem;
    }

    public string? Problem { get; }

    public static DividedMap Read(ModFeatureCatalogue catalogue, Func<string, string?> textOf)
    {
        var file = SplitFile;
        try
        {
            var divided = new DividedMap(catalogue, Content(textOf(SplitFile)));
            file = CompositionFile;
            divided.ReadParts(Content(textOf(CompositionFile)));
            file = MapFile;
            if (textOf(MapFile) is { } map)
                divided.ReadChangedInPlace(JObject.Parse(map));
            return divided;
        }
        catch (FileNotFoundException)
        {
            return new DividedMap(catalogue, null, "this mod has no " + file);
        }
        catch (Exception e)
        {
            return new DividedMap(catalogue, null, file + " can't be read: " + e.Message.TrimEnd('.'));
        }
    }

    static JObject Content(string? text)
    {
        var content = JObject.Parse(text ?? throw new FileNotFoundException());
        return (int?)content["schemaVersion"] == 1
            ? content
            : throw new FormatException("Scene Patcher doesn't know this version of the file");
    }

    static Dictionary<string, Dictionary<string, string[]>> Members(JToken? sections) =>
        (sections as JObject ?? new JObject())
            .Properties()
            .Where(section => section.Value is JObject)
            .ToDictionary(
                section => section.Name,
                section =>
                    ((JObject)section.Value)
                        .Properties()
                        .ToDictionary(member => member.Name, member => Names(member.Value), StringComparer.Ordinal),
                StringComparer.Ordinal
            );

    static string[] Names(JToken value) =>
        (value is JArray several ? several : Enumerable.Repeat(value, 1)).Select(name => (string?)name ?? "").ToArray();

    void ReadParts(JObject composition)
    {
        static string NameOf(JToken? file) =>
            Path.GetFileNameWithoutExtension((string?)file ?? throw new FormatException("a part has no file"));
        parts[NameOf(composition["base"])] = new Part(0, Array.Empty<Condition>());
        foreach (var feature in composition["features"]?.Children<JObject>() ?? Enumerable.Empty<JObject>())
            parts[NameOf(feature["file"])] = new Part(
                parts.Count,
                (feature["when"]?.Children<JObject>() ?? Enumerable.Empty<JObject>())
                    .Select(when => new Condition(
                        (string?)when["setting"] ?? throw new FormatException("a condition has no setting"),
                        when["oneOf"] is { } options ? Names(options)
                            : when["equals"] is { Type: not JTokenType.Boolean } option ? Names(option)
                            : null,
                        when["equals"] is not JValue { Value: false }
                    ))
                    .ToArray()
            );
    }

    void ReadChangedInPlace(JObject map)
    {
        if (map["graph"]?["segments"] is JObject segments)
            foreach (var segment in segments.Properties())
                if (segment.Value is JObject changed && changed["a"] == null && changed["b"] == null)
                    changedInPlace.Add(segment.Name);
    }

    public IReadOnlyCollection<string> Hidden(string section, ModFeaturesOn on, Func<string, bool> isTrackOnMap)
    {
        if (!assigned.TryGetValue(section, out var members) || catalogue.Features.All(on.Contains))
            return Array.Empty<string>();
        var loaded = parts
            .Where(part => part.Value.Conditions.All(condition => Holds(condition, on, isTrackOnMap)))
            .ToDictionary(part => part.Key, part => part.Value.Order, StringComparer.Ordinal);
        int? LastLoaded(IEnumerable<string> names) =>
            names.Where(loaded.ContainsKey).Select(name => (int?)loaded[name]).Max();
        removed.TryGetValue(section, out var removals);
        return members
            .Where(member =>
                member.Value.All(parts.ContainsKey)
                && (
                    LastLoaded(member.Value) is not { } added
                    || (removals != null && removals.TryGetValue(member.Key, out var by) && LastLoaded(by) > added)
                )
                && !(section == Segments && changedInPlace.Contains(member.Key))
            )
            .Select(member => member.Key)
            .ToArray();
    }

    bool Holds(Condition condition, ModFeaturesOn on, Func<string, bool> isTrackOnMap)
    {
        foreach (var kind in new[] { SegmentCondition, NodeCondition })
            if (condition.Setting.StartsWith(kind, StringComparison.Ordinal))
                return isTrackOnMap(condition.Setting.Substring(kind.Length));
        if (catalogue.Features.All(feature => feature.Setting != condition.Setting))
            return true;
        return condition.Options == null
            ? on.Contains(new ModFeature(condition.Setting)) == condition.On
            : condition.Options.Any(option => on.Contains(new ModFeature(condition.Setting, option)));
    }
}
