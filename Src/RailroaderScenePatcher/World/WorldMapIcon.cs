// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.World.Overlay;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // A station map icon in world space on the overlay canvas; Railroader draws it only on the map layer.
    // Shows the sprite's atlas rectangle and tint, never the native icon object itself.
    internal sealed class WorldMapIcon {
        readonly OverlayCanvas canvas;
        readonly RectTransform rect;
        readonly RawImage image;

        internal WorldMapIcon(OverlayCanvas canvas, RectTransform parent, string name) {
            this.canvas = canvas;
            rect = canvas.Child(parent, name);
            image = rect.gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
        }

        // False once the canvas it was made on is gone.
        internal bool On(OverlayCanvas surface) => canvas != null && ReferenceEquals(canvas, surface);

        // Shows the icon at a scene point, or hides it when off screen or when any covered rectangle overlaps it. Returns whether it shows.
        internal bool Show(GameObject icon, Vector3 scene, IReadOnlyList<Rect> covered) {
            var shown = Place(icon, scene, covered);
            if (rect.gameObject.activeSelf != shown) rect.gameObject.SetActive(shown);
            return shown;
        }

        internal void Hide() { if (rect.gameObject.activeSelf) rect.gameObject.SetActive(false); }

        bool Place(GameObject icon, Vector3 scene, IReadOnlyList<Rect> covered) {
            var camera = Camera.main;
            var source = Image(icon);
            if (camera == null || source == null) return false;
            var sprite = source.sprite;
            var area = sprite.textureRect;
            if (area.width <= 0 || area.height <= 0 || sprite.texture == null) return false;
            var clip = camera.projectionMatrix * camera.worldToCameraMatrix * new Vector4(scene.x, scene.y, scene.z, 1);
            var view = camera.pixelRect;
            var placed = StationMapIconRules.WorldIcon(new ClipPoint(clip.x, clip.y, clip.z, clip.w),
                ScreenRect.FromEdges(view.xMin, Screen.height - view.yMax, view.xMax, Screen.height - view.yMin), area.width / area.height);
            if (!placed.HasValue) return false;
            var screen = Rect.MinMaxRect((float)placed.Value.X, (float)placed.Value.Y, (float)placed.Value.Right, (float)placed.Value.Bottom);
            if (covered != null && covered.Any(r => r.Overlaps(screen))) return false;
            var texture = sprite.texture;
            var uv = new Rect(area.x / texture.width, area.y / texture.height, area.width / texture.width, area.height / texture.height);
            OverlayCanvas.Place(rect, screen);
            if (image.texture != texture) image.texture = texture;
            if (image.uvRect != uv) image.uvRect = uv;
            if (image.color != source.color) image.color = source.color;
            return true;
        }

        static Image Image(GameObject icon) =>
            icon == null ? null : icon.GetComponentsInChildren<Image>(true).FirstOrDefault(i => i != null && i.sprite != null);
    }
}
