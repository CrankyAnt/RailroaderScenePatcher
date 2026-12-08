// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Panels;

namespace RailroaderScenePatcher.UI.Window {
    // The first line of the footer's message area: the one thing the user most needs to know now.
    // Markup is null when the newest report takes that place.
    internal struct FooterLine {
        internal string Source;
        internal string Markup;

        internal FooterLine(string source, string markup) {
            Source = source;
            Markup = markup;
        }
    }

    // Chooses the footer's first line. A running edit and a pending world choice come first, then what stops the
    // user from editing, then the newest report, then warnings about the inspected object.
    internal sealed class FooterStatus {
        const string WorldChoice = "World choice";
        const string Editing = "Editing";

        readonly PatcherBehaviour host;
        readonly PendingChoiceFooter pendingChoice;
        readonly ObjectActivity activity;

        internal FooterStatus(PatcherBehaviour host, PendingChoiceFooter pendingChoice, ObjectActivity activity) {
            this.host = host;
            this.pendingChoice = pendingChoice;
            this.activity = activity;
        }

        internal EditFeedback.PrimaryMessage Primary() {
            var session = host.Editor.Attachment?.Session;
            var working = host.Requests.Place != null;
            var choosing = host.Input.Selection?.Pending != null;
            return host.Feedback.Primary(session, working, choosing, ConfirmedForInspected());
        }

        internal FooterLine Line(EditFeedback.PrimaryMessage primary) {
            var session = host.Editor.Attachment?.Session;
            var guided = host.Guided.Enabled;
            if (primary == EditFeedback.PrimaryMessage.Working) return new FooterLine(host.Requests.Place, "In progress...");
            if (primary == EditFeedback.PrimaryMessage.WorldChoice) {
                return new FooterLine(WorldChoice, pendingChoice.Message(host.Input.Selection.Pending));
            }
            if (guided && !String.IsNullOrEmpty(host.Guided.Recovery)) {
                return new FooterLine("Guided task", ScenePatcherUi.Literal(host.Guided.Recovery));
            }
            if (primary == EditFeedback.PrimaryMessage.BackupDiagnosis) {
                var notice = ScenePatcherUi.Literal(EditFeedback.BackupNotice(session));
                return new FooterLine(ScenePatchFileRecoveryPanel.RecoveryPlace, notice);
            }
            if (host.Choice.Problem != null) {
                var source = host.Choice.Problem == WorldMarkingDiagnostics.DrawFailed ? null : WorldChoice;
                return new FooterLine(source, pendingChoice.SelectionProblemMarkup);
            }
            if (primary == EditFeedback.PrimaryMessage.Reported) return default;
            if (primary == EditFeedback.PrimaryMessage.ConfirmedChoice) {
                var confirmed = ReferenceReadout.Selection(host.Input.Selection.Confirmed.Identity, ReferenceStatus.Observed);
                return new FooterLine(WorldChoice, ScenePatcherUi.Tint(ScenePatcherUi.Green, $"Confirmed choice: {confirmed}"));
            }
            if (!guided && host.Inspected.Row != null && host.Blocks.FooterEditBlock() is string block) {
                return new FooterLine(Editing, ScenePatcherUi.Tint(ScenePatcherUi.Amber, CommandBand.EditingLine(block)));
            }
            if (!RecoveryCoversCleanup() && CleanupState() is string cleanup) {
                return new FooterLine(Editing, ScenePatcherUi.Tint(ScenePatcherUi.Amber, cleanup));
            }
            if (!guided && activity.HoldWarning is string warning) {
                return new FooterLine(FeedbackPlace.Activity, ScenePatcherUi.Tint(ScenePatcherUi.Amber, warning));
            }
            return default;
        }

        bool ConfirmedForInspected() {
            var source = host.Input.Selection?.Confirmed?.Source;
            var selected = host.Inspected.Row;
            return selected != null && source != null && source.Equals(SelectionIdentity.SceneObject(selected.Identity));
        }

        // The report of a failed edit already says that its cleanup is incomplete or blocked.
        bool RecoveryCoversCleanup() {
            var kind = host.Feedback.Recovery?.Kind;
            return kind == FailureKind.IncompleteCleanup || kind == FailureKind.Blocked;
        }

        // What a failed edit left behind on the inspected object; null when its cleanup is verified.
        string CleanupState() {
            var session = host.Editor.Attachment?.Session;
            if (session == null || host.Inspected.Row == null) return null;
            var identity = host.Inspected.Row.Identity;
            if (!session.CleanupUnverified(identity)) return null;
            var left = session.RemainingState(identity);
            var remains = left.Count == 0 ? "" : $"What remains: {String.Join("; ", left)}. ";
            var guidance = session.CleanupNeedsReload(identity) ? WindowGuidance.ReloadMapEditor : WindowGuidance.Recheck;
            return $"Cleanup after a failed edit is incomplete. {remains}{guidance}";
        }
    }
}
