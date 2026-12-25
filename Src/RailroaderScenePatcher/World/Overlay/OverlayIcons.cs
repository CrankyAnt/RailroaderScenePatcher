// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.World.Overlay;

internal sealed class OverlayIcons
{
    const int MaximumIcons = 15000;
    readonly OverlayIconMesh mesh;

    internal OverlayIcons(OverlayCanvas canvas, RectTransform parent)
    {
        mesh = canvas.Child(parent, "Helper icons").gameObject.AddComponent<OverlayIconMesh>();
        mesh.raycastTarget = false;
    }

    internal void Clear()
    {
        mesh.Vertices.Clear();
        mesh.Indices.Clear();
    }

    internal void Add(HelperIcon icon, Vector2 center)
    {
        if (mesh.Vertices.Count >= 4 * MaximumIcons)
            return;
        var cells = IconSheet.Cells;
        var place = HelperIcons.Place(icon, center.x, center.y);
        float left = (float)place.X,
            top = (float)place.Y,
            right = (float)place.Right,
            bottom = (float)place.Bottom;
        float u0 = (float)cells[2 * (int)icon],
            u1 = (float)cells[2 * (int)icon + 1],
            v0 = IconSheet.Bottom,
            v1 = IconSheet.Top;
        var first = mesh.Vertices.Count;
        Add(new Vector2(left, top), new Vector2(u0, v1));
        Add(new Vector2(right, top), new Vector2(u1, v1));
        Add(new Vector2(right, bottom), new Vector2(u1, v0));
        Add(new Vector2(left, bottom), new Vector2(u0, v0));
        mesh.Indices.Add(first);
        mesh.Indices.Add(first + 1);
        mesh.Indices.Add(first + 2);
        mesh.Indices.Add(first);
        mesh.Indices.Add(first + 2);
        mesh.Indices.Add(first + 3);
    }

    internal void Apply()
    {
        mesh.SetVerticesDirty();
        if (mesh.Painted != IconSheet.Texture)
            mesh.SetMaterialDirty();
    }

    void Add(Vector2 screen, Vector2 uv)
    {
        var vertex = UIVertex.simpleVert;
        vertex.position = OverlayCanvas.ToCanvas(screen);
        vertex.color = Color.white;
        vertex.uv0 = uv;
        mesh.Vertices.Add(vertex);
    }
}

internal static class IconSheet
{
    const int Scale = 2;
    static Texture2D? texture;
    static double[] cells = Array.Empty<double>();
    internal static float Bottom { get; private set; }
    internal static float Top { get; private set; }

    internal static double[] Cells
    {
        get
        {
            Ensure();
            return cells;
        }
    }
    internal static Texture2D Texture => Ensure();

    static Texture2D Ensure()
    {
        var known = texture;
        if (known != null)
            return known;
        var pixels = HelperIcons.Sheet(Scale, out var width, out var height, out cells);
        var made = new Texture2D(width, height, TextureFormat.RGBA32, true)
        {
            name = "Scene Patcher helper icons",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            hideFlags = HideFlags.HideAndDontSave,
        };
        texture = made;
        var colors = new Color32[width * height];
        for (var i = 0; i < colors.Length; i++)
            colors[i] = new Color32(pixels[4 * i], pixels[4 * i + 1], pixels[4 * i + 2], pixels[4 * i + 3]);
        made.SetPixels32(colors);
        made.Apply(true, true);
        var pad = (height - HelperIcons.Height * Scale) / 2;
        Bottom = (float)(pad / height);
        Top = (float)(1 - pad / height);
        return made;
    }
}

internal sealed class OverlayIconMesh : Graphic
{
    internal readonly List<UIVertex> Vertices = new List<UIVertex>();
    internal readonly List<int> Indices = new List<int>();
    internal Texture? Painted { get; private set; }
    public override Texture mainTexture => Painted = IconSheet.Texture;

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (Indices.Count != 0)
            vh.AddUIVertexStream(Vertices, Indices);
    }
}
