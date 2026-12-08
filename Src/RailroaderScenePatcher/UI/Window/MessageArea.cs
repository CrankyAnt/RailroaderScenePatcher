// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Panels;
using RailroaderScenePatcher.World;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // The message area of the footer: the status line, the reports of the last edits, and the two lines that show
    // only while a gizmo is dragged. The area grows with its content up to a maximum and scrolls beyond it.
    internal sealed class MessageArea {
        // Older reports are dimmed: their colour gets this alpha.
        const string OlderAlpha = "80";

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly PendingChoiceFooter pendingChoice;
        readonly FooterStatus status;
        GameObject gizmoDragLine;
        GameObject padDragLine;

        internal MessageArea(PatcherBehaviour host, ScenePatcherUi ui, PendingChoiceFooter pendingChoice, ObjectActivity activity) {
            this.host = host;
            this.ui = ui;
            this.pendingChoice = pendingChoice;
            status = new FooterStatus(host, pendingChoice, activity);
        }

        // Returns the area's layout, so that the caller decides whether it takes the height that is left.
        internal LayoutElement Draw(UIPanelBuilder builder, float height) {
            builder.AddHRule();
            if (host.Input.Selection?.Pending == null) pendingChoice.ChoiceEnded();
            var primary = status.Primary();
            var firstLine = status.Line(primary);
            var view = ui.Presentation.Scroll(builder, height, lines => DrawLines(lines, primary, firstLine), false);
            var scroll = view.GetComponent<ScrollRect>();
            ScenePatcherUi.ReserveScrollbarWidth(scroll);
            ScenePatcherUi.EnsureViewportMask(scroll.viewport);
            var area = view.GetComponent<LayoutElement>();
            area.preferredHeight = height;
            area.flexibleHeight = 0;
            var fit = view.gameObject.AddComponent<MessageAreaFit>();
            fit.Set(scroll, area, height, height * ScenePatcherUi.MessageAreaMaximumScale);
            return area;
        }

        // The lines of a rebuilt view are new; the old ones no longer follow a drag.
        internal void ForgetDragLines() {
            gizmoDragLine = null;
            padDragLine = null;
        }

        // Called every frame: each drag line shows only while its gizmo is dragged.
        internal void ShowLiveDrag() {
            var gizmoDragging = host.PlacementGizmo.Controller?.Active == true;
            if (gizmoDragLine != null && gizmoDragLine.activeSelf != gizmoDragging) gizmoDragLine.SetActive(gizmoDragging);
            var padDragging = host.PadBinding.Dragging;
            if (padDragLine != null && padDragLine.activeSelf != padDragging) padDragLine.SetActive(padDragging);
        }

        // The status line, or the newest report in its place, comes first; the older reports follow.
        void DrawLines(UIPanelBuilder lines, EditFeedback.PrimaryMessage primary, FooterLine firstLine) {
            DrawDragLines(lines);
            var reports = host.Feedback.Messages;
            var hasStatus = !String.IsNullOrEmpty(firstLine.Markup);
            if (hasStatus) ui.MessageSlot(lines, firstLine.Source, firstLine.Markup, false);
            else if (reports.Count != 0) DrawReport(lines, reports[0], older: false);
            var guidedSnapReady = host.Snapping.Prepared != null && host.Guided.Enabled && host.Guided.Step == GuidedTaskStep.Values;
            if (guidedSnapReady) ui.MessageSlot(lines, GuidedTaskPanel.GuidedPlace, "Click Next to review the snap.", false);
            for (var i = hasStatus ? 0 : 1; i < reports.Count; i++) {
                DrawReport(lines, reports[i], older: i > 0);
            }
            DrawBackupNotice(lines, primary);
        }

        void DrawDragLines(UIPanelBuilder lines) {
            var gizmoState = ScenePatcherUi.Literal(GizmoController.DraggingState);
            gizmoDragLine = ui.MessageSlot(lines, FeedbackPlace.Gizmo, gizmoState, false).gameObject;
            var padState = ScenePatcherUi.Literal(CommandBand.PadGizmoDragging);
            padDragLine = ui.MessageSlot(lines, FeedbackPlace.Binding, padState, false).gameObject;
            ShowLiveDrag();
        }

        void DrawReport(UIPanelBuilder lines, EditFeedback.Message report, bool older) {
            var tone = ToneOf(report);
            var text = CommandBand.WithoutSource(report.Source, report.Text);
            var tint = older ? $"{tone}{OlderAlpha}" : tone;
            var markup = tone == null ? ScenePatcherUi.Literal(text) : ScenePatcherUi.Tint(tint, text);
            ui.MessageSlot(lines, report.Source, ScenePatcherUi.PathBreaks(markup), older);
        }

        // The colour of a report: by how its failed edit can be recovered, else by what its text says.
        static string ToneOf(EditFeedback.Message report) {
            if (report.Recovery != null) {
                return CommandBand.RecoveryWarning(report.Recovery.Kind) ? ScenePatcherUi.Amber : ScenePatcherUi.Red;
            }
            var coverageSuccess = report.Source == FeedbackPlace.Coverage && CrossingConnectionsPanel.SuccessfulReport(report.Text);
            return coverageSuccess ? ScenePatcherUi.Green : ScenePatcherUi.ToneOf(report.Text);
        }

        // A backup notice that isn't the status line follows the reports.
        void DrawBackupNotice(UIPanelBuilder lines, EditFeedback.PrimaryMessage primary) {
            var session = host.Editor.Attachment?.Session;
            var afterReports = primary == EditFeedback.PrimaryMessage.ConfirmedChoice || primary == EditFeedback.PrimaryMessage.Reported;
            if (!afterReports || !EditFeedback.HasBackupNotice(session)) return;
            var notice = ScenePatcherUi.Literal(EditFeedback.BackupNotice(session));
            ui.MessageSlot(lines, ScenePatchFileRecoveryPanel.RecoveryPlace, notice, true);
        }
    }
}
