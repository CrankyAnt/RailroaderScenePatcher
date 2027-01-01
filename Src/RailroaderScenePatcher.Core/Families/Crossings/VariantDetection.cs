// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families.Crossings;

internal static class VariantDetection
{
    internal const string LastModFeatureNeedsDetection =
        "Add detection before you remove the last mod feature. Without mod features, this crossing always applies, and then it needs detection. On the controller's Connections tab, click Add detection.";

    internal static ObjectVariants AfterAdding(
        ObjectVariants before,
        ObjectVariants after,
        CrossingCoverage underlying
    ) =>
        after.ChosenOfModFeatures is { } added
        && EarlierOf(before, added) == null
        && !added.SameAs(after.OfModFeatures.First().Item)
            ? after.Rewritten(Without(added.Item, underlying, null))
            : after;

    internal static ObjectVariants AfterMove(ObjectVariants before, ObjectVariants after, CrossingCoverage underlying)
    {
        if (
            after.ChosenOfModFeatures is not { } moved
            || EarlierOf(before, moved) is not { } earlier
            || earlier.SameAs(moved.Item)
        )
            return after;
        var variants = after.OfModFeatures.ToArray();
        if (moved.Features.SequenceEqual(variants[0].Features))
            return variants
                .Skip(1)
                .Where(other => other.SameAs(earlier.Item))
                .Aggregate(after, (settled, other) =>
                    settled.Rewritten(Without(other.Item, underlying, CoverageOf(moved.Item, underlying)))
                );
        var hadItsOwnPlace =
            earlier.Features.Count == moved.Features.Count
            && !before.OfModFeatures.Any(other =>
                !other.Features.SequenceEqual(earlier.Features) && other.SameAs(earlier.Item)
            );
        return hadItsOwnPlace ? after : after.Rewritten(Without(moved.Item, underlying, null));
    }

    internal static void CheckAlwaysApplying(ObjectVariants variants, CrossingCoverage underlying)
    {
        if (
            variants.Shown is { } always
            && underlying.Circuits.Any(circuit => !circuit.Key.IsAddition)
            && IsMissing(always, underlying)
        )
            throw new InvalidOperationException(LastModFeatureNeedsDetection);
    }

    internal static bool IsMissing(JObject variant, CrossingCoverage underlying) =>
        CoverageOf(variant, underlying).Circuits.All(circuit => circuit.Value.Kind == CircuitKind.Detached);

    static VariantPlace? EarlierOf(ObjectVariants before, VariantPlace variant) =>
        before.OfModFeatures.FirstOrDefault(earlier => earlier.Features.Intersect(variant.Features).Any());

    static CrossingCoverage CoverageOf(JObject variant, CrossingCoverage underlying) =>
        CrossingCoverage.Overlay(underlying, PatchEngine.Parse(variant).State.Coverage) ?? underlying;

    static JObject Without(JObject variant, CrossingCoverage underlying, CrossingCoverage? elsewhere)
    {
        var value = PreservingJson.Copy(variant);
        var coverage = CrossingCoverage.In(value) as JObject ?? new JObject();
        var circuits = coverage["circuits"] as JObject ?? new JObject();
        var additions = coverage["additions"] as JObject ?? new JObject();
        foreach (var (key, circuit) in CoverageOf(variant, underlying).Circuits.Select(pair => (pair.Key, pair.Value)))
            if (elsewhere != null && !CircuitCoverage.Same(circuit, elsewhere[key]))
                continue;
            else if (key.IsAddition)
                additions.Remove(key.Id);
            else
                circuits[key.Id] = ModificationJson.CircuitJson(CircuitCoverage.Detached);
        var left = new JObject();
        if (circuits.HasValues)
            left["circuits"] = circuits;
        if (additions.HasValues)
            left["additions"] = additions;
        CrossingCoverage.Write(value, left.HasValues ? left : null);
        return value;
    }
}
