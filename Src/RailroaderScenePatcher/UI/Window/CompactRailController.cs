// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using UI.Common;
using UI.Tooltips;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // The compact window: the main window as a narrow side rail. It switches between the rail and the full window,
    // remembers where the user dragged the rail, and keeps the rail's outliner on whole rows.
    // A switch moves the window, so it waits until the mouse button is up.
    internal sealed class CompactRailController {
        readonly NativePresentation presentation;
        readonly RailPlacement railPlace = new RailPlacement();
        readonly FullWindowRecord fullRecord = new FullWindowRecord();
        readonly AfterRelease afterRelease = new AfterRelease();
        readonly AfterRelease secondaryReset = new AfterRelease();
        Action deferredMove;
        // The rail's height in pixels with the outliner shown and hidden; 0 until the rail had that form.
        float expandedHeight;
        float collapsedHeight;
        // The UI scale the rail was last placed at.
        float compactScale;
        // The full window's place in canvas units, and its resizer's minimum size, for the way back.
        PanelPlacement.Area fullCanvas;
        Vector2 fullResizerMinimum;
        PanelResizer resizer;
        Sprite compactSprite;
        Sprite fullSprite;
        Texture2D compactTexture;
        Texture2D fullTexture;
        Image compactGlyph;
        // The outliner view whose viewport is trimmed, the viewport's own offsets and the last row boundary scrolled to.
        ScrollRect trimmedOutlinerView;
        float outlinerViewportBottom;
        float outlinerViewportTop;
        float outlinerSnappedOffset;

        internal Action<string> Switched;

        internal CompactRailController(NativePresentation presentation) {
            this.presentation = presentation;
        }

        internal bool Compact { get; private set; }
        internal bool OutlinerShown { get; private set; } = true;
        internal int OutlinerRows { get; private set; } = CompactRail.OutlinerRows;
        internal float OutlinerHeight => OutlinerRows * CompactRail.OutlinerRow;
        internal RectTransform TitleIcon { get; private set; }
        internal bool HasDraggedRail => railPlace.Dragged != null;

        float Scale => presentation.Layout.Scale;
        Vector2 Frame => WindowGeometry.WindowFrame(presentation.MainWindow.NativeWindow);

        // The title bar icon that switches between the full window and the compact window.
        internal TitleBarIcon ModeIcon() {
            return new TitleBarIcon {
                Name = "CrankyAnt Scene Patcher compact window",
                ProblemLabel = "Compact window",
                Sprite = ModeGlyph(true),
                Click = Toggle,
                Tooltip = ModeTooltip,
            };
        }

        // Takes the icon as the title bar added it; both are null when it could not be added.
        internal void ModeIconAdded(RectTransform button, Image glyph) {
            TitleIcon = button;
            compactGlyph = glyph;
        }

        // Runs the move once the mouse button is up.
        internal void Defer(Action move) {
            deferredMove = move;
            afterRelease.Request();
        }

        internal void Toggle() {
            if (!CanSwitch() || afterRelease.Pending) return;
            Defer(() => {
                if (!CanSwitch()) return;
                if (Compact) Exit();
                else Enter();
                Switched?.Invoke(State());
            });
        }

        internal void ToggleOutliner() {
            if (presentation.Disposed || !Compact || !presentation.IsOpen) return;
            var current = presentation.PanelBounds;
            if (current.height > 0) RememberHeight(current.height);
            OutlinerShown = !OutlinerShown;
            if (resizer != null) {
                try {
                    resizer.minSize = MinimumSize();
                } catch { }
            }
            PlaceRect(PlaceAfterOutlinerToggle(current));
            presentation.RequestRefresh();
            Report(OutlinerShown ? "show outliner" : "hide outliner");
        }

        // Back to the full window, with the reason in the log.
        internal void Leave(string reason) {
            Exit();
            Report(reason);
        }

        internal void Exit() {
            NoticeDrag();
            presentation.ClearFocus();
            Compact = false;
            RestoreResizer();
            if (fullCanvas.Width > 0 && fullCanvas.Height > 0) {
                var place = CompactRail.RestoredFull(
                    fullCanvas, Scale, ScenePatchWindow.MinimumWidth, ScenePatchWindow.MinimumHeight, Screen.width, Screen.height);
                WindowGeometry.Place((RectTransform)presentation.MainWindow.transform, WindowGeometry.FromArea(place));
            }
            RestoreFullRecord();
            ResetSecondaryWindows();
            if (compactGlyph != null) compactGlyph.sprite = ModeGlyph(true);
            presentation.VisibleUi.Invalidate();
            presentation.RequestRefresh();
        }

        internal void ForgetLayout() {
            railPlace.Forget();
            expandedHeight = 0;
            collapsedHeight = 0;
            OutlinerShown = true;
        }

        // Keeps the rail on the screen, and follows a change of the UI scale.
        internal void ClampLayout() {
            if (compactScale != Scale) {
                FollowScale();
                return;
            }
            var current = presentation.PanelBounds;
            if (current.width <= 0 || current.height <= 0) return;
            var within = PanelPlacement.Within(WindowGeometry.ToArea(current), Screen.width, Screen.height);
            if (within == null) {
                PlaceDefaultOrDragged();
                return;
            }
            var inside = WindowGeometry.FromArea(within.Value);
            if (!SamePlace(inside, current)) PlaceRect(inside);
        }

        internal void Tick() {
            var buttonDown = Input.GetMouseButton(0);
            if (afterRelease.Tick(buttonDown)) RunDeferredMove();
            if (secondaryReset.Tick(buttonDown)) presentation.PlaceSecondaryWindowsBeside();
            if (!Compact) return;
            if (!presentation.IsOpen) {
                Leave("closed elsewhere");
                return;
            }
            RestoreFullRecord();
            if (compactScale == Scale) NoticeDrag();
            FollowOutlinerRows();
            TrimOutlinerToWholeRows();
        }

        // Forgets where the session details window was; the secondary windows move back beside the main window
        // once the mouse button is up.
        internal void ResetSecondaryWindows() {
            SavedWindowBounds.Forget(SessionDetailsWindow.WindowIdentifier);
            presentation.Details.ForgetPlace();
            secondaryReset.Request();
        }

        // Sends the rail's state to the log, with what changed it.
        internal void Report(string reason) {
            Switched?.Invoke($"{State()}; reason={reason}");
        }

        internal void Dispose() {
            foreach (var item in new UnityEngine.Object[] { compactSprite, fullSprite, compactTexture, fullTexture }) {
                if (item != null) UnityEngine.Object.Destroy(item);
            }
        }

        bool CanSwitch() => !presentation.Disposed && presentation.IsOpen && !presentation.RepairMode;

        TooltipInfo ModeTooltip() {
            var title = Compact ? "Full window" : "Compact window";
            var description = Compact ? "Show the full window again." : "Switch to the compact side rail.";
            return new TooltipInfo(title, CommandBand.Tooltip(description, presentation.LockReason));
        }

        // The title icon shows the mode a click switches to. Each glyph is drawn once.
        Sprite ModeGlyph(bool toCompact) {
            if (toCompact) {
                if (compactSprite == null) compactSprite = TitleGlyphs.Mode(true, out compactTexture);
                return compactSprite;
            }
            if (fullSprite == null) fullSprite = TitleGlyphs.Mode(false, out fullTexture);
            return fullSprite;
        }

        void RunDeferredMove() {
            var move = deferredMove;
            deferredMove = null;
            move?.Invoke();
        }

        void Enter() {
            presentation.ClearFocus();
            fullCanvas = CompactRail.ToCanvas(WindowGeometry.ToArea(presentation.PanelBounds), Scale);
            fullRecord.Keep(SavedFullRecord());
            LowerResizerMinimum();
            Compact = true;
            presentation.Help.Close();
            PlaceDefaultOrDragged();
            if (compactGlyph != null) compactGlyph.sprite = ModeGlyph(false);
            presentation.RequestRefresh();
        }

        // The game's preferences keep the full window's place while the rail shows: the rail's own place is not saved.
        static string SavedFullRecord() {
            try {
                return SavedWindowBounds.Record(ScenePatchWindow.WindowIdentifier);
            } catch {
                return null;
            }
        }

        void RestoreFullRecord() {
            try {
                var rewrite = fullRecord.Rewrite(SavedWindowBounds.Record(ScenePatchWindow.WindowIdentifier));
                if (rewrite != null) SavedWindowBounds.SetRecord(ScenePatchWindow.WindowIdentifier, rewrite);
            } catch { }
        }

        // The rail is smaller than the full window's minimum size, so the resizer gets the rail's own minimum.
        void LowerResizerMinimum() {
            try {
                resizer = presentation.MainWindow.GetComponentInChildren<PanelResizer>(true);
                if (resizer == null) return;
                fullResizerMinimum = resizer.minSize;
                resizer.minSize = MinimumSize();
            } catch {
                resizer = null;
            }
        }

        void RestoreResizer() {
            if (resizer == null) return;
            try {
                resizer.minSize = fullResizerMinimum;
            } catch { }
            resizer = null;
        }

        // A rail the user dragged or resized keeps that place and remembers its height.
        void NoticeDrag() {
            var bounds = presentation.PanelBounds;
            var dragged = railPlace.Observe(WindowGeometry.ToArea(bounds), Scale, Input.GetMouseButton(0));
            if (dragged) RememberHeight(bounds.height);
        }

        void RememberHeight(float height) {
            if (OutlinerShown) expandedHeight = height;
            else collapsedHeight = height;
        }

        // The rail keeps its width and its side of the screen. A rail in the lower half of the screen keeps its
        // bottom edge, so it grows and shrinks upwards.
        Rect PlaceAfterOutlinerToggle(Rect current) {
            var frame = Frame;
            var remembered = OutlinerShown ? expandedHeight : collapsedHeight;
            var height = remembered > 0 ? remembered : DefaultHeight(OutlinerShown, frame.y);
            height = Mathf.Clamp(height, MinimumSize().y * Scale, Screen.height);
            var placed = current.width > 0;
            var width = Mathf.Min(placed ? current.width : (CompactRail.Width + frame.x) * Scale, Screen.width);
            var rightmost = Mathf.Max(0, Screen.width - width);
            var x = placed ? Mathf.Clamp(current.x, 0, rightmost) : rightmost;
            var keepsBottom = current.height <= 0 || current.yMax >= Screen.height * 0.5f;
            var y = Mathf.Clamp(keepsBottom ? current.yMax - height : current.y, 0, Mathf.Max(0, Screen.height - height));
            return new Rect(x, y, width, height);
        }

        // The remembered heights and a dragged place change with the UI scale.
        void FollowScale() {
            var ratio = compactScale > 0 ? Scale / compactScale : 1;
            expandedHeight *= ratio;
            collapsedHeight *= ratio;
            var least = MinimumSize() * Scale;
            var kept = railPlace.AfterScaleChange(Scale, least.x, least.y, Screen.width, Screen.height);
            if (kept is PanelPlacement.Area dragged) {
                compactScale = Scale;
                PlaceRect(WindowGeometry.FromArea(dragged));
            } else {
                PlaceDefaultOrDragged();
            }
            Report("ui scale");
        }

        static bool SamePlace(Rect a, Rect b) {
            const float tolerance = 0.5f;
            var sameCorner = Mathf.Abs(a.x - b.x) <= tolerance && Mathf.Abs(a.y - b.y) <= tolerance;
            var sameSize = Mathf.Abs(a.width - b.width) <= tolerance && Mathf.Abs(a.height - b.height) <= tolerance;
            return sameCorner && sameSize;
        }

        // The outliner shows as many rows as the height the user gave the rail has room for.
        void FollowOutlinerRows() {
            var bounds = presentation.PanelBounds;
            if (!OutlinerShown || bounds.height <= 0) return;
            var rows = CompactRail.OutlinerRowsFor(bounds.height, DefaultHeight(true, Frame.y), Scale);
            if (rows == OutlinerRows) return;
            OutlinerRows = rows;
            presentation.RequestRefresh();
        }

        // Shortens the outliner's viewport to whole rows, and brings a scroll position that came to rest to a row boundary.
        void TrimOutlinerToWholeRows() {
            var view = presentation.OutlinerView;
            if (view == null || !OutlinerShown) return;
            var viewport = view.viewport;
            if (viewport == null || viewport == view.transform) return;
            var fillsViewHeight = viewport.anchorMin.y == 0f && viewport.anchorMax.y == 1f;
            if (!fillsViewHeight) return;
            if (trimmedOutlinerView != view) {
                trimmedOutlinerView = view;
                outlinerViewportBottom = viewport.offsetMin.y;
                outlinerViewportTop = viewport.offsetMax.y;
                outlinerSnappedOffset = view.content == null ? 0 : view.content.anchoredPosition.y;
            }
            var available = ((RectTransform)view.transform).rect.height + outlinerViewportTop - outlinerViewportBottom;
            var whole = CompactRail.WholeRows(available);
            var bottom = outlinerViewportBottom + Mathf.Max(0, available - whole);
            if (Mathf.Abs(viewport.offsetMin.y - bottom) > 0.25f) viewport.offsetMin = new Vector2(viewport.offsetMin.x, bottom);
            var content = view.content;
            if (content == null) return;
            var y = content.anchoredPosition.y;
            var scrolling = Input.GetMouseButton(0) || view.velocity.sqrMagnitude > 1f;
            if (scrolling) {
                outlinerSnappedOffset = y;
                return;
            }
            var offset = CompactRail.SnappedOffset(y, outlinerSnappedOffset, content.rect.height, whole);
            if (Mathf.Abs(offset - y) > 0.25f) content.anchoredPosition = new Vector2(content.anchoredPosition.x, offset);
            outlinerSnappedOffset = offset;
        }

        static float LeastContent(bool outlinerShown) =>
            outlinerShown ? CompactRail.ExpandedLeastContent : CompactRail.CollapsedContent;

        // In canvas units.
        Vector2 MinimumSize() => new Vector2(CompactRail.Width, LeastContent(OutlinerShown)) + Frame;

        // In pixels.
        float DefaultHeight(bool outlinerShown, float frameHeight) =>
            Mathf.Min(Screen.height, (LeastContent(outlinerShown) + frameHeight) * Scale);

        void PlaceDefaultOrDragged() {
            compactScale = Scale;
            if (railPlace.Dragged is PanelPlacement.Area dragged) {
                var width = Mathf.Min(dragged.Width, Screen.width);
                var height = Mathf.Min(dragged.Height, Screen.height);
                var x = Mathf.Clamp(dragged.X, 0, Mathf.Max(0, Screen.width - width));
                var y = Mathf.Clamp(dragged.Y, 0, Mathf.Max(0, Screen.height - height));
                PlaceRect(new Rect(x, y, width, height));
                return;
            }
            var frame = Frame;
            var defaultWidth = (CompactRail.Width + frame.x) * Scale;
            var place = CompactRail.DefaultPlace(defaultWidth, DefaultHeight(OutlinerShown, frame.y), Screen.width, Screen.height);
            PlaceRect(WindowGeometry.FromArea(place));
        }

        void PlaceRect(Rect rect) {
            railPlace.Placed(WindowGeometry.ToArea(rect), Scale);
            WindowGeometry.Place((RectTransform)presentation.MainWindow.transform, rect);
            presentation.VisibleUi.Invalidate();
        }

        string State() {
            var bounds = presentation.PanelBounds;
            var mode = Compact ? "compact" : "full";
            var outliner = OutlinerShown ? $"shown ({OutlinerRows} rows)" : "hidden";
            var corner = $"{Mathf.RoundToInt(bounds.x)}, {Mathf.RoundToInt(bounds.y)}";
            var size = $"{Mathf.RoundToInt(bounds.width)} x {Mathf.RoundToInt(bounds.height)}";
            return $"mode={mode}; outliner={outliner}; rect=({corner}, {size}) px; scale={ShownNumber.Text(Scale)}";
        }
    }
}
