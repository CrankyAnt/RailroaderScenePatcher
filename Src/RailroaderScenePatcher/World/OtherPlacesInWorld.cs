// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using UnityEngine;

namespace RailroaderScenePatcher.World;

internal sealed class OtherPlacesInWorld(
    Func<IReadOnlyList<ModFeature>, string> nameOf,
    Func<MilestoneLink, bool> showsNow,
    Func<GameObject, bool> isOffAtViewedMoment
)
{
    sealed class Drawn(OtherPlace model)
    {
        readonly OtherPlace model = model;
        internal readonly PlacingGhost Ghost = new(model);
        internal OtherPlace Place = model;
        internal bool Placed;

        internal bool LooksLike(OtherPlace place) => model.LooksLike(place);
    }

    sealed class DrawnObject(OtherPlaces shown)
    {
        internal OtherPlaces Shown = shown;
        internal List<Drawn> Places = new(),
            Spare = new();
    }

    const int MostSpare = 4;
    readonly Dictionary<string, DrawnObject> objects = new(StringComparer.Ordinal);
    readonly HashSet<GameObject> hiddenObjects = new();
    HiddenMembers hidden = NothingHidden();
    IReadOnlyList<OtherPlaces>? shown;
    Vector3 origin;
    bool waiting;
    ShownInWorld? offered;

    static HiddenMembers NothingHidden() =>
        new(drawingOnly: true, staying: root => ModObjectWorld.NotHeld(root, includePadMeshes: true));

    internal void Show(IReadOnlyList<OtherPlaces> places)
    {
        if (ReferenceEquals(places, shown))
            return;
        shown = places;
        offered = null;
        waiting = true;
        HideObjects(places);
        var kept = new HashSet<string>(places.Select(item => item.Key), StringComparer.Ordinal);
        foreach (var gone in objects.Where(pair => !kept.Contains(pair.Key)).ToArray())
            if (Exists(gone.Value.Shown.Target))
                Place(gone.Value, Array.Empty<OtherPlace>());
            else
            {
                Clear(gone.Value);
                objects.Remove(gone.Key);
            }
        foreach (var item in places)
        {
            if (!objects.TryGetValue(item.Key, out var drawn))
                objects.Add(item.Key, drawn = new DrawnObject(item));
            if (!ReferenceEquals(drawn.Shown.Target, item.Target) || drawn.Shown.Look != item.Look)
                Clear(drawn);
            drawn.Shown = item;
            Place(drawn, item.Places);
        }
    }

    static bool Exists(object target) => target is GameObject go && go != null;

    void HideObjects(IReadOnlyList<OtherPlaces> places)
    {
        var hiding = places.Where(item => item.HidesObject).Select(item => item.Target).OfType<GameObject>().ToArray();
        foreach (var back in hiddenObjects.Except(hiding).ToArray())
        {
            hidden.Show(back);
            hiddenObjects.Remove(back);
        }
        foreach (var go in hiding)
            if (go != null && hiddenObjects.Add(go))
                hidden.Hide(go);
    }

    static void Place(DrawnObject item, IReadOnlyList<OtherPlace> places)
    {
        var free = item.Places.Concat(item.Spare).ToList();
        var placed = new List<Drawn>();
        foreach (var place in places)
        {
            var drawn = free.Find(known => ReferenceEquals(known.Place, place))
                ?? free.Find(known => known.LooksLike(place));
            if (drawn == null)
                drawn = new Drawn(place);
            else
                free.Remove(drawn);
            if (!ReferenceEquals(drawn.Place, place) || !item.Places.Contains(drawn))
                drawn.Placed = false;
            drawn.Place = place;
            placed.Add(drawn);
        }
        foreach (var drawn in free.Skip(MostSpare))
            drawn.Ghost.Clear();
        foreach (var drawn in free)
            drawn.Ghost.Hide();
        item.Places = placed;
        item.Spare = free.Take(MostSpare).ToList();
    }

    static void Clear(DrawnObject item)
    {
        foreach (var drawn in item.Places.Concat(item.Spare))
            drawn.Ghost.Clear();
        item.Places.Clear();
        item.Spare.Clear();
    }

    internal void Clear(bool mapIsUnloading)
    {
        foreach (var item in objects.Values)
            Clear(item);
        objects.Clear();
        if (!mapIsUnloading)
            foreach (var go in hiddenObjects)
                hidden.Show(go);
        hiddenObjects.Clear();
        hidden = NothingHidden();
        shown = null;
        offered = null;
        waiting = false;
    }

    internal void Refresh()
    {
        if (hiddenObjects.Count != 0)
            hidden.Refresh();
        foreach (var item in objects.Values)
            if (item.Shown.Target is GameObject from && from != null)
                foreach (var drawn in item.Places.Where(drawn => drawn.Placed))
                    FollowGame(drawn, from);
    }

    void FollowGame(Drawn drawn, GameObject from)
    {
        if (drawn.Ghost.Root is var root && root != null)
            root.SetActive(drawn.Place.Links.All(showsNow) && !isOffAtViewedMoment(from));
    }

    internal bool Hides(GameObject? go)
    {
        if (go == null || hiddenObjects.Count == 0)
            return false;
        for (var at = go.transform; at != null; at = at.parent)
            if (hiddenObjects.Contains(at.gameObject))
                return at.gameObject == go
                    || !NativeSceneObjects.SeparateFrom(at, go.transform)
                        && !ModObjectWorld
                            .NotHeld(at.gameObject, includePadMeshes: true)
                            .Any(stays => stays != null && go.transform.IsChildOf(stays.transform));
        return false;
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
        foreach (var drawn in item.Places)
        {
            if (drawn.Placed)
                continue;
            var from = item.Shown.Target as GameObject;
            if (from != null && !drawn.Ghost.Shows(from))
            {
                if (built)
                    continue;
                built = true;
            }
            Place(drawn, from);
        }
        if (objects.Values.Any(item => item.Places.Any(drawn => !drawn.Placed || !drawn.Ghost.IsLoaded)))
            return;
        waiting = false;
        offered = null;
    }

    void Place(Drawn drawn, GameObject? from)
    {
        var at = drawn.Place.At;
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
            FollowGame(drawn, from);
        }
        catch (Exception e)
        {
            drawn.Ghost.Clear();
            PatcherLog.Debug(
                "The patcher can't show "
                    + from.name
                    + " at the position tied to another mod feature: "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
        }
    }

    internal ShownInWorld ShownNow(IReadOnlyList<SceneObservation>? entries)
    {
        if (offered?.IsOf(entries) != true)
            offered = new ShownInWorld(entries, entry => Hides(entry.Handle as GameObject), Candidates(entries));
        return offered;
    }

    SpatialCandidate[] Candidates(IReadOnlyList<SceneObservation>? entries)
    {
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
                    foreach (var drawn in item.Places)
                    {
                        var root = drawn.Ghost.Root;
                        if (root != null && drawn.Ghost.IsLoaded)
                            candidates.Add(CandidateOf(entry, root, drawn.Place, item.Shown.IsTied));
                    }
        }
        return candidates.ToArray();
    }

    SpatialCandidate CandidateOf(SceneObservation entry, GameObject root, OtherPlace place, bool tied)
    {
        var own = SpatialSelectionScene.Observe(entry).Choice;
        var label = SelectionOffers.ChoiceLabel(own, null, length: null, observation: entry);
        var at = place.At.Position;
        return new SpatialCandidate(
            new SelectionCandidate(
                root,
                own.Identity.AtOtherPlace(place.Features),
                !tied ? label : label + (place.Features.Count == 0 ? ", " : ", tied to ") + nameOf(place.Features)
            ),
            new[] { new Vector3((float)at[0], (float)at[1], (float)at[2]) },
            "",
            entry
        );
    }
}
