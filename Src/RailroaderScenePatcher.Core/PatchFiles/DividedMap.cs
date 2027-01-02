// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core.PatchFiles;

public sealed class HiddenParts(
    IReadOnlyCollection<string> segments,
    IReadOnlyCollection<string> turntables,
    IReadOnlyCollection<string> objects
)
{
    public static readonly HiddenParts None = new(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());

    public IReadOnlyCollection<string> Segments => segments;
    public IReadOnlyCollection<string> Turntables => turntables;
    public IReadOnlyCollection<string> Objects => objects;
}

public sealed class DividedMap
{
    public const string CompositionFile = "MapComposition.json";
    const string SplitFile = "MapSplit.json",
        MapFile = "Data/Map.json";

    record struct Part(int Order, IReadOnlyList<MapCondition> Conditions);

    sealed class Section(string name, JObject? split)
    {
        readonly Dictionary<string, string[]> assigned = Members((split?["assignments"] as JObject)?[name]),
            removed = Members((split?["removals"] as JObject)?[name]);

        static Dictionary<string, string[]> Members(JToken? section) =>
            (section as JObject ?? new JObject())
                .Properties()
                .ToDictionary(member => member.Name, member => Names(member.Value), StringComparer.Ordinal);

        internal string[] Hidden(Func<string, bool> isPart, Dictionary<string, int> loaded, Func<string, bool> stays)
        {
            int? LastLoaded(IEnumerable<string> names) =>
                names.Where(loaded.ContainsKey).Select(part => (int?)loaded[part]).Max();
            return assigned
                .Where(member =>
                    member.Value.All(isPart)
                    && (
                        LastLoaded(member.Value) is not { } added
                        || (removed.TryGetValue(member.Key, out var by) && LastLoaded(by) > added)
                    )
                    && !stays(member.Key)
                )
                .Select(member => member.Key)
                .ToArray();
        }
    }

    readonly ModFeatureCatalogue catalogue;
    readonly Dictionary<string, Part> parts = new(StringComparer.Ordinal);
    readonly Section segments,
        turntables,
        objects;
    readonly HashSet<string> changedInPlace = new(StringComparer.Ordinal);

    DividedMap(ModFeatureCatalogue catalogue, JObject? split, string? problem = null, string? shortProblem = null)
    {
        this.catalogue = catalogue;
        segments = new Section("graph.segments", split);
        turntables = new Section("graph.turntables", split);
        objects = new Section("objects", split);
        Problem = problem;
        ShortProblem = shortProblem;
    }

    public string? Problem { get; }
    public string? ShortProblem { get; }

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
            return new DividedMap(catalogue, null, "this mod has no " + file, Path.GetFileName(file) + " is missing");
        }
        catch (JsonReaderException e)
        {
            return new DividedMap(catalogue, null, ErrorIn(file, e), ErrorIn(Path.GetFileName(file), e));
        }
        catch (Exception e)
        {
            return new DividedMap(
                catalogue,
                null,
                file + " can't be read: " + e.Message.TrimEnd('.'),
                "Scene Patcher can't read " + Path.GetFileName(file)
            );
        }
    }

    internal static string ErrorIn(string file, JsonReaderException e) => file + " has an error near line " + LineOf(e);

    internal static int LineOf(JsonReaderException e) => Math.Max(e.LineNumber, 1);

    static JObject Content(string? text)
    {
        var content = JObject.Parse(text ?? throw new FileNotFoundException());
        return (int?)content["schemaVersion"] == 1
            ? content
            : throw new FormatException("Scene Patcher doesn't recognize this file version");
    }

    static string[] Names(JToken value) =>
        (value is JArray several ? several : Enumerable.Repeat(value, 1)).Select(name => (string?)name ?? "").ToArray();

    void ReadParts(JObject composition)
    {
        static string NameOf(JToken? file) =>
            Path.GetFileNameWithoutExtension((string?)file ?? throw new FormatException("a map part has no file name"));
        parts[NameOf(composition["base"])] = new Part(0, Array.Empty<MapCondition>());
        foreach (var (file, conditions) in FeaturesOf(composition))
            parts[NameOf(file)] = new Part(parts.Count, conditions);
    }

    static IEnumerable<(JToken? File, IReadOnlyList<MapCondition> Conditions)> FeaturesOf(JObject composition) =>
        (composition["features"]?.Children<JObject>() ?? Enumerable.Empty<JObject>()).Select(feature =>
            (
                feature["file"],
                (IReadOnlyList<MapCondition>)
                    (feature["when"]?.Children<JObject>() ?? Enumerable.Empty<JObject>())
                        .Select(MapCondition.Read)
                        .ToArray()
            )
        );

    internal static IEnumerable<IReadOnlyList<MapCondition>> ConditionsIn(string composition) =>
        FeaturesOf(Content(composition)).Select(feature => feature.Conditions);

    void ReadChangedInPlace(JObject map)
    {
        if (map["graph"]?["segments"] is JObject segments)
            foreach (var segment in segments.Properties())
                if (segment.Value is JObject changed && changed["a"] == null && changed["b"] == null)
                    changedInPlace.Add(segment.Name);
    }

    public HiddenParts Hidden(ModFeaturesOn on)
    {
        var loaded = parts
            .Where(part => part.Value.Conditions.All(condition => IsUnknown(condition) || condition.Holds(on)))
            .ToDictionary(part => part.Key, part => part.Value.Order, StringComparer.Ordinal);
        return new HiddenParts(
            segments.Hidden(parts.ContainsKey, loaded, changedInPlace.Contains),
            turntables.Hidden(parts.ContainsKey, loaded, _ => false),
            objects.Hidden(parts.ContainsKey, loaded, _ => false)
        );
    }

    bool IsUnknown(MapCondition condition) =>
        condition.Features.Any(feature =>
            feature.Track == null && catalogue.Features.All(known => known.Setting != feature.Setting)
        );
}
