// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Railroader;
using UI.Builder;
using UnityEngine;
using TooltipProvider = UI.Tooltips.UITooltipProvider;

namespace RailroaderScenePatcher.UI.Outliner {
    // Holds back the outliner rows' tooltips: while the game shows tooltips at once, a row's tooltip appears only after
    // the pointer rests on that row, so moving over the list doesn't flash a tooltip for each row it passes.
    internal sealed class OutlineTooltipDelay : MonoBehaviour {
        const float Wait = 0.45f, Gap = 0.25f;
        static TooltipProvider current;
        static string currentTitle;
        static float since, lastAsked;
        readonly HashSet<TooltipProvider> wrapped = new HashSet<TooltipProvider>();
        float nextScan;

        void LateUpdate() {
            if (Time.unscaledTime < nextScan) return;
            nextScan = Time.unscaledTime + 0.2f;
            foreach (var provider in GetComponentsInChildren<TooltipProvider>(true)) {
                if (provider == null || !wrapped.Add(provider)) continue;
                provider.DynamicTooltipInfo = () => Ask(provider);
            }
        }

        static bool ShowsAtOnce() {
            try { return UiAccess.HasLastShownTooltip(global::UI.Tooltips.UITooltipController.Shared); }
            catch (Exception) { return false; }
        }

        static TooltipInfo Ask(TooltipProvider row) {
            var title = row.Title;
            if (String.IsNullOrEmpty(title)) return TooltipInfo.Empty;
            var now = Time.realtimeSinceStartup;
            if (!ReferenceEquals(current, row) || currentTitle != title || now - lastAsked > Gap) {
                current = row;
                currentTitle = title;
                since = now;
            }
            lastAsked = now;
            return !ShowsAtOnce() || now - since >= Wait ? Shown(title) : TooltipInfo.Empty;
        }

        // The game's tooltip box fits and wraps only its text, so a long line in the title runs past the box edge.
        // The first line, the name, stays the title, and the other lines become the text.
        static TooltipInfo Shown(string tooltip) {
            var lineEnd = tooltip.IndexOf('\n');
            if (lineEnd < 0) return new TooltipInfo(tooltip, String.Empty);
            return new TooltipInfo(tooltip.Substring(0, lineEnd), tooltip.Substring(lineEnd + 1));
        }
    }
}
