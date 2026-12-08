// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.UI.Panels;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Shows what changed in the scene without an edit in the window: objects that Undo or Redo replayed, and
    // objects that moved with their track. Their rows are read again two frames later.
    internal sealed class HistoryReplay {
        readonly WindowHost window;
        readonly InventoryScan scan;
        readonly EditFeedback feedback;
        readonly InspectedObject inspected;
        readonly EditFields fields;
        readonly CrossingConnectionsPanel crossingConnections;
        readonly List<TargetIdentity> replayed = new List<TargetIdentity>();
        readonly List<object> moved = new List<object>();
        // The frame at which the rows are read again; 0 when nothing waits.
        int dueFrame;

        internal HistoryReplay(
            WindowHost window, InventoryScan scan, EditFeedback feedback, InspectedObject inspected, EditFields fields,
            CrossingConnectionsPanel crossingConnections) {
            this.window = window;
            this.scan = scan;
            this.feedback = feedback;
            this.inspected = inspected;
            this.fields = fields;
            this.crossingConnections = crossingConnections;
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

        internal void Tick() {
            var waiting = replayed.Count != 0 || moved.Count != 0;
            if (waiting && dueFrame == 0) Schedule();
            if (dueFrame == 0 || Time.frameCount < dueFrame) return;
            dueFrame = 0;
            Show();
            replayed.Clear();
            moved.Clear();
            window.RequestRefresh();
        }

        void Schedule() {
            dueFrame = Time.frameCount + EditRefresh.SettleFrames;
            scan.OwnChange();
            scan.Inventory?.CancelFreshnessCheck();
            if (replayed.Count != 0) feedback.HistoryMoved();
        }

        void Show() {
            var selectedBefore = inspected.Row;
            if (scan.Inventory != null) ReobserveReplayed();
            var replayChangedSelection = !ReferenceEquals(inspected.Row, selectedBefore);
            if (scan.Inventory != null) ReobserveMoved();
            if (!ReferenceEquals(inspected.Row, selectedBefore)) fields.ReadPlacement();
            if (replayChangedSelection) crossingConnections.ReadOpenAfterReplay();
        }

        void ReobserveReplayed() {
            foreach (var identity in replayed.ToArray()) {
                var entry = scan.Inventory.Entries.FirstOrDefault(listed => TargetIdentity.SameObject(listed.Identity, identity));
                if (entry != null) scan.ReobserveWithMarkerIdHolders(entry);
            }
        }

        void ReobserveMoved() {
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
