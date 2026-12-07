// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // The new-game setups that read a starter placement marker, which the inventory lists among the marker's bindings.
    internal static class StarterReaders {
        const string ShownFrom = "Read by ";

        internal static bool IsReader(string bindingLine) =>
            bindingLine.StartsWith(StarterPlacements.ReaderPrefix, StringComparison.Ordinal);

        internal static void DrawUsedBy(ScenePatcherUi ui, UIPanelBuilder builder, SceneObservation marker) {
            ui.Section(builder, "Used by");
            var readers = marker.Bindings.Where(IsReader).ToArray();
            if (readers.Length == 0) ui.Line(builder, "No active setup", null, null);
            foreach (var reader in readers) {
                ui.PlainLabel(builder, reader.Substring(ShownFrom.Length));
            }
        }
    }
}
