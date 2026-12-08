// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    internal enum StatusTone { Plain, Good, Warning, Bad }

    // Tracks last action feedback; clears on object change, Undo/Redo, or view switch (keeping General/Kept).
    internal sealed class EditFeedback {
        internal const string CopyIdPlace = "Copy ID", HistoryPlace = "Undo/Redo", GizmoPlace = "Gizmo";
        internal const string UnchangedResult = "The object already has this value.";
        internal static string EditResult(string action, bool unchanged, bool reverted, string? completed) =>
            unchanged ? UnchangedResult
            : reverted ? action + " completed. This matches the value the object has without this mod, so Scene Patcher cleared the mod value."
            : completed ?? action + " completed.";
        internal static bool RecoveryWarning(FailureKind kind) => kind == FailureKind.AwaitingOutput;
        internal static string LogEntry(string? place, string? objectPath, string message) =>
            (String.IsNullOrEmpty(place) ? "" : "[" + place + "] ") + (String.IsNullOrEmpty(objectPath) ? "" : objectPath + ": ") + message;
        internal static string WithoutSource(string? source, string text) =>
            source != null && text.StartsWith(source + " ", StringComparison.OrdinalIgnoreCase) ? text.Substring(source.Length + 1) : text;
        internal enum PrimaryMessage { None, BackupDiagnosis, Working, WorldChoice, ConfirmedChoice, Reported }
        internal static PrimaryMessage Primary(PatchEditingSession session, bool working, bool worldChoice) =>
            Primary(HasBackupNotice(session), working, worldChoice);
        internal static PrimaryMessage Primary(bool backupDiagnosis, bool working, bool worldChoice) =>
            working ? PrimaryMessage.Working
            : worldChoice ? PrimaryMessage.WorldChoice : backupDiagnosis ? PrimaryMessage.BackupDiagnosis : PrimaryMessage.None;
        internal static bool HasBackupNotice(PatchEditingSession session) =>
            session?.LastBackup != null && session.VersionMessage != null && session.ScenePatchFileDiagnostics.Count != 0;
        long messageOrder, confirmedAt;
        string backupAtConfirmation;
        internal void ChoiceConfirmed(PatchEditingSession session) {
            confirmedAt = messageOrder;
            backupAtConfirmation = session?.LastBackup;
        }
        internal PrimaryMessage Primary(PatchEditingSession session, bool working, bool worldChoice, bool confirmedChoice) {
            var primary = Primary(session, working, worldChoice);
            if (!confirmedChoice || working || worldChoice) return primary;
            if (primary == PrimaryMessage.BackupDiagnosis && session.LastBackup != backupAtConfirmation) return primary;
            return messages.Count != 0 && messages[0].Order > confirmedAt ? PrimaryMessage.Reported : PrimaryMessage.ConfirmedChoice;
        }
        internal static string BackupNotice(PatchEditingSession session) =>
            "Scene Patcher backed up the original file at " + session.LastBackup + ". " + session.VersionMessage;

        internal sealed class Message {
            internal string Source { get; }
            internal string Text { get; }
            internal StatusTone Tone { get; }
            internal long Order { get; }
            internal bool FollowUp { get; }
            internal bool General { get; }
            internal bool Kept { get; }
            internal Recovery Recovery { get; set; }
            internal Message(string source, string text, StatusTone tone, long order, bool followUp, bool general, bool kept) {
                Source = source; Text = text; Tone = tone; Order = order; FollowUp = followUp; General = general; Kept = kept;
            }
        }
        internal Recovery Recovery => messages.Select(m => m.Recovery).FirstOrDefault(r => r != null);
        internal readonly System.Collections.Generic.HashSet<string> GeneralPlaces = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        Message New(string place, string message, StatusTone tone, bool followUp) => new Message(place, message ?? "", tone, ++messageOrder, followUp, GeneralPlaces.Contains(place), ReferenceEquals(inspected, released));
        readonly System.Collections.Generic.List<Message> messages = new System.Collections.Generic.List<Message>();
        internal System.Collections.Generic.IReadOnlyList<Message> Messages => messages;
        internal string Place => messages.Count == 0 ? null : messages[0].Source;
        internal string Result => messages.Count == 0 ? "" : messages[0].Text;
        internal Func<string, string> Describe;
        internal readonly System.Collections.Generic.HashSet<string> FilePlaces = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        internal string LogLine(string message, string objectPath, string fileLabel) =>
            LogEntry(Place, Place != null && FilePlaces.Contains(Place) ? fileLabel : objectPath, message);
        void Log() { var result = Result; var describe = Describe; PatcherLog.Debug(() => describe == null ? result : describe(result)); }
        string pendingHistoryNotice;
        internal void QueueHistoryNotice(string message) { pendingHistoryNotice = message; }
        internal void FlushHistoryNotice() { if (pendingHistoryNotice == null) return; var message = pendingHistoryNotice; pendingHistoryNotice = null; Report(HistoryPlace, message, StatusTone.Plain); }
        object inspected;
        internal void Inspecting(object handle, bool preserve = false) {
            if (handle == null || ReferenceEquals(handle, inspected)) return;
            if (inspected != null && !preserve) messages.Clear();
            inspected = handle;
        }
        // Keeps post-clear refusals until another object is inspected.
        internal void Released() { messages.Clear(); inspected = released; }
        static readonly object released = new object();
        internal void Refreshed() { messages.Clear(); }
        internal void Clear() { messages.Clear(); pendingHistoryNotice = null; inspected = null; context = null; observedSession = null; observedState = FileVersionState.None; observedMessage = null; observedBackup = null; }
        string context;
        internal void View(string key, bool preserve = false) {
            if (key == context) return;
            if (context != null && !preserve) messages.RemoveAll(m => !m.General && !m.Kept);
            context = key;
        }
        // Undo/Redo may invalidate completed edits, but not Kept post-clear refusals.
        internal void HistoryMoved() { messages.RemoveAll(m => !m.Kept); }
        internal void ChoiceStarted() { messages.RemoveAll(m => !m.Kept); }
        internal void InventoryCurrent() { messages.RemoveAll(m => m.Text.IndexOf(SceneInventory.StaleRefusal, StringComparison.Ordinal) >= 0); }
        // Gizmo keeps the earlier Copy ID result for the same inspection.
        internal void Report(string place, string message, StatusTone tone) {
            if (place == GizmoPlace) messages.RemoveAll(m => m.Source != CopyIdPlace || m.FollowUp);
            else messages.Clear();
            messages.Insert(0, New(place, message, tone, false));
            Log();
        }
        internal void Follow(string place, string message, StatusTone tone) {
            messages.RemoveAll(m => m.FollowUp);
            messages.Insert(0, New(place, message, tone, true));
            Log();
        }
        internal void AddNotice(string place, string message, StatusTone tone) {
            messages.Insert(0, New(place, message, tone, false));
            Log();
        }
        PatchEditingSession observedSession;
        FileVersionState observedState;
        string observedMessage, observedBackup;
        internal bool ObserveFileVersion(PatchEditingSession session, string place) {
            var changed = !ReferenceEquals(observedSession, session) || observedState != session.VersionState
                || observedMessage != session.VersionMessage || observedBackup != session.LastBackup;
            if (changed)
                messages.RemoveAll(m => m.Source == place);
            observedSession = session; observedState = session.VersionState;
            observedMessage = session.VersionMessage; observedBackup = session.LastBackup;
            return changed;
        }
        internal bool CheckFileVersion(PatchEditingSession session, string place) {
            session.CheckFileVersion();
            return ObserveFileVersion(session, place);
        }
        internal void ClearPlace(string place) { messages.RemoveAll(m => m.Source == place && !m.Kept); }
        internal void Withdraw(string place, string message) { messages.RemoveAll(m => m.Source == place && m.Text == message); }
        internal void Refuse(string place, string action, Refusal refusal) {
            var code = refusal?.Code ?? RefusalCode.None;
            Report(place, action + " refused. " + EditReasons.Sentence(EditReasons.Message(code, refusal?.Detail)), StatusTone.Bad);
        }
        internal void Refuse(string place, string action, string reason) =>
            Report(place, action + " refused. " + EditReasons.Sentence(reason), StatusTone.Bad);
        // Pinning compares the scene first unless a pre-pinned token is passed.
        internal bool Run(string place, string action, string blocked, SceneInventory inventory, SceneObservation selected, Func<InspectedTarget, Outcome> change, Func<SceneObservation, InspectedTarget> pin = null, string completed = null, Func<Outcome> guard = null,
            StatusTone completedTone = StatusTone.Good) {
            void RefuseCaught(Exception e) {
                var code = Refusal.CodeOf(e);
                if (code != RefusalCode.None) Refuse(place, action, new Refusal(code, PatcherLog.Reason(e)));
                else Refuse(place, action, PatcherLog.Reason(e));
            }
            if (blocked != null) { Refuse(place, action, blocked); return false; }
            if (inventory == null || selected == null) { Refuse(place, action, "Click Refresh, then inspect an object."); return false; }
            // Check guard before pinning so incomplete cleanup reports its failure instead of a stale-scene error.
            Outcome guarded = null;
            try { guarded = guard?.Invoke(); } catch (Exception e) { RefuseCaught(e); return false; }
            if (guarded != null && !guarded.Applied) { ReportFailure(place, action, selected, guarded); return false; }
            Outcome outcome;
            try { outcome = change(pin != null ? pin(selected) : inventory.PinForEdit(selected)); }
            catch (Exception e) { RefuseCaught(e); return false; }
            if (outcome == null) { Refuse(place, action, "Scene Patcher couldn't determine the result of the edit"); return false; }
            if (!outcome.Applied) { ReportFailure(place, action, selected, outcome); return false; }
            // completed overrides "completed" when an edit applies with a different effect (e.g. crossing pad).
            Report(place, EditResult(action, outcome.Unchanged, outcome.Reverted, completed),
                outcome.Unchanged ? StatusTone.Plain : !outcome.Reverted && completed != null ? completedTone : StatusTone.Good);
            if (outcome.Notice != null) Follow(place, outcome.Notice, StatusTone.Plain);
            return true;
        }
        void ReportFailure(string place, string action, SceneObservation selected, Outcome outcome) {
            var recovery = RecoveryGuidance.For(outcome);
            var isRefusal = outcome.Failure == FailureKind.None || outcome.Failure == FailureKind.Refused;
            var reason = isRefusal ? EditReasons.Message(outcome.RefusalCode, outcome.Error) : null;
            Report(place, recovery.Line(action, reason), RecoveryWarning(recovery.Kind) ? StatusTone.Warning : StatusTone.Bad);
            messages[0].Recovery = recovery;
        }
    }
}
