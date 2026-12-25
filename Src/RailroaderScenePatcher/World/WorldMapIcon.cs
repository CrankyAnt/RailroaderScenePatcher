// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.World.Overlay;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.World;

internal sealed class WorldMapIcon
{
    readonly OverlayCanvas canvas;
    readonly RectTransform rect;
    readonly RawImage image;

    internal WorldMapIcon(OverlayCanvas canvas, RectTransform parent, string name)
    {
        this.canvas = canvas;
        rect = canvas.Child(parent, name);
        image = rect.gameObject.AddComponent<RawImage>();
        image.raycastTarget = false;
    }

    internal bool On(OverlayCanvas surface)
    {
        var drawn = canvas;
        return drawn != null && ReferenceEquals(drawn, surface);
    }

    internal bool Show(GameObject icon, Vector3 scene)
    {
        var shown = Place(icon, scene);
        if (rect.gameObject.activeSelf != shown)
            rect.gameObject.SetActive(shown);
        return shown;
    }

    internal void Hide()
    {
        if (rect.gameObject.activeSelf)
            rect.gameObject.SetActive(false);
    }

    bool Place(GameObject icon, Vector3 scene)
    {
        var camera = Camera.main;
        var source = Image(icon);
        if (camera == null || source == null)
            return false;
        var sprite = source.sprite;
        if (sprite == null)
            return false;
        var area = sprite.textureRect;
        var texture = sprite.texture;
        if (area.width <= 0 || area.height <= 0 || texture == null)
            return false;
        var clip = camera.projectionMatrix * camera.worldToCameraMatrix * new Vector4(scene.x, scene.y, scene.z, 1);
        var view = camera.pixelRect;
        var placed = StationMapIconRules.WorldIcon(
            new ClipPoint(clip.x, clip.y, clip.z, clip.w),
            ScreenRect.FromEdges(view.xMin, Screen.height - view.yMax, view.xMax, Screen.height - view.yMin),
            area.width / area.height
        );
        if (!placed.HasValue)
            return false;
        var screen = Rect.MinMaxRect(
            (float)placed.Value.X,
            (float)placed.Value.Y,
            (float)placed.Value.Right,
            (float)placed.Value.Bottom
        );
        var uv = new Rect(
            area.x / texture.width,
            area.y / texture.height,
            area.width / texture.width,
            area.height / texture.height
        );
        OverlayCanvas.Place(rect, screen);
        if (image.texture != texture)
            image.texture = texture;
        if (image.uvRect != uv)
            image.uvRect = uv;
        if (image.color != source.color)
            image.color = source.color;
        return true;
    }

    static Image? Image(GameObject icon) =>
        icon == null
            ? null
            : icon.GetComponentsInChildren<Image>(true).FirstOrDefault(i => i != null && i.sprite != null);
}
