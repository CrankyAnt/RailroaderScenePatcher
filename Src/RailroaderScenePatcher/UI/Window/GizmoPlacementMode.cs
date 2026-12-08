// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using TMPro;
using UI.Builder;
using TransformGizmoMode = UI.Gizmos.TransformGizmoMode;

namespace RailroaderScenePatcher.UI.Window {
    // Gizmo placement: the user drags the native Move or Rotate gizmo in the world, and the two rows follow the drag.
    internal sealed class GizmoPlacementMode : IPlacementMode {
        const string RowsFollowDrag = "The current placement updates as you drag the gizmo.";
        static readonly TransformGizmoMode[] Tools = { TransformGizmoMode.Move, TransformGizmoMode.Rotate };

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly PlacementTab placementTab;
        readonly PlacementValueRows rows;
        TMP_Text[] liveRows;

        internal GizmoPlacementMode(PatcherBehaviour host, ScenePatcherUi ui, PlacementTab placementTab, PlacementValueRows rows) {
            this.host = host;
            this.ui = ui;
            this.placementTab = placementTab;
            this.rows = rows;
        }

        public string Name => "Gizmo";
        public string Tip => "Drag the native map editor's Move or Rotate gizmo in the world.";

        internal TransformGizmoMode Tool { get; private set; } = TransformGizmoMode.Move;

        public void Draw(UIPanelBuilder builder, string block) {
            builder.AddSegmentedControlCompact(tools => {
                foreach (var tool in Tools) {
                    var name = tool == TransformGizmoMode.Move ? "Move" : "Rotate";
                    var toolBlock = host.Blocks.ChoiceBlock;
                    var tip = CommandBand.Tooltip($"Drag the native map editor's {name} gizmo in the world.", toolBlock);
                    var choose = ui.Presentation.Action(() => Choose(tool, toolBlock));
                    tools.AddSegment(name, Tool == tool, choose).Inactive(toolBlock != null).Tooltip(name, tip);
                }
            }, true);
            liveRows = rows.Draw(builder, RowsFollowDrag);
            var gizmo = host.PlacementGizmo.Controller;
            var gizmoState = gizmo?.Shown == true ? gizmo.State : "The gizmo appears on the object in the world.";
            var note = block ?? host.Blocks.ChoiceBlock ?? gizmoState;
            ScenePatcherUi.WrappedLine(builder, $"<style=Footnote>{ScenePatcherUi.Literal(note)}</style>");
        }

        // The gizmo applies a drag by itself, so the mode has no actions.
        public UiAct[] Acts(string block) => Array.Empty<UiAct>();

        // The rows of a rebuilt view are new; the old ones no longer follow a drag.
        internal void ForgetLiveRows() {
            liveRows = null;
        }

        // Called every frame: shows the placement under the gizmo, or the object's own while no gizmo is dragged.
        internal void ShowLivePlacement() {
            if (liveRows == null || host.Inspected.Row == null || placementTab.Mode != CommandBand.GizmoMode) return;
            var values = LivePlacement();
            if (values == null) return;
            for (var group = 0; group < liveRows.Length; group++) {
                var groupValues = values.Skip(group * 3).Take(3).ToArray();
                var text = CommandBand.RunningLine(CommandBand.Axes, groupValues, CommandBand.PlacementUnits[group]);
                var row = liveRows[group];
                if (row != null && row.text != text) row.text = text;
            }
        }

        void Choose(TransformGizmoMode tool, string toolBlock) {
            if (host.Input.Selection?.Pending != null || toolBlock != null) return;
            Tool = tool;
            host.PlacementGizmo.Controller?.SetMode(tool);
            WorldInputHooks.PlacementAction();
        }

        // Position and rotation as six shown numbers; null when neither the gizmo nor the object has a placement.
        string[] LivePlacement() {
            try {
                if (host.PlacementGizmo.Controller != null && host.PlacementGizmo.Controller.TryPlacement(out var map, out var rotation)) {
                    var angles = rotation.eulerAngles;
                    var numbers = new[] { map.x, map.y, map.z, angles.x, angles.y, angles.z };
                    return numbers.Select(number => CommandBand.Number(number)).ToArray();
                }
                var hasPlacement = host.Inspected.Row.Position.Count == 3 && host.Inspected.Row.Rotation.Count == 4;
                return hasPlacement ? host.Fields.CurrentPlacement() : null;
            } catch {
                return null;
            }
        }
    }
}
