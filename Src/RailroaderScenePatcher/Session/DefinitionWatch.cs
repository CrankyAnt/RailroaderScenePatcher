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

        readonly PatcherBehaviour host;
        readonly SuppliedDefinitions definitions = new SuppliedDefinitions();
        float nextCompare;

        internal DefinitionWatch(PatcherBehaviour host) {
            this.host = host;
        }

        // True when a file changed since the scan, or the files can't be read.
        internal bool Stale => definitions.Stale;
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

        // Runs every frame: after an edit, shows the files as they are now once the scene is at rest.
        internal void ShowWhenOutdated() {
            var inventory = host.Scan.Inventory;
            if (!definitions.ShownOutdated || inventory == null) return;
            if (host.AfterEdit.Pending || host.Replay.Pending || inventory.RefreshInProgress) return;
            definitions.Shown();
            try {
                SessionDetails = Details();
            } catch (Exception e) {
                host.Reports.AddMapEditorDiagnostic(PatcherLog.Reason(e, useBaseException: true));
            }
            host.Window.RequestRefresh();
        }

        string Details() => definitions.SessionDetails(host.Scan.Inventory, host.Editor.Attachment?.Session);
    }
}
