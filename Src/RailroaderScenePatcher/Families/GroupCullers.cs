// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using Helpers.Culling;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // Reads the game's cullers around scene objects: which GameObjectCuller lists an object, whether a SimpleCuller switches
    // it, and where their culling spheres stand in map coordinates.
    internal static class GroupCullers {
        // The CullingGroup of the SimpleCuller on the object itself, if any.
        internal static CullingGroup SimpleGroup(GameObject go) => CullingAccess.Group(go.GetComponent<SimpleCuller>());

        // An enabled CullingGroup switches its object by camera distance.
        internal static bool Switching(CullingGroup group) => group != null && group.enabled;

        internal static bool Showing(CullingGroup group) => Switching(group) && group.IsVisible(0);

        // True if an active SimpleCuller on the object switches it by camera distance.
        internal static bool SwitchesItself(GameObject go) => Switching(SimpleGroup(go));

        // The objects a GameObjectCuller lists, including those own culling took out of its list.
        internal static GameObject[] ListedBy(GameObjectCuller culler) {
            var listed = culler.gameObjects?.Cast<object>();
            return ListedObjects.Union(listed, WorldActivity.HandedOverBy(culler))
                .OfType<GameObject>()
                .Where(go => go != null)
                .ToArray();
        }

        // The GameObjectCuller at or below root that lists the object.
        internal static GameObjectCuller ListingCuller(GameObject go, GameObject root) {
            if (root == null) return null;
            foreach (var culler in root.GetComponentsInChildren<GameObjectCuller>(true)) {
                if (ListedBy(culler).Contains(go)) return culler;
            }
            return null;
        }

        // True if a culler on the holder still lists the object or own culling handed it over.
        internal static bool ListedOn(GameObject go, GameObject holder) {
            if (go == null || holder == null) return false;
            return holder
                .GetComponents<GameObjectCuller>()
                .Any(culler => culler != null && ListedBy(culler).Contains(go));
        }

        // Adds a mod mast to the crossing controller's culling list; returns whether the culler currently shows its list.
        internal static bool RegisterCrossingMast(GameObject controller, GameObject mast) {
            var cullers = controller.GetComponents<GameObjectCuller>();
            if (cullers.Length == 0) return true;
            if (cullers.Length != 1 || cullers[0].gameObjects == null) {
                throw new InvalidOperationException("The crossing controller's culling list is unavailable.");
            }
            var visible = !CullingAccess.IsNotVisible(cullers[0]);
            cullers[0].gameObjects.Add(mast);
            return visible;
        }

        internal static void UnregisterCrossingMast(GameObject controller, GameObject mast) {
            if (controller == null) return;
            foreach (var culler in controller.GetComponents<GameObjectCuller>()) culler.gameObjects?.Remove(mast);
        }

        // The live sphere radius from the CullingManager when registered; otherwise the serialized radius.
        internal static double SphereRadius(CullingManager.Token token, float serializedRadius) {
            if (token == null || token.IsRemoved) return serializedRadius;
            return Sphere(token)?.radius ?? serializedRadius;
        }

        // The registered sphere centre in map coordinates; null when the culler holds no sphere.
        internal static double[] RegisteredCentre(CullingManager.Token token, Transform owner) {
            if (token == null || token.IsRemoved) return null;
            var sphere = Sphere(token) ?? throw new InvalidOperationException("Culling sphere index out of range");
            return Map(sphere.position, owner);
        }

        // The sphere the token's CullingManager holds for it; null when its index is out of range.
        internal static BoundingSphere? Sphere(CullingManager.Token token) {
            var index = token.Index;
            var all = CullingAccess.Spheres(token.Manager);
            return all != null && index >= 0 && index < all.Length ? all[index] : (BoundingSphere?)null;
        }

        // A scene point in map coordinates, for a point that moves with the owner the way culling spheres do.
        internal static double[] Map(Vector3 scene, Transform owner) {
            return SceneHierarchy.Coordinates(NativeInventory.MapPosition(scene, NativeInventory.MovesWithOrigin(owner)));
        }
    }
}
