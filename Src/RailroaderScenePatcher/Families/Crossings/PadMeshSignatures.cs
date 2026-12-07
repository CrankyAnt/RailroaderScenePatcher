// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System;
using RailroaderScenePatcher.Railroader;
using Track;
using UnityEngine;

namespace RailroaderScenePatcher.Families.Crossings {
    // Content hash of a pad's generated renderers (vertex count, local vertices, bounds, position); null if ungenerated.
    internal sealed class PadMeshSignatures {
        // Cache renderer content signature by array reference (Generate always allocates a new array).
        sealed class Seen {
            internal Renderer[] Renderers;
            internal string Signature;
        }

        readonly ConditionalWeakTable<TrackCurveMeshBuilder, Seen> signatures = new ConditionalWeakTable<TrackCurveMeshBuilder, Seen>();
        readonly Func<object, double[]> position;

        // The position reads a renderer object in map coordinates.
        internal PadMeshSignatures(Func<object, double[]> position) {
            this.position = position;
        }

        internal string Of(TrackCurveMeshBuilder builder) {
            var generated = CrossingAccess.Renderers(builder);
            if (generated == null || generated.Length == 0) return null;
            var known = signatures.TryGetValue(builder, out var seen)
                && ReferenceEquals(seen.Renderers, generated)
                && generated.All(r => r != null);
            if (known) return seen.Signature;
            var signature = Compute(generated);
            signatures.Remove(builder);
            signatures.Add(builder, new Seen { Renderers = generated, Signature = signature });
            return signature;
        }

        string Compute(Renderer[] generated) {
            var text = new StringBuilder();
            foreach (var renderer in generated) AppendRenderer(text, renderer);
            return text.ToString();
        }

        void AppendRenderer(StringBuilder text, Renderer renderer) {
            if (renderer == null) throw new InvalidOperationException("A generated pad renderer was destroyed outside generation");
            var mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null) throw new InvalidOperationException("A generated pad renderer has no mesh");
            if (!mesh.isReadable) {
                throw new InvalidOperationException("The generated pad mesh is not readable; its geometry cannot be verified");
            }
            var hash = VertexHash(mesh.vertices);
            var at = position(renderer.gameObject);
            var bounds = mesh.bounds;
            var placed = new Vector3((float)at[0], (float)at[1], (float)at[2]);
            text.Append(mesh.vertexCount.ToString(CultureInfo.InvariantCulture))
                .Append(':').Append(hash.ToString("X16", CultureInfo.InvariantCulture))
                .Append(':').Append(Round(bounds.center))
                .Append(':').Append(Round(bounds.extents))
                .Append('@').Append(Round(placed))
                .Append(';');
        }

        // FNV-1a over the bytes of every vertex coordinate.
        static ulong VertexHash(Vector3[] vertices) {
            ulong hash = 14695981039346656037UL;
            foreach (var v in vertices) {
                foreach (var f in new[] { v.x, v.y, v.z }) {
                    foreach (var b in BitConverter.GetBytes(f)) {
                        hash ^= b;
                        hash *= 1099511628211UL;
                    }
                }
            }
            return hash;
        }

        static string Round(Vector3 v) {
            var parts = new[] { v.x, v.y, v.z }.Select(x => Math.Round(x, 2).ToString("0.00", CultureInfo.InvariantCulture));
            return String.Join(",", parts);
        }
    }
}
