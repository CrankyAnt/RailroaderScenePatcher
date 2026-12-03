// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UI.Builder;
using UI.Map;
using UI.PreferencesWindow;

namespace RailroaderScenePatcher {
    // JIT-isolated access and Harmony target lookups for non-public Railroader UI internals (ADR 0004).
    internal static class UiAccess {
        const BindingFlags Flags = HarmonyHost.AllFlags;

        static readonly bool hasMapLabels = CheckMapLabels();
        static readonly bool hasMapIcons = CheckMapIcons();

        static bool CheckMapLabels() {
            var field = typeof(MapBuilder).GetField("_mapLabels", Flags);
            var group = HarmonyHost.FindMethod(typeof(MapBuilder), "TrackGroupIdFor", typeof(MapLabel));
            return field != null && typeof(IDictionary).IsAssignableFrom(field.FieldType) && group != null;
        }

        static bool CheckMapIcons() {
            var field = typeof(MapBuilder).GetField("_mapIcons", Flags);
            return field != null && typeof(IEnumerable).IsAssignableFrom(field.FieldType);
        }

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

        internal static MethodInfo PreferencesBuildTabsMethod() {
            var target = HarmonyHost.FindMethod(typeof(PreferencesBuilder), "BuildTabs", typeof(UITabbedPanelBuilder));
            if (target == null || target.ReturnType != typeof(void)) throw new MissingMethodException("PreferencesBuilder.BuildTabs");
            return target;
        }
    }
}
