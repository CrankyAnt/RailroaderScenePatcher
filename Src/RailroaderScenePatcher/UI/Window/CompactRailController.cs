// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using UI.Tooltips;
using UI.Windows;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // Compact side-rail mode and post-release window moves for NativePresentation.
    internal sealed class CompactRailController {
        readonly NativePresentation host;
        internal bool Compact { get; private set; }
        internal bool OutlinerShown { get; private set; } = true;
        internal int OutlinerRows { get; private set; } = CompactRail.OutlinerRows;
        internal float OutlinerHeight => OutlinerRows * CompactRail.OutlinerRow;
        internal RectTransform TitleIcon { get; private set; }
        internal Action<string> Switched;

        readonly RailPlacement railPlace = new RailPlacement();
        float expandedHeight, collapsedHeight, compactScale;
        Sprite compactSprite, fullSprite;
        Texture2D compactTexture, fullTexture;
        Image compactGlyph;
        PanelPlacement.Area fullCanvas;
        readonly FullWindowRecord fullRecord = new FullWindowRecord();
        Vector2 fullResizerMinimum;
        global::UI.Common.PanelResizer resizer;
        Action deferredMove;
        readonly AfterRelease afterRelease = new AfterRelease();
        readonly AfterRelease secondaryReset = new AfterRelease();
        ScrollRect trimmedOutlinerView;
        Vector2 outlinerViewportBase;
        float outlinerSnappedOffset;

        internal CompactRailController(NativePresentation host) { this.host = host; }
        internal bool HasDraggedRail => railPlace.Dragged != null;

        internal void AddTitleIcon() {
            var icon = new TitleBarIcon {
                Name = "CrankyAnt Scene Patcher compact window",
                ProblemLabel = "Compact window",
                Sprite = ModeGlyph(true),
                Click = Toggle,
                Tooltip = ModeTooltip,
            };
            TitleIcon = host.TitleBar.TryAddIcon(icon, out compactGlyph);
        }

        TooltipInfo ModeTooltip() {
            var title = Compact ? "Full window" : "Compact window";
            var description = Compact ? "Show the full window again." : "Switch to the compact side rail.";
            return new TooltipInfo(title, CommandBand.Tooltip(description, host.LockReason));
        }

        Sprite ModeGlyph(bool toCompact) {
            if (toCompact && compactSprite != null) return compactSprite;
            if (!toCompact && fullSprite != null) return fullSprite;
            const float size = 56, stroke = 8, outwardArm = 22, inwardElbow = 24;
            Func<Vector2, bool> covers = point => {
                float u = Mathf.Min(point.x, size - point.x), v = Mathf.Min(point.y, size - point.y);
                if (!toCompact) return (u <= stroke && v <= outwardArm) || (v <= stroke && u <= outwardArm);
                return (u >= inwardElbow - stroke && u <= inwardElbow && v <= inwardElbow) || (v >= inwardElbow - stroke && v <= inwardElbow && u <= inwardElbow);
            };
            if (toCompact) return compactSprite = GlyphRenderer.DrawSquare("CrankyAnt Scene Patcher compact glyph", 56, 3, covers, out compactTexture);
            return fullSprite = GlyphRenderer.DrawSquare("CrankyAnt Scene Patcher full window glyph", 56, 3, covers, out fullTexture);
        }

        internal void Defer(Action move) { deferredMove = move; afterRelease.Request(); }

        internal void Toggle() {
            if (host.Disposed || !host.IsOpen || host.RepairMode || afterRelease.Pending) return;
            Defer(() => {
                if (host.Disposed || !host.IsOpen || host.RepairMode) return;
                if (Compact) Exit(); else Enter();
                Switched?.Invoke(State());
            });
        }

        internal void ToggleOutliner() {
            if (host.Disposed || !Compact || !host.IsOpen) return;
            var current = host.PanelBounds;
            if (current.height > 0) {
                if (OutlinerShown) expandedHeight = current.height;
                else collapsedHeight = current.height;
            }
            OutlinerShown = !OutlinerShown;
            if (resizer != null) { try { resizer.minSize = MinimumSize(); } catch { } }
            var frame = WindowGeometry.WindowFrame(host.MainWindow.NativeWindow);
            var targetHeight = OutlinerShown
                ? (expandedHeight > 0 ? expandedHeight : DefaultHeight(true, frame.y))
                : (collapsedHeight > 0 ? collapsedHeight : DefaultHeight(false, frame.y));
            targetHeight = Mathf.Clamp(targetHeight, MinimumSize().y * host.Layout.Scale, Screen.height);
            var width = current.width > 0 ? Mathf.Min(current.width, Screen.width) : Mathf.Min((CompactRail.Width + frame.x) * host.Layout.Scale, Screen.width);
            var x = current.width > 0 ? Mathf.Clamp(current.x, 0, Mathf.Max(0, Screen.width - width)) : Mathf.Max(0, Screen.width - width);
            var anchorBottom = current.height <= 0 || current.yMax >= Screen.height * 0.5f;
            var y = Mathf.Clamp(anchorBottom ? current.yMax - targetHeight : current.y, 0, Mathf.Max(0, Screen.height - targetHeight));
            PlaceRect(new Rect(x, y, width, targetHeight));
            host.RequestRefresh();
            Switched?.Invoke(State() + "; reason=" + (OutlinerShown ? "show outliner" : "hide outliner"));
        }

        void Enter() {
            host.ClearFocus();
            fullCanvas = CompactRail.ToCanvas(WindowGeometry.ToArea(host.PanelBounds), host.Layout.Scale);
            string record;
            try { record = Game.GlobalPreferences.GetString("window." + ScenePatchWindow.WindowIdentifier); } catch { record = null; }
            fullRecord.Keep(record);
            try {
                resizer = host.MainWindow.GetComponentInChildren<global::UI.Common.PanelResizer>(true);
                if (resizer != null) { fullResizerMinimum = resizer.minSize; resizer.minSize = MinimumSize(); }
            } catch { resizer = null; }
            Compact = true;
            host.Help.Close();
            PlaceDefaultOrDragged();
            if (compactGlyph != null) compactGlyph.sprite = ModeGlyph(false);
            host.RequestRefresh();
        }

        void NoticeDrag() {
            var bounds = host.PanelBounds;
            if (!railPlace.Observe(WindowGeometry.ToArea(bounds), host.Layout.Scale, Input.GetMouseButton(0))) return;
            if (OutlinerShown) expandedHeight = bounds.height;
            else collapsedHeight = bounds.height;
        }

        internal void Exit() {
            NoticeDrag();
            host.ClearFocus();
            Compact = false;
            if (resizer != null) { try { resizer.minSize = fullResizerMinimum; } catch { } resizer = null; }
            if (fullCanvas.Width > 0 && fullCanvas.Height > 0) {
                var place = CompactRail.RestoredFull(fullCanvas, host.Layout.Scale, ScenePatchWindow.MinimumWidth, ScenePatchWindow.MinimumHeight, Screen.width, Screen.height);
                WindowGeometry.Place((RectTransform)host.MainWindow.transform, WindowGeometry.FromArea(place));
            }
            RestoreFullRecord();
            ResetSecondaryWindows();
            if (compactGlyph != null) compactGlyph.sprite = ModeGlyph(true);
            host.WorldUi.Invalidate();
            host.RequestRefresh();
        }

        internal void ForgetLayout() {
            railPlace.Forget();
            expandedHeight = collapsedHeight = 0;
            OutlinerShown = true;
        }

        internal void ClampLayout() {
            if (compactScale != host.Layout.Scale) {
                var ratio = compactScale > 0 ? host.Layout.Scale / compactScale : 1;
                expandedHeight *= ratio; collapsedHeight *= ratio;
                var least = MinimumSize() * host.Layout.Scale;
                var kept = railPlace.AfterScaleChange(host.Layout.Scale, least.x, least.y, Screen.width, Screen.height);
                if (kept is PanelPlacement.Area dragged) { compactScale = host.Layout.Scale; PlaceRect(WindowGeometry.FromArea(dragged)); }
                else PlaceDefaultOrDragged();
                Switched?.Invoke(State() + "; reason=ui scale");
                return;
            }
            var current = host.PanelBounds;
            if (current.width <= 0 || current.height <= 0) return;
            var within = PanelPlacement.Within(WindowGeometry.ToArea(current), Screen.width, Screen.height);
            if (within == null) { PlaceDefaultOrDragged(); return; }
            var inside = within.Value;
            if (Mathf.Abs(inside.X - current.x) <= 0.5f && Mathf.Abs(inside.Y - current.y) <= 0.5f &&
                Mathf.Abs(inside.Width - current.width) <= 0.5f && Mathf.Abs(inside.Height - current.height) <= 0.5f) return;
            PlaceRect(WindowGeometry.FromArea(inside));
        }

        void RestoreFullRecord() {
            try {
                var key = "window." + ScenePatchWindow.WindowIdentifier;
                var rewrite = fullRecord.Rewrite(Game.GlobalPreferences.GetString(key));
                if (rewrite != null) Game.GlobalPreferences.SetString(key, rewrite);
            } catch { }
        }

        internal void Tick() {
            var buttonDown = Input.GetMouseButton(0);
            if (afterRelease.Tick(buttonDown)) { var move = deferredMove; deferredMove = null; move?.Invoke(); }
            if (secondaryReset.Tick(buttonDown)) host.PlaceSecondaryWindowsBeside();
            if (!Compact) return;
            if (!host.IsOpen) { Exit(); Switched?.Invoke(State() + "; reason=closed elsewhere"); return; }
            RestoreFullRecord();
            if (compactScale == host.Layout.Scale) NoticeDrag();
            FollowOutlinerRows();
            TrimOutlinerToWholeRows();
        }

        internal void ResetSecondaryWindows() {
            try { Game.GlobalPreferences.SetString("window." + SessionDetailsWindow.WindowIdentifier, ""); } catch { }
            host.Details.ForgetPlace();
            secondaryReset.Request();
        }

        void FollowOutlinerRows() {
            var bounds = host.PanelBounds;
            if (!OutlinerShown || bounds.height <= 0) return;
            var rows = CompactRail.OutlinerRowsFor(bounds.height, DefaultHeight(true, WindowGeometry.WindowFrame(host.MainWindow.NativeWindow).y), host.Layout.Scale);
            if (rows == OutlinerRows) return;
            OutlinerRows = rows;
            host.RequestRefresh();
        }

        void TrimOutlinerToWholeRows() {
            var view = host.OutlinerView;
            if (view == null || !OutlinerShown) return;
            var viewport = view.viewport;
            if (viewport == null || viewport == view.transform || viewport.anchorMin.y != 0f || viewport.anchorMax.y != 1f) return;
            if (trimmedOutlinerView != view) {
                trimmedOutlinerView = view;
                outlinerViewportBase = new Vector2(viewport.offsetMin.y, viewport.offsetMax.y);
                outlinerSnappedOffset = view.content == null ? 0 : view.content.anchoredPosition.y;
            }
            var available = ((RectTransform)view.transform).rect.height + outlinerViewportBase.y - outlinerViewportBase.x;
            var whole = CompactRail.WholeRows(available);
            var bottom = outlinerViewportBase.x + Mathf.Max(0, available - whole);
            if (Mathf.Abs(viewport.offsetMin.y - bottom) > 0.25f) viewport.offsetMin = new Vector2(viewport.offsetMin.x, bottom);
            var content = view.content;
            if (content == null) return;
            var y = content.anchoredPosition.y;
            if (Input.GetMouseButton(0) || view.velocity.sqrMagnitude > 1f) { outlinerSnappedOffset = y; return; }
            var offset = CompactRail.SnappedOffset(y, outlinerSnappedOffset, content.rect.height, whole);
            if (Mathf.Abs(offset - y) > 0.25f) content.anchoredPosition = new Vector2(content.anchoredPosition.x, offset);
            outlinerSnappedOffset = offset;
        }

        Vector2 MinimumSize() => new Vector2(CompactRail.Width, OutlinerShown ? CompactRail.ExpandedLeastContent : CompactRail.CollapsedContent) + WindowGeometry.WindowFrame(host.MainWindow.NativeWindow);
        float DefaultHeight(bool outlinerShown, float frameY) => Mathf.Min(Screen.height, ((outlinerShown ? CompactRail.ExpandedLeastContent : CompactRail.CollapsedContent) + frameY) * host.Layout.Scale);

        void PlaceDefaultOrDragged() {
            compactScale = host.Layout.Scale;
            if (railPlace.Dragged is PanelPlacement.Area dragged) {
                var width = Mathf.Min(dragged.Width, Screen.width);
                var height = Mathf.Min(dragged.Height, Screen.height);
                var x = Mathf.Clamp(dragged.X, 0, Mathf.Max(0, Screen.width - width));
                var y = Mathf.Clamp(dragged.Y, 0, Mathf.Max(0, Screen.height - height));
                PlaceRect(new Rect(x, y, width, height));
                return;
            }
            var frame = WindowGeometry.WindowFrame(host.MainWindow.NativeWindow);
            var place = CompactRail.DefaultPlace((CompactRail.Width + frame.x) * host.Layout.Scale, DefaultHeight(OutlinerShown, frame.y), Screen.width, Screen.height);
            PlaceRect(WindowGeometry.FromArea(place));
        }

        void PlaceRect(Rect rect) {
            railPlace.Placed(WindowGeometry.ToArea(rect), host.Layout.Scale);
            WindowGeometry.Place((RectTransform)host.MainWindow.transform, rect);
            host.WorldUi.Invalidate();
        }

        internal string State() {
            var bounds = host.PanelBounds;
            return "mode=" + (Compact ? "compact" : "full") + "; outliner=" + (OutlinerShown ? "shown (" + OutlinerRows + " rows)" : "hidden") +
                "; rect=(" + Mathf.RoundToInt(bounds.x) + ", " + Mathf.RoundToInt(bounds.y) + ", " + Mathf.RoundToInt(bounds.width) + " x " + Mathf.RoundToInt(bounds.height) + ") px; scale=" + ShownNumber.Text(host.Layout.Scale);
        }

        internal void Dispose() {
            foreach (var item in new UnityEngine.Object[] { compactSprite, fullSprite, compactTexture, fullTexture })
                if (item != null) UnityEngine.Object.Destroy(item);
        }
    }
}
