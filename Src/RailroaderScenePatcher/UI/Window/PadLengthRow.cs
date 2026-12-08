// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Session;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // The length of the inspected crossing pad along its track, with Set length and Clear length at the end of the row.
    internal sealed class PadLengthRow {
        const string Place = "Pad length";
        const string FieldTip = "The total length of the pad along the track. Changing it rebuilds the pad at its track location.";
        const string ClearTip = "Restore the pad's length without this mod's setting.";
        const float FieldWidth = 88;

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly InspectedEdits inspectedEdits;
        readonly ModChangeState modChanges;

        internal PadLengthRow(PatcherBehaviour host, ScenePatcherUi ui, InspectedEdits inspectedEdits, ModChangeState modChanges) {
            this.host = host;
            this.ui = ui;
            this.inspectedEdits = inspectedEdits;
            this.modChanges = modChanges;
        }

        internal void Draw(UIPanelBuilder builder) {
            var identity = host.Inspected.Row.Identity;
            var block = host.Blocks.EditBlock() ?? inspectedEdits.Unavailable(SupportedEdits.PadLength);
            var hasValue = block == null && modChanges.Holds(identity, session => session.Settings.HasPadLength(identity));
            var cannotClear = block ?? (hasValue ? null : "This mod doesn't set a length for this pad.");
            var acts = new[] {
                ScenePatcherUi.Slot("Set length", "Rebuild the pad with this length.", block, () => Set(identity)),
                ScenePatcherUi.Slot("Clear length", ClearTip, cannotClear, () => Clear(identity)),
            };
            ui.ValueRow(
                builder, Place, "m", new[] { "Length" }, host.Fields.PadLength, 0, block, FieldTip, column => true,
                fieldWidth: FieldWidth, valueActions: acts);
        }

        void Set(TargetIdentity identity) {
            var current = host.Inspected.Row.PadLength ?? Double.NaN;
            if (!CommandBand.Entered(host.Fields.PadLength[0], current, out var length)) {
                host.Feedback.Refuse(Place, "Set pad length", CrossingPadScene.InvalidLength);
                return;
            }
            host.Edits.Edit(
                Place,
                "Set pad length",
                (session, inspection) => session.Settings.SetPadLength(identity, length, inspection),
                submitted: host.Fields.PadLength);
        }

        void Clear(TargetIdentity identity) {
            host.Edits.Edit(
                Place,
                "Clear pad length",
                (session, inspection) => session.Settings.SetPadLength(identity, null, inspection),
                submitted: host.Fields.PadLength);
        }
    }
}
