// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // The scene inventory of the loaded world and how fresh it is. A freshness check compares the inventory with the
    // scene in small steps spread over frames. A completed pass at an unchanged Map Editor history means the
    // inventory still describes the scene, so an edit can trust the rows it works on.
    internal sealed class InventoryScan {
        internal const double EditCheckBudgetMs = 8;
        const double IdleCheckBudgetMs = 2;
        const float ComparedSeconds = 120;
        const float IdleCheckSeconds = 5f;
        const int IdleCheckFrames = 3;

        readonly PatcherBehaviour host;
        readonly Stopwatch stepClock = new Stopwatch();
        // The Map Editor history at the last completed pass, at the start of the running pass, and as last seen.
        string comparedKey;
        string passKey;
        string idleKey;
        float comparedAt;
        float nextIdleCheck;
        // A history change waits for a check with the larger budget, without the idle pauses.
        bool urgentCheck;
        bool staleLogged = true;

        internal InventoryScan(PatcherBehaviour host) {
            this.host = host;
        }

        // Null outside the Map Editor.
        internal SceneInventory Inventory { get; private set; }

        // How current a value read from the inventory is.
        internal ReferenceStatus ObservedStatus => ReferenceReadout.Current(ReferenceStatus.Observed, Inventory?.IsStale == true);

        internal void Create() => Inventory = NewInventory();

        // The same world loads again: an inventory starts empty and no pass of the previous load counts.
        internal void StartNewLoad() {
            if (Inventory != null) {
                Inventory = NewInventory();
                staleLogged = true;
            }
            comparedKey = null;
            passKey = null;
            idleKey = null;
            urgentCheck = false;
        }

        internal void Release() => Inventory = null;

        // A stepped scan builds the outliner of its entries before it shows them, so the first draw after the scan doesn't.
        SceneInventory NewInventory() {
            return new SceneInventory(host.World.Native, entries => OutlinerGrouping.Prepared(entries, host.Outliner.TrackPoint));
        }

        // The references between scene objects as the last scan found them; null when they may be out of date.
        internal ReferenceScan KnownReferrers() {
            var current = host.World.InMapEditor && Inventory != null && !Inventory.IsStale;
            return current && (host.Edits.Running || Compared()) ? NativeInventory.LastReferrers : null;
        }

        // True when a pass completed recently at the Map Editor history of this moment.
        internal bool Compared() {
            if (Inventory == null || Inventory.IsStale || comparedKey == null) return false;
            return comparedKey == host.Editor.ChangeStamp() && Time.unscaledTime - comparedAt < ComparedSeconds;
        }

        // Advances the freshness check for at most the budget.
        internal void Step(double budgetMs) {
            if (!Inventory.CheckInProgress) passKey = host.Editor.ChangeStamp();
            var passesBefore = Inventory.CompletedPasses;
            stepClock.Restart();
            Inventory.AdvanceFreshnessCheck(() => stepClock.Elapsed.TotalMilliseconds < budgetMs);
            if (Inventory.CompletedPasses == passesBefore) return;
            comparedKey = passKey;
            comparedAt = Time.unscaledTime;
        }

        // The patcher changed the scene itself: a pass that held for the previous history holds for the new one.
        internal void OwnChange() {
            var now = host.Editor.ChangeStamp();
            if (comparedKey != null && comparedKey == idleKey) comparedKey = now;
            idleKey = now;
            host.Definitions.Edited();
        }

        // A whole scan just read the scene, so the inventory counts as compared at this moment.
        internal void MarkScanned() {
            comparedKey = host.Editor.ChangeStamp();
            idleKey = comparedKey;
            comparedAt = Time.unscaledTime;
            urgentCheck = false;
            nextIdleCheck = Time.unscaledTime + IdleCheckSeconds;
        }

        // Checks freshness while the window is open and nothing else reads or changes the scene.
        internal void Tick(bool open) {
            if (host.World.InMapEditor && open && Inventory != null) {
                ObserveHistory();
                host.Feedback.FlushHistoryNotice();
                CheckWhenIdle();
                host.Definitions.CompareWhenDue();
            } else {
                Inventory?.CancelFreshnessCheck();
            }
            LogStale();
        }

        void ObserveHistory() {
            var key = host.Editor.ChangeStamp();
            if (key == idleKey) return;
            idleKey = key;
            urgentCheck = true;
            nextIdleCheck = 0;
            host.Feedback.HistoryMoved();
        }

        void CheckWhenIdle() {
            var previewing = host.PlacementGizmo.Dragging;
            if (previewing) Inventory.CancelFreshnessCheck();
            var sceneBusy = host.Requests.Pending || previewing || host.EditRefresh.Pending || host.Replay.Pending
                || Inventory.RefreshInProgress;
            var due = Inventory.CheckInProgress || Time.unscaledTime >= nextIdleCheck;
            var thisFrame = urgentCheck || Time.frameCount % IdleCheckFrames == 0;
            if (sceneBusy || !due || !thisFrame) return;
            Step(urgentCheck ? EditCheckBudgetMs : IdleCheckBudgetMs);
            if (Inventory.CheckInProgress) return;
            nextIdleCheck = Time.unscaledTime + IdleCheckSeconds;
            urgentCheck = false;
        }

        void LogStale() {
            if (Inventory == null || Inventory.IsStale == staleLogged) return;
            staleLogged = Inventory.IsStale;
            if (staleLogged) PatcherLog.Debug($"Scene inventory became stale: {Inventory.StaleReason}");
        }

        internal bool Lists(SceneObservation entry) => Inventory.Entries.Any(listed => ReferenceEquals(listed, entry));

        // Reads one entry and the entries related to it again, and moves the selection to the new row. Returns the
        // new row; null when the inventory can't read the entry by itself.
        internal SceneObservation Reobserve(SceneObservation entry) {
            var updated = Inventory.ReobserveRelated(entry);
            if (updated != null) KeepSelection(entry, updated);
            return updated;
        }

        // As Reobserve, and reads again the other objects that hold the entry's replacement marker ID.
        internal SceneObservation ReobserveWithMarkerIdHolders(SceneObservation entry) {
            var updated = Reobserve(entry);
            if (updated == null) return null;
            foreach (var holder in InventoryPresentationState.OtherMarkerIdHolders(Inventory.Entries, entry, updated)) {
                if (Lists(holder)) Reobserve(holder);
            }
            return updated;
        }

        void KeepSelection(SceneObservation before, SceneObservation updated) {
            var selected = host.Inspected.Row;
            if (ReferenceEquals(selected, before)) {
                host.Inspected.Row = updated;
            } else if (selected != null && !Lists(selected)) {
                host.Inspected.Row = host.InventoryPresentation.CurrentSelection(Inventory, selected);
            }
        }
    }
}
