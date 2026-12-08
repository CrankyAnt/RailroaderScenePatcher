// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using UI.Builder;
using UI.Windows;
using UnityEngine;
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

    // The main window: the outliner and the inspector.
    public sealed class ScenePatchWindow : PatcherWindowBase {
        internal const string WindowIdentifier = "crankyant/scene-patcher/inspector";
        internal const int DefaultWidth = 734;
        internal const int DefaultHeight = 660;
        internal const int MinimumWidth = 704;
        internal const int MinimumHeight = 470;

        public override string Identifier => WindowIdentifier;

        public override WindowConfig Config => WindowConfig.Resizable(
            new Vector2Int(DefaultWidth, DefaultHeight),
            new Vector2Int(MinimumWidth, MinimumHeight),
            GameWindow.Position.UpperLeft);

        protected override string Title { get; set; } = "Scene Patcher";
    }

    public sealed class HelpWindow : PatcherWindowBase {
        internal const string WindowIdentifier = "crankyant/scene-patcher/help";
        internal const int Width = (int)PanelPlacement.HelpWidth;
        internal const int DefaultHeight = 300;
        internal const int MinimumWidth = 260;
        internal const int MinimumHeight = 120;

        public override string Identifier => WindowIdentifier;

        public override WindowConfig Config => WindowConfig.Resizable(
            new Vector2Int(Width, DefaultHeight),
            new Vector2Int(MinimumWidth, MinimumHeight),
            GameWindow.Position.UpperLeft);

        protected override string Title { get; set; } = "Scene Patcher help";
    }

    public sealed class SessionDetailsWindow : PatcherWindowBase {
        internal const string WindowIdentifier = "crankyant/scene-patcher/session-details";
        internal const int DefaultWidth = 420;
        internal const int DefaultHeight = 420;
        internal const int MinimumWidth = 360;
        internal const int MinimumHeight = 320;

        public override string Identifier => WindowIdentifier;

        public override WindowConfig Config => WindowConfig.Resizable(
            new Vector2Int(DefaultWidth, DefaultHeight),
            new Vector2Int(MinimumWidth, MinimumHeight),
            GameWindow.Position.UpperLeft);

        protected override string Title { get; set; } = "Session details";
    }
}
