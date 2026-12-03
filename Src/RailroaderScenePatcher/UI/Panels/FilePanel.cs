// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using TMPro;
using UI.Builder;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Panels {
    internal sealed class FilePanel {
        internal const string ImportPlace = "Import";
        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;

        internal FilePanel(PatcherBehaviour host, ScenePatcherUi ui) { this.host = host; this.ui = ui; }

        internal FilePanelState.Kind Kind => FilePanelState.Of(host.Attachment?.Session);
        internal bool Locked => Kind != FilePanelState.Kind.None;
        internal string LockReason => FilePanelState.Reason(Kind);

        internal void Draw(UIPanelBuilder builder) {
            var session = host.Attachment.Session;
            var kind = Kind;
            ui.Heading(builder, ScenePatcherUi.Literal(FilePanelState.Heading(kind)), null, null).Height(30);
            ui.ScrollBody(builder, ScenePatcherUi.TabBodyMinimumHeight, content => {
                switch (kind) {
                    case FilePanelState.Kind.VersionChoice: DrawVersionChoice(content, session); break;
                    case FilePanelState.Kind.Repair: DrawRepair(content, session); break;
                    case FilePanelState.Kind.Import: DrawImport(content, session); break;
                }
            });
            ui.ActionRow(builder, Acts(kind, session), null);
        }

        void DrawVersionChoice(UIPanelBuilder builder, PatchEditingSession session) {
            ui.PlainLabel(builder, CommandBand.Sentence(session.VersionMessage));
            ui.Field(builder, FilePanelState.UseFile, FilePanelState.UseFileEffect);
            ui.Field(builder, FilePanelState.KeepEditor, FilePanelState.KeepEditorEffect);
            ui.Field(builder, FilePanelState.Import, FilePanelState.ImportEffect);
        }

        void DrawRepair(UIPanelBuilder builder, PatchEditingSession session) {
            ui.PlainLabel(builder, CommandBand.Sentence(session.VersionMessage));
            foreach (var problem in session.ScenePatchFileDiagnostics.Where(problem => problem.StartLine > 0))
                ui.Field(builder, problem.StartLine == problem.EndLine ? "Line" : "Lines",
                    problem.StartLine == problem.EndLine ? problem.StartLine.ToString() : problem.StartLine + " to " + problem.EndLine);
            ui.FieldMarkup(builder, FilePanelState.KeepEditor, ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(FilePanelState.RepairKeepEffect(session))));
        }

        void DrawImport(UIPanelBuilder builder, PatchEditingSession session) {
            var import = session.Import;
            ui.PlainLabel(builder, FilePanelState.ImportIntro);
            ui.Section(builder, "Changes (" + import.Changes.Count + ")");
            if (import.Changes.Count == 0) ui.PlainLabel(builder, "There are no changes without conflicts.");
            foreach (var change in import.Changes)
                builder.AddLabel("<b>" + FilePanelState.KindLabel(change.Kind) + "</b> " + ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(change.Description)));
            ui.Section(builder, "Conflicts (" + import.Conflicts.Count + ")");
            if (import.Conflicts.Count == 0) ui.PlainLabel(builder, "No conflicts.");
            foreach (var conflict in import.Conflicts) {
                var number = conflict.Number;
                builder.AddLabel(ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(conflict.Description)));
                ui.PlainLabel(builder, conflict.EditorSide);
                ui.PlainLabel(builder, conflict.FileSide);
                ui.TwoSegmentSwitch(builder,
                    FilePanelState.ChoiceLabel(false), conflict.UseFile == false, () => ChooseImportVersion(number, false), "Keep your edits for this conflict.",
                    FilePanelState.ChoiceLabel(true), conflict.UseFile == true, () => ChooseImportVersion(number, true), "Use the file version for this conflict and discard your edits for it.");
            }
        }

        UiAct[] Acts(FilePanelState.Kind kind, PatchEditingSession session) {
            var version = session.ObservedVersion;
            Action Current(Action run) => () => { if (!FilePanelState.Late(kind, version, host.Attachment?.Session)) run(); };
            switch (kind) {
                case FilePanelState.Kind.VersionChoice: return new[] {
                    ScenePatcherUi.Slot(FilePanelState.UseFile, "Use the changes from the file on disk.", null, Current(() => host.Recovery.ChooseFileVersion(true))),
                    ScenePatcherUi.Slot(FilePanelState.KeepEditor, "Continue editing with your current version.", null, Current(() => host.Recovery.ChooseFileVersion(false))),
                    ScenePatcherUi.Slot(FilePanelState.Import, "Review which changes to bring into the editor.", null, Current(OpenImport)) };
                case FilePanelState.Kind.Repair: return new[] {
                    ScenePatcherUi.Slot(FilePanelState.KeepEditor, "Continue editing with your current version.", !session.VersionFileMissing && session.BackupPreview == null ? "The backup path is unavailable." : null, Current(() => host.Recovery.ChooseFileVersion(false))),
                    ScenePatcherUi.Slot(FilePanelState.Details, "Open Details to read the full diagnosis for this session.", null, () => ui.Presentation.ToggleDetails()),
                    ScenePatcherUi.Slot(FilePanelState.Copy, "Copy the full diagnosis.", null, () => { GUIUtility.systemCopyBuffer = ScenePatchFileRecoveryPanel.FullDiagnosis(session); host.Feedback.Report(ScenePatchFileRecoveryPanel.RecoveryPlace, "Diagnosis copied to the clipboard."); }) };
                case FilePanelState.Kind.Import: return new[] {
                    ScenePatcherUi.Slot(FilePanelState.Import, "Apply all changes and your choices for all conflicts in this overview together.", session.Import?.ApplyRefusal, Current(ApplyImport)),
                    ScenePatcherUi.Slot(FilePanelState.Cancel, "Close the overview and discard your conflict choices. Nothing changes. You still need to choose a version.", null, Current(CancelImport)) };
                default: return Array.Empty<UiAct>();
            }
        }

        void OpenImport() {
            var session = host.Attachment.Session;
            var result = session.OpenImport();
            host.Feedback.ObserveFileVersion(session, ScenePatchFileRecoveryPanel.RecoveryPlace);
            if (!result.Applied) host.Feedback.Refuse(ImportPlace, "Import", result.Error);
            else host.Feedback.ClearPlace(ImportPlace);
            host.VersionChanged();
        }

        void ChooseImportVersion(int conflict, bool useFile) {
            try { host.Attachment.Session.ChooseImportVersion(conflict, useFile); }
            catch (Exception e) { host.Feedback.Refuse(ImportPlace, "Conflict choice", PatcherLog.Reason(e)); }
            host.Presentation?.RequestRefresh();
        }

        void ApplyImport() {
            var session = host.Attachment.Session;
            var drafts = host.ReadEditDrafts();
            var result = host.TrackEditTerrain(session.ApplyImport);
            host.Feedback.ObserveFileVersion(session, ScenePatchFileRecoveryPanel.RecoveryPlace);
            if (!result.Applied) host.Feedback.Report(ImportPlace, "Import failed. " + CommandBand.Sentence(result.Error));
            else {
                host.Attachment.Fault.Clear();
                host.Inspect();
                host.ReadPlacement();
                host.Feedback.Report(ImportPlace, FilePanelState.Completed(session.LastImport, session.Outstanding(false).Contains(PatchEditingSession.PatchData)));
                host.RestoreEditDrafts(drafts);
            }
            host.VersionChanged();
        }

        void CancelImport() {
            host.Attachment.Session.CancelImport();
            host.Feedback.Report(ImportPlace, "Import canceled. Nothing changed. " + WindowGuidance.ChooseVersion);
            host.VersionChanged();
        }

        internal string ImportSnapshot() {
            var import = host.Attachment?.Session.Import;
            return import == null ? "" : import.GetHashCode() + ":" + String.Join(",", import.Conflicts.Select(c => c.UseFile));
        }

        internal void LockControls(RectTransform rect, params RectTransform[] except) => LockControls(rect, false, except);
        internal void LockControls(RectTransform rect, bool keepRows, params RectTransform[] except) {
            if (host.WindowLockReason == null || rect == null) return;
            var locked = rect.Ensure<UnavailableControls>();
            locked.Reason = () => host.WindowLockReason;
            locked.Except = except.Where(e => e != null).ToArray();
            locked.KeepRows = keepRows;
            locked.Apply();
        }
    }

    internal sealed class UnavailableControls : MonoBehaviour {
        internal Func<string> Reason = () => null;
        internal RectTransform[] Except = Array.Empty<RectTransform>();
        internal bool KeepRows;
        int nextFrame;
        static readonly int UiLayer = LayerMask.NameToLayer("UI");

        void LateUpdate() {
            string reason = null;
            try { reason = Reason(); } catch { }
            if (reason == null) { Release(); return; }
            LockRows();
            if (Time.frameCount >= nextFrame) Apply();
        }

        static string RowTitle(OutlineRowClickHandler row) {
            var provider = row.GetComponent<global::UI.Tooltips.UITooltipProvider>();
            string tooltip = null;
            try { tooltip = provider?.Title; } catch { }
            var label = row.GetComponentsInChildren<TMP_Text>(true).Select(t => System.Text.RegularExpressions.Regex.Replace(t.text ?? "", "<[^>]*>", "").Trim()).FirstOrDefault(t => t.Length != 0);
            return FilePanelState.RowTitle(tooltip, label);
        }

        void LockRows() {
            if (KeepRows) return;
            foreach (var clicks in GetComponentsInChildren<OutlineRowClickHandler>(true)) {
                if (Except.Any(e => e != null && clicks.transform.IsChildOf(e))) continue;
                var saved = clicks.GetComponent<UnavailableRow>();
                if (saved == null) {
                    saved = clicks.gameObject.AddComponent<UnavailableRow>();
                    saved.Alphas = clicks.GetComponentsInChildren<TMP_Text>(true).Select(t => Tuple.Create(t, t.alpha)).ToArray();
                    var row = clicks; var source = Reason;
                    var provider = clicks.GetComponent<global::UI.Tooltips.UITooltipProvider>();
                    if (provider != null) provider.DynamicTooltipInfo = () => new TooltipInfo(RowTitle(row), CommandBand.Tooltip(null, source()));
                }
                if (clicks.enabled) clicks.enabled = false;
                foreach (var text in clicks.GetComponentsInChildren<TMP_Text>(true)) if (text.alpha != CommandBand.InactiveAlpha) text.alpha = CommandBand.InactiveAlpha;
                foreach (var disclosure in clicks.GetComponentsInChildren<Button>(true)) {
                    if (UiLayer < 0 || disclosure.gameObject.layer == UiLayer) continue;
                    saved.Layers.Add(Tuple.Create(disclosure.gameObject, disclosure.gameObject.layer));
                    disclosure.gameObject.layer = UiLayer;
                }
            }
        }

        internal void Apply() {
            nextFrame = Time.frameCount + 15;
            foreach (var selectable in GetComponentsInChildren<Selectable>(true)) {
                if (Except.Any(e => e != null && selectable.transform.IsChildOf(e))) continue;
                if (selectable is Scrollbar) continue;
                if (KeepRows && selectable.GetComponentInParent<OutlineRowClickHandler>(true) != null) continue;
                var saved = selectable.GetComponent<UnavailableTooltip>();
                if (saved == null) {
                    var provider = selectable.GetComponent<global::UI.Tooltips.UITooltipProvider>();
                    string title = null;
                    try { title = provider?.Title; } catch { }
                    if (String.IsNullOrEmpty(title)) title = selectable.GetComponentsInChildren<TMP_Text>(true).Select(t => System.Text.RegularExpressions.Regex.Replace(t.text ?? "", "<[^>]*>", "").Trim()).FirstOrDefault(t => t.Length != 0) ?? "Unavailable";
                    saved = selectable.gameObject.AddComponent<UnavailableTooltip>();
                    saved.Title = title; saved.Interactable = selectable.interactable; saved.HadProvider = provider != null;
                    saved.Dynamic = provider?.DynamicTooltipInfo;
                    saved.Alphas = selectable.GetComponentsInChildren<TMP_Text>(true).Select(t => Tuple.Create(t, t.alpha)).ToArray();
                }
                selectable.interactable = false;
                foreach (var text in selectable.GetComponentsInChildren<TMP_Text>(true)) text.alpha = CommandBand.InactiveAlpha;
                var tooltip = selectable.Ensure<global::UI.Tooltips.UITooltipProvider>();
                var shown = saved.Title; var source = Reason;
                var owner = selectable.GetComponentInParent<OutlineRowClickHandler>(true);
                tooltip.DynamicTooltipInfo = owner != null ? (Func<TooltipInfo>)(() => new TooltipInfo(RowTitle(owner), CommandBand.Tooltip(null, source())))
                    : () => new TooltipInfo(shown, CommandBand.Tooltip(null, source()));
            }
            LockRows();
        }

        internal void Release() {
            foreach (var saved in GetComponentsInChildren<UnavailableTooltip>(true)) {
                var selectable = saved.GetComponent<Selectable>();
                if (selectable != null) selectable.interactable = saved.Interactable;
                foreach (var pair in saved.Alphas) if (pair.Item1 != null) pair.Item1.alpha = pair.Item2;
                var tooltip = saved.GetComponent<global::UI.Tooltips.UITooltipProvider>();
                if (tooltip != null) {
                    if (saved.HadProvider) tooltip.DynamicTooltipInfo = saved.Dynamic;
                    else Destroy(tooltip);
                }
                Destroy(saved);
            }
            foreach (var row in GetComponentsInChildren<UnavailableRow>(true)) {
                var clicks = row.GetComponent<OutlineRowClickHandler>();
                if (clicks != null) clicks.enabled = true;
                foreach (var pair in row.Alphas) if (pair.Item1 != null) pair.Item1.alpha = pair.Item2;
                foreach (var pair in row.Layers) if (pair.Item1 != null) pair.Item1.layer = pair.Item2;
                var tooltip = row.GetComponent<global::UI.Tooltips.UITooltipProvider>();
                if (tooltip != null) tooltip.DynamicTooltipInfo = null;
                Destroy(row);
            }
            var group = GetComponent<CanvasGroup>();
            if (group != null) group.interactable = true;
            Destroy(this);
        }
    }

    internal sealed class UnavailableRow : MonoBehaviour {
        internal Tuple<TMP_Text, float>[] Alphas = Array.Empty<Tuple<TMP_Text, float>>();
        internal readonly List<Tuple<GameObject, int>> Layers = new List<Tuple<GameObject, int>>();
    }

    internal sealed class UnavailableTooltip : MonoBehaviour {
        internal string Title;
        internal bool Interactable, HadProvider;
        internal Func<TooltipInfo> Dynamic;
        internal Tuple<TMP_Text, float>[] Alphas = Array.Empty<Tuple<TMP_Text, float>>();
    }
}
