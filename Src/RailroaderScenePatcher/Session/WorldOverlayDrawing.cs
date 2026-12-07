// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.World.Overlay;
using RailroaderScenePatcher.World;
using UnityEngine;

namespace RailroaderScenePatcher.Session {
    // Draws what the window marks in the world while it is open: the mark for placing a mod object, the inspected
    // station's map icon, and the markers, labels, frames and ribbons of the world selection.
    internal sealed class WorldOverlayDrawing {
        readonly PatcherBehaviour host;
        // Null when the overlay couldn't be set up.
        OverlayCanvas canvas;
        WorldMapIcon inspectedIcon;
        // The failure last written to the debug log, so a failure that repeats every frame is logged once.
        string loggedFailure;

        internal WorldOverlayDrawing(PatcherBehaviour host) {
            this.host = host;
        }

        internal void SetUp() {
            try {
                // A lambda keeps Draw a direct call that Harmony timing probes can patch after the delegate exists.
                canvas = OverlayCanvas.Create(host.transform, () => Draw());
            } catch (Exception e) {
                var reason = PatcherLog.Reason(e, useBaseException: true);
                var problem = $"The patcher couldn't set up world markers and frames: {reason}.";
                host.Reports.Report("world-overlay", $"{problem} {PatcherLog.ReportToAuthor}");
            }
        }

        internal void Release() {
            canvas?.Release();
            canvas = null;
        }

        // Fills the overlay canvas with this frame's marks; the canvas hides what a frame leaves out.
        void Draw() {
            if (!host.isActiveAndEnabled || !host.Window.Open) return;
            DrawPlacingMark();
            var selection = host.Input.Selection;
            if (selection == null) return;
            try {
                var crossingNodeFrame = host.Duplicate.CrossingNodeFrame();
                var selected = host.Selected;
                if (selection.Pending == null && selected == null && crossingNodeFrame == null) return;
                DrawInspectedIcon();
                selection.Draw(
                    selected, host.Window.Presentation.WorldUi.WorldBounds(), canvas, host.Starter.TrackPoint(), host.Starter.Cut(),
                    crossingNodeFrame, host.PadBinding.MarkedEnds(), host.CrossingConnections.ShownRoutes());
                MarksDrawn();
            } catch (Exception e) {
                canvas.Layer(OverlayLayerId.MapIcon).Hide();
                SpatialSelection.HideMarks(canvas);
                MarksFailed(e);
            }
        }

        void DrawPlacingMark() {
            try {
                host.Duplicate.DrawPlacingMark(canvas);
            } catch (Exception e) {
                canvas.Layer(OverlayLayerId.PlacingMark).Hide();
                var reason = PatcherLog.Reason(e, useBaseException: true);
                PatcherLog.Debug($"The pointer mark for placing a mod object is unavailable: {reason}");
            }
        }

        // The inspected station map icon; native windows above the overlay canvas cover it where they overlap.
        void DrawInspectedIcon() {
            var selected = host.Selected;
            if (!StationMapIconRules.ShowsMapIcon(selected) || !(selected.Handle is GameObject icon) || icon == null) return;
            var layer = canvas.Layer(OverlayLayerId.MapIcon);
            layer.Show();
            if (inspectedIcon?.On(canvas) != true) inspectedIcon = new WorldMapIcon(canvas, layer.Root, "Inspected icon");
            if (!inspectedIcon.Show(icon, icon.transform.position)) layer.Hide();
        }

        void MarksDrawn() {
            loggedFailure = null;
            if (host.Choice.Problem == WorldMarkingDiagnostics.DrawFailed) host.Choice.Problem = null;
        }

        void MarksFailed(Exception e) {
            host.Choice.Problem = WorldMarkingDiagnostics.DrawFailed;
            if (!PatcherLog.DebugEnabled) return;
            var detail = e.ToString();
            if (detail == loggedFailure) return;
            loggedFailure = detail;
            PatcherLog.Debug($"{WorldMarkingDiagnostics.DrawFailed} {detail}");
        }
    }
}
