// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.IO;
using RailroaderScenePatcher.Railroader;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // The entry button's icon, read from the mod folder and framed like the game's own button bar icons.
    internal sealed class EntryIcon {
        // The share of a native icon's sprite that its drawing fills.
        const float NativeFill = 118f / 128f;
        // The share of a native icon's sprite that stays empty below its drawing.
        const float NativeBottomMargin = 1.4f / 32f;
        const byte LeastVisibleAlpha = 9;

        Texture2D texture;

        internal Sprite Sprite { get; private set; }

        static string FilePath {
            get {
                var modFolder = Path.GetDirectoryName(typeof(EntryIcon).Assembly.Location) ?? "";
                return Path.Combine(modFolder, "Icons", "SceneWrench.png");
            }
        }

        internal void Load() {
            var bytes = File.ReadAllBytes(FilePath);
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) {
                name = "CrankyAnt Scene Patcher icon",
                hideFlags = HideFlags.DontSave,
            };
            if (!UiAccess.LoadImage(texture, bytes, false)) throw new InvalidOperationException("the patcher couldn't read the icon");
            Sprite = Sprite.Create(texture, Frame(texture), new Vector2(0.5f, 0.5f), 100f);
            Sprite.name = texture.name;
            Sprite.hideFlags = HideFlags.DontSave;
        }

        internal void Destroy() {
            if (Sprite != null) UnityEngine.Object.Destroy(Sprite);
            if (texture != null) UnityEngine.Object.Destroy(texture);
            Sprite = null;
            texture = null;
        }

        // The square part of the texture to show: the drawing with the native margins, as far as the texture has room for them.
        static Rect Frame(Texture2D texture) {
            var width = texture.width;
            var height = texture.height;
            if (!TryFindDrawing(texture, out var drawing)) return new Rect(0, 0, width, height);
            float drawingSide = Mathf.Max(drawing.width, drawing.height);
            var centerX = (drawing.xMin + drawing.xMax) * 0.5f;
            var centerY = (drawing.yMin + drawing.yMax) * 0.5f;
            var roomAroundCenter = 2 * Mathf.Min(Mathf.Min(centerX, width - centerX), Mathf.Min(centerY, height - centerY));
            var side = Mathf.Max(drawingSide, Mathf.Min(drawingSide / NativeFill, roomAroundCenter));
            var bottom = Mathf.Max(0, drawing.yMin - NativeBottomMargin * side);
            side = Mathf.Max(drawingSide, Mathf.Min(side, height - bottom));
            var left = Mathf.Clamp(centerX - side * 0.5f, 0, Mathf.Max(0, width - side));
            return new Rect(left, bottom, Mathf.Min(side, width), Mathf.Min(side, height - bottom));
        }

        // The smallest pixel box around every visible pixel.
        static bool TryFindDrawing(Texture2D texture, out RectInt drawing) {
            var width = texture.width;
            var height = texture.height;
            var minX = width;
            var minY = height;
            var maxX = -1;
            var maxY = -1;
            var pixels = texture.GetPixels32();
            for (var y = 0; y < height; y++) {
                for (var x = 0; x < width; x++) {
                    if (pixels[y * width + x].a < LeastVisibleAlpha) continue;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
            drawing = new RectInt(minX, minY, maxX - minX + 1, maxY - minY + 1);
            return maxX >= 0;
        }
    }
}
