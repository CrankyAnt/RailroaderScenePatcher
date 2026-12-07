// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Shows what changed in the scene without an edit in the window: objects that Undo or Redo replayed, and
    // objects that moved with their track. Their rows are read again two frames later.
    internal sealed class HistoryReplay {
        readonly PatcherBehaviour host;
        readonly List<TargetIdentity> replayed = new List<TargetIdentity>();
        readonly List<object> moved = new List<object>();
        // The frame at which the rows are read again; 0 when nothing waits.
        int dueFrame;

        internal HistoryReplay(PatcherBehaviour host) {
            this.host = host;
        }

        internal bool Pending => dueFrame != 0;

        // Called by the editing session inside the Map Editor's Undo and Redo.
        internal void Replayed(TargetIdentity identity) => replayed.Add(identity);

        internal void Moved(object handle) {
            if (!moved.Any(known => ReferenceEquals(known, handle))) moved.Add(handle);
        }

        internal void Cancel() {
            dueFrame = 0;
            replayed.Clear();
            moved.Clear();
        }

        // Runs every frame.
        internal void Tick() {
            var waiting = replayed.Count != 0 || moved.Count != 0;
            if (waiting && dueFrame == 0) Schedule();
            if (dueFrame == 0 || Time.frameCount < dueFrame) return;
            dueFrame = 0;
            Show();
            replayed.Clear();
            moved.Clear();
            host.Window.RequestRefresh();
        }

        void Schedule() {
            dueFrame = Time.frameCount + EditRefresh.SettleFrames;
            host.Scan.OwnChange();
            host.Scan.Inventory?.CancelFreshnessCheck();
            if (replayed.Count != 0) host.Feedback.HistoryMoved();
        }

        void Show() {
            var selectedBefore = host.Selected;
            if (host.Scan.Inventory != null) ReobserveReplayed();
            var replayChangedSelection = !ReferenceEquals(host.Selected, selectedBefore);
            if (host.Scan.Inventory != null) ReobserveMoved();
            if (!ReferenceEquals(host.Selected, selectedBefore)) host.Fields.ReadPlacement();
            if (replayChangedSelection) host.CrossingConnections.ReadOpenAfterReplay();
        }

        void ReobserveReplayed() {
            var scan = host.Scan;
            foreach (var identity in replayed.ToArray()) {
                var entry = scan.Inventory.Entries.FirstOrDefault(listed => TargetIdentity.SameObject(listed.Identity, identity));
                if (entry != null) scan.ReobserveWithMarkerIdHolders(entry);
            }
        }

        void ReobserveMoved() {
            var scan = host.Scan;
            foreach (var handle in moved.ToArray()) {
                var rows = scan.Inventory.Entries.Where(listed => ReferenceEquals(listed.Handle, handle)).ToArray();
                foreach (var entry in rows) {
                    // Reading one row again can replace the rows after it.
                    if (scan.Lists(entry)) scan.Reobserve(entry);
                }
            }
        }
    }
}
