// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Runtime.CompilerServices;
using Helpers;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal static class SceneCoordinates
{
    static readonly bool hasShared = HarmonyHost.FindPropertyGetter(typeof(WorldTransformer), "Shared") != null;

    internal static bool Available => hasShared;

    internal static void RequireSharedMember()
    {
        if (!hasShared)
            throw new MissingMemberException(typeof(WorldTransformer).FullName, "Shared");
    }

    internal static void RequireShared()
    {
        if (!hasShared)
            throw new MissingMemberException(typeof(WorldTransformer).FullName, "Shared");
        if (ReadShared() == null)
            throw new InvalidOperationException("Floating origin unavailable");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WorldTransformer? ReadShared() => WorldTransformer.Shared;

    internal static Vector3 Offset() => WorldTransformer.GameToWorld(Vector3.zero);

    internal static bool MovesWithOrigin(Transform transform)
    {
        var targets = WorldTransformerTargetList.Targets;
        if (targets == null || targets.Count == 0)
            return true;
        for (var t = transform; t != null; t = t.parent)
            if (targets.Contains(t))
                return true;
        return false;
    }

    internal static Vector3 MapPosition(Transform transform) => ToMap(transform.position, MovesWithOrigin(transform));

    internal static Vector3 ToMap(Vector3 scene, bool movesWithOrigin = true) =>
        movesWithOrigin ? Convert(scene.x, scene.y, scene.z, Offset(), toScene: false) : scene;

    internal static Vector3 ToScene(Vector3 map, bool movesWithOrigin = true) =>
        movesWithOrigin ? ToScene(map, Offset()) : map;

    internal static Vector3 ToScene(Vector3 map, Vector3 offset) => Convert(map.x, map.y, map.z, offset, toScene: true);

    internal static Vector3 ToScene(WorldPoint map, Vector3 offset) =>
        Convert(map.X, map.Y, map.Z, offset, toScene: true);

    internal static Vector3 CheckedMap(Vector3 scene)
    {
        RequireShared();
        return Finite(ToMap(scene));
    }

    internal static Vector3 CheckedScene(Vector3 map)
    {
        RequireShared();
        return Finite(ToScene(map));
    }

    static Vector3 Convert(double x, double y, double z, Vector3 offset, bool toScene) =>
        new Vector3(
            (float)MapOrigin.ConvertCoordinate(x, offset.x, toScene),
            (float)MapOrigin.ConvertCoordinate(y, offset.y, toScene),
            (float)MapOrigin.ConvertCoordinate(z, offset.z, toScene)
        );

    internal static Vector3 Finite(Vector3 position)
    {
        if (
            Single.IsNaN(position.x)
            || Single.IsNaN(position.y)
            || Single.IsNaN(position.z)
            || Single.IsInfinity(position.x)
            || Single.IsInfinity(position.y)
            || Single.IsInfinity(position.z)
        )
            throw new InvalidOperationException("Invalid origin conversion");
        return position;
    }
}
