// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Text;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing;

public enum EditingFailure
{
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

public sealed class EditingFault
{
    readonly LogOnce written = new LogOnce();
    public string? Text { get; private set; }

    public static string Describe(EditingFailure failure, string detail)
    {
        switch (failure)
        {
            case EditingFailure.ReloadPending:
            case EditingFailure.ReloadStopped:
            case EditingFailure.HookUnavailable:
                return detail;
            case EditingFailure.ReloadCancelled:
                return "Reload canceled: " + detail;
            case EditingFailure.ReturnTimedOut:
                return "Scene Patcher couldn't return to your working location within five minutes. Check the Player log for loading errors before trying again.";
            case EditingFailure.LocationNotRestored:
                return "The Map Editor reloaded, but your working location could not be restored: " + detail;
            case EditingFailure.OutstandingUnknown:
                return "Scene Patcher couldn't check for unsaved changes. It assumes there are unsaved changes. Details: "
                    + detail;
            case EditingFailure.HistoryError:
                return "A Map Editor Undo or Redo step failed. The scene and scene patch file may differ. Details: "
                    + detail;
            case EditingFailure.ExitCancelled:
                return "The Map Editor stayed open because the patcher couldn't check for unsaved changes. " + detail;
            case EditingFailure.FileCheck:
                return "Couldn't check the scene patch file: " + detail;
            case EditingFailure.GizmoRestore:
                return detail;
            case EditingFailure.GizmoPreview:
                return "The gizmo drag failed: " + detail;
            case EditingFailure.GizmoUnavailable:
                return "The patcher couldn't show the gizmo: " + detail;
            case EditingFailure.GizmoCleanup:
                return "Scene Patcher couldn't verify that it reverted the gizmo preview. "
                    + WindowGuidance.ReloadMapEditor
                    + " "
                    + detail;
            case EditingFailure.HistoryTracking:
                return "Scene Patcher couldn't record a change to the Map Editor's Undo or Redo history: " + detail;
            case EditingFailure.ChromeRefresh:
                return "The Map Editor title and Save button couldn't be updated: " + detail;
            case EditingFailure.HistoryCheck:
                return "The Map Editor Undo or Redo step couldn't be checked: " + detail;
            default:
                throw new ArgumentOutOfRangeException(nameof(failure));
        }
    }

    public void Fail(EditingFailure failure, ReportableText detail = default, string? subject = null)
    {
        var line = new ReportableText(Record(failure, detail, subject), ReportTo.PatcherAuthor);
        written.Error(line.Shown, line.Text, line.ReportTo);
    }

    public void Refuse(EditingFailure failure, ReportableText detail)
    {
        var line = Record(failure, detail, null);
        written.Warning(line, line);
    }

    string Record(EditingFailure failure, ReportableText detail, string? subject)
    {
        if (failure != EditingFailure.HistoryError)
            Text = Describe(failure, detail.Shown);
        var sentence = Describe(failure, detail.Embedded).TrimEnd();
        if (
            !sentence.EndsWith(".", StringComparison.Ordinal)
            && !sentence.EndsWith("!", StringComparison.Ordinal)
            && !sentence.EndsWith("?", StringComparison.Ordinal)
        )
            sentence += ".";
        return (String.IsNullOrEmpty(subject) ? "" : subject + ": ") + sentence;
    }

    public void Clear()
    {
        Text = null;
    }
}

public sealed class SaveRefusalException(string message, Exception? cause = null)
    : InvalidOperationException(message, cause);

public static class SaveFailures
{
    public static bool Correctable(Exception? error)
    {
        for (var at = error; at != null; at = at.InnerException)
            if (at is SaveRefusalException or IOException or UnauthorizedAccessException or DecoderFallbackException)
                return true;
        return false;
    }
}

public sealed class EditRefusalException : Exception
{
    public EditRefusalException(string? message, Exception? cause = null)
        : base(message, cause) { }

    public static T Check<T>(Func<T> check)
    {
        try
        {
            return check();
        }
        catch (EditRefusalException)
        {
            throw;
        }
        catch (Exception e) when (!(e is OutOfMemoryException))
        {
            throw new EditRefusalException(PatcherLog.Reason(e) ?? "", e);
        }
    }

    public static void Check(Action check) =>
        Check<object?>(() =>
        {
            check();
            return null;
        });
}

public sealed class DragFault
{
    readonly EditingFault fault;
    bool written;

    public DragFault(EditingFault fault)
    {
        this.fault = fault ?? throw new ArgumentNullException(nameof(fault));
    }

    public void Begin() => written = false;

    public bool Fail(EditingFailure failure, ReportableText detail, string subject)
    {
        if (written)
            return false;
        written = true;
        fault.Fail(failure, detail, subject);
        return true;
    }
}
