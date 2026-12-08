// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // Keeps the main window and the floating entry button on screen: on opening, when the screen size or the UI scale
    // changes, and on a regular check in between.
    internal sealed class WindowLayout {
        const float SecondsBetweenChecks = 0.5f;
        // UI in the window's column that ends above this share of the screen height counts as the top-right button area.
        const float TopRightAreaScreenShare = 0.25f;

        readonly NativePresentation presentation;
        readonly List<Rect> occupied = new List<Rect>();
        Vector2 screen;
        float nextCheck;
        bool placed;
        bool hadSavedBounds;

        internal WindowLayout(NativePresentation presentation) {
            this.presentation = presentation;
        }

        // Screen pixels per canvas unit, as of the last layout.
        internal float Scale { get; private set; }

        // True until the game has saved bounds for the main window.
        internal bool FirstOpen => !hadSavedBounds;

        // Takes over what the game saved for the main window; a saved size below the minimum grows to the minimum.
        internal void Restore(SavedWindowBounds saved) {
            hadSavedBounds = saved.Exists;
            if (saved.Size == null) return;
            try {
                var size = saved.Size.Value;
                var native = presentation.MainWindow.NativeWindow;
                var frame = WindowGeometry.WindowFrame(native);
                var width = CommandBand.RestoredContent(size.x, ScenePatchWindow.MinimumWidth, frame.x);
                var height = CommandBand.RestoredContent(size.y, ScenePatchWindow.MinimumHeight, frame.y);
                native.SetContentSize(new Vector2(width, height));
            } catch { }
        }

        // Makes the next layout place the main window at its default place.
        internal void Forget() {
            hadSavedBounds = false;
            placed = false;
            nextCheck = 0;
        }

        // Runs when forced, when the screen or the scale changed, or when the regular check is due; never during a drag.
        internal void Apply(bool force) {
            var canvas = presentation.MainWindow.GetComponentInParent<Canvas>();
            var currentScale = canvas == null ? 1 : canvas.scaleFactor;
            var size = new Vector2(Screen.width, Screen.height);
            var upToDate = size == screen && currentScale == Scale && Time.unscaledTime < nextCheck;
            if (!force && upToDate) return;
            var dragging = Input.GetMouseButton(0) || Input.GetMouseButtonUp(0);
            if (dragging) return;
            nextCheck = Time.unscaledTime + SecondsBetweenChecks;
            if (currentScale != Scale) presentation.Help.RequestFit();
            screen = size;
            Scale = currentScale;
            presentation.VisibleUi.Invalidate();
            if (presentation.Entry.Floating && !PlaceFloatingEntry()) {
                if (presentation.IsOpen) presentation.Close();
                return;
            }
            if (!presentation.IsOpen) return;
            if (presentation.Rail.Compact) {
                presentation.Rail.ClampLayout();
                return;
            }
            KeepMainWindowOnScreen();
        }

        bool PlaceFloatingEntry() {
            CollectOtherUi();
            return presentation.Entry.PlaceFloating(occupied, Scale);
        }

        // A window that the user or a saved record placed stays where it is, moved only as far as the screen needs.
        void KeepMainWindowOnScreen() {
            var current = presentation.PanelBounds;
            var within = PanelPlacement.Within(WindowGeometry.ToArea(current), Screen.width, Screen.height);
            var keepsItsPlace = within != null && (placed || hadSavedBounds);
            if (!keepsItsPlace) {
                MoveMainWindow(DefaultBounds());
                return;
            }
            placed = true;
            var inside = within.Value;
            var samePlace = inside.X == current.x && inside.Y == current.y;
            var sameSize = inside.Width == current.width && inside.Height == current.height;
            if (!samePlace || !sameSize) MoveMainWindow(WindowGeometry.FromArea(inside));
        }

        void MoveMainWindow(Rect bounds) {
            var window = presentation.MainWindow;
            WindowGeometry.Place((RectTransform)window.transform, bounds);
            placed = true;
            SavedWindowBounds.Save(window.NativeWindow);
        }

        Rect DefaultBounds() {
            var mapEditor = MapEditorWindowBounds.Whole();
            var width = Mathf.Min(Mathf.Max(ScenePatchWindow.DefaultWidth * Scale, mapEditor.width), Screen.width);
            CollectOtherUi();
            var occupiedAreas = occupied.Select(WindowGeometry.ToArea);
            var topRightBottom = PanelPlacement.OccupiedBelow(
                Screen.width - width, Screen.width, occupiedAreas, Screen.height * TopRightAreaScreenShare);
            var area = PanelPlacement.Default(
                Screen.width, Screen.height, Scale, mapEditor.xMin, mapEditor.width, mapEditor.yMax, topRightBottom,
                ScenePatchWindow.DefaultWidth, ScenePatchWindow.DefaultHeight, ScenePatchWindow.MinimumHeight);
            return WindowGeometry.FromArea(area);
        }

        void CollectOtherUi() {
            occupied.Clear();
            presentation.VisibleUi.Collect(occupied, false);
        }
    }
}
