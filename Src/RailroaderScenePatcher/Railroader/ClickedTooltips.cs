// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using HarmonyLib;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using UI.Tooltips;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RailroaderScenePatcher.Railroader;

internal static class ClickedTooltips
{
    const string Id = "crankyant.scene-patcher.tooltips";
    static HarmonyScope? harmony;
    static readonly WindowInput.ClickedTooltip rule = new WindowInput.ClickedTooltip();
    static readonly List<RaycastResult> hits = new List<RaycastResult>();
    static int frame = -1;
    static Func<GameObject, bool>? owner;
    internal static HookInstall Installation { get; private set; } = HookInstall.NotInstalled;

    internal static void Install()
    {
        if (harmony != null || Installation.HasFailed)
            return;
        try
        {
            harmony = HarmonyHost.Install(Id, patcher =>
            {
                var getter = HarmonyHost.FindPropertyGetter(
                    typeof(UITooltipProvider),
                    nameof(UITooltipProvider.TooltipInfo)
                );
                if (getter == null || getter.ReturnType != typeof(TooltipInfo))
                    throw new MissingMethodException("UITooltipProvider.TooltipInfo");
                patcher.Patch(getter, postfix: new HarmonyMethod(typeof(ClickedTooltips), nameof(AfterTooltipInfo)));
            });
            Installation = HookInstall.Installed;
        }
        catch (Exception e)
        {
            Installation = HookInstall.Failed(
                "The patcher can't hide a control's tooltip after you click it ("
                    + PatcherLog.Reason(e, useBaseException: true)
                    + ")"
            );
        }
    }

    internal static void Remove()
    {
        try
        {
            harmony?.Dispose();
        }
        catch { }
        harmony = null;
        Installation = HookInstall.NotInstalled;
        owner = null;
    }

    internal static void Own(Func<GameObject, bool> owns)
    {
        owner = owns;
    }

    internal static void Release(Func<GameObject, bool> owns)
    {
        if (owner == owns)
            owner = null;
    }

    internal static void Tick()
    {
        var now = Time.frameCount;
        if (now == frame)
            return;
        frame = now;
        if (harmony == null)
            return;
        var pointer = Input.mousePosition;
        if (Input.GetMouseButtonDown(0) && Pressed(pointer, out var rect))
            rule.Press(rect.x, rect.y, rect.width, rect.height);
        rule.Frame(pointer.x, pointer.y);
    }

    static bool Pressed(Vector3 pointer, out Rect rect)
    {
        rect = default;
        var owns = owner;
        var events = EventSystem.current;
        if (owns == null || events == null)
            return false;
        hits.Clear();
        events.RaycastAll(new PointerEventData(events) { position = pointer }, hits);
        var ui = LayerMask.NameToLayer("UI");
        foreach (var hit in hits)
        {
            if (hit.gameObject == null || hit.gameObject.layer != ui)
                continue;
            if (!owns(hit.gameObject))
                return false;
            var target = hit.gameObject.transform;
            while (
                target != null
                && target.GetComponent<UITooltipProvider>() == null
                && target.GetComponent<Selectable>() == null
            )
                target = target.parent;
            if (!(target is RectTransform control))
                return false;
            var corners = new Vector3[4];
            control.GetWorldCorners(corners);
            var canvas = control.GetComponentInParent<Canvas>();
            var camera =
                canvas == null || canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay
                    ? null
                    : canvas.rootCanvas.worldCamera;
            Vector2 min = RectTransformUtility.WorldToScreenPoint(camera, corners[0]),
                max = min;
            for (var i = 1; i < 4; i++)
            {
                var p = RectTransformUtility.WorldToScreenPoint(camera, corners[i]);
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            rect = new Rect(min, max - min);
            return true;
        }
        return false;
    }

    static void AfterTooltipInfo(UITooltipProvider __instance, ref TooltipInfo __result)
    {
        try
        {
            Tick();
            if (rule.Hides && owner != null && __instance != null && owner(__instance.gameObject))
                __result = TooltipInfo.Empty;
        }
        catch { }
    }
}
