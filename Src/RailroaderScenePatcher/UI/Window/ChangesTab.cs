// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // The Changes tab: what the edited mod changed on the inspected object, and the terrain output of those changes.
    internal sealed class ChangesTab : IInspectorTab {
        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly InspectorLayout inspector;

        internal ChangesTab(PatcherBehaviour host, ScenePatcherUi ui, InspectorLayout inspector) {
            this.host = host;
            this.ui = ui;
            this.inspector = inspector;
        }

        public string Id => ScenePatcherUi.ChangesTab;
        public string Title => "Changes";

        public void Draw(UIPanelBuilder builder) {
            ui.Section(builder, "This mod");
            ui.FieldMarkup(builder, "Object", inspector.ModChanges.InspectedBadgeMarkup()).Tooltip("Object state", ModChangeState.StateTip);
            foreach (var line in ChangeLines()) {
                ui.PlainLabel(builder, ScenePatcherUi.Breakable(line));
            }
            var terrain = inspector.Terrain;
            if (!terrain.Applies) return;
            ui.Section(builder, "Terrain");
            var (text, failed) = terrain.Line();
            if (failed) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, text));
            else ui.PlainLabel(builder, text);
        }

        public UiAct[] Acts() {
            var terrain = inspector.Terrain;
            return terrain.Applies ? new[] { terrain.RetryAct(inspector.EditBlock) } : Array.Empty<UiAct>();
        }

        // The changed settings. An unchanged part still lists the modification of the group it moves with.
        // Empty when there is no session or it can't answer.
        IReadOnlyList<string> ChangeLines() {
            if (host.Editor.Attachment == null) return Array.Empty<string>();
            try {
                var selected = host.Selected;
                var inGroup = host.GroupPiece.Inspected(selected) != null;
                var lines = GroupChanges.ChangeLines(host.Editor.Attachment.Session, host.Scan.Inventory?.Entries, selected, inGroup);
                return lines ?? Array.Empty<string>();
            } catch {
                return Array.Empty<string>();
            }
        }
    }
}
