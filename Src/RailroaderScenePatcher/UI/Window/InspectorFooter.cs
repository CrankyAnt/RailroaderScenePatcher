// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Session;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // The fixed footer of the inspector: the message area and the action row under it.
    internal sealed class InspectorFooter {
        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly InspectorLayout inspector;

        internal InspectorFooter(PatcherBehaviour host, ScenePatcherUi ui, InspectorLayout inspector) {
            this.host = host;
            this.ui = ui;
            this.inspector = inspector;
        }

        internal void Draw(UIPanelBuilder builder) {
            var locked = host.FilePanel.Locked;
            var height = locked ? ScenePatcherUi.FilePanelMessageHeight : ScenePatcherUi.InspectorMessageHeight;
            inspector.Messages.Draw(builder, height);
            var guidedTask = host.Guided.Enabled && !locked && !host.Duplicate.Open && host.Input.Selection?.Pending == null;
            ui.ActionRow(builder, guidedTask ? host.Guided.Acts() : Acts(), host.Window.LockReason);
        }

        // A pending world choice and a gizmo drag each take over the row until they end.
        internal UiAct[] Acts() {
            var pending = host.Input.Selection?.Pending;
            if (pending != null) return inspector.Choice.Acts(pending);
            if (host.PlacementGizmo.Controller?.Active == true) return new[] { CancelDragAct() };
            var modification = inspector.Modification;
            return new[] { modification.RemoveAct(), modification.RecheckAct(), modification.GuideAct() };
        }

        UiAct CancelDragAct() => ScenePatcherUi.Slot(
            "Cancel",
            "Cancel the drag and restore the placement.",
            null,
            () => host.PlacementGizmo.Controller?.Cancel(),
            "Cancel gizmo drag");
    }
}
