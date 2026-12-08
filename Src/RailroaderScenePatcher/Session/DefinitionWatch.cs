// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Watches the scene patch files of the loaded mods as they were when the scene was last scanned. It tells when a
    // file changed since, and holds the text about them that Session details shows.
    internal sealed class DefinitionWatch {
        const float CompareSeconds = 2f;

        readonly InventoryScan scan;
        readonly EditRefresh editRefresh;
        readonly HistoryReplay replay;
        readonly PatcherReports reports;
        readonly WindowHost window;
        readonly EditorLink editor;
        readonly SuppliedDefinitions definitions = new SuppliedDefinitions();
        float nextCompare;

        internal DefinitionWatch(
            InventoryScan scan, EditRefresh editRefresh, HistoryReplay replay, PatcherReports reports, WindowHost window,
            EditorLink editor) {
            this.scan = scan;
            this.editRefresh = editRefresh;
            this.replay = replay;
            this.reports = reports;
            this.window = window;
            this.editor = editor;
        }

        // True when a file changed since the scan, or the files can't be read.
        internal bool Stale => definitions.Stale;

        // True when the window shows a scene that was not scanned, or that changed since the scan.
        internal bool ScanOutdated => scan.Inventory == null || scan.Inventory.IsStale || Stale;
        internal string SessionDetails { get; private set; } = "";

        internal void Edited() => definitions.Edited();
        internal void Written(string mod, string text) => definitions.Written(mod, text);

        internal void StartNewLoad() {
            SessionDetails = "";
            definitions.Reset();
        }

        // A whole scan just read the scene: the files of this moment are what the inventory describes.
        internal void ReadAfterScan() {
            definitions.Read(ModScenePatchFiles.Discover());
            SessionDetails = Details();
        }

        internal void CompareWhenDue() {
            if (Time.unscaledTime < nextCompare) return;
            nextCompare = Time.unscaledTime + CompareSeconds;
            try {
                definitions.Compare(ModScenePatchFiles.Discover());
            } catch {
                definitions.Unreadable();
            }
        }

        // After an edit, shows the files as they are now once the scene is at rest.
        internal void ShowWhenOutdated() {
            var inventory = scan.Inventory;
            if (!definitions.ShownOutdated || inventory == null) return;
            if (editRefresh.Pending || replay.Pending || inventory.RefreshInProgress) return;
            definitions.Shown();
            try {
                SessionDetails = Details();
            } catch (Exception e) {
                reports.AddMapEditorDiagnostic(PatcherLog.Reason(e, useBaseException: true));
            }
            window.RequestRefresh();
        }

        string Details() => definitions.SessionDetails(scan.Inventory, editor.Attachment?.Session);
    }
}
