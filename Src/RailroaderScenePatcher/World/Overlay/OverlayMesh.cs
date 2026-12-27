// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.World.Overlay;

internal class OverlayMesh : Graphic
{
    Vector3[] positions = new Vector3[64];
    Color32[] colors = new Color32[64];
    Vector2[] coordinates = new Vector2[64];
    int[] indices = new int[96];
    int usedVertices,
        usedIndices,
        keptVertices,
        keptIndices;
    bool changed;

    internal int VertexCount => usedVertices;

    internal void Begin()
    {
        usedVertices = usedIndices = 0;
    }

    internal void Triangle(Vector2 a, Vector2 b, Vector2 c, Color32 color)
    {
        var first = usedVertices;
        Vertex(a, color, default);
        Vertex(b, color, default);
        Vertex(c, color, default);
        Face(first, first + 1, first + 2);
    }

    bool IsAt(int vertex, Vector2 place) => positions[vertex].x == place.x && positions[vertex].y == place.y;

    internal void Quad(Rect screen, Color32 color, Rect sheet = default)
    {
        var first = usedVertices;
        Vertex(new Vector2(screen.xMin, screen.yMin), color, new Vector2(sheet.xMin, sheet.yMax));
        Vertex(new Vector2(screen.xMax, screen.yMin), color, new Vector2(sheet.xMax, sheet.yMax));
        Vertex(new Vector2(screen.xMax, screen.yMax), color, new Vector2(sheet.xMax, sheet.yMin));
        Vertex(new Vector2(screen.xMin, screen.yMax), color, new Vector2(sheet.xMin, sheet.yMin));
        Face(first, first + 1, first + 2);
        Face(first, first + 2, first + 3);
    }

    internal void End()
    {
        if (changed || usedVertices != keptVertices || usedIndices != keptIndices)
            SetVerticesDirty();
        keptVertices = usedVertices;
        keptIndices = usedIndices;
        changed = false;
    }

    void Vertex(Vector2 screen, Color32 color, Vector2 coordinate)
    {
        var at = usedVertices++;
        if (at == positions.Length)
        {
            Array.Resize(ref positions, 2 * at);
            Array.Resize(ref colors, 2 * at);
            Array.Resize(ref coordinates, 2 * at);
        }
        var place = OverlayCanvas.ToCanvas(screen);
        if (
            !changed
            && at < keptVertices
            && IsAt(at, place)
            && Same(colors[at], color)
            && coordinates[at].Equals(coordinate)
        )
            return;
        changed = true;
        positions[at] = place;
        colors[at] = color;
        coordinates[at] = coordinate;
    }

    static bool Same(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;

    void Face(int a, int b, int c)
    {
        var at = usedIndices;
        usedIndices += 3;
        if (usedIndices > indices.Length)
            Array.Resize(ref indices, 2 * indices.Length);
        if (!changed && usedIndices <= keptIndices && indices[at] == a && indices[at + 1] == b && indices[at + 2] == c)
            return;
        changed = true;
        indices[at] = a;
        indices[at + 1] = b;
        indices[at + 2] = c;
    }

    protected override void UpdateGeometry()
    {
        var mesh = workerMesh;
        mesh.Clear();
        mesh.SetVertices(positions, 0, keptVertices);
        mesh.SetColors(colors, 0, keptVertices);
        mesh.SetUVs(0, coordinates, 0, keptVertices);
        mesh.SetTriangles(indices, 0, keptIndices, 0);
        canvasRenderer.SetMesh(mesh);
    }
}
