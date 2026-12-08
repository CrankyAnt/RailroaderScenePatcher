// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.UI.Window;
using RailroaderScenePatcher.World;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // The world as the window's pointer sees it: the spatial selection that marks and picks scene objects, and the
    // blocker that keeps the pointer from the game where the window or one of its actions needs it. Every frame the
    // blocker is told which regions the window covers and which actions are open.
    internal sealed class WorldInput {
        readonly PatcherBehaviour host;
        // The Map Editor history at which the selection last read the ground surface.
        string surfaceStamp;

        internal WorldInput(PatcherBehaviour host) {
            this.host = host;
        }

        // Null outside the Map Editor.
        internal SpatialSelection Selection { get; private set; }
        // Null outside the Map Editor and when world selection couldn't be set up.
        internal InspectionInputBlocker Blocker { get; private set; }

        internal void SetUp() {
            Selection = new SpatialSelection(host.World.Native, () => host.Scan.Inventory?.Entries, host.GroupPiece.Of);
            try {
                Blocker = host.gameObject.AddComponent<InspectionInputBlocker>();
                Blocker.Initialize(Selection.WorldInput);
                Blocker.RefreshRegions = SyncRegions;
                Blocker.ResolveInspectionClick = point => host.Window.Open && !host.Requests.Busy
                    ? Selection.ResolveInspectionClick(point, host.Window.Presentation.VisibleUi.WorldBounds())
                    : default;
                Blocker.ScrollChoiceList = Selection.ScrollChoiceList;
            } catch (Exception e) {
                Blocker?.Release();
                Blocker = null;
                var reason = PatcherLog.Reason(e, useBaseException: true);
                var problem = $"The patcher couldn't set up world selection: {reason}.";
                host.Reports.Report("inspection-input", $"{problem} {PatcherLog.ReportToAuthor}");
            }
        }

        internal void Release() {
            Blocker?.Release();
            Blocker = null;
            Selection?.Release();
            Selection = null;
        }

        // An Undo, Redo or edit can change the ground, so the selection reads the surface again.
        internal void ClearSurfaceOnChange() {
            var stamp = host.Editor.ChangeStamp();
            if (stamp == surfaceStamp) return;
            surfaceStamp = stamp;
            Selection?.ClearSurface();
        }

        internal void SyncRegions() {
            if (Blocker == null) return;
            var presentation = host.Window.Presentation;
            var open = host.Window.Open;
            var busy = host.Requests.Busy;
            var entryBounds = presentation == null ? Rect.zero : presentation.Entry.Bounds;
            Blocker.SetRegions(open, open ? presentation.PanelBounds : Rect.zero, entryBounds);
            Blocker.ChoiceListBounds = open && !busy && Selection != null ? Selection.ChoiceListBounds : default;

            var pending = Selection?.Pending;
            var pendingInspectOnly = pending?.InspectOnly == true;
            var pendingEdit = pending != null && !pendingInspectOnly;
            var padBlocks = open && host.PadBinding.EditBlocks();
            PadDistanceGizmo.Blocking = padBlocks;
            var gizmo = host.PlacementGizmo.Controller;
            var gizmoShown = gizmo?.Shown == true || padBlocks;
            host.WorldEdit.Sync(open);
            var editActionOpen = host.WorldEdit.Open;
            var placing = host.Duplicate.Placing;
            Blocker.WorldPicking = open && (pendingEdit || placing);
            Blocker.WorldInspecting = open && pendingInspectOnly;
            Blocker.WorldEditing = open && (busy || pendingEdit || editActionOpen || placing);
            Blocker.GizmoShown = open && gizmoShown;

            var inspector = host.Inspector;
            var placement = inspector.ActiveTab == ScenePatcherUi.PlacementTab;
            var connections = inspector.ActiveTab == ScenePatcherUi.ConnectionsTab;
            var recheckingStandingGizmo = gizmo?.Holding == true && host.Requests.Place == FeedbackPlace.Gizmo;
            var editing = pendingEdit || editActionOpen || placing || (busy && !recheckingStandingGizmo);
            var editingPadField = connections && host.PadBinding.FieldEdited;
            WorldInputHooks.GizmoEditOpen = open && (placement || connections) && (editing || editingPadField);

            var selected = host.Inspected.Row;
            var isPad = host.Inspected.IsPad;
            var placesWithGizmo = placement && inspector.PlacementTab.Mode == CommandBand.GizmoMode && !isPad;
            var gizmoContext = open && !host.Guided.Enabled && selected != null && (placesWithGizmo || (connections && isPad));
            WorldInputHooks.PlacementContext(gizmoContext ? selected.Handle : null);
        }
    }
}
