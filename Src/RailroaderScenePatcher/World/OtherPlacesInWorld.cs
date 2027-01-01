// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using UnityEngine;

namespace RailroaderScenePatcher.World;

internal sealed class OtherPlacesInWorld(Func<IReadOnlyList<ModFeature>, string> nameOf)
{
    sealed class Drawn
    {
        internal readonly PlacingGhost Ghost = new(lasting: true);
        internal bool Placed;
    }

    sealed class DrawnObject(OtherPlaces shown)
    {
        internal OtherPlaces Shown = shown;
        internal readonly List<Drawn> Places = new();
    }

    readonly Dictionary<string, DrawnObject> objects = new(StringComparer.Ordinal);
    IReadOnlyList<OtherPlaces>? shown;
    Vector3 origin;
    bool waiting;
    (IReadOnlyList<SceneObservation>? Entries, SpatialCandidate[] Candidates)? offered;

    internal void Show(IReadOnlyList<OtherPlaces> places)
    {
        if (ReferenceEquals(places, shown))
            return;
        shown = places;
        offered = null;
        waiting = true;
        var kept = new HashSet<string>(places.Select(item => item.Key), StringComparer.Ordinal);
        foreach (var gone in objects.Keys.Where(key => !kept.Contains(key)).ToArray())
        {
            Keep(objects[gone], 0);
            objects.Remove(gone);
        }
        foreach (var item in places)
        {
            if (!objects.TryGetValue(item.Key, out var drawn))
                objects.Add(item.Key, drawn = new DrawnObject(item));
            if (ReferenceEquals(drawn.Shown, item) && drawn.Places.Count != 0)
                continue;
            if (drawn.Shown.Look != item.Look)
                Keep(drawn, 0);
            drawn.Shown = item;
            Keep(drawn, item.Places.Count);
            while (drawn.Places.Count < item.Places.Count)
                drawn.Places.Add(new Drawn());
            foreach (var place in drawn.Places)
                place.Placed = false;
        }
    }

    static void Keep(DrawnObject item, int count)
    {
        foreach (var drawn in item.Places.Skip(count))
            drawn.Ghost.Clear();
        if (item.Places.Count > count)
            item.Places.RemoveRange(count, item.Places.Count - count);
    }

    internal void Clear()
    {
        foreach (var item in objects.Values)
            Keep(item, 0);
        objects.Clear();
        shown = null;
        offered = null;
        waiting = false;
    }

    internal void Tick()
    {
        if (objects.Count == 0)
            return;
        var now = SceneCoordinates.Offset();
        if (now != origin)
        {
            origin = now;
            waiting = true;
            foreach (var drawn in objects.Values.SelectMany(item => item.Places))
                drawn.Placed = false;
        }
        if (!waiting)
            return;
        var built = false;
        foreach (var item in objects.Values)
            for (var i = 0; i < item.Places.Count; i++)
            {
                var drawn = item.Places[i];
                if (drawn.Placed)
                    continue;
                var from = item.Shown.Target as GameObject;
                if (from != null && !drawn.Ghost.Shows(from))
                {
                    if (built)
                        continue;
                    built = true;
                }
                Place(drawn, from, item.Shown.Places[i].At);
            }
        if (objects.Values.Any(item => item.Places.Any(drawn => !drawn.Placed)))
            return;
        waiting = false;
        offered = null;
    }

    static void Place(Drawn drawn, GameObject? from, Placement at)
    {
        drawn.Placed = true;
        if (from == null)
        {
            drawn.Ghost.Clear();
            return;
        }
        try
        {
            drawn.Ghost.Show(
                from,
                at.Position,
                new Quaternion(
                    (float)at.Rotation[0],
                    (float)at.Rotation[1],
                    (float)at.Rotation[2],
                    (float)at.Rotation[3]
                )
            );
        }
        catch (Exception e)
        {
            drawn.Ghost.Clear();
            PatcherLog.Debug(
                "The patcher can't show "
                    + from.name
                    + " at the place of another mod feature: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
    }

    internal SpatialCandidate[] Candidates(IReadOnlyList<SceneObservation>? entries)
    {
        if (offered is { } kept && ReferenceEquals(kept.Entries, entries))
            return kept.Candidates;
        var candidates = new List<SpatialCandidate>();
        if (entries != null && objects.Count != 0)
        {
            var byHandle = entries.ToLookup(entry => entry.Handle);
            foreach (var item in objects.Values)
                if (
                    byHandle[item.Shown.Target]
                        .FirstOrDefault(entry => TargetIdentity.SameObject(entry.Identity, item.Shown.Identity)) is
                    { } entry
                )
                    for (var i = 0; i < item.Places.Count; i++)
                    {
                        var root = item.Places[i].Ghost.Root;
                        if (root != null)
                            candidates.Add(CandidateOf(entry, root, item.Shown.Places[i]));
                    }
        }
        offered = (entries, candidates.ToArray());
        return offered.Value.Candidates;
    }

    SpatialCandidate CandidateOf(SceneObservation entry, GameObject root, OtherPlace place)
    {
        var own = SpatialSelectionScene.Observe(entry).Choice;
        var label = SelectionOffers.ChoiceLabel(own, null, length: null, observation: entry);
        var at = place.At.Position;
        return new SpatialCandidate(
            new SelectionCandidate(
                root,
                own.Identity.AtOtherPlace(place.Features),
                label + (place.Features.Count == 0 ? ", " : ", tied to ") + nameOf(place.Features)
            ),
            new[] { new Vector3((float)at[0], (float)at[1], (float)at[2]) },
            "",
            entry
        );
    }
}
