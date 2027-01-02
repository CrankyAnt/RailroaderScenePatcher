// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.World;
using UnityEngine;

namespace RailroaderScenePatcher.Session;

internal static class SceneHierarchy
{
    internal static bool Loaded(GameObject? go) => go != null && go.scene.IsValid() && go.scene.isLoaded;

    internal static bool Loaded(Component? c) => c != null && Loaded(c.gameObject);

    internal static double[] Coordinates(Vector3 v) => new double[] { v.x, v.y, v.z };

    internal static double[] Coordinates(Quaternion q) => new double[] { q.x, q.y, q.z, q.w };

    internal static Quaternion Rotation(IReadOnlyList<double> q) =>
        new Quaternion((float)q[0], (float)q[1], (float)q[2], (float)q[3]);

    internal static WorldPoint Point(Vector3 v) => new WorldPoint(v.x, v.y, v.z);

    internal static Vector3 Vector(WorldPoint p) => new Vector3((float)p.X, (float)p.Y, (float)p.Z);

    internal static bool GivesPresence(Renderer renderer) =>
        SceneObjectRules.GivesPresence(renderer.GetType().FullName, true, false, false);

    internal static bool MissingScript(IEnumerable<Component?> components) => components.Any(c => c == null);

    internal static bool MissingScript(GameObject go, bool inChildren = false) =>
        MissingScript(inChildren ? go.GetComponentsInChildren<Component>(true) : go.GetComponents<Component>());

    internal static string TypeName(Component component) =>
        component is Transform ? SceneObjects.ComponentType : component.GetType().FullName;

    internal static Component? Get(GameObject go, string type) =>
        go.GetComponents<Component>().FirstOrDefault(c => c != null && TypeName(c) == type);

    internal static string PathOf(Transform t) =>
        t.parent == null ? ModObjectWorld.PathName(t) : PathOf(t.parent) + "/" + ModObjectWorld.PathName(t);

    internal static string Label(GameObject go) =>
        go == null ? "missing object" : go.scene.name + "/" + PathOf(go.transform);

    internal static float Checked(double value)
    {
        if (Double.IsNaN(value) || Double.IsInfinity(value) || Math.Abs(value) > Single.MaxValue)
            throw new InvalidOperationException("A coordinate exceeds the game's numeric precision.");
        return (float)value;
    }

    internal static void WritePlacement(
        Transform transform,
        double[] position,
        double[] rotation,
        bool floatingOriginOnly,
        bool requireSharedWhenMoving = false
    )
    {
        var map = new Vector3(Checked(position[0]), Checked(position[1]), Checked(position[2]));
        var q = new Quaternion(Checked(rotation[0]), Checked(rotation[1]), Checked(rotation[2]), Checked(rotation[3]));
        if (Math.Abs(Quaternion.Dot(q, q) - 1f) > 0.001f)
            throw new InvalidOperationException("Rotation must be a unit quaternion.");
        var moves = floatingOriginOnly || SceneCoordinates.MovesWithOrigin(transform);
        if (!floatingOriginOnly && moves && requireSharedWhenMoving)
            SceneCoordinates.RequireShared();
        var scene = floatingOriginOnly
            ? SceneCoordinates.CheckedScene(map)
            : SceneCoordinates.Finite(SceneCoordinates.ToScene(map, moves));
        var roundTrip = floatingOriginOnly ? SceneCoordinates.CheckedMap(scene) : SceneCoordinates.ToMap(scene, moves);
        if ((roundTrip - map).sqrMagnitude > 0.0001f)
            throw new InvalidOperationException(
                "Converting the position to scene coordinates and back changed the map coordinates."
            );
        NativeSceneObjects.RememberUnpatched(transform);
        transform.SetPositionAndRotation(scene, q);
    }

    static Dictionary<int, Dictionary<string, int>> rootNameCounts = new Dictionary<int, Dictionary<string, int>>();
    static Dictionary<string, int> sceneNameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
    static int rootCountsFrame = -1;

    static void EnsureRootCounts()
    {
        if (rootCountsFrame == Time.frameCount)
            return;
        rootCountsFrame = Time.frameCount;
        rootNameCounts = new Dictionary<int, Dictionary<string, int>>();
        sceneNameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
        {
            var loaded = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
            if (!loaded.IsValid() || !loaded.isLoaded)
                continue;
            sceneNameCounts.TryGetValue(loaded.name, out var sc);
            sceneNameCounts[loaded.name] = sc + 1;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var root in loaded.GetRootGameObjects())
            {
                if (root == null)
                    continue;
                var name = ModObjectWorld.PathName(root.transform);
                counts.TryGetValue(name, out var c);
                counts[name] = c + 1;
            }
            rootNameCounts[loaded.handle] = counts;
        }
    }

    internal static bool HasUniquePath(Transform t)
    {
        if (t == null)
            return false;
        var scene = t.gameObject.scene;
        if (!scene.IsValid() || !scene.isLoaded)
            return false;
        EnsureRootCounts();
        if (!sceneNameCounts.TryGetValue(scene.name, out var sc) || sc != 1)
            return false;
        if (!rootNameCounts.TryGetValue(scene.handle, out var roots))
            return false;
        for (var cur = t; cur != null; cur = cur.parent)
        {
            var name = ModObjectWorld.PathName(cur);
            if (name.IndexOf('/') >= 0)
                return false;
            var parent = cur.parent;
            if (parent == null)
                return roots.TryGetValue(name, out var rc) && rc == 1;
            for (var i = 0; i < parent.childCount; i++)
            {
                var sibling = parent.GetChild(i);
                if (sibling != cur && ModObjectWorld.PathName(sibling) == name)
                    return false;
            }
        }
        return true;
    }

    internal static IReadOnlyList<GameObject> LoadedAt(string scene, string path)
    {
        var found = new List<GameObject>();
        var listed = false;
        for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
        {
            var loaded = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
            if (!loaded.IsValid() || !loaded.isLoaded || loaded.name != scene)
                continue;
            listed = true;
            foreach (var root in loaded.GetRootGameObjects())
                if (root != null)
                    Descend(root.transform, path, found);
        }
        return listed ? found : Everywhere(scene, path);
    }

    static void Descend(Transform transform, string rest, List<GameObject> found)
    {
        var name = ModObjectWorld.PathName(transform);
        if (rest == name)
        {
            found.Add(transform.gameObject);
            return;
        }
        if (rest.Length <= name.Length || rest[name.Length] != '/' || !rest.StartsWith(name, StringComparison.Ordinal))
            return;
        var below = rest.Substring(name.Length + 1);
        for (var i = 0; i < transform.childCount; i++)
            Descend(transform.GetChild(i), below, found);
    }

    static Dictionary<string, List<GameObject>>? located;
    static int locatedFrame = -1;

    internal static void WorldUnloaded() => located = null;

    static IReadOnlyList<GameObject> Everywhere(string scene, string path)
    {
        if (located == null || locatedFrame != Time.frameCount)
        {
            located = new Dictionary<string, List<GameObject>>(StringComparer.Ordinal);
            foreach (var g in Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (!g.scene.IsValid() || !g.scene.isLoaded)
                    continue;
                var key = g.scene.name + "\n" + PathOf(g.transform);
                if (!located.TryGetValue(key, out var list))
                    located.Add(key, list = new List<GameObject>());
                list.Add(g);
            }
            locatedFrame = Time.frameCount;
        }
        return located.TryGetValue(scene + "\n" + path, out var found)
            ? found
            : (IReadOnlyList<GameObject>)Array.Empty<GameObject>();
    }
}
