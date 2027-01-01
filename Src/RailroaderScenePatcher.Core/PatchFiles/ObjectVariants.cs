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

public sealed class ObjectModFeatures(
    IReadOnlyList<IReadOnlyList<ModFeature>> variants,
    IReadOnlyList<ModFeature> chosen,
    bool hasBaseVariant
)
{
    internal const string AlreadyUsed = "This mod feature is already used here.";
    public static readonly ObjectModFeatures None = new(
        Array.Empty<IReadOnlyList<ModFeature>>(),
        Array.Empty<ModFeature>(),
        false
    );
    public IReadOnlyList<IReadOnlyList<ModFeature>> Variants => variants;
    public IReadOnlyList<ModFeature> Chosen => chosen;
    public bool HasBaseVariant => hasBaseVariant;
    public IEnumerable<ModFeature> All => Variants.SelectMany(variant => variant);

    internal static ObjectModFeatures OfMark(IEnumerable<ModFeature> named, IReadOnlyList<ModFeature>? chosen = null)
    {
        var variants = named.Select(feature => new[] { feature }).ToArray();
        return new ObjectModFeatures(variants, chosen ?? Array.Empty<ModFeature>(), variants.Length == 0);
    }

    internal IEnumerable<ModFeature> Holding(ModFeature part) => All.Where(feature => feature.Parts.Contains(part));

    internal bool CanReplace(ModFeature part, ModFeature by)
    {
        var named = Variants.SelectMany(variant => ModFeature.Replacing(variant, part, by)).ToArray();
        return named.Distinct().Count() == named.Length
            && Holding(part).All(feature => !feature.IsCombination || feature.Replacing(part, by).IsCombination);
    }
}

internal sealed class VariantPlace(string key, JObject item, IReadOnlyList<ModFeature> features)
{
    internal string Key => key;
    internal JObject Item => item;
    internal IReadOnlyList<ModFeature> Features => features;
    internal bool IsOfTheObjectItself => PlaceOf(Item) == null;

    static readonly string[] NotAValue =
    {
        "target",
        ModObjects.SourceMember,
        ModObjects.DestinationControllerMember,
        ModFeature.Member,
        "dependsOn",
        "placement",
    };

    static bool IsPad(JObject item) =>
        item["target"] is JObject target && (string?)target["structure"] == CrossingPadScene.Structure;

    static JToken? PlaceOf(JObject item) =>
        IsPad(item) ? (item["relationships"] as JObject)?["trackMarker"] : item["placement"];

    internal static bool Same(JObject a, JObject b) => new VariantPlace("", a, Array.Empty<ModFeature>()).SameAs(b);

    internal bool SameAs(JObject other)
    {
        JToken? a = PlaceOf(Item),
            b = PlaceOf(other);
        if (a == null || b == null)
            return a == null && b == null;
        try
        {
            ObjectState mine = PatchEngine.Parse(Item).State,
                theirs = PatchEngine.Parse(other).State;
            return IsPad(Item) ? MarkerBinding.Same(mine.Marker, theirs.Marker)
                : mine.Following is { } following
                    ? theirs.Following is { } followed && FollowingPlacement.Same(following, followed)
                : PlacementMath.SamePlacement(mine, theirs);
        }
        catch (InvalidOperationException)
        {
            return PreservingJson.SameValue(a, b);
        }
    }

    internal bool SameValuesAs(JObject other) =>
        PreservingJson.SameValue(ValuesBesidePlace(Item), ValuesBesidePlace(other));

    static JObject ValuesBesidePlace(JObject item)
    {
        var values = PreservingJson.Copy(item);
        foreach (var member in NotAValue)
            values.Remove(member);
        if (IsPad(item) && values["relationships"] is JObject relationships)
        {
            relationships.Remove("trackMarker");
            if (!relationships.HasValues)
                values.Remove("relationships");
        }
        return values;
    }
}

internal sealed class LastDecides(string key, IReadOnlyList<ModFeature> features)
{
    internal string Key => key;
    internal IReadOnlyList<ModFeature> Features => features;
    internal ModFeature Last => features[features.Count - 1];
}

internal sealed class VariantClash(ModFeature first, ModFeature last, bool inOnePlace)
{
    internal ModFeature First => first;
    internal ModFeature Last => last;
    internal bool InOnePlace => inOnePlace;
}

internal sealed class ObjectVariants
{
    sealed class Variant(string? key, JObject value, IReadOnlyList<ModFeature> features)
    {
        internal string? Key => key;
        internal JObject Value => value;
        internal IReadOnlyList<ModFeature> Features => features;
    }

    static readonly string[] BaseRelationships = { "trackMarker" };
    static readonly IReadOnlyList<ModFeature> Base = Array.Empty<ModFeature>();
    readonly IReadOnlyList<Variant> variants;
    readonly Variant? chosenVariant;

    ObjectVariants(string key, IReadOnlyList<Variant> variants, IReadOnlyList<ModFeature>? chosen = null)
    {
        Key = key;
        this.variants = variants;
        Chosen = chosen ?? (variants.Count == 0 || variants.Any(IsBase) ? Base : variants[0].Features);
        chosenVariant = Holding(Chosen);
        Shown = chosenVariant?.Value ?? AbsentModObject();
    }

    internal string Key { get; }
    internal TargetIdentity? Target => PatchEngine.TryParseTarget(Values.FirstOrDefault()?["target"] as JObject);
    internal IReadOnlyList<ModFeature> Chosen { get; }
    internal JObject? Shown { get; }
    internal bool Any => variants.Count != 0;
    internal IEnumerable<JObject> Values => variants.Select(variant => variant.Value);
    internal IEnumerable<string> StoredKeys => variants.Select(variant => variant.Key).OfType<string>();
    internal IEnumerable<(IReadOnlyList<ModFeature> Features, JObject Value)> NotShown =>
        variants.Where(variant => variant != chosenVariant).Select(variant => (variant.Features, variant.Value));
    internal bool NamesModFeatures => variants.Any(variant => !IsBase(variant));
    internal ObjectVariants None => new(Key, Array.Empty<Variant>());
    internal bool StoredAsShown =>
        variants.Count == 0
        || variants.Count == 1 && variants[0].Key == Key && ReferenceEquals(variants[0].Value, Shown);

    internal ObjectModFeatures ModFeatures =>
        new(
            variants.Where(variant => !IsBase(variant)).Select(variant => variant.Features).ToArray(),
            Chosen,
            variants.Any(IsBase)
        );

    static bool IsBase(Variant variant) => variant.Features.Count == 0;

    static bool SameFeatures(IReadOnlyCollection<ModFeature> a, IReadOnlyCollection<ModFeature> b) =>
        a.Count == b.Count && a.All(b.Contains);

    Variant? Holding(IReadOnlyList<ModFeature> features) =>
        features.Count == 0
            ? variants.FirstOrDefault(IsBase)
            : variants.FirstOrDefault(variant => features.All(variant.Features.Contains));

    JObject? AbsentModObject()
    {
        if (variants.Count == 0 || variants[0].Value[ModObjects.SourceMember] == null)
            return null;
        var absent = Naming(variants[0].Value, Base);
        absent["active"] = false;
        if (absent["relationships"] is JObject relationships)
        {
            foreach (var property in relationships.Properties().ToList())
                if (!BaseRelationships.Contains(property.Name))
                    property.Remove();
            if (!relationships.HasValues)
                absent.Remove("relationships");
        }
        return absent;
    }

    static JObject Naming(JObject value, IReadOnlyList<ModFeature> features)
    {
        var named = PreservingJson.Copy(value);
        ModFeature.Write(named, features);
        return named;
    }

    static IReadOnlyList<ModFeature> FeaturesOf(JObject value)
    {
        try
        {
            return ModFeature.Of(value);
        }
        catch (InvalidPatchDefinitionException)
        {
            return Base;
        }
    }

    internal static ObjectVariants Of(string key, JObject? value) =>
        new(key, value == null ? Array.Empty<Variant>() : new[] { new Variant(key, value, FeaturesOf(value)) });

    internal static ObjectVariants Of(string key, IEnumerable<JObject> values) =>
        new(key, values.Select(value => new Variant(key, value, FeaturesOf(value))).ToArray());

    internal JObject? Like(JObject value)
    {
        var features = FeaturesOf(value);
        return variants.FirstOrDefault(variant => SameFeatures(variant.Features, features))?.Value;
    }

    internal bool SameVariants(ObjectVariants other) =>
        variants.Count == other.variants.Count
        && variants.All(variant =>
            other.Like(variant.Value) is { } value && PreservingJson.SameModification(value, variant.Value)
        );

    ObjectVariants Replacing(Variant old, IEnumerable<Variant> by, IReadOnlyList<ModFeature> chosen) =>
        new(Key, variants.SelectMany(variant => variant == old ? by : new[] { variant }).ToArray(), chosen);

    internal ObjectVariants Rewritten(JObject value)
    {
        var features = FeaturesOf(value);
        return variants.FirstOrDefault(variant => SameFeatures(variant.Features, features)) is { } held
            ? Replacing(held, new[] { new Variant(held.Key, value, features) }, Chosen)
            : this;
    }

    internal ObjectVariants Edited(JObject? value)
    {
        if (value == null)
            return chosenVariant == null ? this : Replacing(chosenVariant, Array.Empty<Variant>(), Base);
        if (chosenVariant == null)
            return variants.Count == 0
                ? Of(Key, value)
                : new ObjectVariants(
                    Key,
                    variants.Append(new Variant(null, WithTarget(Naming(value, Base)), Base)).ToArray(),
                    Base
                );
        if (SameFeatures(Chosen, chosenVariant.Features))
            return Replacing(
                chosenVariant,
                new[] { new Variant(chosenVariant.Key, value, FeaturesOf(value)) },
                FeaturesOf(value)
            );
        var others = chosenVariant.Features.Except(Chosen).ToArray();
        var both = new[] { (Value: chosenVariant.Value, Features: others), (Value: value, Features: Chosen) };
        return Replacing(
            chosenVariant,
            both.OrderByDescending(half => half.Features.Contains(chosenVariant.Features[0]))
                .Select(
                    (half, i) =>
                        new Variant(i == 0 ? chosenVariant.Key : null, Naming(half.Value, half.Features), half.Features)
                ),
            Chosen
        );
    }

    internal ObjectVariants WithDetectionAtOnePlace(ObjectVariants before, Func<JObject, JObject> withoutDetection)
    {
        if (
            before.chosenVariant?.Value is not { } old
            || chosenVariant is not { } edited
            || IsBase(edited)
            || VariantPlace.Same(old, edited.Value)
        )
            return this;
        var left = variants.Where(variant => variant != edited && VariantPlace.Same(old, variant.Value)).ToArray();
        var second =
            left.Length == 0 ? left
            : edited != variants.First(variant => !IsBase(variant)) ? new[] { edited }
            : left.Where(variant =>
                    !IsBase(variant)
                    && PreservingJson.SameValue(CrossingCoverage.In(variant.Value), CrossingCoverage.In(edited.Value))
                )
                .ToArray();
        return second.Length == 0
            ? this
            : new ObjectVariants(
                Key,
                variants
                    .Select(variant =>
                        second.Contains(variant)
                            ? new Variant(variant.Key, withoutDetection(variant.Value), variant.Features)
                            : variant
                    )
                    .ToArray(),
                Chosen
            );
    }

    JObject WithTarget(JObject value)
    {
        if (variants.Count != 0 && variants[0].Value["target"] is { } target)
            value["target"] = target.DeepClone();
        return value;
    }

    internal ObjectVariants Choosing(IReadOnlyList<ModFeature> features) =>
        features.Count == 0 || Holding(features) != null
            ? new ObjectVariants(Key, variants, features)
            : throw new InvalidOperationException("This object isn't tied to that mod feature");

    internal ObjectVariants ShowingAs(ObjectVariants other) => ShowingAs(other.Chosen);

    internal ObjectVariants ShowingAs(IReadOnlyList<ModFeature> features) =>
        features.Count == 0 || Holding(features) != null ? Choosing(features) : this;

    internal ObjectVariants Adding(ModFeature feature, JObject untouched)
    {
        var chosen = new[] { feature };
        if (Holding(chosen) != null)
            return Choosing(chosen);
        if (chosenVariant != null && (Chosen.Count != 0 || !NamesModFeatures))
        {
            var features = ModFeature.Adding(chosenVariant.Features, feature).ToArray();
            return Replacing(
                chosenVariant,
                new[] { new Variant(chosenVariant.Key, Naming(chosenVariant.Value, features), features) },
                chosen
            );
        }
        var start = Naming(Shown ?? WithTarget(untouched), chosen);
        return new ObjectVariants(Key, variants.Append(new Variant(null, start, chosen)).ToArray(), chosen);
    }

    internal ObjectVariants Removing(IReadOnlyList<ModFeature> features)
    {
        var kept = new List<Variant>();
        var emptied = new List<Variant>();
        foreach (var variant in variants)
        {
            var rest = ModFeature.Removing(variant.Features, features).ToArray();
            if (rest.Length == variant.Features.Count)
                kept.Add(variant);
            else if (rest.Length != 0)
                kept.Add(new Variant(variant.Key, Naming(variant.Value, rest), rest));
            else
                emptied.Add(variant);
        }
        if (kept.Count == 0 && emptied.Count != 0)
        {
            var last = emptied.Find(variant => variant == chosenVariant) ?? emptied[0];
            var always = Naming(last.Value, Base);
            if (!PatchEditingSession.Empty(always))
                kept.Add(new Variant(last.Key, always, Base));
        }
        var stays = Chosen.Except(features).ToArray();
        var beside = (chosenVariant?.Features ?? Base).Except(features).ToArray();
        return new ObjectVariants(
            Key,
            kept,
            stays.Length != 0 ? stays
                : beside.Length != 0 ? beside
                : null
        );
    }

    internal ObjectVariants Repaired(ModFeature missing, ModFeature? by)
    {
        var held = ModFeatures;
        if (by == null)
            return Removing(held.Holding(missing).ToArray());
        if (!held.CanReplace(missing, by))
            throw new InvalidOperationException(ObjectModFeatures.AlreadyUsed);
        return new ObjectVariants(Key, variants.Select(Repairing).ToArray(), Named(Chosen));

        IReadOnlyList<ModFeature> Named(IReadOnlyList<ModFeature> features) =>
            ModFeature.Replacing(features, missing, by).ToArray();

        Variant Repairing(Variant variant) =>
            variant.Features.Any(feature => feature.Parts.Contains(missing))
                ? new Variant(variant.Key, Naming(variant.Value, Named(variant.Features)), Named(variant.Features))
                : variant;
    }

    internal IReadOnlyList<VariantPlace> Applying(ModFeaturesOn on)
    {
        var deciding = on.Deciding(variants.SelectMany(variant => variant.Features)).ToList();
        if (deciding.Count == 0)
            return variants.Where(IsBase).Select(variant => PlaceOf(variant, Base)).ToArray();
        return variants
            .Select(variant => PlaceOf(variant, deciding.Where(variant.Features.Contains).ToArray()))
            .Where(variant => variant.Features.Count != 0)
            .OrderBy(variant => deciding.IndexOf(variant.Features[variant.Features.Count - 1]))
            .ToArray();
    }

    VariantPlace PlaceOf(Variant variant, IReadOnlyList<ModFeature> features) =>
        new(variant.Key ?? Key, variant.Value, features);

    internal JObject? Applied(ModFeaturesOn on) =>
        Applying(on) is { Count: > 0 } applying ? applying[applying.Count - 1].Item : null;

    internal LastDecides? DecidedByLast(ModFeaturesOn on)
    {
        var applying = Applying(on);
        return applying.Any(variant => !variant.SameAs(applying[0].Item) || !variant.SameValuesAs(applying[0].Item))
            ? new LastDecides(Key, on.Deciding(applying.SelectMany(variant => variant.Features)))
            : null;
    }

    internal IReadOnlyList<VariantClash> Clashes(ModFeatureCatalogue catalogue)
    {
        var clashes = new List<VariantClash>();
        var differing = variants.Where(variant => !IsBase(variant)).ToArray();
        var named = differing.SelectMany(variant => variant.Features).ToArray();
        for (var i = 0; i < differing.Length; i++)
        for (var j = i + 1; j < differing.Length; j++)
        {
            var one = new VariantPlace(Key, differing[i].Value, differing[i].Features);
            var other = differing[j].Value;
            var inOnePlace = one.SameAs(other);
            if (inOnePlace && one.SameValuesAs(other))
                continue;
            foreach (var a in differing[i].Features)
            foreach (var b in differing[j].Features)
                if (catalogue.CanBothDecide(a, b, named))
                {
                    var ordered = catalogue.InOrder(new[] { a, b }).ToArray();
                    clashes.Add(new VariantClash(ordered[0], ordered[1], inOnePlace));
                }
        }
        return clashes;
    }

    internal IReadOnlyList<VariantPlace> Places(ModFeaturesOn on)
    {
        var places = new List<VariantPlace>();
        foreach (var variant in Applying(on))
        {
            var shared = places.FirstOrDefault(place => place.SameAs(variant.Item));
            if (shared != null)
                places.Remove(shared);
            places.Add(
                new VariantPlace(
                    variant.Key,
                    variant.Item,
                    (shared?.Features ?? Base).Concat(variant.Features).ToArray()
                )
            );
        }
        var standing = places.Where(place => place.Item["active"] is not JValue { Value: false }).ToArray();
        return standing.Length != 0 ? standing : places.Skip(places.Count - 1).ToArray();
    }

    internal ObjectVariants Keyed(Func<string, bool> taken)
    {
        if (variants.Count == 0)
            return this;
        var keys = variants.Select(variant => variant.Key).ToArray();
        var holder = Array.FindIndex(variants.ToArray(), IsBase);
        if (holder < 0)
            holder = Math.Max(0, Array.IndexOf(keys, Key));
        if (keys[holder] != Key)
        {
            var other = Array.IndexOf(keys, Key);
            if (other >= 0)
                keys[other] = keys[holder];
            keys[holder] = Key;
        }
        for (var i = 0; i < keys.Length; i++)
        for (var n = 2; keys[i] == null; n++)
            if (Key + "-" + n is var next && !keys.Contains(next) && !taken(next))
                keys[i] = next;
        return variants.Select((variant, i) => variant.Key == keys[i]).All(same => same)
            ? this
            : new ObjectVariants(
                Key,
                variants.Select((variant, i) => new Variant(keys[i], variant.Value, variant.Features)).ToArray(),
                Chosen
            );
    }

    internal static IEnumerable<ObjectVariants> In(JObject modifications)
    {
        var items = modifications
            .Properties()
            .Where(property => property.Value is JObject)
            .Select(property => (Key: property.Name, Value: (JObject)property.Value))
            .ToArray();
        if (!items.Any(item => item.Value[ModFeature.Member] != null))
            yield break;
        var objects = new List<(TargetIdentity Target, List<Variant> Variants)>();
        var atPath = new Dictionary<(string, string), List<(TargetIdentity Target, List<Variant> Variants)>>();
        foreach (var (key, value) in items)
        {
            TargetIdentity target;
            IReadOnlyList<ModFeature> features;
            try
            {
                target = PatchEngine.ParseTarget(value["target"] as JObject);
                features = ModFeature.Of(value);
            }
            catch (InvalidOperationException)
            {
                continue;
            }
            var place = (target.Scene, ModObjects.Canonical(target.Path));
            if (!atPath.TryGetValue(place, out var here))
                atPath[place] = here = new List<(TargetIdentity, List<Variant>)>();
            var index = here.FindIndex(known =>
                TargetIdentity.SameObject(known.Target, target)
                && (
                    known.Target.Structure == null
                    || target.Structure == null
                    || known.Target.Structure == target.Structure
                )
            );
            if (index < 0)
            {
                index = here.Count;
                here.Add((target, new List<Variant>()));
                objects.Add(here[index]);
            }
            here[index].Variants.Add(new Variant(key, value, features));
        }
        foreach (var (target, found) in objects)
            if (ObjectKey(target, found, modifications) is { } key)
                yield return new ObjectVariants(key, found);
    }

    static string? ObjectKey(TargetIdentity target, List<Variant> found, JObject modifications)
    {
        var all = found.SelectMany(variant => variant.Features).ToArray();
        if (all.Length == 0 || all.Distinct().Count() != all.Length || found.Count(IsBase) > 1)
            return null;
        var sources = found.Count(variant => variant.Value[ModObjects.SourceMember] != null);
        if (sources == 0)
            return found
                .Select(variant => variant.Key)
                .OfType<string>()
                .OrderBy(key => key, StringComparer.Ordinal)
                .First();
        if (sources != found.Count || ModObjects.KeyIn(target.Path) is not { } marked)
            return null;
        return modifications[marked] == null || found.Any(variant => variant.Key == marked) ? marked : null;
    }
}
