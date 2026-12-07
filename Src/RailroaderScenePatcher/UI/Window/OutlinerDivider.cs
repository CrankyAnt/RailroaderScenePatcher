// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using UI.Builder;
using UI.Tooltips;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // The rule between the outliner and the inspector, which the user drags to resize the outliner.
    internal sealed class OutlinerDivider {
        internal const float Width = 6;

        readonly NativePresentation host;
        ColumnDivider drag;
        Func<float> wantedWidth;

        internal OutlinerDivider(NativePresentation host) {
            this.host = host;
        }

        // The column takes the wanted width, held between the minimum and the maximum; a drag reports its width as changed.
        internal void Add(
            UIPanelBuilder builder, LayoutElement column, float minimum, Func<float> maximum, Func<float> wanted, Action<float> changed) {
            var rule = builder.AddVRule().Width(Width);
            var uiLayer = LayerMask.NameToLayer("UI");
            if (uiLayer >= 0) rule.gameObject.layer = uiLayer;
            var image = rule.GetComponent<Image>();
            if (image != null) image.raycastTarget = true;
            drag = rule.gameObject.AddComponent<ColumnDivider>();
            drag.enabled = !host.RepairMode;
            drag.Column = column;
            drag.Minimum = minimum;
            drag.Maximum = maximum;
            drag.Changed = changed;
            wantedWidth = wanted;
            rule.Ensure<UITooltipProvider>().DynamicTooltipInfo = Tooltip;
        }

        internal void SetLocked(bool locked) {
            if (drag != null) drag.enabled = !locked;
        }

        // Brings the column back to the wanted width while the mouse button is up.
        internal void Tick() {
            var built = drag != null && drag.Column != null && wantedWidth != null;
            if (!host.IsOpen || !built || Input.GetMouseButton(0)) return;
            var wanted = wantedWidth();
            var most = drag.Maximum == null ? drag.Minimum : drag.Maximum();
            var width = Mathf.Clamp(wanted, drag.Minimum, Mathf.Max(drag.Minimum, most));
            var differs = Mathf.Abs(drag.Column.preferredWidth - width) > 0.5f;
            if (!differs) return;
            drag.Column.minWidth = width;
            drag.Column.preferredWidth = width;
        }

        TooltipInfo Tooltip() => new TooltipInfo("Outliner width", CommandBand.Tooltip("Drag to resize the outliner.", host.LockReason));
    }
}
