// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window {
    // The Placement tab: the switch between the four placement modes, and the rows and actions of the chosen mode.
    internal sealed class PlacementTab : IInspectorTab {
        const string PadNote = "The track binding places this pad. Use the Connections tab to move it along the track.";
        const string TrackPointTip =
            "Where the start setup places the front of this marker's car cut, in map coordinates. Focus goes here.";

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly InspectedEdits inspectedEdits;
        readonly PlacementValueRows rows;
        // In the order of CommandBand.NumericMode, GizmoMode, SnapMode and FollowMode.
        readonly IPlacementMode[] modes;

        internal PlacementTab(PatcherBehaviour host, ScenePatcherUi ui, InspectedEdits inspectedEdits) {
            this.host = host;
            this.ui = ui;
            this.inspectedEdits = inspectedEdits;
            rows = new PlacementValueRows(host.GroupPiece, host.Inspected, host.Fields, ui);
            var numeric = new NumericPlacementMode(host.Fields, host.Inspected, host.Feedback, host.Edits, rows);
            Gizmo = new GizmoPlacementMode(host, ui, this, rows);
            var snap = new SnapPlacementMode(host.Snapping, host.Input, host.Edits, ui);
            modes = new IPlacementMode[] { numeric, Gizmo, snap, new FollowPlacementMode(host, ui) };
        }

        public string Id => ScenePatcherUi.PlacementTab;
        public string Title => "Placement";

        // The chosen mode, one of the CommandBand placement modes.
        internal int Mode { get; set; }
        internal GizmoPlacementMode Gizmo { get; }

        public void Draw(UIPanelBuilder builder) {
            if (host.Inspected.IsPad) {
                ui.PlainLabel(builder, PadNote);
                return;
            }
            var selected = host.Inspected.Row;
            var edits = inspectedEdits.Read();
            var moveBlock = SupportedEdits.ReasonOf(edits, SupportedEdits.Move);
            if (moveBlock != null) Mode = CommandBand.NumericMode;
            if (selected.Family == StarterPlacements.Family) DrawTrackPoint(builder);
            var refusal = SupportedEdits.WholeMoveRefusal(selected);
            if (refusal != null) {
                ui.PlainLabel(builder, refusal);
                rows.Draw(builder, moveBlock, spaceAbove: true);
                return;
            }
            var block = moveBlock ?? host.Blocks.EditBlock();
            DrawModeSwitch(builder, selected, edits, block);
            modes[Mode].Draw(builder, block);
        }

        public UiAct[] Acts() {
            if (host.Inspected.IsPad) return Array.Empty<UiAct>();
            var selected = host.Inspected.Row;
            var moveBlock = selected == null ? null : inspectedEdits.Unavailable(SupportedEdits.Move);
            var block = moveBlock ?? host.Blocks.TabBlock;
            var cannotMove = selected != null && SupportedEdits.PlacementModes(selected).Count == 0;
            return cannotMove ? Array.Empty<UiAct>() : modes[Mode].Acts(block);
        }

        void DrawTrackPoint(UIPanelBuilder builder) {
            var point = host.Starter.TrackPoint();
            var text = point == null
                ? $"None: {host.Starter.FocusUnavailable() ?? StarterPlacements.NoTrackPoint}"
                : String.Join(", ", point.Select(CommandBand.Number));
            ui.Field(builder, "Track point", text).Tooltip("Track point", TrackPointTip);
        }

        void DrawModeSwitch(UIPanelBuilder builder, SceneObservation selected, IReadOnlyList<SupportedEdits.Edit> edits, string block) {
            builder.AddSegmentedControlCompact(segments => {
                foreach (var index in SupportedEdits.PlacementModes(selected)) {
                    var mode = modes[index];
                    var modeBlock = SupportedEdits.ModeBlock(edits, index, !host.Inspected.IsRefusedEquipment);
                    var choose = ui.Presentation.Action(() => {
                        if (modeBlock == null) host.Snapping.ChangePlacementMode(index);
                    });
                    segments.AddSegment(mode.Name, Mode == index, choose)
                        .Inactive(modeBlock != null)
                        .Tooltip(mode.Name, CommandBand.ModeTip(index, mode.Tip, modeBlock, block));
                }
            }, true);
        }
    }
}
