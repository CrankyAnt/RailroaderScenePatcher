// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using TMPro;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.World.Overlay {
    // Wrapped world label on a dark backing with a coloured stripe along its left edge.
    internal sealed class OverlayLabel : IOverlayView {
        const float FontSize = 16, PadX = 8, PadY = 5, StripeWidth = 3;
        static readonly Color Backing = new Color(.106f, .098f, .086f, 1f);
        static readonly Color Ink = new Color(.8156863f, .7950737f, .746353f, 1f);
        readonly RectTransform rect;
        readonly Image stripe;
        readonly TextMeshProUGUI caption;
        string shown;
        public GameObject Root { get; }

        internal OverlayLabel(OverlayCanvas canvas, RectTransform parent) {
            rect = canvas.Child(parent, "Label");
            Root = rect.gameObject;
            Fill(rect, Backing);
            var edge = canvas.Child(rect, "Stripe");
            edge.anchorMax = new Vector2(0, 1);
            edge.sizeDelta = new Vector2(StripeWidth, 0);
            stripe = Fill(edge, Color.white);
            caption = canvas.AddText(rect, "Text", FontSize);
            caption.color = Ink;
            caption.rectTransform.offsetMin = new Vector2(PadX, PadY);
            caption.rectTransform.offsetMax = new Vector2(-PadX, -PadY);
        }

        static Image Fill(RectTransform target, Color color) {
            var image = target.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        internal void Set(Rect screen, Color stripeColor, string text) {
            OverlayCanvas.Place(rect, screen);
            if (stripe.color != stripeColor) stripe.color = stripeColor;
            if (shown == text) return;
            shown = text;
            caption.text = text;
        }

        // Label size for text: as wide as its longest line up to maximumWidth, wrapped below that.
        internal static Vector2 Size(OverlayCanvas canvas, string text, float maximumWidth) {
            var width = Mathf.Min(maximumWidth, Mathf.Ceil(canvas.TextSize(text, FontSize, 0).x + 2 * PadX + .5f));
            var inner = Mathf.Max(1, width - 2 * PadX);
            return new Vector2(width, Mathf.Ceil(canvas.TextSize(text, FontSize, inner).y + 2 * PadY));
        }
    }
}
