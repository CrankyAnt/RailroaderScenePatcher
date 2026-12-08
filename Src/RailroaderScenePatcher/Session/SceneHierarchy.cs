// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.World;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Scene objects by their place in the loaded scenes: the path that identifies an object, the objects at a path,
    // and writing an object's placement from map coordinates.
    internal static class SceneHierarchy {
        // The root names of each loaded scene and how often each occurs, read once per frame for HasUniquePath.
        static Dictionary<int, Dictionary<string, int>> rootNameCounts;
        static Dictionary<string, int> sceneNameCounts;
        static int rootCountsFrame = -1;
        // Every loaded object by scene and path, read once per frame for scenes the scene manager doesn't list, such
        // as DontDestroyOnLoad.
        static Dictionary<string, List<GameObject>> located;
        static int locatedFrame = -1;

        internal static bool Loaded(GameObject go) => go != null && go.scene.IsValid() && go.scene.isLoaded;
        internal static bool Loaded(Component c) => c != null && Loaded(c.gameObject);

        internal static double[] Coordinates(Vector3 v) => new double[] { v.x, v.y, v.z };
        internal static double[] Coordinates(Quaternion q) => new double[] { q.x, q.y, q.z, q.w };

        // The component of the type with this full name; null when the object has none.
        internal static Component Get(GameObject go, string type) =>
            go.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().FullName == type);

        // True if child or an ancestor below root is one the game doesn't save with the scene.
        internal static bool Transient(Transform child, Transform root) {
            for (var t = child; t != null && t != root; t = t.parent) {
                if ((t.gameObject.hideFlags & HideFlags.DontSave) != 0) return true;
            }
            return false;
        }

        // A mod object that was renamed, such as a spawn point with a teleport name, keeps the name of its target
        // path, so its place in the hierarchy still identifies it.
        internal static string PathOf(Transform t) =>
            t.parent == null ? ModObjectWorld.PathName(t) : PathOf(t.parent) + "/" + ModObjectWorld.PathName(t);

        internal static string Label(GameObject go) =>
            go == null ? "missing object" : go.scene.name + "/" + PathOf(go.transform);

        internal static float Checked(double value) {
            if (Double.IsNaN(value) || Double.IsInfinity(value) || Math.Abs(value) > Single.MaxValue) {
                throw new InvalidOperationException("A coordinate exceeds the game's numeric precision.");
            }
            return (float)value;
        }

        // Moves an object to a position in map coordinates and a rotation. floatingOriginOnly converts by the world
        // origin alone, whether or not the game moves the object with that origin.
        internal static void WritePlacement(
            Transform transform, double[] position, double[] rotation, bool floatingOriginOnly, bool requireSharedWhenMoving = false) {
            var map = new Vector3(Checked(position[0]), Checked(position[1]), Checked(position[2]));
            var q = new Quaternion(Checked(rotation[0]), Checked(rotation[1]), Checked(rotation[2]), Checked(rotation[3]));
            if (Math.Abs(Quaternion.Dot(q, q) - 1f) > 0.001f) {
                throw new InvalidOperationException("Rotation must be a unit quaternion.");
            }
            var moves = floatingOriginOnly || NativeInventory.MovesWithOrigin(transform);
            if (!floatingOriginOnly && moves && requireSharedWhenMoving) SceneCoordinates.RequireShared();
            var scene = floatingOriginOnly
                ? SceneCoordinates.CheckedScene(map)
                : SceneCoordinates.Finite(NativeInventory.ScenePosition(map, moves));
            var roundTrip = floatingOriginOnly ? SceneCoordinates.CheckedMap(scene) : NativeInventory.MapPosition(scene, moves);
            if ((roundTrip - map).sqrMagnitude > 0.0001f) {
                throw new InvalidOperationException("Converting the position to scene coordinates and back changed the map coordinates.");
            }
            UnpatchedPoses.Remember(transform);
            transform.SetPositionAndRotation(scene, q);
        }

        // True when the object and each of its ancestors has a name that none of its siblings shares, so LoadedAt
        // finds only this object at its path.
        internal static bool HasUniquePath(Transform t) {
            if (t == null) return false;
            var scene = t.gameObject.scene;
            if (!scene.IsValid() || !scene.isLoaded) return false;
            EnsureRootCounts();
            if (!sceneNameCounts.TryGetValue(scene.name, out var scenes) || scenes != 1) return false;
            if (!rootNameCounts.TryGetValue(scene.handle, out var roots)) return false;
            for (var current = t; current != null; current = current.parent) {
                var name = ModObjectWorld.PathName(current);
                if (name.IndexOf('/') >= 0) return false;
                var parent = current.parent;
                if (parent == null) return roots.TryGetValue(name, out var sameName) && sameName == 1;
                for (var i = 0; i < parent.childCount; i++) {
                    var sibling = parent.GetChild(i);
                    if (sibling != current && ModObjectWorld.PathName(sibling) == name) return false;
                }
            }
            return true;
        }

        static void EnsureRootCounts() {
            if (rootNameCounts != null && rootCountsFrame == Time.frameCount) return;
            rootCountsFrame = Time.frameCount;
            rootNameCounts = new Dictionary<int, Dictionary<string, int>>();
            sceneNameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++) {
                var loaded = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!loaded.IsValid() || !loaded.isLoaded) continue;
                sceneNameCounts.TryGetValue(loaded.name, out var scenes);
                sceneNameCounts[loaded.name] = scenes + 1;
                var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var root in loaded.GetRootGameObjects()) {
                    if (root == null) continue;
                    var name = ModObjectWorld.PathName(root.transform);
                    counts.TryGetValue(name, out var sameName);
                    counts[name] = sameName + 1;
                }
                rootNameCounts[loaded.handle] = counts;
            }
        }

        // The loaded objects at a path in a scene. It walks down from the scene's roots and matches each name against
        // the start of the path that is left, so a name that holds a '/' still resolves.
        internal static IReadOnlyList<GameObject> LoadedAt(string scene, string path) {
            var found = new List<GameObject>();
            var listed = false;
            for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++) {
                var loaded = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!loaded.IsValid() || !loaded.isLoaded || loaded.name != scene) continue;
                listed = true;
                foreach (var root in loaded.GetRootGameObjects()) {
                    if (root != null) Descend(root.transform, path, found);
                }
            }
            return listed ? found : Everywhere(scene, path);
        }

        static void Descend(Transform transform, string rest, List<GameObject> found) {
            var name = ModObjectWorld.PathName(transform);
            if (rest == name) {
                found.Add(transform.gameObject);
                return;
            }
            if (rest.Length <= name.Length || rest[name.Length] != '/' || !rest.StartsWith(name, StringComparison.Ordinal)) return;
            var below = rest.Substring(name.Length + 1);
            for (var i = 0; i < transform.childCount; i++) Descend(transform.GetChild(i), below, found);
        }

        static IReadOnlyList<GameObject> Everywhere(string scene, string path) {
            if (located == null || locatedFrame != Time.frameCount) {
                located = new Dictionary<string, List<GameObject>>(StringComparer.Ordinal);
                foreach (var g in Resources.FindObjectsOfTypeAll<GameObject>()) {
                    if (!g.scene.IsValid() || !g.scene.isLoaded) continue;
                    var key = g.scene.name + "\n" + PathOf(g.transform);
                    if (!located.TryGetValue(key, out var list)) located.Add(key, list = new List<GameObject>());
                    list.Add(g);
                }
                locatedFrame = Time.frameCount;
            }
            return located.TryGetValue(scene + "\n" + path, out var found) ? found : (IReadOnlyList<GameObject>)Array.Empty<GameObject>();
        }
    }
}
