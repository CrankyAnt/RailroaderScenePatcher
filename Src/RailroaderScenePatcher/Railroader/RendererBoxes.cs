// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.World;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader {
    enum OwnBoxSource { None, MeshPoints, MeshBounds, BatchPoints, BatchNotReadable, BatchUnavailable }

    // Computes mesh-fitted OBBs within the per-frame ReadBudget by slicing vertex reads into PartSize chunks.
    sealed class RendererBoxes {
        const int PartSize = 4096;
        const int KeptBatchPoints = 2000000;
        readonly ReadBudget budget;
        public RendererBoxes(ReadBudget budget) { this.budget = budget ?? throw new ArgumentNullException(nameof(budget)); }

        // Re-reads mesh when vertexCount or bounds change (MeshStamp).
        readonly struct MeshStamp : IEquatable<MeshStamp> {
            public MeshStamp(Mesh mesh) {
                Points = mesh.vertexCount;
                Bounds = mesh.bounds;
            }
            public int Points { get; }
            public Bounds Bounds { get; }
            public bool Equals(MeshStamp other) => Points == other.Points && Bounds == other.Bounds;
        }
        sealed class FittedBox {
            public MeshStamp Stamp;
            public WorldPoint[] LocalCorners;
            public OwnBoxSource Source;
            public PointsRead Pending;
        }
        sealed class PointsRead {
            public Vector3[] Points;
            public List<KeyValuePair<int, int>> Ranges;
            public Matrix4x4 ToSpace;
            public BoxAlongBuilder Builder;
            public Bounds? Reach;
            public int Range, Next;
            public bool Done => Range >= Ranges.Count;
            public void Step(int count) {
                var part = new List<WorldPoint>(count);
                while (count > 0 && !Done) {
                    var range = Ranges[Range];
                    if (Next < range.Key) Next = range.Key;
                    var end = Math.Min(range.Value, Next + count);
                    for (; Next < end; Next++) {
                        var p = ToSpace.MultiplyPoint3x4(Points[Next]);
                        part.Add(new WorldPoint(p.x, p.y, p.z));
                        if (Reach.HasValue) {
                            var reach = Reach.Value;
                            reach.Encapsulate(p);
                            Reach = reach;
                        } else Reach = new Bounds(p, Vector3.zero);
                        count--;
                    }
                    if (Next >= range.Value) {
                        Range++;
                        Next = 0;
                    }
                }
                Builder.Add(part);
            }
        }
        readonly Dictionary<Mesh, FittedBox> meshes = new Dictionary<Mesh, FittedBox>();
        readonly Dictionary<Renderer, FittedBox> parts = new Dictionary<Renderer, FittedBox>();
        readonly Dictionary<Mesh, Vector3[]> batchPoints = new Dictionary<Mesh, Vector3[]>();
        readonly List<Mesh> batchOrder = new List<Mesh>();

        // Renderer.staticBatchRootTransform is internal in UnityEngine.CoreModule; falls back to world bounds if missing.
        static readonly PropertyInfo batchRoot = typeof(Renderer).GetProperty("staticBatchRootTransform", HarmonyHost.AllFlags);
        static bool unavailableSaid, notReadableSaid;
        static void Unavailable(Renderer renderer, string reason) {
            if (unavailableSaid) return;
            unavailableSaid = true;
            var path = SceneHierarchy.PathOf(renderer.transform);
            PatcherLog.Debug($"Combined scenery frame uses world-aligned bounds; part locations unavailable for {path}: {reason}.");
        }
        static void NotReadable(Renderer renderer, Mesh mesh) {
            if (notReadableSaid) return;
            notReadableSaid = true;
            var path = SceneHierarchy.PathOf(renderer.transform);
            PatcherLog.Debug($"Combined scenery frame uses world-aligned bounds; unreadable mesh {mesh.name} of {path}.");
        }
        static bool Expected(Exception e) => e is UnityException || e is MissingReferenceException || e is TargetInvocationException
            || e is ArgumentException || e is InvalidCastException;

        // Returns false while budgeted vertex reads are still pending.
        public bool Own(Renderer renderer, out WorldPoint[] corners, out OwnBoxSource source) {
            corners = null;
            source = OwnBoxSource.None;
            if (renderer is MeshRenderer meshRenderer) {
                var filter = renderer.GetComponent<MeshFilter>();
                var mesh = filter != null ? filter.sharedMesh : null;
                if (renderer.isPartOfStaticBatch) {
                    if (mesh == null) return true;
                    if (!parts.TryGetValue(renderer, out var part)) {
                        // Static-batched parts use Renderer.bounds for placement, so defer until the renderer is active.
                        if (!renderer.enabled || !renderer.gameObject.activeInHierarchy) return true;
                        part = StartPart(meshRenderer, mesh);
                        if (part == null) return false;
                        parts[renderer] = part;
                    }
                    if (!Finish(part, renderer)) return false;
                    source = part.Source;
                    if (part.LocalCorners == null) return true;
                    corners = ToWorld(part.LocalCorners, renderer.transform.localToWorldMatrix);
                    return true;
                }
                if (mesh != null) {
                    var stamp = new MeshStamp(mesh);
                    if (!meshes.TryGetValue(mesh, out var entry) || !entry.Stamp.Equals(stamp)) {
                        entry = StartMesh(mesh, stamp);
                        if (entry == null) return false;
                        meshes[mesh] = entry;
                    }
                    if (!Finish(entry, null)) return false;
                    if (entry.LocalCorners != null) {
                        corners = ToWorld(entry.LocalCorners, renderer.localToWorldMatrix);
                        source = OwnBoxSource.MeshPoints;
                        return true;
                    }
                }
            }
            if (LocalBox(renderer, out var local, out var matrix)) {
                corners = ToWorld(WorldSpace.BoxCorners(local), matrix);
                source = OwnBoxSource.MeshBounds;
            }
            return true;
        }
        FittedBox StartMesh(Mesh mesh, MeshStamp stamp) {
            var entry = new FittedBox { Stamp = stamp };
            try {
                if (!mesh.isReadable || mesh.vertexCount == 0) return entry;
                if (budget.Spent > 0) return null;
                var points = budget.Read(() => mesh.vertices);
                entry.Pending = new PointsRead {
                    Points = points,
                    Ranges = new List<KeyValuePair<int, int>> { new KeyValuePair<int, int>(0, points.Length) },
                    ToSpace = Matrix4x4.identity,
                    Builder = new BoxAlongBuilder(WorldBasis.World),
                };
            } catch (Exception e) when (Expected(e)) { entry.Pending = null; }
            return entry;
        }
        FittedBox StartPart(MeshRenderer renderer, Mesh combined) {
            var part = new FittedBox();
            if (batchRoot == null) {
                Unavailable(renderer, "Renderer.staticBatchRootTransform is missing");
                part.Source = OwnBoxSource.BatchUnavailable;
                return part;
            }
            try {
                if (!combined.isReadable) {
                    NotReadable(renderer, combined);
                    part.Source = OwnBoxSource.BatchNotReadable;
                    return part;
                }
                if (!batchPoints.TryGetValue(combined, out var points)) {
                    if (budget.Spent > 0) return null;
                    points = budget.Read(() => combined.vertices);
                    batchPoints[combined] = points;
                    batchOrder.Add(combined);
                    LetGoOfOldBatches();
                }
                var first = renderer.subMeshStartIndex;
                var root = batchRoot.GetValue(renderer, null) as Transform;
                var ranges = new List<KeyValuePair<int, int>>();
                for (int sub = first; sub < first + renderer.sharedMaterials.Length && sub < combined.subMeshCount; sub++) {
                    var range = combined.GetSubMesh(sub);
                    var end = Math.Min(points.Length, range.firstVertex + range.vertexCount);
                    ranges.Add(new KeyValuePair<int, int>(range.firstVertex, end));
                }
                part.Source = OwnBoxSource.BatchPoints;
                part.Pending = new PointsRead {
                    Points = points,
                    Ranges = ranges,
                    ToSpace = root != null ? root.localToWorldMatrix : Matrix4x4.identity,
                    Builder = new BoxAlongBuilder(WorldSpace.Basis(renderer.transform)),
                };
            } catch (Exception e) when (e is TargetInvocationException || e is InvalidCastException) {
                Unavailable(renderer, PatcherLog.Reason(e, useBaseException: true));
                part.Source = OwnBoxSource.BatchUnavailable;
                part.Pending = null;
            } catch (Exception e) when (Expected(e)) {
                part.Source = OwnBoxSource.BatchUnavailable;
                part.Pending = null;
            }
            return part;
        }
        bool Finish(FittedBox entry, Renderer part) {
            var read = entry.Pending;
            if (read == null) return true;
            try {
                while (!read.Done) {
                    if (budget.Exhausted) return false;
                    budget.Read(() => { read.Step(PartSize); return true; });
                }
                var box = read.Builder.Box;
                entry.Pending = null;
                if (box == null || part == null) {
                    entry.LocalCorners = box;
                    return true;
                }
                // Align batched OBB to current Renderer.bounds and store in local space so it follows patcher moves.
                var shift = read.Reach.HasValue ? part.bounds.center - read.Reach.Value.center : Vector3.zero;
                var aligned = box.Select(p => new WorldPoint(p.X + shift.x, p.Y + shift.y, p.Z + shift.z)).ToArray();
                entry.LocalCorners = ToWorld(aligned, part.transform.worldToLocalMatrix);
            } catch (Exception e) when (Expected(e)) {
                entry.Pending = null;
                entry.LocalCorners = null;
                if (part != null) entry.Source = OwnBoxSource.BatchUnavailable;
            }
            return true;
        }
        void LetGoOfOldBatches() {
            var total = batchPoints.Values.Sum(p => (long)p.Length);
            while (total > KeptBatchPoints && batchOrder.Count > 1) {
                var oldest = batchOrder[0];
                batchOrder.RemoveAt(0);
                if (!batchPoints.TryGetValue(oldest, out var points)) continue;
                total -= points.Length;
                batchPoints.Remove(oldest);
            }
        }
        static WorldPoint[] ToWorld(IReadOnlyList<WorldPoint> corners, Matrix4x4 matrix) {
            var world = new WorldPoint[corners.Count];
            for (var i = 0; i < world.Length; i++) {
                var p = corners[i];
                var q = matrix.MultiplyPoint3x4(new Vector3((float)p.X, (float)p.Y, (float)p.Z));
                world[i] = new WorldPoint(q.x, q.y, q.z);
            }
            return world;
        }
        // Mesh bounds work while hidden; static-batched renderers have no own mesh.
        static bool LocalBox(Renderer renderer, out Bounds local, out Matrix4x4 matrix) {
            local = default;
            matrix = renderer.localToWorldMatrix;
            if (renderer is SkinnedMeshRenderer skinned) {
                local = skinned.localBounds;
                matrix = (skinned.rootBone != null ? skinned.rootBone : skinned.transform).localToWorldMatrix;
                return true;
            }
            if (renderer.isPartOfStaticBatch) return false;
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null) {
                local = filter.sharedMesh.bounds;
                return true;
            }
            if (!renderer.enabled || !renderer.gameObject.activeInHierarchy) return false;
            local = renderer.localBounds;
            return true;
        }
        public static string Describe(OwnBoxSource source) => source switch {
            OwnBoxSource.MeshPoints => "fitted to the points that define this part's shape",
            OwnBoxSource.MeshBounds => "taken from this part's shape bounds",
            OwnBoxSource.BatchPoints => "fitted to this part's points in the combined drawing data",
            OwnBoxSource.BatchNotReadable => "taken from the game's world-aligned box because the combined drawing data can't be read",
            OwnBoxSource.BatchUnavailable =>
                "taken from the game's world-aligned box because this part's location in the combined drawing data is unavailable",
            _ => "not available",
        };
        public void Prune() {
            foreach (var gone in meshes.Keys.Where(key => key == null).ToArray()) meshes.Remove(gone);
            foreach (var gone in parts.Keys.Where(key => key == null).ToArray()) parts.Remove(gone);
            foreach (var gone in batchPoints.Keys.Where(key => key == null).ToArray()) {
                batchPoints.Remove(gone);
                batchOrder.Remove(gone);
            }
        }
        public void Clear() {
            meshes.Clear();
            parts.Clear();
            batchPoints.Clear();
            batchOrder.Clear();
        }
    }
}
