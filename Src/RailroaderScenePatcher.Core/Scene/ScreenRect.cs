// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

namespace RailroaderScenePatcher.Core.Scene {
    // A rectangle in screen pixels, y down, kept as its edges.
    public readonly struct ScreenRect {
        public ScreenRect(float x, float y, float width, float height)
            : this(new ScreenPoint(x, y), new ScreenPoint(x + width, y + height)) { }

        ScreenRect(ScreenPoint min, ScreenPoint max) {
            X = min.X;
            Y = min.Y;
            Right = max.X;
            Bottom = max.Y;
        }

        public double X { get; }
        public double Y { get; }
        public double Width => Right - X;
        public double Height => Bottom - Y;
        public double Right { get; }
        public double Bottom { get; }

        // Native screen edges are floats. Preserve their exact values while clipping in doubles,
        // so converting submitted vertices back to floats cannot round across a clipping edge.
        public static ScreenRect FromEdges(float left, float top, float right, float bottom) =>
            new ScreenRect(new ScreenPoint(left, top), new ScreenPoint(right, bottom));
    }
}
