// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing {
    // Patcher failures written once as player errors in addition to the window.
    public enum EditingFailure {
        ReloadPending,
        ReloadStopped,
        ReloadCancelled,
        ReturnTimedOut,
        LocationNotRestored,
        OutstandingUnknown,
        HistoryError,
        ExitCancelled,
        FileCheck,
        GizmoCleanup,
        GizmoRestore,
        GizmoPreview,
        GizmoUnavailable,
        HookUnavailable,
        HistoryTracking,
        ChromeRefresh,
        HistoryCheck,
    }

    // Failures log once per message as player errors; refusals stay in the footer and debug log only.
    public sealed class EditingFault {
        readonly LogOnce written = new LogOnce();
        public string Text { get; private set; }
        public static string Describe(EditingFailure failure, string detail) {
            switch (failure) {
                case EditingFailure.ReloadPending:
                case EditingFailure.ReloadStopped:
                case EditingFailure.HookUnavailable: return detail;
                case EditingFailure.ReloadCancelled: return "Reload cancelled: " + detail;
                case EditingFailure.ReturnTimedOut: return "The return to your working location timed out after five minutes. " + WindowGuidance.CheckPlayerLog;
                case EditingFailure.LocationNotRestored: return "The Map Editor reloaded, but your working location could not be restored: " + detail;
                case EditingFailure.OutstandingUnknown: return "The patcher couldn't check for unsaved changes. It treats the Map Editor as unsaved: " + detail;
                case EditingFailure.HistoryError: return "A Map Editor Undo or Redo step failed, so scene patch editing may not match the scene: " + detail;
                case EditingFailure.ExitCancelled: return "The Map Editor stayed open because the patcher couldn't check for unsaved changes. " + detail;
                case EditingFailure.FileCheck: return "Could not check the scene patch file: " + detail;
                case EditingFailure.GizmoRestore: return detail;
                case EditingFailure.GizmoPreview: return "The gizmo drag failed: " + detail;
                case EditingFailure.GizmoUnavailable: return "The patcher couldn't show the gizmo: " + detail;
                case EditingFailure.GizmoCleanup: return "The patcher couldn't confirm removal of the gizmo's temporary changes. " + WindowGuidance.ReloadMapEditor + " " + detail;
                case EditingFailure.HistoryTracking: return "The patcher couldn't track an Undo or Redo history change in the Map Editor: " + detail;
                case EditingFailure.ChromeRefresh: return "The Map Editor title and Save button couldn't be updated: " + detail;
                case EditingFailure.HistoryCheck: return "The Map Editor Undo or Redo step couldn't be checked: " + detail;
                default: throw new ArgumentOutOfRangeException(nameof(failure));
            }
        }
        public void Fail(EditingFailure failure, string detail = null, string subject = null, string windowDetail = null) {
            var text = Describe(failure, detail);
            if (failure != EditingFailure.HistoryError) Text = windowDetail == null ? text : Describe(failure, windowDetail);
            var sentence = PatcherLog.WithoutReportToAuthor(text.TrimEnd());
            if (!sentence.EndsWith(".", StringComparison.Ordinal) && !sentence.EndsWith("!", StringComparison.Ordinal) && !sentence.EndsWith("?", StringComparison.Ordinal)) sentence += ".";
            var line = (String.IsNullOrEmpty(subject) ? "" : subject + ": ") + sentence + " " + PatcherLog.ReportToAuthor;
            written.Error(line, line);
        }
        public void Refuse(string text) { Text = text; }
        public void Clear() { Text = null; }
    }

    // Stops before mutating; Check converts check-step exceptions into refusals.
    public sealed class EditRefusal : Exception {
        public EditRefusal(string message, Exception cause = null) : base(message, cause) { }
        public static T Check<T>(Func<T> check) {
            try { return check(); }
            catch (EditRefusal) { throw; }
            catch (Exception e) when (!(e is OutOfMemoryException)) { throw new EditRefusal(PatcherLog.Reason(e), e); }
        }
        public static void Check(Action check) => Check<object>(() => { check(); return null; });
    }

    // Logs only the first failure per gizmo drag.
    public sealed class DragFault {
        readonly EditingFault fault;
        bool written;
        public DragFault(EditingFault fault) { this.fault = fault ?? throw new ArgumentNullException(nameof(fault)); }
        public void Begin() => written = false;
        public bool Fail(EditingFailure failure, string detail, string subject) {
            if (written) return false;
            written = true;
            fault.Fail(failure, detail, subject);
            return true;
        }
    }
}
