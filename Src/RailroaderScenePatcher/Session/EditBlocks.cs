// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Why the window can't edit right now, in words for the player. Each question returns null when editing is
    // possible; the window shows the reason on the controls it disables.
    internal sealed class EditBlocks {
        const string RecoveryHint = " Open Session details for recovery options.";
        const string PendingSelection = "Confirm or cancel the world selection to edit.";
        const string GizmoDragged = "Release the gizmo to apply, or press Escape to cancel.";

        readonly PatcherBehaviour host;

        internal EditBlocks(PatcherBehaviour host) {
            this.host = host;
        }

        // Why the inspected object can't be edited because its file holds several modifications for it; null else.
        // Read on request, not every frame: the answer resolves the object in the scene.
        internal string SeveralModifications { get; private set; }

        internal void ReadSeveralModifications() {
            var identity = host.Selected?.Identity;
            var attachment = host.Editor.Attachment;
            if (attachment == null || identity == null) {
                SeveralModifications = null;
                return;
            }
            try {
                SeveralModifications = attachment.Session.SeveralModificationsBlock(identity);
            } catch (InvalidOperationException) {
                SeveralModifications = null;
            }
        }

        // Blocks any edit, whatever is inspected.
        internal string EditingBlock() {
            var session = SessionBlock();
            if (session != null) return session;
            if (host.Input.Selection?.Pending != null) return PendingSelection;
            return host.PlacementGizmo.Dragging ? GizmoDragged : null;
        }

        // Blocks an edit of the inspected object.
        internal string EditBlock() => ObjectEditBlock() ?? SeveralModifications;

        internal string ObjectEditBlock() {
            var session = SessionBlock();
            if (session != null) return session;
            var blocked = host.Editor.Attachment.Session.Blocked;
            if (blocked != null) return blocked + RecoveryHint;
            if (host.Input.Selection?.Pending != null) return PendingSelection;
            if (host.Kind.IsStarter && StarterBlock() is string starterBlock) return starterBlock;
            var inspector = CommandBand.InspectorEditBlock(host.Kind.Editable, host.Selected);
            if (inspector != null) return inspector;
            if (host.PlacementGizmo.Dragging) return GizmoDragged;
            var gone = (GameObject)host.Selected.Handle == null;
            return gone ? "The inspected object no longer exists. Refresh the inventory." : null;
        }

        // Blocks an edit of the inspected starter placement marker.
        internal string StarterEditBlock() => StarterBlock() ?? SeveralModifications;

        internal string StarterBlock() => EditingBlock() ?? GoneBlock();

        // Blocks the actions in the window's footer.
        internal string FooterEditBlock() {
            var editing = EditingBlock();
            if (editing != null) return editing;
            var blocked = host.Editor.Attachment.Session.Blocked;
            return blocked != null ? blocked + RecoveryHint : GoneBlock();
        }

        // No editing session, or a file that another action holds.
        string SessionBlock() {
            if (host.Editor.Attachment == null) {
                var status = host.Editor.EditingStatus;
                return String.IsNullOrEmpty(status) ? "Editing is unavailable." : status;
            }
            return host.FilePanel.LockReason;
        }

        string GoneBlock() => InspectedKind.Alive(host.Selected) ? null : DuplicateState.Gone;
    }
}
