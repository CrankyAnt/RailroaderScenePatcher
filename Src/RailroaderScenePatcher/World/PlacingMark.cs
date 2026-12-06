// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.World.Overlay;
using TMPro;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // Duplicate's pointer mark on the overlay canvas, bottom first: station icon ghost, amber crosshair, dark box, instruction.
    internal sealed class PlacingMark {
        static readonly Color Amber = new Color(1f, .82f, .2f, 1f);
        static readonly Color Backing = new Color(.106f, .098f, .086f, .92f);
        readonly OverlayCanvas canvas;
        readonly RectTransform[] strokes = new RectTransform[4];
        readonly RectTransform box;
        readonly TextMeshProUGUI caption;
        internal WorldMapIcon Ghost { get; }

        internal PlacingMark(OverlayCanvas canvas, RectTransform parent) {
            this.canvas = canvas;
            var root = canvas.Child(parent, "Placing mark");
            Ghost = new WorldMapIcon(canvas, root, "Ghost icon");
            for (var i = 0; i < strokes.Length; i++) strokes[i] = Fill(canvas.Child(root, "Stroke"), Amber);
            box = Fill(canvas.Child(root, "Backing"), Backing);
            caption = canvas.AddText(root, "Instruction", DuplicateState.PointerFontSize);
            caption.color = Color.white;
            caption.alignment = TextAlignmentOptions.Left;
            caption.textWrappingMode = TextWrappingModes.NoWrap;
        }

        static RectTransform Fill(RectTransform target, Color color) {
            var image = target.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return target;
        }

        // False once the canvas it was made on is gone.
        internal bool On(OverlayCanvas surface) => canvas != null && ReferenceEquals(canvas, surface);

        internal (double Width, double Height) Measure(string text, int fontSize) {
            var size = canvas.TextSize(text, fontSize, 0);
            return (size.x, size.y);
        }

        // pointer is in top-left screen pixels; mark is the layout DuplicateState.PointerMark made for it.
        internal void Set(Vector2 pointer, DuplicateState.PointerMarkLayout mark, string text) {
            float gap = (float)mark.CrossGap, arm = (float)mark.CrossArm, thick = (float)mark.CrossThickness;
            OverlayCanvas.Place(strokes[0], new Rect(pointer.x - gap - arm, pointer.y - thick / 2, arm, thick));
            OverlayCanvas.Place(strokes[1], new Rect(pointer.x + gap, pointer.y - thick / 2, arm, thick));
            OverlayCanvas.Place(strokes[2], new Rect(pointer.x - thick / 2, pointer.y - gap - arm, thick, arm));
            OverlayCanvas.Place(strokes[3], new Rect(pointer.x - thick / 2, pointer.y + gap, thick, arm));
            OverlayCanvas.Place(box, Of(mark.Box));
            OverlayCanvas.Place(caption.rectTransform, Of(mark.Label));
            if (caption.fontSize != mark.FontSize) caption.fontSize = mark.FontSize;
            if (caption.text != text) caption.text = text;
        }

        static Rect Of(double[] r) => new Rect((float)r[0], (float)r[1], (float)r[2], (float)r[3]);
    }
}
