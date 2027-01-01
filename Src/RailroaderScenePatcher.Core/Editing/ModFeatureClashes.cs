// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing;

internal sealed class ModFeatureClashes(PatchEngine engine, string owner, ModFeatureCatalogue catalogue)
{
    sealed class Checked(ObjectVariants held, TargetIdentity target, IReadOnlyList<VariantClash> clashes)
    {
        internal ObjectVariants Held => held;
        internal TargetIdentity Target => target;
        internal IReadOnlyList<VariantClash> Clashes => clashes;
        internal bool? InOnePlaceOnly { get; set; }
    }

    readonly Dictionary<ObjectVariants, Checked> objects = new();
    ILookup<(string, string), Checked> byPath = Enumerable.Empty<Checked>().ToLookup(_ => ("", ""));
    (ScenePatchFile, int) read;

    internal IEnumerable<string> At(ScenePatchFile file, TargetIdentity target)
    {
        Read(file);
        return TextsOf(
            byPath[PlaceOf(target)]
                .Where(known =>
                    TargetIdentity.SameObject(known.Target, target)
                    && (
                        known.Target.Structure == null
                        || target.Structure == null
                        || known.Target.Structure == target.Structure
                    )
                )
        );
    }

    internal IEnumerable<string> All(ScenePatchFile file)
    {
        Read(file);
        return TextsOf(objects.Values);
    }

    static (string, string) PlaceOf(TargetIdentity target) => (target.Scene, ModObjects.Canonical(target.Path));

    void Read(ScenePatchFile file)
    {
        if (read == (file, file.Version))
            return;
        var held = file.Objects.Where(held => held.NamesModFeatures).ToArray();
        foreach (var gone in objects.Keys.Except(held).ToArray())
            objects.Remove(gone);
        foreach (var added in held.Where(variants => !objects.ContainsKey(variants)))
            if (added.Target is { } target)
                objects[added] = new Checked(added, target, added.Clashes(catalogue));
        byPath = objects.Values.ToLookup(known => PlaceOf(known.Target));
        read = (file, file.Version);
    }

    IEnumerable<string> TextsOf(IEnumerable<Checked> found) =>
        found
            .Select(known =>
                known.Clashes.FirstOrDefault(clash => Counts(known, clash)) is { } clash
                    ? Text(clash, InOnePlaceOnly(known) == true)
                    : null
            )
            .OfType<string>();

    bool Counts(Checked known, VariantClash clash) =>
        (clash.InOnePlace || InOnePlaceOnly(known) == true) && !StandsApart(known, clash);

    bool StandsApart(Checked part, VariantClash clash)
    {
        var both = ModFeaturesOn.Of(new[] { clash.First, clash.Last });
        return objects.Values.Any(above =>
            part.Target.IsBelow(above.Target) && above.Held.Places(both).Count > 1 && InOnePlaceOnly(above) == false
        );
    }

    bool? InOnePlaceOnly(Checked known) =>
        known.InOnePlaceOnly ??= FeatureInstances.InOnePlaceOnly(
            engine,
            owner,
            known.Held.Key,
            known.Held.Values.First()
        );

    string Text(VariantClash clash, bool inOnePlaceOnly) =>
        Text(
            catalogue,
            clash,
            "different changes for them" + (inOnePlaceOnly ? " and can be in one place only" : " in the same place"),
            "changes",
            "apply"
        );

    internal static string Text(
        ModFeatureCatalogue catalogue,
        VariantClash clash,
        string conflict,
        string subject,
        string verb
    )
    {
        string first = catalogue.NameOf(clash.First),
            last = catalogue.NameOf(clash.Last);
        return first
            + " and "
            + last
            + " can be on together, but this object has "
            + conflict
            + ". While both are on, the "
            + subject
            + " tied to "
            + last
            + " "
            + verb
            + ", because it comes last in the list of mod features.";
    }
}
