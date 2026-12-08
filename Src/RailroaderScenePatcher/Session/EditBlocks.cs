// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.UI.Panels;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Why the window can't edit right now, in words for the player. Each question returns null when editing is
    // possible; the window shows the reason on the controls it disables.
    internal sealed class EditBlocks {
        const string RecoveryHint = " Open Session details for recovery options.";
        const string PendingSelection = "Confirm or cancel the world selection to edit.";
        const string PendingChoice = "Confirm or cancel the pending world choice first.";
        const string GizmoDragged = "Release the gizmo to apply, or press Escape to cancel.";

        readonly InspectedObject inspected;
        readonly EditorLink editor;
        readonly WorldInput input;
        readonly PlacementGizmo placementGizmo;
        readonly FilePanel filePanel;

        internal EditBlocks(
            InspectedObject inspected, EditorLink editor, WorldInput input, PlacementGizmo placementGizmo, FilePanel filePanel) {
            this.inspected = inspected;
            this.editor = editor;
            this.input = input;
            this.placementGizmo = placementGizmo;
            this.filePanel = filePanel;
        }

        // Why the inspected object can't be edited because its file holds several modifications for it; null else.
        // Read on request, not every frame: the answer resolves the object in the scene.
        internal string SeveralModifications { get; private set; }

        internal void ReadSeveralModifications() {
            var identity = inspected.Row?.Identity;
            var attachment = editor.Attachment;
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

        // Blocks every control that starts something new: a world choice waits for Confirm or Cancel.
        internal string ChoiceBlock => input.Selection?.Pending != null ? PendingChoice : null;

        // Blocks the actions of a tab: nothing is inspected, or the inspected object can't be edited now.
        internal string TabBlock => inspected.Row == null ? "Inspect an object first." : EditBlock();

        // Blocks any edit, whatever is inspected.
        internal string EditingBlock() {
            var session = SessionBlock();
            if (session != null) return session;
            if (input.Selection?.Pending != null) return PendingSelection;
            return placementGizmo.Dragging ? GizmoDragged : null;
        }

        // Blocks an edit of the inspected object.
        internal string EditBlock() => ObjectEditBlock() ?? SeveralModifications;

        internal string ObjectEditBlock() {
            var session = SessionBlock();
            if (session != null) return session;
            var blocked = editor.Attachment.Session.Blocked;
            if (blocked != null) return blocked + RecoveryHint;
            if (input.Selection?.Pending != null) return PendingSelection;
            if (inspected.IsStarter && StarterBlock() is string starterBlock) return starterBlock;
            var inspector = CommandBand.InspectorEditBlock(inspected.Editable, inspected.Row);
            if (inspector != null) return inspector;
            if (placementGizmo.Dragging) return GizmoDragged;
            var gone = (GameObject)inspected.Row.Handle == null;
            return gone ? "The inspected object no longer exists. Refresh the inventory." : null;
        }

        // Blocks an edit of the inspected starter placement marker.
        internal string StarterEditBlock() => StarterBlock() ?? SeveralModifications;

        internal string StarterBlock() => EditingBlock() ?? GoneBlock();

        // Blocks the actions in the window's footer.
        internal string FooterEditBlock() {
            var editing = EditingBlock();
            if (editing != null) return editing;
            var blocked = editor.Attachment.Session.Blocked;
            return blocked != null ? blocked + RecoveryHint : GoneBlock();
        }

        // No editing session, or a file that another action holds.
        string SessionBlock() {
            if (editor.Attachment == null) {
                var status = editor.EditingStatus;
                return String.IsNullOrEmpty(status) ? "Editing is unavailable." : status;
            }
            return filePanel.LockReason;
        }

        string GoneBlock() => InspectedObject.Alive(inspected.Row) ? null : DuplicateState.Gone;
    }
}
