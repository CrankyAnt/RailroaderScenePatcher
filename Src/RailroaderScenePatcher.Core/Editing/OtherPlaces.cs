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
    MilestoneLink? link,
    IReadOnlyList<PlacedPart> parts,
    bool leavesSeparateParts
)
{
    internal IReadOnlyList<ModFeature> Features => features;
    internal Placement At => at;
    internal MilestoneLink? Link => link;
    internal IReadOnlyList<PlacedPart> Parts => parts;
    internal bool LeavesSeparateParts => leavesSeparateParts;

    internal bool LooksLike(OtherPlace other) =>
        LeavesSeparateParts == other.LeavesSeparateParts
        && Parts.Count == other.Parts.Count
        && Parts.Zip(other.Parts, (mine, theirs) => mine.IsSameAs(theirs)).All(same => same);

    internal bool IsSameAs(OtherPlace other) =>
        Features.SequenceEqual(other.Features)
        && PlacementMath.SamePlacement(At, other.At)
        && MilestoneLink.Same(Link, other.Link)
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

internal sealed class OtherPlacesReader(PatchEngine engine, string owner)
{
    sealed class Known(ObjectVariants held, TargetIdentity? target, int look)
    {
        internal readonly ObjectVariants Held = held;
        internal readonly TargetIdentity? Target = target;
        internal readonly bool IsAdded = held.Values.Any(item => item[ModObjects.SourceMember] != null);
        internal readonly Dictionary<JObject, ObjectStanding?> Standings = new();
        internal readonly List<Known> Below = new();
        internal Known? Above;
        internal int Look = look;
        internal object? Resolved;
        internal PlacesInPlay InPlay = PlacesInPlay.Unknown;
        internal OtherPlaces? Last;

        internal bool IsStill(ObjectVariants now) =>
            ReferenceEquals(Held, now)
            || !Held.NamesModFeatures && !now.NamesModFeatures && ReferenceEquals(Held.Shown, now.Shown);

        internal bool NamesModFeatures => Held.NamesModFeatures || Below.Any(part => part.NamesModFeatures);

        internal bool IsPad => Target?.Structure == CrossingPadScene.Structure;
    }

    sealed class Stand(
        JObject? item,
        bool isOriginal,
        Func<Known, JObject?> partOf,
        Func<Known, IEnumerable<Stand>> addedAt,
        IReadOnlyList<JObject> parts
    )
    {
        internal JObject? Item => item;
        internal bool IsOriginal => isOriginal;
        internal Func<Known, JObject?> PartOf => partOf;
        internal Func<Known, IEnumerable<Stand>> AddedAt => addedAt;
        internal IReadOnlyList<JObject> Parts => parts;
    }

    sealed class Move(Placement from, Placement to)
    {
        internal Placement Of(Placement place) => GroupChecks.Carried(from, to, place);
    }

    sealed class Spot(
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
    }

    static readonly JObject Unchanged = new();

    Dictionary<string, Known> known = new(StringComparer.Ordinal);
    (ScenePatchFile File, int Version)? fileRead;
    string? surroundingsRead;
    ModFeaturesOn? view;
    Dictionary<string, JObject> applied = new(StringComparer.Ordinal);
    Dictionary<string, IReadOnlyList<PlacedVariant>> instances = new(StringComparer.Ordinal);
    IReadOnlyList<OtherPlaces> current = Array.Empty<OtherPlaces>();

    internal IReadOnlyList<OtherPlaces> Read(ScenePatchFile file, string? surroundings, ModFeaturesOn? on)
    {
        var sameFile =
            fileRead is var (lastFile, lastVersion) && ReferenceEquals(lastFile, file) && lastVersion == file.Version;
        var sameSurroundings = sameFile && surroundingsRead == surroundings;
        if (sameSurroundings && ReferenceEquals(view, on))
            return current;
        if (!sameFile)
            ReadObjects(file);
        if (!sameSurroundings)
            foreach (var item in known.Values)
            foreach (
                var old in item
                    .Standings.Where(pair => pair.Value?.DependsOnSurroundings != false)
                    .Select(pair => pair.Key)
                    .ToArray()
            )
                item.Standings.Remove(old);
        fileRead = (file, file.Version);
        surroundingsRead = surroundings;
        view = on;
        ReadApplying(file);
        var places = new List<OtherPlaces>();
        foreach (var item in known.Values)
            if (item.Above == null && (item.NamesModFeatures || DiffersInView(item)))
                Plan(
                    item,
                    view == null
                        ? StandsOfVariants(item, null, null)
                        : StandsInView(item).Select(stand => (stand, (Move?)null)),
                    false,
                    places
                );
        return current =
            places.Count == current.Count && places.Zip(current, ReferenceEquals).All(same => same) ? current : places;
    }

    void ReadObjects(ScenePatchFile file)
    {
        var before = known;
        var changed = new List<Known>();
        known = new Dictionary<string, Known>(StringComparer.Ordinal);
        foreach (var held in file.Objects)
        {
            before.TryGetValue(held.Key, out var last);
            if (last?.IsStill(held) == true)
                known.Add(held.Key, last);
            else
            {
                var renewed = new Known(
                    held,
                    held.Target,
                    last == null ? 0
                        : last.Held.SameVariants(held) ? last.Look
                        : last.Look + 1
                )
                {
                    Last = last?.Last,
                };
                known.Add(held.Key, renewed);
                if (!ReferenceEquals(last?.Held.Shown, held.Shown))
                    changed.Add(renewed);
            }
        }
        var above = before
            .Values.Where(item => !known.ContainsKey(item.Held.Key))
            .SelectMany(item => AllAbove(item))
            .Select(item => item.Held.Key)
            .ToArray();
        ReadParts();
        if (before.Count == 0)
            return;
        foreach (var item in changed)
            ResolveAgain(item);
        foreach (
            var item in changed
                .SelectMany(AllAbove)
                .Concat(above.Where(known.ContainsKey).Select(key => known[key]))
                .Distinct()
        )
            item.Look++;
    }

    static IEnumerable<Known> AllAbove(Known item)
    {
        for (var above = item.Above; above != null; above = above.Above)
            yield return above;
    }

    static void ResolveAgain(Known item)
    {
        item.Resolved = null;
        foreach (var part in item.Below)
            ResolveAgain(part);
    }

    void ReadParts()
    {
        var byPlace = new Dictionary<(string, string), List<Known>>();
        foreach (var item in known.Values)
        {
            item.Above = null;
            item.Below.Clear();
            if (item.Target is not { } target)
                continue;
            if (!byPlace.TryGetValue(target.Place, out var there))
                byPlace.Add(target.Place, there = new List<Known>());
            there.Add(item);
        }
        foreach (var item in known.Values)
        {
            item.Above = item.IsAdded
                ? item
                    .Held.Values.Select(ControllerOf)
                    .OfType<TargetIdentity>()
                    .SelectMany(There)
                    .FirstOrDefault(crossing => ApplyingPatches.IsMastAt(item.Held, crossing.Target))
                : WholeOf(item.Target);
            item.Above?.Below.Add(item);
        }

        IEnumerable<Known> There(TargetIdentity target) =>
            byPlace.TryGetValue(target.Place, out var there) ? there : Enumerable.Empty<Known>();

        Known? WholeOf(TargetIdentity? part)
        {
            for (var path = part?.Path; path != null && part != null; path = ModObjects.ParentOf(path))
                if (
                    There(part.At(path))
                        .FirstOrDefault(above => above.Target is { } whole && ApplyingPatches.IsPart(part, whole)) is
                    { } above
                )
                    return above;
            return null;
        }
    }

    static TargetIdentity? ControllerOf(JObject item) =>
        PatchEngine.TryParseTarget(item[ModObjects.DestinationControllerMember] as JObject);

    void ReadApplying(ScenePatchFile file)
    {
        applied.Clear();
        instances.Clear();
        if (view == null)
            return;
        var patches = ApplyingPatches.With(file, view);
        foreach (var property in patches.Modifications.Properties())
            if (property.Value is JObject item)
                applied[property.Name] = item;
        patches.Settle(
            several =>
            {
                if (!applied.TryGetValue(several.Key, out var item) || !known.TryGetValue(several.Key, out var found))
                    return true;
                if (found.InPlay == PlacesInPlay.Unknown)
                    found.InPlay = FeatureInstances.PlacesOf(engine, owner, several.Key, item);
                if (found.InPlay != PlacesInPlay.Several)
                    return false;
                instances[several.Key] = several.Others;
                return true;
            },
            (key, item) => applied[key] = item
        );
    }

    JObject? AppliedTo(Known item) => applied.TryGetValue(item.Held.Key, out var value) ? value : null;

    bool DiffersInView(Known item) =>
        view != null && (!ReferenceEquals(AppliedTo(item), item.Held.Shown) || item.Below.Any(DiffersInView));

    IEnumerable<Stand> StandsInView(Known item)
    {
        if (AppliedTo(item) is { } original || !item.IsAdded)
            yield return new Stand(AppliedTo(item), true, AppliedTo, StandsInView, Array.Empty<JObject>());
        if (instances.TryGetValue(item.Held.Key, out var others))
            foreach (var other in others)
                yield return InstanceOf(other);
    }

    static Stand InstanceOf(PlacedVariant variant) =>
        new(
            variant.Item,
            false,
            part => variant.Parts.FirstOrDefault(own => own.Key == part.Held.Key).Item,
            added => variant.Masts.Where(mast => mast.Key == added.Held.Key).Select(InstanceOf),
            variant.Parts.Select(part => part.Item).ToArray()
        );

    static Stand StandOf(JObject? item, IReadOnlyList<ModFeature> features)
    {
        var on = ModFeaturesOn.Of(features);
        return new Stand(
            item,
            true,
            part => part.Held.Applied(on),
            _ => Enumerable.Empty<Stand>(),
            Array.Empty<JObject>()
        );
    }

    IEnumerable<(Stand Stand, Move? By)> StandsOfVariants(Known item, Known? above, ObjectStanding? aboveNow)
    {
        var own = VariantsOf(item).Select(variant => (variant.Features, Item: (JObject?)variant.Value));
        if (above == null)
        {
            foreach (var (features, value) in own)
                yield return (StandOf(value, features), null);
            yield break;
        }
        if (aboveNow?.Place is not { } now)
            yield break;
        var atAbove = item.IsAdded
            ? VariantsOf(above)
                .Select(variant => (variant.Features, Item: item.Held.Applied(ModFeaturesOn.Of(variant.Features))))
                .Where(variant => variant.Item != null)
            : Enumerable.Empty<(IReadOnlyList<ModFeature> Features, JObject? Item)>();
        foreach (var (features, value) in own.Concat(atAbove))
            if (
                ValueFor(above, features) is var valueAbove
                && (valueAbove != null || !above.IsAdded)
                && StandingOf(above, valueAbove) is { Active: true, Place: { } place }
                && (item.IsAdded || aboveNow.Active && PlacementMath.SamePlacement(now, place))
            )
                yield return (StandOf(value, features), new Move(now, place));
    }

    static IEnumerable<(IReadOnlyList<ModFeature> Features, JObject Value)> VariantsOf(Known item) =>
        item.Held.NotShown.Concat(
            item.Held.Shown is { } shown
                ? new[] { (ObjectVariants.FeaturesOf(shown), shown) }
                : Array.Empty<(IReadOnlyList<ModFeature>, JObject)>()
        );

    static JObject? ValueFor(Known item, IReadOnlyList<ModFeature> features) =>
        VariantsOf(item).FirstOrDefault(variant => variant.Features.SequenceEqual(features)).Value
        ?? item.Held.Applied(ModFeaturesOn.Of(features));

    object? ObjectOf(Known item) => item.Resolved ??= item.Target is { } target ? engine.ResolveOrNull(target) : null;

    ObjectStanding? StandingOf(Known item, JObject? value)
    {
        if (ObjectOf(item) is not { } target)
            return null;
        if (item.Standings.TryGetValue(value ?? Unchanged, out var standing))
            return standing;
        try
        {
            standing = engine.StandingWith(value, target);
        }
        catch (InvalidOperationException)
        {
            standing = null;
        }
        if (value == null || ReferenceEquals(value, item.Held.Shown) || item.Held.Values.Contains(value))
            item.Standings[value ?? Unchanged] = standing;
        return standing;
    }

    ObjectStanding? StandsNow(Known item) => StandingOf(item, item.Held.Shown) ?? StandingOf(item, null);

    void Plan(Known item, IEnumerable<(Stand Stand, Move? By)> stands, bool hiddenAbove, List<OtherPlaces> places)
    {
        if (
            item.Target is not { } identity
            || ObjectOf(item) is not { } target
            || StandsNow(item) is not { Place: { } now } real
        )
            return;
        var whole = stands.Select(stand => SpotOf(item, target, now, stand.Stand, stand.By)).OfType<Spot>().ToArray();
        var spots = whole.Where(spot => spot.Standing.Active).ToArray();
        var covered = hiddenAbove || !real.Active ? null : spots.FirstOrDefault(spot => Covers(item, real, now, spot));
        var hides = view != null && real.Active && covered == null && (!hiddenAbove || item.IsAdded);
        var standsHere = covered != null || view == null && real.Active;
        var others = new List<OtherPlace>();
        foreach (var spot in spots)
            if (
                !(standsHere && PlacementMath.SamePlacement(now, spot.At))
                && !others.Any(other => PlacementMath.SamePlacement(other.At, spot.At))
            )
                others.Add(PlaceAt(item, now, spot));
        if (others.Count != 0 || hides)
        {
            var found = new OtherPlaces(
                item.Held.Key,
                target,
                identity,
                item.Look,
                others,
                hides,
                item.Held.NamesModFeatures
            );
            places.Add(item.Last = item.Last?.IsSameAs(found) == true ? item.Last : found);
        }
        foreach (var part in item.Below)
            if (part.IsAdded)
                Plan(
                    part,
                    view == null
                        ? StandsOfVariants(part, item, real)
                        : spots.SelectMany(spot =>
                            spot.Stand.AddedAt(part).Select(stand => (stand, (Move?)new Move(now, spot.At)))
                        ),
                    hiddenAbove || hides,
                    places
                );
            else if (view == null)
                Plan(part, StandsOfVariants(part, item, real), false, places);
            else
                PlanPart(part, now, whole, covered, places);
    }

    void PlanPart(Known part, Placement now, Spot[] spots, Spot? covered, List<OtherPlaces> places)
    {
        var separate = !part.IsPad && StandsNow(part) is { IsSeparate: true };
        if (covered?.Stand.IsOriginal == true || covered == null && separate)
        {
            Plan(part, StandsInView(part).Select(stand => (stand, (Move?)null)), false, places);
            return;
        }
        if (covered != null && part.IsPad)
            return;
        var stands = spots
            .Where(spot => spot.Stand.IsOriginal)
            .SelectMany(spot =>
                StandsInView(part)
                    .Where(stand => !stand.IsOriginal)
                    .Select(stand => (stand, (Move?)new Move(now, spot.At)))
            );
        if (covered != null)
            stands = stands.Prepend((StandAt(covered.Stand, part), null));
        Plan(part, stands, covered == null, places);
    }

    static Stand StandAt(Stand whole, Known part) =>
        new(whole.PartOf(part), true, whole.PartOf, _ => Enumerable.Empty<Stand>(), Array.Empty<JObject>());

    bool Covers(Known item, ObjectStanding real, Placement now, Spot spot) =>
        PlacementMath.SamePlacement(now, spot.At)
        && (view == null || MilestoneLink.Same(real.Link, spot.Standing.Link))
        && (spot.PadsStay || spot.Stand.IsOriginal && !item.IsAdded);

    Spot? SpotOf(Known item, object target, Placement now, Stand stand, Move? by)
    {
        if (StandingOf(item, stand.Item) is not { Place: { } place } standing)
            return null;
        var at = by != null && standing.MovesWithGroup ? by.Of(place) : place;
        try
        {
            return new Spot(stand, standing, at, PadsAt(item, target, now, stand, at));
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    OtherPlace PlaceAt(Known item, Placement now, Spot spot)
    {
        var parts = new List<PlacedPart>(spot.Pads);
        AddParts(item, now, spot.At);
        return new OtherPlace(
            spot.Stand.Item == null ? Array.Empty<ModFeature>() : ObjectVariants.FeaturesOf(spot.Stand.Item),
            spot.At,
            view == null ? null : spot.Standing.Link,
            parts,
            spot.Stand.IsOriginal
        );

        void AddParts(Known whole, Placement wholeNow, Placement wholeAt)
        {
            var move = new Move(wholeNow, wholeAt);
            foreach (var part in whole.Below)
            {
                if (
                    part.IsAdded
                    || part.IsPad
                    || ObjectOf(part) is not { } target
                    || StandsNow(part) is not { Place: { } partNow }
                    || StandingOf(part, spot.Stand.PartOf(part)) is not { Place: { } place } standing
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

    (IReadOnlyList<PlacedPart> Placed, bool Stay) PadsAt(
        Known item,
        object crossing,
        Placement now,
        Stand stand,
        Placement at
    )
    {
        if (
            !ModObjects.HasCrossingPads(item.Target?.Structure)
            || ModObjects.PadScene(engine.Scene) is not { } host
            || engine.PadsOf(crossing) is not { Count: > 0 } pads
        )
            return (Array.Empty<PlacedPart>(), true);
        var own = item.IsAdded && stand.Item != null ? PatchEngine.Parse(stand.Item).PartTrackLocations : null;
        IReadOnlyList<TrackLocation>? copied = null;
        IReadOnlyList<int> onTakenTrack = Array.Empty<int>();
        if (!item.IsAdded && !stand.IsOriginal)
            (copied, onTakenTrack) = FeatureInstances.PadTracks(engine, host, crossing, at, stand.Parts);
        var placed = new List<PlacedPart>();
        var stay = true;
        foreach (var (pad, _, i) in pads)
        {
            var value = item.Below.Find(part => ReferenceEquals(ObjectOf(part), pad)) is { } edited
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
            var part = PlacedPart.From(pad, (now, PoseAt(from)), at, PoseAt(location));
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
