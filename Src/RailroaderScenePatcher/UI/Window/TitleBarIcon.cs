// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // What the title bar needs to add one icon button.
    internal sealed class TitleBarIcon {
        // The object name of the button.
        internal string Name;
        // Names the icon when adding it fails.
        internal string ProblemLabel;
        internal Sprite Sprite;
        internal Action Click;
        internal Func<TooltipInfo> Tooltip;
    }
}
