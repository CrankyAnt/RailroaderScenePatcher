// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Railroader;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // What the Escape key cancels in the window. The patcher takes the key from the game only while there is
    // something to cancel. Each press cancels one thing, in a fixed order.
    internal sealed class EscapeHandling {
        readonly PatcherBehaviour host;
        // True while the patcher's handler is registered with the game.
        bool registered;

        internal EscapeHandling(PatcherBehaviour host) {
            this.host = host;
        }

        // Runs every frame: registers or removes the handler when it starts or stops having something to cancel.
        internal void Tick() {
            var wanted = HasSomethingToCancel();
            if (wanted == registered) return;
            try {
                if (wanted) {
                    UiAccess.RegisterTransientEscapeHandler(Handle);
                } else {
                    UiAccess.UnregisterTransientEscapeHandler();
                }
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true);
                PatcherLog.Debug($"Escape handling for the world choice and the gizmo is unavailable: {reason}");
            }
            registered = wanted;
        }

        internal void Release() {
            if (!registered) return;
            try {
                UiAccess.UnregisterTransientEscapeHandler();
            } catch {
            }
            registered = false;
        }

        bool HasSomethingToCancel() {
            if (host.Requests.Busy) return true;
            if (host.Window.Presentation?.FieldFocused == true) return false;
            if (host.Input.Selection?.Pending != null || host.PlacementGizmo.Dragging) return true;
            return host.PlacementGizmo.EndedRecently || GizmoUnderPointer() || SnapUnderPointer() || host.Duplicate.Placing;
        }

        // Returns true when the key was used, so the game doesn't act on it.
        bool Handle() {
            if (host.Requests.Busy) {
                host.Edits.CancelRequest("you cancelled before the edit ran");
                return true;
            }
            if (host.Duplicate.ReleasePlacing()) {
                host.Window.RequestRefresh();
                return true;
            }
            var selection = host.Input.Selection;
            var step = CommandBand.Escape(
                host.Window.Presentation?.FieldFocused == true,
                selection?.Pending?.ListOpen == true,
                selection?.Pending != null,
                host.PlacementGizmo.Dragging,
                GizmoUnderPointer(),
                SnapUnderPointer());
            if (CommandBand.HandleEscapeChoice(step, () => selection.Pending.CloseList(), host.Choice.Cancel)) {
                host.Choice.Problem = null;
                host.Window.RequestRefresh();
                return true;
            }
            switch (step) {
                case CommandBand.EscapeStep.CancelDrag:
                    CancelDrag();
                    break;
                case CommandBand.EscapeStep.CancelGizmo:
                    if (host.Requests.Place == FeedbackPlace.Gizmo) {
                        host.Edits.CancelRequest("you cancelled the gizmo before the action could run");
                    }
                    host.PlacementGizmo.Cancel();
                    break;
                case CommandBand.EscapeStep.CancelSnap:
                    host.Snapping.Discard();
                    break;
                default:
                    // The press that ended a drag is used up, so it doesn't also reach the game.
                    return host.PlacementGizmo.EndedRecently;
            }
            host.Window.RequestRefresh();
            return true;
        }

        void CancelDrag() {
            if (host.PadBinding.Dragging) {
                host.PadBinding.CancelDrag();
            } else {
                host.PlacementGizmo.Controller.Cancel();
            }
        }

        // The gizmo and the snap cancel only while the pointer is over the window.
        bool GizmoUnderPointer() {
            var gizmoOpen = host.PlacementGizmo.Controller?.Shown == true || host.Requests.Place == FeedbackPlace.Gizmo;
            return PointerOverPanel() && gizmoOpen;
        }

        bool SnapUnderPointer() {
            var snapOpen = host.Snapping.Prepared != null || host.Requests.Place == FeedbackPlace.Snap;
            return PointerOverPanel() && snapOpen;
        }

        bool PointerOverPanel() {
            if (!host.Window.Open) return false;
            var pointer = Input.mousePosition;
            return host.Window.Presentation.PanelBounds.Contains(new Vector2(pointer.x, Screen.height - pointer.y));
        }
    }
}
