// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

namespace RailroaderScenePatcher.Core.Scene {
    public readonly struct ScreenTriangle {
        public ScreenTriangle(ScreenPoint a, ScreenPoint b, ScreenPoint c) {
            A = a;
            B = b;
            C = c;
        }

        public ScreenPoint A { get; }
        public ScreenPoint B { get; }
        public ScreenPoint C { get; }
    }
}
