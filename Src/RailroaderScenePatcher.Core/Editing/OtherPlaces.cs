// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal sealed class PlacedPart(object target, Placement? shift, Placement? inObject)
{
    internal object Target => target;
    internal Placement? Shift => shift;
    internal Placement? InObject => inObject;
    internal bool StaysInPlace => Shift != null && PlacementMath.SamePlacement(Shift, Origin);
    internal static readonly Placement Origin = new(new double[3], new double[] { 0, 0, 0, 1 });

    internal static PlacedPart Absent(object target) => new(target, null, null);

    internal static PlacedPart From(
        object target,
        (Placement Object, Placement Part) now,
        Placement at,
        Placement partAt
    )
    {
        var inObject = GroupChecks.Carried(at, Origin, partAt);
        return new PlacedPart(
            target,
            GroupChecks.Carried(GroupChecks.Carried(now.Object, Origin, now.Part), inObject, Origin),
            inObject
        );
    }

    internal bool IsSameAs(PlacedPart other) =>
        ReferenceEquals(Target, other.Target)
        && (InObject == null ? other.InObject == null : PlacementMath.SamePlacement(InObject, other.InObject));
}

internal sealed class OtherPlace(
    IReadOnlyList<ModFeature> features,
    Placement at,
    IReadOnlyList<MilestoneLink> links,
    IReadOnlyList<PlacedPart> parts,
    bool leavesSeparateParts
)
{
    internal IReadOnlyList<ModFeature> Features => features;
    internal Placement At => at;
    internal IReadOnlyList<MilestoneLink> Links => links;
    internal IReadOnlyList<PlacedPart> Parts => parts;
    internal bool LeavesSeparateParts => leavesSeparateParts;

    internal bool LooksLike(OtherPlace other) =>
        LeavesSeparateParts == other.LeavesSeparateParts
        && Parts.Count == other.Parts.Count
        && Parts.Zip(other.Parts, (mine, theirs) => mine.IsSameAs(theirs)).All(same => same);

    internal bool IsSameAs(OtherPlace other) =>
        ModFeature.SameSet(Features, other.Features)
        && PlacementMath.SamePlacement(At, other.At)
        && Links.Count == other.Links.Count
        && Links.Zip(other.Links, MilestoneLink.Same).All(same => same)
        && LooksLike(other);
}

internal sealed class OtherPlaces(
    string key,
    object target,
    TargetIdentity identity,
    int look,
    IReadOnlyList<OtherPlace> places,
    bool hidesObject,
    bool isTied
)
{
    internal string Key => key;
    internal object Target => target;
    internal TargetIdentity Identity => identity;
    internal int Look => look;
    internal IReadOnlyList<OtherPlace> Places => places;
    internal bool HidesObject => hidesObject;
    internal bool IsTied => isTied;

    internal bool IsSameAs(OtherPlaces other) =>
        ReferenceEquals(Target, other.Target)
        && Look == other.Look
        && HidesObject == other.HidesObject
        && IsTied == other.IsTied
        && Places.Count == other.Places.Count
        && Places.Zip(other.Places, (mine, theirs) => mine.IsSameAs(theirs)).All(same => same);
}

internal sealed class ViewedFeatures(ModFeaturesOn on, Func<object, bool> isKeptOffByGame)
{
    internal ModFeaturesOn On => on;

    internal bool IsKeptOffByGame(object target) => isKeptOffByGame(target);
}

internal sealed class OtherPlacesReader(PatchEngine engine, string owner)
{
    readonly FileObjects objects = new(engine);
    (ViewedFeatures? View, ModFeatureCatalogue Catalogue)? read;
    IReadOnlyList<OtherPlaces> current = Array.Empty<OtherPlaces>();

    internal IReadOnlyList<OtherPlaces> Read(
        ScenePatchFile file,
        string? surroundings,
        ViewedFeatures? view,
        ModFeatureCatalogue catalogue
    )
    {
        if (objects.IsCurrent(file, surroundings) && read == (view, catalogue))
            return current;
        objects.Read(file, surroundings);
        read = (view, catalogue);
        PlacesPlan plan =
            view == null
                ? new EveryPlacePlan(engine, objects, owner, catalogue)
                : new ViewPlan(engine, objects, file, owner, view);
        var places = plan.Read();
        return current =
            places.Count == current.Count && places.Zip(current, ReferenceEquals).All(same => same) ? current : places;
    }
}
