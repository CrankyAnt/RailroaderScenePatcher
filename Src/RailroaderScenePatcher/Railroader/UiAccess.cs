// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Reflection;
using UI.Builder;
using UI.PreferencesWindow;

namespace RailroaderScenePatcher {
    // JIT-isolated access and Harmony target lookups for non-public Railroader UI internals (ADR 0004).
    internal static class UiAccess {
        internal static MethodInfo PreferencesBuildTabsMethod() {
            var target = HarmonyHost.FindMethod(typeof(PreferencesBuilder), "BuildTabs", typeof(UITabbedPanelBuilder));
            if (target == null || target.ReturnType != typeof(void)) throw new MissingMethodException("PreferencesBuilder.BuildTabs");
            return target;
        }
    }
}
