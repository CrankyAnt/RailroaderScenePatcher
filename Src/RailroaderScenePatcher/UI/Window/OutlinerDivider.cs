// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using UI.Builder;
using UI.Tooltips;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // The rule between the outliner and the inspector, which the user drags to resize the outliner.
    internal sealed class OutlinerDivider {
        internal const float Width = 6;

        readonly NativePresentation presentation;
        ColumnDivider drag;
        Func<float> wantedWidth;

        internal OutlinerDivider(NativePresentation presentation) {
            this.presentation = presentation;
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
            drag.enabled = !presentation.RepairMode;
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
            if (!presentation.IsOpen || !built || Input.GetMouseButton(0)) return;
            var wanted = wantedWidth();
            var most = drag.Maximum == null ? drag.Minimum : drag.Maximum();
            var width = Mathf.Clamp(wanted, drag.Minimum, Mathf.Max(drag.Minimum, most));
            var differs = Mathf.Abs(drag.Column.preferredWidth - width) > 0.5f;
            if (!differs) return;
            drag.Column.minWidth = width;
            drag.Column.preferredWidth = width;
        }

        TooltipInfo Tooltip() {
            return new TooltipInfo("Outliner width", CommandBand.Tooltip("Drag to resize the outliner.", presentation.LockReason));
        }
    }

    // The drag itself: the column's width follows the pointer between the minimum and the maximum.
    internal sealed class ColumnDivider : MonoBehaviour, IBeginDragHandler, IDragHandler {
        internal LayoutElement Column;
        internal float Minimum;
        internal Func<float> Maximum;
        internal Action<float> Changed;
        float start;

        public void OnBeginDrag(PointerEventData data) {
            start = Column == null ? 0 : Column.preferredWidth;
        }

        public void OnDrag(PointerEventData data) {
            if (Column == null) return;
            var canvas = GetComponentInParent<Canvas>();
            var scale = canvas == null || canvas.scaleFactor <= 0 ? 1 : canvas.scaleFactor;
            var dragged = (data.position.x - data.pressPosition.x) / scale;
            var most = Mathf.Max(Minimum, Maximum == null ? Minimum : Maximum());
            var width = Mathf.Clamp(start + dragged, Minimum, most);
            Column.minWidth = width;
            Column.preferredWidth = width;
            Changed?.Invoke(width);
        }
    }
}
