// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.World {
    // [DEBUG-fixf] Temporary diagnostic for the group frame of the inspected object; remove after the diagnosis.
    internal static class FrameTrace {
        const string Tag = "[DEBUG-fixf] ";
        static readonly LogOnChange changes = new LogOnChange();
        // Handle of the inspected object; set by the overlay each pass.
        internal static object Inspected;
        // Who asks for a group piece read: "overlay" or "gizmo".
        internal static string Reader = "?";
        internal static bool Traced(object handle) => PatcherLog.DebugEnabled && handle != null && ReferenceEquals(handle, Inspected);
        // Logs text when signature changed for key.
        internal static void Note(string key, string signature, Func<string> text) {
            if (!PatcherLog.DebugEnabled || !changes.Changed(key, signature)) return;
            PatcherLog.Debug(Tag + text());
        }
        internal static string Box(IReadOnlyList<WorldPoint> box) {
            if (box == null || box.Count == 0) return "no box";
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            foreach (var p in box) { x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); z0 = Math.Min(z0, p.Z); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); z1 = Math.Max(z1, p.Z); }
            return "axis-aligned size " + N(x1 - x0) + " x " + N(y1 - y0) + " x " + N(z1 - z0) + " m (x/y/z), y from " + N(y0) + " to " + N(y1)
                + ", centre " + N((x0 + x1) / 2) + "/" + N((y0 + y1) / 2) + "/" + N((z0 + z1) / 2) + ", " + box.Count + " corners";
        }
        internal static string Piece(ObjectMarkingGroupPiece piece) => piece == null ? "no piece" : Box(piece.Box) + (piece.Spread ? ", spread" : "");
        internal static string N(double value) => Math.Round(value, 1).ToString(CultureInfo.InvariantCulture);
    }
}
