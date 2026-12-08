// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Helpers;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using UI.Windows;
using UI;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.World {
    // Mirrors native EventSystem and WindowManager hit-test gates, excluding popup blockers and editor-claimed presses.
    // Native claim is written after Update, so candidate presses are confirmed in LateUpdate and published next frame.
    [DefaultExecutionOrder(-20000)]
    public sealed class InspectionInputBlocker : MonoBehaviour {
        GameObject canvasRoot;
        Window nativeWindow;
        RectTransform nativeWindowBounds;
        RectTransform toggleRegion, panelRegion, dragRegion;
        Image dragImage;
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
        string gateProblem, claimProblem;
        internal string WorldInputProblem => gateProblem ?? claimProblem;
        internal bool Available =>
            isActiveAndEnabled && canvasRoot != null && canvasRoot.activeInHierarchy
            && nativeWindow != null && nativeWindow.gameObject.activeInHierarchy && EventSystem.current != null;

        internal void Initialize(WorldPickShield inspectionInput) {
            inspectShield = inspectionInput;
            inspectShield.ChoiceEnded += EndInspectionChoice;
            UiAccess.RequirePressClaimGate();
            var layer = Layers.UI;
            if (layer < 0 || layer > 31) throw new InvalidOperationException("Native UI layer unavailable");
            canvasRoot = new GameObject(
                "CrankyAnt Scene Patcher pointer regions", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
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
            // Strategy wheel input uses WindowManager.HitTest separately from UI raycasts; Awake requires prefab wiring.
            var manager = WindowManager.Shared;
            if (manager == null)
                throw new InvalidOperationException("Native window hit testing unavailable");
            var template = manager.windowPrefab;
            if (template == null || !UiAccess.HasWindowPrefabWiring(template))
                throw new InvalidOperationException("Native window prefab wiring unavailable");
            var root = Instantiate(template.gameObject, manager.transform, false);
            nativeWindow = root.GetComponent<Window>();
            nativeWindowBounds = (RectTransform)root.transform;
            root.name = "CrankyAnt Scene Patcher native pointer boundary";
            var group = root.GetComponent<CanvasGroup>() ?? root.AddComponent<CanvasGroup>();
            group.alpha = 0; group.interactable = false; group.blocksRaycasts = false;
            foreach (var graphic in root.GetComponentsInChildren<Graphic>(true)) { graphic.raycastTarget = false; graphic.enabled = false; }
            nativeWindow.CloseWindow();
        }
        // Map Editor reloads replace WindowManager and orphan the boundary window; renew once per manager.
        WindowManager failedManager;
        internal string RenewProblem { get; private set; }
        internal void Renew() {
            if (canvasRoot == null) return;
            var manager = WindowManager.Shared;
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
            // Keep toggle/panel overlays disabled so native controls keep their own raycasts and pointer capture.
            Place(toggleRegion, toggle, false);
            Place(panelRegion, panel, false);
            Place(dragRegion, new Rect(0, 0, Screen.width, Screen.height),
                !navigating && (worldCaptured || inspectShield.Captured || worldHoverShield));
        }
        void SetNativeWindow(bool shown, Rect bounds) {
            if (nativeWindow == null || !nativeWindow.gameObject.activeInHierarchy) return;
            if (nativeWindow.IsShown != shown) {
                if (shown) nativeWindow.ShowWindow();
                else nativeWindow.CloseWindow();
            }
            if (!shown) return;
            // HitTest uses InverseTransformPoint on bottom-left screen pixels; match that space and canvas scale.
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
                    // Choice list overlaps the world, so its native wheel shield can linger in cached UI hit tests.
                    if (choiceWheel) {
                        ScrollChoiceList?.Invoke(wheel);
                        choiceWheelShield = true;
                    }
                    if (needsWorldShield || inspectClick) {
                        // Hide dragImage while probing native UI underneath; native IsMouseOverUI reads cached EventSystem hover.
                        dragImage.raycastTarget = false;
                        bool overUi = GameInput.IsMouseOverUI(out _, out _)
                            || GameInput.IsScreenPointOverUI((Vector2)position, true);
                        bool overWorld = GameInput.IsMouseOverGameWindow(null);
                        if (!overUi && overWorld) {
                            worldHoverShield = needsWorldShield;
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
            SetNativeWindow(captured || overButton || overPanel || choiceWheelShield,
                captured ? new Rect(0, 0, Screen.width, Screen.height) : overPanel ? panel : choiceWheelShield ? ChoiceListBounds : toggle);
        }
        // Native claim resets only on press start (not while e.g. a text field has focus) and runs after our Update.
        void LateUpdate() {
            if (candidate == null) return;
            var point = candidate; candidate = null;
            try {
                var claimed = UiAccess.IsPrimaryPressClaimed(GameInput.Shared);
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
                if (root.activeInHierarchy) nativeWindow.CloseWindow();
                root.transform.SetParent(null, false);
                root.SetActive(false); Destroy(root); nativeWindow = null; nativeWindowBounds = null;
            }
            if (canvasRoot != null) { canvasRoot.SetActive(false); Destroy(canvasRoot); canvasRoot = null; }
        }
        void OnDestroy() { Release(); }
    }
}
