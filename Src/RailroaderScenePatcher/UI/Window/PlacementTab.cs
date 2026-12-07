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
        readonly InspectorLayout inspector;
        readonly PlacementValueRows rows;
        // In the order of CommandBand.NumericMode, GizmoMode, SnapMode and FollowMode.
        readonly IPlacementMode[] modes;

        internal PlacementTab(PatcherBehaviour host, ScenePatcherUi ui, InspectorLayout inspector) {
            this.host = host;
            this.ui = ui;
            this.inspector = inspector;
            rows = new PlacementValueRows(host, ui);
            Numeric = new NumericPlacementMode(host, rows);
            Gizmo = new GizmoPlacementMode(host, ui, inspector, rows);
            modes = new IPlacementMode[] { Numeric, Gizmo, new SnapPlacementMode(host, ui), new FollowPlacementMode(host, ui) };
        }

        public string Id => ScenePatcherUi.PlacementTab;
        public string Title => "Placement";

        // The chosen mode, one of the CommandBand placement modes.
        internal int Mode { get; set; }
        internal NumericPlacementMode Numeric { get; }
        internal GizmoPlacementMode Gizmo { get; }

        public void Draw(UIPanelBuilder builder) {
            if (host.Kind.IsPad) {
                ui.PlainLabel(builder, PadNote);
                return;
            }
            var selected = host.Selected;
            var edits = inspector.Edits.Read();
            var moveBlock = SupportedEdits.ReasonOf(edits, SupportedEdits.Move);
            if (moveBlock != null) Mode = CommandBand.NumericMode;
            if (selected.Family == StarterPlacements.Family) DrawTrackPoint(builder);
            var refusal = SupportedEdits.WholeMoveRefusal(selected, moveBlock);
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
            if (host.Kind.IsPad) return Array.Empty<UiAct>();
            var selected = host.Selected;
            var moveBlock = selected == null ? null : inspector.Edits.Unavailable(SupportedEdits.Move);
            var block = moveBlock ?? inspector.EditBlock;
            var cannotMove = selected != null && SupportedEdits.PlacementModes(selected, block).Count == 0;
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
                    var modeBlock = SupportedEdits.ModeBlock(edits, index, !host.Kind.IsRefusedEquipment);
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
