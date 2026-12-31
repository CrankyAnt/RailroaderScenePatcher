// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

public sealed class HandlePress
{
    const double DragPixels = 4;
    readonly ScreenPoint pressed;
    bool dragging;

    public HandlePress(ScreenPoint pressed) => this.pressed = pressed;

    public bool Drags(ScreenPoint at, bool cameraMoved)
    {
        double x = at.X - pressed.X,
            y = at.Y - pressed.Y;
        dragging |= cameraMoved || Math.Sqrt(x * x + y * y) >= DragPixels;
        return dragging;
    }
}
