// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Panels;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // The content of the session details window: a pending world choice, the inventory, the editing session with
    // its scene patch file, the supplied definitions and the diagnostics. A file that needs repair shows only its
    // diagnosis.
    internal sealed class SessionDetailsBody {
        const string ReloadTip = "Reload the Map Editor. If you have unsaved work, you can save or discard it first. " +
            "Reloading clears the Undo and Redo history.";

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly PendingChoiceDetails choice;

        internal SessionDetailsBody(PatcherBehaviour host, ScenePatcherUi ui) {
            this.host = host;
            this.ui = ui;
            choice = new PendingChoiceDetails(host.Input, host.Snapping, host.Scan, host.PlacementGizmo, host.Inspection, ui);
        }

        internal void Draw(UIPanelBuilder builder) {
            if (host.Editor.Attachment?.Session.VersionRecovery.VersionState == FileVersionState.Repair) {
                DrawRepair(builder);
                return;
            }
            choice.Draw(builder);
            ui.Section(builder, "Inventory", divider: host.Input.Selection?.Pending != null);
            ui.PlainLabel(builder, host.Reports.Status);
            if (host.World.LocationSigns != null) ui.PlainLabel(builder, host.World.LocationSigns.Status);
            DrawEditing(builder);
            host.Recovery.Draw(builder);
            DrawDefinitions(builder);
            DrawDiagnostics(builder);
        }

        void DrawRepair(UIPanelBuilder builder) {
            ui.Section(builder, "Scene patch file", divider: false);
            ui.PlainLabel(builder, ScenePatchFileRecoveryPanel.FullDiagnosis(host.Editor.Attachment.Session));
            host.Recovery.DrawReferenceButtons(builder);
            ui.Button(builder, "Copy to clipboard", CopyDiagnosis).Tooltip("Copy to clipboard", "Copy the full diagnosis.");
            DrawReloadButton(builder);
        }

        void CopyDiagnosis() {
            GUIUtility.systemCopyBuffer = ScenePatchFileRecoveryPanel.FullDiagnosis(host.Editor.Attachment.Session);
        }

        void DrawEditing(UIPanelBuilder builder) {
            ui.Section(builder, "Editing");
            var noStatus = String.IsNullOrEmpty(host.Editor.EditingStatus);
            var status = noStatus ? "Editing is unavailable." : PatcherLog.WithoutAbsolutePaths(host.Editor.EditingStatus);
            builder.AddLabel(ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(status)));
            if (host.Editor.Attachment == null) return;
            var session = host.Editor.Attachment.Session;
            host.EmptyFileCleanup.Draw(builder, session);
            if (host.Editor.ReloadRequirement != null) ui.PlainLabel(builder, $"Reload required: {host.Editor.ReloadRequirement}");
            DrawReloadButton(builder);
            var lastSave = session.Saving.LastSave;
            if (lastSave != null && lastSave.Error != null) DrawProblem(builder, FailedSave(lastSave));
            if (session.IncompleteOperation != null) DrawProblem(builder, $"Incomplete operation: {session.IncompleteOperation}");
            if (host.Editor.Attachment.Fault.Text != null) DrawProblem(builder, host.Editor.Attachment.Fault.Text);
        }

        static string FailedSave(SaveReport save) {
            var completed = save.Completed.Count == 0
                ? "none"
                : String.Join(", ", save.Completed.Select(PatchEditingSession.DisplayItem));
            var outstanding = String.Join(", ", save.Outstanding.Select(PatchEditingSession.DisplayItem));
            return $"Last Save failed: {save.Error} Completed: {completed}. Outstanding: {outstanding}. " +
                "Your edits are still in the editor. Correct the cause and click Save again.";
        }

        void DrawProblem(UIPanelBuilder builder, string text) => builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, text));

        void DrawDefinitions(UIPanelBuilder builder) {
            ui.Section(builder, "Supplied definitions");
            if (!String.IsNullOrEmpty(host.Definitions.SessionDetails)) {
                ui.PlainLabel(builder, host.Definitions.SessionDetails);
                return;
            }
            var none = host.Definitions.Stale ? $"Not read yet. {WindowGuidance.ClickRefresh}" : "None";
            ui.Line(builder, none, null, null);
        }

        void DrawDiagnostics(UIPanelBuilder builder) {
            ui.Section(builder, "Diagnostics");
            var entryProblem = ui.Presentation.Entry.Problem;
            if (host.Reports.Diagnostics.Count == 0 && entryProblem == null) ui.Line(builder, "None", null, null);
            if (entryProblem != null) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, entryProblem));
            foreach (var diagnostic in host.Reports.Diagnostics) {
                ui.PlainLabel(builder, diagnostic);
            }
        }

        void DrawReloadButton(UIPanelBuilder builder) {
            var error = MapEditorReload.Error;
            var refusal = error == null ? null : CommandBand.Sentence(error);
            ui.Button(builder, "Reload Map Editor...", () => MapEditorReload.Request(host.Editor.Attachment, MapEditorReload.ActiveMapId))
                .Disable(error != null)
                .Tooltip("Reload Map Editor", CommandBand.Tooltip(ReloadTip, refusal));
            if (error != null) ui.PlainLabel(builder, error);
        }
    }
}
