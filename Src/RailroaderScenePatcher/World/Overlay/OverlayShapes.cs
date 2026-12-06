// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.World.Overlay {
    // Flat coloured triangles and rectangles of one layer, in top-left screen pixels and painted in the order added.
    // Each frame: Clear, add, Apply.
    internal sealed class OverlayShapes {
        // A canvas mesh holds fewer than 65536 vertices.
        const int ChunkVertices = 60000;
        readonly OverlayCanvas canvas;
        readonly RectTransform parent;
        readonly List<OverlayMesh> chunks = new List<OverlayMesh>();
        int used;

        internal OverlayShapes(OverlayCanvas canvas, RectTransform parent) { this.canvas = canvas; this.parent = parent; }

        internal void Clear() {
            foreach (var chunk in chunks) { chunk.Vertices.Clear(); chunk.Indices.Clear(); }
            used = 0;
        }

        internal void Triangle(Vector2 a, Vector2 b, Vector2 c, Color32 color) {
            var chunk = Room(3);
            var first = chunk.Vertices.Count;
            Add(chunk, a, color); Add(chunk, b, color); Add(chunk, c, color);
            chunk.Indices.Add(first); chunk.Indices.Add(first + 1); chunk.Indices.Add(first + 2);
        }

        internal void Quad(Rect screen, Color32 color) {
            var chunk = Room(4);
            var first = chunk.Vertices.Count;
            Add(chunk, new Vector2(screen.xMin, screen.yMin), color); Add(chunk, new Vector2(screen.xMax, screen.yMin), color);
            Add(chunk, new Vector2(screen.xMax, screen.yMax), color); Add(chunk, new Vector2(screen.xMin, screen.yMax), color);
            chunk.Indices.Add(first); chunk.Indices.Add(first + 1); chunk.Indices.Add(first + 2);
            chunk.Indices.Add(first); chunk.Indices.Add(first + 2); chunk.Indices.Add(first + 3);
        }

        internal void Apply() {
            foreach (var chunk in chunks) chunk.SetVerticesDirty();
        }

        OverlayMesh Room(int vertices) {
            if (used != 0 && chunks[used - 1].Vertices.Count + vertices <= ChunkVertices) return chunks[used - 1];
            if (used == chunks.Count) {
                var mesh = canvas.Child(parent, "Shapes").gameObject.AddComponent<OverlayMesh>();
                mesh.raycastTarget = false;
                // Shapes stay below the layer's pooled views, later chunks above earlier ones.
                mesh.transform.SetSiblingIndex(chunks.Count);
                chunks.Add(mesh);
            }
            return chunks[used++];
        }

        static void Add(OverlayMesh chunk, Vector2 screen, Color32 color) {
            var vertex = UIVertex.simpleVert;
            vertex.position = OverlayCanvas.ToCanvas(screen);
            vertex.color = color;
            chunk.Vertices.Add(vertex);
        }
    }

    // Canvas graphic that paints the vertex stream its OverlayShapes filled.
    internal sealed class OverlayMesh : Graphic {
        internal readonly List<UIVertex> Vertices = new List<UIVertex>();
        internal readonly List<int> Indices = new List<int>();
        protected override void OnPopulateMesh(VertexHelper vh) {
            vh.Clear();
            if (Indices.Count != 0) vh.AddUIVertexStream(Vertices, Indices);
        }
    }
}
