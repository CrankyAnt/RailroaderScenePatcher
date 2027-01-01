// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal sealed class ModFeatureProblems(PatchEngine engine, string owner, ModFeatureCatalogue catalogue)
{
    sealed class Checked(
        ObjectVariants held,
        TargetIdentity target,
        IReadOnlyList<ModFeature> missing,
        IReadOnlyList<VariantClash> clashes
    )
    {
        internal ObjectVariants Held => held;
        internal TargetIdentity Target => target;
        internal IReadOnlyList<ModFeature> Missing => missing;
        internal IReadOnlyList<VariantClash> Clashes => clashes;
        internal PlacesInPlay Places { get; set; } = PlacesInPlay.Unknown;
        internal IReadOnlyList<IReadOnlyList<ModFeature>>? WithoutDetection { get; set; }
    }

    readonly Dictionary<ObjectVariants, Checked> objects = new();
    ILookup<(string, string), Checked> byPath = Enumerable.Empty<Checked>().ToLookup(_ => ("", ""));
    (ScenePatchFile, int) read;

    internal IEnumerable<InspectionProblem> At(ScenePatchFile file, TargetIdentity target)
    {
        Read(file);
        return ProblemsOf(byPath[target.Place].Where(known => TargetIdentity.SameTarget(known.Target, target)));
    }

    internal IEnumerable<InspectionProblem> All(ScenePatchFile file)
    {
        Read(file);
        return ProblemsOf(objects.Values);
    }

    void Read(ScenePatchFile file)
    {
        if (read == (file, file.Version))
            return;
        var held = file.Objects.Where(held => held.NamesModFeatures).ToArray();
        foreach (var gone in objects.Keys.Except(held).ToArray())
            objects.Remove(gone);
        foreach (var added in held.Where(variants => !objects.ContainsKey(variants)))
            if (added.Target is { } target)
                objects[added] = new Checked(
                    added,
                    target,
                    catalogue.MissingFrom(added.ModFeatures.All),
                    added.Clashes(catalogue)
                );
        byPath = objects.Values.ToLookup(known => known.Target.Place);
        read = (file, file.Version);
    }

    IEnumerable<InspectionProblem> ProblemsOf(IEnumerable<Checked> found)
    {
        foreach (var known in found)
        {
            foreach (var problem in MissingFrom("This object", known.Missing))
                yield return problem;
            if (known.Clashes.FirstOrDefault(clash => Counts(known, clash)) is { } clash)
                yield return new InspectionProblem(
                    Text(clash, PlacesOf(known) == PlacesInPlay.One),
                    InspectionProblemKind.ModFeatures,
                    readsWhenDisabled: true
                );
            foreach (var features in WithoutDetection(known))
                yield return new InspectionProblem(
                    CircuitSpanProblems.NoDetectionFor(catalogue.NameOf(features)),
                    InspectionProblemKind.CrossingDetection,
                    readsWhenDisabled: true
                );
        }
    }

    internal static IEnumerable<InspectionProblem> MissingFrom(string subject, IEnumerable<ModFeature> missing) =>
        missing.Select(feature => new InspectionProblem(
            subject
                + " is tied to "
                + feature
                + ", which no longer exists in this mod's settings, so it's always off. In the Mod feature list, point to Repair "
                + feature
                + " to remove it or put another mod feature in its place.",
            InspectionProblemKind.MissingModFeature,
            readsWhenDisabled: true
        ));

    bool Counts(Checked known, VariantClash clash) =>
        (clash.InOnePlace || PlacesOf(known) == PlacesInPlay.One) && !StandsApart(known, clash);

    bool StandsApart(Checked part, VariantClash clash)
    {
        var both = ModFeaturesOn.Of(new[] { clash.First, clash.Last });
        return objects.Values.Any(above =>
            part.Target.IsBelow(above.Target)
            && above.Held.Places(both).Count > 1
            && PlacesOf(above) == PlacesInPlay.Several
        );
    }

    PlacesInPlay PlacesOf(Checked known) =>
        known.Places != PlacesInPlay.Unknown
            ? known.Places
            : known.Places = FeatureInstances.PlacesOf(engine, owner, known.Held.Key, known.Held.Values.First());

    IReadOnlyList<IReadOnlyList<ModFeature>> WithoutDetection(Checked known)
    {
        if (known.WithoutDetection is { } read)
            return read;
        if (known.Target.Component != CrossingCoverageScene.ComponentType)
            return known.WithoutDetection = Array.Empty<IReadOnlyList<ModFeature>>();
        try
        {
            return known.WithoutDetection = engine.Underlying(engine.ResolveUnique(known.Target)).Coverage
                is { } underlying
                ? known
                    .Held.NotShown.Where(variant =>
                        variant.Value["active"] is not JValue { Value: false }
                        && VariantDetection.IsMissing(variant.Value, underlying)
                    )
                    .Select(variant => variant.Features)
                    .ToArray()
                : Array.Empty<IReadOnlyList<ModFeature>>();
        }
        catch (InvalidOperationException)
        {
            return Array.Empty<IReadOnlyList<ModFeature>>();
        }
    }

    string Text(VariantClash clash, bool inOnePlaceOnly)
    {
        string first = catalogue.NameOf(clash.First),
            last = catalogue.NameOf(clash.Last);
        return inOnePlaceOnly
            ? $"{first} and {last} can be on together, but this object has different changes for them and can be in one place only. While both are on, the changes tied to {last} apply, because it comes last in the list of mod features."
            : $"{first} and {last} can be on together, but this object has different changes for them in the same place. While both are on, the changes tied to {last} apply, because it comes last in the list of mod features.";
    }
}
