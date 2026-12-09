// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Outliner;
using RailroaderScenePatcher.UI.Panels;
using RailroaderScenePatcher.World;
using TMPro;
using UI.Builder;
using UnityEngine.UI;
using UnityEngine;
using RailroaderScenePatcher.World.Overlay;

namespace RailroaderScenePatcher.UI.Window;

internal sealed class InspectorLayout(ScenePatcherUi ui, IInspectedObject subject, IEditRequests requests, IWorldTools world, EditFeedback feedback,
    (string[] Placement, string[] Binding, string[] Segments, string[] PadLength) editFields, OutlinerPanel outlinerPanel, FilePanel filePanel,
    DuplicatePanel duplicatePanel, GuidedTaskPanel guidedPanel, CrossingConnectionsPanel crossingPanel, ReplacementMarkerIdPanel markerIdPanel,
    PadBindingController padBinding, EmptyFileCleanupPanel cleanupPanel, ScenePatchFileRecoveryPanel recoveryPanel, Action<UIPanelBuilder> drawCompact) {
    internal const string ChangesStateTip = "Whether this mod added the object or changed an existing object.";
    internal const string RemoveModification = "Remove modification";
    const string ClearActivity = "Clear activity", DiscardPrepared = "Discard", ClearBinding = "Clear binding", ClearLocation = "Clear location";
    const string TeleportNamePlace = "Teleport name", SetTeleportNameAction = "Set teleport name";
    const string BellSound = "Bell sound", BellSoundTip = "Choose the crossing's bell sound. Choose None to silence the bell.";
    const string PadLengthPlace = "Pad length";
    const float RefreshWidth = 75, LampSpacing = 4, LampGap = 3, InventoryWord = 66, SaveWord = 72;
    const float LeftBandWidth = RefreshWidth + 2 * (ScenePatcherUi.LampDot + LampGap) + InventoryWord + SaveWord + 3 * LampSpacing;
    static readonly string[] TrackLocationColumns = { "Segment", "End", "Distance" }, LengthColumn = { "Length" }, IdsColumn = { "IDs" };
    static readonly string[] PlacementModes = { "Numeric", "Gizmo", "Snap", "Follow" };

    readonly UIState<string> inspectorTab = new UIState<string>(ScenePatcherUi.ObjectTab);
    global::UI.Gizmos.TransformGizmoMode gizmoTool = global::UI.Gizmos.TransformGizmoMode.Move;
    int placementMode;
    bool candidateDetails, dependenciesLong, runtimeLong, firstOpenDone;
    RectTransform? refreshButton, windowHelpButton;
    string? teleportNameEntry;
    TargetIdentity? teleportNameFor;
    TMP_Text?[]? gizmoPlacement;
    GameObject? gizmoDragMessage, padDragMessage;
    UIPanel? leftBandSection, inspectorSection;
    (bool Compact, bool Locked, bool Duplicate, IReadOnlyList<SceneObservation>?, int, string?, OutlinerFilter, bool, string) built;
    SceneObservation? builtOutlinerSelected;
    string? builtOutlinerCrossingKey;
    int rowsDueFrame = -1;

    (bool Compact, bool Locked, bool Duplicate, IReadOnlyList<SceneObservation>?, int, string?, OutlinerFilter, bool, string) BuildInputs() {
        var entries = subject.Inventory?.Entries;
        return (ui.Presentation.Compact && !filePanel.Locked, filePanel.Locked, duplicatePanel.Open, entries, entries?.Count ?? 0,
            InventoryPresentationState.EmptyListReason(subject.Inventory), outlinerPanel.Filter, OutlinerGrouping.ByPlace,
            (subject.ChangeStamp() ?? "") + "|" + (subject.Attachment?.Session.ModificationCount ?? 0));
    }

    internal bool TryPartialRefresh() {
        var inputs = BuildInputs();
        if (inputs.Compact || inputs.Locked || inputs.Duplicate || leftBandSection == null || inspectorSection == null || built != inputs) return false;
        if ((outlinerPanel.SearchText ?? "") != (outlinerPanel.DrawnSearch ?? "")) return false;
        var sameCrossing = builtOutlinerCrossingKey == outlinerPanel.CrossingNodeKey;
        var sameSelection = ReferenceEquals(builtOutlinerSelected, subject.Selected) && sameCrossing;
        var clicked = sameSelection || outlinerPanel.SelectionMatchesOutlinerClick(subject.Selected, outlinerPanel.CrossingNodeKey);
        if (outlinerPanel.ScrollRequested || !clicked) {
            if (!sameCrossing) return false;
            rowsDueFrame = Time.frameCount + 1;
        }
        builtOutlinerSelected = subject.Selected;
        builtOutlinerCrossingKey = outlinerPanel.CrossingNodeKey;
        ui.Presentation.ClearInspectorScroll();
        leftBandSection.SetNeedsRebuild();
        inspectorSection.SetNeedsRebuild();
        return true;
    }

    internal void BuildDeferredRows() {
        if (rowsDueFrame < 0 || Time.frameCount < rowsDueFrame || Input.GetMouseButton(0)) return;
        rowsDueFrame = -1;
        outlinerPanel.RebuildRows();
    }

    internal void DrawLeftBandSection(UIPanelBuilder builder) {
        leftBandSection = builder.AddRebuildableSection(section => {
            section.ConfigureLayout(0f);
            DrawLeftBand(section, Mathf.Clamp(outlinerPanel.Width, OutlinerPanel.MinimumWidth, OutlinerMaximum()));
        });
    }

    internal string ActiveTab { get => inspectorTab.Value; set => inspectorTab.Value = value; }
    internal string HelpRegionOf(string tab) => tab == ScenePatcherUi.ConnectionsTab && crossingPanel.ActiveCircuit != null ? ScenePatcherUi.CircuitEditorHelp : tab;
    internal int PlacementMode { get => placementMode; set => placementMode = value; }
    internal global::UI.Gizmos.TransformGizmoMode GizmoTool => gizmoTool;
    internal bool CandidateDetails => candidateDetails;
    internal string? ChoiceBlock => world.Selection?.Pending != null ? "Confirm or cancel the pending world choice first." : null;
    internal string FeedbackView() => inspectorTab.Value + "/" + (inspectorTab.Value == ScenePatcherUi.PlacementTab ? placementMode : 0);
    internal void ResetLiveDragVisuals() { gizmoPlacement = null; gizmoDragMessage = null; padDragMessage = null; }

    internal void DrawWindow(UIPanelBuilder builder) {
        leftBandSection = null; inspectorSection = null; rowsDueFrame = -1;
        built = BuildInputs();
        if (built.Compact) { drawCompact(builder); return; }
        builtOutlinerSelected = subject.Selected;
        builtOutlinerCrossingKey = outlinerPanel.CrossingNodeKey;
        ui.ClearTyped();
        builder.ConfigureLayout(4f);
        var columns = builder.HStack(row => {
            if (ui.Presentation.FirstOpen && !firstOpenDone) { firstOpenDone = true; outlinerPanel.ResetWidth(); }
            var width = Mathf.Clamp(outlinerPanel.Width, OutlinerPanel.MinimumWidth, OutlinerMaximum());
            var outlinerRect = row.VStack(col => { currentBandWidth = width; outlinerPanel.Draw(col); });
            if (filePanel.Locked) filePanel.LockControls(outlinerRect, refreshButton);
            else if (duplicatePanel.Open) filePanel.LockControls(outlinerRect, true);
            var outliner = outlinerRect.gameObject.AddComponent<LayoutElement>();
            outliner.minWidth = width; outliner.preferredWidth = width; outliner.flexibleWidth = 0; outliner.flexibleHeight = 10000;
            ui.Presentation.Divider(row, outliner, OutlinerPanel.MinimumWidth, OutlinerMaximum, () => outlinerPanel.Width, w => outlinerPanel.Width = w);
            var inspectorRect = row.VStack(col => {
                col.ConfigureLayout(0f);
                inspectorSection = col.AddRebuildableSection(section => {
                    ui.ClearTyped();
                    DrawInspector(section);
                });
            });
            var inspector = inspectorRect.gameObject.AddComponent<LayoutElement>();
            inspector.minWidth = ScenePatcherUi.InspectorMinimumWidth; inspector.preferredWidth = ScenePatcherUi.InspectorMinimumWidth;
            inspector.flexibleWidth = 10000; inspector.flexibleHeight = 10000;
        }).gameObject.AddComponent<LayoutElement>();
        columns.flexibleWidth = 10000; columns.flexibleHeight = 10000;
    }

    float currentBandWidth = OutlinerPanel.DefaultWidth;

    float OutlinerMaximum() => Mathf.Max(OutlinerPanel.MinimumWidth, ui.Presentation.ContentWidth - NativePresentation.DividerWidth - ScenePatcherUi.InspectorMinimumWidth - 26);

    internal void DrawLeftBand(UIPanelBuilder builder, float? overrideWidth = null) {
        var fit = LeftBandWidth <= (overrideWidth ?? currentBandWidth) + 0.5f;
        var stale = subject.Inventory == null || subject.Inventory.IsStale || subject.DefinitionsStale;
        var unsaved = Unsaved(out var saveText);
        var saveAvailable = subject.Attachment != null && subject.Attachment.Session.SaveRefusal == null;
        builder.HStack(row => {
            row.ConfigureLayout(4f);
            var refresh = ui.Button(row, "Refresh", () => { subject.CheckFileVersion(); if (!filePanel.Locked) { OutlinerGrouping.InvalidatePlaces(); subject.BeginInspectRefresh(); } });
            refreshButton = refresh.RectTransform;
            if (filePanel.Locked) ScenePatcherUi.AllowDuringRepair(refresh.RectTransform);
            refresh.Tooltip("Refresh", "Read the scene and the scene patch files of the enabled mods again, without applying changes.");
            DrawLamp(row, fit, filePanel.Locked ? "Paused" : stale ? "Stale" : "Current", !filePanel.Locked && !stale, InventoryWord,
                filePanel.Locked ? filePanel.LockReason : InventoryPresentationState.Notice(subject.Inventory, subject.DefinitionsStale));
            DrawLamp(row, fit, unsaved ? "Unsaved" : saveAvailable ? "Saved" : "Blocked", saveAvailable && !unsaved, SaveWord, saveText);
            row.Spacer();
        }).Height(ScenePatcherUi.RowHeight);
    }

    static void DrawLamp(UIPanelBuilder row, bool fit, string word, bool good, float wordWidth, string? reason) {
        var color = good ? ScenePatcherUi.Green : ScenePatcherUi.Amber;
        var tip = EditReasons.Sentence(reason);
        var lamp = row.HStack(parts => {
            parts.ConfigureLayout(LampGap);
            if (!fit) return;
            parts.AddLabel(ScenePatcherUi.Tint(color, word)).TextWrap(TextOverflowModes.Overflow, TextWrappingModes.NoWrap)
                .Width(wordWidth).Height(ScenePatcherUi.RowHeight).Tooltip(word, tip);
        });
        ScenePatcherUi.AddLampDot(lamp, color).Tooltip(word, tip);
        lamp.ChildrenKeepHeight().Height(ScenePatcherUi.RowHeight);
        if (!fit) return;
        var own = lamp.Ensure<LayoutElement>();
        own.minWidth = own.preferredWidth = ScenePatcherUi.LampDot + LampGap + wordWidth;
        own.flexibleWidth = 0;
    }

    static string SaveNotice(IReadOnlyList<string> outstanding, FileVersionState version, bool fileMissing) {
        var reason = version == FileVersionState.Changed ? "Choose a file version before saving."
            : version != FileVersionState.Repair ? null
            : fileMissing ? "Restore the scene patch file or click Keep editor version before saving."
            : "Resolve the scene patch file issue before saving.";
        if (outstanding.Count == 0) return reason ?? "No changes to save.";
        var writes = PatchEditingSession.OutstandingWriteList(outstanding);
        return reason == null ? "Click Save to write " + writes + "." : "Unsaved " + writes + ". " + reason;
    }

    internal RectTransform DrawRightBand(UIPanelBuilder builder) => builder.HStack(row => {
        row.ConfigureLayout(4f);
        var selected = subject.Selected;
        var pending = world.Selection?.Pending != null;
        var select = EditReasons.SelectInWorld(world.Selection != null, pending);
        ui.Button(row, "Select in world", () => world.BeginSelection(SelectionKind.SceneObject, null)).Inactive(select != null)
            .Tooltip("Select in world", EditReasons.Tooltip("Click a marker in the world to inspect its object.", select));
        var groupNode = selected == null ? outlinerPanel.CrossingNode : null;
        var focus = groupNode != null ? (groupNode.Point == null ? "This crossing has no position." : null) : EditReasons.Focus(selected != null, subject.FocusUnavailable());
        var starter = selected != null && selected.Family == StarterPlacements.Family;
        ui.Button(row, "Focus", () => { if (selected != null) world.Focus(selected); else outlinerPanel.FocusCrossingNode(); }).Inactive(focus != null)
            .Tooltip("Focus", EditReasons.Tooltip(groupNode != null ? "Move the camera to the selected crossing." : starter ? "Move the camera to the marker's track point, where the start setup places its cars." : "Move the camera to the inspected object.", focus));
        var keepDraft = guidedPanel.Enabled && (guidedPanel.Step == GuidedTaskStep.Values || guidedPanel.Step == GuidedTaskStep.Review);
        var clear = keepDraft && !pending ? "No world choice is pending." : EditReasons.Clear(selected != null, pending);
        ui.Button(row, "Clear", world.ClearInspection).Inactive(clear != null)
            .Tooltip("Clear", EditReasons.Tooltip(keepDraft ? "Cancel the world choice and keep the object and draft." : "End the inspection and cancel a pending world choice, gizmo, or snap. Applied changes stay.", clear));
        var copy = EditReasons.CopyId(selected != null, subject.Attachment?.Session.CopyIdRefusal);
        ui.Button(row, "Copy ID", CopyIdentity).Inactive(copy != null)
            .Tooltip("Copy ID", EditReasons.Tooltip("Copy the object's ID, placement, and the map ID needed by the scene patch file.", copy));
        row.Spacer();
        windowHelpButton = ui.Presentation.TitleHelp ? null : ui.HelpButton(row, NativePresentation.WindowHelpRegion, "Window");
    }).Height(ScenePatcherUi.RowHeight);

    bool Unsaved(out string? text) {
        if (subject.Attachment == null) { text = String.IsNullOrEmpty(requests.EditingStatus) ? "Editing is unavailable." : requests.EditingStatus; return false; }
        try {
            var outstanding = subject.Attachment.Session.Outstanding(subject.Attachment.NativeDirty);
            text = SaveNotice(outstanding, subject.Attachment.Session.VersionState, subject.Attachment.Session.VersionFileMissing);
            return outstanding.Count != 0;
        } catch (Exception e) { text = "Couldn't check for outstanding work: " + PatcherLog.Reason(e, useBaseException: true); return true; }
    }

    void CopyIdentity() {
        if (subject.Selected is not { } selected) return;
        try {
            GUIUtility.systemCopyBuffer = subject.CopyIdText(selected);
            feedback.Report(EditFeedback.CopyIdPlace, "Copied the ID for " + ReferenceReadout.Target(selected.Identity, ReferenceStatus.Observed) + ".", StatusTone.Plain, FeedbackKind.CopyId);
        } catch (Exception e) { feedback.Report(EditFeedback.CopyIdPlace, "Couldn't copy the ID: " + PatcherLog.Reason(e, useBaseException: true), StatusTone.Bad, FeedbackKind.CopyId); }
    }

    internal string? EditedModId { get { try { return subject.Attachment?.Session.ModId; } catch { return null; } } }
    internal bool IsAdded(SceneObservation? entry) => InventoryPresentationState.IsAdded(entry, EditedModId);
    internal string ChangesBadge(bool changed, FailureKind? failure) =>
        String.Join(" ", ObjectLabels.Badges(changed, IsAdded(subject.Selected), failure).Select(ScenePatcherUi.BadgeMarkup).DefaultIfEmpty("Unchanged"));
    internal bool IsChanged(SceneObservation? entry) { try { return subject.Attachment != null && InventoryPresentationState.IsChanged(subject.Attachment.Session, subject.Inventory?.Entries, entry); } catch { return false; } }
    internal FailureKind? FailureOf(SceneObservation? entry) {
        try {
            if (subject.Attachment == null || entry == null) return null;
            var session = subject.Attachment.Session;
            var entries = subject.Inventory?.Entries;
            return ObjectLabels.ShownFailure(InventoryPresentationState.IsChanged(session, entries, entry), InventoryPresentationState.NotApplied(session, entries, entry)?.Kind);
        } catch { return null; }
    }

    void DrawInspector(UIPanelBuilder builder) {
        builder.ConfigureLayout(4f);
        subject.RefreshSeveralModifications();
        filePanel.LockControls(DrawRightBand(builder), windowHelpButton);
        if (duplicatePanel.Open && !filePanel.Locked) { duplicatePanel.Draw(builder); DrawFooter(builder); return; }
        if (filePanel.Locked && subject.Selected == null) { filePanel.Draw(builder); DrawFooter(builder); return; }
        var headingRow = ObjectHeading(builder).Height(ScenePatcherUi.RowHeight);
        filePanel.LockControls(headingRow);
        if (subject.Selected == null) {
            var crossingLabel = duplicatePanel.CrossingNodeLabel();
            var subtitle = DuplicateState.EmptyInstruction(crossingLabel) ?? DuplicateState.CrossingField;
            ScenePatcherUi.Line(builder, $"<style=Footnote>{ScenePatcherUi.Literal(subtitle)}</style>", DuplicateState.EmptyHeading(crossingLabel), subtitle);
            DrawSwitchRow(builder, row => ScenePatcherUi.Line(row, "", null, null, ScenePatcherUi.RowHeight));
            if (outlinerPanel.CrossingNode?.Identity != null && !filePanel.Locked && !guidedPanel.Enabled) duplicatePanel.DrawCrossingNode(builder);
        } else DrawStateRows(builder);

        if (filePanel.Locked) filePanel.Draw(builder);
        else if (guidedPanel.Enabled) guidedPanel.Draw(builder);
        else {
            builder.AddTabbedPanels(inspectorTab, tabs => {
                tabs.AddTab("Object", ScenePatcherUi.ObjectTab, body => DrawTab(body, ScenePatcherUi.ObjectTab, DrawObject));
                tabs.AddTab("Placement", ScenePatcherUi.PlacementTab, body => DrawTab(body, ScenePatcherUi.PlacementTab, DrawPlacement));
                tabs.AddTab("Connections", ScenePatcherUi.ConnectionsTab, body => DrawTab(body, ScenePatcherUi.ConnectionsTab, DrawConnections));
                tabs.AddTab("Changes", ScenePatcherUi.ChangesTab, body => DrawTab(body, ScenePatcherUi.ChangesTab, DrawChanges));
            });
        }
        var tabView = headingRow.parent.GetComponentInChildren<global::UI.TabView.TabView>(true);
        if (tabView != null) {
            var tabsLayout = tabView.Ensure<LayoutElement>();
            tabsLayout.minHeight = tabsLayout.preferredHeight = ScenePatcherUi.TabStripHeight + ScenePatcherUi.TabBodyMinimumHeight + ScenePatcherUi.RowHeight;
            tabsLayout.flexibleHeight = 10000;
            foreach (var toggle in tabView.GetComponentsInChildren<Toggle>(true)) {
                var strip = toggle.transform.parent as RectTransform;
                if (strip != null && strip.parent == tabView.transform) strip.Height(ScenePatcherUi.TabStripHeight);
                if (guidedPanel.Enabled) toggle.enabled = false;
                var title = toggle.GetComponentInChildren<TMP_Text>(true);
                if (title == null) continue;
                title.overflowMode = TextOverflowModes.Ellipsis; title.textWrappingMode = TextWrappingModes.NoWrap;
                title.margin = new Vector4(8, title.margin.y, 8, title.margin.w);
            }
        }
        DrawFooter(builder);
    }

    void DrawStateRows(UIPanelBuilder builder) {
        if (StateOf() is not { } state) return;
        ScenePatcherUi.Line(builder, state.Kind, "State", state.Plain);
        var full = state.Badges(shortProblems: false);
        DrawSwitchRow(builder, row => {
            var badges = ScenePatcherUi.Line(row, full, "State", state.Plain, ScenePatcherUi.RowHeight);
            ProblemBadgeFit.Attach(badges, full, state.Badges(shortProblems: true));
            return badges;
        });
    }

    void DrawSwitchRow(UIPanelBuilder builder, Func<UIPanelBuilder, RectTransform> drawLeft) {
        filePanel.LockControls(ScenePatcherUi.HRow(builder, row => {
            drawLeft(row).EqualFlexibleWidth(0);
            DrawModeSwitch(row);
        }, spacing: 12f));
    }

    void DrawModeSwitch(UIPanelBuilder row) => ui.TwoSegmentSwitch(row,
        "Inspector", !guidedPanel.Enabled, guidedPanel.Leave, "Show the object's values and edits in tabs. An unfinished guided task ends without writing anything.",
        "Guided", guidedPanel.Enabled, guidedPanel.Open, "Work through Target, Values, Review, and Apply to complete an edit.", compact: true);

    internal RectTransform ObjectHeading(UIPanelBuilder builder) => subject.Selected is not { } selected ? duplicatePanel.EmptyHeading(builder)
        : ScenePatcherUi.Heading(builder, ScenePatcherUi.Literal(OutlinerGrouping.InspectorName(selected, subject.Inventory, outlinerPanel.TrackPoint)),
            "Object", OutlinerGrouping.InspectorPath(selected, subject.Inventory, outlinerPanel.TrackPoint));

    internal sealed class HeadingState(string kind, string fixedParts, string shortFixed, string rest, string plain) {
        internal const string Gap = "  ";

        internal string Kind => kind;
        internal string Fixed => fixedParts;
        internal string Plain => plain;

        internal string RestWith(bool withKind) => Joined(withKind ? kind : null, rest);

        internal string Badges(bool shortProblems) => Joined(shortProblems ? shortFixed : fixedParts, rest);

        static string Joined(params string?[] parts) => String.Join(Gap, parts.Where(part => !String.IsNullOrEmpty(part)));
    }

    internal HeadingState? StateOf() {
        var selected = subject.Selected;
        if (selected == null) return null;
        var standsAlone = OutlinerGrouping.StandsAlone(subject.Inventory?.Entries, selected);
        var family = ObjectLabels.ShownFamily(selected, standsAlone);
        var badges = ObjectLabels.Badges(IsChanged(selected), IsAdded(selected), FailureOf(selected));
        var problemCount = selected.Problems.Count;
        var count = ProblemCount(problemCount);
        var inactive = selected.Active ? null : "Inactive";
        var inspectionOnly = selected.InspectionOnly == null ? null : "Inspection only";
        var restParts = ObjectLabels.StateParts(null, inactive, null, inspectionOnly, null);
        string FixedWith(string? problems) {
            var markup = problems == null ? null : $"<color={ScenePatcherUi.Red}>{problems}</color>";
            return String.Join(HeadingState.Gap, ObjectLabels.StateParts(null, null, badges.Select(ScenePatcherUi.BadgeMarkup), null, markup));
        }
        return new HeadingState($"<style=Footnote>{ScenePatcherUi.Literal(family)}</style>", FixedWith(count), FixedWith(count == null ? null : $"{problemCount}"),
            String.Join(HeadingState.Gap, restParts), PlainState(selected, family, badges, count));
    }

    string PlainState(SceneObservation selected, string? family, IEnumerable<ObjectLabels.Badge> badges, string? count) {
        var text = new List<string?> { family };
        if (!selected.Active) text.Add("Inactive");
        text.AddRange(badges.Select(BadgeWords));
        if (selected.InspectionOnly != null) text.Add(ObjectLabels.InspectionOnlyLine(selected.InspectionOnly));
        if (count != null) text.Add(count);
        var current = ReferenceReadout.Current(ReferenceStatus.Observed, subject.Inventory?.IsStale == true);
        return $"{String.Join("; ", text)}\n{ReferenceReadout.Target(selected.Identity, current)}";
    }

    static string BadgeWords(ObjectLabels.Badge badge) => ReferenceEquals(badge, ObjectLabels.Changed) ? "Changed by this mod"
        : ReferenceEquals(badge, ObjectLabels.Refused) ? "Modification refused" : ReferenceEquals(badge, ObjectLabels.NotApplied) ? "Modification not applied" : "Added by this mod";

    static string? ProblemCount(int problems) => problems == 0 ? null : problems == 1 ? "1 problem" : $"{problems} problems";

    internal static RectTransform StateRow(UIPanelBuilder builder, HeadingState state, bool kind, float height,
        Action<UIPanelBuilder>? trailing = null) {
        return ScenePatcherUi.HRow(builder, row => {
            if (state.Fixed.Length != 0) ScenePatcherUi.FittedLine(row, state.Fixed, "State", state.Plain, height);
            ScenePatcherUi.Line(row, state.RestWith(kind), "State", state.Plain, height).EqualFlexibleWidth(0);
            trailing?.Invoke(row);
        }, height, spacing: 12f);
    }

    void DrawTab(UIPanelBuilder builder, string id, Action<UIPanelBuilder> body) {
        var view = ui.ScrollBody(builder, ScenePatcherUi.TabBodyMinimumHeight, content => {
            var region = HelpRegionOf(id);
            var help = HelpCatalog.Regions[region];
            content.HStack(row => {
                row.AddLabel("<style=Footnote>" + help.Intro + "</style>").TextWrap(TextOverflowModes.Ellipsis, TextWrappingModes.Normal).Height(32).FlexibleWidth();
                ui.HelpButton(row, region, help.Title);
            }).Height(32);
            if (subject.Selected == null) content.AddExpandingVerticalSpacer();
            else body(content);
        }, reserveScrollbar: id == ScenePatcherUi.ConnectionsTab);
        var crossing = id == ScenePatcherUi.ConnectionsTab && ObjectOperations.EditsCoverage(subject.Selected?.Identity);
        var actions = ui.ActionRow(builder, TabActs(id), ChoiceBlock, fitFullLabels: crossing && crossingPanel.ActiveCircuit != null);
        if (crossing) {
            NativePresentation.BlockBackground(view.GetComponent<ScrollRect>().viewport);
            NativePresentation.BlockBackground(actions);
        }
    }

    string SelectionProblemMarkup => world.SelectionProblem is { } problem ? ScenePatcherUi.ToneMarkup(problem.Text, problem.Tone) : "";
    string? HoldWarning => subject.Selected?.Handle is GameObject held ? GroupWorld.HoldWarning(held, FollowsGroup) : null;
    bool FollowsGroup => SupportedEdits.FollowsGroup(subject.Selected);

    internal void DrawOrigin(UIPanelBuilder builder, bool withCategory = false) {
        if (subject.Selected is not { } selected) return;
        var origin = InventoryPresentationState.ObjectOrigin(selected);
        var text = "<style=FieldLabel>" + ScenePatcherUi.Literal(origin.Label) + "</style> " + ScenePatcherUi.Literal(origin.Value);
        var listed = withCategory ? ListedCategory() : null;
        if (listed == null) { ScenePatcherUi.Line(builder, text, origin.Label, origin.Value, ScenePatcherUi.LineHeight); return; }
        ScenePatcherUi.Line(builder, text + "   <style=FieldLabel>Category</style> " + ScenePatcherUi.Literal(listed), "Category", listed + "\n" + CategoryTip, ScenePatcherUi.LineHeight);
    }

    string? ListedCategory() => OutlinerGrouping.ListedLine(subject.Inventory?.Entries, subject.Selected);
    const string CategoryTip = "The category and kind of this object's outliner row.";
    void DrawCategory(UIPanelBuilder builder) {
        var listed = ListedCategory();
        if (listed != null) ScenePatcherUi.Line(builder, "<style=FieldLabel>Category</style> " + ScenePatcherUi.Literal(listed), "Category", listed + "\n" + CategoryTip, ScenePatcherUi.LineHeight);
    }

    void DrawTeleportName(UIPanelBuilder builder) {
        if (subject.Selected is not { } selected) return;
        var identity = selected.Identity;
        if (teleportNameFor == null || !TargetIdentity.SameObject(teleportNameFor, identity)) { teleportNameFor = identity; teleportNameEntry = TeleportNameField.Value(selected); }
        var block = subject.Attachment != null && !subject.Attachment.Session.IsModObject(identity) ? TeleportNameField.OtherMod : requests.EditBlock();
        ScenePatcherUi.FieldLabel(builder, TeleportNameField.Label);
        builder.HStack(row => {
            if (block != null) ScenePatcherUi.Line(row, ScenePatcherUi.Literal(TeleportNameField.Value(selected)), TeleportNameField.Label, block, 30).FlexibleWidth();
            else {
                var input = row.AddInputField(teleportNameEntry ?? "", value => teleportNameEntry = value);
                var field = input.GetComponent<TMP_InputField>();
                ScenePatcherUi.FreeText(field);
                field.onValueChanged.AddListener(value => teleportNameEntry = value);
                input.Tooltip(TeleportNameField.Label, TeleportNameField.Tip);
                input.FlexibleWidth();
            }
            var set = ui.Button(row, TeleportNameField.SetLabel, () => {
                var entered = teleportNameEntry;
                var refusal = TeleportNameField.Refusal(entered);
                if (refusal != null) { feedback.Refuse(TeleportNamePlace, SetTeleportNameAction, refusal); return; }
                requests.Edit(TeleportNamePlace, SetTeleportNameAction, (session, inspection) => session.SetTeleportName(identity, entered, inspection));
            });
            ScenePatcherUi.FitButton(set, TeleportNameField.SetLabel);
            set.Inactive(block != null).Tooltip(TeleportNameField.SetLabel, EditReasons.Tooltip(TeleportNameField.SetTip, block));
        });
        if (TeleportNameField.Note(selected) is string note) ScenePatcherUi.PlainLabel(builder, note);
    }

    internal (string? PartOf, string? GroupPath) PartLine() {
        var selected = subject.Selected;
        if (selected == null) return (null, null);
        var groupPath = OutlinerGrouping.GroupPathOf(subject.Inventory?.Entries, selected);
        var partOf = groupPath != null || selected.SeparatePart && OutlinerGrouping.ShowsSeparateGroup(subject.Inventory?.Entries, selected) ? InventoryPresentationState.PartOf(selected, groupPath) : null;
        var crossing = partOf == null ? CrossingOfSelected() : null;
        if (crossing != null) { partOf = InventoryPresentationState.PartOf(selected, crossing.Label); groupPath = crossing.Path; }
        return (partOf, groupPath);
    }

    void DrawObject(UIPanelBuilder builder) {
        if (subject.Selected is not { } selected) return;
        DrawOrigin(builder);
        DrawCategory(builder);
        var (partOf, groupPath) = PartLine();
        if (partOf != null) {
            var partLine = ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(partOf));
            if (!String.IsNullOrEmpty(groupPath)) partLine.Tooltip("Group", groupPath);
            ScenePatcherUi.HRow(builder, row => ui.ActButton(row, SelectGroupAct()), spacer: true);
        }
        if (selected.InspectionOnly != null) { ScenePatcherUi.Section(builder, "Inspection only"); ScenePatcherUi.PlainLabel(builder, selected.InspectionOnly); }
        ScenePatcherUi.Section(builder, "Detected problems");
        if (subject.Inventory == null || subject.Inventory.IsStale || subject.DefinitionsStale) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, InventoryPresentationState.StaleProblems));
        if (selected.Problems.Count == 0) {
            var offersRepair = ReplacementMarkerIdState.OffersDuplicateRepair(selected.Identity.Structure, selected.DuplicateMarkerId);
            if (offersRepair) ScenePatcherUi.PlainLabel(builder, ReplacementMarkerIdState.NoDetectedProblems(true)); else ScenePatcherUi.Line(builder, ReplacementMarkerIdState.NoDetectedProblems(false), null, null);
        }
        var repaired = selected.Problems.Count != 0 ? markerIdPanel.RepairedMarkerId() : null;
        foreach (var problem in selected.ProblemDetails)
            builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, ReplacementMarkerIdState.ProblemText(problem, repaired, selected.MarkerLocation?.Segment)));
        if (selected.Problems.Count != 0) guidedPanel.DrawProblemTasks(builder);
        markerIdPanel.DrawDuplicateIdTasks(builder);
        if (selected.Information.Count != 0) { ScenePatcherUi.Section(builder, "Information"); foreach (var line in selected.Information) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line)); }
        if (selected.Notes.Count != 0) { ScenePatcherUi.Section(builder, "Inspection notes"); foreach (var note in selected.Notes) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(note)); }
        if (selected.InspectionOnly == null && SceneObjectRules.InFamilies(selected.Family)) {
            ScenePatcherUi.Section(builder, "Use in the game");
            ScenePatcherUi.PlainLabel(builder, ObjectUse.UseInGame(selected, selected.GroupPath != null ? InventoryPresentationState.GroupOf(subject.Inventory, selected) : null, subject.Inventory?.IsStale == true, OutlinerGrouping.StandsAlone(subject.Inventory?.Entries, selected),
                subject.Inventory == null ? null : OutlinerGrouping.ListedClass(subject.Inventory.Entries, selected).Category));
        }
        if (TeleportNameField.Shows(selected)) DrawTeleportName(builder);
        if (selected.Family == SpawnPoints.Family) {
            ScenePatcherUi.Section(builder, "Use in the game");
            foreach (var use in SpawnPoints.Uses(selected.Bindings, SpawnPointFamily.NativeSpawnCount(), SpawnPoints.Rank(selected, subject.Inventory?.Entries))) ScenePatcherUi.PlainLabel(builder, use);
        }
        if (selected.FamilyId == FamilyId.BridgeConstruction) {
            ScenePatcherUi.Section(builder, "Use in the game");
            ScenePatcherUi.PlainLabel(builder, "This controller uses its construction segments' state to show or hide the objects it lists, such as bridge steel and abutments.");
            ScenePatcherUi.PlainLabel(builder, "If you rebuild the track, set the construction segments again on the Connections tab.");
        }
        ScenePatcherUi.Section(builder, "State");
        if (HoldWarning is string warning) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, warning));
        ScenePatcherUi.Field(builder, "Enabled", EnabledText(selected)).Tooltip("Enabled", "Whether this object is active in the scene.");
        if (FollowsGroup) ScenePatcherUi.Field(builder, "Track group", ObjectOperations.TrackGroup(subject.Editable));
        ScenePatcherUi.FieldLabel(builder, "Supported edits");
        foreach (var line in SupportedEdits.Lines(InspectedEdits())) ScenePatcherUi.PlainLabel(builder, line);
        if (subject.IsRefusedEquipment)
            ui.ActionRow(builder, new[] { ScenePatcherUi.Slot("Why this equipment cannot be edited", "Open the guide's refusal reasons in your browser.", null, () => GuideLinks.Open(GuideLinks.EquipmentRefusal)) }, null);
        if (selected.Family == StarterPlacements.Family) DrawUsedBy(builder, selected);
        ScenePatcherUi.Section(builder, "Identity");
        ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.Target(selected.Identity, ReferenceReadout.Current(ReferenceStatus.Observed, subject.Inventory?.IsStale == true))));
        ScenePatcherUi.Field(builder, "Structure", selected.Identity.Structure ?? "None");
        if (selected.Identity.PadMarkerId != null)
            ScenePatcherUi.Field(builder, "Pad marker ID", ReferenceReadout.Id(ReferenceKind.Marker, selected.Identity.PadMarkerId, ReferenceReadout.Current(ReferenceStatus.Observed, subject.Inventory?.IsStale == true), captionNamesKind: true))
                .Tooltip("Pad marker ID", "The marker ID of this crossing's pad. Other crossbucks share this path, so the scene patch file names this crossbuck by its path and this ID.");
        if (selected.Identity.MarkerId != null)
            ScenePatcherUi.Field(builder, ObjectOperations.KeyMarkerIdField, ReferenceReadout.Id(ReferenceKind.Marker, selected.Identity.MarkerId, ReferenceReadout.Current(ReferenceStatus.Observed, subject.Inventory?.IsStale == true), captionNamesKind: true)).Tooltip(ObjectOperations.KeyMarkerIdField, ObjectOperations.KeyMarkerIdTooltip);
        if (selected.Identity.MapPosition != null)
            ScenePatcherUi.Field(builder, ObjectOperations.KeyPositionField, ObjectOperations.KeyPosition(selected.Identity.MapPosition)).Tooltip(ObjectOperations.KeyPositionField, ObjectOperations.KeyPositionTooltip);
        ui.DisclosureSection(builder, "Dependencies", dependenciesLong, () => dependenciesLong = !dependenciesLong);
        if (selected.Dependencies.Count == 0 && selected.DependencyReferences.Count == 0 && selected.HierarchyDependencies.Count == 0) ScenePatcherUi.Line(builder, "None observed", null, null);
        if (selected.MarkerIdNote != null) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(selected.MarkerIdNote));
        foreach (var reference in selected.DependencyReferences) ui.ReferenceField(builder, reference);
        foreach (var line in selected.Dependencies) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
        foreach (var line in HierarchyReference.Describe(selected.HierarchyDependencies, selected.Identity, !dependenciesLong, subject.Inventory?.IsStale == true)) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
        ui.DisclosureSection(builder, "Runtime state", runtimeLong, () => runtimeLong = !runtimeLong);
        if (selected.RuntimeState.Count == 0 && selected.RuntimeReferences.Count == 0) ScenePatcherUi.Line(builder, "None observed", null, null);
        foreach (var line in selected.RuntimeState) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
        foreach (var line in HierarchyReference.Describe(selected.RuntimeReferences, selected.Identity, !runtimeLong, subject.Inventory?.IsStale == true)) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
    }

    OutlinerGrouping.CrossingHolder? CrossingOfSelected() =>
        OutlinerGrouping.GroupPathOf(subject.Inventory?.Entries, subject.Selected) != null || SelectedSeparateFromGroup ? null : OutlinerGrouping.CrossingOf(subject.Inventory?.Entries, subject.Selected);
    bool SelectedSeparateFromGroup => subject.Selected?.SeparatePart == true && OutlinerGrouping.ShowsSeparateGroup(subject.Inventory?.Entries, subject.Selected);
    internal bool SelectedHasGroup => OutlinerGrouping.GroupPathOf(subject.Inventory?.Entries, subject.Selected) != null || SelectedSeparateFromGroup || CrossingOfSelected() != null;
    internal UiAct SelectGroupAct() {
        if (CrossingOfSelected() != null)
            return ScenePatcherUi.Slot("Select group", ObjectLabels.SelectGroupTip, null, () => {
                var crossing = CrossingOfSelected();
                if (crossing?.Row != null) InspectHolder(crossing.Row);
                else if (crossing != null) outlinerPanel.SelectCrossingNode(crossing.NodeKey, crossing.Node);
            });
        return ScenePatcherUi.Slot("Select group", ObjectLabels.SelectGroupTip,
            InventoryPresentationState.SelectableGroupOf(subject.Inventory, subject.Selected) == null ? "this part's group isn't in the inventory. " + WindowGuidance.ClickRefresh : null,
            () => InspectHolder(InventoryPresentationState.SelectableGroupOf(subject.Inventory, subject.Selected)));
    }

    void InspectHolder(SceneObservation? entry) {
        if (!InventoryPresentationState.CanSelect(subject.Inventory, entry)) return;
        crossingPanel.LeaveCircuitEditor(() => {
            world.CancelGizmo(); world.ClearSnap();
            if (subject.Inventory is { } inventory) subject.Selected = InventoryPresentationState.CurrentSelection(inventory, entry);
            world.ReadPlacement();
        });
    }

    internal static string EnabledText(SceneObservation selected) {
        var own = OwnActivity(selected);
        var switchedOff = selected.Handle is GameObject shown && GroupWorld.OffThroughProgression(shown);
        return own ? (switchedOff ? GameSwitchActivity.SwitchedOffByGame : selected.Active ? "Yes" : "Yes (a parent is inactive)") : "No";
    }
    internal static bool IsReader(string line) => line.StartsWith(StarterPlacements.ReaderPrefix, StringComparison.Ordinal);

    object? sharedOf; int sharedFrame = -100; Refusal? shared;
    Refusal? SharedTarget(SceneObservation selected) {
        if (ReferenceEquals(sharedOf, selected) && Time.frameCount < sharedFrame + 30) return shared;
        sharedOf = selected; sharedFrame = Time.frameCount;
        try {
            var count = subject.Capabilities?.Matching(selected.Identity).Count ?? 1;
            shared = count > 1 ? new Refusal(RefusalCode.SharedPath, PatchEngine.InspectedShared(selected.Identity, count).TrimEnd('.')) : null;
        } catch { shared = null; }
        return shared;
    }

    internal IReadOnlyList<SupportedEdits.Edit> InspectedEdits() {
        var selected = subject.Selected;
        if (selected == null) return Array.Empty<SupportedEdits.Edit>();
        var target = selected.Handle as GameObject;
        var editable = subject.Editable;
        var live = new SupportedEdits.Live {
            Present = selected.Handle is GameObject, Enabled = OwnActivity(selected), HoldsConstructionSegments = subject.HoldsConstructionSegments,
            StartersError = NativeSceneObjects.StartersError,
        };
        live.DuplicateReason = DuplicatePanel.RuleRefusal(selected);
        if (editable && target != null) live.SharedTarget = SharedTarget(selected);
        if (editable && target != null) {
            live.ActivitySwitched = selected.GroupPath != null || selected.FamilyId.IsSceneObjectGroup() ? GroupWorld.ActivityProblemRefusal(target) : subject.IsEquipment ? CrossingDeviceWorld.ActivityProblemRefusal(target) : null;
            live.DisableProblem = GroupWorld.DisableProblemRefusal(target);
        }
        if (target != null) {
            if (ObjectOperations.EditsCoverage(selected.Identity))
                live.WholeMoveReason = subject.CrossingCoverageScene?.MovesSetup == true ? null : new Refusal(RefusalCode.GameBuild);
            else if (selected.Identity.Structure == CrossingObjectScene.Structure)
                live.WholeMoveReason = subject.CrossingObjectScene?.MovesCrossing == true ? null : new Refusal(RefusalCode.GameBuild);
        }
        if (ObjectOperations.EditsCoverage(selected.Identity) && subject.Attachment != null) {
            ReadCrossingBell(selected.Identity, out var bellProblem);
            live.BellSoundReason = bellProblem;
        }
        if (markerIdPanel.SupportsReplacementId) {
            var reading = markerIdPanel.ReadSharers();
            live.MarkerIdReason = ReplacementMarkerIdState.MarkerIdUnavailableRefusal(selected.Family, true, reading.Underlying, reading.Sharers.Count, markerIdPanel.HasMarkerIdValue(selected.Identity));
        }
        return SupportedEdits.Of(selected, live);
    }

    internal string? EditUnavailable(string edit) => SupportedEdits.ReasonOf(InspectedEdits(), edit);

    internal void DrawPlacement(UIPanelBuilder builder) {
        if (subject.IsPad) {
            ScenePatcherUi.PlainLabel(builder, "The track binding places this pad. Use the Connections tab to move it along the track.");
            return;
        }
        if (subject.Selected is not { } selected) return;
        var edits = InspectedEdits();
        var moveBlock = SupportedEdits.ReasonOf(edits, SupportedEdits.Move);
        if (moveBlock != null) placementMode = SupportedEdits.NumericMode;
        if (selected.Family == StarterPlacements.Family) {
            var point = subject.InspectedTrackPoint();
            ScenePatcherUi.Field(builder, "Track point", point == null ? "None: " + (subject.FocusUnavailable() ?? StarterPlacements.NoTrackPoint) : String.Join(", ", point.Select(ShownNumber.Text)))
                .Tooltip("Track point", "Where the start setup places the front of this marker's car cut, in map coordinates. Focus goes here.");
        }
        var groupCenter = subject.InspectedGroupPiece(selected) != null;
        string Caption(int group) => group == 0 ? EnteredEditValues.PositionCaption(groupCenter) : EnteredEditValues.PlacementGroups[group];
        string ValueTip(int group) => group != 0 ? "Rotation in degrees" : groupCenter ? EnteredEditValues.GroupCenterTip : "Map coordinates";
        var refusal = SupportedEdits.WholeMoveRefusal(selected);
        if (refusal != null) {
            ScenePatcherUi.PlainLabel(builder, refusal);
            for (var group = 0; group < 2; group++) {
                builder.Spacer(6f);
                ui.ValueRow(builder, Caption(group), EnteredEditValues.PlacementUnits[group], EnteredEditValues.Axes, editFields.Placement, group * 3, moveBlock, null, column => true);
            }
            return;
        }
        var tips = new[] { "Enter a position in map coordinates and a rotation in degrees.", "Drag the native map editor's Move or Rotate gizmo in the world.",
            "Move the object once onto a chosen track or endpoint.", "Keep the object's placement relative to a chosen track or endpoint." };
        builder.AddSegmentedControlCompact(segments => {
            foreach (var i in SupportedEdits.PlacementModes(selected)) {
                var mode = i;
                var modeBlock = SupportedEdits.ModeBlock(edits, i, !subject.IsRefusedEquipment);
                segments.AddSegment(PlacementModes[i], placementMode == i, ui.Presentation.Action(() => { if (modeBlock == null) world.ChangePlacementMode(mode); }))
                    .Inactive(modeBlock != null).Tooltip(PlacementModes[i], SupportedEdits.ModeTip(i, tips[i], modeBlock, moveBlock ?? requests.EditBlock()));
            }
        }, true);
        var block = moveBlock ?? requests.EditBlock();
        if (placementMode == 0) {
            for (var group = 0; group < 2; group++) {
                if (group != 0) builder.Spacer(6f);
                ui.ValueRow(builder, Caption(group), EnteredEditValues.PlacementUnits[group], EnteredEditValues.Axes, editFields.Placement, group * 3, block, ValueTip(group), column => true);
            }
        } else if (placementMode == 1) {
            builder.AddSegmentedControlCompact(tools => {
                foreach (var tool in new[] { global::UI.Gizmos.TransformGizmoMode.Move, global::UI.Gizmos.TransformGizmoMode.Rotate }) {
                    var chosen = tool; var name = tool == global::UI.Gizmos.TransformGizmoMode.Move ? "Move" : "Rotate";
                    var toolBlock = ChoiceBlock;
                    tools.AddSegment(name, gizmoTool == tool, ui.Presentation.Action(() => {
                        if (world.Selection?.Pending != null || toolBlock != null) return;
                        gizmoTool = chosen; world.SetGizmoTool(chosen);
                    })).Inactive(toolBlock != null).Tooltip(name, EditReasons.Tooltip(tool == global::UI.Gizmos.TransformGizmoMode.Move ? "Drag the native map editor's Move gizmo in the world." : "Drag the native map editor's Rotate gizmo in the world.", toolBlock));
                }
            }, true);
            var live = new TMP_Text?[2];
            for (var group = 0; group < 2; group++) {
                if (group != 0) builder.Spacer(6f);
                live[group] = ui.ValueRow(builder, Caption(group), EnteredEditValues.PlacementUnits[group], EnteredEditValues.Axes, editFields.Placement, group * 3, "The current placement updates as you drag the gizmo.", null, column => true);
            }
            gizmoPlacement = live;
            ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + ScenePatcherUi.Literal(block ?? ChoiceBlock ?? (world.Gizmo?.Shown == true ? world.Gizmo.State : "The gizmo appears on the object in the world.")) + "</style>");
        } else if (placementMode == 2) {
            var offered = world.ChoosingSnap && world.Selection is { Pending: { } offer } snapping ? snapping.Find(offer.Candidate) : null;
            ScenePatcherUi.Field(builder, "Target", world.PreparedSnap != null ? ReferenceReadout.Selection(world.PreparedSnap.Identity, ReferenceStatus.Observed)
                : offered != null ? "Candidate: " + ReferenceReadout.Selection(offered.Choice.Identity, ReferenceStatus.Observed) : "None");
            ScenePatcherUi.Field(builder, "Position", world.PreparedSnap == null ? "None" : String.Join(", ", world.PreparedSnap.Placement.Position.Select(ShownNumber.Text)));
            ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + (world.PreparedSnap != null ? "Click Apply to move the object to this position."
                : offered != null ? "Click Confirm to select this candidate, then click Apply to move the object."
                : world.ChoosingSnap ? "Select a track or endpoint in the world."
                : "Click Track or Node and select it in the world. Click Confirm, then Apply.") + "</style>");
        } else {
            FollowingPlacement? following = null;
            if (block == null && world.FollowsTracks) try { following = subject.Attachment?.Session.FollowingOf(selected.Identity); } catch { }
            var picked = FollowTarget();
            if (following != null) {
                ScenePatcherUi.Field(builder, "Following", ScenePatcherUi.Breakable(ReferenceReadout.FollowAnchor(following.Anchor, world.FollowAnchorStatus(following.Anchor))));
                ScenePatcherUi.Field(builder, "Offset", String.Join(", ", following.Offset.Select(ShownNumber.Text)));
            }
            if (picked != null) ScenePatcherUi.Field(builder, "Picked", ScenePatcherUi.Breakable(ReferenceReadout.Selection(picked.Identity, ReferenceStatus.Observed)));
            if (following == null && picked == null) ScenePatcherUi.Field(builder, "Following", "Nothing");
            ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + (picked != null ? "Click Start to keep the object's placement relative to the selected track or endpoint."
                : following != null ? "Click Stop to end following, or click Track or Node to select a new follow anchor."
                : "Click Track or Node and select it in the world. Click Confirm, then Start.") + "</style>");
        }
    }

    ConfirmedSelection? ConfirmedForInspected => subject.Selected is { } selected && world.Selection?.ConfirmedFor(selected) == true ? world.Selection.Confirmed : null;
    ConfirmedSelection? FollowTarget() {
        var confirmed = world.Selection?.Confirmed;
        return confirmed != null && subject.Selected != null && confirmed.Identity.Kind != SelectionKind.SceneObject &&
            (confirmed.Source == null || confirmed.Source.Equals(SelectionIdentity.SceneObject(subject.Selected.Identity))) ? confirmed : null;
    }

    string? ReadCrossingBell(TargetIdentity identity, out Refusal? problem) {
        try {
            var sound = subject.Attachment?.Session.CrossingBell(identity);
            problem = sound == null ? new Refusal(RefusalCode.GameBuild) : null;
            return sound;
        } catch (Exception e) {
            var code = Refusal.CodeOf(e);
            problem = new Refusal(code != RefusalCode.None ? code : RefusalCode.State, PatcherLog.Reason(e, useBaseException: true));
            return null;
        }
    }

    internal void DrawCrossingBell(UIPanelBuilder builder) {
        ScenePatcherUi.Section(builder, BellSound);
        if (subject.Selected?.Identity is not { } identity) return;
        var block = requests.EditBlock();
        string? current = null;
        IReadOnlyList<CrossingBellOption> options = Array.Empty<CrossingBellOption>();
        if (subject.Attachment != null) {
            current = ReadCrossingBell(identity, out var problem);
            block = block ?? EditReasons.Short(problem);
            if (current != null) {
                try { options = subject.Attachment.Session.CrossingBellOptions(identity); }
                catch (Exception e) { block = block ?? EditReasons.Message(Refusal.CodeOf(e), PatcherLog.Reason(e, useBaseException: true)); }
            }
        }
        if (options.Count == 0) block = block ?? EditReasons.GameBuild;
        var names = options.ToLookup(option => option.Name, StringComparer.OrdinalIgnoreCase);
        var labels = options.Select(option => BellOptionLabel(option, names[option.Name].Count() > 1)).ToList();
        var currentIndex = options.ToList().FindIndex(option => option.Identifier == current);
        var recorded = current == CrossingBellChoice.Default ? subject.Attachment?.Session.RecordedCrossingBell(identity) : null;
        if (recorded != null && recorded != current) { currentIndex = labels.Count; labels.Add("Default (saved sound unavailable)"); }
        else if (currentIndex < 0) { currentIndex = labels.Count; labels.Add(current == CrossingBellChoice.None ? "None" : current == CrossingBellChoice.Default ? "Default" : current ?? "Unavailable"); }
        var picker = builder.AddDropdown(labels, currentIndex, index => {
            if (index >= options.Count || index == currentIndex) return;
            ui.Presentation.Action(() => requests.Edit(BellSound, SupportedEdits.BellSound,
                (session, inspection) => session.SetCrossingBell(identity, options[index].Identifier, inspection)))();
        }).Tooltip(BellSound, EditReasons.Tooltip(BellSoundTip, block));
        var dropdown = picker.GetComponent<TMP_Dropdown>();
        dropdown.interactable = block == null;
        dropdown.captionText.richText = dropdown.itemText.richText = false;
        dropdown.onValueChanged.AddListener(_ => dropdown.SetValueWithoutNotify(currentIndex));
    }

    static string BellOptionLabel(CrossingBellOption option, bool sharedName) =>
        sharedName && option.Identifier != CrossingBellChoice.None && option.Identifier != CrossingBellChoice.Default
            ? option.Name + " (" + option.Identifier + ")" : option.Name;

    internal string BindingUnavailable() => EditUnavailable(SupportedEdits.Binding) ?? ObjectOperations.NoTrackBinding;
    internal bool HoldsBinding => subject.Selected is { } selected && SupportedEdits.HoldsBinding(selected.Family);
    internal string? CoveragePickBlock => ChoiceBlock ?? requests.EditBlock() ?? (world.Selection == null ? "World selection is unavailable." : null);

    void DrawConnections(UIPanelBuilder builder) {
        if (subject.Selected is not { } selected) return;
        if (subject.IsStarter) { DrawStarterLocation(builder, selected); return; }
        if (subject.HoldsConstructionSegments) { DrawConstructionSegments(builder, selected); return; }
        if (ObjectOperations.EditsCoverage(selected.Identity)) { crossingPanel.Draw(builder); return; }
        var pad = selected.Identity.Structure == CrossingPadScene.Structure;
        var marker = pad || selected.Identity.Structure == TrackMarkerScene.Structure || selected.Identity.Structure == MilepostScene.Structure;
        var block = marker ? requests.EditBlock() : BindingUnavailable();
        if (HoldsBinding) {
            ScenePatcherUi.Section(builder, "Replacement targets");
            ReplacementRow(builder);
            ScenePatcherUi.Section(builder, pad ? "Crossing pad binding" : "Track binding");
            var locationTip = pad
                ? "Click Set to rebuild the visible pad at the entered track location. The scene object's position stays the same. Enter a or b in End. Enter the distance from that end in meters. The patcher saves the distance from end a. You can also drag the gizmo to move the pad along the segment."
                : "The marker's registered track location. Enter a or b in End. Changing the binding leaves the object in place.";
            ui.ValueRow(builder, "Track location", "m", TrackLocationColumns, editFields.Binding, 0, block,
                locationTip, column => column == 2, pad ? SegmentLengthLabel : null);
            if (pad) padBinding.SetPadEndNote(ScenePatcherUi.Line(builder, "<style=Footnote>" + ScenePatcherUi.Literal(padBinding.PadEndNoteNow()) + "</style>", null, null).GetComponentInChildren<TMP_Text>(true));
            if (pad && padBinding.Shown) ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + ScenePatcherUi.Literal(PadBindingWindow.PadGizmoState(false)) + "</style>");
            ui.DrawBindingProposal(builder, editFields.Binding, block);
            ui.CurrentMarkerBinding(builder, pad ? "Track binding" : null);
        }
        if (pad) DrawPadLength(builder);
        if (marker) markerIdPanel.Draw(builder);
        var others = selected.Bindings.Where(line => !line.StartsWith("Marker", StringComparison.Ordinal) && !IsReader(line));
        ui.ObservedBindings(builder, selected.ConnectionReferences, others, showNoneIfEmpty: true,
            beforeReferences: !HoldsBinding && selected.MarkerId != null ? (Action)(() => ui.CurrentMarkerBinding(builder, "Track binding")) : null,
            interactive: selected.Interactive);
    }

    void DrawPadLength(UIPanelBuilder builder) {
        if (subject.Selected?.Identity is not { } identity) return;
        var block = requests.EditBlock() ?? EditUnavailable(SupportedEdits.PadLength);
        var canClear = false;
        if (block == null) try { canClear = subject.Attachment?.Session.HasPadLength(identity) == true; } catch { }
        ui.ValueRow(builder, PadLengthPlace, "m", LengthColumn, editFields.PadLength, 0, block,
            "The total length of the pad along the track. Changing it rebuilds the pad at its track location.", _ => true, fieldWidth: 88, valueActions: new[] {
                ScenePatcherUi.Slot("Set length", "Rebuild the pad with this length.", block, () => SetPadLength(identity)),
                ScenePatcherUi.Slot("Clear length", "Restore the pad's length without this mod's setting.",
                    block ?? (canClear ? null : "This mod doesn't set a length for this pad."),
                    () => requests.Edit(PadLengthPlace, "Clear pad length", (session, inspection) => session.SetPadLength(identity, null, inspection), submitted: editFields.PadLength)) });
    }

    void SetPadLength(TargetIdentity identity) {
        if (!EnteredEditValues.Entered(editFields.PadLength[0], subject.Selected?.PadLength ?? Double.NaN, out var length)) {
            feedback.Refuse(PadLengthPlace, "Set pad length", CrossingPadScene.InvalidLength);
            return;
        }
        requests.Edit(PadLengthPlace, "Set pad length", (session, inspection) => session.SetPadLength(identity, length, inspection), submitted: editFields.PadLength);
    }

    internal UiAct[] ReplacementActs() {
        if (subject.Selected is not { } selected) return Array.Empty<UiAct>();
        if (subject.IsStarter) {
            var busy = requests.EditBlock() ?? (world.Selection == null ? "World selection is unavailable." : ChoiceBlock);
            return new[] { ScenePatcherUi.Slot("Segment", "Click the track where the front of the car cut belongs and confirm the segment. The fields take the segment and the distance of the click from end a.", busy, () => world.BeginSelection(SelectionKind.TrackSegment, selected), "Place on a segment") };
        }
        if (subject.HoldsConstructionSegments) {
            var busy = requests.EditBlock() ?? (world.Selection == null ? "World selection is unavailable." : ChoiceBlock);
            return new[] { ScenePatcherUi.Slot("Segment", "Select a track segment in the world and click Confirm. Click Picked to add it to the construction segments that control which bridge parts the game shows.", busy, () => world.BeginSelection(SelectionKind.TrackSegment, selected, trackPurpose: TrackPickPurpose.ConstructionBinding), "Replacement segment") };
        }
        var marker = selected.Identity.Structure == CrossingPadScene.Structure || selected.Identity.Structure == TrackMarkerScene.Structure || selected.Identity.Structure == MilepostScene.Structure;
        var reason = selected.FamilyId == FamilyId.StarterPlacement ? "Set this marker's track location with Set track location."
            : !marker ? (HoldsBinding ? BindingUnavailable() : "This object doesn't take a track binding. Replacement targets are only for crossing pads, track markers, and mileposts.") : world.Selection == null ? "World selection is unavailable." : ChoiceBlock;
        var pad = selected.Identity.Structure == CrossingPadScene.Structure;
        return new[] {
            pad ? default(UiAct) : ScenePatcherUi.Slot("Object", "Select a replacement object in the world and click Confirm.", reason, () => world.BeginSelection(SelectionKind.SceneObject, selected), "Replacement object"),
            ScenePatcherUi.Slot("Segment", "Select a track segment in the world and click Confirm.", reason, () => world.BeginSelection(SelectionKind.TrackSegment, selected, trackPurpose: marker ? TrackPickPurpose.MarkerBinding : TrackPickPurpose.Other), "Replacement segment"),
            ScenePatcherUi.Slot("Node", "Select a track node in the world and click Confirm.", reason, () => world.BeginSelection(SelectionKind.TrackNode, selected), "Replacement node")
        }.Where(act => act.Label != null).ToArray();
    }

    void ReplacementRow(UIPanelBuilder builder) => ui.ActionRow(builder, ReplacementActs(), null);

    void DrawConstructionSegments(UIPanelBuilder builder, SceneObservation selected) {
        var block = requests.EditBlock();
        ScenePatcherUi.Section(builder, "Replacement targets");
        ReplacementRow(builder);
        ScenePatcherUi.Section(builder, "Construction segments");
        ScenePatcherUi.PlainLabel(builder, ConstructionSegmentEditing.ConstructionSegmentsEffect);
        ui.ValueRow(builder, "Segments", null, IdsColumn, editFields.Segments, 0, block,
            "The game uses these segments' construction state to show or hide bridge parts. Enter segment IDs separated by commas and click Set. The bridge stays in place.", column => false);
        ui.ObservedBindings(builder, selected.ConnectionReferences, selected.Bindings.Where(line => !IsReader(line)), showNoneIfEmpty: true,
            interactive: selected.Interactive);
    }

    void ApplySegments() {
        if (subject.Selected?.Identity is not { } identity) return;
        var ids = ConstructionSegmentEditing.SegmentIds(editFields.Segments[0]);
        if (ids.Count == 0) { feedback.Refuse(PatcherBehaviour.SegmentsPlace, "Construction segments", "the segment ID list is empty. Enter at least one segment ID."); return; }
        requests.Edit(PatcherBehaviour.SegmentsPlace, "Construction segments", (current, inspection) => current.SetConstructionSegments(identity, ids, inspection), true, submitted: editFields.Segments);
    }

    static bool Holds(Func<bool?> has) { try { return has() == true; } catch { return false; } }

    void EditTarget(TargetIdentity? identity, string place, string action, Func<TargetIdentity, SessionEdit> change, bool consumes = false, bool guarded = true) {
        if (identity != null) requests.Edit(place, action, change(identity), consumes, guarded);
    }

    void DrawStarterLocation(UIPanelBuilder builder, SceneObservation selected) {
        var block = requests.EditBlock();
        ScenePatcherUi.Section(builder, "Place on the track");
        ReplacementRow(builder);
        ScenePatcherUi.Section(builder, "Track location");
        ui.ValueRow(builder, "Track location", "m", TrackLocationColumns, editFields.Binding, 0, block,
            "The front of the car cut starts at this track location. The cut extends toward the end you enter (a or b). When you click Set, the patcher uses the game's placement rule to check this cut with the setup's other cuts.", column => column == 2);
        ui.DrawBindingProposal(builder, editFields.Binding, block);
        ui.CurrentMarkerBinding(builder, "Current track location");
        foreach (var reference in selected.ConnectionReferences) ui.ReferenceField(builder, reference);
        markerIdPanel.Draw(builder);
        ScenePatcherUi.Section(builder, "Starting cars");
        var wreckBlock = EditUnavailable(SupportedEdits.Wreck) ?? block;
        var identity = selected.Identity;
        var wreckRow = builder.HStack(row => {
            row.AddToggle(() => subject.InspectedWreck() == true, value => requests.Edit(PatcherBehaviour.WreckPlace, StarterPlacements.WreckAction(value), (current, inspection) => current.SetStarterWreck(identity, value, inspection)), wreckBlock == null);
            row.AddLabel("Start derailed");
        }).Height(ScenePatcherUi.RowHeight);
        if (wreckBlock != null) foreach (var text in wreckRow.GetComponentsInChildren<TMP_Text>(true)) text.alpha = InactiveStyle.Alpha;
        wreckRow.Tooltip("Start derailed", EditReasons.Tooltip("Start this car cut derailed. To remove the mod's value, choose the setting the car cut has without this mod.", wreckBlock));
        DrawUsedBy(builder, selected);
    }

    static void DrawUsedBy(UIPanelBuilder builder, SceneObservation selected) {
        ScenePatcherUi.Section(builder, "Used by");
        var readers = selected.Bindings.Where(IsReader).ToArray();
        if (readers.Length == 0) ScenePatcherUi.Line(builder, "No active setup", null, null);
        foreach (var line in readers) ScenePatcherUi.PlainLabel(builder, line.Substring("Read by ".Length));
    }

    void DrawChanges(UIPanelBuilder builder) {
        if (subject.Selected is not { } selected) return;
        ScenePatcherUi.Section(builder, "This mod");
        var changed = IsChanged(selected);
        var shownFailure = FailureOf(selected);
        ScenePatcherUi.FieldMarkup(builder, "Object", ChangesBadge(changed, shownFailure)).Tooltip("Object state", ChangesStateTip);
        if (subject.Attachment != null) {
            IReadOnlyList<string>? lines = null;
            try { lines = InventoryPresentationState.ChangeLines(subject.Attachment.Session, subject.Inventory?.Entries, selected, subject.InspectedGroupPiece(selected) != null); } catch { }
            if (lines != null) foreach (var line in lines) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
        }
        if (!HasTerrain) return;
        ScenePatcherUi.Section(builder, "Terrain");
        var text = TerrainLine(selected, out var failed);
        if (failed) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, text)); else ScenePatcherUi.PlainLabel(builder, text);
    }

    internal string TerrainLine(SceneObservation selected, out bool failed) {
        string? problem = null;
        var output = subject.Attachment == null || !subject.Editable ? DependentOutput.None : subject.Attachment.Session.InspectedOutput(selected, out problem);
        failed = problem != null;
        var own = TerrainOutput.Line(problem, output.Error, output.Settled, PatcherBehaviour.JoinItems(output.Completed), PatcherBehaviour.JoinItems(output.Outstanding), output.Completed.Count != 0);
        if (problem != null || output.Error != null || output.Completed.Count != 0 || output.Outstanding.Count != 0 || selected.GroupPath == null) return own;
        var group = InventoryPresentationState.GroupOf(subject.Inventory, selected);
        if (group == null || subject.Attachment == null) return own;
        var held = subject.Attachment.Session.InspectedOutput(group, out var groupProblem, group: true);
        if (groupProblem != null || (held.Error == null && held.Completed.Count == 0 && held.Outstanding.Count == 0)) return own;
        var text = TerrainOutput.Line(null, held.Error, held.Settled, PatcherBehaviour.JoinItems(held.Completed), PatcherBehaviour.JoinItems(held.Outstanding), held.Completed.Count != 0);
        return TerrainOutput.GroupLine(ReferenceReadout.Target(group.Identity, ReferenceReadout.Current(ReferenceStatus.Observed, subject.Inventory?.IsStale == true)),
            text, held.Error != null, OutlinerGrouping.DissolvedGroupOf(subject.Inventory?.Entries, selected) != null);
    }

    internal bool HasTerrain => subject.Selected != null && (subject.Selected.Identity.Structure == LocationSigns.Structure || subject.Selected.GroundMask != null);

    internal void ShowLiveGizmoDrag() {
        var dragging = world.Gizmo?.Active == true;
        if (gizmoDragMessage != null && gizmoDragMessage.activeSelf != dragging) gizmoDragMessage.SetActive(dragging);
        var padDragging = padBinding.Dragging;
        if (padDragMessage != null && padDragMessage.activeSelf != padDragging) padDragMessage.SetActive(padDragging);
    }

    internal void ShowLivePlacement() {
        if (gizmoPlacement == null || subject.Selected == null || placementMode != SupportedEdits.GizmoMode) return;
        string[]? values = null;
        try {
            if (world.Gizmo != null && world.Gizmo.TryPlacement(out var map, out var rotation)) {
                var angles = rotation.eulerAngles;
                values = new[] { map.x, map.y, map.z, angles.x, angles.y, angles.z }.Select(v => ShownNumber.Text(v)).ToArray();
            } else if (subject.Selected.Position.Count == 3 && subject.Selected.Rotation.Count == 4) values = subject.CurrentPlacement();
        } catch { }
        if (values == null) return;
        for (var i = 0; i < gizmoPlacement.Length && i < 2; i++) {
            var text = EnteredEditValues.RunningLine(EnteredEditValues.Axes, values.Skip(i * 3).Take(3).ToArray(), EnteredEditValues.PlacementUnits[i]);
            if (gizmoPlacement[i] is { } live && live.text != text) live.text = text;
        }
    }

    void SegmentLengthLabel(UIPanelBuilder row) {
        var label = row.AddLabel("<style=FieldLabel>" + ScenePatcherUi.Literal(padBinding.SegmentLengthNow() ?? "") + "</style>", text => text.verticalAlignment = VerticalAlignmentOptions.Bottom);
        label.Tooltip("Segment length", PadBindingWindow.SegmentLengthTip);
        padBinding.SetSegmentLengthText(label.GetComponentInChildren<TMP_Text>(true));
        ui.AddTyped(padBinding.ShowSegmentLength);
    }

    void DrawFooter(UIPanelBuilder builder) {
        DrawMessages(builder, filePanel.Locked ? ScenePatcherUi.FilePanelMessageHeight : ScenePatcherUi.InspectorMessageHeight);
        ui.ActionRow(builder, guidedPanel.Enabled && !filePanel.Locked && !duplicatePanel.Open && world.Selection?.Pending == null ? guidedPanel.Acts() : FooterActs(), requests.WindowLockReason);
    }

    internal LayoutElement DrawMessages(UIPanelBuilder builder, float messageHeight) {
        builder.AddHRule();
        var pending = world.Selection?.Pending;
        string? source = null, state = "";
        if (pending == null) candidateDetails = false;
        var session = subject.Attachment?.Session;
        var version = session?.FileVersionSnapshot;
        var confirmation = world.Selection?.Confirmed;
        var confirmedForInspected = subject.Selected != null && confirmation?.Source != null && confirmation.Source.Equals(SelectionIdentity.SceneObject(subject.Selected.Identity));
        var primary = feedback.Primary(version, requests.WorkingPlace != null, pending != null, confirmedForInspected);
        if (primary == EditFeedback.PrimaryMessage.Working) { source = requests.WorkingPlace; state = "In progress..."; }
        else if (primary == EditFeedback.PrimaryMessage.WorldChoice && pending != null && world.Selection is { } selection) {
            var candidate = selection.Find(pending.Candidate);
            source = "World choice";
            var purpose = crossingPanel.Choosing.HasValue ? pending.Purpose
                : world.ChoosingSnap ? "Choose the snap target"
                : pending.Kind == SelectionKind.SceneObject ? "Choose an object"
                : pending.Kind == SelectionKind.TrackSegment ? "Choose a track"
                : "Choose an endpoint";
            var intro = pending.ListOpen
                ? ScenePatcherUi.Tint(ScenePatcherUi.Blue, pending.OfferCountText + " ") + ScenePatcherUi.Literal(pending.OfferListInstruction)
                : ScenePatcherUi.Literal(purpose + " in the world.");
            var paused = pending.InspectOnly ? "" : ScenePatcherUi.Literal(" Map Editor selection is paused. Click Cancel to resume it.");
            var problem = pending.Problem == null || pending.Problem == PendingSelection.SeveralOffers ? ""
                : " " + ScenePatcherUi.ToneMarkup(pending.Problem, pending.ProblemTone);
            var blocker = world.WorldInputProblem == null ? "" : " " + ScenePatcherUi.Tint(ScenePatcherUi.Red, world.WorldInputProblem);
            var selectionError = world.SelectionProblem == null ? "" : " " + SelectionProblemMarkup;
            var candidateLine = "";
            if (candidate != null) {
                var noun = pending.Kind == SelectionKind.SceneObject ? "Object" : "Candidate";
                var choice = SelectionOffers.ChoiceLine(noun, pending.Number(candidate.Choice), pending.Offers.Count, candidate.Choice.Identity);
                var action = world.ChoosingSnap
                    ? (guidedPanel.Enabled ? " Click Confirm to choose this target, then click Next to review the snap." : " Click Confirm to choose this target. Click Apply to move the object.")
                    : pending.InspectOnly ? " Click Confirm to inspect this object." : " Click Confirm to select this target.";
                candidateLine = "\n" + ScenePatcherUi.Tint(ScenePatcherUi.Blue, ScenePatcherUi.Breakable(choice)) + ScenePatcherUi.Literal(action);
            }
            var details = "";
            if (candidate != null && candidateDetails) {
                if (candidate.Observation != null)
                    details += "\n" + ScenePatcherUi.Literal(ObjectLabels.ShownFamily(candidate.Observation, OutlinerGrouping.StandsAlone(subject.Inventory?.Entries, candidate.Observation)) + (candidate.Observation.Active ? "" : " (inactive)"));
                if (!String.IsNullOrEmpty(candidate.Details))
                    details += "\n" + ScenePatcherUi.Literal(candidate.Details);
            }
            state = intro + paused + problem + blocker + selectionError + candidateLine + details;
        } else if (guidedPanel.Enabled && !String.IsNullOrEmpty(guidedPanel.Recovery)) { source = "Guided task"; state = ScenePatcherUi.Literal(guidedPanel.Recovery); }
        else if (primary == EditFeedback.PrimaryMessage.BackupDiagnosis) { source = ScenePatchFileRecoveryPanel.RecoveryPlace; state = ScenePatcherUi.Literal(EditFeedback.BackupNotice(version)); }
        else if (world.SelectionProblem != null) { source = world.SelectionProblem?.Text == WorldMarkingDiagnostics.DrawFailed ? null : "World choice"; state = SelectionProblemMarkup; }
        else if (primary == EditFeedback.PrimaryMessage.Reported) { state = null; }
        else if (primary == EditFeedback.PrimaryMessage.ConfirmedChoice && confirmation != null) { source = "World choice"; state = ScenePatcherUi.Tint(ScenePatcherUi.Green, "Confirmed choice: " + ReferenceReadout.Selection(confirmation.Identity, ReferenceStatus.Observed)); }
        else if (!guidedPanel.Enabled && subject.Selected != null && requests.FooterEditBlock() is string block) { source = "Editing"; state = ScenePatcherUi.Tint(ScenePatcherUi.Amber, EditReasons.EditingLine(block)); }
        else if (feedback.Recovery?.Kind != FailureKind.IncompleteCleanup && feedback.Recovery?.Kind != FailureKind.Blocked && CleanupState() is string cleanup) { source = "Editing"; state = ScenePatcherUi.Tint(ScenePatcherUi.Amber, cleanup); }
        else if (!guidedPanel.Enabled && HoldWarning is string warning) { source = PatcherBehaviour.ActivityPlace; state = ScenePatcherUi.Tint(ScenePatcherUi.Amber, warning); }

        var messages = feedback.Messages;
        var messageArea = ui.Presentation.Scroll(builder, messageHeight, lines => {
            gizmoDragMessage = ScenePatcherUi.MessageSlot(lines, PatcherBehaviour.GizmoPlace, ScenePatcherUi.Literal(GizmoController.DraggingState), false).gameObject;
            padDragMessage = ScenePatcherUi.MessageSlot(lines, PatcherBehaviour.BindingPlace, ScenePatcherUi.Literal(PadBindingWindow.PadGizmoDragging), false).gameObject;
            ShowLiveGizmoDrag();
            var firstReport = 0;
            if (state is { Length: > 0 }) ScenePatcherUi.MessageSlot(lines, source, state, false);
            else if (messages.Count != 0) { ReportSlot(0); firstReport = 1; }
            if (world.PreparedSnap != null && guidedPanel.Enabled && guidedPanel.Step == GuidedTaskStep.Values)
                ScenePatcherUi.MessageSlot(lines, GuidedTaskPanel.GuidedPlace, "Click Next to review the snap.", false);
            for (var i = firstReport; i < messages.Count; i++) ReportSlot(i);
            if ((primary == EditFeedback.PrimaryMessage.ConfirmedChoice || primary == EditFeedback.PrimaryMessage.Reported) && EditFeedback.HasBackupNotice(version))
                ScenePatcherUi.MessageSlot(lines, ScenePatchFileRecoveryPanel.RecoveryPlace, ScenePatcherUi.Literal(EditFeedback.BackupNotice(version)), true);

            void ReportSlot(int i) {
                var message = messages[i]; var older = i > 0;
                var tone = ScenePatcherUi.ToneColor(message.Tone);
                var text = EditFeedback.WithoutSource(message.Source, message.Text);
                ScenePatcherUi.MessageSlot(lines, message.Source, ScenePatcherUi.PathBreaks(tone == null ? ScenePatcherUi.Literal(text) : ScenePatcherUi.Tint(tone + (older ? "80" : ""), text)), older);
            }
        }, false);
        var messageScroll = messageArea.GetComponent<ScrollRect>();
        ScenePatcherUi.ReserveScrollbarWidth(messageScroll);
        ScenePatcherUi.EnsureViewportMask(messageScroll.viewport);
        var area = messageArea.GetComponent<LayoutElement>();
        area.preferredHeight = messageHeight; area.flexibleHeight = 0;
        var fit = messageArea.gameObject.AddComponent<MessageAreaFit>();
        fit.Set(messageScroll, area, messageHeight, messageHeight * ScenePatcherUi.MessageAreaMaximumScale);
        return area;
    }

    internal UiAct[] FooterActs() {
        if (world.Selection is { Pending: { } pending } selection) {
            var candidate = selection.Find(pending.Candidate);
            var none = candidate == null ? "Click a marking or track in the world first." : null;
            return new[] {
                ScenePatcherUi.Slot("Confirm", "Confirm the current candidate. This leaves the scene unchanged.", none, world.ConfirmSelection),
                ScenePatcherUi.Slot("Cancel", "Cancel the world choice.", null, world.CancelSelection),
                ScenePatcherUi.Slot("Focus", "Move the camera to the candidate.", none, () => {
                    try { if (candidate != null) PatcherBehaviour.JumpTo(candidate.Position); }
                    catch (Exception e) { world.SelectionProblem = ("Camera focus unavailable: " + PatcherLog.Reason(e, useBaseException: true), StatusTone.Bad); }
                }),
                ScenePatcherUi.Slot("Details", "Show or hide details about the current candidate in the message area.", EditReasons.CandidateDetailsReason(pending.Offers.Count), () => candidateDetails = !candidateDetails, "Candidate details")
            };
        }
        if (world.Gizmo?.Active == true) return new[] { ScenePatcherUi.Slot("Cancel", "Cancel the drag and restore the placement.", null, () => world.Gizmo?.Cancel(), "Cancel gizmo drag") };
        return new[] { RemoveModificationAct(), RecheckAct(), GuideAct() };
    }

    string? ModificationBlock() => filePanel.Locked ? filePanel.LockReason : subject.Selected == null ? "Inspect an object first." : subject.IsStarter ? requests.StarterBlock() : requests.ObjectEditBlock();

    UiAct RemoveModificationAct() {
        const string UnderlyingTip = "Remove this mod's modification. The object returns to its underlying state.";
        if (subject.Selected is not { } inspected) return ScenePatcherUi.Slot(RemoveModification, UnderlyingTip, ModificationBlock(), () => { });
        var identity = inspected.Identity;
        var targets = InventoryPresentationState.ChangeTargets(subject.Inventory?.Entries, inspected);
        var unchanged = ModificationBlock() ?? (IsChanged(inspected) ? null : "This mod does not change this object.") ?? subject.SeveralModificationsText;
        var modObject = false;
        try { modObject = subject.Attachment != null && subject.Attachment.Session.IsModObject(identity); } catch { }
        var removeTip = modObject ? DuplicateState.RemoveTip : identity.Structure != CrossingCoverageScene.Structure ? UnderlyingTip
            : "Remove this mod's modification. Each circuit returns to the coverage it would have without this modification. This mod's detection additions are deleted.";
        if (targets.Count > 1) return ScenePatcherUi.Slot(RemoveModification, removeTip, unchanged, () => RemoveWithDissolvedGroup(inspected, targets));
        return ScenePatcherUi.Slot(RemoveModification, removeTip, unchanged,
            () => crossingPanel.ConfirmDiscard(() => cleanupPanel.RemoveWithCleanup(identity, PatcherBehaviour.ModificationPlace, () => ReferenceEquals(inspected, subject.Selected),
                (choice, validateReview) => requests.Edit(PatcherBehaviour.ModificationPlace, "Removal", (current, inspection) => {
                    validateReview?.Invoke();
                    var removed = EmptyFileCleanupPanel.RemoveModification(current, identity, inspection, choice);
                    if (removed?.Applied == true) crossingPanel.CloseForm();
                    return removed;
                }))));
    }

    void RemoveWithDissolvedGroup(SceneObservation inspected, IReadOnlyList<TargetIdentity> targets) {
        var session = subject.Attachment?.Session;
        var own = false; var group = false;
        try { own = session != null && session.IsChanged(targets[0]); group = session != null && session.IsChanged(targets[1]); } catch { }
        var result = InventoryPresentationState.RemovalResult(own, group, targets[1]);
        crossingPanel.ConfirmDiscard(() => cleanupPanel.RemoveWithCleanup(targets, PatcherBehaviour.ModificationPlace, () => ReferenceEquals(inspected, subject.Selected),
            (choice, validateReview) => requests.Edit(PatcherBehaviour.ModificationPlace, "Removal", (current, inspection) => {
                validateReview?.Invoke();
                var removed = current.RemoveTogether(targets, inspection, choice);
                if (removed?.Applied == true) crossingPanel.CloseForm();
                return removed;
            }, result: result)));
    }

    internal UiAct RecheckAct() {
        var identity = subject.Selected?.Identity;
        var block = identity != null && subject.Attachment?.Session?.CleanupNeedsReload(identity) == true
            ? ModObjects.UnfinishedRemoval + " " + WindowGuidance.ReloadMapEditor : ModificationBlock();
        return ScenePatcherUi.Slot("Recheck", "Compare the object with the scene patch file after a failed edit. Apply the file's settings wherever they differ.", block, () => {
            if (identity == null) return;
            requests.Inspect();
            EditTarget(identity, PatcherBehaviour.ModificationPlace, "Recheck", target => (current, inspection) => current.Recheck(target, inspection), guarded: false);
        });
    }

    string? CleanupState() {
        var session = subject.Attachment?.Session;
        if (session == null || subject.Selected == null || !session.CleanupUnverified(subject.Selected.Identity)) return null;
        var left = session.RemainingState(subject.Selected.Identity);
        var guidance = session.CleanupNeedsReload(subject.Selected.Identity) ? WindowGuidance.ReloadMapEditor : WindowGuidance.Recheck;
        return "Cleanup after a failed edit is incomplete. " + (left.Count == 0 ? "" : "What remains: " + String.Join("; ", left) + ". ") + guidance;
    }

    internal UiAct GuideAct() {
        var recovery = feedback.Recovery;
        return ScenePatcherUi.Slot("Guide", "Open the guide for the failed action.",
            recovery == null ? "No failed action to show here." : null, () => { if (feedback.Recovery != null) GuideLinks.Open(GuideLinks.FailedAction); }, "Guide for the failed action");
    }

    internal UiAct[] TabActs(string id) {
        var selected = subject.Selected;
        var block = selected == null ? "Inspect an object first." : requests.EditBlock();
        var identity = selected?.Identity;
        switch (id) {
            case ScenePatcherUi.PlacementTab:
                if (subject.IsPad) return Array.Empty<UiAct>();
                block = (selected == null ? null : EditUnavailable(SupportedEdits.Move)) ?? block;
                if (selected != null && SupportedEdits.PlacementModes(selected).Count == 0) return Array.Empty<UiAct>();
                if (placementMode == 0) {
                    var placementBlock = block;
                    return new[] {
                        ScenePatcherUi.Typed(ScenePatcherUi.Slot("Apply", "Apply the entered position and rotation. Placement does not change a track binding.", null, ApplyPlacement),
                            () => EnteredEditValues.NumericActionReasons(placementBlock, placementBlock == null ? EnteredEditValues.FieldReason(null, editFields.Placement, subject.CurrentPlacement(), EnteredEditValues.SamePlacement) : null).Apply),
                        ScenePatcherUi.Slot("Read", "Fill the fields with the object's current placement.", EnteredEditValues.NumericActionReasons(placementBlock, null).Read, world.ReadNumericPlacement), default(UiAct), default(UiAct) };
                }
                if (placementMode == 1) return Array.Empty<UiAct>();
                if (placementMode == 2) {
                    var unavailable = block ?? (world.Snap == null ? "Snapping is unavailable." : null);
                    var unprepared = unavailable ?? (world.PreparedSnap == null ? "Choose a track or endpoint and confirm it first." : null);
                    return new[] {
                        ScenePatcherUi.Slot("Track", "Choose the track to snap to.", unavailable, () => world.BeginSnap(SelectionKind.TrackSegment)),
                        ScenePatcherUi.Slot("Node", "Choose the endpoint to snap to.", unavailable, () => world.BeginSnap(SelectionKind.TrackNode)),
                        ScenePatcherUi.Slot("Apply", "Move the object once to the snap position. Rotation and binding stay.", unprepared, () => {
                            if (world.Snap is not { } snap || world.PreparedSnap is not { } request) return;
                            requests.Edit(PatcherBehaviour.SnapPlace, "Physical snap", (session, inspection) => snap.Apply(request), true, kind: RequestKind.Snap);
                        }),
                        ScenePatcherUi.Slot(DiscardPrepared, "Discard the prepared snap. The object stays where it is.", unprepared, world.DiscardSnap, "Discard prepared snap") };
                } else {
                    var unavailable = block ?? (!world.FollowsTracks ? "Follow is unavailable in this game build." : null);
                    var picked = FollowTarget();
                    FollowingPlacement? following = null;
                    if (unavailable == null && identity != null) try { following = subject.Attachment?.Session.FollowingOf(identity); } catch { }
                    return new[] {
                        ScenePatcherUi.Slot("Track", "Choose the track to follow.", unavailable, () => world.BeginSelection(SelectionKind.TrackSegment, selected, trackPurpose: TrackPickPurpose.Follow)),
                        ScenePatcherUi.Slot("Node", "Choose the endpoint to follow.", unavailable, () => world.BeginSelection(SelectionKind.TrackNode, selected)),
                        ScenePatcherUi.Slot("Start", "Keep the current placement relative to the selected track or endpoint.", unavailable ?? (picked == null ? "Choose a track or endpoint and confirm it first." : null), () => {
                            if (picked == null || selected == null) return;
                            var maps = picked.MapIds.ToArray();
                            EditTarget(identity, PatcherBehaviour.FollowPlace, "Follow", target => (current, inspection) => {
                                if (subject.Capabilities is not { } capabilities || !maps.SequenceEqual(capabilities.MapIds)) throw new InvalidOperationException("The map context changed after the track was selected. Select the track again.");
                                var anchor = picked.Identity.Kind == SelectionKind.TrackNode ? FollowAnchor.Endpoint(picked.Identity.Identifier ?? "")
                                    : FollowAnchor.At(world.NearestTrack(picked.Identity.Identifier ?? "", ((GameObject)selected.Handle).transform.position));
                                return current.Follow(target, anchor, inspection);
                            }, consumes: true);
                        }, "Start following"),
                        picked != null ? ScenePatcherUi.Slot("Cancel", "Cancel the confirmed track or endpoint.", null, () => { world.Selection?.Consume(); world.EndWorldEditAction(); }) :
                        ScenePatcherUi.Slot("Stop", "Stop following and keep the current placement.", unavailable ?? (following == null ? "This object does not follow a track." : null),
                            () => EditTarget(identity, PatcherBehaviour.FollowPlace, "Stop following", target => (current, inspection) => current.StopFollowing(target, inspection)), "Stop following") };
                }
            case ScenePatcherUi.ConnectionsTab: {
                if (ObjectOperations.EditsCoverage(identity)) return crossingPanel.EditorActs(ChoiceBlock ?? block);
                if (!subject.IsStarter && !subject.HoldsConstructionSegments && !HoldsBinding) return Array.Empty<UiAct>();
                var row = TrackLocationActs(block);
                return new[] { row.Set, row.Detach, row.Clear, row.Pick };
            }
            case ScenePatcherUi.ChangesTab: {
                if (!HasTerrain) return Array.Empty<UiAct>();
                var idle = block;
                var retried = identity;
                if (idle == null && selected != null && subject.Attachment is { } attachment) {
                    var output = attachment.Session.InspectedOutput(selected, out _);
                    var dissolved = output.Outstanding.Count == 0 ? OutlinerGrouping.DissolvedGroupOf(subject.Inventory?.Entries, selected) : null;
                    if (dissolved != null && attachment.Session.InspectedOutput(dissolved, out _, group: true).Outstanding.Count != 0) retried = dissolved.Identity;
                    else if (output.Outstanding.Count == 0) idle = "No terrain output is pending.";
                }
                return new[] {
                    ScenePatcherUi.Slot("Retry", "Ask the game to rebuild the pending terrain output.", idle, () => {
                        if (subject.Attachment is not { } attachment || retried == null) return;
                        var outcome = requests.TrackEditTerrain(() => attachment.Session.RetryOutput(retried));
                        feedback.Report(PatcherBehaviour.TerrainPlace, outcome.Applied ? "Terrain requested again." : "Terrain retry refused: " + outcome.Error, outcome.Applied ? StatusTone.Good : StatusTone.Bad);
                    }, "Retry terrain output") };
            }
            default: {
                var enabled = OwnActivity(selected);
                var activity = selected == null ? null : EditUnavailable(SupportedEdits.Activity);
                return new[] {
                    ScenePatcherUi.Slot(enabled ? "Disable" : "Enable", enabled ? "Disable this object." : "Enable this object.", activity ?? block, () => { var enable = !enabled; EditTarget(identity, PatcherBehaviour.ActivityPlace, enable ? "Enable" : "Disable", target => (current, inspection) => current.Edit(target, null, enable, inspection)); }, other: enabled ? "Enable" : "Disable"),
                    ScenePatcherUi.Slot(ClearActivity, "Clear this mod's activity setting to restore the object's activity without it.", block ?? ControllerClearActivity ?? EditReasons.ClearActivityReason(Holds(() => identity == null ? null : subject.Attachment?.Session.HasActivityValue(identity))),
                        () => EditTarget(identity, PatcherBehaviour.ActivityPlace, "Clearing the activity's mod value", target => (current, inspection) => current.ClearActivity(target, inspection))),
                    duplicatePanel.DuplicateAct() };
            }
        }
    }

    internal TrackLocationRow TrackLocationActs(string? block) {
        var identity = subject.Selected?.Identity;
        var structure = identity?.Structure;
        if (structure == StarterPlacementScene.Structure) {
            var confirmedTrack = ConfirmedForInspected?.Identity;
            var picked = confirmedTrack != null && confirmedTrack.Kind == SelectionKind.TrackSegment;
            return new TrackLocationRow(
                ScenePatcherUi.Typed(ScenePatcherUi.Slot("Set", "Set where the front of the car cut starts. The patcher checks the whole cut first. The marker object stays in place.", null, ApplyStarterLocation, "Set track location"),
                    () => EnteredEditValues.FieldReason(block, editFields.Binding, subject.CurrentBinding(), EnteredEditValues.SameLocation, EnteredEditValues.BindingIds)),
                ScenePatcherUi.Slot("Detach", "Detach the marker from its track.", block ?? StarterPlacements.NoDetach, () => { }, "Detach track location"),
                ScenePatcherUi.Slot(ClearLocation, "Clear this mod's track location to restore the marker's location without it.", block ?? EditReasons.ClearLocationReason(Holds(() => identity == null ? null : subject.Attachment?.Session.HasStarterTrack(identity))),
                    () => EditTarget(identity, PatcherBehaviour.BindingPlace, "Clearing the track location's mod value", target => (current, inspection) => current.ClearStarterTrack(target, inspection))),
                world.HasPickedBinding ? ScenePatcherUi.Slot("Cancel", "Restore the current track location in the fields.", null, world.CancelPickedBinding) :
                ScenePatcherUi.Slot("Picked", "Fill the segment field with the confirmed segment.", block ?? (picked ? null : "Choose a segment with Segment and confirm it first."), () => { if (confirmedTrack?.Identifier is not { } id) return; editFields.Binding[0] = id; padBinding.UseFields(); }, "Picked segment"));
        }
        if (subject.HoldsConstructionSegments) {
            var current = subject.CurrentSegments();
            var chosen = ConfirmedForInspected?.Identity;
            var pickedSegment = chosen != null && chosen.Kind == SelectionKind.TrackSegment;
            return new TrackLocationRow(
                ScenePatcherUi.Typed(ScenePatcherUi.Slot("Set", "Use the entered segments' construction state to show or hide bridge parts. The bridge stays in place.", null, ApplySegments, "Set construction segments"),
                    () => ConstructionSegmentEditing.SegmentsReason(block, editFields.Segments[0], current)),
                ScenePatcherUi.Slot("Detach", "Detach the construction from its segments.", block ?? ConstructionSegmentEditing.SegmentDetachReason, () => { }, "Detach construction segments"),
                ScenePatcherUi.Slot(ConstructionSegmentEditing.ClearSegments, "Clear this mod's construction segments to restore the segments the bridge uses without this setting.", block ?? ConstructionSegmentEditing.ClearSegmentsReason(Holds(() => identity == null ? null : subject.Attachment?.Session.HasConstructionSegments(identity))),
                    () => EditTarget(identity, PatcherBehaviour.SegmentsPlace, "Clearing the construction segments value", target => (edit, inspection) => edit.SetConstructionSegments(target, null, inspection))),
                ScenePatcherUi.Slot("Picked", "Add the confirmed segment to the segments field and remove segments that no longer exist.", block ?? (pickedSegment ? null : "Click Segment to choose a segment, then confirm it."),
                    () => { if (chosen?.Identifier is not { } id) return; editFields.Segments[0] = ConstructionSegmentEditing.AddSegment(editFields.Segments[0], id, subject.Selected?.MissingConstructionSegments); ui.FieldsChanged(); }, "Picked segment"));
        }
        var pad = structure == CrossingPadScene.Structure;
        var unavailable = pad || structure == TrackMarkerScene.Structure || structure == MilepostScene.Structure ? block : subject.Selected == null ? block : BindingUnavailable();
        var confirmed = ConfirmedForInspected?.Identity;
        var segment = confirmed != null && confirmed.Kind == SelectionKind.TrackSegment;
        return new TrackLocationRow(
            ScenePatcherUi.Typed(ScenePatcherUi.Slot("Set", pad ? "Register the pad's marker at the entered track location and regenerate the pad there." : "Register the marker at the entered track location. The object does not move.", null, ApplyBinding, "Set binding"),
                () => EnteredEditValues.FieldReason(unavailable, editFields.Binding, subject.CurrentBinding(), EnteredEditValues.SameBinding, EnteredEditValues.BindingIds)),
            ScenePatcherUi.Slot("Detach", "Detach the marker from its track.", unavailable ?? (pad ? "A crossing pad can't be detached. To hide it, disable it on the Object tab." : subject.CurrentBinding()[0].Length == 0 ? EnteredEditValues.AlreadyDetached : null),
                () => EditTarget(identity, PatcherBehaviour.BindingPlace, "Track detachment", target => (current, inspection) => current.Bind(target, MarkerBinding.Detached, inspection)), "Detach binding"),
            ScenePatcherUi.Slot(ClearBinding, "Clear this mod's binding to restore the marker's binding without this setting.", unavailable ?? EditReasons.ClearBindingReason(Holds(() => identity == null ? null : subject.Attachment?.Session.HasTrackBinding(identity))),
                () => EditTarget(identity, PatcherBehaviour.BindingPlace, "Clearing the binding's mod value", target => (current, inspection) => current.Bind(target, null, inspection))),
            world.HasPickedBinding ? ScenePatcherUi.Slot("Cancel", "Restore the current binding in the fields.", null, world.CancelPickedBinding) :
            ScenePatcherUi.Slot("Picked", "Fill the segment field with the confirmed segment.", unavailable ?? (segment ? null : "Choose a replacement segment and confirm it first."), () => { if (confirmed?.Identifier is not { } id) return; editFields.Binding[0] = id; padBinding.UseFields(); }, "Picked segment"));
    }

    bool IsController => subject.Selected?.Identity.Structure == ConstructionSceneryScene.Structure;
    string? ControllerClearActivity => IsController ? EditReasons.ControllerNoClearActivity : ObjectOperations.EditsCoverage(subject.Selected?.Identity) ? EditReasons.CrossingNoClearActivity : null;

    internal static bool OwnActivity(SceneObservation? observation) {
        return observation?.Handle is GameObject target && target != null && (SceneObjectRules.InFamilies(observation.Family) || observation.Family == ExistingEquipmentScene.MastFamily ? observation.Enabled : GroupWorld.ProgressionEnabled(target) ?? target.activeSelf);
    }

    static double[] EnteredRotation(double x, double y, double z) {
        var rotation = Quaternion.Euler((float)x, (float)y, (float)z);
        return new double[] { rotation.x, rotation.y, rotation.z, rotation.w };
    }

    internal Placement? EnteredPlacement(string[] fields, double[] own, SceneObservation? observation) {
        var entered = EnteredEditValues.Placement(fields, own, observation?.Rotation, EnteredRotation);
        var middle = subject.InspectedGroupPiece(observation)?.Center;
        return entered != null && middle.HasValue ? GizmoDrag.AtRoot(entered, middle.Value) : entered;
    }

    void ApplyStarterLocation() {
        if (subject.Selected?.Identity is not { } identity) return;
        var location = EnteredEditValues.TrackLocation(editFields.Binding);
        if (location == null) { feedback.Refuse(PatcherBehaviour.BindingPlace, "Track location", "one or more track location values are missing or invalid. " + WindowGuidance.EnterTrackLocation); return; }
        requests.Edit(PatcherBehaviour.BindingPlace, EnteredEditValues.StarterAction(location.Segment, location.End, location.Distance), (current, inspection) => current.PlaceStarter(identity, location, inspection), true, submitted: editFields.Binding);
    }

    void ApplyPlacement() {
        if (subject.Selected is not { } selected) return;
        var placement = EnteredPlacement(editFields.Placement, subject.PlacementValues(), selected);
        if (placement == null) { feedback.Refuse(PatcherBehaviour.PlacementPlace, "Placement", "one or more position or rotation values are invalid. " + WindowGuidance.EnterPlacement); return; }
        requests.Edit(PatcherBehaviour.PlacementPlace, "Placement", (current, inspection) => current.Edit(selected.Identity, placement, null, inspection), submitted: editFields.Placement);
    }

    internal void ApplyBinding() {
        if (subject.Selected?.Identity is not { } identity) return;
        var location = EnteredEditValues.TrackLocation(editFields.Binding);
        if (location == null) { feedback.Refuse(PatcherBehaviour.BindingPlace, "Track binding", "one or more track location values are missing or invalid. " + WindowGuidance.EnterTrackLocation); return; }
        location = padBinding.StoredBinding(location);
        var value = MarkerBinding.At(location);
        requests.Edit(PatcherBehaviour.BindingPlace, EnteredEditValues.BindingAction(location.Segment, location.End, location.Distance), (current, inspection) => current.Bind(identity, value, inspection), true, submitted: editFields.Binding);
    }

    void DrawChoice(UIPanelBuilder builder) {
        if (world.Selection is not { Pending: { } pending } selection) return;
        ScenePatcherUi.Section(builder, "World choice", divider: false);
        ScenePatcherUi.PlainLabel(builder, (world.ChoosingSnap ? "Select physical snap target" : pending.Purpose) + ".");
        if (pending.Source != null) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable("Object: " + ReferenceReadout.Selection(pending.Source.Identity,
            ReferenceReadout.Current(ReferenceStatus.Observed, subject.Inventory?.IsStale == true))));
        if (pending.Problem != null) builder.AddLabel(ScenePatcherUi.ToneMarkup(pending.Problem, pending.ProblemTone));
        var candidate = selection.Find(pending.Candidate);
        if (candidate == null && pending.Offers.Count == 0) ScenePatcherUi.Line(builder, "Select a marking or track in the world.", null, null);
        if (candidate != null) {
            builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Blue, SelectionOffers.ChoiceTag("Candidate", pending.Number(candidate.Choice), pending.Offers.Count) + ": " + SelectionOffers.ChoiceLabel(candidate.Choice, pending.Offers, 60, candidate.Observation)));
            ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.Selection(candidate.Choice.Identity, ReferenceStatus.Observed)));
            ScenePatcherUi.PlainLabel(builder, candidate.Details);
            ui.Button(builder, "Inspect candidate", () => { if (candidate.Observation == null) return; world.CancelGizmo(); world.InspectObservation(candidate.Observation); })
                .Inactive(candidate.Observation == null).Tooltip("Inspect candidate", EditReasons.Tooltip("Inspect the candidate without confirming it.", candidate.Observation == null ? "Only a scene object can be inspected." : null));
        }
        foreach (var offer in pending.Offers) {
            if (ReferenceEquals(offer, pending.Candidate)) continue;
            var choice = offer;
            var button = ui.Button(builder, SelectionOffers.ChoiceTag("Choose", pending.Number(choice), pending.Offers.Count) + ": " + SelectionOffers.ChoiceLabel(choice, pending.Offers, observation: selection.Find(choice)?.Observation), () => pending.Choose(choice));
            button.Tooltip("Choose this candidate", ReferenceReadout.Selection(choice.Identity, ReferenceStatus.Observed));
            button.RectTransform.gameObject.AddComponent<HoverReport>().Changed = over => {
                if (over) pending.Highlight = choice; else if (ReferenceEquals(pending.Highlight, choice)) pending.Highlight = null;
            };
        }
    }

    internal void DrawSession(UIPanelBuilder builder, (string Inventory, string? Signs, string? Reload, string Definitions, IReadOnlyList<string> Diagnostics) status) {
        if (subject.Attachment?.Session.VersionState == FileVersionState.Repair) {
            ScenePatcherUi.Section(builder, "Scene patch file", divider: false);
            ScenePatcherUi.PlainLabel(builder, ScenePatchFileRecoveryPanel.FullDiagnosis(subject.Attachment.Session));
            recoveryPanel.DrawReferenceButtons(builder);
            ui.Button(builder, "Copy to clipboard", () => GUIUtility.systemCopyBuffer = ScenePatchFileRecoveryPanel.FullDiagnosis(subject.Attachment.Session))
                .Tooltip("Copy to clipboard", "Copy the full diagnosis.");
            DrawReloadButton(builder);
            return;
        }
        DrawChoice(builder);
        ScenePatcherUi.Section(builder, "Inventory", divider: world.Selection?.Pending != null);
        ScenePatcherUi.PlainLabel(builder, status.Inventory);
        if (status.Signs != null) ScenePatcherUi.PlainLabel(builder, status.Signs);
        ScenePatcherUi.Section(builder, "Editing");
        builder.AddLabel(ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(String.IsNullOrEmpty(requests.EditingStatus) ? "Editing is unavailable." : PatcherLog.WithoutAbsolutePaths(requests.EditingStatus))));
        if (subject.Attachment != null) {
            var session = subject.Attachment.Session;
            cleanupPanel.Draw(builder, session);
            if (status.Reload != null) ScenePatcherUi.PlainLabel(builder, "Reload required: " + status.Reload);
            DrawReloadButton(builder);
            if (session.LastSave != null && session.LastSave.Error != null) {
                var completed = session.LastSave.Completed.Count == 0
                    ? "none"
                    : String.Join(", ", session.LastSave.Completed.Select(PatchEditingSession.DisplayItem));
                var outstanding = String.Join(", ", session.LastSave.Outstanding.Select(PatchEditingSession.DisplayItem));
                builder.AddLabel(ScenePatcherUi.Tint(
                    ScenePatcherUi.Red,
                    "Last Save failed: " + session.LastSave.Error + " Completed: " + completed
                        + ". Outstanding: " + outstanding + ". Your edits are still in the editor. Correct the cause and click Save again."));
            }
            if (session.IncompleteOperation != null) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, "Incomplete operation: " + session.IncompleteOperation));
            if (subject.Attachment.Fault.Text != null) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, subject.Attachment.Fault.Text));
        }
        recoveryPanel.Draw(builder);
        ScenePatcherUi.Section(builder, "Supplied definitions");
        if (String.IsNullOrEmpty(status.Definitions)) ScenePatcherUi.Line(builder, subject.DefinitionsStale ? "Not read yet. " + WindowGuidance.ClickRefresh : "None", null, null);
        else ScenePatcherUi.PlainLabel(builder, status.Definitions);
        ScenePatcherUi.Section(builder, "Diagnostics");
        if (status.Diagnostics.Count == 0 && ui.Presentation.EntryProblem == null) ScenePatcherUi.Line(builder, "None", null, null);
        if (ui.Presentation.EntryProblem != null) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, ui.Presentation.EntryProblem));
        foreach (var diagnostic in status.Diagnostics) ScenePatcherUi.PlainLabel(builder, diagnostic);
    }

    void DrawReloadButton(UIPanelBuilder builder) {
        ui.Button(builder, "Reload Map Editor...", () => { if (subject.Attachment is { } attachment) MapEditorReload.Request(attachment, MapEditorReload.ActiveMapId); })
            .Disable(MapEditorReload.Error != null).Tooltip("Reload Map Editor", EditReasons.Tooltip("Reload the Map Editor. If you have unsaved work, you can save or discard it first. Reloading clears the Undo and Redo history.", MapEditorReload.Error == null ? null : EditReasons.Sentence(MapEditorReload.Error)));
        if (MapEditorReload.Error != null) ScenePatcherUi.PlainLabel(builder, MapEditorReload.Error);
    }
}

internal interface IInspectedObject {
    SceneObservation? Selected { get; set; }
    SceneInventory? Inventory { get; }
    bool DefinitionsStale { get; }
    MapEditorAttachment? Attachment { get; }
    SceneCapabilities? Capabilities { get; }
    CrossingCoverageScene? CrossingCoverageScene { get; }
    CrossingObjectScene? CrossingObjectScene { get; }
    bool Editable { get; }
    bool IsStarter { get; }
    bool IsPad { get; }
    bool IsEquipment { get; }
    bool IsRefusedEquipment { get; }
    bool HoldsConstructionSegments { get; }
    string? SeveralModificationsText { get; }
    void RefreshSeveralModifications();
    ObjectMarkingGroupPiece? InspectedGroupPiece(SceneObservation? row);
    double[]? InspectedTrackPoint();
    bool? InspectedWreck();
    string? FocusUnavailable();
    string CopyIdText(SceneObservation entry);
    string? ChangeStamp();
    string[] CurrentPlacement();
    double[] PlacementValues();
    string[] CurrentBinding();
    IReadOnlyList<string> CurrentSegments();
    void CheckFileVersion();
    void BeginInspectRefresh();
}

internal interface IEditRequests {
    string? WorkingPlace { get; }
    string? WindowLockReason { get; }
    string EditingStatus { get; }
    string? EditBlock();
    string? ObjectEditBlock();
    string? StarterBlock();
    string? FooterEditBlock();
    void Edit(string place, string action, SessionEdit change, bool consumes = false, bool guarded = true, string[]? submitted = null, string? result = null,
        RequestKind kind = RequestKind.Other);
    T TrackEditTerrain<T>(Func<T> edit);
    void Inspect();
}

internal interface IWorldTools {
    SpatialSelection? Selection { get; }
    (string Text, StatusTone Tone)? SelectionProblem { get; set; }
    string? WorldInputProblem { get; }
    GizmoController? Gizmo { get; }
    SnapController? Snap { get; }
    SnapRequest? PreparedSnap { get; }
    bool ChoosingSnap { get; }
    bool HasPickedBinding { get; }
    bool FollowsTracks { get; }
    void BeginSelection(SelectionKind kind, SceneObservation? origin, TrackPickPurpose trackPurpose = TrackPickPurpose.Other);
    void ConfirmSelection();
    void CancelSelection();
    void ClearInspection();
    void InspectObservation(SceneObservation observation);
    void Focus(SceneObservation entry);
    void EndWorldEditAction();
    void CancelPickedBinding();
    void BeginSnap(SelectionKind kind);
    void ClearSnap();
    void DiscardSnap();
    void CancelGizmo();
    void SetGizmoTool(global::UI.Gizmos.TransformGizmoMode tool);
    void ChangePlacementMode(int mode);
    void ReadPlacement();
    void ReadNumericPlacement();
    TrackLocation NearestTrack(string segment, Vector3 at);
    ReferenceStatus FollowAnchorStatus(FollowAnchor anchor);
}
