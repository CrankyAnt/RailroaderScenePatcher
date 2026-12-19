// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UI;
using UI.Builder;
using UI.Common;
using UI.Map;
using UI.PreferencesWindow;
using UI.Tooltips;
using UI.Windows;
using UnityEngine;

namespace RailroaderScenePatcher.Railroader;

internal static class UiAccess
{
    static readonly bool hasMapLabels =
        MemberCheck.Field<MapBuilder>("_mapLabels", typeof(IDictionary))
        && MemberCheck.Method<MapBuilder>("TrackGroupIdFor", null, typeof(MapLabel));
    static readonly bool hasMapIcons = MemberCheck.Field<MapBuilder>("_mapIcons", typeof(IEnumerable));
    static readonly bool hasPressClaim = CheckPressClaim();
    static readonly bool hasWindowWiring =
        MemberCheck.Field<Window>("draggablePanel") && MemberCheck.Field<Window>("resizer");
    static readonly FieldInfo? windowDidPositionField = MemberCheck.EventField<Window>("OnDidPosition");
    static readonly bool hasTooltipCallout = MemberCheck.Field<UITooltipController>(
        "_calloutCanvasGroup",
        typeof(CanvasGroup)
    );
    static readonly bool hasTooltipVisible = MemberCheck.Field<UITooltipController>("_isVisible", typeof(bool));
    static readonly bool hasTooltipLastShown = MemberCheck.Field<UITooltipController>(
        "_lastShownTooltip",
        typeof(TooltipInfo)
    );

    static bool CheckPressClaim()
    {
        var state = MemberCheck
            .FieldType<GameInput>("pressInput")
            ?.GetField("_primaryState", HarmonyHost.AllFlags)
            ?.FieldType;
        return MemberCheck.Field(state, "_pressClaimed", typeof(bool))
            && MemberCheck.Field(state, "_startedThisFrame", typeof(bool));
    }

    internal static void RequireMapLabels() =>
        MemberCheck.Require(hasMapLabels, typeof(MapBuilder), "_mapLabels or TrackGroupIdFor");

    internal static void RequireMapIcons() => MemberCheck.Require(hasMapIcons, typeof(MapBuilder), "_mapIcons");

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static Dictionary<MapLabel, string?>? MapLabels(MapBuilder? builder) =>
        builder != null ? builder._mapLabels : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static string? TrackGroupIdFor(MapLabel label) => MapBuilder.TrackGroupIdFor(label);

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static HashSet<MapIcon>? MapIcons(MapBuilder? builder) => builder != null ? builder._mapIcons : null;

    internal static void RequirePressClaimGate()
    {
        if (!hasPressClaim)
            throw new InvalidOperationException("Native popup blocker and press claim gates unavailable");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool IsPrimaryPressClaimed(GameInput? input)
    {
        var press = input != null ? input.pressInput : null;
        var state = press != null ? press._primaryState : null;
        if (state == null)
            throw new InvalidOperationException("Native primary press state unavailable");
        return state._startedThisFrame && state._pressClaimed;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void RegisterTransientEscapeHandler(Func<bool> handler) =>
        GameInput.RegisterEscapeHandler(GameInput.EscapeHandler.Transient, handler);

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void UnregisterTransientEscapeHandler() =>
        GameInput.UnregisterEscapeHandler(GameInput.EscapeHandler.Transient);

    internal static bool HasWindowPrefabWiring(Window? template) =>
        template != null
        && hasWindowWiring
        && template.contentRectTransform != null
        && ReadWindowWiringPresent(template);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadWindowWiringPresent(Window template) => template.draggablePanel != null && template.resizer != null;

    internal static bool TryNotifyWindowPositioned(Window window, [NotNullWhen(false)] out string? problem)
    {
        var moved = windowDidPositionField?.GetValue(window) as Action<Vector2>;
        if (moved == null)
        {
            problem = "the native window provides no event to signal when it moves";
            return false;
        }
        moved(window.GetPosition());
        problem = null;
        return true;
    }

    internal static CanvasGroup? TooltipCalloutGroup(UITooltipController? controller) =>
        controller != null && hasTooltipCallout ? ReadTooltipCalloutGroup(controller) : null;

    internal static bool IsTooltipVisible(UITooltipController? controller) =>
        controller != null && hasTooltipVisible && ReadTooltipVisible(controller);

    internal static bool HasLastShownTooltip(UITooltipController? controller) =>
        controller != null && hasTooltipLastShown && !ReadLastShownTooltip(controller).IsEmpty;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static CanvasGroup? ReadTooltipCalloutGroup(UITooltipController controller) => controller._calloutCanvasGroup;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ReadTooltipVisible(UITooltipController controller) => controller._isVisible;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static TooltipInfo ReadLastShownTooltip(UITooltipController controller) => controller._lastShownTooltip;

    internal static MethodInfo PreferencesBuildTabsMethod()
    {
        var target = HarmonyHost.FindMethod(typeof(PreferencesBuilder), "BuildTabs", typeof(UITabbedPanelBuilder));
        if (target == null || target.ReturnType != typeof(void))
            throw new MissingMethodException("PreferencesBuilder.BuildTabs");
        return target;
    }

    static readonly MethodInfo? loadImageMethod = Type.GetType(
            "UnityEngine.ImageConversion, UnityEngine.ImageConversionModule"
        )
        ?.GetMethod("LoadImage", new[] { typeof(Texture2D), typeof(byte[]), typeof(bool) });

    internal static bool LoadImage(Texture2D texture, byte[] bytes, bool markNonReadable) =>
        loadImageMethod != null && (bool)loadImageMethod.Invoke(null, new object[] { texture, bytes, markNonReadable });
}

internal static class PreferencesTabsHook
{
    const string Id = "crankyant.scene-patcher.preferences";
    static HarmonyScope? harmony;
    static Action<UITabbedPanelBuilder>? onAfterBuildTabs;

    internal static void Install(Action<UITabbedPanelBuilder> afterBuildTabs, Action afterPatch)
    {
        onAfterBuildTabs = afterBuildTabs;
        try
        {
            harmony = HarmonyHost.Install(Id, patcher =>
            {
                patcher.Patch(
                    UiAccess.PreferencesBuildTabsMethod(),
                    postfix: new HarmonyMethod(typeof(PreferencesTabsHook), nameof(AfterBuildTabs))
                );
                afterPatch();
            });
        }
        catch
        {
            onAfterBuildTabs = null;
            throw;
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
        onAfterBuildTabs = null;
    }

    static void AfterBuildTabs(UITabbedPanelBuilder builder) => onAfterBuildTabs?.Invoke(builder);
}
