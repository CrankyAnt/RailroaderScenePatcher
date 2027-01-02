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
        OptionMember = "equals",
        TrackMember = "track",
        CombinationMember = "all";
    const string Shape =
        "modFeatures must be a nonempty list. Each item needs a setting key, a track ID, or a list under all with at least two different mod features. If the setting has choices, include the option's value too";
    readonly IReadOnlyList<ModFeature> combined = Array.Empty<ModFeature>();

    public ModFeature(string setting, string? option = null)
    {
        Setting = setting;
        Option = option;
    }

    ModFeature(string? track, IReadOnlyList<ModFeature> combined)
    {
        Track = track;
        this.combined = combined;
    }

    public static ModFeature OfTrack(string id) => new(id, Array.Empty<ModFeature>());

    public static ModFeature Combining(IEnumerable<ModFeature> features)
    {
        var parts = features.SelectMany(feature => feature.Parts).Distinct().ToArray();
        return parts.Length == 1 ? parts[0] : new ModFeature(null, parts);
    }

    public string? Setting { get; }
    public string? Option { get; }
    public string? Track { get; }
    public bool IsCombination => combined.Count != 0;
    public IReadOnlyList<ModFeature> Parts => IsCombination ? combined : new[] { this };

    internal bool IsWithin(ModFeature combination) =>
        Parts.Count < combination.Parts.Count && Parts.All(combination.Parts.Contains);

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
        if (item[SettingMember] != null)
            return item[TrackMember] == null && item[CombinationMember] == null && Text(item[SettingMember]) is { } key
                ? item[OptionMember] is not { } option
                    ? new ModFeature(key)
                    : option.Type == JTokenType.String
                        ? new ModFeature(key, (string?)option)
                        : throw new InvalidPatchDefinitionException(Shape)
                : throw new InvalidPatchDefinitionException(Shape);
        if (item.Count == 1 && Text(item[TrackMember]) is { } id)
            return OfTrack(id);
        if (item.Count == 1 && item[CombinationMember] is JArray { Count: > 1 } all)
        {
            var parts = all.Select(Parse).ToArray();
            if (!parts.Any(part => part.IsCombination) && parts.Distinct().Count() == parts.Length)
                return new ModFeature(null, parts);
        }
        throw new InvalidPatchDefinitionException(Shape);
    }

    static string? Text(JToken? token) =>
        token is { Type: JTokenType.String } && (string?)token is { Length: > 0 } text ? text : null;

    public static bool SameSet(IReadOnlyCollection<ModFeature> a, IReadOnlyCollection<ModFeature> b) =>
        a.Count == b.Count && a.All(b.Contains);

    internal static IEnumerable<ModFeature> Adding(IEnumerable<ModFeature> named, ModFeature feature) =>
        named.Append(feature).Distinct();

    internal static IEnumerable<ModFeature> Removing(IEnumerable<ModFeature> named, IEnumerable<ModFeature> features) =>
        named.Except(features);

    internal static IEnumerable<ModFeature> Replacing(IEnumerable<ModFeature> named, ModFeature part, ModFeature by) =>
        named.Select(feature => feature.Replacing(part, by)).Distinct();

    internal ModFeature Replacing(ModFeature part, ModFeature by) =>
        Parts.Contains(part) ? Combining(Parts.Select(own => own.Equals(part) ? by : own)) : this;

    internal static void Write(JObject item, IEnumerable<ModFeature> named)
    {
        var list = ToJson(named);
        if (list.Count == 0)
            item.Remove(Member);
        else
            item[Member] = list;
    }

    static JArray ToJson(IEnumerable<ModFeature> features) =>
        new(features.Select(feature => (object)feature.ToJson()).ToArray());

    JObject ToJson()
    {
        if (IsCombination)
            return new JObject { [CombinationMember] = ToJson(combined) };
        if (Track != null)
            return new JObject { [TrackMember] = Track };
        var json = new JObject { [SettingMember] = Setting };
        if (Option != null)
            json[OptionMember] = Option;
        return json;
    }

    public override string ToString() =>
        IsCombination ? String.Join(" + ", combined)
        : Track != null ? "track " + Track
        : Option == null ? Setting ?? ""
        : Setting + ": " + Option;

    public bool Equals(ModFeature? other) =>
        other != null
        && (Setting, Option, Track) == (other.Setting, other.Option, other.Track)
        && combined.Count == other.combined.Count
        && combined.All(other.combined.Contains);

    public override bool Equals(object? obj) => Equals(obj as ModFeature);

    public override int GetHashCode() =>
        combined.Aggregate((Setting, Option, Track).GetHashCode(), (hash, part) => hash ^ part.GetHashCode());
}

internal sealed class ModFeatureOrder(IReadOnlyList<ModFeature> settings) : IComparer<ModFeature>
{
    public int Compare(ModFeature? one, ModFeature? other)
    {
        if (one == null || other == null)
            return (one == null ? 0 : 1) - (other == null ? 0 : 1);
        ModFeature[] mine = LastFirst(one),
            theirs = LastFirst(other);
        for (var i = 0; i < Math.Min(mine.Length, theirs.Length); i++)
            if (ComparePart(mine[i], theirs[i]) is var order and not 0)
                return order;
        return mine.Length - theirs.Length;
    }

    ModFeature[] LastFirst(ModFeature feature)
    {
        var parts = feature.Parts.ToArray();
        Array.Sort(parts, (one, other) => ComparePart(other, one));
        return parts;
    }

    int ComparePart(ModFeature one, ModFeature other)
    {
        var order = Place(one).CompareTo(Place(other));
        return order != 0 ? order : String.CompareOrdinal(one.ToString(), other.ToString());
    }

    int Place(ModFeature part)
    {
        for (var i = 0; i < settings.Count; i++)
            if (settings[i].Equals(part))
                return i;
        return part.Track != null ? settings.Count : settings.Count + 1;
    }
}

public sealed class ModFeatureCatalogue
{
    public const string BaseMod = "Default (base mod)";
    public static readonly ModFeatureCatalogue Empty = new(Array.Empty<MapModSetting>()),
        Unreadable = new(Array.Empty<MapModSetting>(), canTellWhatExists: false);
    readonly IReadOnlyList<MapModSetting> settings;
    readonly Dictionary<ModFeature, string> names;
    readonly ModFeatureRules rules;
    readonly ModFeatureOrder order;
    readonly bool canTellWhatExists;

    ModFeatureCatalogue(
        IReadOnlyList<MapModSetting> settings,
        IEnumerable<ModFeature>? fromComposition = null,
        bool canTellWhatExists = true
    )
    {
        this.settings = settings;
        this.canTellWhatExists = canTellWhatExists;
        names = settings
            .SelectMany(setting => setting.Features)
            .ToDictionary(named => named.Feature, named => named.Name);
        Features = settings.SelectMany(setting => setting.Features).Select(named => named.Feature).ToArray();
        rules = new ModFeatureRules(Features, settings);
        order = new ModFeatureOrder(Features);
        Choices = Features
            .Concat(InOrder((fromComposition ?? Array.Empty<ModFeature>()).Distinct().Except(Features)))
            .OrderBy(feature => feature.IsCombination)
            .ToArray();
    }

    public IReadOnlyList<ModFeature> Features { get; }
    public IReadOnlyList<ModFeature> Choices { get; }
    public IEnumerable<string> Settings => settings.Select(setting => setting.Key);

    public IEnumerable<ModFeature> InOrder(IEnumerable<ModFeature> named) => named.OrderBy(feature => feature, order);

    internal ModFeaturesOn OnlyOn(IEnumerable<ModFeature> features) =>
        ModFeaturesOn.Of(InOrder(features.SelectMany(feature => feature.Parts)));

    internal IReadOnlyList<ModFeature> MissingFrom(IEnumerable<ModFeature> named) =>
        canTellWhatExists
            ? InOrder(named.SelectMany(feature => feature.Parts).Distinct().Where(part => !rules.Exists(part)))
                .ToArray()
            : Array.Empty<ModFeature>();

    public bool CanBeOnTogether(IEnumerable<ModFeature> features) =>
        rules.CanBeOnTogether(features, Array.Empty<ModFeature>());

    internal bool CanBothDecide(ModFeature one, ModFeature other, IEnumerable<ModFeature> named) =>
        rules.CanBeOnTogether(
            new[] { one, other },
            named.Where(larger => one.IsWithin(larger) || other.IsWithin(larger)).ToArray()
        );

    public ModFeatureCatalogue WithComposition(string json) => new(settings, NamedIn(json));

    IEnumerable<ModFeature> NamedIn(string composition)
    {
        foreach (var conditions in DividedMap.ConditionsIn(composition))
        {
            foreach (var track in conditions.SelectMany(condition => condition.Features))
                if (track.Track != null)
                    yield return track;
            if (conditions.Count == 0 || conditions.Any(condition => !condition.Wanted))
                continue;
            IEnumerable<IEnumerable<ModFeature>> ways = new[] { Enumerable.Empty<ModFeature>() };
            foreach (var condition in conditions)
                ways = ways.SelectMany(way => condition.Features.Select(feature => way.Append(feature))).ToArray();
            foreach (var feature in ways.Select(ModFeature.Combining))
                if (feature.IsCombination && CanBeOnTogether(feature.Parts))
                    yield return feature;
        }
    }

    public ModFeaturesOn? Toggled(ModFeature feature, ModFeaturesOn on)
    {
        var shown = Features.Where(on.Contains).ToArray();
        if (
            on.Contains(feature)
            && feature.Option != null
            && shown.Count(other => other.Setting == feature.Setting) == 1
        )
            return null;
        return rules.Closest(feature, !on.Contains(feature), shown) is { } closest ? on.WithSettings(closest) : null;
    }

    public string NameOf(ModFeature feature) =>
        feature.IsCombination ? String.Join(" + ", InOrder(feature.Parts).Select(NameOf))
        : feature.Track != null ? "Track of another mod: " + feature.Track
        : names.TryGetValue(feature, out var name) ? name
        : feature.ToString();

    public string NameOf(IReadOnlyList<ModFeature> features) =>
        features.Count == 0 ? BaseMod : String.Join(", ", InOrder(features).Select(NameOf));

    public static ModFeatureCatalogue Read(string json, string mod) => new(MapModSetting.ReadAll(json, mod));

    public ModFeaturesOn On(Func<string, object?> valueOf, Func<string, bool>? isTrackOnMap = null)
    {
        var values = Settings.ToDictionary(key => key, valueOf, StringComparer.Ordinal);
        if (values.Values.Any(value => value == null))
            return ModFeaturesOn.Unreadable("Railroader Mod Settings has no values for this mod");
        return ModFeaturesOn.Of(
            settings.SelectMany(setting =>
                setting
                    .Features.Select(named => named.Feature)
                    .Where(feature =>
                        feature.Option == null
                            ? values[setting.Key] is true
                            : values[setting.Key] is string chosen && chosen == feature.Option
                    )
            ),
            isTrackOnMap
        );
    }
}

public sealed class ModFeaturesOn
{
    readonly IReadOnlyList<ModFeature> on;
    readonly Func<string, bool> isTrackOnMap;

    ModFeaturesOn(IEnumerable<ModFeature> on, Func<string, bool> isTrackOnMap, string? problem)
    {
        this.on = on.SelectMany(feature => feature.Parts).Distinct().ToArray();
        this.isTrackOnMap = isTrackOnMap;
        Problem = problem;
    }

    public string? Problem { get; }

    public static ModFeaturesOn Of(IEnumerable<ModFeature> on, Func<string, bool>? isTrackOnMap = null) =>
        new(on, isTrackOnMap ?? (_ => false), null);

    public static ModFeaturesOn Unreadable(string problem) => new(Array.Empty<ModFeature>(), _ => false, problem);

    public bool Contains(ModFeature feature) =>
        feature.Parts.All(part => on.Contains(part) || part.Track is { } id && isTrackOnMap(id));

    internal ModFeaturesOn WithSettings(IEnumerable<ModFeature> settings) => new(settings, isTrackOnMap, Problem);

    internal ModFeaturesOn Without(IReadOnlyCollection<ModFeature> parts) =>
        new(on.Except(parts), id => !parts.Any(part => part.Track == id) && isTrackOnMap(id), Problem);

    internal IReadOnlyList<ModFeature> Deciding(IEnumerable<ModFeature> named)
    {
        var holding = named.Where(Contains).ToArray();
        return holding
            .Where(feature => !holding.Any(feature.IsWithin))
            .OrderBy(feature => feature, new ModFeatureOrder(on))
            .ToArray();
    }

    internal bool Applies(IReadOnlyList<ModFeature> features) => features.Count == 0 || features.Any(Contains);
}
