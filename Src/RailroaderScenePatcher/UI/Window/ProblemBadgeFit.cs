// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using TMPro;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // Keeps a one-line badge label whole: it shows the full badges while they fit the label's width,
    // and otherwise the badges with the problem count as a number only.
    internal sealed class ProblemBadgeFit : MonoBehaviour {
        TMP_Text text;
        RectTransform rect;
        string full;
        string shortened;
        float measuredWidth = -1f;

        internal static void Attach(RectTransform line, string full, string shortened) {
            if (full == shortened) return;
            var text = line.GetComponent<TMP_Text>() ?? line.GetComponentInChildren<TMP_Text>(true);
            if (text == null) return;
            var fit = line.Ensure<ProblemBadgeFit>();
            fit.text = text;
            fit.rect = line;
            fit.full = full;
            fit.shortened = shortened;
        }

        void LateUpdate() {
            if (text == null || rect == null) return;
            var width = rect.rect.width;
            if (width <= 0f || Mathf.Abs(width - measuredWidth) < 0.5f) return;
            measuredWidth = width;
            var fits = text.GetPreferredValues(full).x <= width;
            text.text = fits ? full : shortened;
        }
    }
}
