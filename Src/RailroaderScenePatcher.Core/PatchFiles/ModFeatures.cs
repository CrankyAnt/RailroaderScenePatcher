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
        "modFeatures must be a nonempty list of mod features. Each needs a setting key. For a setting with choices, include the option's value too";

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

    internal static IEnumerable<ModFeature> Adding(IEnumerable<ModFeature> named, ModFeature feature) =>
        named.Append(feature).Distinct();

    internal static IEnumerable<ModFeature> Removing(IEnumerable<ModFeature> named, IEnumerable<ModFeature> features) =>
        named.Except(features);

    internal static void Write(JObject item, IEnumerable<ModFeature> named)
    {
        var list = new JArray(named.Select(feature => (object)feature.ToJson()).ToArray());
        if (list.Count == 0)
            item.Remove(Member);
        else
            item[Member] = list;
    }

    JObject ToJson()
    {
        var json = new JObject { [SettingMember] = Setting };
        if (Option != null)
            json[OptionMember] = Option;
        return json;
    }

    public override string ToString() => Option == null ? Setting : Setting + ": " + Option;

    public bool Equals(ModFeature? other) => other != null && Setting == other.Setting && Option == other.Option;

    public override bool Equals(object? obj) => Equals(obj as ModFeature);

    public override int GetHashCode() => (Setting, Option).GetHashCode();
}

public sealed class ModFeatureCatalogue
{
    public static readonly ModFeatureCatalogue Empty = new(Array.Empty<MapModSetting>());
    readonly Dictionary<ModFeature, string> names;
    readonly ModFeatureRules rules;

    ModFeatureCatalogue(IReadOnlyList<MapModSetting> settings)
    {
        names = settings
            .SelectMany(setting => setting.Features)
            .ToDictionary(named => named.Feature, named => named.Name);
        Features = settings.SelectMany(setting => setting.Features).Select(named => named.Feature).ToArray();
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

    public string NameOf(ModFeature feature) => names.TryGetValue(feature, out var name) ? name : feature.ToString();

    public static ModFeatureCatalogue Read(string json) => new(MapModSetting.ReadAll(json));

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
    readonly List<ModFeature> on;

    ModFeaturesOn(IEnumerable<ModFeature> on, string? problem)
    {
        this.on = on.ToList();
        Problem = problem;
    }

    public string? Problem { get; }

    public static ModFeaturesOn Of(IEnumerable<ModFeature> on) => new(on, null);

    public static ModFeaturesOn Unreadable(string problem) => new(Array.Empty<ModFeature>(), problem);

    public bool Contains(ModFeature feature) => on.Contains(feature);

    internal ModFeaturesOn Without(IEnumerable<ModFeature> features) => new(on.Except(features), Problem);

    internal IReadOnlyList<ModFeature> Among(IEnumerable<ModFeature> features) => on.Intersect(features).ToArray();

    internal int LastOf(IReadOnlyList<ModFeature> features) => features.Max(on.IndexOf);

    internal bool Applies(IReadOnlyList<ModFeature> features) => features.Count == 0 || features.Any(on.Contains);
}
