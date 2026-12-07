// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Railroader;
using TMPro;
using UI.Builder;
using UI.Windows;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // The patcher's presence in the game's own UI: the main window with its entry button, and the parts around it.
    // It opens and closes the main window, rebuilds it when something asked for a refresh, and drives its parts each frame.
    internal sealed class NativePresentation : IDisposable {
        readonly Action<UIPanelBuilder> content;
        readonly Action closed;
        readonly WheelStep wheelStep;
        ScenePatchWindow window;
        bool openOnTick;
        bool dirty = true;
        bool disposed;
        string lockReason;
        // The last frame with the left mouse button down, pressed or released.
        int pointerFrame = -10;
        int fieldFocusFrame = -1;
        // The scroll view whose position a rebuild keeps, and the offset to give its successor.
        ScrollRect keptScroll;
        float? keptScrollOffset;

        internal Func<bool> PartialRefresh;
        internal Func<bool> AutoOpenReady;
        internal Action<string> Logged;
        internal ScrollRect OutlinerView;

        internal NativePresentation(Action<UIPanelBuilder> build, Action onClosed) {
            content = build;
            closed = onClosed;
            var manager = WindowManager.Shared;
            Rail = new CompactRailController(this);
            TitleBar = new TitleBar(this, manager);
            Help = new HelpWindowController(this);
            Details = new SessionDetailsController(this);
            Entry = new EditorEntry(EntryClicked);
            Busy = new BusyOverlay(this);
            Divider = new OutlinerDivider(this);
            Layout = new WindowLayout(this);
            WorldUi = new VisibleUi(this);
            Tooltip = new TooltipPause(this);
            wheelStep = new WheelStep(this);
            if (!HasNativeControls(manager)) throw new InvalidOperationException("The Map Editor window or controls are unavailable.");
            try {
                var saved = SavedWindowBounds.Read(ScenePatchWindow.WindowIdentifier);
                window = manager.CreateWindowWithComponent<ScenePatchWindow>();
                Layout.Restore(saved);
                window.Build = BuildContent;
                window.NativeWindow.DelegateRequestClose = Close;
                window.NativeWindow.OnShownDidChange += ShownChanged;
                Entry.Add(manager);
                TitleBar.Add();
                Layout.Apply(true);
                openOnTick = saved.Shown;
                ClickedTooltips.Own(Owns);
            } catch {
                Dispose();
                throw;
            }
        }

        internal CompactRailController Rail { get; }
        internal TitleBar TitleBar { get; }
        internal HelpWindowController Help { get; }
        internal SessionDetailsController Details { get; }
        internal EditorEntry Entry { get; }
        internal BusyOverlay Busy { get; }
        internal OutlinerDivider Divider { get; }
        internal WindowLayout Layout { get; }
        internal VisibleUi WorldUi { get; }
        internal TooltipPause Tooltip { get; }

        internal ScenePatchWindow MainWindow => window;
        internal bool Disposed => disposed;
        internal bool IsOpen => !disposed && window != null && window.NativeWindow.IsShown;
        internal Rect PanelBounds => IsOpen ? WindowGeometry.Bounds((RectTransform)window.transform) : Rect.zero;
        internal bool FieldFocused => IsOpen && CommandBand.FieldHasFocus(Time.frameCount, fieldFocusFrame);

        // Why the scene patch file is locked, or null. A locked file leaves the window in repair mode.
        internal string LockReason => lockReason;
        internal bool RepairMode => lockReason != null;

        // Width of the main window's content in canvas units.
        internal float ContentWidth {
            get {
                if (window == null) return ScenePatchWindow.DefaultWidth;
                return Mathf.Max(0, ((RectTransform)window.transform).rect.width - 24);
            }
        }

        internal void SetFileLock(string reason) {
            lockReason = reason;
            var locked = reason != null;
            if (locked && Rail.Compact) LeaveCompact("file lock");
            if (locked && Help.Region != HelpWindowController.WindowRegion) Help.Close();
            Divider.SetLocked(locked);
            TitleBar.ApplyAvailability();
        }

        // Restores the default layout once the mouse button is up.
        internal void ResetLayout() {
            Rail.Defer(ApplyLayoutReset);
        }

        internal void PlaceSecondaryWindowsBeside() {
            if (disposed || !IsOpen) return;
            Details.PlaceBesideMainWindowIfOpen();
            Help.RequestFit();
            WorldUi.Invalidate();
        }

        // Adds a scroll view. The main window keeps the position of its one scroll view built with keepPosition over a rebuild.
        internal RectTransform Scroll(UIPanelBuilder builder, float minimumHeight, Action<UIPanelBuilder> body, bool keepPosition = true) {
            var view = ScrollViews.Add(builder, body);
            if (keepPosition) keptScroll = view.GetComponent<ScrollRect>();
            view.GetComponent<LayoutElement>().minHeight = minimumHeight;
            return view;
        }

        internal void ClearInspectorScroll() {
            keptScroll = null;
        }

        internal void ResetTabScroll() {
            if (keptScroll != null) keptScroll.verticalNormalizedPosition = 1;
            keptScrollOffset = null;
        }

        // Wraps a control's click: it runs only while the window is open and no edit is pending or running,
        // and it asks for a rebuild afterwards.
        internal Action Action(Action action) {
            return () => {
                if (disposed || !IsOpen || Busy.Active) return;
                action();
                dirty = true;
            };
        }

        // Asks for a rebuild of the main window; Tick runs it once the pointer and the text fields are idle.
        internal void RequestRefresh() {
            dirty = true;
        }

        internal void Tick() {
            if (disposed) return;
            OpenWhenReady();
            Layout.Apply(false);
            Rail.Tick();
            if (IsOpen) TitleBar.Place();
            Help.Tick();
            Divider.Tick();
            RestoreKeptScroll();
            NoteFieldFocus();
            wheelStep.Tick();
            NotePointer();
            if (CanRefresh()) Refresh();
            Details.RestoreScroll();
        }

        internal void Close() {
            if (disposed || Busy.Active) return;
            if (Rail.Compact) LeaveCompact("close");
            ClearFocus();
            window.NativeWindow.CloseWindow();
        }

        internal void ClearFocus() {
            var events = EventSystem.current;
            if (events != null && Owns(events.currentSelectedGameObject)) events.SetSelectedGameObject(null);
        }

        // True for the entry button, the patcher's windows and everything inside them.
        internal bool Owns(GameObject target) {
            if (target == null) return false;
            var transform = target.transform;
            if (Entry.Owns(transform)) return true;
            return IsUnder(transform, window) || IsUnder(transform, Details.Window) || IsUnder(transform, Help.Window);
        }

        public void Dispose() {
            if (disposed) return;
            if (Rail.Compact) {
                try {
                    LeaveCompact("window removed (Map Editor left or reloaded)");
                } catch { }
            }
            TooltipPause.HideNow();
            ClickedTooltips.Release(Owns);
            ClearFocus();
            disposed = true;
            Entry.Dispose();
            TitleBar.Dispose();
            Rail.Dispose();
            if (window != null) {
                window.NativeWindow.DelegateRequestClose = null;
                window.NativeWindow.OnShownDidChange -= ShownChanged;
                window.Remove();
            }
            Details.Dispose();
            Help.Dispose();
        }

        // The controls every panel builds on; the checks stop at the first missing one.
        static bool HasNativeControls(WindowManager manager) {
            if (manager == null || manager.windowPrefab == null || manager.builderAssets == null) return false;
            var assets = manager.builderAssets;
            if (assets.buttonCompact == null || assets.buttonSelected == null) return false;
            if (assets.inputField == null || assets.filterField == null) return false;
            if (assets.labelControl == null || assets.labelEmpty == null || assets.sectionHeader == null) return false;
            if (assets.fieldRow == null || assets.tabView == null) return false;
            if (assets.segment.left == null || assets.segmentSelected.left == null) return false;
            return assets.scrollRectVertical != null;
        }

        static bool IsUnder(Transform target, Component root) => root != null && target.IsChildOf(root.transform);

        void BuildContent(UIPanelBuilder builder) {
            keptScroll = null;
            content(builder);
            Busy.Build(builder);
        }

        void ApplyLayoutReset() {
            if (disposed) return;
            if (Rail.Compact) Rail.Exit();
            Rail.ForgetLayout();
            Rail.ResetSecondaryWindows();
            SavedWindowBounds.Forget(ScenePatchWindow.WindowIdentifier);
            Layout.Forget();
            var draggedRail = Rail.HasDraggedRail ? "kept" : "forgotten";
            Rail.Switched?.Invoke($"{Rail.State()}; reason=reset layout; dragged rail={draggedRail}");
        }

        void LeaveCompact(string reason) {
            Rail.Exit();
            Rail.Switched?.Invoke($"{Rail.State()}; reason={reason}");
        }

        void EntryClicked() {
            if (disposed || Busy.Active) return;
            Log("icon clicked");
            Toggle();
        }

        void Toggle() {
            if (IsOpen) {
                Close();
                return;
            }
            dirty = false;
            window.Show();
            Layout.Apply(true);
        }

        void ShownChanged(bool shown) {
            WorldUi.Invalidate();
            if (shown || disposed) return;
            ClearFocus();
            Details.Close();
            Help.CloseWithMainWindow();
            closed();
        }

        // Opens a window that was open when the Map Editor was last left, as soon as the session is ready for it.
        void OpenWhenReady() {
            if (!openOnTick) return;
            var ready = AutoOpenReady == null || AutoOpenReady();
            if (!ready) return;
            openOnTick = false;
            if (IsOpen) return;
            Toggle();
            Log("opened as it was when the Map Editor was left");
        }

        void Log(string reason) {
            try {
                Logged?.Invoke(WindowState(reason));
            } catch { }
        }

        string WindowState(string reason) {
            var bounds = window == null ? Rect.zero : WindowGeometry.Bounds((RectTransform)window.transform);
            var active = window != null && window.gameObject.activeInHierarchy;
            var numbers = new[] { bounds.x, bounds.y, bounds.width, bounds.height, Screen.width, Screen.height };
            return CommandBand.WindowLog(reason, IsOpen, active, numbers);
        }

        void RestoreKeptScroll() {
            if (!keptScrollOffset.HasValue || keptScroll == null) return;
            WindowGeometry.RestoreScrollOffset(keptScroll, keptScrollOffset.Value);
            keptScrollOffset = null;
        }

        // Remembers the frame on which a text field of the main or the session details window had the focus.
        void NoteFieldFocus() {
            try {
                var selected = EventSystem.current == null ? null : EventSystem.current.currentSelectedGameObject;
                if (selected == null || window == null) return;
                var field = selected.GetComponent<TMP_InputField>();
                if (field == null || !field.isFocused) return;
                var inWindow = IsUnder(selected.transform, window) || IsUnder(selected.transform, Details.Window);
                if (inWindow) fieldFocusFrame = Time.frameCount;
            } catch { }
        }

        void NotePointer() {
            var pointerActive = Input.GetMouseButton(0) || Input.GetMouseButtonUp(0) || Input.GetMouseButtonDown(0);
            if (pointerActive) pointerFrame = Time.frameCount;
        }

        // A rebuild waits until no edit is pending or running, the pointer has rested for a frame and no text field has the focus.
        bool CanRefresh() {
            if (!dirty || !IsOpen || Busy.Active) return false;
            var pointerIdle = !Input.GetMouseButton(0) && Time.frameCount > pointerFrame + 1;
            if (!pointerIdle) return false;
            return !window
                .GetComponentsInChildren<TMP_InputField>()
                .Any(field => field.isFocused);
        }

        void Refresh() {
            keptScrollOffset = keptScroll == null ? (float?)null : keptScroll.content.anchoredPosition.y;
            dirty = false;
            var refreshedInPlace = PartialRefresh != null && PartialRefresh();
            if (!refreshedInPlace) window.Refresh();
            wheelStep.ApplyAfterRebuild();
            Details.Refresh();
        }
    }
}
