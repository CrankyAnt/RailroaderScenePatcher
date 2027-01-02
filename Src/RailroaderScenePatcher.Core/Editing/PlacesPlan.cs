// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal abstract class PlacesPlan(PatchEngine engine, FileObjects objects)
{
    protected sealed class Stand(
        JObject? item,
        bool isOriginal,
        Func<FileObject, JObject?> partOf,
        Func<FileObject, IEnumerable<Stand>> addedAt,
        IReadOnlyList<JObject> parts
    )
    {
        internal JObject? Item => item;
        internal bool IsOriginal => isOriginal;
        internal Func<FileObject, JObject?> PartOf => partOf;
        internal Func<FileObject, IEnumerable<Stand>> AddedAt => addedAt;
        internal IReadOnlyList<JObject> Parts => parts;
    }

    protected sealed class Move(Placement from, Placement to)
    {
        internal Placement Of(Placement place) => GroupChecks.Carried(from, to, place);
    }

    protected sealed class Spot(
        Stand stand,
        ObjectStanding standing,
        Placement at,
        (IReadOnlyList<PlacedPart> Placed, bool Stay) pads
    )
    {
        internal Stand Stand => stand;
        internal ObjectStanding Standing => standing;
        internal Placement At => at;
        internal IReadOnlyList<PlacedPart> Pads => pads.Placed;
        internal bool PadsStay => pads.Stay;

        internal IEnumerable<Placement> PlacesOfPad(object? pad) =>
            Pads.Where(placed => ReferenceEquals(placed.Target, pad))
                .Select(placed => placed.InObject)
                .OfType<Placement>()
                .Select(inObject => GroupChecks.Carried(PlacedPart.Origin, at, inObject));
    }

    protected sealed class Here(TargetIdentity identity, object target, ObjectStanding standing, Placement at)
    {
        internal TargetIdentity Identity => identity;
        internal object Target => target;
        internal ObjectStanding Standing => standing;
        internal Placement At => at;
    }

    readonly List<OtherPlaces> places = new();

    protected PatchEngine Engine => engine;

    protected FileObjects Objects => objects;

    internal IReadOnlyList<OtherPlaces> Read()
    {
        foreach (var item in objects.All)
            if (item.Above == null && Includes(item))
                PlanWhole(item);
        return places;
    }

    protected abstract bool Includes(FileObject item);

    protected abstract void PlanWhole(FileObject item);

    protected Here? HereOf(FileObject item) =>
        item.Target is { } identity
        && objects.ObjectOf(item) is { } target
        && objects.StandsNow(item) is { Place: { } now } standing
            ? new Here(identity, target, standing, now)
            : null;

    protected Spot[] SpotsOf(FileObject item, Here here, IEnumerable<(Stand Stand, Move? By)> stands) =>
        stands.Select(stand => SpotOf(item, here, stand.Stand, stand.By)).OfType<Spot>().ToArray();

    protected void Add(
        FileObject item,
        Here here,
        IEnumerable<Spot> spots,
        bool hides,
        Func<Spot, IReadOnlyList<MilestoneLink>> linksOf
    )
    {
        var others = spots.Select(spot => PlaceAt(item, here.At, spot, linksOf(spot))).ToList();
        if (others.Count == 0 && !hides)
            return;
        var found = new OtherPlaces(
            item.Held.Key,
            here.Target,
            here.Identity,
            item.Look,
            others,
            hides,
            item.Held.NamesModFeatures
        );
        places.Add(item.Last = item.Last?.IsSameAs(found) == true ? item.Last : found);
    }

    protected static IReadOnlyList<Spot> OneAtEachPlace(IEnumerable<Spot> spots)
    {
        var found = new List<Spot>();
        foreach (var spot in spots)
            if (!found.Any(other => PlacementMath.SamePlacement(other.At, spot.At)))
                found.Add(spot);
        return found;
    }

    Spot? SpotOf(FileObject item, Here here, Stand stand, Move? by)
    {
        if (objects.StandingOf(item, stand.Item) is not { Place: { } place } standing)
            return null;
        var at = by != null && standing.MovesWithGroup ? by.Of(place) : place;
        try
        {
            return new Spot(stand, standing, at, PadsAt(item, here, stand, at));
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    OtherPlace PlaceAt(FileObject item, Placement now, Spot spot, IReadOnlyList<MilestoneLink> links)
    {
        var parts = new List<PlacedPart>(spot.Pads);
        AddParts(item, now, spot.At);
        return new OtherPlace(
            spot.Stand.Item == null ? Array.Empty<ModFeature>() : ObjectVariants.FeaturesOf(spot.Stand.Item),
            spot.At,
            links,
            parts,
            spot.Stand.IsOriginal
        );

        void AddParts(FileObject whole, Placement wholeNow, Placement wholeAt)
        {
            var move = new Move(wholeNow, wholeAt);
            foreach (var part in whole.Below)
            {
                if (
                    part.IsAdded
                    || part.IsPad
                    || objects.ObjectOf(part) is not { } target
                    || objects.StandsNow(part) is not { Place: { } partNow }
                    || objects.StandingOf(part, spot.Stand.PartOf(part)) is not { Place: { } place } standing
                    || spot.Stand.IsOriginal && standing.IsSeparate
                )
                    continue;
                if (!standing.Active)
                {
                    parts.Add(PlacedPart.Absent(target));
                    continue;
                }
                var at = standing.MovesWithGroup ? move.Of(place) : place;
                parts.Add(PlacedPart.From(target, (now, partNow), spot.At, at));
                AddParts(part, partNow, at);
            }
        }
    }

    (IReadOnlyList<PlacedPart> Placed, bool Stay) PadsAt(FileObject item, Here here, Stand stand, Placement at)
    {
        if (
            !ModObjects.HasCrossingPads(item.Target?.Structure)
            || ModObjects.PadScene(engine.Scene) is not { } host
            || engine.PadsOf(here.Target) is not { Count: > 0 } pads
        )
            return (Array.Empty<PlacedPart>(), true);
        var own = item.IsAdded && stand.Item != null ? PatchEngine.Parse(stand.Item).PartTrackLocations : null;
        IReadOnlyList<TrackLocation>? copied = null;
        IReadOnlyList<int> onTakenTrack = Array.Empty<int>();
        if (!item.IsAdded && !stand.IsOriginal)
            (copied, onTakenTrack) = FeatureInstances.PadTracks(engine, host, here.Target, at, stand.Parts);
        var placed = new List<PlacedPart>();
        var stay = true;
        foreach (var (pad, _, i) in pads)
        {
            var value = item.Below.Find(part => ReferenceEquals(objects.ObjectOf(part), pad)) is { } edited
                ? stand.PartOf(edited)
                : null;
            var state = value == null ? null : PatchEngine.Parse(value).State;
            var underlying = engine.Underlying(pad);
            var real = engine.Scene.Read(pad);
            var active = state?.Active ?? (copied == null ? underlying.Active != false : !onTakenTrack.Contains(i));
            stay &= active == (real.Active != false);
            if (!active)
            {
                placed.Add(PlacedPart.Absent(pad));
                continue;
            }
            var location = state?.Marker?.Location ?? copied?[i] ?? own?[i] ?? underlying.Marker?.Location;
            if (location == null || real.Marker?.Location is not { } from)
                continue;
            var part = PlacedPart.From(pad, (here.At, PoseAt(from)), at, PoseAt(location));
            stay &= part.StaysInPlace;
            placed.Add(part);
        }
        return (placed, stay);
    }

    Placement PoseAt(TrackLocation location)
    {
        var pose = engine.TrackPose(FollowAnchor.At(location));
        return new Placement(pose.Position, pose.Rotation);
    }
}

internal sealed class EveryPlacePlan(
    PatchEngine engine,
    FileObjects objects,
    string owner,
    ModFeatureCatalogue catalogue
) : PlacesPlan(engine, objects)
{
    protected override bool Includes(FileObject item) => item.NamesModFeatures;

    protected override void PlanWhole(FileObject item) =>
        Plan(
            item,
            item.Variants.Select(variant => (StandOf(variant.Value, variant.Features), (Move?)null)),
            Array.Empty<Placement>()
        );

    void Plan(FileObject item, IEnumerable<(Stand Stand, Move? By)> stands, IReadOnlyList<Placement> drawnAbove)
    {
        if (HereOf(item) is not { } here)
            return;
        var spots = OneAtEachPlace(
            SpotsOf(item, here, stands)
                .Where(spot =>
                    spot.Standing.Active
                    && !(here.Standing.Active && PlacementMath.SamePlacement(here.At, spot.At))
                    && !drawnAbove.Any(place => PlacementMath.SamePlacement(place, spot.At))
                )
        );
        Add(item, here, spots, hides: false, _ => Array.Empty<MilestoneLink>());
        foreach (var part in item.Below)
            Plan(
                part,
                StandsOfPart(part, item, here.Standing),
                spots.SelectMany(spot => spot.PlacesOfPad(Objects.ObjectOf(part))).ToArray()
            );
    }

    IEnumerable<(Stand Stand, Move? By)> StandsOfPart(FileObject part, FileObject above, ObjectStanding aboveNow)
    {
        if (aboveNow.Place is not { } now)
            yield break;
        var own = part.Variants.Select(variant => (variant.Features, Item: (JObject?)variant.Value));
        var setsAbove = above.Variants.Select(variant => variant.Features);
        if (above.Held.Shown == null)
            setsAbove = setsAbove.Append(Array.Empty<ModFeature>());
        var standsWithEachAbove = part.IsAdded || part.IsPad;
        var atAbove = standsWithEachAbove
            ? setsAbove
                .Select(set => (Features: set, Item: part.Held.Applied(catalogue.OnlyOn(set))))
                .Where(variant => variant.Item != null || part.IsPad)
            : Enumerable.Empty<(IReadOnlyList<ModFeature> Features, JObject? Item)>();
        foreach (var (features, value) in own.Concat(atAbove))
            if (
                ValueFor(above, features) is var valueAbove
                && (valueAbove != null || !above.IsAdded)
                && Objects.StandingOf(above, valueAbove) is { Active: true, Place: { } place }
                && (standsWithEachAbove || aboveNow.Active && PlacementMath.SamePlacement(now, place))
                && (!part.IsPad || PadStandsWith(features, value))
            )
                yield return (StandOf(OnTrackOf(above, valueAbove, part, value), features), new Move(now, place));

        bool PadStandsWith(IReadOnlyList<ModFeature> features, JObject? value) =>
            ApplyingPatches
                .OnForPartsOf(above.Held, catalogue.OnlyOn(features), last =>
                    Objects.StandsAtEachPlace(above, owner, last)
                )
                .Any(on => ReferenceEquals(part.Held.Applied(on), value));
    }

    JObject? OnTrackOf(FileObject crossing, JObject? valueOfCrossing, FileObject pad, JObject? value)
    {
        if (
            !pad.IsPad
            || pad.Target is not { } target
            || valueOfCrossing?[ModObjects.PartTrackLocationsMember] is not JArray tracks
            || value?["relationships"]?["trackMarker"] != null
            || Objects.ObjectOf(crossing) is not { } standing
        )
            return value;
        foreach (var (own, _, index) in Engine.PadsOf(standing))
            if (ReferenceEquals(own, Objects.ObjectOf(pad)))
            {
                var bound = (JObject?)value?.DeepClone()
                    ?? new JObject { ["target"] = target.ToJson(), ["dependsOn"] = new JArray() };
                if (bound["relationships"] is not JObject relationships)
                    bound["relationships"] = relationships = new JObject();
                relationships["trackMarker"] = tracks[index].DeepClone();
                return bound;
            }
        return value;
    }

    JObject? ValueFor(FileObject item, IReadOnlyList<ModFeature> features) =>
        item.Variants.FirstOrDefault(variant => ModFeature.SameSet(variant.Features, features)).Value
        ?? item.Held.Applied(catalogue.OnlyOn(features));

    Stand StandOf(JObject? item, IReadOnlyList<ModFeature> features)
    {
        var on = catalogue.OnlyOn(features);
        return new Stand(
            item,
            true,
            part => part.Held.Applied(on),
            _ => Enumerable.Empty<Stand>(),
            Array.Empty<JObject>()
        );
    }
}

internal sealed class ViewPlan : PlacesPlan
{
    readonly ViewedFeatures view;
    readonly Dictionary<string, JObject> applied = new(StringComparer.Ordinal);
    readonly Dictionary<string, IReadOnlyList<PlacedVariant>> instances = new(StringComparer.Ordinal);

    internal ViewPlan(PatchEngine engine, FileObjects objects, ScenePatchFile file, string owner, ViewedFeatures view)
        : base(engine, objects)
    {
        this.view = view;
        var patches = ApplyingPatches.With(file, view.On);
        foreach (var property in patches.Modifications.Properties())
            if (property.Value is JObject item)
                applied[property.Name] = item;
        patches.Settle(
            several =>
            {
                if (!applied.TryGetValue(several.Key, out var item) || objects.Of(several.Key) is not { } found)
                    return true;
                if (!objects.StandsAtEachPlace(found, owner, item))
                    return false;
                instances[several.Key] = several.Others;
                return true;
            },
            (key, item) => applied[key] = item
        );
    }

    protected override bool Includes(FileObject item) => item.NamesModFeatures || Differs(item);

    bool Differs(FileObject item) => !ReferenceEquals(AppliedTo(item), item.Held.Shown) || item.Below.Any(Differs);

    JObject? AppliedTo(FileObject item) => applied.TryGetValue(item.Held.Key, out var value) ? value : null;

    protected override void PlanWhole(FileObject item) =>
        Plan(item, InPlace(StandsOf(item)), hiddenAbove: false, _ => Array.Empty<MilestoneLink>());

    static IEnumerable<(Stand Stand, Move? By)> InPlace(IEnumerable<Stand> stands) =>
        stands.Select(stand => (stand, (Move?)null));

    IEnumerable<Stand> StandsOf(FileObject item)
    {
        if (AppliedTo(item) is { } original || !item.IsAdded)
            yield return new Stand(AppliedTo(item), true, AppliedTo, StandsOf, Array.Empty<JObject>());
        if (instances.TryGetValue(item.Held.Key, out var others))
            foreach (var other in others)
                yield return InstanceOf(other);
    }

    static Stand InstanceOf(PlacedVariant variant) =>
        new(
            variant.Item,
            false,
            part => variant.Parts.FirstOrDefault(own => own.Key == part.Held.Key).Item,
            added => variant.Added.Where(other => other.Key == added.Held.Key).Select(InstanceOf),
            variant.Parts.Select(part => part.Item).ToArray()
        );

    void Plan(
        FileObject item,
        IEnumerable<(Stand Stand, Move? By)> stands,
        bool hiddenAbove,
        Func<Stand, IReadOnlyList<MilestoneLink>> linksAbove
    )
    {
        if (HereOf(item) is not { } here)
            return;
        var active = here.Standing.Active;
        var whole = SpotsOf(item, here, stands);
        var spots = whole.Where(spot => spot.Standing.Active).ToArray();
        var viewed = hiddenAbove || !active ? null : spots.FirstOrDefault(spot => IsAsShown(item, here, spot));
        var hides = active && viewed == null && (!hiddenAbove || item.IsAdded);
        var covered = viewed != null && !view.IsKeptOffByGame(here.Target) ? viewed : null;
        Add(
            item,
            here,
            OneAtEachPlace(spots.Where(spot => covered == null || !PlacementMath.SamePlacement(here.At, spot.At))),
            hides,
            LinksOf
        );
        var links = whole.FirstOrDefault(spot => spot.Stand.IsOriginal) is { } original
            ? LinksOf(original)
            : Array.Empty<MilestoneLink>();
        foreach (var part in item.Below)
            if (part.IsAdded)
            {
                var added = spots
                    .SelectMany(spot => spot.Stand.AddedAt(part).Select(stand => (Stand: stand, Above: spot)))
                    .ToArray();
                Plan(
                    part,
                    added.Select(one => (one.Stand, (Move?)new Move(here.At, one.Above.At))),
                    hiddenAbove || hides,
                    stand => LinksOf(added.First(one => ReferenceEquals(one.Stand, stand)).Above)
                );
            }
            else
                PlanPart(part, here.At, whole, covered, links);

        IReadOnlyList<MilestoneLink> LinksOf(Spot spot) =>
            Linked(
                spot.Standing.IsSeparate ? Array.Empty<MilestoneLink>() : linksAbove(spot.Stand),
                spot.Standing.Link
            );
    }

    void PlanPart(FileObject part, Placement now, Spot[] spots, Spot? covered, IReadOnlyList<MilestoneLink> links)
    {
        var separate = !part.IsPad && Objects.StandsNow(part) is { IsSeparate: true };
        if (covered?.Stand.IsOriginal == true || covered == null && separate)
        {
            Plan(part, InPlace(StandsOf(part)), hiddenAbove: false, _ => links);
            return;
        }
        if (covered != null && part.IsPad)
            return;
        var stands = spots
            .Where(spot => spot.Stand.IsOriginal)
            .SelectMany(spot =>
                StandsOf(part).Where(stand => !stand.IsOriginal).Select(stand => (stand, (Move?)new Move(now, spot.At)))
            );
        if (covered != null)
            stands = stands.Prepend((StandAt(covered.Stand, part), null));
        Plan(part, stands, covered == null, _ => links);
    }

    static IReadOnlyList<MilestoneLink> Linked(IReadOnlyList<MilestoneLink> above, MilestoneLink? own) =>
        own == null ? above : above.Append(own).ToArray();

    static Stand StandAt(Stand whole, FileObject part) =>
        new(whole.PartOf(part), true, whole.PartOf, _ => Enumerable.Empty<Stand>(), Array.Empty<JObject>());

    static bool IsAsShown(FileObject item, Here here, Spot spot) =>
        PlacementMath.SamePlacement(here.At, spot.At)
        && MilestoneLink.Same(here.Standing.Link, spot.Standing.Link)
        && (spot.PadsStay || spot.Stand.IsOriginal && !item.IsAdded);
}
