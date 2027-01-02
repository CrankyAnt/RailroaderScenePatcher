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

internal sealed class FileObject(ObjectVariants held, TargetIdentity? target, int look)
{
    internal readonly ObjectVariants Held = held;
    internal readonly TargetIdentity? Target = target;
    internal readonly bool IsAdded = held.Values.Any(item => item[ModObjects.SourceMember] != null);
    internal readonly Dictionary<JObject, ObjectStanding?> Standings = new();
    internal readonly List<FileObject> Below = new();
    internal FileObject? Above;
    internal int Look = look;
    internal object? Resolved;
    internal PlacesInPlay InPlay = PlacesInPlay.Unknown;
    internal OtherPlaces? Last;

    internal bool IsStill(ObjectVariants now) =>
        ReferenceEquals(Held, now)
        || !Held.NamesModFeatures && !now.NamesModFeatures && ReferenceEquals(Held.Shown, now.Shown);

    internal bool NamesModFeatures => Held.NamesModFeatures || Below.Any(part => part.NamesModFeatures);

    internal IEnumerable<(IReadOnlyList<ModFeature> Features, JObject Value)> Variants =>
        Held.NotShown.Concat(
            Held.Shown is { } shown
                ? new[] { (ObjectVariants.FeaturesOf(shown), shown) }
                : Array.Empty<(IReadOnlyList<ModFeature>, JObject)>()
        );

    internal bool IsPad => Target?.Structure == CrossingPadScene.Structure;
}

internal sealed class FileObjects(PatchEngine engine)
{
    static readonly JObject Unchanged = new();

    Dictionary<string, FileObject> known = new(StringComparer.Ordinal);
    (ScenePatchFile File, int Version)? fileRead;
    string? surroundingsRead;

    internal IReadOnlyCollection<FileObject> All => known.Values;

    internal FileObject? Of(string key) => known.TryGetValue(key, out var item) ? item : null;

    internal bool IsCurrent(ScenePatchFile file, string? surroundings) =>
        IsRead(file) && surroundingsRead == surroundings;

    bool IsRead(ScenePatchFile file) =>
        fileRead is var (read, version) && ReferenceEquals(read, file) && version == file.Version;

    internal void Read(ScenePatchFile file, string? surroundings)
    {
        if (IsCurrent(file, surroundings))
            return;
        if (!IsRead(file))
            ReadObjects(file);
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
    }

    void ReadObjects(ScenePatchFile file)
    {
        var before = known;
        var changed = new List<FileObject>();
        known = new Dictionary<string, FileObject>(StringComparer.Ordinal);
        foreach (var held in file.Objects)
        {
            before.TryGetValue(held.Key, out var last);
            if (last?.IsStill(held) == true)
                known.Add(held.Key, last);
            else
            {
                var renewed = new FileObject(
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

    static IEnumerable<FileObject> AllAbove(FileObject item)
    {
        for (var above = item.Above; above != null; above = above.Above)
            yield return above;
    }

    static void ResolveAgain(FileObject item)
    {
        item.Resolved = null;
        foreach (var part in item.Below)
            ResolveAgain(part);
    }

    void ReadParts()
    {
        var byPlace = new Dictionary<(string, string), List<FileObject>>();
        foreach (var item in known.Values)
        {
            item.Above = null;
            item.Below.Clear();
            if (item.Target is not { } target)
                continue;
            if (!byPlace.TryGetValue(target.Place, out var there))
                byPlace.Add(target.Place, there = new List<FileObject>());
            there.Add(item);
        }
        foreach (var item in known.Values)
        {
            item.Above = item.IsAdded
                ? item
                    .Held.Values.Select(AddedToCrossing.CrossingOf)
                    .OfType<TargetIdentity>()
                    .SelectMany(There)
                    .FirstOrDefault(crossing => ApplyingPatches.IsAddedTo(item.Held, crossing.Target))
                : WholeOf(item.Target);
            item.Above?.Below.Add(item);
        }

        IEnumerable<FileObject> There(TargetIdentity target) =>
            byPlace.TryGetValue(target.Place, out var there) ? there : Enumerable.Empty<FileObject>();

        FileObject? WholeOf(TargetIdentity? part)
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

    internal object? ObjectOf(FileObject item) =>
        item.Resolved ??= item.Target is { } target ? engine.ResolveOrNull(target) : null;

    internal ObjectStanding? StandingOf(FileObject item, JObject? value)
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

    internal bool StandsAtEachPlace(FileObject item, string owner, JObject value)
    {
        if (item.InPlay == PlacesInPlay.Unknown)
            item.InPlay = FeatureInstances.PlacesOf(engine, owner, item.Held.Key, value);
        return item.InPlay == PlacesInPlay.Several;
    }

    internal ObjectStanding? StandsNow(FileObject item) => StandingOf(item, item.Held.Shown) ?? StandingOf(item, null);
}
