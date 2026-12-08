// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal enum StatusTone { Plain, Good, Warning, Bad }

internal enum FeedbackKind { Normal, CopyId, Gizmo }

internal readonly struct FileVersionSnapshot {
    internal FileVersionSnapshot(object? owner, FileVersionState state, string? message, string? lastBackup, bool hasDiagnostics) {
        Owner = owner;
        State = state;
        Message = message;
        LastBackup = lastBackup;
        HasDiagnostics = hasDiagnostics;
    }

    internal object? Owner { get; }
    internal FileVersionState State { get; }
    internal string? Message { get; }
    internal string? LastBackup { get; }
    internal bool HasDiagnostics { get; }
    internal bool HasBackupNotice => LastBackup != null && Message != null && HasDiagnostics;
}

internal sealed class EditFeedback {
    internal const string CopyIdPlace = "Copy ID", HistoryPlace = "Undo/Redo", GizmoPlace = "Gizmo";
    internal const string UnchangedResult = "The object already has this value.";

    internal static string EditResult(string action, bool unchanged, bool reverted, string? completed) =>
        unchanged ? UnchangedResult
        : reverted ? action + " completed. This matches the value the object has without this mod, so Scene Patcher cleared the mod value."
        : completed ?? action + " completed.";

    internal static (string Text, StatusTone Tone) GizmoResult(Outcome? outcome, bool pad) =>
        outcome is not { Applied: true } ? ("Gizmo placement refused: " + outcome?.Error, StatusTone.Bad)
        : outcome.Unchanged ? ("Placement unchanged.", StatusTone.Plain)
        : pad ? (PadBindingWindow.PadPlacement("Gizmo placement"), StatusTone.Plain)
        : ("Placement completed.", StatusTone.Good);

    internal static bool RecoveryWarning(FailureKind kind) => kind == FailureKind.AwaitingOutput;

    internal static string LogEntry(string? place, string? objectPath, string message) =>
        (String.IsNullOrEmpty(place) ? "" : "[" + place + "] ") + (String.IsNullOrEmpty(objectPath) ? "" : objectPath + ": ") + message;

    internal static string WithoutSource(string? source, string text) =>
        source != null && text.StartsWith(source + " ", StringComparison.OrdinalIgnoreCase) ? text.Substring(source.Length + 1) : text;

    internal enum PrimaryMessage { None, BackupDiagnosis, Working, WorldChoice, ConfirmedChoice, Reported }

    internal static PrimaryMessage Primary(FileVersionSnapshot? version, bool working, bool worldChoice) =>
        Primary(HasBackupNotice(version), working, worldChoice);

    internal static PrimaryMessage Primary(bool backupDiagnosis, bool working, bool worldChoice) =>
        working ? PrimaryMessage.Working
        : worldChoice ? PrimaryMessage.WorldChoice : backupDiagnosis ? PrimaryMessage.BackupDiagnosis : PrimaryMessage.None;

    internal static bool HasBackupNotice(FileVersionSnapshot? version) => version?.HasBackupNotice == true;

    long messageOrder, confirmedAt;
    string? backupAtConfirmation;

    internal void ChoiceConfirmed(FileVersionSnapshot? version) {
        confirmedAt = messageOrder;
        backupAtConfirmation = version?.LastBackup;
    }

    internal PrimaryMessage Primary(FileVersionSnapshot? version, bool working, bool worldChoice, bool confirmedChoice) {
        var primary = Primary(version, working, worldChoice);
        if (!confirmedChoice || working || worldChoice) return primary;
        if (primary == PrimaryMessage.BackupDiagnosis && version?.LastBackup != backupAtConfirmation) return primary;
        return messages.Count != 0 && messages[0].Order > confirmedAt ? PrimaryMessage.Reported : PrimaryMessage.ConfirmedChoice;
    }

    internal static string BackupNotice(FileVersionSnapshot? version) =>
        "Scene Patcher backed up the original file at " + version?.LastBackup + ". " + version?.Message;

    internal sealed class Message {
        internal string Source { get; }
        internal string Text { get; }
        internal StatusTone Tone { get; }
        internal long Order { get; }
        internal bool FollowUp { get; }
        internal bool General { get; }
        internal bool Kept { get; }
        internal FeedbackKind Kind { get; }
        internal RefusalCode RefusalCode { get; }
        internal Recovery? Recovery { get; set; }

        internal Message(string source, string text, StatusTone tone, long order, bool followUp, bool general, bool kept, FeedbackKind kind, RefusalCode refusalCode) {
            Source = source;
            Text = text;
            Tone = tone;
            Order = order;
            FollowUp = followUp;
            General = general;
            Kept = kept;
            Kind = kind;
            RefusalCode = refusalCode;
        }
    }

    internal Recovery? Recovery => messages.Select(m => m.Recovery).FirstOrDefault(r => r != null);
    internal readonly HashSet<string> GeneralPlaces = new HashSet<string>(StringComparer.Ordinal);

    Message New(string place, string message, StatusTone tone, bool followUp, FeedbackKind kind = FeedbackKind.Normal, RefusalCode refusalCode = RefusalCode.None) =>
        new Message(place, message ?? "", tone, ++messageOrder, followUp, GeneralPlaces.Contains(place), ReferenceEquals(inspected, released), kind, refusalCode);

    readonly List<Message> messages = new List<Message>();
    internal IReadOnlyList<Message> Messages => messages;
    internal string? Place => messages.Count == 0 ? null : messages[0].Source;
    internal string Result => messages.Count == 0 ? "" : messages[0].Text;
    internal Func<string, string>? Describe;
    internal readonly HashSet<string> FilePlaces = new HashSet<string>(StringComparer.Ordinal);

    internal string LogLine(string message, string objectPath, string fileLabel) =>
        LogEntry(Place, Place != null && FilePlaces.Contains(Place) ? fileLabel : objectPath, message);

    void Log() {
        var result = Result;
        var describe = Describe;
        PatcherLog.Debug(() => describe == null ? result : describe(result));
    }

    (string Text, StatusTone Tone)? pendingHistoryNotice;
    internal void QueueHistoryNotice(string message, StatusTone tone) { pendingHistoryNotice = (message, tone); }

    internal void FlushHistoryNotice() {
        if (pendingHistoryNotice is not { } notice) return;
        pendingHistoryNotice = null;
        Report(HistoryPlace, notice.Text, notice.Tone);
    }

    object? inspected;
    internal void Inspecting(object? handle, bool preserve = false) {
        if (handle == null || ReferenceEquals(handle, inspected)) return;
        if (inspected != null && !preserve) messages.Clear();
        inspected = handle;
    }

    internal void Released() { messages.Clear(); inspected = released; }
    static readonly object released = new object();
    internal void Refreshed() { messages.Clear(); }

    internal void Clear() {
        messages.Clear();
        pendingHistoryNotice = null;
        inspected = null;
        context = null;
        observedOwner = null;
        observedState = FileVersionState.None;
        observedMessage = null;
        observedBackup = null;
    }

    string? context;
    internal void View(string key, bool preserve = false) {
        if (key == context) return;
        if (context != null && !preserve) messages.RemoveAll(m => !m.General && !m.Kept);
        context = key;
    }

    internal void HistoryMoved() { messages.RemoveAll(m => !m.Kept); }
    internal void ChoiceStarted() { messages.RemoveAll(m => !m.Kept); }
    internal void InventoryCurrent() { messages.RemoveAll(m => m.RefusalCode == RefusalCode.StaleInventory); }

    internal void Report(string place, string message, StatusTone tone, FeedbackKind kind = FeedbackKind.Normal, RefusalCode refusalCode = RefusalCode.None) {
        if (kind == FeedbackKind.Gizmo) messages.RemoveAll(m => m.Kind != FeedbackKind.CopyId || m.FollowUp);
        else messages.Clear();
        messages.Insert(0, New(place, message, tone, false, kind, refusalCode));
        Log();
    }

    internal void Report(string place, (string Text, StatusTone Tone) message, FeedbackKind kind = FeedbackKind.Normal) =>
        Report(place, message.Text, message.Tone, kind);

    internal void Follow(string place, string message, StatusTone tone) {
        messages.RemoveAll(m => m.FollowUp);
        messages.Insert(0, New(place, message, tone, true));
        Log();
    }

    internal void AddNotice(string place, string message, StatusTone tone) {
        messages.Insert(0, New(place, message, tone, false));
        Log();
    }

    object? observedOwner;
    FileVersionState observedState;
    string? observedMessage, observedBackup;

    internal bool ObserveFileVersion(FileVersionSnapshot version, string place) {
        var changed = !ReferenceEquals(observedOwner, version.Owner) || observedState != version.State
            || observedMessage != version.Message || observedBackup != version.LastBackup;
        if (changed) messages.RemoveAll(m => m.Source == place);
        observedOwner = version.Owner;
        observedState = version.State;
        observedMessage = version.Message;
        observedBackup = version.LastBackup;
        return changed;
    }

    internal void ClearPlace(string place) { messages.RemoveAll(m => m.Source == place && !m.Kept); }
    internal void Withdraw(string place, string message) { messages.RemoveAll(m => m.Source == place && m.Text == message); }

    internal void Refuse(string place, string action, Refusal? refusal) {
        var code = refusal?.Code ?? RefusalCode.None;
        Report(place, action + " refused. " + EditReasons.Sentence(EditReasons.Message(code, refusal?.Detail)), StatusTone.Bad, refusalCode: code);
    }

    internal void Refuse(string place, string action, string reason) =>
        Report(place, action + " refused. " + EditReasons.Sentence(reason), StatusTone.Bad);

    internal bool Run(string place, string action, string? blocked, SceneInventory? inventory, SceneObservation? selected, Func<InspectedTarget, Outcome?> change,
        Func<SceneObservation, InspectedTarget>? pin = null, string? completed = null, Func<Outcome?>? guard = null,
        StatusTone completedTone = StatusTone.Good) {
        void RefuseCaught(Exception e) {
            var code = Refusal.CodeOf(e);
            if (code != RefusalCode.None) Refuse(place, action, new Refusal(code, PatcherLog.Reason(e)));
            else Refuse(place, action, PatcherLog.Reason(e));
        }
        if (blocked != null) { Refuse(place, action, blocked); return false; }
        if (inventory == null || selected == null) { Refuse(place, action, "Click Refresh, then inspect an object."); return false; }
        Outcome? guarded = null;
        try { guarded = guard?.Invoke(); } catch (Exception e) { RefuseCaught(e); return false; }
        if (guarded != null && !guarded.Applied) { ReportFailure(place, action, selected, guarded); return false; }
        Outcome? outcome;
        try { outcome = change(pin != null ? pin(selected) : inventory.PinForEdit(selected)); }
        catch (Exception e) { RefuseCaught(e); return false; }
        if (outcome == null) { Refuse(place, action, "Scene Patcher couldn't determine the result of the edit"); return false; }
        if (!outcome.Applied) { ReportFailure(place, action, selected, outcome); return false; }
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
