// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System;
using Helpers;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using Track.Crossings;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RailroaderScenePatcher.World {
    // The build a mod object records of its source: a structural signature of components, meshes, materials and
    // PropInstance IDs, ignoring names and runtime children. Scene patch files store it, so its text must not change.
    // It starts with the object count, so Identical skips objects of another size without hashing them.
    internal static class ModObjectSignature {
        const string Version = "v1:";
        internal static string Of(GameObject source) {
            if (source == null) return null;
            try {
                var text = new StringBuilder();
                var count = Describe(source.transform, 0, text);
                using (var sha = SHA256.Create()) {
                    var digest = sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString()));
                    return Version + count.ToString(CultureInfo.InvariantCulture) + ":"
                        + BitConverter.ToString(digest, 0, 16).Replace("-", "").ToLowerInvariant();
                }
            } catch (Exception e) {
                PatcherLog.Debug("Couldn't read the model and build of the mod object's source: "
                    + PatcherLog.Reason(e, useBaseException: true));
                return null;
            }
        }
        internal static IReadOnlyList<SourceInstance> Identical(TargetIdentity source, string build) {
            if (source == null || build == null || !build.StartsWith(Version, StringComparison.Ordinal))
                return Array.Empty<SourceInstance>();
            var sizeText = build.Substring(Version.Length).Split(':')[0];
            if (!Int32.TryParse(sizeText, NumberStyles.None, CultureInfo.InvariantCulture, out var size))
                return Array.Empty<SourceInstance>();
            return Loaded(source, (go, objects) => objects == size && Of(go) == build);
        }
        internal static IReadOnlyList<SourceInstance> Instances(TargetIdentity source) =>
            source == null ? Array.Empty<SourceInstance>() : Loaded(source, (go, objects) => true);
        // Excludes mod objects and their descendants; ordered by path then sibling index.
        static IReadOnlyList<SourceInstance> Loaded(TargetIdentity source, Func<GameObject, int, bool> keep) {
            var found = new List<SourceInstance>();
            var component = SceneryAccess.ResolveComponentType(source.Component);
            if (component == null) return found;
            for (var i = 0; i < SceneManager.sceneCount; i++) {
                var loaded = SceneManager.GetSceneAt(i);
                if (!loaded.IsValid() || !loaded.isLoaded || loaded.name != source.Scene) continue;
                var sizes = new Dictionary<Transform, int>();
                foreach (var root in loaded.GetRootGameObjects()) if (root != null) Size(root.transform, sizes);
                foreach (var pair in sizes) {
                    var go = pair.Key.gameObject;
                    if (go.GetComponent(component) == null || ModObjectWorld.IsModObject(go)) continue;
                    var path = SceneHierarchy.PathOf(pair.Key);
                    if (ModObjects.Within(path) || NativeSceneObjects.ScopeExclusion(go) != null || !keep(go, pair.Value)) continue;
                    found.Add(new SourceInstance(path, go));
                }
            }
            return found
                .OrderBy(instance => instance.Path, StringComparer.Ordinal)
                .ThenBy(instance => ((GameObject)instance.Handle).transform.GetSiblingIndex())
                .ToArray();
        }
        static int Describe(Transform t, int depth, StringBuilder text) {
            text.Append(depth).Append('|');
            var prop = false;
            foreach (var component in t.GetComponents<Component>()) {
                if (component == null) { text.Append("?;"); continue; }
                text.Append(component.GetType().FullName);
                if (component is MeshFilter filter) text.Append('=').Append(AssetName(filter.sharedMesh));
                else if (component is SkinnedMeshRenderer skinned) text.Append('=').Append(AssetName(skinned.sharedMesh));
                if (component is Renderer renderer) {
                    text.Append('=');
                    foreach (var material in renderer.sharedMaterials) text.Append(AssetName(material)).Append(',');
                }
                if (component is PropInstance propInstance) { prop = true; text.Append('=').Append(propInstance.identifier); }
                text.Append(';');
            }
            text.Append('\n');
            var count = 1;
            if (prop) return count;
            for (var i = 0; i < t.childCount; i++) if (!MadeWhileRunning(t.GetChild(i))) count += Describe(t.GetChild(i), depth + 1, text);
            return count;
        }
        // The object count of every transform under t, counted as Describe counts.
        static int Size(Transform t, Dictionary<Transform, int> sizes) {
            var count = 1;
            var prop = t.GetComponent<PropInstance>() != null;
            for (var i = 0; i < t.childCount; i++) {
                var below = Size(t.GetChild(i), sizes);
                if (!prop && !MadeWhileRunning(t.GetChild(i))) count += below;
            }
            sizes[t] = count;
            return count;
        }
        // Runtime-generated meshes have DontSave; copied materials keep " (Instance)" suffixes.
        static string AssetName(UnityEngine.Object asset) {
            const string Instance = " (Instance)";
            if (asset == null) return "";
            if (asset is Mesh && (asset.hideFlags & HideFlags.DontSave) != 0) return "runtime";
            var name = asset.name ?? "";
            while (name.EndsWith(Instance, StringComparison.Ordinal)) name = name.Substring(0, name.Length - Instance.Length);
            return name;
        }
        // DontSave objects, pad meshes and controller bell players are made while the game runs.
        static bool MadeWhileRunning(Transform child) {
            var go = child.gameObject;
            if ((go.hideFlags & HideFlags.DontSave) != 0) return true;
            var controller = child.parent == null ? null : child.parent.GetComponent<GradeCrossingController>();
            return controller != null && CrossingAccess.BellPlayer(controller)?.gameObject == go;
        }
    }
}
