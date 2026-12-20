// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Runtime.CompilerServices;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using UnityEngine;

namespace RailroaderScenePatcher.Session;

internal static class TargetKeyCache
{
    static readonly ConditionalWeakTable<GameObject, TargetKey> keys =
        new ConditionalWeakTable<GameObject, TargetKey>();

    internal static TargetKey? Of(object handle)
    {
        var go = GameObjectOf(handle);
        if (go == null)
            return null;
        if (keys.TryGetValue(go, out var known))
            return known;
        TargetKey? read;
        try
        {
            read = Read(go);
        }
        catch (Exception e) when (!(e is OutOfMemoryException))
        {
            PatcherLog.Debug(
                "Couldn't read the target key for "
                    + go.scene.name
                    + "/"
                    + SceneHierarchy.PathOf(go.transform)
                    + ": "
                    + PatcherLog.Reason(e, useBaseException: true)
            );
            return null;
        }
        if (read == null)
            return null;
        keys.Add(go, read);
        return read;
    }

    static GameObject? GameObjectOf(object handle)
    {
        if (handle is GameObject go)
            return go;
        return handle is Component component && component != null ? component.gameObject : null;
    }

    internal static TargetKey? Known(GameObject go) => go != null && keys.TryGetValue(go, out var known) ? known : null;

    static TargetKey? Read(GameObject go)
    {
        string? markerId = null;
        var marker = go.GetComponent<Track.TrackMarker>();
        if (marker != null)
            markerId = marker.id;
        var map = SceneCoordinates.MapPosition(go.transform);
        if (Single.IsNaN(map.x) || Single.IsNaN(map.z) || Single.IsInfinity(map.x) || Single.IsInfinity(map.z))
            return null;
        return new TargetKey(String.IsNullOrEmpty(markerId) ? null : markerId, new double[] { map.x, map.z });
    }
}
