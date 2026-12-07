// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using UI.Windows;
using UnityEngine;
using GameWindow = UI.Windows.Window;

namespace RailroaderScenePatcher.UI.Window {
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
}
