// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;

namespace RailroaderScenePatcher.UI.Window {
    // What the full window showed when it was last built. While the outliner would still list the same rows,
    // a change of the inspected object rebuilds only the left command band and the inspector.
    internal sealed class BuiltWindow {
        readonly bool locked;
        readonly bool duplicateOpen;
        readonly bool byPlace;
        readonly IReadOnlyList<SceneObservation> entries;
        readonly int entryCount;
        readonly string emptyReason;
        readonly string changeKey;
        readonly OutlinerFilter filter;

        internal BuiltWindow(PatcherBehaviour host) {
            locked = host.FilePanel.Locked;
            duplicateOpen = host.Duplicate.Open;
            entries = host.Scan.Inventory?.Entries;
            entryCount = entries?.Count ?? 0;
            emptyReason = InventoryPresentationState.EmptyListReason(host.Scan.Inventory);
            filter = host.Outliner.Filter;
            byPlace = OutlinerGrouping.ByPlace;
            changeKey = $"{host.Editor.ChangeStamp() ?? ""}|{host.Editor.Attachment?.Session.ModificationCount ?? 0}";
            ShowSelection(host);
        }

        internal SceneObservation Selected { get; private set; }
        internal string CrossingKey { get; private set; }

        // A locked file and an open duplicate form draw the whole window differently, so neither allows a partial rebuild.
        internal bool OutlinerUnchanged(PatcherBehaviour host) {
            var now = new BuiltWindow(host);
            var plainWindow = !locked && !now.locked && !duplicateOpen && !now.duplicateOpen;
            var sameEntries = ReferenceEquals(entries, now.entries) && entryCount == now.entryCount && emptyReason == now.emptyReason;
            var sameView = filter == now.filter && byPlace == now.byPlace;
            return plainWindow && sameEntries && sameView && changeKey == now.changeKey;
        }

        // Records the selection that the rebuilt sections now show.
        internal void ShowSelection(PatcherBehaviour host) {
            Selected = host.Inspected.Row;
            CrossingKey = host.Outliner.CrossingNodeKey;
        }
    }
}
