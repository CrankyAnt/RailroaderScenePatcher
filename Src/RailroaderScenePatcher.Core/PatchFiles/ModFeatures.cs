// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles;

public sealed class ModFeature : IEquatable<ModFeature>
{
    public const string RequiredVersion = "1.3.0";
    internal const string Member = "modFeatures",
        SettingMember = "setting",
        OptionMember = "equals";
    const string Shape =
        "modFeatures must be a list of one or more mod features, each with the key of a setting and, for a choice, the value of the option";

    public ModFeature(string setting, string? option = null)
    {
        Setting = setting;
        Option = option;
    }

    public string Setting { get; }
    public string? Option { get; }

    internal static IReadOnlyList<ModFeature> Of(JObject item)
    {
        if (item[Member] is not { } token)
            return Array.Empty<ModFeature>();
        return token is JArray { Count: > 0 } list
            ? list.Select(Parse).ToArray()
            : throw new InvalidPatchDefinitionException(Shape);
    }

    static ModFeature Parse(JToken token)
    {
        if (token is not JObject item || !ScenePatchSchema.Only(item, ScenePatchSchema.ModFeature))
            throw PatchEngine.Unsupported("Unsupported mod feature");
        var option = item[OptionMember];
        return
            item[SettingMember] is { Type: JTokenType.String } setting
            && (string?)setting is { Length: > 0 } key
            && option?.Type is null or JTokenType.String
            ? new ModFeature(key, (string?)option)
            : throw new InvalidPatchDefinitionException(Shape);
    }

    internal JObject ToJson()
    {
        var json = new JObject { [SettingMember] = Setting };
        if (Option != null)
            json[OptionMember] = Option;
        return json;
    }

    public bool Equals(ModFeature? other) => other != null && Setting == other.Setting && Option == other.Option;

    public override bool Equals(object? obj) => Equals(obj as ModFeature);

    public override int GetHashCode() => (Setting, Option).GetHashCode();
}

public sealed class ModFeatureCatalogue
{
    public static readonly ModFeatureCatalogue Empty = new(
        Array.Empty<(ModFeature, string)>(),
        Enumerable.Empty<JObject>()
    );
    readonly Dictionary<ModFeature, string> names;
    readonly ModFeatureRules rules;

    ModFeatureCatalogue(IReadOnlyList<(ModFeature Feature, string Name)> features, IEnumerable<JObject> settings)
    {
        Features = features.Select(named => named.Feature).ToArray();
        names = features.ToDictionary(named => named.Feature, named => named.Name);
        rules = new ModFeatureRules(Features, settings);
    }

    public IReadOnlyList<ModFeature> Features { get; }

    public bool CanBeOnTogether(IEnumerable<ModFeature> features) => rules.CanBeOnTogether(features);

    public ModFeaturesOn? Toggled(ModFeature feature, ModFeaturesOn on)
    {
        var shown = Features.Where(on.Contains).ToArray();
        if (
            on.Contains(feature)
            && feature.Option != null
            && shown.Count(other => other.Setting == feature.Setting) == 1
        )
            return null;
        return rules.Closest(feature, !on.Contains(feature), shown) is { } closest ? ModFeaturesOn.Of(closest) : null;
    }

    public string NameOf(ModFeature feature) =>
        names.TryGetValue(feature, out var name) ? name
        : feature.Option == null ? feature.Setting
        : feature.Setting + ": " + feature.Option;

    public static ModFeatureCatalogue Read(string json)
    {
        if (JObject.Parse(json)["settings"] is not JArray settings)
            throw new FormatException("ModSettings.json has no list of settings");
        return new ModFeatureCatalogue(
            settings
                .OfType<JObject>()
                .OrderBy(setting => setting["order"] is { Type: JTokenType.Integer } order ? (int)order : 0)
                .GroupBy(setting => Text(setting["section"]) ?? "General", StringComparer.Ordinal)
                .SelectMany(section => section)
                .SelectMany(FeaturesOf)
                .GroupBy(named => named.Feature)
                .Select(same => same.First())
                .ToArray(),
            settings.OfType<JObject>()
        );
    }

    static IEnumerable<(ModFeature Feature, string Name)> FeaturesOf(JObject setting)
    {
        if (Text(setting["key"]) is not { } key)
            return Enumerable.Empty<(ModFeature, string)>();
        var label = Text(setting["label"]) ?? key;
        return Text(setting["type"])?.ToLowerInvariant() switch
        {
            "bool" => new[] { (new ModFeature(key), label) },
            "choice" when setting["options"] is JArray options => options
                .Select(option =>
                    option is JObject named
                        ? (Value: Text(named["value"]), Name: Text(named["label"]))
                        : (Value: Text(option), Name: null)
                )
                .Where(option => option.Value != null)
                .Select(option => (new ModFeature(key, option.Value), label + ": " + (option.Name ?? option.Value))),
            _ => Enumerable.Empty<(ModFeature, string)>(),
        };
    }

    static string? Text(JToken? token) =>
        token is { Type: JTokenType.String } && (string?)token is string text && !String.IsNullOrWhiteSpace(text)
            ? text
            : null;

    public ModFeaturesOn On(Func<string, object?> valueOf)
    {
        var values = Features
            .Select(feature => feature.Setting)
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(key => key, valueOf, StringComparer.Ordinal);
        if (values.Count != 0 && values.Values.All(value => value == null))
            return ModFeaturesOn.Unreadable("Railroader Mod Settings has no values for this mod");
        return ModFeaturesOn.Of(
            Features.Where(feature =>
                feature.Option == null
                    ? values[feature.Setting] is true
                    : values[feature.Setting] is string chosen && chosen == feature.Option
            )
        );
    }
}

public sealed class ModFeaturesOn
{
    readonly HashSet<ModFeature> on;

    ModFeaturesOn(IEnumerable<ModFeature> on, string? problem)
    {
        this.on = new HashSet<ModFeature>(on);
        Problem = problem;
    }

    public string? Problem { get; }

    public static ModFeaturesOn Of(IEnumerable<ModFeature> on) => new(on, null);

    public static ModFeaturesOn Unreadable(string problem) => new(Array.Empty<ModFeature>(), problem);

    public bool Contains(ModFeature feature) => on.Contains(feature);

    internal IReadOnlyCollection<string> LeftOut(JObject modifications)
    {
        var items = modifications
            .Properties()
            .Select(property => (Key: property.Name, Item: property.Value as JObject))
            .ToArray();
        var left = new HashSet<string>(
            items.Where(entry => entry.Item != null && !Applies(entry.Item)).Select(entry => entry.Key),
            StringComparer.Ordinal
        );
        bool found;
        do
        {
            found = false;
            foreach (var (key, item) in items)
                if (
                    !left.Contains(key)
                    && item?["dependsOn"] is JArray needed
                    && needed.Any(id => id.Type == JTokenType.String && left.Contains((string?)id ?? ""))
                )
                    found = left.Add(key);
        } while (found);
        return left;
    }

    internal bool Applies(IReadOnlyList<ModFeature> features) => features.Count == 0 || features.Any(on.Contains);

    bool Applies(JObject item)
    {
        try
        {
            return Applies(ModFeature.Of(item));
        }
        catch (InvalidPatchDefinitionException)
        {
            return true;
        }
    }
}
