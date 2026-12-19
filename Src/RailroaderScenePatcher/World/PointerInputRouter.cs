// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Helpers;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Railroader;
using UI;
using UI.Windows;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RailroaderScenePatcher.World;

[DefaultExecutionOrder(-20000)]
public sealed class PointerInputRouter : MonoBehaviour
{
    GameObject? canvasRoot;
    Window? nativeWindow;
    RectTransform? nativeWindowBounds;
    Regions? regions;
    Rect toggle,
        panel;
    bool panelOpen,
        captured,
        worldCaptured,
        worldHoverShield,
        navigating,
        worldHooks;
    internal bool WorldPicking { get; set; }
    internal bool WorldInspecting
    {
        get => inspecting;
        set
        {
            if (inspecting == value)
                return;
            inspecting = value;
            if (!value)
                StopInspectionInput();
        }
    }
    bool inspecting;
    WorldPickShield? inspectShield;
    internal bool WorldEditing
    {
        get => WorldInputHooks.EditOpen;
        set
        {
            if (worldHooks)
                WorldInputHooks.EditOpen = value;
        }
    }
    internal bool GizmoShown { get; set; }
    internal Action? RefreshRegions { get; set; }
    internal Func<Vector2, (bool Hit, Action? Apply)>? ResolveInspectionClick { get; set; }
    internal Rect ChoiceListBounds { get; set; }
    internal Action<float>? ScrollChoiceList { get; set; }
    internal Action? InspectionClick { get; private set; }
    internal Vector2? WorldClick { get; private set; }
    Vector2? candidate,
        confirmed;
    string? gateProblem,
        claimProblem;
    internal string? WorldInputProblem => gateProblem ?? claimProblem;
    internal bool Available
    {
        get
        {
            var root = canvasRoot;
            var window = nativeWindow;
            return isActiveAndEnabled
                && root != null
                && root.activeInHierarchy
                && window != null
                && window.gameObject.activeInHierarchy
                && EventSystem.current != null;
        }
    }

    sealed class Regions
    {
        internal Regions(RectTransform toggle, RectTransform panel, RectTransform drag)
        {
            Toggle = toggle;
            Panel = panel;
            Drag = drag;
            DragImage = drag.GetComponent<Image>();
        }

        internal RectTransform Toggle { get; }
        internal RectTransform Panel { get; }
        internal RectTransform Drag { get; }
        internal Image DragImage { get; }
    }

    internal void Initialize(WorldPickShield inspectionInput)
    {
        inspectShield = inspectionInput;
        inspectionInput.ChoiceEnded += EndInspectionChoice;
        UiAccess.RequirePressClaimGate();
        var layer = Layers.UI;
        if (layer < 0 || layer > 31)
            throw new InvalidOperationException("Native UI layer unavailable");
        var root = new GameObject(
            "CrankyAnt Scene Patcher pointer regions",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(GraphicRaycaster)
        );
        canvasRoot = root;
        root.layer = layer;
        root.transform.SetParent(transform, false);
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32760;
        canvas.scaleFactor = 1;
        var toggleRegion = Region(root.transform, "Scene Patcher button", layer);
        var panelRegion = Region(root.transform, "Scene Patcher panel", layer);
        var dragRegion = Region(root.transform, "Scene Patcher pointer capture", layer);
        regions = new Regions(toggleRegion, panelRegion, dragRegion);
        InitializeNativeWindow();
        WorldInputHooks.Acquire();
        worldHooks = true;
        SetRegions(false, panel, toggle);
    }

    void EndInspectionChoice()
    {
        WorldInspecting = false;
    }

    void StopInspectionInput()
    {
        var shield = inspectShield;
        if (shield != null)
        {
            shield.ReleasePointer();
            shield.TakeClick();
        }
        InspectionClick = null;
        WorldInputHooks.OverlayShielded = false;
        SetRegions(panelOpen, panel, toggle);
    }

    void InitializeNativeWindow()
    {
        var manager = WindowManager.Shared;
        if (manager == null)
            throw new InvalidOperationException("Native window hit testing unavailable");
        var template = manager.windowPrefab;
        if (template == null || !UiAccess.HasWindowPrefabWiring(template))
            throw new InvalidOperationException("Native window prefab wiring unavailable");
        var root = Instantiate(template.gameObject, manager.transform, false);
        var window = root.GetComponent<Window>();
        nativeWindow = window;
        nativeWindowBounds = (RectTransform)root.transform;
        root.name = "CrankyAnt Scene Patcher native pointer boundary";
        var group = root.GetComponent<CanvasGroup>();
        if (group == null)
            group = root.AddComponent<CanvasGroup>();
        group.alpha = 0;
        group.interactable = false;
        group.blocksRaycasts = false;
        foreach (var graphic in root.GetComponentsInChildren<Graphic>(true))
        {
            graphic.raycastTarget = false;
            graphic.enabled = false;
        }
        window.DelegateRequestClose = () =>
        {
            window.CloseWindow();
            manager.CloseTopmostWindow();
        };
        window.CloseWindow();
    }

    WindowManager? failedManager;
    internal string? RenewProblem { get; private set; }

    internal void Renew()
    {
        if (canvasRoot == null)
            return;
        var manager = WindowManager.Shared;
        if (manager == null)
            return;
        var window = nativeWindow;
        if (window != null && window.transform.parent == manager.transform)
            return;
        if (ReferenceEquals(failedManager, manager))
            return;
        if (window != null)
        {
            var old = window.gameObject;
            old.transform.SetParent(null, false);
            old.SetActive(false);
            Destroy(old);
        }
        nativeWindow = null;
        nativeWindowBounds = null;
        try
        {
            InitializeNativeWindow();
            failedManager = null;
            RenewProblem = null;
        }
        catch (Exception e)
        {
            failedManager = manager;
            nativeWindow = null;
            nativeWindowBounds = null;
            RenewProblem = PatcherLog.Reason(e, useBaseException: true);
        }
    }

    static RectTransform Region(Transform parent, string name, int layer)
    {
        var region = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        region.layer = layer;
        region.transform.SetParent(parent, false);
        var image = region.GetComponent<Image>();
        image.color = Color.clear;
        image.raycastTarget = true;
        region.GetComponent<CanvasRenderer>().cullTransparentMesh = false;
        return (RectTransform)region.transform;
    }

    internal bool Owns(GameObject target)
    {
        var root = canvasRoot;
        return root != null && target != null && target.transform.IsChildOf(root.transform);
    }

    internal void SetRegions(bool open, Rect window, Rect button)
    {
        panelOpen = open;
        panel = window;
        toggle = button;
        var shield = inspectShield;
        if (canvasRoot == null || regions == null || shield == null)
            return;
        Place(regions.Toggle, toggle, false);
        Place(regions.Panel, panel, false);
        Place(
            regions.Drag,
            new Rect(0, 0, Screen.width, Screen.height),
            !navigating && (worldCaptured || shield.Captured || worldHoverShield)
        );
    }

    void SetNativeWindow(bool shown, Rect bounds)
    {
        var window = nativeWindow;
        var boundary = nativeWindowBounds;
        if (window == null || boundary == null || !window.gameObject.activeInHierarchy)
            return;
        if (window.IsShown != shown)
        {
            if (shown)
                window.ShowWindow();
            else
                window.CloseWindow();
        }
        if (!shown)
            return;
        boundary.anchorMin = boundary.anchorMax = boundary.pivot = Vector2.zero;
        boundary.rotation = Quaternion.identity;
        boundary.localScale = Vector3.one;
        var scale = boundary.lossyScale;
        boundary.sizeDelta = new Vector2(bounds.width / scale.x, bounds.height / scale.y);
        boundary.position = new Vector3(bounds.x, Screen.height - bounds.y - bounds.height, 0);
    }

    static void Place(RectTransform region, Rect bounds, bool active)
    {
        region.anchorMin = region.anchorMax = region.pivot = new Vector2(0, 1);
        region.anchoredPosition = new Vector2(bounds.x, -bounds.y);
        region.sizeDelta = new Vector2(bounds.width, bounds.height);
        region.gameObject.SetActive(active);
    }

    void Update()
    {
        WorldClick = confirmed;
        confirmed = null;
        candidate = null;
        var shield = inspectShield;
        InspectionClick = shield?.TakeClick();
        var parts = regions;
        if (canvasRoot == null || parts == null || shield == null)
            return;
        WorldInputHooks.OverlayShielded = false;
        WorldInputHooks.PointerOnChoiceList = false;
        RefreshRegions?.Invoke();
        var position = Input.mousePosition;
        var point = new Vector2(position.x, Screen.height - position.y);
        bool pressed = false,
            held = false,
            released = false;
        for (var button = 0; button < 3; button++)
        {
            pressed |= Input.GetMouseButtonDown(button);
            held |= Input.GetMouseButton(button);
            released |= Input.GetMouseButtonUp(button);
        }
        if (!held && !released)
            captured = false;
        var overPanel = panelOpen && panel.Contains(point);
        var overButton = toggle.Contains(point);
        if (pressed && (overButton || overPanel))
            captured = true;
        var overChoices = !overButton && !overPanel && ChoiceListBounds.Contains(point);
        var wheel = Input.mouseScrollDelta.y;
        if (overChoices && wheel != 0)
            ScrollChoiceList?.Invoke(wheel);
        var primaryPressed = Input.GetMouseButtonDown(0);
        var primaryIdle = !Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0);
        if (primaryIdle)
            worldCaptured = false;
        if (primaryPressed || primaryIdle)
            shield.ReleasePointer();
        navigating = Input.GetMouseButton(1) || Input.GetMouseButton(2);
        worldHoverShield = false;
        if (Available && !captured && !worldCaptured && !shield.Captured && !overButton && !overPanel)
        {
            try
            {
                var needsWorldShield = !navigating && (WorldPicking || (WorldEditing && !GizmoShown));
                var inspectClick = WorldInspecting && !navigating && primaryPressed;
                if (needsWorldShield || inspectClick)
                {
                    parts.DragImage.raycastTarget = false;
                    bool overUi =
                        GameInput.IsMouseOverUI(out _, out _) || GameInput.IsScreenPointOverUI((Vector2)position, true);
                    var boundary = nativeWindow;
                    bool overWorld =
                        GameInput.IsMouseOverGameWindow(null)
                        || overChoices && boundary != null && GameInput.IsMouseOverGameWindow(boundary);
                    if (!overUi && overWorld)
                    {
                        worldHoverShield = needsWorldShield;
                        if (inspectClick)
                        {
                            shield.Press(() => ResolveInspectionClick?.Invoke(point) ?? default);
                            claimProblem = null;
                        }
                        else if (WorldPicking && needsWorldShield && primaryPressed)
                        {
                            worldCaptured = true;
                            candidate = point;
                        }
                    }
                    gateProblem = null;
                }
            }
            catch (Exception e)
            {
                gateProblem = "Cannot select in the world: " + PatcherLog.Reason(e, useBaseException: true);
            }
            finally
            {
                parts.DragImage.raycastTarget = true;
            }
        }
        WorldInputHooks.OverlayShielded = !navigating && WorldInspecting && shield.Captured;
        WorldInputHooks.PointerOnChoiceList = overChoices;
        SetRegions(panelOpen, panel, toggle);
        SetNativeWindow(
            captured || overButton || overPanel || overChoices,
            captured ? new Rect(0, 0, Screen.width, Screen.height)
                : overPanel ? panel
                : overChoices ? ChoiceListBounds
                : toggle
        );
    }

    void LateUpdate()
    {
        if (candidate == null)
            return;
        var point = candidate;
        candidate = null;
        try
        {
            var claimed = UiAccess.IsPrimaryPressClaimed(GameInput.Shared);
            claimProblem = null;
            if (!claimed)
                confirmed = point;
        }
        catch (Exception e)
        {
            claimProblem = "Cannot select in the world: " + PatcherLog.Reason(e, useBaseException: true);
        }
    }

    void OnDisable()
    {
        captured =
            worldCaptured =
            worldHoverShield =
            WorldPicking =
            WorldInspecting =
            WorldEditing =
            GizmoShown =
                false;
        if (worldHooks)
        {
            WorldInputHooks.OverlayShielded = false;
            WorldInputHooks.PointerOnChoiceList = false;
        }
        WorldClick = candidate = confirmed = null;
        InspectionClick = null;
        SetNativeWindow(false, panel);
        var root = canvasRoot;
        if (root != null)
            root.SetActive(false);
    }

    void OnEnable()
    {
        var root = canvasRoot;
        if (root != null)
            root.SetActive(true);
    }

    internal void Release()
    {
        RefreshRegions = null;
        ResolveInspectionClick = null;
        ScrollChoiceList = null;
        captured =
            worldCaptured =
            worldHoverShield =
            WorldPicking =
            WorldInspecting =
            WorldEditing =
            GizmoShown =
                false;
        if (inspectShield != null)
            inspectShield.ChoiceEnded -= EndInspectionChoice;
        if (worldHooks)
        {
            WorldInputHooks.OverlayShielded = false;
            WorldInputHooks.PointerOnChoiceList = false;
            worldHooks = false;
            WorldInputHooks.Release();
        }
        WorldClick = candidate = confirmed = null;
        InspectionClick = null;
        var window = nativeWindow;
        if (window != null)
        {
            var root = window.gameObject;
            if (root.activeInHierarchy)
                window.CloseWindow();
            root.transform.SetParent(null, false);
            root.SetActive(false);
            Destroy(root);
            nativeWindow = null;
            nativeWindowBounds = null;
        }
        var regionsRoot = canvasRoot;
        if (regionsRoot != null)
        {
            regionsRoot.SetActive(false);
            Destroy(regionsRoot);
            canvasRoot = null;
        }
    }

    void OnDestroy()
    {
        Release();
    }
}
