// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core.PatchFiles;

internal sealed class ModFeatureRules
{
    const string On = "on",
        Off = "off";

    record struct Need(string Subject, string Value, bool Equal = true);

    sealed class Setting(IReadOnlyList<string> values)
    {
        internal readonly IReadOnlyList<string> Values = values;
        internal string? Blocked;
        internal IReadOnlyList<Need> Needs = Array.Empty<Need>();

        internal IEnumerable<IEnumerable<Need>> WaysTo(string value)
        {
            if (value == Off)
                return new[] { Enumerable.Empty<Need>() };
            var free = new[] { Needs };
            return value == Blocked
                ? free.Concat(Needs.Select(need => new[] { need with { Equal = !need.Equal } }))
                : free;
        }
    }

    static readonly Setting OutsideThisMod = new(new[] { On, Off });
    readonly IReadOnlyList<ModFeature> features;
    readonly Dictionary<string, Setting> settings;

    internal ModFeatureRules(IReadOnlyList<ModFeature> features, IEnumerable<JObject> definitions)
    {
        this.features = features;
        settings = features
            .GroupBy(feature => feature.Setting, StringComparer.Ordinal)
            .ToDictionary(
                same => same.Key,
                same => new Setting(
                    same.Any(feature => feature.Option == null)
                        ? OutsideThisMod.Values
                        : same.Select(feature => feature.Option ?? "").ToArray()
                ),
                StringComparer.Ordinal
            );
        foreach (var definition in definitions)
            if (Text(definition["key"]) is { } key && settings.TryGetValue(key, out var setting))
            {
                setting.Blocked = Text(definition["disabledValue"]);
                setting.Needs = Conditions(definition["dependsOn"])
                    .Concat(Conditions(definition["conflictsWith"]).Select(need => need with { Equal = !need.Equal }))
                    .ToArray();
            }
    }

    static string? Text(JToken? token) => token is { Type: JTokenType.String } ? (string?)token : null;

    IEnumerable<Need> Conditions(JToken? conditions)
    {
        foreach (var condition in conditions as JArray ?? Enumerable.Repeat(conditions, 1))
        {
            var mod = Text((condition as JObject)?["mod"]);
            var setting = Text(condition) ?? Text((condition as JObject)?["setting"]);
            if (mod == null && setting == null)
                continue;
            var different = (condition as JObject)?["notEquals"];
            var value = (different ?? (condition as JObject)?["equals"]) switch
            {
                null => On,
                JValue { Value: bool wanted } => wanted ? On : Off,
                var wanted => wanted.ToString(),
            };
            yield return mod == null && setting != null && settings.ContainsKey(setting)
                ? new Need(setting, value, different == null)
                : new Need(mod + "/" + setting + "=" + value, On, different == null);
        }
    }

    static Need Wanted(ModFeature feature, bool on = true) => new(feature.Setting, feature.Option ?? On, on);

    internal bool CanBeOnTogether(IEnumerable<ModFeature> together)
    {
        var wanted = together.ToArray();
        return wanted.All(features.Contains) && Meet(wanted.Select(feature => Wanted(feature))) != null;
    }

    internal IEnumerable<ModFeature>? Closest(ModFeature feature, bool on, IReadOnlyList<ModFeature> others)
    {
        var needs = new List<Need> { Wanted(feature, on) };
        if (Meet(needs) is not { } met)
            return null;
        var wishes = others
            .Where(other => other.Option == null)
            .Select(other => Wanted(other))
            .Concat(features.Where(other => other.Option == null).Select(other => Wanted(other, false)))
            .Concat(others.Where(other => other.Option != null).Reverse().Select(other => Wanted(other)))
            .Concat(features.Where(other => other.Option != null).Select(other => Wanted(other)));
        foreach (var wish in wishes)
        {
            needs.Add(wish);
            if (Meet(needs) is { } more)
                met = more;
            else
                needs.RemoveAt(needs.Count - 1);
        }
        return features.Where(other => met[other.Setting] == (other.Option ?? On));
    }

    Dictionary<string, string>? Meet(IEnumerable<Need> needs) =>
        Meet(needs.ToArray(), new Dictionary<string, string>(StringComparer.Ordinal));

    Dictionary<string, string>? Meet(IReadOnlyList<Need> needs, Dictionary<string, string> decided)
    {
        if (needs.Count == 0)
            return decided;
        var need = needs[0];
        var rest = needs.Skip(1);
        if (decided.TryGetValue(need.Subject, out var value))
            return value == need.Value == need.Equal ? Meet(rest.ToArray(), decided) : null;
        var setting = settings.TryGetValue(need.Subject, out var own) ? own : OutsideThisMod;
        foreach (var allowed in setting.Values.Where(allowed => allowed == need.Value == need.Equal))
        foreach (var way in setting.WaysTo(allowed))
            if (
                Meet(
                    way.Concat(rest).ToArray(),
                    new Dictionary<string, string>(decided, StringComparer.Ordinal) { [need.Subject] = allowed }
                ) is
                { } met
            )
                return met;
        return null;
    }
}
