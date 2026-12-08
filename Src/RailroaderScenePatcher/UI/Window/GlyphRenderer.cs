// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // Draws a white glyph into a square sprite. The caller tints the sprite and destroys it and its texture.
    internal static class GlyphRenderer {
        // The glyph is every point that covers answers true for. Each pixel is sampled samples by samples times, and
        // the share of its samples inside the glyph becomes its opacity, which smooths the glyph's edge.
        internal static Sprite DrawSquare(string name, int size, int samples, Func<Vector2, bool> covers, out Texture2D texture) {
            texture = new Texture2D(size, size, TextureFormat.RGBA32, false) {
                name = name,
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
            };
            var pixels = new Color32[size * size];
            var samplesPerPixel = samples * samples;
            for (var y = 0; y < size; y++) {
                for (var x = 0; x < size; x++) {
                    var covered = 0;
                    for (var sampleY = 0; sampleY < samples; sampleY++) {
                        for (var sampleX = 0; sampleX < samples; sampleX++) {
                            var point = new Vector2(x + (sampleX + 0.5f) / samples, y + (sampleY + 0.5f) / samples);
                            if (covers(point)) covered++;
                        }
                    }
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255 * covered / samplesPerPixel));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            var sprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = name;
            sprite.hideFlags = HideFlags.DontSave;
            return sprite;
        }
    }
}
