// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.PatchFiles;

internal sealed class ModFeatureRules
{
    record struct Subject(string? Mod, string? Setting, SettingValue? OutsideThisMod);

    record struct Need(Subject Subject, SettingValue Value, bool Equal = true);

    static readonly IReadOnlyList<SettingValue> MetOrNot = new[] { SettingValue.On, SettingValue.Off };
    static readonly IReadOnlyList<IEnumerable<Need>> NeedsNothing = new[] { Enumerable.Empty<Need>() };
    readonly IReadOnlyList<ModFeature> features;
    readonly Dictionary<string, MapModSetting> settings;

    internal ModFeatureRules(IReadOnlyList<ModFeature> features, IEnumerable<MapModSetting> settings)
    {
        this.features = features;
        this.settings = settings.ToDictionary(setting => setting.Key, StringComparer.Ordinal);
    }

    static Subject Own(string? setting) => new(null, setting, null);

    Need NeedOf(SettingCondition condition) =>
        condition is { Mod: null, Setting: { } setting } && settings.ContainsKey(setting)
            ? new Need(Own(setting), condition.Value, condition.Equal)
            : new Need(
                new Subject(condition.Mod, condition.Setting, condition.Value),
                SettingValue.On,
                condition.Equal
            );

    MapModSetting? SettingOf(Subject subject) =>
        subject is { OutsideThisMod: null, Setting: { } setting } ? settings[setting] : null;

    IEnumerable<IEnumerable<Need>> WaysTo(MapModSetting? setting, SettingValue value)
    {
        if (setting == null || value == SettingValue.Off)
            return NeedsNothing;
        var needs = setting.Conditions.Select(NeedOf).ToArray();
        var free = new[] { needs };
        return value == setting.WhenBlocked
            ? free.Concat(needs.Select(need => new[] { need with { Equal = !need.Equal } }))
            : free;
    }

    static Need Wanted(ModFeature feature, bool on = true) =>
        new(
            feature.Track is { } id ? new Subject(null, id, SettingValue.On) : Own(feature.Setting),
            SettingValue.Of(feature),
            on
        );

    internal bool Exists(ModFeature part) => part.Track != null || features.Contains(part);

    internal bool CanBeOnTogether(IEnumerable<ModFeature> together, IReadOnlyList<ModFeature> notWhole)
    {
        var wanted = together.SelectMany(feature => feature.Parts).Distinct().ToArray();
        return wanted.All(Exists)
            && CanMeet(
                wanted.Select(feature => Wanted(feature)).ToArray(),
                notWhole.Where(combination => combination.Parts.All(Exists)).ToArray()
            );
    }

    bool CanMeet(Need[] needs, ModFeature[] notWhole) =>
        Meet(needs) != null
        && (
            notWhole.Length == 0
            || notWhole[0]
                .Parts.Any(part => CanMeet(needs.Append(Wanted(part, false)).ToArray(), notWhole.Skip(1).ToArray()))
        );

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
        return features.Where(other =>
            met.TryGetValue(Own(other.Setting), out var value) && value == SettingValue.Of(other)
        );
    }

    Dictionary<Subject, SettingValue>? Meet(IEnumerable<Need> needs) =>
        Meet(needs.ToArray(), new Dictionary<Subject, SettingValue>());

    Dictionary<Subject, SettingValue>? Meet(IReadOnlyList<Need> needs, Dictionary<Subject, SettingValue> decided)
    {
        if (needs.Count == 0)
            return decided;
        var need = needs[0];
        var rest = needs.Skip(1);
        if (decided.TryGetValue(need.Subject, out var value))
            return value == need.Value == need.Equal ? Meet(rest.ToArray(), decided) : null;
        var setting = SettingOf(need.Subject);
        foreach (var allowed in (setting?.Values ?? MetOrNot).Where(allowed => allowed == need.Value == need.Equal))
        foreach (var way in WaysTo(setting, allowed))
            if (
                Meet(
                    way.Concat(rest).ToArray(),
                    new Dictionary<Subject, SettingValue>(decided) { [need.Subject] = allowed }
                ) is
                { } met
            )
                return met;
        return null;
    }
}
