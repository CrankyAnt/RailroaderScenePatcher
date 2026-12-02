// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Reflection;
using RailroaderScenePatcher.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RailroaderScenePatcher {
    // Native input has separate EventSystem and WindowManager hit-test gates. A world click follows the native picker's
    // gates too: a press on a popup blocker, such as the one behind an open context menu, is no world click, and neither
    // is a press the native map editor claims for itself. The claim is made after this component's Update, so a candidate
    // press for an edit is confirmed in LateUpdate and published as WorldClick in the next frame. Inspection owns
    // only candidate hits, and carries the press-time result into that next frame.
    [DefaultExecutionOrder(-20000)]
    public sealed class InspectionInputBlocker : MonoBehaviour {
        GameObject canvasRoot;
        Component nativeWindow;
        RectTransform nativeWindowBounds;
        RectTransform toggleRegion, panelRegion, dragRegion;
        Image dragImage;
        // Bounds arrive from the drawn panel and toggle.
        Rect toggle, panel;
        bool panelOpen, captured, worldCaptured, worldHoverShield, navigating, worldHooks;
        internal bool WorldPicking { get; set; }
        internal bool WorldInspecting {
            get => inspecting;
            set {
                if (inspecting == value) return;
                inspecting = value;
                if (!value) StopInspectionInput();
            }
        }
        bool inspecting;
        WorldPickShield inspectShield;
        internal bool WorldEditing {
            get => WorldInputHooks.EditOpen;
            set { if (worldHooks) WorldInputHooks.EditOpen = value; }
        }
        internal bool GizmoShown { get; set; }
        internal Action RefreshRegions { get; set; }
        internal Func<Vector2, (bool Hit, Action Apply)> ResolveInspectionClick { get; set; }
        internal Rect ChoiceListBounds { get; set; }
        internal Action<float> ScrollChoiceList { get; set; }
        internal Action InspectionClick { get; private set; }
        internal Vector2? WorldClick { get; private set; }
        Vector2? candidate, confirmed;
        bool choiceWheelShield;
        MethodInfo overUiPoint;
        FieldInfo pressInput, primaryState, pressClaimed, pressStarted;
        // The UI gate's problem, kept until the gate answers again, and the press claim's, kept until the claim reads again.
        string gateProblem, claimProblem;
        internal string WorldInputProblem => gateProblem ?? claimProblem;
        internal bool Available => isActiveAndEnabled && canvasRoot != null && canvasRoot.activeInHierarchy && nativeWindow != null && nativeWindow.gameObject.activeInHierarchy && EventSystem.current != null;

        internal void Initialize(WorldPickShield inspectionInput) {
            inspectShield = inspectionInput;
            inspectShield.ChoiceEnded += EndInspectionChoice;
            var input = Native.Type("UI.GameInput");
            if (input == null || input.GetMethod("IsMouseOverUI", Native.Flags) == null)
                throw new InvalidOperationException("Native UI pointer gate unavailable");
            overUiPoint = input.GetMethod("IsScreenPointOverUI", Native.Flags, null, new[] { typeof(Vector2), typeof(bool) }, null);
            pressInput = input.GetField("pressInput", Native.Flags);
            primaryState = pressInput?.FieldType.GetField("_primaryState", Native.Flags);
            pressClaimed = primaryState?.FieldType.GetField("_pressClaimed", Native.Flags);
            pressStarted = primaryState?.FieldType.GetField("_startedThisFrame", Native.Flags);
            if (overUiPoint == null || !overUiPoint.IsStatic || overUiPoint.ReturnType != typeof(bool) || input.GetProperty("Shared", Native.Flags) == null
                || pressClaimed == null || pressClaimed.FieldType != typeof(bool) || pressStarted == null || pressStarted.FieldType != typeof(bool))
                throw new InvalidOperationException("Native popup blocker and press claim gates unavailable");
            var layer = Convert.ToInt32(Native.Read(Native.Type("Helpers.Layers"), "UI"));
            if (layer < 0 || layer > 31) throw new InvalidOperationException("Native UI layer unavailable");
            canvasRoot = new GameObject("CrankyAnt Scene Patcher pointer regions", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            canvasRoot.layer = layer;
            canvasRoot.transform.SetParent(transform, false);
            var canvas = canvasRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32760;
            canvas.scaleFactor = 1;
            toggleRegion = Region("Scene Patcher button", layer);
            panelRegion = Region("Scene Patcher panel", layer);
            dragRegion = Region("Scene Patcher pointer capture", layer);
            dragImage = dragRegion.GetComponent<Image>();
            InitializeNativeWindow();
            WorldInputHooks.Acquire(); worldHooks = true;
            SetRegions(false, panel, toggle);
        }
        void EndInspectionChoice() { WorldInspecting = false; }
        void StopInspectionInput() {
            inspectShield.ReleasePointer();
            inspectShield.TakeClick();
            InspectionClick = null;
            WorldInputHooks.OverlayShielded = false;
            SetRegions(panelOpen, panel, toggle);
        }
        void InitializeNativeWindow() {
            // Strategy wheel input uses WindowManager.HitTest, separately from UI raycasts.
            // A bare Window is invalid: Awake requires the native prefab's serialized wiring.
            var manager = Native.Read(Native.Type("UI.Windows.WindowManager"), "Shared") as Component;
            var windowType = Native.Type("UI.Windows.Window");
            if (manager == null || windowType == null || windowType.GetMethod("ShowWindow", Native.Flags) == null || windowType.GetMethod("CloseWindow", Native.Flags) == null || windowType.GetProperty("IsShown", Native.Flags) == null)
                throw new InvalidOperationException("Native window hit testing unavailable");
            var prefab = Native.Read(manager, "windowPrefab");
            var prefabRoot = prefab is Component component ? component.gameObject : prefab as GameObject;
            var template = prefabRoot == null ? null : prefabRoot.GetComponent(windowType);
            if (template == null || Native.Read(template, "contentRectTransform") == null || Native.Read(template, "draggablePanel") == null || Native.Read(template, "resizer") == null)
                throw new InvalidOperationException("Native window prefab wiring unavailable");
            var root = Instantiate(prefabRoot, manager.transform, false);
            nativeWindow = root.GetComponent(windowType);
            nativeWindowBounds = (RectTransform)root.transform;
            root.name = "CrankyAnt Scene Patcher native pointer boundary";
            var group = root.GetComponent<CanvasGroup>() ?? root.AddComponent<CanvasGroup>();
            group.alpha = 0; group.interactable = false; group.blocksRaycasts = false;
            foreach (var graphic in root.GetComponentsInChildren<Graphic>(true)) { graphic.raycastTarget = false; graphic.enabled = false; }
            Native.Call(nativeWindow, "CloseWindow");
        }
        // The native pointer boundary is a window under the WindowManager it was made in. A Map Editor reload in the same
        // world builds a new WindowManager and leaves the boundary destroyed, or under the old manager, so the blocker
        // is no longer Available and no Scene Patcher window or entry icon is built. Renew makes the boundary again
        // under the current WindowManager. A failure is kept for that manager and not tried again every frame.
        Component failedManager;
        internal string RenewProblem { get; private set; }
        internal void Renew() {
            if (canvasRoot == null) return;
            var manager = Native.Read(Native.Type("UI.Windows.WindowManager"), "Shared") as Component;
            if (manager == null) return;
            if (nativeWindow != null && nativeWindow.transform.parent == manager.transform) return;
            if (ReferenceEquals(failedManager, manager)) return;
            if (nativeWindow != null) {
                var old = nativeWindow.gameObject;
                old.transform.SetParent(null, false);
                old.SetActive(false); Destroy(old);
            }
            nativeWindow = null; nativeWindowBounds = null;
            try { InitializeNativeWindow(); failedManager = null; RenewProblem = null; }
            catch (Exception e) {
                failedManager = manager; nativeWindow = null; nativeWindowBounds = null;
                RenewProblem = PatcherLog.Reason(e, useBaseException: true);
            }
        }
        RectTransform Region(string name, int layer) {
            var region = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            region.layer = layer;
            region.transform.SetParent(canvasRoot.transform, false);
            var image = region.GetComponent<Image>();
            image.color = Color.clear;
            image.raycastTarget = true;
            region.GetComponent<CanvasRenderer>().cullTransparentMesh = false;
            return (RectTransform)region.transform;
        }
        internal bool Owns(GameObject target) => canvasRoot != null && target != null && target.transform.IsChildOf(canvasRoot.transform);
        internal void SetRegions(bool open, Rect window, Rect button) {
            panelOpen = open; panel = window; toggle = button;
            if (canvasRoot == null) return;
            // Visible native controls now own their own raycasts and pointer capture.
            // An overlay over them would consume the click before their callbacks receive it.
            Place(toggleRegion, toggle, false);
            Place(panelRegion, panel, false);
            Place(dragRegion, new Rect(0, 0, Screen.width, Screen.height), !navigating && (worldCaptured || inspectShield.Captured || worldHoverShield));
        }
        void SetNativeWindow(bool shown, Rect bounds) {
            if (nativeWindow == null || !nativeWindow.gameObject.activeInHierarchy) return;
            var wasShown = (bool)Native.Read(nativeWindow, "IsShown");
            if (wasShown != shown) Native.Call(nativeWindow, shown ? "ShowWindow" : "CloseWindow");
            if (!shown) return;
            // HitTest transforms bottom-left screen pixels with InverseTransformPoint.
            // Position in that same space and account for the native canvas's scale.
            nativeWindowBounds.anchorMin = nativeWindowBounds.anchorMax = nativeWindowBounds.pivot = Vector2.zero;
            nativeWindowBounds.rotation = Quaternion.identity;
            nativeWindowBounds.localScale = Vector3.one;
            var scale = nativeWindowBounds.lossyScale;
            nativeWindowBounds.sizeDelta = new Vector2(bounds.width / scale.x, bounds.height / scale.y);
            nativeWindowBounds.position = new Vector3(bounds.x, Screen.height - bounds.y - bounds.height, 0);
        }
        static void Place(RectTransform region, Rect bounds, bool active) {
            region.anchorMin = region.anchorMax = region.pivot = new Vector2(0, 1);
            region.anchoredPosition = new Vector2(bounds.x, -bounds.y);
            region.sizeDelta = new Vector2(bounds.width, bounds.height);
            region.gameObject.SetActive(active);
        }
        void Update() {
            WorldClick = confirmed; confirmed = null; candidate = null;
            InspectionClick = inspectShield?.TakeClick();
            if (canvasRoot == null) return;
            WorldInputHooks.OverlayShielded = false;
            RefreshRegions?.Invoke();
            // Remove our own wheel boundary before consulting the native hit test again.
            if (choiceWheelShield) SetNativeWindow(false, default);
            choiceWheelShield = false;
            var position = Input.mousePosition;
            var point = new Vector2(position.x, Screen.height - position.y);
            bool pressed = false, held = false, released = false;
            for (var button = 0; button < 3; button++) {
                pressed |= Input.GetMouseButtonDown(button);
                held |= Input.GetMouseButton(button);
                released |= Input.GetMouseButtonUp(button);
            }
            // Retain the raycast shield through the release frame, including outside-window drags.
            if (!held && !released) captured = false;
            var overPanel = panelOpen && panel.Contains(point);
            var overButton = toggle.Contains(point);
            if (pressed && (overButton || overPanel)) captured = true;
            var primaryPressed = Input.GetMouseButtonDown(0);
            var primaryIdle = !Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0);
            if (primaryIdle) worldCaptured = false;
            if (primaryPressed || primaryIdle) inspectShield.ReleasePointer();
            navigating = Input.GetMouseButton(1) || Input.GetMouseButton(2);
            worldHoverShield = false;
            if (Available && !captured && !worldCaptured && !inspectShield.Captured && !overButton && !overPanel) {
                try {
                    var needsWorldShield = !navigating && (WorldPicking || (WorldEditing && !GizmoShown));
                    var inspectClick = WorldInspecting && !navigating && primaryPressed;
                    var wheel = Input.mouseScrollDelta.y;
                    var choiceWheel = !navigating && wheel != 0 && ChoiceListBounds.Contains(point);
                    // The list is laid out within visible world bounds. Its own native wheel shield can
                    // still be present in the cached UI hit test when the next wheel event arrives.
                    if (choiceWheel) {
                        ScrollChoiceList?.Invoke(wheel);
                        choiceWheelShield = true;
                    }
                    if (needsWorldShield || inspectClick) {
                        // The native UI gate first checks the EventSystem's cached hover state.
                        // Arm the shield before the click, and hide it while checking for native UI underneath.
                        dragImage.raycastTarget = false;
                        var input = Native.Type("UI.GameInput");
                        bool overUi = (bool)Native.Call(input, "IsMouseOverUI", null, null)
                            || (bool)overUiPoint.Invoke(null, new object[] { (Vector2)position, true });
                        bool overWorld = (bool)Native.Call(input, "IsMouseOverGameWindow", new object[] { null });
                        if (!overUi && overWorld) {
                            worldHoverShield = needsWorldShield;
                            // The native editor's world picker also checks the UI gate before selecting.
                            if (inspectClick) {
                                inspectShield.Press(() => ResolveInspectionClick?.Invoke(point) ?? default);
                                claimProblem = null;
                            } else if (WorldPicking && needsWorldShield && primaryPressed) {
                                worldCaptured = true;
                                candidate = point;
                            }
                        }
                        gateProblem = null;
                    }
                } catch (Exception e) {
                    gateProblem = "Cannot select in the world: " + PatcherLog.Reason(e, useBaseException: true);
                } finally { dragImage.raycastTarget = true; }
            }
            WorldInputHooks.OverlayShielded = !navigating && WorldInspecting && inspectShield.Captured;
            SetRegions(panelOpen, panel, toggle);
            // A wheel event over the list belongs to its viewport, leaving camera input outside it.
            SetNativeWindow(captured || overButton || overPanel || choiceWheelShield,
                captured ? new Rect(0, 0, Screen.width, Screen.height) : overPanel ? panel : choiceWheelShield ? ChoiceListBounds : toggle);
        }
        // The native map editor and picker claim the primary press during their Update, which runs after this component's. A
        // claim counts only for a press the native input started this frame: the claim flag is reset only when a press starts,
        // so without a started press, as while a text field has focus, the flag still holds an earlier press's claim.
        void LateUpdate() {
            if (candidate == null) return;
            var point = candidate; candidate = null;
            try {
                var shared = Native.Read(Native.Type("UI.GameInput"), "Shared");
                var press = shared == null ? null : pressInput.GetValue(shared);
                var state = press == null ? null : primaryState.GetValue(press);
                if (state == null) throw new InvalidOperationException("Native primary press state unavailable");
                var claimed = (bool)pressStarted.GetValue(state) && (bool)pressClaimed.GetValue(state);
                claimProblem = null;
                if (!claimed) confirmed = point;
            } catch (Exception e) {
                claimProblem = "Cannot select in the world: " + PatcherLog.Reason(e, useBaseException: true);
            }
        }
        void OnDisable() {
            captured = worldCaptured = worldHoverShield = WorldPicking = WorldInspecting = WorldEditing = GizmoShown = false;
            if (worldHooks) WorldInputHooks.OverlayShielded = false;
            WorldClick = candidate = confirmed = null; InspectionClick = null;
            SetNativeWindow(false, panel); if (canvasRoot != null) canvasRoot.SetActive(false);
        }
        void OnEnable() { if (canvasRoot != null) canvasRoot.SetActive(true); }
        internal void Release() {
            RefreshRegions = null;
            ResolveInspectionClick = null;
            ScrollChoiceList = null;
            captured = worldCaptured = worldHoverShield = WorldPicking = WorldInspecting = WorldEditing = GizmoShown = false;
            if (inspectShield != null) inspectShield.ChoiceEnded -= EndInspectionChoice;
            if (worldHooks) {
                WorldInputHooks.OverlayShielded = false;
                worldHooks = false;
                WorldInputHooks.Release();
            }
            WorldClick = candidate = confirmed = null; InspectionClick = null;
            if (nativeWindow != null) {
                var root = nativeWindow.gameObject;
                if (root.activeInHierarchy) Native.Call(nativeWindow, "CloseWindow");
                root.transform.SetParent(null, false);
                root.SetActive(false); Destroy(root); nativeWindow = null; nativeWindowBounds = null;
            }
            if (canvasRoot != null) { canvasRoot.SetActive(false); Destroy(canvasRoot); canvasRoot = null; }
        }
        void OnDestroy() { Release(); }
    }
}
