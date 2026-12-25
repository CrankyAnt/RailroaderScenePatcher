// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Panels;

internal sealed class ScenePatchFileRecoveryPanel(
    ScenePatcherUi ui,
    Func<MapEditorAttachment?> attachment,
    EditFeedback feedback,
    (
        Action Inspect,
        Action ReadPlacement,
        Action VersionChanged,
        Action<MapEditorAttachment> EditingReady,
        Action<ScenePatchFileResult?> ReplaceDiagnostics
    ) session
)
{
    internal static readonly FeedbackPlace RecoveryPlace = new("Scene patch file", fileLevel: true, fileVersion: true);

    enum RecoveryStep
    {
        None,
        ReviewReread,
        ReviewFreshStart,
    }

    RecoveryStep recoveryStep;
    EditFeedback.Message? freshStartMessage;
    bool freshStartSeen;

    internal static string Diagnosis(
        IReadOnlyList<ScenePatchFileDiagnostic> problems,
        string? versionMessage,
        bool includeTechnicalDetail
    ) =>
        problems.Count == 0
            ? (versionMessage ?? "")
            : String.Join(
                "\n\n",
                problems.Select(problem =>
                {
                    var location = String.IsNullOrEmpty(problem.Path) ? "Scene patch file" : problem.Path;
                    if (problem.StartLine > 0)
                        location +=
                            problem.StartLine == problem.EndLine
                                ? ", line " + problem.StartLine
                                : ", lines " + problem.StartLine + " to " + problem.EndLine;
                    return location
                        + ": "
                        + EditReasons.Sentence(problem.Message)
                        + (String.IsNullOrEmpty(problem.Fragment) ? "" : "\nFile excerpt:\n" + problem.Fragment)
                        + (String.IsNullOrEmpty(problem.Expected) ? "" : "\nExpected: " + problem.Expected)
                        + (
                            !includeTechnicalDetail || String.IsNullOrEmpty(problem.TechnicalDetail)
                                ? ""
                                : "\nTechnical detail: " + problem.TechnicalDetail
                        );
                })
            );

    internal static string Lines(ScenePatchFileDiagnostic problem) =>
        problem.StartLine == problem.EndLine
            ? problem.StartLine.ToString(CultureInfo.CurrentCulture)
            : problem.StartLine + " to " + problem.EndLine;

    internal void ChooseFileVersion(MapEditorAttachment editor, bool useFile, string? shownVersion)
    {
        var current = editor.Session;
        var result = useFile ? current.UseFileVersion(shownVersion) : current.KeepEditorVersion(shownVersion);
        feedback.ObserveFileVersion(current.FileVersionSnapshot);
        if (!result.Applied)
        {
            feedback.Refuse(RecoveryPlace, useFile ? "Use file version" : "Keep editor version", result.Notice);
        }
        else
        {
            editor.Fault.Clear();
            if (useFile)
            {
                session.ReplaceDiagnostics(current.LastVersionApplication);
                session.Inspect();
            }
            session.ReadPlacement();
            if (useFile)
                feedback.Report(RecoveryPlace, FilePanelState.FileVersionApplied(current.LastVersionApplication));
            else
                feedback.Report(RecoveryPlace, "Kept the editor version.", StatusTone.Plain);
        }
        session.VersionChanged();
        editor.RefreshChrome();
    }

    internal void Track()
    {
        var current = attachment()?.Session;
        if (current == null)
        {
            freshStartSeen = false;
            return;
        }
        if (current.FreshStartPending)
        {
            freshStartSeen = true;
            return;
        }
        if (!freshStartSeen)
            return;
        freshStartSeen = false;
        if (freshStartMessage != null)
        {
            feedback.Withdraw(freshStartMessage);
            freshStartMessage = null;
        }
        session.ReplaceDiagnostics(null);
        session.Inspect();
        ui.Presentation?.RequestRefresh();
    }

    internal string Snapshot()
    {
        var current = attachment()?.Session;
        if (current == null)
            return "";
        return String.Join(
            "|",
            recoveryStep,
            current.Blocked,
            current.LastBackup,
            current.FreshStartPending,
            current.CanStartFresh,
            String.Join(
                "\n",
                current.ScenePatchFileDiagnostics.Select(d => d.Path + d.StartLine + d.Message + d.TechnicalDetail)
            )
        );
    }

    internal void Draw(UIPanelBuilder builder)
    {
        if (attachment() is not { } editor)
            return;
        var current = editor.Session;
        var problems = current.ScenePatchFileDiagnostics;
        if (current.Blocked == null && problems.Count == 0 && current.LastBackup == null)
            return;
        ScenePatcherUi.Section(builder, "Scene patch file");
        if (current.VersionMessage != null)
            ScenePatcherUi.PlainLabel(builder, current.VersionMessage);
        if (current.Blocked != null)
            builder.AddLabel(ScenePatcherUi.PathBreaks(ScenePatcherUi.Tint(ScenePatcherUi.Amber, current.Blocked)));
        foreach (var problem in problems)
        {
            ScenePatcherUi.FieldLabel(builder, problem.Path.Length == 0 ? "Scene patch file" : problem.Path);
            builder.AddLabel(ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(problem.Message)));
            if (problem.StartLine > 0)
                ScenePatcherUi.Field(builder, problem.StartLine == problem.EndLine ? "Line" : "Lines", Lines(problem));
            if (!String.IsNullOrEmpty(problem.Fragment))
                ScenePatcherUi.Field(builder, "File excerpt", problem.Fragment);
            if (!String.IsNullOrEmpty(problem.Expected))
                ScenePatcherUi.Field(builder, "Expected", problem.Expected);
        }
        if (problems.Count != 0 || current.Blocked != null)
            DrawReferenceButtons(builder);
        if (current.LastBackup != null)
            ScenePatcherUi.FieldMarkup(
                builder,
                "Backup of the original",
                ScenePatcherUi.PathBreaks(
                    ScenePatcherUi.Literal(
                        current.LastBackup
                            + (
                                current.FreshStartPending
                                    ? " (Save replaces the original with the new empty scene patch file)"
                                    : ""
                            )
                    )
                )
            );
        if (problems.Count != 0)
            ui.Button(builder, "Copy to clipboard", () =>
                    GUIUtility.systemCopyBuffer = Diagnosis(
                        current.ScenePatchFileDiagnostics,
                        current.VersionMessage,
                        includeTechnicalDetail: true
                    )
                )
                .Tooltip("Copy to clipboard", "Copy the full diagnosis.");
        if (current.Blocked == null)
        {
            recoveryStep = RecoveryStep.None;
            return;
        }
        switch (recoveryStep)
        {
            case RecoveryStep.ReviewReread:
                ScenePatcherUi.PlainLabel(
                    builder,
                    "The patcher reads the current file. If it accepts the file, it immediately applies the modifications it can, and you can edit the scene patch again. Otherwise, the scene patch file stays protected. Read again leaves the file unchanged. It won't restore any unrecognized content that was deleted."
                );
                DrawConfirmation(builder, "Read again", "Click after you finish correcting the file.", () =>
                    Recover(editor, "Read again", current.Reread(true, editor.NativeDirty))
                );
                break;
            case RecoveryStep.ReviewFreshStart when current.CanStartFresh:
                ScenePatcherUi.PlainLabel(
                    builder,
                    "Start fresh discards all content, including content the patcher doesn't recognize. The patcher makes a backup beside the original. The next Save replaces the original with an empty scene patch file."
                );
                DrawConfirmation(
                    builder,
                    "Back up and start fresh",
                    "Click only if you intend to replace the entire file.",
                    () => Recover(editor, "Start fresh", current.FreshStart(true, editor.NativeDirty))
                );
                break;
            default:
                ScenePatcherUi.HRow(
                    builder,
                    row =>
                    {
                        ui.Button(row, "Read again", () => recoveryStep = RecoveryStep.ReviewReread)
                            .Tooltip(
                                "Read again",
                                "Review what happens when you read the file again after correcting it outside the Map Editor."
                            );
                        if (current.CanStartFresh)
                            ui.Button(row, "Start fresh", () => recoveryStep = RecoveryStep.ReviewFreshStart)
                                .Tooltip(
                                    "Start fresh",
                                    "Review the steps to back up the scene patch file and replace it with an empty one."
                                );
                    },
                    spacer: true
                );
                break;
        }
    }

    internal void DrawReferenceButtons(UIPanelBuilder builder) =>
        ScenePatcherUi.HRow(
            builder,
            row =>
            {
                ui.Button(row, "Format reference", () => GuideLinks.Open(GuideLinks.FormatReference))
                    .Tooltip(
                        "Format reference",
                        "Open the scene patch file reference in your browser to check fields and values."
                    );
                ui.Button(row, "Recovery guide", () => GuideLinks.Open(GuideLinks.Recovery))
                    .Tooltip(
                        "Recovery guide",
                        "Open the guide to correcting a protected scene patch file in your browser."
                    );
            },
            spacer: true
        );

    void DrawConfirmation(UIPanelBuilder builder, string label, string tooltip, Action confirm) =>
        ScenePatcherUi.HRow(
            builder,
            row =>
            {
                ui.Button(row, label, confirm).Tooltip(label, tooltip);
                ui.Button(row, "Cancel", () => recoveryStep = RecoveryStep.None)
                    .Tooltip("Cancel", "Close the confirmation and keep the file protected.");
            },
            spacer: true
        );

    void Recover(MapEditorAttachment editor, string action, Outcome outcome)
    {
        recoveryStep = RecoveryStep.None;
        var current = editor.Session;
        feedback.ObserveFileVersion(current.FileVersionSnapshot);
        if (!outcome.Applied)
        {
            feedback.Refuse(RecoveryPlace, action, outcome.Notice);
            return;
        }
        session.EditingReady(editor);
        if (current.FreshStartPending)
        {
            freshStartMessage = feedback.Report(
                RecoveryPlace,
                "Start fresh completed. The backup is at "
                    + current.LastBackup
                    + ". Save replaces the original with an empty scene patch file.",
                StatusTone.Good
            );
        }
        else
        {
            session.ReplaceDiagnostics(current.LastReread);
            session.Inspect();
            session.ReadPlacement();
            feedback.Report(RecoveryPlace, FilePanelState.RereadCompleted(current.LastReread));
        }
        session.VersionChanged();
        try
        {
            attachment()?.RefreshChrome();
        }
        catch { }
    }
}
