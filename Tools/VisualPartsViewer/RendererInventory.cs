// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Game.Mow;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VisualPartsViewer {
    internal sealed class RendererGroup {
        internal readonly string Path;
        internal readonly bool ConstructionTarget;
        internal readonly Renderer[] Renderers;

        internal RendererGroup(IGrouping<Transform, Renderer> group, bool constructionTarget) {
            Path = RendererInventory.PathOf(group.Key);
            ConstructionTarget = constructionTarget;
            Renderers = group.ToArray();
        }
    }

    internal static class RendererInventory {
        internal static Transform[] Find(string path) {
            var segments = path.Split('/');
            if (segments.Any(string.IsNullOrWhiteSpace)) return Array.Empty<Transform>();

            var matches = new List<Transform>();
            for (var i = 0; i < SceneManager.sceneCount; i++) {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects()) {
                    if (root.name == segments[0]) matches.Add(root.transform);
                }
            }

            foreach (var segment in segments.Skip(1)) {
                var children = new List<Transform>();
                foreach (var parent in matches) {
                    foreach (Transform child in parent) {
                        if (child.name == segment) children.Add(child);
                    }
                }
                matches = children;
            }
            return matches.ToArray();
        }

        internal static IEnumerable<RendererGroup> Read(Transform target) {
            var hierarchy = target.GetComponentsInChildren<Renderer>(true);
            foreach (var group in hierarchy.GroupBy(renderer => renderer.transform))
                yield return new RendererGroup(group, false);

            // Construction controllers can switch objects outside their own hierarchy.
            var seen = new HashSet<Renderer>(hierarchy);
            var linked = new List<Renderer>();
            foreach (var controller in target.GetComponents<TrackConstructionScenery>()) {
                foreach (var entry in controller.entries ?? Array.Empty<TrackConstructionScenery.Entry>()) {
                    foreach (var obj in entry.targets ?? Array.Empty<GameObject>()) {
                        if (obj == null || !obj.scene.IsValid() || !obj.scene.isLoaded) continue;
                        foreach (var renderer in obj.GetComponentsInChildren<Renderer>(true)) {
                            if (seen.Add(renderer)) linked.Add(renderer);
                        }
                    }
                }
            }
            foreach (var group in linked.GroupBy(renderer => renderer.transform))
                yield return new RendererGroup(group, true);
        }

        internal static string PathOf(Transform obj) {
            var parts = new Stack<string>();
            for (var parent = obj; parent != null; parent = parent.parent) parts.Push(parent.name);
            return string.Join("/", parts);
        }

        internal static string MeshNames(Renderer renderer) {
            if (renderer is ParticleSystemRenderer particles && particles.renderMode == ParticleSystemRenderMode.Mesh) {
                var meshes = new Mesh[particles.meshCount];
                var count = particles.GetMeshes(meshes);
                var names = string.Join(", ", meshes.Take(count).Where(mesh => mesh != null).Select(mesh => mesh.name));
                return names.Length == 0 ? "(none)" : names;
            }
            var meshAsset = renderer switch {
                SkinnedMeshRenderer skinned => skinned.sharedMesh,
                MeshRenderer meshRenderer => meshRenderer.GetComponent<MeshFilter>()?.sharedMesh,
                _ => null
            };
            return meshAsset == null ? "(none)" : meshAsset.name;
        }
    }
}
