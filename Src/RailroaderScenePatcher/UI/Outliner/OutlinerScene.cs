// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Model.Ops;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Outliner {
    // What the outliner reads from the loaded world: where an object shows, what stands on and below it, and the
    // places the game names beside the listed objects. The rules that use these facts are in the core.
    internal sealed class OutlinerScene : IOutlinerScene {
        static bool Finite(double x, double z) => !Double.IsNaN(x) && !Double.IsNaN(z) && !Double.IsInfinity(x) && !Double.IsInfinity(z);

        // The loaded scenes and the instance of the game's operations data.
        public string WorldKey {
            get {
                var key = new System.Text.StringBuilder();
                for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++) {
                    var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                    key.Append(scene.handle).Append(scene.isLoaded ? '+' : '-').Append(',');
                }
                var ops = Ops(null);
                var opsKey = ops == null ? "no ops" : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(ops).ToString();
                return key.Append(opsKey).ToString();
            }
        }
        static OpsController Ops(List<string> notes) {
            try { return OpsController.Shared; }
            catch (Exception e) when (e is InvalidOperationException || e is MissingMemberException) {
                notes?.Add($"Couldn't read the game's operations data: {PatcherLog.Reason(e, useBaseException: true)}");
                return null;
            }
        }

        public IHierarchyNode Facts(SceneObservation entry) => SceneVerdicts.ClassificationFacts(entry?.Handle as GameObject);

        public double[] Bounds(SceneObservation entry) => Bounds(entry?.Handle as GameObject);
        public double[] Displacement(SceneObservation entry) => Displacement((entry?.Handle as GameObject)?.transform);
        public ISceneEvidence Evidence => SceneVerdicts.Evidence;
        // How far an object stands from where the map placed it: from the key read before this mod changed it
        // (TargetKeyCache), its own or else that of the nearest object above it that was moved, since a moved group
        // moves what it holds. Null when no such key shows a move.
        static double[] Displacement(Transform t) {
            for (var at = t; at != null; at = at.parent) {
                var key = TargetKeyCache.Known(at.gameObject);
                if (key?.MapPosition == null) continue;
                var now = NativeInventory.MapPosition(at);
                if (!Finite(now.x, now.z)) return null;
                double dx = now.x - key.MapPosition[0], dz = now.z - key.MapPosition[1];
                // A centimetre or less is the rounding of map coordinates, no move.
                if (Math.Abs(dx) > 0.01 || Math.Abs(dz) > 0.01) return new[] { dx, dz };
            }
            return null;
        }
        // Where the map put an object as map x/z: its centre now, less how far it was moved.
        static double[] Placed(GameObject go) {
            var at = Bounds(go);
            var by = at == null ? null : Displacement(go.transform);
            return by == null ? at : new[] { at[0] - by[0], at[1] - by[1] };
        }
        // The centre of the presence-giving renderers below an object. A renderer that is off or inactive counts by its
        // mesh's bounds, unless it is statically batched, whose mesh spans the whole batch; then by its transform.
        static double[] Bounds(GameObject go) {
            if (go == null) return null;
            var bounds = new Bounds();
            var any = false;
            foreach (var renderer in go.GetComponentsInChildren<Renderer>(true)) {
                if (renderer == null || !SceneObjectRules.GivesPresence(renderer.GetType().FullName, true, false, false)) continue;
                var own = WorldBounds(renderer);
                if (any) bounds.Encapsulate(own);
                else {
                    bounds = own;
                    any = true;
                }
            }
            var centre = any ? bounds.center : go.transform.position;
            var map = NativeInventory.MapPosition(centre, NativeInventory.MovesWithOrigin(go.transform));
            return !Finite(map.x, map.z) ? null : new double[] { map.x, map.z };
        }

        static Bounds WorldBounds(Renderer renderer) {
            if (renderer.enabled && renderer.gameObject.activeInHierarchy && renderer.bounds.size != Vector3.zero) return renderer.bounds;
            var filter = renderer.GetComponent<MeshFilter>();
            var mesh = filter == null ? null : filter.sharedMesh;
            var batched = renderer.isPartOfStaticBatch || mesh == null || mesh.name.StartsWith("Combined Mesh", StringComparison.Ordinal);
            if (batched) return new Bounds(renderer.transform.position, Vector3.zero);
            var local = mesh.bounds;
            var extents = local.extents;
            var own = new Bounds(renderer.transform.TransformPoint(local.center), Vector3.zero);
            for (var i = 0; i < 8; i++) {
                var corner = new Vector3(
                    (i & 1) == 0 ? -extents.x : extents.x, (i & 2) == 0 ? -extents.y : extents.y, (i & 4) == 0 ? -extents.z : extents.z);
                own.Encapsulate(renderer.transform.TransformPoint(local.center + corner));
            }
            return own;
        }

        public IEnumerable<PlaceSource> PlaceSources(IReadOnlyList<SceneObservation> entries, List<string> notes) {
            var sources = new List<PlaceSource>();
            // The game's map data: the areas and passenger stops of the operations data.
            var ops = Ops(notes);
            if (ops == null) notes.Add("the game hasn't loaded its operations data");
            else {
                ReadOps("areas", () => ops.Areas, area => area?.name, area => area.Position, PlaceSourceKind.MapDataArea, sources, notes);
                ReadOps("passenger stops", () => ops.AllPassengerStops, stop => stop?.name, stop => stop.CenterPoint,
                    PlaceSourceKind.MapDataPassengerStop, sources, notes);
            }
            try { ReadUnlisted(entries, sources); }
            catch (Exception e) when (!(e is OutOfMemoryException)) {
                notes.Add($"couldn't read the loaded scenes: {PatcherLog.Reason(e, useBaseException: true)}");
            }
            return sources;
        }
        // One list of the operations data (areas or passenger stops): each item's name and position. One unreadable item
        // never drops the rest. Area.Position and TrackSpan.GetCenterPoint are map positions.
        static void ReadOps<T>(
            string listMember, Func<IEnumerable<T>> readList, Func<T, string> readName, Func<T, Vector3> readPosition, PlaceSourceKind kind,
            List<PlaceSource> sources, List<string> notes) {
            IEnumerable<T> items;
            try { items = readList(); }
            catch (Exception e) when (!(e is OutOfMemoryException)) {
                notes.Add($"{listMember} could not be read: {PatcherLog.Reason(e, useBaseException: true)}");
                return;
            }
            if (items == null) return;
            foreach (var item in items) {
                string name = null;
                try {
                    name = readName(item);
                    var p = readPosition(item);
                    double[] at = Finite(p.x, p.z) ? new double[] { p.x, p.z } : null;
                    if (!String.IsNullOrWhiteSpace(name)) sources.Add(new PlaceSource(kind, name.Trim(), at));
                } catch (Exception e) when (!(e is OutOfMemoryException)) {
                    notes.Add($"{listMember} {name ?? "?"} could not be read: {PatcherLog.Reason(e, useBaseException: true)}");
                }
            }
        }
        // Map labels and unlisted Loc: objects name a place where the map put them.
        static void ReadUnlisted(IReadOnlyList<SceneObservation> entries, List<PlaceSource> sources) {
            var listed = new HashSet<string>(entries.Select(e => e.Identity.Path), StringComparer.Ordinal);
            for (var s = 0; s < UnityEngine.SceneManagement.SceneManager.sceneCount; s++) {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                foreach (var root in scene.GetRootGameObjects().Where(root => root != null))
                    foreach (var t in root.GetComponentsInChildren<Transform>(true)) {
                        if (t == null || (t.gameObject.hideFlags & HideFlags.DontSave) != 0) continue;
                        var label = t.parent != null && t.parent.name == SceneObjectRules.MapLabels
                            && t.name != SceneObjectRules.StationIcons;
                        if (!label && !t.name.StartsWith(SceneClassification.LocPrefix, StringComparison.Ordinal)) continue;
                        var scope = NativeSceneObjects.ScopeExclusion(t.gameObject);
                        if (scope != null && scope != SceneObjectRules.MapLabel) continue;
                        var path = SceneHierarchy.PathOf(t);
                        if (!listed.Contains(path)) sources.AddRange(ScenePlaces.SourcesOf(path, Placed(t.gameObject)));
                    }
            }
        }
    }
}
