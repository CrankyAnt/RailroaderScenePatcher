// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UI;
using UI.Builder;
using UI.Common;
using UI.Map;
using UI.PreferencesWindow;
using UI.Tooltips;
using UI.Windows;
using UnityEngine;

namespace RailroaderScenePatcher {
    // JIT-isolated access and Harmony target lookups for non-public Railroader UI internals (ADR 0004).
    internal static class UiAccess {
        const BindingFlags Flags = HarmonyHost.AllFlags;

        static readonly bool hasMapLabels = CheckMapLabels();
        static readonly bool hasMapIcons = CheckMapIcons();
        static readonly bool hasPressClaim = CheckPressClaim();
        static readonly bool hasWindowWiring = typeof(Window).GetField("draggablePanel", Flags) != null
            && typeof(Window).GetField("resizer", Flags) != null;
        static readonly FieldInfo windowDidPositionField = typeof(Window).GetField("OnDidPosition", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly bool hasTooltipCallout = typeof(UITooltipController).GetField("_calloutCanvasGroup", Flags)?.FieldType == typeof(CanvasGroup);
        static readonly bool hasTooltipVisible = typeof(UITooltipController).GetField("_isVisible", Flags)?.FieldType == typeof(bool);
        static readonly bool hasTooltipLastShown = typeof(UITooltipController).GetField("_lastShownTooltip", Flags)?.FieldType == typeof(TooltipInfo);

        static bool CheckMapLabels() {
            var field = typeof(MapBuilder).GetField("_mapLabels", Flags);
            var group = HarmonyHost.FindMethod(typeof(MapBuilder), "TrackGroupIdFor", typeof(MapLabel));
            return field != null && typeof(IDictionary).IsAssignableFrom(field.FieldType) && group != null;
        }

        static bool CheckMapIcons() {
            var field = typeof(MapBuilder).GetField("_mapIcons", Flags);
            return field != null && typeof(IEnumerable).IsAssignableFrom(field.FieldType);
        }

        static bool CheckPressClaim() {
            var pressInput = typeof(GameInput).GetField("pressInput", Flags);
            var primaryState = pressInput?.FieldType.GetField("_primaryState", Flags);
            var claimed = primaryState?.FieldType.GetField("_pressClaimed", Flags);
            var started = primaryState?.FieldType.GetField("_startedThisFrame", Flags);
            return claimed?.FieldType == typeof(bool) && started?.FieldType == typeof(bool);
        }

        // --- MapBuilder ---
        internal static void RequireMapLabels() {
            if (!hasMapLabels) throw new MissingMemberException(typeof(MapBuilder).FullName, "_mapLabels or TrackGroupIdFor");
        }

        internal static void RequireMapIcons() {
            if (!hasMapIcons) throw new MissingMemberException(typeof(MapBuilder).FullName, "_mapIcons");
        }

        internal static Dictionary<MapLabel, string> MapLabels(MapBuilder builder) {
            if (builder == null) return null;
            if (!hasMapLabels) throw new MissingFieldException(typeof(MapBuilder).FullName, "_mapLabels");
            return ReadMapLabels(builder);
        }

        internal static string TrackGroupIdFor(MapLabel label) {
            if (!hasMapLabels) throw new MissingMethodException(typeof(MapBuilder).FullName, "TrackGroupIdFor");
            return CallTrackGroupIdFor(label);
        }

        internal static HashSet<MapIcon> MapIcons(MapBuilder builder) {
            if (builder == null) return null;
            if (!hasMapIcons) throw new MissingFieldException(typeof(MapBuilder).FullName, "_mapIcons");
            return ReadMapIcons(builder);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Dictionary<MapLabel, string> ReadMapLabels(MapBuilder builder) => builder._mapLabels;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static string CallTrackGroupIdFor(MapLabel label) => MapBuilder.TrackGroupIdFor(label);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static HashSet<MapIcon> ReadMapIcons(MapBuilder builder) => builder._mapIcons;

        // --- GameInput press claim ---
        internal static void RequirePressClaimGate() {
            if (!hasPressClaim) throw new InvalidOperationException("Native popup blocker and press claim gates unavailable");
        }

        internal static bool IsPrimaryPressClaimed(GameInput input) {
            if (!hasPressClaim) throw new InvalidOperationException("Native popup blocker and press claim gates unavailable");
            return ReadPrimaryPressClaimed(input);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadPrimaryPressClaimed(GameInput input) {
            var state = input?.pressInput?._primaryState;
            if (state == null) throw new InvalidOperationException("Native primary press state unavailable");
            return state._startedThisFrame && state._pressClaimed;
        }

        // --- Window ---
        internal static bool HasWindowPrefabWiring(Window template) {
            if (template == null || !hasWindowWiring) return false;
            return template.contentRectTransform != null && ReadWindowWiringPresent(template);
        }

        internal static bool TryNotifyWindowPositioned(Window window, out string problem) {
            var moved = windowDidPositionField?.GetValue(window) as Action<Vector2>;
            if (moved == null) {
                problem = "the native window exposes no moved event";
                return false;
            }
            moved(window.GetPosition());
            problem = null;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadWindowWiringPresent(Window template) => template.draggablePanel != null && template.resizer != null;

        // --- UITooltipController ---
        internal static CanvasGroup TooltipCalloutGroup(UITooltipController controller) {
            if (controller == null || !hasTooltipCallout) return null;
            return ReadTooltipCalloutGroup(controller);
        }

        internal static bool IsTooltipVisible(UITooltipController controller) {
            if (controller == null || !hasTooltipVisible) return false;
            return ReadTooltipVisible(controller);
        }

        internal static bool HasLastShownTooltip(UITooltipController controller) {
            if (controller == null || !hasTooltipLastShown) return false;
            return !ReadLastShownTooltip(controller).IsEmpty;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static CanvasGroup ReadTooltipCalloutGroup(UITooltipController controller) => controller._calloutCanvasGroup;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ReadTooltipVisible(UITooltipController controller) => controller._isVisible;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static TooltipInfo ReadLastShownTooltip(UITooltipController controller) => controller._lastShownTooltip;

        // --- Preferences ---
        internal static MethodInfo PreferencesBuildTabsMethod() {
            var target = HarmonyHost.FindMethod(typeof(PreferencesBuilder), "BuildTabs", typeof(UITabbedPanelBuilder));
            if (target == null || target.ReturnType != typeof(void)) throw new MissingMethodException("PreferencesBuilder.BuildTabs");
            return target;
        }

        // --- ImageConversion (UnityEngine.ImageConversionModule targets netstandard 2.1, above net472) ---
        static readonly MethodInfo loadImageMethod = Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule")
            ?.GetMethod("LoadImage", new[] { typeof(Texture2D), typeof(byte[]), typeof(bool) });

        internal static bool LoadImage(Texture2D texture, byte[] bytes, bool markNonReadable) =>
            loadImageMethod != null && (bool)loadImageMethod.Invoke(null, new object[] { texture, bytes, markNonReadable });
    }
}
