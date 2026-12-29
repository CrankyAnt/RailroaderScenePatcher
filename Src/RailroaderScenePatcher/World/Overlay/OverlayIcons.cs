// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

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

    internal void Clear() => mesh.Begin();

    internal void Add(HelperIcon icon, Vector2 center)
    {
        if (mesh.VertexCount >= 4 * MaximumIcons)
            return;
        var cells = IconSheet.Cells;
        var place = HelperIcons.Place(icon, center.x, center.y);
        mesh.Quad(
            Rect.MinMaxRect((float)place.X, (float)place.Y, (float)place.Right, (float)place.Bottom),
            Color.white,
            Rect.MinMaxRect(
                (float)cells[2 * (int)icon],
                IconSheet.Bottom,
                (float)cells[2 * (int)icon + 1],
                IconSheet.Top
            )
        );
    }

    internal void Apply()
    {
        mesh.End();
        if (mesh.Painted != IconSheet.Texture)
            mesh.SetMaterialDirty();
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

internal sealed class OverlayIconMesh : OverlayMesh
{
    internal Texture? Painted { get; private set; }
    public override Texture mainTexture => Painted = IconSheet.Texture;
}
