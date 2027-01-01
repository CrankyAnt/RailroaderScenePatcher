// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Editing;

public sealed class SelectedModFeatures
{
    public static readonly SelectedModFeatures None = new(Array.Empty<ObjectModFeatures>());
    readonly IReadOnlyList<ObjectModFeatures> objects;

    public SelectedModFeatures(IReadOnlyList<ObjectModFeatures> objects)
    {
        this.objects = objects;
        All = objects.SelectMany(held => held.All).Distinct().ToArray();
        Chosen = CommonChoice();
    }

    public int Count => objects.Count;
    public IReadOnlyList<ModFeature> All { get; }
    public IReadOnlyList<ModFeature>? Chosen { get; }
    public int UsingBaseMod => objects.Count(held => held.HasBaseVariant || held.Variants.Count == 0);
    public int? FirstNotTied =>
        Chosen is { Count: > 0 } chosen && TiedTo(chosen) != Count
            ? objects.Select((held, i) => (held, i)).First(item => !item.held.GoesWith(chosen)).i
            : null;
    public IEnumerable<IReadOnlyList<ModFeature>> Shared =>
        objects.Count == 0
            ? Array.Empty<IReadOnlyList<ModFeature>>()
            : objects[0]
                .Variants.Where(variant =>
                    variant.Count > 1 && objects.All(held => held.Variants.Any(other => Same(variant, other)))
                );

    internal IEnumerable<ModFeature> Holding(ModFeature part) =>
        objects.SelectMany(held => held.Holding(part)).Distinct();

    internal bool CanReplace(ModFeature part, ModFeature by) => objects.All(held => held.CanReplace(part, by));

    public int TiedTo(IReadOnlyList<ModFeature> features) => objects.Count(held => held.GoesWith(features));

    public static bool Same(IReadOnlyCollection<ModFeature> a, IReadOnlyCollection<ModFeature> b) =>
        a.Count == b.Count && a.All(b.Contains);

    IReadOnlyList<ModFeature>? CommonChoice()
    {
        IReadOnlyList<ModFeature> none = Array.Empty<ModFeature>();
        var common = objects.Select(held => held.Chosen).FirstOrDefault(chosen => chosen.Count != 0) ?? none;
        return objects.All(held =>
            held.Chosen.Count == 0 ? common.Count == 0 || !held.GoesWith(common) : Same(held.Chosen, common)
        )
            ? common
            : null;
    }
}
