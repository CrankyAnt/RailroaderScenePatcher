// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using UI.Windows;
using UnityEngine;
using GameWindow = UI.Windows.Window;

namespace RailroaderScenePatcher.UI.Window {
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
}
