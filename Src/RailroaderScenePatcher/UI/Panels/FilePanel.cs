// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Outliner;
using RailroaderScenePatcher.UI.Window;
using TMPro;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Panels;

internal sealed class FilePanel(
    ScenePatcherUi ui,
    Func<MapEditorAttachment?> attachment,
    EditFeedback feedback,
    ScenePatchFileRecoveryPanel recovery,
    (
        Action VersionChanged,
        Action Inspect,
        Action ReadPlacement,
        Func<EditDrafts?> ReadDrafts,
        Action<EditDrafts?> RestoreDrafts,
        Func<Func<Outcome>, Outcome> TrackTerrain
    ) session
)
{
    internal static readonly FeedbackPlace ImportPlace = new("Import", fileLevel: true, fileVersion: true);

    internal FilePanelState.Kind Kind => FilePanelState.Of(attachment()?.Session.FilePanelSnapshot);
    internal bool Locked => Kind != FilePanelState.Kind.None;

    internal void Draw(UIPanelBuilder builder)
    {
        if (attachment() is not { } editor)
            return;
        var kind = Kind;
        ScenePatcherUi.Heading(builder, ScenePatcherUi.Literal(FilePanelState.Heading(kind)), null, null).Height(30);
        ui.ScrollBody(builder, ScenePatcherUi.TabBodyMinimumHeight, content =>
        {
            switch (kind)
            {
                case FilePanelState.Kind.VersionChoice:
                    DrawVersionChoice(content, editor);
                    break;
                case FilePanelState.Kind.Repair:
                    DrawRepair(content, editor);
                    break;
                case FilePanelState.Kind.Import:
                    DrawImport(content, editor);
                    break;
                case FilePanelState.Kind.MissingDependency:
                    ScenePatcherUi.PlainLabel(content, FilePanelState.DependencyMissing);
                    content.AddLabel(FilePanelState.DependencyChoices);
                    break;
                case FilePanelState.Kind.UnreadableInfo:
                    ScenePatcherUi.PlainLabel(content, EditReasons.Sentence(editor.Session.InfoUnreadableReason));
                    ScenePatcherUi.PlainLabel(content, FilePanelState.InfoUnreadable);
                    break;
            }
        });
        ui.ActionRow(builder, Acts(kind, editor), null);
    }

    static void DrawVersionChoice(UIPanelBuilder builder, MapEditorAttachment editor)
    {
        ScenePatcherUi.PlainLabel(builder, EditReasons.Sentence(editor.Session.VersionMessage));
        ScenePatcherUi.Field(builder, FilePanelState.UseFile, FilePanelState.UseFileEffect);
        ScenePatcherUi.Field(builder, FilePanelState.KeepEditor, FilePanelState.KeepEditorEffect);
        ScenePatcherUi.Field(builder, FilePanelState.Import, FilePanelState.ImportEffect);
    }

    static void DrawRepair(UIPanelBuilder builder, MapEditorAttachment editor)
    {
        var current = editor.Session;
        ScenePatcherUi.PlainLabel(builder, EditReasons.Sentence(current.VersionMessage));
        foreach (var problem in current.ScenePatchFileDiagnostics.Where(problem => problem.StartLine > 0))
            ScenePatcherUi.Field(
                builder,
                problem.StartLine == problem.EndLine ? "Line" : "Lines",
                ScenePatchFileRecoveryPanel.Lines(problem)
            );
        ScenePatcherUi.FieldMarkup(
            builder,
            FilePanelState.KeepEditor,
            ScenePatcherUi.PathBreaks(
                ScenePatcherUi.Literal(FilePanelState.RepairKeepEffect(current.FilePanelSnapshot))
            )
        );
    }

    void DrawImport(UIPanelBuilder builder, MapEditorAttachment editor)
    {
        if (editor.Session.Import is not { } import)
            return;
        ScenePatcherUi.PlainLabel(builder, FilePanelState.ImportIntro);
        ScenePatcherUi.Section(builder, "Changes (" + import.Changes.Count + ")");
        if (import.Changes.Count == 0)
            ScenePatcherUi.PlainLabel(builder, "There are no conflict-free changes.");
        foreach (var change in import.Changes)
            builder.AddLabel(
                "<b>"
                    + FilePanelState.KindLabel(change.Kind)
                    + "</b> "
                    + ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(change.Description))
            );
        ScenePatcherUi.Section(builder, "Conflicts (" + import.Conflicts.Count + ")");
        if (import.Conflicts.Count == 0)
            ScenePatcherUi.PlainLabel(builder, "No conflicts.");
        foreach (var conflict in import.Conflicts)
        {
            var number = conflict.Number;
            builder.AddLabel(ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(conflict.Description)));
            ScenePatcherUi.PlainLabel(builder, conflict.EditorSide);
            ScenePatcherUi.PlainLabel(builder, conflict.FileSide);
            ui.TwoSegmentSwitch(
                builder,
                FilePanelState.ChoiceLabel(false),
                conflict.UseFile == false,
                () => ChooseImportVersion(number, false),
                "Keep your edits for this conflict.",
                FilePanelState.ChoiceLabel(true),
                conflict.UseFile == true,
                () => ChooseImportVersion(number, true),
                "Use the file version and discard your edits for this conflict."
            );
        }
    }

    UiAct[] Acts(FilePanelState.Kind kind, MapEditorAttachment editor)
    {
        var current = editor.Session;
        var version = current.ObservedVersion;
        UiAct Current(string label, string tip, string? reason, Action<MapEditorAttachment> run) =>
            ScenePatcherUi.Slot(label, tip, reason, () =>
            {
                if (attachment() is not { } now)
                    return;
                if (FilePanelState.LateRefusal(kind, version, now.Session.FilePanelSnapshot) is not { } late)
                {
                    run(now);
                    return;
                }
                feedback.ObserveFileVersion(now.Session.FileVersionSnapshot);
                feedback.Refuse(ScenePatchFileRecoveryPanel.RecoveryPlace, label, late);
                session.VersionChanged();
                ui.Presentation?.RequestRefresh();
            });
        const string KeepEditorTip = "Continue editing with your current version.";
        switch (kind)
        {
            case FilePanelState.Kind.VersionChoice:
                return new[]
                {
                    Current(FilePanelState.UseFile, "Use the changes from the file on disk.", null, now =>
                        recovery.ChooseFileVersion(now, true, version)
                    ),
                    Current(FilePanelState.KeepEditor, KeepEditorTip, null, now =>
                        recovery.ChooseFileVersion(now, false, version)
                    ),
                    Current(FilePanelState.Import, "Review which changes to bring into the editor.", null, OpenImport),
                };
            case FilePanelState.Kind.Repair:
                return new[]
                {
                    Current(
                        FilePanelState.KeepEditor,
                        KeepEditorTip,
                        !current.VersionFileMissing && current.BackupPreview == null
                            ? "The backup path is unavailable."
                            : null,
                        now => recovery.ChooseFileVersion(now, false, version)
                    ),
                    ScenePatcherUi.Slot(
                        FilePanelState.Details,
                        "Open Session details to see what needs repair.",
                        null,
                        () => ui.LivePresentation.ToggleDetails()
                    ),
                    ScenePatcherUi.Slot(
                        FilePanelState.Copy,
                        "Copy the full diagnosis.",
                        null,
                        () =>
                        {
                            GUIUtility.systemCopyBuffer = ScenePatchFileRecoveryPanel.Diagnosis(
                                current.ScenePatchFileDiagnostics,
                                current.VersionMessage,
                                includeTechnicalDetail: true
                            );
                            feedback.Report(
                                ScenePatchFileRecoveryPanel.RecoveryPlace,
                                "Diagnosis copied to the clipboard.",
                                StatusTone.Good
                            );
                        },
                        shorter: "Copy"
                    ),
                };
            case FilePanelState.Kind.Import:
                return new[]
                {
                    Current(
                        FilePanelState.Import,
                        "Import the listed changes and apply your choices for each conflict.",
                        current.Import?.ApplyRefusal,
                        ApplyImport
                    ),
                    Current(
                        FilePanelState.Cancel,
                        "Discard your conflict choices and return to the version options.",
                        null,
                        CancelImport
                    ),
                };
            case FilePanelState.Kind.MissingDependency:
                return new[]
                {
                    Current(
                        FilePanelState.RestoreDependency,
                        "Add Scene Patcher to the required mods in Info.json now.",
                        null,
                        RestoreDependency
                    ),
                };
            default:
                return Array.Empty<UiAct>();
        }
    }

    void RestoreDependency(MapEditorAttachment editor)
    {
        var result = editor.Session.RestoreDependency();
        feedback.ObserveFileVersion(editor.Session.FileVersionSnapshot);
        if (!result.Applied)
            feedback.Refuse(ScenePatchFileRecoveryPanel.RecoveryPlace, FilePanelState.RestoreDependency, result.Error);
        else
            feedback.Report(
                ScenePatchFileRecoveryPanel.RecoveryPlace,
                "Info.json lists Scene Patcher as a required mod again.",
                StatusTone.Good
            );
        session.VersionChanged();
    }

    void OpenImport(MapEditorAttachment editor)
    {
        var current = editor.Session;
        var result = current.OpenImport();
        feedback.ObserveFileVersion(current.FileVersionSnapshot);
        if (!result.Applied)
            feedback.Refuse(ImportPlace, FeedbackText.PlaceName, result.Error);
        else
            feedback.ClearPlace(ImportPlace);
        session.VersionChanged();
    }

    void ChooseImportVersion(int conflict, bool useFile)
    {
        try
        {
            if (attachment() is not { } editor)
                throw new InvalidOperationException("editing is unavailable");
            editor.Session.ChooseImportVersion(conflict, useFile);
            feedback.ClearPlace(ImportPlace);
        }
        catch (Exception e)
        {
            feedback.Refuse(ImportPlace, "Conflict choice", PatcherLog.Reason(e));
        }
        ui.Presentation?.RequestRefresh();
    }

    void ApplyImport(MapEditorAttachment editor)
    {
        var current = editor.Session;
        var drafts = session.ReadDrafts();
        var result = session.TrackTerrain(current.ApplyImport);
        feedback.ObserveFileVersion(current.FileVersionSnapshot);
        if (!result.Applied)
            feedback.Report(
                ImportPlace,
                FeedbackText.PlaceName.Then("failed. " + EditReasons.Sentence(result.Error)),
                StatusTone.Bad
            );
        else
        {
            editor.Fault.Clear();
            session.Inspect();
            session.ReadPlacement();
            if (current.LastImport is { } imported)
                feedback.Report(
                    ImportPlace,
                    FilePanelState.Completed(imported, current.Outstanding(false).Contains(SaveItem.PatchFile))
                );
            session.RestoreDrafts(drafts);
        }
        session.VersionChanged();
    }

    void CancelImport(MapEditorAttachment editor)
    {
        editor.Session.CancelImport();
        feedback.Report(
            ImportPlace,
            FeedbackText.PlaceName.Then("canceled. Nothing changed. Choose a version to continue."),
            StatusTone.Plain
        );
        session.VersionChanged();
    }

    internal string ImportSnapshot()
    {
        var import = attachment()?.Session.Import;
        return import == null
            ? ""
            : import.GetHashCode() + ":" + String.Join(",", import.Conflicts.Select(c => c.UseFile));
    }

    static string SafeTitle(global::UI.Tooltips.UITooltipProvider? provider)
    {
        try
        {
            if (provider == null)
                return "Unavailable";
            var title = provider.Title;
            return String.IsNullOrEmpty(title) ? "Unavailable" : title;
        }
        catch
        {
            return "Unavailable";
        }
    }

    internal static void LockControls(WindowLock windowLock, RectTransform rect, params RectTransform?[] except)
    {
        if (!windowLock.Locked || rect == null)
            return;
        var exempt = except.Where(e => e != null).ToArray();
        var tip = EditReasons.Tooltip(null, windowLock.Reason);
        foreach (var selectable in rect.GetComponentsInChildren<Selectable>(true))
        {
            if (selectable is Scrollbar || exempt.Any(e => selectable.transform.IsChildOf(e)))
                continue;
            if (selectable.GetComponentInParent<OutlineRowClickHandler>(true) != null)
                continue;
            selectable.interactable = false;
            foreach (var text in selectable.GetComponentsInChildren<TMP_Text>(true))
                text.alpha = InactiveStyle.Alpha;
            OutlinerViewIcons.Dim(selectable);
            var provider = selectable.Ensure<global::UI.Tooltips.UITooltipProvider>();
            var title = SafeTitle(provider);
            provider.DynamicTooltipInfo = () => new TooltipInfo(title, tip);
        }
    }
}
