// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.World.Overlay;

internal sealed class OverlayShapes
{
    const int ChunkVertices = 60000;
    readonly OverlayCanvas canvas;
    readonly RectTransform parent;
    readonly bool merged;
    readonly List<OverlayMesh> chunks = new List<OverlayMesh>();
    int used;

    internal OverlayShapes(OverlayCanvas canvas, RectTransform parent, bool merged = false)
    {
        this.canvas = canvas;
        this.parent = parent;
        this.merged = merged;
    }

    internal void Clear()
    {
        foreach (var chunk in chunks)
            chunk.Begin();
        used = 0;
    }

    internal void Triangles(IReadOnlyList<ScreenTriangle> triangles, Color32 color)
    {
        for (var i = 0; i < triangles.Count; i++)
        {
            var triangle = triangles[i];
            Room(3).Triangle(ToVector(triangle.A), ToVector(triangle.B), ToVector(triangle.C), color);
        }
    }

    static Vector2 ToVector(ScreenPoint point) => new Vector2((float)point.X, (float)point.Y);

    internal void Quad(Rect screen, Color32 color) => Room(4).Quad(screen, color);

    internal void Apply()
    {
        foreach (var chunk in chunks)
            chunk.End();
    }

    OverlayMesh Room(int vertices)
    {
        if (used != 0 && chunks[used - 1].VertexCount + vertices <= ChunkVertices)
            return chunks[used - 1];
        if (used == chunks.Count)
        {
            var host = canvas.Child(parent, "Shapes").gameObject;
            var mesh = merged ? host.AddComponent<OverlayCoverage>() : host.AddComponent<OverlayMesh>();
            mesh.raycastTarget = false;
            mesh.transform.SetSiblingIndex(chunks.Count);
            chunks.Add(mesh);
        }
        return chunks[used++];
    }
}
