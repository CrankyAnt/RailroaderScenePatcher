// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;

namespace RailroaderScenePatcher.UI.Window {
    // The group the inspected object belongs to, and the action that inspects that group. The group is the one the
    // outliner lists the part under, or the crossing whose parts lie under its controller or crossing object.
    internal sealed class GroupLink {
        readonly PatcherBehaviour host;

        internal GroupLink(PatcherBehaviour host) {
            this.host = host;
        }

        // True for a part of a group, a separate part of a standing group and a part of a crossing.
        internal bool HasGroup => InListedGroup || Crossing() != null;

        // "Part of: <group>" or "Separate part" for the inspected object, and its group's path;
        // both null when the object stands alone.
        internal (string PartOf, string GroupPath) PartLine() {
            var selected = host.Inspected.Row;
            if (selected == null) return (null, null);
            var groupPath = ObjectGroups.GroupPathOf(Entries, selected);
            var partOf = InListedGroup ? InventoryPresentationState.PartOf(selected, groupPath) : null;
            if (partOf != null) return (partOf, groupPath);
            // Near the crossing, its controller or crossing object has no mark to click.
            var crossing = Crossing();
            if (crossing == null) return (null, groupPath);
            return (InventoryPresentationState.PartOf(selected, crossing.Label), crossing.Path);
        }

        internal UiAct SelectAct() {
            if (Crossing() != null) return ScenePatcherUi.Slot("Select group", CommandBand.SelectGroupTip, null, SelectCrossing);
            var group = ObjectGroups.SelectableGroupOf(host.Scan.Inventory, host.Inspected.Row);
            var missing = group == null ? $"this part's group isn't in the inventory. {WindowGuidance.ClickRefresh}" : null;
            return ScenePatcherUi.Slot("Select group", CommandBand.SelectGroupTip, missing, SelectListedGroup);
        }

        IReadOnlyList<SceneObservation> Entries => host.Scan.Inventory?.Entries;

        // A separate part goes back only to a listed group that still stands.
        bool SeparateFromGroup => host.Inspected.Row?.SeparatePart == true && ObjectGroups.ShowsSeparateGroup(Entries, host.Inspected.Row);

        bool InListedGroup => ObjectGroups.GroupPathOf(Entries, host.Inspected.Row) != null || SeparateFromGroup;

        CrossingHolder Crossing() => InListedGroup ? null : WholeOutline.CrossingOf(Entries, host.Inspected.Row);

        void SelectListedGroup() => Inspect(ObjectGroups.SelectableGroupOf(host.Scan.Inventory, host.Inspected.Row));

        // A crossing without a row of its own is selected as a node of the outliner.
        void SelectCrossing() {
            var crossing = Crossing();
            if (crossing == null) return;
            if (crossing.Row != null) Inspect(crossing.Row);
            else host.Outliner.SelectCrossingNode(crossing.NodeKey, crossing.Node);
        }

        void Inspect(SceneObservation group) {
            if (group == null || !host.InventoryPresentation.CanSelect(host.Scan.Inventory, group)) return;
            host.CrossingConnections.LeaveCircuitEditor(() => {
                host.PlacementGizmo.Cancel();
                host.Snapping.Clear();
                host.Inspected.Row = host.InventoryPresentation.CurrentSelection(host.Scan.Inventory, group);
                host.Fields.ReadPlacement();
            });
        }
    }
}
