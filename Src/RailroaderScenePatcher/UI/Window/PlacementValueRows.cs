// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Session;
using TMPro;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // The position row and the rotation row of the Placement tab, over the host's placement fields.
    // A member of a group shows the centre of its group as its position.
    internal sealed class PlacementValueRows {
        const float GapBetweenRows = 6f;

        readonly GroupPieceRead groupPiece;
        readonly InspectedObject inspected;
        readonly EditFields fields;
        readonly ScenePatcherUi ui;

        internal PlacementValueRows(GroupPieceRead groupPiece, InspectedObject inspected, EditFields fields, ScenePatcherUi ui) {
            this.groupPiece = groupPiece;
            this.inspected = inspected;
            this.fields = fields;
            this.ui = ui;
        }

        // A block makes the rows read-only and returns their two lines; without one the rows are input fields.
        internal TMP_Text[] Draw(UIPanelBuilder builder, string block, bool showTips = false, bool spaceAbove = false) {
            var groupCenter = groupPiece.Inspected(inspected.Row) != null;
            var lines = new TMP_Text[CommandBand.PlacementGroups.Length];
            for (var group = 0; group < lines.Length; group++) {
                if (group != 0 || spaceAbove) builder.Spacer(GapBetweenRows);
                var caption = group == 0 ? CommandBand.PositionCaption(groupCenter) : CommandBand.PlacementGroups[group];
                var tip = showTips ? ValueTip(group, groupCenter) : null;
                var unit = CommandBand.PlacementUnits[group];
                var placement = fields.Placement;
                lines[group] = ui.ValueRow(builder, caption, unit, CommandBand.Axes, placement, group * 3, block, tip, column => true);
            }
            return lines;
        }

        static string ValueTip(int group, bool groupCenter) {
            if (group != 0) return "Rotation in degrees";
            return groupCenter ? CommandBand.GroupCenterTip : "Map coordinates";
        }
    }
}
