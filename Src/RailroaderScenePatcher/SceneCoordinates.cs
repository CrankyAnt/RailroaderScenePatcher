// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core;
using UnityEngine;

namespace RailroaderScenePatcher {
    internal static class SceneCoordinates {
        static Type Transformer => Native.Type("Helpers.WorldTransformer");
        internal static bool Available => Transformer != null;

        internal static void CheckHooks() {
            var transformer = Transformer;
            foreach (var method in new[] { "WorldToGame", "GameToWorld" })
                if (transformer.GetMethods(Native.Flags).Count(m => m.Name == method && m.GetParameters().Length == 1) != 1)
                    throw new MissingMethodException(method);
        }

        internal static void RequireShared() {
            if (Native.Read(Transformer, "Shared") == null) throw new InvalidOperationException("Floating origin unavailable");
        }

        internal static Vector3 Offset() => (Vector3)Native.Call(Transformer, "GameToWorld", Vector3.zero);

        internal static Vector3 ToMap(Vector3 scene, bool movesWithOrigin = true) =>
            movesWithOrigin ? Convert(scene.x, scene.y, scene.z, Offset(), toScene: false) : scene;

        internal static Vector3 ToScene(Vector3 map, bool movesWithOrigin = true) =>
            movesWithOrigin ? ToScene(map, Offset()) : map;

        internal static Vector3 ToScene(Vector3 map, Vector3 offset) =>
            Convert(map.x, map.y, map.z, offset, toScene: true);

        internal static Vector3 ToScene(WorldPoint map, Vector3 offset) =>
            Convert(map.X, map.Y, map.Z, offset, toScene: true);

        internal static Vector3 CheckedMap(Vector3 scene) {
            RequireShared();
            return Finite(ToMap(scene));
        }

        internal static Vector3 CheckedScene(Vector3 map) {
            RequireShared();
            return Finite(ToScene(map));
        }

        static Vector3 Convert(double x, double y, double z, Vector3 offset, bool toScene) => new Vector3(
            (float)MapOrigin.ConvertCoordinate(x, offset.x, toScene),
            (float)MapOrigin.ConvertCoordinate(y, offset.y, toScene),
            (float)MapOrigin.ConvertCoordinate(z, offset.z, toScene));

        internal static Vector3 Finite(Vector3 position) {
            if (Single.IsNaN(position.x) || Single.IsNaN(position.y) || Single.IsNaN(position.z) ||
                Single.IsInfinity(position.x) || Single.IsInfinity(position.y) || Single.IsInfinity(position.z))
                throw new InvalidOperationException("Invalid origin conversion");
            return position;
        }
    }
}
