// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core.PatchFiles;

internal record struct SettingValue(bool IsOn, string? Option = null)
{
    internal static readonly SettingValue Off = new(false),
        On = new(true);

    internal static SettingValue Of(ModFeature feature) => new(true, feature.Option);
}

internal record struct SettingCondition(string? Mod, string? Setting, SettingValue Value, bool Equal);

internal sealed class SettingsFileFault(string message) : FormatException(message);

internal sealed class MapModSetting
{
    MapModSetting(
        string key,
        bool isChoice,
        IReadOnlyList<(ModFeature Feature, string Name)> features,
        string? valueWhenBlocked,
        IReadOnlyList<SettingCondition> conditions
    )
    {
        Key = key;
        Features = features;
        Values = features
            .Select(named => SettingValue.Of(named.Feature))
            .Concat(isChoice ? Array.Empty<SettingValue>() : new[] { SettingValue.Off })
            .ToArray();
        WhenBlocked = isChoice ? new SettingValue(true, valueWhenBlocked) : SettingValue.Off;
        Conditions = conditions;
    }

    internal string Key { get; }
    internal IReadOnlyList<(ModFeature Feature, string Name)> Features { get; }
    internal IReadOnlyList<SettingValue> Values { get; }
    internal SettingValue WhenBlocked { get; }
    internal IReadOnlyList<SettingCondition> Conditions { get; }

    internal static IReadOnlyList<MapModSetting> ReadAll(string json, string mod)
    {
        JObject file;
        try
        {
            file = JObject.Parse(json);
        }
        catch (JsonReaderException e)
        {
            throw new SettingsFileFault("Error near line " + DividedMap.LineOf(e) + " in ModSettings.json");
        }
        if (file["settings"] is not JArray settings)
            throw new SettingsFileFault("ModSettings.json has no list of settings");
        return settings
            .OfType<JObject>()
            .OrderBy(setting => setting["order"] is { Type: JTokenType.Integer } order ? (int)order : 0)
            .GroupBy(setting => Text(setting["section"]) ?? "General", StringComparer.Ordinal)
            .SelectMany(section => section)
            .Select(setting => Read(setting, mod))
            .OfType<MapModSetting>()
            .GroupBy(setting => setting.Key, StringComparer.Ordinal)
            .Select(same => same.First())
            .ToArray();
    }

    static MapModSetting? Read(JObject setting, string? ownMod)
    {
        if (Text(setting["key"]) is not { } key)
            return null;
        var label = Text(setting["label"]) ?? key;
        var type = Text(setting["type"])?.ToLowerInvariant();
        (ModFeature, string)[] features = type switch
        {
            "bool" => new[] { (new ModFeature(key), label) },
            "choice" when setting["options"] is JArray options => options
                .Select(option =>
                    option is JObject named
                        ? (Value: Text(named["value"]), Name: Text(named["label"]))
                        : (Value: Text(option), Name: null)
                )
                .Where(option => option.Value != null)
                .GroupBy(option => option.Value, StringComparer.Ordinal)
                .Select(same => same.First())
                .Select(option => (new ModFeature(key, option.Value), label + ": " + (option.Name ?? option.Value)))
                .ToArray(),
            _ => Array.Empty<(ModFeature, string)>(),
        };
        return features.Length == 0
            ? null
            : new MapModSetting(
                key,
                type == "choice",
                features,
                Text(setting["disabledValue"]),
                ReadConditions(setting["dependsOn"], ownMod, met: true)
                    .Concat(ReadConditions(setting["conflictsWith"], ownMod, met: false))
                    .ToArray()
            );
    }

    static IEnumerable<SettingCondition> ReadConditions(JToken? conditions, string? ownMod, bool met)
    {
        foreach (var condition in conditions as JArray ?? Enumerable.Repeat(conditions, 1))
        {
            var named = condition as JObject;
            var mod = Text(named?["mod"]);
            var setting = Text(condition) ?? Text(named?["setting"]);
            if (mod == null && setting == null)
                continue;
            if (setting != null && String.Equals(mod, ownMod, StringComparison.OrdinalIgnoreCase))
                mod = null;
            var different = named?["notEquals"];
            var value = (different ?? named?["equals"]) switch
            {
                null => SettingValue.On,
                JValue { Value: bool on } => new SettingValue(on),
                var option => new SettingValue(true, option.ToString()),
            };
            yield return new SettingCondition(mod, setting, value, different == null == met);
        }
    }

    static string? Text(JToken? token) =>
        token is { Type: JTokenType.String } && (string?)token is string text && !String.IsNullOrWhiteSpace(text)
            ? text
            : null;
}
