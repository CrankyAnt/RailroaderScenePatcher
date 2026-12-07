// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using UI.Builder;
using UI.Windows;
using GameWindow = UI.Windows.Window;

namespace RailroaderScenePatcher.UI.Window {
    // A native game window whose content the patcher builds.
    public abstract class PatcherWindowBase : BuilderWindowBase {
        internal Action<UIPanelBuilder> Build;

        internal GameWindow NativeWindow => Window;

        protected override void BuildContent(UIPanelBuilder builder) {
            Build?.Invoke(builder);
        }

        internal void Refresh() {
            RebuildPanel();
        }

        internal void Remove() {
            Build = null;
            gameObject.SetActive(false);
            Destroy(gameObject);
        }
    }
}
