// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal enum StatusTone
{
    Plain,
    Good,
    Warning,
    Bad,
}

internal enum FeedbackKind
{
    Normal,
    CopyId,
    Gizmo,
}

internal readonly struct FileVersionSnapshot(
    object? owner,
    FileVersionState state,
    string? message,
    string? lastBackup,
    bool hasDiagnostics,
    string? dependencyRefusal
)
{
    internal object? Owner => owner;
    internal FileVersionState State => state;
    internal string? Message => message;
    internal string? LastBackup => lastBackup;
    internal string? DependencyRefusal => dependencyRefusal;
    internal bool HasBackupNotice => lastBackup != null && message != null && hasDiagnostics;
}

internal enum InspectorTab
{
    Object,
    Placement,
    Connections,
    Changes,
}

internal readonly struct FeedbackView : IEquatable<FeedbackView>
{
    readonly InspectorTab? tab;
    readonly int placementMode;
    readonly GuidedTaskStep? guidedStep;

    FeedbackView(InspectorTab? tab, int placementMode, GuidedTaskStep? guidedStep)
    {
        this.tab = tab;
        this.placementMode = placementMode;
        this.guidedStep = guidedStep;
    }

    internal static FeedbackView Inspector(InspectorTab tab, int placementMode) =>
        new(tab, tab == InspectorTab.Placement ? placementMode : 0, null);

    internal static FeedbackView Guided(GuidedTaskStep step) => new(null, 0, step);

    public bool Equals(FeedbackView other) =>
        tab == other.tab && placementMode == other.placementMode && guidedStep == other.guidedStep;

    public override bool Equals(object? obj) => obj is FeedbackView other && Equals(other);

    public override int GetHashCode() => (tab, placementMode, guidedStep).GetHashCode();

    public static bool operator ==(FeedbackView left, FeedbackView right) => left.Equals(right);

    public static bool operator !=(FeedbackView left, FeedbackView right) => !left.Equals(right);
}

internal sealed class FeedbackPlace(string name, bool general = false, bool fileLevel = false, bool fileVersion = false)
{
    internal string Name => name;
    internal bool General => general;
    internal bool FileLevel => fileLevel;
    internal bool FileVersion => fileVersion;
}

internal sealed class EditFeedback
{
    internal static readonly FeedbackPlace CopyIdPlace = new("Copy ID", general: true),
        HistoryPlace = new("Undo/Redo", fileLevel: true),
        GizmoPlace = new("Gizmo"),
        GizmoStartPlace = new("Gizmo");
    internal const string UnchangedResult = "The object already has this value.";

    internal static string EditResult(string action, bool unchanged, bool reverted, string? completed) =>
        unchanged ? UnchangedResult
        : reverted
            ? action
                + " completed. Scene Patcher cleared the mod value because the new value matches the one the object has without this mod."
        : completed ?? action + " completed.";

    internal static (string Text, StatusTone Tone) GizmoResult(Outcome? outcome, bool pad) =>
        outcome is not { Applied: true } ? ("Gizmo placement refused: " + outcome?.Error, StatusTone.Bad)
        : outcome.Unchanged ? ("Placement unchanged.", StatusTone.Plain)
        : pad ? (PadBindingWindow.PadPlacement("Gizmo placement"), StatusTone.Plain)
        : ("Placement completed.", StatusTone.Good);

    internal static bool RecoveryWarning(FailureKind kind) => kind == FailureKind.AwaitingOutput;

    internal static string LogEntry(string? place, string? objectPath, string message) =>
        (String.IsNullOrEmpty(place) ? "" : "[" + place + "] ")
        + (String.IsNullOrEmpty(objectPath) ? "" : objectPath + ": ")
        + message;

    internal static string WithoutSource(string? source, string text) =>
        source != null && text.StartsWith(source + " ", StringComparison.OrdinalIgnoreCase)
            ? text.Substring(source.Length + 1)
            : text;

    internal enum PrimaryMessage
    {
        None,
        BackupDiagnosis,
        Working,
        WorldChoice,
        ConfirmedChoice,
        Reported,
    }

    internal static PrimaryMessage Primary(FileVersionSnapshot? version, bool working, bool worldChoice) =>
        Primary(HasBackupNotice(version), working, worldChoice);

    internal static PrimaryMessage Primary(bool backupDiagnosis, bool working, bool worldChoice) =>
        working ? PrimaryMessage.Working
        : worldChoice ? PrimaryMessage.WorldChoice
        : backupDiagnosis ? PrimaryMessage.BackupDiagnosis
        : PrimaryMessage.None;

    internal static bool HasBackupNotice(FileVersionSnapshot? version) => version?.HasBackupNotice == true;

    long messageOrder,
        confirmedAt;
    string? backupAtConfirmation;

    internal void ChoiceConfirmed(FileVersionSnapshot? version)
    {
        confirmedAt = messageOrder;
        backupAtConfirmation = version?.LastBackup;
    }

    internal PrimaryMessage Primary(FileVersionSnapshot? version, bool working, bool worldChoice, bool confirmedChoice)
    {
        var primary = Primary(version, working, worldChoice);
        if (!confirmedChoice || working || worldChoice)
            return primary;
        if (primary == PrimaryMessage.BackupDiagnosis && version?.LastBackup != backupAtConfirmation)
            return primary;
        return messages.Count != 0 && messages[0].Order > confirmedAt
            ? PrimaryMessage.Reported
            : PrimaryMessage.ConfirmedChoice;
    }

    internal static string BackupNotice(FileVersionSnapshot? version) =>
        "Scene Patcher backed up the original file at " + version?.LastBackup + ". " + version?.Message;

    internal sealed class Message(
        FeedbackPlace source,
        string text,
        StatusTone tone,
        long order,
        bool followUp,
        FeedbackKind kind,
        RefusalCode refusalCode
    )
    {
        internal FeedbackPlace Source => source;
        internal string Text => text;
        internal StatusTone Tone => tone;
        internal long Order => order;
        internal bool FollowUp => followUp;
        internal FeedbackKind Kind => kind;
        internal RefusalCode RefusalCode => refusalCode;
        internal Recovery? Recovery { get; set; }
    }

    internal Recovery? Recovery => messages.Select(m => m.Recovery).FirstOrDefault(r => r != null);

    Message New(
        FeedbackPlace place,
        string message,
        StatusTone tone,
        bool followUp,
        FeedbackKind kind = FeedbackKind.Normal,
        RefusalCode refusalCode = RefusalCode.None
    ) => new Message(place, message ?? "", tone, ++messageOrder, followUp, kind, refusalCode);

    readonly List<Message> messages = new List<Message>();
    Message? interrupted;
    internal IReadOnlyList<Message> Messages => messages;
    internal FeedbackPlace? Place => messages.Count == 0 ? null : messages[0].Source;
    internal string Result => messages.Count == 0 ? "" : messages[0].Text;
    internal Func<string, string>? Describe;

    internal string LogLine(string message, string? objectPath, string? fileLabel) =>
        LogEntry(Place?.Name, Place is { FileLevel: true } ? fileLabel : objectPath, message);

    void Log()
    {
        var result = Result;
        var describe = Describe;
        PatcherLog.Debug(() => describe == null ? result : describe(result));
    }

    (string Text, StatusTone Tone)? pendingHistoryNotice;

    internal void QueueHistoryNotice(string message, StatusTone tone)
    {
        pendingHistoryNotice = (message, tone);
    }

    internal void FlushHistoryNotice()
    {
        if (pendingHistoryNotice is not { } notice)
            return;
        pendingHistoryNotice = null;
        Report(HistoryPlace, notice.Text, notice.Tone);
    }

    object? inspected;

    internal void Inspecting(object? handle, bool preserve = false)
    {
        if (handle == null || ReferenceEquals(handle, inspected))
            return;
        if (!preserve)
            messages.Clear();
        inspected = handle;
    }

    internal void Released()
    {
        messages.Clear();
        inspected = null;
    }

    internal void Refreshed()
    {
        messages.Clear();
    }

    internal void Clear()
    {
        messages.Clear();
        pendingHistoryNotice = null;
        inspected = null;
        context = null;
        observedOwner = null;
        observedState = FileVersionState.None;
        observedMessage = null;
        observedBackup = null;
        observedDependency = null;
    }

    FeedbackView? context;

    internal void View(FeedbackView view, bool preserve = false)
    {
        if (view == context)
            return;
        if (context != null && !preserve)
            messages.RemoveAll(m => !m.Source.General && m != interrupted);
        context = view;
    }

    internal void HistoryMoved()
    {
        messages.RemoveAll(m => m != interrupted);
    }

    internal void ChoiceStarted()
    {
        messages.RemoveAll(m => m != interrupted);
    }

    internal void InventoryCurrent()
    {
        messages.RemoveAll(m => m.RefusalCode == RefusalCode.StaleInventory);
    }

    internal Message Report(
        FeedbackPlace place,
        string message,
        StatusTone tone,
        FeedbackKind kind = FeedbackKind.Normal,
        RefusalCode refusalCode = RefusalCode.None
    )
    {
        if (kind == FeedbackKind.Gizmo)
            messages.RemoveAll(m => m.Kind != FeedbackKind.CopyId || m.FollowUp);
        else
            messages.Clear();
        var reported = New(place, message, tone, false, kind, refusalCode);
        messages.Insert(0, reported);
        Log();
        return reported;
    }

    internal void Report(
        FeedbackPlace place,
        (string Text, StatusTone Tone) message,
        FeedbackKind kind = FeedbackKind.Normal
    ) => Report(place, message.Text, message.Tone, kind);

    internal void Follow(FeedbackPlace place, string message, StatusTone tone)
    {
        messages.RemoveAll(m => m.FollowUp);
        messages.Insert(0, New(place, message, tone, true));
        Log();
    }

    internal void AddNotice(FeedbackPlace place, string message, StatusTone tone)
    {
        messages.Insert(0, New(place, message, tone, false));
        Log();
    }

    object? observedOwner;
    FileVersionState observedState;
    string? observedMessage,
        observedBackup,
        observedDependency;

    internal bool ObserveFileVersion(FileVersionSnapshot version)
    {
        var changed =
            !ReferenceEquals(observedOwner, version.Owner)
            || observedState != version.State
            || observedMessage != version.Message
            || observedBackup != version.LastBackup
            || observedDependency != version.DependencyRefusal;
        if (changed)
            messages.RemoveAll(m => m.Source.FileVersion);
        observedOwner = version.Owner;
        observedState = version.State;
        observedMessage = version.Message;
        observedBackup = version.LastBackup;
        observedDependency = version.DependencyRefusal;
        return changed;
    }

    internal void ClearPlace(FeedbackPlace place)
    {
        messages.RemoveAll(m => m.Source == place);
    }

    internal void WithdrawFollowUp(FeedbackPlace place)
    {
        messages.RemoveAll(m => m.FollowUp && m.Source == place);
    }

    internal void Withdraw(Message message)
    {
        messages.Remove(message);
    }

    internal void Refuse(FeedbackPlace place, string action, Refusal? refusal, FeedbackKind kind = FeedbackKind.Normal)
    {
        var code = refusal?.Code ?? RefusalCode.None;
        Report(
            place,
            action + " refused. " + EditReasons.Sentence(EditReasons.Message(code, refusal?.Detail)),
            StatusTone.Bad,
            kind,
            code
        );
    }

    internal void Refuse(FeedbackPlace place, string action, string? reason, FeedbackKind kind = FeedbackKind.Normal) =>
        Report(place, action + " refused. " + EditReasons.Sentence(reason), StatusTone.Bad, kind);

    internal void RefuseInterrupted(FeedbackPlace place, string action, string reason)
    {
        Refuse(place, action, reason);
        interrupted = messages[0];
    }

    internal void Refuse(
        FeedbackPlace place,
        string action,
        Exception exception,
        bool useBaseException = false,
        FeedbackKind kind = FeedbackKind.Normal
    ) =>
        Refuse(
            place,
            action,
            new Refusal(Refusal.CodeOf(exception), PatcherLog.Reason(exception, useBaseException)),
            kind
        );

    internal void RefuseWithGuidance(FeedbackPlace place, string action, Exception exception, string guidance)
    {
        PatcherLog.Debug(() => action + ": " + PatcherLog.Reason(exception, useBaseException: true));
        var code = Refusal.CodeOf(exception);
        if (code == RefusalCode.StaleInventory)
            guidance = SceneInventory.StaleRefusal + ". " + WindowGuidance.RefreshAndInspect;
        Report(place, action + " refused. " + guidance, StatusTone.Bad, refusalCode: code);
    }

    internal bool Run(
        FeedbackPlace place,
        string action,
        string? blocked,
        SceneInventory? inventory,
        SceneObservation? selected,
        Func<InspectedTarget, Outcome?> change,
        Func<SceneObservation, InspectedTarget>? pin = null,
        string? completed = null,
        Func<Outcome?>? guard = null,
        StatusTone completedTone = StatusTone.Good
    )
    {
        if (blocked != null)
        {
            Refuse(place, action, blocked);
            return false;
        }
        if (inventory == null || selected == null)
        {
            Refuse(place, action, WindowGuidance.RefreshAction + ", then inspect an object.");
            return false;
        }
        Outcome? guarded = null;
        try
        {
            guarded = guard?.Invoke();
        }
        catch (Exception e)
        {
            ReportFailure(place, action, e);
            return false;
        }
        if (guarded != null && !guarded.Applied)
        {
            ReportFailure(place, action, guarded);
            return false;
        }
        Outcome? outcome;
        try
        {
            outcome = change(pin != null ? pin(selected) : inventory.PinForEdit(selected));
        }
        catch (Exception e)
        {
            ReportFailure(place, action, e);
            return false;
        }
        if (outcome == null)
        {
            Refuse(place, action, "Scene Patcher couldn't determine the result of the edit");
            return false;
        }
        if (!outcome.Applied)
        {
            ReportFailure(place, action, outcome);
            return false;
        }
        Report(
            place,
            EditResult(action, outcome.Unchanged, outcome.Reverted, completed),
            outcome.Unchanged ? StatusTone.Plain
                : !outcome.Reverted && completed != null ? completedTone
                : StatusTone.Good
        );
        if (outcome.Notice != null)
            Follow(place, outcome.Notice, StatusTone.Plain);
        return true;
    }

    void ReportFailure(FeedbackPlace place, string action, Exception exception)
    {
        var outcome = new Outcome { RefusalCode = Refusal.CodeOf(exception) };
        PatchEditingSession.Fail(outcome, exception);
        ReportFailure(place, action, outcome);
    }

    internal void ReportFailure(FeedbackPlace place, string action, Outcome outcome, string? guidance = null)
    {
        if (RecoveryGuidance.For(outcome) is not { } recovery)
            return;
        var isRefusal = outcome.Failure == FailureKind.None || outcome.Failure == FailureKind.Refused;
        var reason = isRefusal ? EditReasons.Message(outcome.RefusalCode, outcome.Error) : null;
        Report(
            place,
            recovery.Line(action, guidance ?? reason),
            RecoveryWarning(recovery.Kind) ? StatusTone.Warning : StatusTone.Bad,
            refusalCode: isRefusal ? outcome.RefusalCode : RefusalCode.None
        );
        messages[0].Recovery = recovery;
    }
}
