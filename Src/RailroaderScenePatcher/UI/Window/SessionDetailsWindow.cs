// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using UI.Windows;
using UnityEngine;
using GameWindow = UI.Windows.Window;

namespace RailroaderScenePatcher.UI.Window {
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
