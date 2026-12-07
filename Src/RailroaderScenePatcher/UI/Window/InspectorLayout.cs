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
using RailroaderScenePatcher.Railroader;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Outliner;
using RailroaderScenePatcher.UI.Panels;
using RailroaderScenePatcher.World;
using TMPro;
using UI.Builder;
using UnityEngine.UI;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // Full-window layout, command bands, four inspector tabs, footer messages/actions, and session details.
    internal sealed class InspectorLayout {
        internal const string ChangesStateTip = "Whether this mod added the object or changed an existing object.";
        const string PendingChoice = "Confirm or cancel the pending world choice first.";
        const string TeleportNamePlace = "Teleport name", SetTeleportNameAction = "Set teleport name";
        const string BellSound = "Bell sound", BellSoundTip = "Choose the crossing's bell sound. Choose None to silence the bell.";
        const string PadLengthPlace = "Pad length";
        const string ReloadTip = "Reload the Map Editor. If you have unsaved work, you can save or discard it first. Reloading clears the Undo and Redo history.";
        static readonly string[] PlacementModes = { "Numeric", "Gizmo", "Snap", "Follow" };

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly UIState<string> inspectorTab = new UIState<string>(ScenePatcherUi.ObjectTab);
        readonly InspectedOutput inspectedGroupOutput = new InspectedOutput();
        global::UI.Gizmos.TransformGizmoMode gizmoTool = global::UI.Gizmos.TransformGizmoMode.Move;
        int placementMode;
        bool candidateDetails, dependenciesLong, runtimeLong, firstOpenDone;
        RectTransform refreshButton, windowHelpButton;
        string teleportNameEntry;
        TargetIdentity teleportNameFor;
        TMP_Text[] gizmoPlacement;
        GameObject gizmoDragMessage, padDragMessage;
        UIPanel leftBandSection, inspectorSection;
        bool builtCompact, builtLocked, builtDuplicate, builtOutlinerByPlace;
        IReadOnlyList<SceneObservation> builtOutlinerEntries;
        int builtOutlinerCount;
        string builtOutlinerEmptyReason, builtOutlinerChangeKey, builtOutlinerCrossingKey;
        OutlinerFilter builtOutlinerFilter;
        SceneObservation builtOutlinerSelected;
        int rowsDueFrame = -1;

        internal InspectorLayout(PatcherBehaviour host, ScenePatcherUi ui) { this.host = host; this.ui = ui; }

        string OutlinerChangeKey() => (host.Editor.ChangeStamp() ?? "") + "|" + (host.Editor.Attachment?.Session.ModificationCount ?? 0);

        internal bool TryPartialRefresh() {
            var compact = ui.Presentation.Rail.Compact && !host.FilePanel.Locked;
            if (compact || builtCompact || host.FilePanel.Locked || builtLocked || host.Duplicate.Open || builtDuplicate) return false;
            if (leftBandSection == null || inspectorSection == null) return false;
            var entries = host.Scan.Inventory?.Entries;
            if (!ReferenceEquals(builtOutlinerEntries, entries) || builtOutlinerCount != (entries?.Count ?? 0)) return false;
            if (builtOutlinerEmptyReason != InventoryPresentationState.EmptyListReason(host.Scan.Inventory)) return false;
            if (builtOutlinerFilter != host.Outliner.Filter || builtOutlinerByPlace != OutlinerGrouping.ByPlace) return false;
            if (builtOutlinerChangeKey != OutlinerChangeKey()) return false;
            if ((host.Outliner.SearchText ?? "") != (host.Outliner.DrawnSearch ?? "")) return false;
            var sameCrossing = builtOutlinerCrossingKey == host.Outliner.CrossingNodeKey;
            var sameSelection = ReferenceEquals(builtOutlinerSelected, host.Selected) && sameCrossing;
            var clicked = sameSelection || host.Outliner.SelectionMatchesOutlinerClick(host.Selected, host.Outliner.CrossingNodeKey);
            // A selection made outside the outliner, such as a confirm in the world, and a requested scroll to its row
            // need the rows built again. The rows follow a frame later, so that the first draw of the picked object
            // and the rows' rebuild don't share one frame. A new crossing node takes a full build: the rows resolve it
            // before the inspector draws it.
            if (host.Outliner.ScrollRequested || !clicked) {
                if (!sameCrossing) return false;
                rowsDueFrame = Time.frameCount + 1;
            }
            builtOutlinerSelected = host.Selected;
            builtOutlinerCrossingKey = host.Outliner.CrossingNodeKey;
            ui.Presentation.ClearInspectorScroll();
            leftBandSection.SetNeedsRebuild();
            inspectorSection.SetNeedsRebuild();
            return true;
        }

        // Called every frame while the window is open. A pressed mouse button holds the rows, as it holds a refresh.
        internal void BuildDeferredRows() {
            if (rowsDueFrame < 0 || Time.frameCount < rowsDueFrame || Input.GetMouseButton(0)) return;
            rowsDueFrame = -1;
            host.Outliner.RebuildRows();
        }

        internal void DrawLeftBandSection(UIPanelBuilder builder) {
            leftBandSection = builder.AddRebuildableSection(section => {
                section.ConfigureLayout(0f);
                DrawLeftBand(section, Mathf.Clamp(host.Outliner.Width, OutlinerPanel.MinimumWidth, OutlinerMaximum()));
            });
        }

        internal string ActiveTab { get => inspectorTab.Value; set => inspectorTab.Value = value; }
        // The help region a tab's ? opens: the circuit editor's own help while it fills the Connections tab.
        internal string HelpRegionOf(string tab) => tab == ScenePatcherUi.ConnectionsTab && host.CrossingConnections.ActiveCircuit != null ? ScenePatcherUi.CircuitEditorHelp : tab;
        internal int PlacementMode { get => placementMode; set => placementMode = value; }
        internal global::UI.Gizmos.TransformGizmoMode GizmoTool => gizmoTool;
        internal bool CandidateDetails => candidateDetails;
        internal string ChoiceBlock => host.Input.Selection?.Pending != null ? PendingChoice : null;
        internal string FeedbackView() => inspectorTab.Value + "/" + (inspectorTab.Value == ScenePatcherUi.PlacementTab ? placementMode : 0);
        internal void ResetLiveDragVisuals() { gizmoPlacement = null; gizmoDragMessage = null; padDragMessage = null; }

        internal void DrawWindow(UIPanelBuilder builder) {
            leftBandSection = null; inspectorSection = null; rowsDueFrame = -1;
            if (ui.Presentation.Rail.Compact && !host.FilePanel.Locked) { builtCompact = true; host.CompactRail.Draw(builder); return; }
            builtCompact = false;
            builtLocked = host.FilePanel.Locked;
            builtDuplicate = host.Duplicate.Open;
            builtOutlinerEntries = host.Scan.Inventory?.Entries;
            builtOutlinerCount = builtOutlinerEntries?.Count ?? 0;
            builtOutlinerEmptyReason = InventoryPresentationState.EmptyListReason(host.Scan.Inventory);
            builtOutlinerFilter = host.Outliner.Filter;
            builtOutlinerByPlace = OutlinerGrouping.ByPlace;
            builtOutlinerChangeKey = OutlinerChangeKey();
            builtOutlinerSelected = host.Selected;
            builtOutlinerCrossingKey = host.Outliner.CrossingNodeKey;
            ui.ClearTyped();
            builder.ConfigureLayout(4f);
            var columns = builder.HStack(row => {
                if (ui.Presentation.Layout.FirstOpen && !firstOpenDone) { firstOpenDone = true; host.Outliner.ResetWidth(); }
                var width = Mathf.Clamp(host.Outliner.Width, OutlinerPanel.MinimumWidth, OutlinerMaximum());
                var outlinerRect = row.VStack(col => DrawOutlinerColumn(col, width));
                if (host.FilePanel.Locked) host.FilePanel.LockControls(outlinerRect, refreshButton);
                else if (host.Duplicate.Open) host.FilePanel.LockControls(outlinerRect, true);
                var outliner = outlinerRect.gameObject.AddComponent<LayoutElement>();
                outliner.minWidth = width; outliner.preferredWidth = width; outliner.flexibleWidth = 0; outliner.flexibleHeight = 10000;
                ui.Presentation.Divider.Add(row, outliner, OutlinerPanel.MinimumWidth, OutlinerMaximum, () => host.Outliner.Width, w => host.Outliner.Width = w);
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
        void DrawOutlinerColumn(UIPanelBuilder builder, float width) {
            currentBandWidth = width;
            host.Outliner.Draw(builder);
        }

        float OutlinerMaximum() => Mathf.Max(OutlinerPanel.MinimumWidth, ui.Presentation.ContentWidth - OutlinerDivider.Width - ScenePatcherUi.InspectorMinimumWidth - 26);

        internal void DrawLeftBand(UIPanelBuilder builder, float? overrideWidth = null) {
            var bandWidth = overrideWidth ?? currentBandWidth;
            var stale = host.Scan.Inventory == null || host.Scan.Inventory.IsStale || host.Definitions.Stale;
            var unsaved = Unsaved(out var saveText);
            builder.HStack(row => {
                row.ConfigureLayout(4f);
                var refresh = ui.Button(row, "Refresh", () => { host.FileVersion.Check(); if (!host.FilePanel.Locked) { OutlinerGrouping.InvalidatePlaces(); host.Refresh.Begin(); } });
                refreshButton = refresh.RectTransform;
                if (host.FilePanel.Locked) ScenePatcherUi.AllowDuringRepair(refresh.RectTransform);
                refresh.Tooltip("Refresh", "Read the scene and the scene patch files of the enabled mods again, without applying changes.");
                var lamps = new[] { CommandBand.Inventory(stale, !host.FilePanel.Locked), CommandBand.Save(unsaved, host.Editor.Attachment != null && host.Editor.Attachment.Session.SaveRefusal == null) };
                var reasons = new[] { host.FilePanel.Locked ? host.FilePanel.LockReason : InventoryPresentationState.Notice(host.Scan.Inventory, host.Definitions.Stale), saveText };
                var reserved = new[] { CommandBand.InventoryWord, CommandBand.SaveWord };
                var fit = CommandBand.WordsFit(bandWidth);
                for (var i = 0; i < 2; i++) {
                    var index = i;
                    var tooltip = CommandBand.LampTooltip(lamps[i], reasons[i]);
                    var lamp = row.HStack(parts => {
                        parts.ConfigureLayout(CommandBand.Gap);
                        if (!fit) return;
                        parts.AddLabel(ScenePatcherUi.Tint(lamps[index].Color, lamps[index].Word)).TextWrap(TextOverflowModes.Overflow, TextWrappingModes.NoWrap)
                            .Width(reserved[index]).Height(ScenePatcherUi.RowHeight).Tooltip(tooltip.Title, tooltip.Body);
                    });
                    ScenePatcherUi.AddLampDot(lamp, lamps[i].Color).Tooltip(tooltip.Title, tooltip.Body);
                    lamp.ChildrenKeepHeight().Height(ScenePatcherUi.RowHeight);
                    if (fit) {
                        var own = lamp.Ensure<LayoutElement>();
                        own.minWidth = own.preferredWidth = index == 0 ? CommandBand.InventoryLamp : CommandBand.SaveLamp;
                        own.flexibleWidth = 0;
                    }
                }
                row.Spacer();
            }).Height(ScenePatcherUi.RowHeight);
        }

        internal RectTransform DrawRightBand(UIPanelBuilder builder) => builder.HStack(row => {
            row.ConfigureLayout(4f);
            var selected = host.Selected;
            var pending = host.Input.Selection?.Pending != null;
            var select = CommandBand.SelectInWorld(host.Input.Selection != null, pending);
            ui.Button(row, "Select in world", () => host.Choice.Begin(SelectionKind.SceneObject, null)).Inactive(select != null)
                .Tooltip("Select in world", CommandBand.Tooltip("Click a marker in the world to inspect its object.", select));
            var groupNode = selected == null ? host.Outliner.CrossingNode : null;
            var focus = groupNode != null ? (groupNode.Point == null ? "This crossing has no position." : null) : CommandBand.Focus(selected != null, host.Starter.FocusUnavailable());
            var starter = selected != null && selected.Family == StarterPlacements.Family;
            ui.Button(row, "Focus", () => { if (selected != null) host.Camera.Focus(selected); else host.Outliner.FocusCrossingNode(); }).Inactive(focus != null)
                .Tooltip("Focus", CommandBand.Tooltip(groupNode != null ? "Move the camera to the selected crossing." : starter ? "Move the camera to the marker's track point, where the start setup places its cars." : "Move the camera to the inspected object.", focus));
            var keepDraft = host.Guided.Enabled && (host.Guided.Step == GuidedTaskStep.Values || host.Guided.Step == GuidedTaskStep.Review);
            var clear = keepDraft && !pending ? "No world choice is pending." : CommandBand.Clear(selected != null, pending);
            ui.Button(row, "Clear", host.Inspection.Clear).Inactive(clear != null)
                .Tooltip("Clear", CommandBand.Tooltip(keepDraft ? "Cancel the world choice and keep the object and draft." : "End the inspection and cancel a pending world choice, gizmo, or snap. Applied changes stay.", clear));
            var copy = CommandBand.CopyId(selected != null, host.Editor.Attachment?.Session.CopyIdRefusal);
            ui.Button(row, "Copy ID", CopyIdentity).Inactive(copy != null)
                .Tooltip("Copy ID", CommandBand.Tooltip("Copy the object's ID, placement, and the map ID needed by the scene patch file.", copy));
            row.Spacer();
            windowHelpButton = ui.Presentation.TitleBar.HasHelp ? null : ui.HelpButton(row, HelpWindowController.WindowRegion, "Window");
        }).Height(ScenePatcherUi.RowHeight);

        bool Unsaved(out string text) {
            if (host.Editor.Attachment == null) { text = String.IsNullOrEmpty(host.Editor.EditingStatus) ? "Editing is unavailable." : host.Editor.EditingStatus; return false; }
            try {
                var outstanding = host.Editor.Attachment.Session.Outstanding(host.Editor.Attachment.NativeDirty);
                text = CommandBand.SaveNotice(outstanding, host.Editor.Attachment.Session.VersionState, host.Editor.Attachment.Session.VersionFileMissing);
                return outstanding.Count != 0;
            } catch (Exception e) { text = "Couldn't check for outstanding work: " + PatcherLog.Reason(e, useBaseException: true); return true; }
        }

        void CopyIdentity() {
            if (host.Selected == null) return;
            try {
                GUIUtility.systemCopyBuffer = host.Editor.CopyIdText(host.Selected);
                host.Feedback.Report(EditFeedback.CopyIdPlace, "Copied the ID for " + ReferenceReadout.Target(host.Selected.Identity, ReferenceStatus.Observed) + ".");
            } catch (Exception e) { host.Feedback.Report(EditFeedback.CopyIdPlace, "Couldn't copy the ID: " + PatcherLog.Reason(e, useBaseException: true)); }
        }

        internal string EditedModId { get { try { return host.Editor.Attachment?.Session.ModId; } catch { return null; } } }
        internal bool IsAdded(SceneObservation entry) => InventoryPresentationState.IsAdded(entry, EditedModId);
        internal string ChangesBadge(bool changed, FailureKind? failure) =>
            String.Join(" ", CommandBand.Badges(changed, IsAdded(host.Selected), failure).Select(badge => badge.Markup).DefaultIfEmpty("Unchanged"));
        // Includes the modification of a group the range dissolved, shown on the part left in range.
        internal bool IsChanged(SceneObservation entry) { try { return host.Editor.Attachment != null && InventoryPresentationState.IsChanged(host.Editor.Attachment.Session, host.Scan.Inventory?.Entries, entry); } catch { return false; } }
        internal FailureKind? FailureOf(SceneObservation entry) {
            try {
                if (host.Editor.Attachment == null || entry == null) return null;
                var session = host.Editor.Attachment.Session;
                var entries = host.Scan.Inventory?.Entries;
                return CommandBand.ShownFailure(InventoryPresentationState.IsChanged(session, entries, entry), InventoryPresentationState.NotApplied(session, entries, entry)?.Kind);
            } catch { return null; }
        }

        void DrawInspector(UIPanelBuilder builder) {
            builder.ConfigureLayout(4f);
            host.Blocks.ReadSeveralModifications();
            host.FilePanel.LockControls(DrawRightBand(builder), windowHelpButton);
            if (host.Duplicate.Open && !host.FilePanel.Locked) { host.Duplicate.Draw(builder); DrawFooter(builder); return; }
            if (host.FilePanel.Locked && host.Selected == null) { host.FilePanel.Draw(builder); DrawFooter(builder); return; }
            RectTransform headingRow;
            if (host.Selected == null) {
                headingRow = ui.HRow(builder, row => { host.Duplicate.EmptyHeading(row).EqualFlexibleWidth(0); DrawModeSwitch(row); }, spacing: 0f);
            } else headingRow = ObjectHeading(builder).Height(ScenePatcherUi.RowHeight);
            host.FilePanel.LockControls(headingRow);
            if (host.Selected == null) {
                var instruction = DuplicateState.EmptyInstruction(host.Duplicate.CrossingNodeLabel());
                if (instruction != null) ui.Heading(builder, instruction, null, null, wrap: true);
                if (host.Outliner.CrossingNode?.Identity != null && !host.FilePanel.Locked && !host.Guided.Enabled) host.Duplicate.DrawCrossingNode(builder);
            } else DrawStateRows(builder);

            if (host.FilePanel.Locked) host.FilePanel.Draw(builder);
            else if (host.Guided.Enabled) host.Guided.Draw(builder);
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
                    if (host.Guided.Enabled) toggle.enabled = false;
                    var title = toggle.GetComponentInChildren<TMP_Text>(true);
                    if (title == null) continue;
                    title.overflowMode = TextOverflowModes.Ellipsis; title.textWrappingMode = TextWrappingModes.NoWrap;
                    title.margin = new Vector4(8, title.margin.y, 8, title.margin.w);
                }
            }
            DrawFooter(builder);
        }

        // The kind is a small subtitle under the name, beside the switch; the state row below has the full width,
        // so the badges and the problem count fit even at the narrowest window.
        void DrawStateRows(UIPanelBuilder builder) {
            var state = StateOf();
            host.FilePanel.LockControls(ui.HRow(builder, row => {
                ui.Line(row, state.Kind, "State", state.Plain, ScenePatcherUi.RowHeight).EqualFlexibleWidth(0);
                DrawModeSwitch(row);
            }, spacing: 0f));
            StateRow(builder, state, kind: false, ScenePatcherUi.LineHeight);
        }

        void DrawModeSwitch(UIPanelBuilder row) => ui.TwoSegmentSwitch(row,
            "Inspector", !host.Guided.Enabled, host.Guided.Leave, "Show the object's values and edits in tabs. An unfinished guided task ends without writing anything.",
            "Guided", host.Guided.Enabled, host.Guided.Open, "Work through Target, Values, Review, and Apply to complete an edit.", compact: true);

        internal RectTransform ObjectHeading(UIPanelBuilder builder) =>
            ui.Heading(builder, ScenePatcherUi.Literal(OutlinerGrouping.InspectorName(host.Selected, host.Scan.Inventory, host.Outliner.TrackPoint)),
                "Object", OutlinerGrouping.InspectorPath(host.Selected, host.Scan.Inventory, host.Outliner.TrackPoint));

        // The object's state in two parts: the badges and the problem count, which a row never shortens,
        // and the kind and plain words, which shorten with an ellipsis.
        internal sealed class HeadingState {
            internal string Kind, Fixed, Rest, Plain;

            internal string RestWith(bool kind) {
                var parts = new[] { kind ? Kind : null, Rest };
                return String.Join("   ", parts.Where(part => !String.IsNullOrEmpty(part)));
            }
        }

        internal HeadingState StateOf() {
            var selected = host.Selected;
            if (selected == null) return null;
            var standsAlone = OutlinerGrouping.StandsAlone(host.Scan.Inventory?.Entries, selected);
            var family = CommandBand.ShownFamily(selected, standsAlone);
            var badges = CommandBand.Badges(IsChanged(selected), IsAdded(selected), FailureOf(selected));
            var count = ProblemCount(selected.Problems.Count);
            var inactive = selected.Active ? null : "Inactive";
            var inspectionOnly = selected.InspectionOnly == null ? null : "Inspection only";
            var problems = count == null ? null : $"<color={ScenePatcherUi.Red}>{count}</color>";
            var fixedParts = CommandBand.StateParts(null, null, badges.Select(badge => badge.Markup), null, problems);
            var restParts = CommandBand.StateParts(null, inactive, null, inspectionOnly, null);
            return new HeadingState {
                Kind = $"<style=Footnote>{ScenePatcherUi.Literal(family)}</style>",
                Fixed = String.Join("   ", fixedParts),
                Rest = String.Join("   ", restParts),
                Plain = PlainState(selected, family, badges, count),
            };
        }

        string PlainState(SceneObservation selected, string family, IEnumerable<CommandBand.Badge> badges, string count) {
            var text = new List<string> { family };
            if (!selected.Active) text.Add("Inactive");
            text.AddRange(badges.Select(BadgeWords));
            if (selected.InspectionOnly != null) text.Add(CommandBand.InspectionOnlyLine(selected.InspectionOnly));
            if (count != null) text.Add(count);
            var current = ReferenceReadout.Current(ReferenceStatus.Observed, host.Scan.Inventory?.IsStale == true);
            return $"{String.Join("; ", text)}\n{ReferenceReadout.Target(selected.Identity, current)}";
        }

        static string BadgeWords(CommandBand.Badge badge) {
            if (ReferenceEquals(badge, CommandBand.Changed)) return "Changed by this mod";
            if (ReferenceEquals(badge, CommandBand.Refused)) return "Modification refused";
            if (ReferenceEquals(badge, CommandBand.NotApplied)) return "Modification not applied";
            return "Added by this mod";
        }

        static string ProblemCount(int problems) => problems switch {
            0 => null,
            1 => "1 problem",
            _ => $"{problems} problems",
        };

        // One row that never wraps: the badges and the problem count keep their width, and the rest shortens with an ellipsis.
        internal RectTransform StateRow(UIPanelBuilder builder, HeadingState state, bool kind, float height,
            Action<UIPanelBuilder> trailing = null) {
            return ui.HRow(builder, row => {
                if (state.Fixed.Length != 0) ui.FittedLine(row, state.Fixed, "State", state.Plain, height);
                ui.Line(row, state.RestWith(kind), "State", state.Plain, height).EqualFlexibleWidth(0);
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
                if (host.Selected == null) content.AddExpandingVerticalSpacer();
                else body(content);
            }, reserveScrollbar: id == ScenePatcherUi.ConnectionsTab);
            var crossing = id == ScenePatcherUi.ConnectionsTab && CommandBand.EditsCoverage(host.Selected?.Identity);
            var actions = ui.ActionRow(builder, TabActs(id), ChoiceBlock, fitFullLabels: crossing && host.CrossingConnections.ActiveCircuit != null);
            if (crossing) {
                ScrollViews.BlockBackground(view.GetComponent<ScrollRect>().viewport);
                ScrollViews.BlockBackground(actions);
            }
        }

        // An empty map is a plain fact, not a failure, so its line keeps the neutral status style.
        string SelectionProblemMarkup => host.Choice.Problem == CommandBand.NothingToSelect
            ? ScenePatcherUi.Literal(host.Choice.Problem) : ScenePatcherUi.Tint(ScenePatcherUi.Red, host.Choice.Problem);
        string HoldWarning => host.Selected?.Handle is GameObject held ? GroupWorld.HoldWarning(held, FollowsGroup) : null;
        bool FollowsGroup => SupportedEdits.FollowsGroup(host.Selected);

        internal void DrawOrigin(UIPanelBuilder builder, bool withCategory = false) {
            var origin = InventoryPresentationState.ObjectOrigin(host.Selected);
            var text = "<style=FieldLabel>" + ScenePatcherUi.Literal(origin.Label) + "</style> " + ScenePatcherUi.Literal(origin.Value);
            var listed = withCategory ? ListedCategory() : null;
            if (listed == null) { ui.Line(builder, text, origin.Label, origin.Value, ScenePatcherUi.LineHeight); return; }
            ui.Line(builder, text + "   <style=FieldLabel>Category</style> " + ScenePatcherUi.Literal(listed), "Category", listed + "\n" + CategoryTip, ScenePatcherUi.LineHeight);
        }

        // The category and kind the outliner lists the object under; the state line keeps the family.
        string ListedCategory() => OutlinerGrouping.ListedLine(host.Scan.Inventory?.Entries, host.Selected);
        const string CategoryTip = "The category and kind of this object's outliner row.";
        void DrawCategory(UIPanelBuilder builder) {
            var listed = ListedCategory();
            if (listed != null) ui.Line(builder, "<style=FieldLabel>Category</style> " + ScenePatcherUi.Literal(listed), "Category", listed + "\n" + CategoryTip, ScenePatcherUi.LineHeight);
        }

        void DrawTeleportName(UIPanelBuilder builder) {
            var selected = host.Selected;
            var identity = selected.Identity;
            if (teleportNameFor == null || !TargetIdentity.SameObject(teleportNameFor, identity)) { teleportNameFor = identity; teleportNameEntry = TeleportNameField.Value(selected); }
            var block = host.Editor.Attachment != null && !host.Editor.Attachment.Session.IsModObject(identity) ? TeleportNameField.OtherMod : host.Blocks.EditBlock();
            ui.FieldLabel(builder, TeleportNameField.Label);
            builder.HStack(row => {
                if (block != null) ui.Line(row, ScenePatcherUi.Literal(TeleportNameField.Value(selected)), TeleportNameField.Label, block, 30).FlexibleWidth();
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
                    if (refusal != null) { host.Feedback.Refuse(TeleportNamePlace, SetTeleportNameAction, refusal); return; }
                    host.Edits.Edit(TeleportNamePlace, SetTeleportNameAction, (session, inspection) => session.SetTeleportName(identity, entered, inspection));
                });
                ui.FitButton(set, TeleportNameField.SetLabel);
                set.Inactive(block != null).Tooltip(TeleportNameField.SetLabel, CommandBand.Tooltip(TeleportNameField.SetTip, block));
            });
            if (TeleportNameField.Note(selected) is string note) ui.PlainLabel(builder, note);
        }

        // "Part of: <group>" or "Separate part" for the inspected object and its group's path; both null when it stands alone.
        internal (string PartOf, string GroupPath) PartLine() {
            var selected = host.Selected;
            if (selected == null) return (null, null);
            var groupPath = OutlinerGrouping.GroupPathOf(host.Scan.Inventory?.Entries, selected);
            // A separate part shows Separate part and Select group only for a listed group that still stands.
            var partOf = groupPath != null || selected.SeparatePart && OutlinerGrouping.ShowsSeparateGroup(host.Scan.Inventory?.Entries, selected) ? InventoryPresentationState.PartOf(selected, groupPath) : null;
            // A crossing's parts lie under its controller or crossing object, which near the crossing has no mark to click.
            var crossing = partOf == null ? CrossingOfSelected() : null;
            if (crossing != null) { partOf = InventoryPresentationState.PartOf(selected, crossing.Label); groupPath = crossing.Path; }
            return (partOf, groupPath);
        }

        void DrawObject(UIPanelBuilder builder) {
            var selected = host.Selected;
            DrawOrigin(builder);
            DrawCategory(builder);
            var (partOf, groupPath) = PartLine();
            if (partOf != null) {
                // The group name wraps above its button, so a long name stays readable at the default width.
                var partLine = ScenePatcherUi.WrappedLine(builder, ScenePatcherUi.Literal(partOf));
                if (!String.IsNullOrEmpty(groupPath)) partLine.Tooltip("Group", groupPath);
                ui.HRow(builder, row => ui.ActButton(row, SelectGroupAct()), spacer: true);
            }
            if (selected.InspectionOnly != null) { ui.Section(builder, "Inspection only"); ui.PlainLabel(builder, selected.InspectionOnly); }
            ui.Section(builder, "Detected problems");
            if (host.Scan.Inventory == null || host.Scan.Inventory.IsStale || host.Definitions.Stale) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, CommandBand.StaleProblems));
            if (selected.Problems.Count == 0) {
                var offersRepair = CommandBand.OffersDuplicateRepair(selected.Identity.Structure, selected.DuplicateMarkerId);
                if (offersRepair) ui.PlainLabel(builder, CommandBand.NoDetectedProblems(true)); else ui.Line(builder, CommandBand.NoDetectedProblems(false), null, null);
            }
            var repaired = selected.Problems.Count != 0 ? host.MarkerIds.RepairedMarkerId() : null;
            foreach (var problem in selected.ProblemDetails)
                builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, CommandBand.ProblemText(problem, repaired, selected.MarkerLocation?.Segment)));
            if (selected.Problems.Count != 0) host.Guided.DrawProblemTasks(builder);
            host.MarkerIds.DrawDuplicateIdTasks(builder);
            if (selected.Information.Count != 0) { ui.Section(builder, "Information"); foreach (var line in selected.Information) ui.PlainLabel(builder, ScenePatcherUi.Breakable(line)); }
            if (selected.Notes.Count != 0) { ui.Section(builder, "Inspection notes"); foreach (var note in selected.Notes) ui.PlainLabel(builder, ScenePatcherUi.Breakable(note)); }
            if (selected.InspectionOnly == null && SceneObjectRules.InFamilies(selected.Family)) {
                ui.Section(builder, "Use in the game");
                ui.PlainLabel(builder, CommandBand.UseInGame(selected, selected.GroupPath != null ? InventoryPresentationState.GroupOf(host.Scan.Inventory, selected) : null, host.Scan.Inventory?.IsStale == true, OutlinerGrouping.StandsAlone(host.Scan.Inventory?.Entries, selected),
                    host.Scan.Inventory == null ? null : OutlinerGrouping.ListedClass(host.Scan.Inventory.Entries, selected).Category));
            }
            if (TeleportNameField.Shows(selected)) DrawTeleportName(builder);
            if (selected.Family == SpawnPoints.Family) {
                ui.Section(builder, "Use in the game");
                foreach (var use in SpawnPoints.Uses(selected.Bindings, SpawnPointFamily.NativeSpawnCount(), SpawnPoints.Rank(selected, host.Scan.Inventory?.Entries))) ui.PlainLabel(builder, use);
            }
            if (selected.FamilyId == FamilyId.BridgeConstruction) {
                ui.Section(builder, "Use in the game");
                ui.PlainLabel(builder, "This controller uses its construction segments' state to show or hide the objects it lists, such as bridge steel and abutments.");
                ui.PlainLabel(builder, "If you rebuild the track, set the construction segments again on the Connections tab.");
            }
            ui.Section(builder, "State");
            if (HoldWarning is string warning) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, warning));
            ui.Field(builder, "Enabled", EnabledText()).Tooltip("Enabled", "Whether this object is active in the scene.");
            if (FollowsGroup) ui.Field(builder, "Track group", CommandBand.TrackGroup(host.Kind.Editable));
            ui.FieldLabel(builder, "Supported edits");
            foreach (var line in SupportedEdits.Lines(InspectedEdits())) ui.PlainLabel(builder, line);
            if (host.Kind.IsRefusedEquipment)
                ui.ActionRow(builder, new[] { ScenePatcherUi.Slot("Why this equipment cannot be edited", "Open the guide's refusal reasons in your browser.", null, () => GuideLinks.Open(GuideLinks.EquipmentRefusal)) }, null);
            if (selected.Family == StarterPlacements.Family) {
                ui.Section(builder, "Used by");
                var readers = selected.Bindings.Where(IsReader).ToArray();
                if (readers.Length == 0) ui.Line(builder, "No active setup", null, null);
                foreach (var line in readers) ui.PlainLabel(builder, line.Substring("Read by ".Length));
            }
            ui.Section(builder, "Identity");
            ui.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.Target(selected.Identity, ReferenceReadout.Current(ReferenceStatus.Observed, host.Scan.Inventory?.IsStale == true))));
            ui.Field(builder, "Structure", selected.Identity.Structure ?? "None");
            if (selected.Identity.PadMarkerId != null)
                ui.Field(builder, "Pad marker ID", ReferenceReadout.Id(ReferenceKind.Marker, selected.Identity.PadMarkerId, ReferenceReadout.Current(ReferenceStatus.Observed, host.Scan.Inventory?.IsStale == true), captionNamesKind: true))
                    .Tooltip("Pad marker ID", "The marker ID of this crossing's pad. Other crossbucks share this path, so the scene patch file names this crossbuck by its path and this ID.");
            if (selected.Identity.MarkerId != null)
                ui.Field(builder, CommandBand.KeyMarkerIdField, ReferenceReadout.Id(ReferenceKind.Marker, selected.Identity.MarkerId, ReferenceReadout.Current(ReferenceStatus.Observed, host.Scan.Inventory?.IsStale == true), captionNamesKind: true)).Tooltip(CommandBand.KeyMarkerIdField, CommandBand.KeyMarkerIdTooltip);
            if (selected.Identity.MapPosition != null)
                ui.Field(builder, CommandBand.KeyPositionField, CommandBand.KeyPosition(selected.Identity.MapPosition)).Tooltip(CommandBand.KeyPositionField, CommandBand.KeyPositionTooltip);
            ui.DisclosureSection(builder, "Dependencies", dependenciesLong, () => dependenciesLong = !dependenciesLong);
            if (selected.Dependencies.Count == 0 && selected.DependencyReferences.Count == 0 && selected.HierarchyDependencies.Count == 0) ui.Line(builder, "None observed", null, null);
            if (selected.MarkerIdNote != null) ui.PlainLabel(builder, ScenePatcherUi.Breakable(selected.MarkerIdNote));
            foreach (var reference in selected.DependencyReferences) ui.ReferenceField(builder, reference);
            foreach (var line in selected.Dependencies) ui.PlainLabel(builder, ScenePatcherUi.Breakable(line));
            foreach (var line in HierarchyReference.Describe(selected.HierarchyDependencies, selected.Identity, !dependenciesLong, host.Scan.Inventory?.IsStale == true)) ui.PlainLabel(builder, ScenePatcherUi.Breakable(line));
            ui.DisclosureSection(builder, "Runtime state", runtimeLong, () => runtimeLong = !runtimeLong);
            if (selected.RuntimeState.Count == 0 && selected.RuntimeReferences.Count == 0) ui.Line(builder, "None observed", null, null);
            foreach (var line in selected.RuntimeState) ui.PlainLabel(builder, ScenePatcherUi.Breakable(line));
            foreach (var line in HierarchyReference.Describe(selected.RuntimeReferences, selected.Identity, !runtimeLong, host.Scan.Inventory?.IsStale == true)) ui.PlainLabel(builder, ScenePatcherUi.Breakable(line));
        }

        OutlinerGrouping.CrossingHolder CrossingOfSelected() =>
            OutlinerGrouping.GroupPathOf(host.Scan.Inventory?.Entries, host.Selected) != null || SelectedSeparateFromGroup ? null : OutlinerGrouping.CrossingOf(host.Scan.Inventory?.Entries, host.Selected);
        // A separate part goes back only to a listed group that still stands.
        bool SelectedSeparateFromGroup => host.Selected?.SeparatePart == true && OutlinerGrouping.ShowsSeparateGroup(host.Scan.Inventory?.Entries, host.Selected);
        // True for a part of a group, a separate part of a standing group and a part of a crossing: each has a group to go back to.
        internal bool SelectedHasGroup => OutlinerGrouping.GroupPathOf(host.Scan.Inventory?.Entries, host.Selected) != null || SelectedSeparateFromGroup || CrossingOfSelected() != null;
        internal UiAct SelectGroupAct() {
            if (CrossingOfSelected() != null)
                return ScenePatcherUi.Slot("Select group", CommandBand.SelectGroupTip, null, () => {
                    var crossing = CrossingOfSelected();
                    if (crossing?.Row != null) InspectHolder(crossing.Row);
                    else if (crossing != null) host.Outliner.SelectCrossingNode(crossing.NodeKey, crossing.Node);
                });
            return ScenePatcherUi.Slot("Select group", CommandBand.SelectGroupTip,
                InventoryPresentationState.SelectableGroupOf(host.Scan.Inventory, host.Selected) == null ? "this part's group isn't in the inventory. " + WindowGuidance.ClickRefresh : null,
                () => InspectHolder(InventoryPresentationState.SelectableGroupOf(host.Scan.Inventory, host.Selected)));
        }

        void InspectHolder(SceneObservation entry) {
            if (entry == null || !host.InventoryPresentation.CanSelect(host.Scan.Inventory, entry)) return;
            host.CrossingConnections.LeaveCircuitEditor(() => {
                host.PlacementGizmo.Cancel(); host.Snapping.Clear();
                host.Selected = host.InventoryPresentation.CurrentSelection(host.Scan.Inventory, entry);
                host.Fields.ReadPlacement();
            });
        }

        internal string EnabledText() {
            var own = OwnActivity(host.Selected);
            var switchedOff = host.Selected.Handle is GameObject shown && GroupWorld.OffThroughProgression(shown);
            return own ? (switchedOff ? CommandBand.SwitchedOffByGame : host.Selected.Active ? "Yes" : "Yes (a parent is inactive)") : "No";
        }
        internal static bool IsReader(string line) => line.StartsWith(StarterPlacements.ReaderPrefix, StringComparison.Ordinal);

        // Checked about twice a second: a resolve walks the loaded objects at the path.
        object sharedOf; int sharedFrame = -100; Refusal shared;
        Refusal SharedTarget(SceneObservation selected) {
            if (ReferenceEquals(sharedOf, selected) && Time.frameCount < sharedFrame + 30) return shared;
            sharedOf = selected; sharedFrame = Time.frameCount;
            try {
                var count = host.World.Capabilities?.Matching(selected.Identity).Count ?? 1;
                shared = count > 1 ? new Refusal(RefusalCode.SharedPath, TargetResolution.InspectedShared(selected.Identity, count).TrimEnd('.')) : null;
            } catch { shared = null; }
            return shared;
        }

        internal IReadOnlyList<SupportedEdits.Edit> InspectedEdits() {
            var selected = host.Selected;
            if (selected == null) return Array.Empty<SupportedEdits.Edit>();
            var target = selected.Handle as GameObject;
            var editable = host.Kind.Editable;
            var live = new SupportedEdits.Live {
                Present = selected.Handle is GameObject, Enabled = OwnActivity(selected), HoldsConstructionSegments = host.Kind.HoldsConstructionSegments,
                StartersError = NativeSceneObjects.StartersError,
            };
            live.DuplicateReason = DuplicatePanel.RuleRefusal(selected);
            if (editable && target != null) live.SharedTarget = SharedTarget(selected);
            if (editable && target != null) {
                live.ActivitySwitched = selected.GroupPath != null || selected.FamilyId.IsSceneObjectGroup() ? GroupWorld.ActivityProblemRefusal(target) : host.Kind.IsEquipment ? CrossingDeviceWorld.ActivityProblemRefusal(target) : null;
                live.DisableProblem = GroupWorld.DisableProblemRefusal(target);
            }
            if (target != null) {
                if (CommandBand.EditsCoverage(selected.Identity))
                    live.WholeMoveReason = host.World.CrossingCoverageScene?.MovesSetup == true ? null : new Refusal(RefusalCode.GameBuild);
                else if (selected.Identity.Structure == CrossingObjectScene.Structure)
                    live.WholeMoveReason = host.World.CrossingObjectScene?.MovesCrossing == true ? null : new Refusal(RefusalCode.GameBuild);
            }
            if (CommandBand.EditsCoverage(selected.Identity) && host.Editor.Attachment != null) {
                ReadCrossingBell(selected.Identity, out var bellProblem);
                live.BellSoundReason = bellProblem;
            }
            if (host.MarkerIds.SupportsReplacementId) {
                var reading = host.MarkerIds.ReadSharers();
                live.MarkerIdReason = CommandBand.MarkerIdUnavailableRefusal(selected.Family, true, reading.Underlying, reading.Sharers.Count, host.MarkerIds.HasMarkerIdValue(selected.Identity));
            }
            return SupportedEdits.Of(selected, live);
        }

        internal string EditUnavailable(string edit) => SupportedEdits.ReasonOf(InspectedEdits(), edit);

        internal void DrawPlacement(UIPanelBuilder builder) {
            if (host.Kind.IsPad) {
                ui.PlainLabel(builder, "The track binding places this pad. Use the Connections tab to move it along the track.");
                return;
            }
            var selected = host.Selected;
            var edits = InspectedEdits();
            var moveBlock = SupportedEdits.ReasonOf(edits, SupportedEdits.Move);
            if (moveBlock != null) placementMode = CommandBand.NumericMode;
            if (selected.Family == StarterPlacements.Family) {
                var point = host.Starter.TrackPoint();
                ui.Field(builder, "Track point", point == null ? "None: " + (host.Starter.FocusUnavailable() ?? StarterPlacements.NoTrackPoint) : String.Join(", ", point.Select(CommandBand.Number)))
                    .Tooltip("Track point", "Where the start setup places the front of this marker's car cut, in map coordinates. Focus goes here.");
            }
            var groupCenter = host.GroupPiece.Inspected(selected) != null;
            string Caption(int group) => group == 0 ? CommandBand.PositionCaption(groupCenter) : CommandBand.PlacementGroups[group];
            string ValueTip(int group) => group != 0 ? "Rotation in degrees" : groupCenter ? CommandBand.GroupCenterTip : "Map coordinates";
            var refusal = SupportedEdits.WholeMoveRefusal(selected, moveBlock);
            if (refusal != null) {
                ui.PlainLabel(builder, refusal);
                for (var group = 0; group < 2; group++) {
                    builder.Spacer(6f);
                    ui.ValueRow(builder, Caption(group), CommandBand.PlacementUnits[group], CommandBand.Axes, host.Fields.Placement, group * 3, moveBlock, null, column => true);
                }
                return;
            }
            var tips = new[] { "Enter a position in map coordinates and a rotation in degrees.", "Drag the native map editor's Move or Rotate gizmo in the world.",
                "Move the object once onto a chosen track or endpoint.", "Keep the object's placement relative to a chosen track or endpoint." };
            builder.AddSegmentedControlCompact(segments => {
                foreach (var i in SupportedEdits.PlacementModes(selected)) {
                    var mode = i;
                    var modeBlock = SupportedEdits.ModeBlock(edits, i, !host.Kind.IsRefusedEquipment);
                    segments.AddSegment(PlacementModes[i], placementMode == i, ui.Presentation.Action(() => { if (modeBlock == null) host.Snapping.ChangePlacementMode(mode); }))
                        .Inactive(modeBlock != null).Tooltip(PlacementModes[i], CommandBand.ModeTip(i, tips[i], modeBlock, moveBlock ?? host.Blocks.EditBlock()));
                }
            }, true);
            var block = moveBlock ?? host.Blocks.EditBlock();
            if (placementMode == 0) {
                for (var group = 0; group < 2; group++) {
                    if (group != 0) builder.Spacer(6f);
                    ui.ValueRow(builder, Caption(group), CommandBand.PlacementUnits[group], CommandBand.Axes, host.Fields.Placement, group * 3, block, ValueTip(group), column => true);
                }
            } else if (placementMode == 1) {
                builder.AddSegmentedControlCompact(tools => {
                    foreach (var tool in new[] { global::UI.Gizmos.TransformGizmoMode.Move, global::UI.Gizmos.TransformGizmoMode.Rotate }) {
                        var chosen = tool; var name = tool == global::UI.Gizmos.TransformGizmoMode.Move ? "Move" : "Rotate";
                        var toolBlock = ChoiceBlock;
                        tools.AddSegment(name, gizmoTool == tool, ui.Presentation.Action(() => {
                            if (host.Input.Selection?.Pending != null || toolBlock != null) return;
                            gizmoTool = chosen; host.PlacementGizmo.Controller?.SetMode(chosen); WorldInputHooks.PlacementAction();
                        })).Inactive(toolBlock != null).Tooltip(name, CommandBand.Tooltip(tool == global::UI.Gizmos.TransformGizmoMode.Move ? "Drag the native map editor's Move gizmo in the world." : "Drag the native map editor's Rotate gizmo in the world.", toolBlock));
                    }
                }, true);
                var live = new TMP_Text[2];
                for (var group = 0; group < 2; group++) {
                    if (group != 0) builder.Spacer(6f);
                    live[group] = ui.ValueRow(builder, Caption(group), CommandBand.PlacementUnits[group], CommandBand.Axes, host.Fields.Placement, group * 3, "The current placement updates as you drag the gizmo.", null, column => true);
                }
                gizmoPlacement = live;
                ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + ScenePatcherUi.Literal(block ?? ChoiceBlock ?? (host.PlacementGizmo.Controller?.Shown == true ? host.PlacementGizmo.Controller.State : "The gizmo appears on the object in the world.")) + "</style>");
            } else if (placementMode == 2) {
                var offered = host.Snapping.Choosing && host.Input.Selection?.Pending != null ? host.Input.Selection.Find(host.Input.Selection.Pending.Candidate) : null;
                ui.Field(builder, "Target", host.Snapping.Prepared != null ? ReferenceReadout.Selection(host.Snapping.Prepared.Identity, ReferenceStatus.Observed)
                    : offered != null ? "Candidate: " + ReferenceReadout.Selection(offered.Choice.Identity, ReferenceStatus.Observed) : "None");
                ui.Field(builder, "Position", host.Snapping.Prepared == null ? "None" : String.Join(", ", host.Snapping.Prepared.Placement.Position.Select(CommandBand.Number)));
                ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + (host.Snapping.Prepared != null ? "Click Apply to move the object to this position."
                    : offered != null ? "Click Confirm to select this candidate, then click Apply to move the object."
                    : host.Snapping.Choosing ? "Select a track or endpoint in the world."
                    : "Click Track or Node and select it in the world. Click Confirm, then Apply.") + "</style>");
            } else {
                FollowingPlacement following = null;
                if (block == null && host.World.TrackPoses != null) try { following = host.Editor.Attachment.Session.FollowingOf(selected.Identity); } catch { }
                var picked = FollowTarget();
                if (following != null) {
                    ui.Field(builder, "Following", ScenePatcherUi.Breakable(ReferenceReadout.FollowAnchor(following.Anchor, NativeTrackPoses.FollowAnchorStatus(following.Anchor))));
                    ui.Field(builder, "Offset", String.Join(", ", following.Offset.Select(CommandBand.Number)));
                }
                if (picked != null) ui.Field(builder, "Picked", ScenePatcherUi.Breakable(ReferenceReadout.Selection(picked.Identity, ReferenceStatus.Observed)));
                if (following == null && picked == null) ui.Field(builder, "Following", "Nothing");
                ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + (picked != null ? "Click Start to keep the object's placement relative to the selected track or endpoint."
                    : following != null ? "Click Stop to end following, or click Track or Node to select a new follow anchor."
                    : "Click Track or Node and select it in the world. Click Confirm, then Start.") + "</style>");
            }
        }

        ConfirmedSelection ConfirmedForInspected => host.Input.Selection?.ConfirmedFor(host.Selected) == true ? host.Input.Selection.Confirmed : null;
        ConfirmedSelection FollowTarget() {
            var confirmed = host.Input.Selection?.Confirmed;
            return confirmed != null && host.Selected != null && confirmed.Identity.Kind != SelectionKind.SceneObject &&
                (confirmed.Source == null || confirmed.Source.Equals(SelectionIdentity.SceneObject(host.Selected.Identity))) ? confirmed : null;
        }

        string ReadCrossingBell(TargetIdentity identity, out Refusal problem) {
            try {
                var sound = host.Editor.Attachment.Session.CrossingBell(identity);
                problem = sound == null ? new Refusal(RefusalCode.GameBuild) : null;
                return sound;
            } catch (Exception e) {
                var code = Refusal.CodeOf(e);
                problem = new Refusal(code != RefusalCode.None ? code : RefusalCode.State, PatcherLog.Reason(e, useBaseException: true));
                return null;
            }
        }

        internal void DrawCrossingBell(UIPanelBuilder builder) {
            ui.Section(builder, BellSound);
            var identity = host.Selected.Identity;
            var block = host.Blocks.EditBlock();
            string current = null;
            IReadOnlyList<CrossingBellOption> options = Array.Empty<CrossingBellOption>();
            if (host.Editor.Attachment != null) {
                current = ReadCrossingBell(identity, out var problem);
                block = block ?? EditReasons.Short(problem);
                if (current != null) {
                    try { options = host.Editor.Attachment.Session.CrossingBellOptions(identity); }
                    catch (Exception e) { block = block ?? EditReasons.Message(Refusal.CodeOf(e), PatcherLog.Reason(e, useBaseException: true)); }
                }
            }
            if (options.Count == 0) block = block ?? EditReasons.GameBuild;
            var names = options.ToLookup(option => option.Name, StringComparer.OrdinalIgnoreCase);
            var labels = options.Select(option => BellOptionLabel(option, names[option.Name].Count() > 1)).ToList();
            var currentIndex = options.ToList().FindIndex(option => option.Identifier == current);
            var recorded = current == CrossingBellChoice.Default ? host.Editor.Attachment?.Session.RecordedCrossingBell(identity) : null;
            if (recorded != null && recorded != current) { currentIndex = labels.Count; labels.Add("Default (saved sound unavailable)"); }
            else if (currentIndex < 0) { currentIndex = labels.Count; labels.Add(current == CrossingBellChoice.None ? "None" : current == CrossingBellChoice.Default ? "Default" : current ?? "Unavailable"); }
            var picker = builder.AddDropdown(labels, currentIndex, index => {
                if (index >= options.Count || index == currentIndex) return;
                ui.Presentation.Action(() => host.Edits.Edit(BellSound, SupportedEdits.BellSound,
                    (session, inspection) => session.SetCrossingBell(identity, options[index].Identifier, inspection)))();
            }).Tooltip(BellSound, CommandBand.Tooltip(BellSoundTip, block));
            var dropdown = picker.GetComponent<TMP_Dropdown>();
            dropdown.interactable = block == null;
            dropdown.captionText.richText = dropdown.itemText.richText = false;
            dropdown.onValueChanged.AddListener(_ => dropdown.SetValueWithoutNotify(currentIndex));
        }

        static string BellOptionLabel(CrossingBellOption option, bool sharedName) =>
            sharedName && option.Identifier != CrossingBellChoice.None && option.Identifier != CrossingBellChoice.Default
                ? option.Name + " (" + option.Identifier + ")" : option.Name;

        internal string BindingUnavailable() => EditUnavailable(SupportedEdits.Binding) ?? CommandBand.NoTrackBinding;
        internal bool HoldsBinding => SupportedEdits.HoldsBinding(host.Selected?.Family);
        internal string CoveragePickBlock => ChoiceBlock ?? host.Blocks.EditBlock() ?? (host.Input.Selection == null ? "World selection is unavailable." : null);

        void DrawConnections(UIPanelBuilder builder) {
            var selected = host.Selected;
            if (host.Kind.IsStarter) { DrawStarterLocation(builder); return; }
            if (host.Kind.HoldsConstructionSegments) { DrawConstructionSegments(builder); return; }
            if (CommandBand.EditsCoverage(selected.Identity)) { host.CrossingConnections.Draw(builder); return; }
            var pad = selected.Identity.Structure == CrossingPadScene.Structure;
            var marker = pad || selected.Identity.Structure == TrackMarkerScene.Structure || selected.Identity.Structure == MilepostScene.Structure;
            var block = marker ? host.Blocks.EditBlock() : BindingUnavailable();
            if (HoldsBinding) {
                ui.Section(builder, "Replacement targets");
                ReplacementRow(builder);
                ui.Section(builder, pad ? "Crossing pad binding" : "Track binding");
                var locationTip = pad
                    ? "Click Set to rebuild the visible pad at the entered track location. The scene object's position stays the same. Enter a or b in End. Enter the distance from that end in meters. The patcher saves the distance from end a. You can also drag the gizmo to move the pad along the segment."
                    : "The marker's registered track location. Enter a or b in End. Changing the binding leaves the object in place.";
                ui.ValueRow(builder, "Track location", "m", new[] { "Segment", "End", "Distance" }, host.Fields.Binding, 0, block,
                    locationTip, column => column == 2, pad ? SegmentLengthLabel : (Action<UIPanelBuilder>)null);
                if (pad) host.PadBinding.SetPadEndNote(ui.Line(builder, "<style=Footnote>" + ScenePatcherUi.Literal(host.PadBinding.PadEndNoteNow()) + "</style>", null, null).GetComponentInChildren<TMP_Text>(true));
                if (pad && host.PadBinding.Shown) ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + ScenePatcherUi.Literal(CommandBand.PadGizmoState(false)) + "</style>");
                ui.DrawBindingProposal(builder, host.Fields.Binding, block);
                ui.CurrentMarkerBinding(builder, pad ? "Track binding" : null);
            }
            if (pad) DrawPadLength(builder);
            if (marker) host.MarkerIds.Draw(builder);
            var others = selected.Bindings.Where(line => !line.StartsWith("Marker", StringComparison.Ordinal) && !IsReader(line));
            ui.ObservedBindings(builder, selected.ConnectionReferences, others, showNoneIfEmpty: true,
                beforeReferences: !HoldsBinding && selected.MarkerId != null ? (Action)(() => ui.CurrentMarkerBinding(builder, "Track binding")) : null);
        }

        void DrawPadLength(UIPanelBuilder builder) {
            var identity = host.Selected.Identity;
            var block = host.Blocks.EditBlock() ?? EditUnavailable(SupportedEdits.PadLength);
            var canClear = false;
            if (block == null) try { canClear = host.Editor.Attachment.Session.HasPadLength(identity); } catch { }
            ui.ValueRow(builder, PadLengthPlace, "m", new[] { "Length" }, host.Fields.PadLength, 0, block,
                "The total length of the pad along the track. Changing it rebuilds the pad at its track location.", _ => true, fieldWidth: 88, valueActions: new[] {
                    ScenePatcherUi.Slot("Set length", "Rebuild the pad with this length.", block, () => SetPadLength(identity)),
                    ScenePatcherUi.Slot("Clear length", "Restore the pad's length without this mod's setting.",
                        block ?? (canClear ? null : "This mod doesn't set a length for this pad."),
                        () => host.Edits.Edit(PadLengthPlace, "Clear pad length", (session, inspection) => session.SetPadLength(identity, null, inspection), submitted: host.Fields.PadLength)) });
        }

        void SetPadLength(TargetIdentity identity) {
            if (!CommandBand.Entered(host.Fields.PadLength[0], host.Selected.PadLength ?? Double.NaN, out var length)) {
                host.Feedback.Refuse(PadLengthPlace, "Set pad length", CrossingPadScene.InvalidLength);
                return;
            }
            host.Edits.Edit(PadLengthPlace, "Set pad length", (session, inspection) => session.SetPadLength(identity, length, inspection), submitted: host.Fields.PadLength);
        }

        internal UiAct[] ReplacementActs() {
            var selected = host.Selected;
            if (host.Kind.IsStarter) {
                var busy = host.Blocks.EditBlock() ?? (host.Input.Selection == null ? "World selection is unavailable." : ChoiceBlock);
                return new[] { ScenePatcherUi.Slot("Segment", "Click the track where the front of the car cut belongs and confirm the segment. The fields take the segment and the distance of the click from end a.", busy, () => host.Choice.Begin(SelectionKind.TrackSegment, selected), "Place on a segment") };
            }
            if (host.Kind.HoldsConstructionSegments) {
                var busy = host.Blocks.EditBlock() ?? (host.Input.Selection == null ? "World selection is unavailable." : ChoiceBlock);
                return new[] { ScenePatcherUi.Slot("Segment", "Select a track segment in the world and click Confirm. Click Picked to add it to the construction segments that control which bridge parts the game shows.", busy, () => host.Choice.Begin(SelectionKind.TrackSegment, selected, trackPurpose: TrackPickPurpose.ConstructionBinding), "Replacement segment") };
            }
            var marker = selected.Identity.Structure == CrossingPadScene.Structure || selected.Identity.Structure == TrackMarkerScene.Structure || selected.Identity.Structure == MilepostScene.Structure;
            var reason = selected.FamilyId == FamilyId.StarterPlacement ? "Set this marker's track location with Set track location."
                : !marker ? (HoldsBinding ? BindingUnavailable() : "This object doesn't take a track binding. Replacement targets are only for crossing pads, track markers, and mileposts.") : host.Input.Selection == null ? "World selection is unavailable." : ChoiceBlock;
            // A crossing pad is bound only to track, so no scene object can stand in for its binding.
            var pad = selected.Identity.Structure == CrossingPadScene.Structure;
            return new[] {
                pad ? ScenePatcherUi.Empty : ScenePatcherUi.Slot("Object", "Select a replacement object in the world and click Confirm.", reason, () => host.Choice.Begin(SelectionKind.SceneObject, selected), "Replacement object"),
                ScenePatcherUi.Slot("Segment", "Select a track segment in the world and click Confirm.", reason, () => host.Choice.Begin(SelectionKind.TrackSegment, selected, trackPurpose: marker ? TrackPickPurpose.MarkerBinding : TrackPickPurpose.Other), "Replacement segment"),
                ScenePatcherUi.Slot("Node", "Select a track node in the world and click Confirm.", reason, () => host.Choice.Begin(SelectionKind.TrackNode, selected), "Replacement node")
            }.Where(act => act.Label != null).ToArray();
        }

        void ReplacementRow(UIPanelBuilder builder) => ui.ActionRow(builder, ReplacementActs(), null);

        void DrawConstructionSegments(UIPanelBuilder builder) {
            var block = host.Blocks.EditBlock();
            ui.Section(builder, "Replacement targets");
            ReplacementRow(builder);
            ui.Section(builder, "Construction segments");
            ui.PlainLabel(builder, CommandBand.ConstructionSegmentsEffect);
            ui.ValueRow(builder, "Segments", null, new[] { "IDs" }, host.Fields.Segments, 0, block,
                "The game uses these segments' construction state to show or hide bridge parts. Enter segment IDs separated by commas and click Set. The bridge stays in place.", column => false);
            ui.ObservedBindings(builder, host.Selected.ConnectionReferences, host.Selected.Bindings.Where(line => !IsReader(line)), showNoneIfEmpty: true);
        }

        void ApplySegments() {
            var identity = host.Selected.Identity;
            var ids = CommandBand.SegmentIds(host.Fields.Segments[0]);
            if (ids.Count == 0) { host.Feedback.Refuse(FeedbackPlace.Segments, "Construction segments", "the segment ID list is empty. Enter at least one segment ID."); return; }
            host.Edits.Edit(FeedbackPlace.Segments, "Construction segments", (current, inspection) => current.SetConstructionSegments(identity, ids, inspection), true, submitted: host.Fields.Segments);
        }

        bool HasBindingValue(TargetIdentity identity) { try { return host.Editor.Attachment != null && identity != null && host.Editor.Attachment.Session.HasTrackBinding(identity); } catch { return false; } }
        bool HasSegmentValue(TargetIdentity identity) { try { return host.Editor.Attachment != null && identity != null && host.Editor.Attachment.Session.HasConstructionSegments(identity); } catch { return false; } }
        bool HasStarterTrack(TargetIdentity identity) { try { return host.Editor.Attachment != null && identity != null && host.Editor.Attachment.Session.HasStarterTrack(identity); } catch { return false; } }
        bool HasActivityValue(TargetIdentity identity) { try { return host.Editor.Attachment != null && identity != null && host.Editor.Attachment.Session.HasActivityValue(identity); } catch { return false; } }

        void DrawStarterLocation(UIPanelBuilder builder) {
            var selected = host.Selected;
            var block = host.Blocks.EditBlock();
            ui.Section(builder, "Place on the track");
            ReplacementRow(builder);
            ui.Section(builder, "Track location");
            ui.ValueRow(builder, "Track location", "m", new[] { "Segment", "End", "Distance" }, host.Fields.Binding, 0, block,
                "The front of the car cut starts at this track location. The cut extends toward the end you enter (a or b). When you click Set, the patcher uses the game's placement rule to check this cut with the setup's other cuts.", column => column == 2);
            ui.DrawBindingProposal(builder, host.Fields.Binding, block);
            ui.CurrentMarkerBinding(builder, "Current track location");
            foreach (var reference in selected.ConnectionReferences) ui.ReferenceField(builder, reference);
            host.MarkerIds.Draw(builder);
            var readers = selected.Bindings.Where(IsReader).ToArray();
            ui.Section(builder, "Starting cars");
            var wreckBlock = EditUnavailable(SupportedEdits.Wreck) ?? block;
            var identity = selected.Identity;
            var wreckRow = builder.HStack(row => {
                row.AddToggle(() => host.Starter.Wreck() == true, value => host.Edits.Edit(FeedbackPlace.Wreck, CommandBand.WreckAction(value), (current, inspection) => current.SetStarterWreck(identity, value, inspection)), wreckBlock == null);
                row.AddLabel("Start derailed");
            }).Height(ScenePatcherUi.RowHeight);
            if (wreckBlock != null) foreach (var text in wreckRow.GetComponentsInChildren<TMP_Text>(true)) text.alpha = CommandBand.InactiveAlpha;
            wreckRow.Tooltip("Start derailed", CommandBand.Tooltip("Start this car cut derailed. To remove the mod's value, choose the setting the car cut has without this mod.", wreckBlock));
            ui.Section(builder, "Used by");
            if (readers.Length == 0) ui.Line(builder, "No active setup", null, null);
            foreach (var line in readers) ui.PlainLabel(builder, line.Substring("Read by ".Length));
        }

        void DrawChanges(UIPanelBuilder builder) {
            var selected = host.Selected;
            ui.Section(builder, "This mod");
            var changed = IsChanged(selected);
            var shownFailure = FailureOf(selected);
            ui.FieldMarkup(builder, "Object", ChangesBadge(changed, shownFailure)).Tooltip("Object state", ChangesStateTip);
            // An unchanged part still lists the modification of the group it moves with.
            if (host.Editor.Attachment != null) {
                IReadOnlyList<string> lines = null;
                try { lines = InventoryPresentationState.ChangeLines(host.Editor.Attachment.Session, host.Scan.Inventory?.Entries, selected, host.GroupPiece.Inspected(selected) != null); } catch { }
                if (lines != null) foreach (var line in lines) ui.PlainLabel(builder, ScenePatcherUi.Breakable(line));
            }
            if (!HasTerrain) return;
            ui.Section(builder, "Terrain");
            var text = TerrainLine(out var failed);
            if (failed) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, text)); else ui.PlainLabel(builder, text);
        }

        internal string TerrainLine(out bool failed) {
            var problem = (string)null;
            var output = host.Editor.Attachment == null || !host.Kind.Editable ? DependentOutput.None : host.InspectedOutput.Of(host.Editor.Attachment.Session, host.Selected, out problem);
            failed = problem != null;
            var own = CommandBand.Terrain(problem, output.Error, output.Settled, TerrainOutputs.JoinItems(output.Completed), TerrainOutputs.JoinItems(output.Outstanding), output.Completed.Count != 0);
            if (problem != null || output.Error != null || output.Completed.Count != 0 || output.Outstanding.Count != 0 || host.Selected.GroupPath == null) return own;
            var group = InventoryPresentationState.GroupOf(host.Scan.Inventory, host.Selected);
            if (group == null || host.Editor.Attachment == null) return own;
            var groupProblem = (string)null;
            var held = inspectedGroupOutput.Of(host.Editor.Attachment.Session, group, out groupProblem);
            if (groupProblem != null || (held.Error == null && held.Completed.Count == 0 && held.Outstanding.Count == 0)) return own;
            var text = CommandBand.Terrain(null, held.Error, held.Settled, TerrainOutputs.JoinItems(held.Completed), TerrainOutputs.JoinItems(held.Outstanding), held.Completed.Count != 0);
            return CommandBand.GroupTerrain(ReferenceReadout.Target(group.Identity, ReferenceReadout.Current(ReferenceStatus.Observed, host.Scan.Inventory?.IsStale == true)),
                text, held.Error != null, OutlinerGrouping.DissolvedGroupOf(host.Scan.Inventory?.Entries, host.Selected) != null);
        }

        internal bool HasTerrain => host.Selected != null && (host.Selected.Identity.Structure == LocationSigns.Structure || CommandBand.HoldsGroundMask(host.Selected.Dependencies));

        internal void ShowLiveGizmoDrag() {
            var dragging = host.PlacementGizmo.Controller?.Active == true;
            if (gizmoDragMessage != null && gizmoDragMessage.activeSelf != dragging) gizmoDragMessage.SetActive(dragging);
            var padDragging = host.PadBinding.Dragging;
            if (padDragMessage != null && padDragMessage.activeSelf != padDragging) padDragMessage.SetActive(padDragging);
        }

        internal void ShowLivePlacement() {
            if (gizmoPlacement == null || host.Selected == null || placementMode != CommandBand.GizmoMode) return;
            string[] values = null;
            try {
                if (host.PlacementGizmo.Controller != null && host.PlacementGizmo.Controller.TryPlacement(out var map, out var rotation)) {
                    var angles = rotation.eulerAngles;
                    values = new[] { map.x, map.y, map.z, angles.x, angles.y, angles.z }.Select(v => CommandBand.Number(v)).ToArray();
                } else if (host.Selected.Position.Count == 3 && host.Selected.Rotation.Count == 4) values = host.Fields.CurrentPlacement();
            } catch { }
            if (values == null) return;
            for (var i = 0; i < gizmoPlacement.Length && i < 2; i++) {
                var text = CommandBand.RunningLine(CommandBand.Axes, values.Skip(i * 3).Take(3).ToArray(), CommandBand.PlacementUnits[i]);
                if (gizmoPlacement[i] != null && gizmoPlacement[i].text != text) gizmoPlacement[i].text = text;
            }
        }

        void SegmentLengthLabel(UIPanelBuilder row) {
            var label = row.AddLabel("<style=FieldLabel>" + ScenePatcherUi.Literal(host.PadBinding.SegmentLengthNow() ?? "") + "</style>", text => text.verticalAlignment = VerticalAlignmentOptions.Bottom);
            label.Tooltip("Segment length", CommandBand.SegmentLengthTip);
            host.PadBinding.SetSegmentLengthText(label.GetComponentInChildren<TMP_Text>(true));
            ui.AddTyped(host.PadBinding.ShowSegmentLength);
        }

        void DrawFooter(UIPanelBuilder builder) {
            DrawMessages(builder, host.FilePanel.Locked ? ScenePatcherUi.FilePanelMessageHeight : ScenePatcherUi.InspectorMessageHeight);
            ui.ActionRow(builder, host.Guided.Enabled && !host.FilePanel.Locked && !host.Duplicate.Open && host.Input.Selection?.Pending == null ? host.Guided.Acts() : FooterActs(), host.Window.LockReason);
        }

        internal LayoutElement DrawMessages(UIPanelBuilder builder, float messageHeight) {
            builder.AddHRule();
            var pending = host.Input.Selection?.Pending;
            string source = null, state = "";
            if (pending == null) candidateDetails = false;
            var session = host.Editor.Attachment?.Session;
            var confirmation = host.Input.Selection?.Confirmed;
            var confirmedForInspected = host.Selected != null && confirmation?.Source != null && confirmation.Source.Equals(SelectionIdentity.SceneObject(host.Selected.Identity));
            var primary = host.Feedback.Primary(session, host.Requests.Place != null, pending != null, confirmedForInspected);
            if (primary == EditFeedback.PrimaryMessage.Working) { source = host.Requests.Place; state = "In progress..."; }
            else if (primary == EditFeedback.PrimaryMessage.WorldChoice) {
                var candidate = host.Input.Selection.Find(pending.Candidate);
                source = "World choice";
                var purpose = host.CrossingConnections.Choosing.HasValue ? pending.Purpose
                    : host.Snapping.Choosing ? "Choose the snap target"
                    : pending.Kind == SelectionKind.SceneObject ? "Choose an object"
                    : pending.Kind == SelectionKind.TrackSegment ? "Choose a track"
                    : "Choose an endpoint";
                var intro = pending.ListOpen
                    ? ScenePatcherUi.Tint(ScenePatcherUi.Blue, pending.OfferCountText + " ") + ScenePatcherUi.Literal(pending.OfferListInstruction)
                    : ScenePatcherUi.Literal(purpose + " in the world.");
                var paused = pending.InspectOnly ? "" : ScenePatcherUi.Literal(" Map Editor selection is paused. Click Cancel to resume it.");
                var problem = pending.Problem == null || pending.Problem == PendingSelection.SeveralOffers ? ""
                    : " " + (PendingSelection.IsInstruction(pending.Problem) ? ScenePatcherUi.Literal(pending.Problem) : ScenePatcherUi.Tint(ScenePatcherUi.Red, pending.Problem));
                var blocker = host.Input.Blocker.WorldInputProblem == null ? "" : " " + ScenePatcherUi.Tint(ScenePatcherUi.Red, host.Input.Blocker.WorldInputProblem);
                var selectionError = host.Choice.Problem == null ? "" : " " + SelectionProblemMarkup;
                var candidateLine = "";
                if (candidate != null) {
                    var noun = pending.Kind == SelectionKind.SceneObject ? "Object" : "Candidate";
                    var choice = CommandBand.ChoiceLine(noun, pending.Number(candidate.Choice), pending.Offers.Count, candidate.Choice.Identity);
                    var action = host.Snapping.Choosing
                        ? (host.Guided.Enabled ? " Click Confirm to choose this target, then click Next to review the snap." : " Click Confirm to choose this target. Click Apply to move the object.")
                        : pending.InspectOnly ? " Click Confirm to inspect this object." : " Click Confirm to select this target.";
                    candidateLine = "\n" + ScenePatcherUi.Tint(ScenePatcherUi.Blue, ScenePatcherUi.Breakable(choice)) + ScenePatcherUi.Literal(action);
                }
                var details = "";
                if (candidate != null && candidateDetails) {
                    if (candidate.Observation != null)
                        details += "\n" + ScenePatcherUi.Literal(CommandBand.ShownFamily(candidate.Observation, OutlinerGrouping.StandsAlone(host.Scan.Inventory?.Entries, candidate.Observation)) + (candidate.Observation.Active ? "" : " (inactive)"));
                    if (!String.IsNullOrEmpty(candidate.Details))
                        details += "\n" + ScenePatcherUi.Literal(candidate.Details);
                }
                state = intro + paused + problem + blocker + selectionError + candidateLine + details;
            } else if (host.Guided.Enabled && !String.IsNullOrEmpty(host.Guided.Recovery)) { source = "Guided task"; state = ScenePatcherUi.Literal(host.Guided.Recovery); }
            else if (primary == EditFeedback.PrimaryMessage.BackupDiagnosis) { source = ScenePatchFileRecoveryPanel.RecoveryPlace; state = ScenePatcherUi.Literal(EditFeedback.BackupNotice(session)); }
            else if (host.Choice.Problem != null) { source = host.Choice.Problem == WorldMarkingDiagnostics.DrawFailed ? null : "World choice"; state = SelectionProblemMarkup; }
            else if (primary == EditFeedback.PrimaryMessage.Reported) { state = null; }
            else if (primary == EditFeedback.PrimaryMessage.ConfirmedChoice) { source = "World choice"; state = ScenePatcherUi.Tint(ScenePatcherUi.Green, "Confirmed choice: " + ReferenceReadout.Selection(confirmation.Identity, ReferenceStatus.Observed)); }
            else if (!host.Guided.Enabled && host.Selected != null && host.Blocks.FooterEditBlock() is string block) { source = "Editing"; state = ScenePatcherUi.Tint(ScenePatcherUi.Amber, CommandBand.EditingLine(block)); }
            else if (host.Feedback.Recovery?.Kind != FailureKind.IncompleteCleanup && host.Feedback.Recovery?.Kind != FailureKind.Blocked && CleanupState() is string cleanup) { source = "Editing"; state = ScenePatcherUi.Tint(ScenePatcherUi.Amber, cleanup); }
            else if (!host.Guided.Enabled && HoldWarning is string warning) { source = FeedbackPlace.Activity; state = ScenePatcherUi.Tint(ScenePatcherUi.Amber, warning); }

            var messages = host.Feedback.Messages;
            var messageArea = ui.Presentation.Scroll(builder, messageHeight, lines => {
                gizmoDragMessage = ui.MessageSlot(lines, FeedbackPlace.Gizmo, ScenePatcherUi.Literal(GizmoController.DraggingState), false).gameObject;
                padDragMessage = ui.MessageSlot(lines, FeedbackPlace.Binding, ScenePatcherUi.Literal(CommandBand.PadGizmoDragging), false).gameObject;
                ShowLiveGizmoDrag();
                var firstReport = 0;
                if (!String.IsNullOrEmpty(state)) ui.MessageSlot(lines, source, state, false);
                else if (messages.Count != 0) { ReportSlot(0); firstReport = 1; }
                if (host.Snapping.Prepared != null && host.Guided.Enabled && host.Guided.Step == GuidedTaskStep.Values)
                    ui.MessageSlot(lines, GuidedTaskPanel.GuidedPlace, "Click Next to review the snap.", false);
                for (var i = firstReport; i < messages.Count; i++) ReportSlot(i);
                if ((primary == EditFeedback.PrimaryMessage.ConfirmedChoice || primary == EditFeedback.PrimaryMessage.Reported) && EditFeedback.HasBackupNotice(session))
                    ui.MessageSlot(lines, ScenePatchFileRecoveryPanel.RecoveryPlace, ScenePatcherUi.Literal(EditFeedback.BackupNotice(session)), true);

                void ReportSlot(int i) {
                    var message = messages[i]; var older = i > 0;
                    var tone = message.Recovery != null ? (CommandBand.RecoveryWarning(message.Recovery.Kind) ? ScenePatcherUi.Amber : ScenePatcherUi.Red) :
                        message.Source == FeedbackPlace.Coverage && CrossingConnectionsPanel.SuccessfulReport(message.Text) ? ScenePatcherUi.Green : ScenePatcherUi.ToneOf(message.Text);
                    var text = CommandBand.WithoutSource(message.Source, message.Text);
                    ui.MessageSlot(lines, message.Source, ScenePatcherUi.PathBreaks(tone == null ? ScenePatcherUi.Literal(text) : ScenePatcherUi.Tint(tone + (older ? "80" : ""), text)), older);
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
            var pending = host.Input.Selection?.Pending;
            if (pending != null) {
                var candidate = host.Input.Selection.Find(pending.Candidate);
                var none = candidate == null ? "Click a marking or track in the world first." : null;
                return new[] {
                    ScenePatcherUi.Slot("Confirm", "Confirm the current candidate. This leaves the scene unchanged.", none, host.Choice.Confirm),
                    ScenePatcherUi.Slot("Cancel", "Cancel the world choice.", null, host.Choice.Cancel),
                    ScenePatcherUi.Slot("Focus", "Move the camera to the candidate.", none, () => {
                        try { if (candidate != null) CameraFocus.JumpTo(candidate.Position); }
                        catch (Exception e) { host.Choice.Problem = "Camera focus unavailable: " + PatcherLog.Reason(e, useBaseException: true); }
                    }),
                    ScenePatcherUi.Slot("Details", "Show or hide details about the current candidate in the message area.", CommandBand.CandidateDetailsReason(pending.Offers.Count), () => candidateDetails = !candidateDetails, "Candidate details")
                };
            }
            if (host.PlacementGizmo.Controller?.Active == true) return new[] { ScenePatcherUi.Slot("Cancel", "Cancel the drag and restore the placement.", null, () => host.PlacementGizmo.Controller?.Cancel(), "Cancel gizmo drag") };
            return new[] { RemoveModificationAct(), RecheckAct(), GuideAct() };
        }

        string ModificationBlock() => host.FilePanel.Locked ? host.FilePanel.LockReason : host.Selected == null ? "Inspect an object first." : host.Kind.IsStarter ? host.Blocks.StarterBlock() : host.Blocks.ObjectEditBlock();

        UiAct RemoveModificationAct() {
            var inspected = host.Selected;
            var identity = inspected?.Identity;
            // The part left in a dissolved group owns the group's modification too, so removal takes both.
            var targets = InventoryPresentationState.ChangeTargets(host.Scan.Inventory?.Entries, inspected);
            var unchanged = ModificationBlock() ?? (IsChanged(inspected) ? null : "This mod does not change this object.") ?? host.Blocks.SeveralModifications;
            var modObject = false;
            try { modObject = identity != null && host.Editor.Attachment != null && host.Editor.Attachment.Session.IsModObject(identity); } catch { }
            var removeTip = modObject ? DuplicateState.RemoveTip
                : inspected != null && inspected.Identity.Structure == CrossingCoverageScene.Structure
                    ? "Remove this mod's modification. Each circuit returns to the coverage it would have without this modification. This mod's detection additions are deleted."
                    : "Remove this mod's modification. The object returns to its underlying state.";
            if (targets.Count > 1) return ScenePatcherUi.Slot(CommandBand.RemoveModification, removeTip, unchanged, () => RemoveWithDissolvedGroup(inspected, targets));
            return ScenePatcherUi.Slot(CommandBand.RemoveModification, removeTip, unchanged,
                () => host.CrossingConnections.ConfirmDiscard(() => host.EmptyFileCleanup.RemoveWithCleanup(identity, FeedbackPlace.Modification, () => ReferenceEquals(inspected, host.Selected),
                    (choice, validateReview) => host.Edits.Edit(FeedbackPlace.Modification, "Removal", (current, inspection) => {
                        validateReview?.Invoke();
                        var removed = EmptyFileCleanupPanel.RemoveModification(current, identity, inspection, choice);
                        if (removed?.Applied == true) host.CrossingConnections.CloseForm();
                        return removed;
                    }))));
        }

        void RemoveWithDissolvedGroup(SceneObservation inspected, IReadOnlyList<TargetIdentity> targets) {
            var session = host.Editor.Attachment?.Session;
            var own = false; var group = false;
            try { own = session != null && session.IsChanged(targets[0]); group = session != null && session.IsChanged(targets[1]); } catch { }
            var result = InventoryPresentationState.RemovalResult(own, group, targets[1]);
            host.CrossingConnections.ConfirmDiscard(() => host.EmptyFileCleanup.RemoveWithCleanup(targets, FeedbackPlace.Modification, () => ReferenceEquals(inspected, host.Selected),
                (choice, validateReview) => host.Edits.Edit(FeedbackPlace.Modification, "Removal", (current, inspection) => {
                    validateReview?.Invoke();
                    var removed = current.RemoveTogether(targets, inspection, choice);
                    if (removed?.Applied == true) host.CrossingConnections.CloseForm();
                    return removed;
                }, result: result)));
        }

        internal UiAct RecheckAct() {
            var identity = host.Selected?.Identity;
            var block = host.Editor.Attachment?.Session?.CleanupNeedsReload(identity) == true
                ? ModObjects.UnfinishedRemoval + " " + WindowGuidance.ReloadMapEditor : ModificationBlock();
            return ScenePatcherUi.Slot("Recheck", "Compare the object with the scene patch file after a failed edit. Apply the file's settings wherever they differ.", block, () => {
                host.Refresh.Inspect();
                host.Edits.Edit(FeedbackPlace.Modification, "Recheck", (current, inspection) => current.Recheck(identity, inspection), guarded: false);
            });
        }

        string CleanupState() {
            var session = host.Editor.Attachment?.Session;
            if (session == null || host.Selected == null || !session.CleanupUnverified(host.Selected.Identity)) return null;
            var left = session.RemainingState(host.Selected.Identity);
            var guidance = session.CleanupNeedsReload(host.Selected.Identity) ? WindowGuidance.ReloadMapEditor : WindowGuidance.Recheck;
            return "Cleanup after a failed edit is incomplete. " + (left.Count == 0 ? "" : "What remains: " + String.Join("; ", left) + ". ") + guidance;
        }

        internal UiAct GuideAct() {
            var recovery = host.Feedback.Recovery;
            return ScenePatcherUi.Slot("Guide", "Open the guide for the failed action.",
                recovery == null ? "No failed action to show here." : null, () => { if (host.Feedback.Recovery != null) GuideLinks.Open(GuideLinks.FailedAction); }, "Guide for the failed action");
        }

        internal UiAct[] TabActs(string id) {
            var selected = host.Selected;
            var block = selected == null ? "Inspect an object first." : host.Blocks.EditBlock();
            var identity = selected?.Identity;
            switch (id) {
                case ScenePatcherUi.PlacementTab:
                    if (host.Kind.IsPad) return Array.Empty<UiAct>();
                    block = (selected == null ? null : EditUnavailable(SupportedEdits.Move)) ?? block;
                    if (selected != null && SupportedEdits.PlacementModes(selected, block).Count == 0) return Array.Empty<UiAct>();
                    if (placementMode == 0) {
                        var placementBlock = block;
                        return new[] {
                            ScenePatcherUi.Typed(ScenePatcherUi.Slot("Apply", "Apply the entered position and rotation. Placement does not change a track binding.", null, ApplyPlacement),
                                () => CommandBand.NumericActionReasons(placementBlock, placementBlock == null ? CommandBand.FieldReason(null, host.Fields.Placement, host.Fields.CurrentPlacement(), CommandBand.SamePlacement) : null).Apply),
                            ScenePatcherUi.Slot("Read", "Fill the fields with the object's current placement.", CommandBand.NumericActionReasons(placementBlock, null).Read, host.Fields.ReadNumericPlacement), ScenePatcherUi.Empty, ScenePatcherUi.Empty };
                    }
                    if (placementMode == 1) return Array.Empty<UiAct>();
                    if (placementMode == 2) {
                        var unavailable = block ?? (host.Snapping.Controller == null ? "Snapping is unavailable." : null);
                        var unprepared = unavailable ?? (host.Snapping.Prepared == null ? "Choose a track or endpoint and confirm it first." : null);
                        return new[] {
                            ScenePatcherUi.Slot("Track", "Choose the track to snap to.", unavailable, () => host.Snapping.Begin(SelectionKind.TrackSegment)),
                            ScenePatcherUi.Slot("Node", "Choose the endpoint to snap to.", unavailable, () => host.Snapping.Begin(SelectionKind.TrackNode)),
                            ScenePatcherUi.Slot("Apply", "Move the object once to the snap position. Rotation and binding stay.", unprepared, () => {
                                var request = host.Snapping.Prepared;
                                host.Edits.Edit(FeedbackPlace.Snap, "Physical snap", (session, inspection) => host.Snapping.Controller.Apply(request), true);
                            }),
                            ScenePatcherUi.Slot(CommandBand.DiscardPrepared, "Discard the prepared snap. The object stays where it is.", unprepared, host.Snapping.Discard, "Discard prepared snap") };
                    } else {
                        var unavailable = block ?? (host.World.TrackPoses == null ? "Follow is unavailable in this game build." : null);
                        var picked = FollowTarget();
                        FollowingPlacement following = null;
                        if (unavailable == null) try { following = host.Editor.Attachment.Session.FollowingOf(identity); } catch { }
                        return new[] {
                            ScenePatcherUi.Slot("Track", "Choose the track to follow.", unavailable, () => host.Choice.Begin(SelectionKind.TrackSegment, selected, trackPurpose: TrackPickPurpose.Follow)),
                            ScenePatcherUi.Slot("Node", "Choose the endpoint to follow.", unavailable, () => host.Choice.Begin(SelectionKind.TrackNode, selected)),
                            ScenePatcherUi.Slot("Start", "Keep the current placement relative to the selected track or endpoint.", unavailable ?? (picked == null ? "Choose a track or endpoint and confirm it first." : null), () => {
                                var maps = picked.MapIds.ToArray();
                                host.Edits.Edit(FeedbackPlace.Follow, "Follow", (current, inspection) => {
                                    if (!maps.SequenceEqual(host.World.Capabilities.MapIds)) throw new InvalidOperationException("The map context changed after the track was selected. Select the track again.");
                                    var anchor = picked.Identity.Kind == SelectionKind.TrackNode ? FollowAnchor.Endpoint(picked.Identity.Identifier)
                                        : FollowAnchor.At(host.World.TrackPoses.Nearest(picked.Identity.Identifier, ((GameObject)selected.Handle).transform.position));
                                    return current.Follow(identity, anchor, inspection);
                                }, true);
                            }, "Start following"),
                            picked != null ? ScenePatcherUi.Slot("Cancel", "Cancel the confirmed track or endpoint.", null, () => { host.Input.Selection.Consume(); host.WorldEdit.End(); }) :
                            ScenePatcherUi.Slot("Stop", "Stop following and keep the current placement.", unavailable ?? (following == null ? "This object does not follow a track." : null),
                                () => host.Edits.Edit(FeedbackPlace.Follow, "Stop following", (current, inspection) => current.StopFollowing(identity, inspection)), "Stop following") };
                    }
                case ScenePatcherUi.ConnectionsTab: {
                    if (CommandBand.EditsCoverage(identity)) return host.CrossingConnections.EditorActs(ChoiceBlock ?? block);
                    if (!host.Kind.IsStarter && !host.Kind.HoldsConstructionSegments && !HoldsBinding) return Array.Empty<UiAct>();
                    var row = TrackLocationActs(block);
                    return new[] { row.Set, row.Detach, row.Clear, row.Pick };
                }
                case ScenePatcherUi.ChangesTab: {
                    if (!HasTerrain) return Array.Empty<UiAct>();
                    var idle = block;
                    var retried = identity;
                    if (idle == null) {
                        var output = host.InspectedOutput.Of(host.Editor.Attachment.Session, selected, out _);
                        // The part left in a dissolved group retries the group's terrain, which no other row can reach.
                        var dissolved = output.Outstanding.Count == 0 ? OutlinerGrouping.DissolvedGroupOf(host.Scan.Inventory?.Entries, selected) : null;
                        if (dissolved != null && inspectedGroupOutput.Of(host.Editor.Attachment.Session, dissolved, out _).Outstanding.Count != 0) retried = dissolved.Identity;
                        else if (output.Outstanding.Count == 0) idle = "No terrain output is pending.";
                    }
                    return new[] {
                        ScenePatcherUi.Slot("Retry", "Ask the game to rebuild the pending terrain output.", idle, () => {
                            var outcome = host.Terrain.TrackEdit(() => host.Editor.Attachment.Session.RetryOutput(retried));
                            host.Feedback.Report(FeedbackPlace.Terrain, outcome.Applied ? "Terrain requested again." : "Terrain retry refused: " + outcome.Error);
                        }, "Retry terrain output") };
                }
                default: {
                    var enabled = OwnActivity(selected);
                    var activity = selected == null ? null : EditUnavailable(SupportedEdits.Activity);
                    return new[] {
                        ScenePatcherUi.Slot(enabled ? "Disable" : "Enable", enabled ? "Disable this object." : "Enable this object.", activity ?? block, () => { var enable = !enabled; host.Edits.Edit(FeedbackPlace.Activity, enable ? "Enable" : "Disable", (current, inspection) => current.Edit(identity, null, enable, inspection)); }, other: enabled ? "Enable" : "Disable"),
                        ScenePatcherUi.Slot(CommandBand.ClearActivity, "Clear this mod's activity setting to restore the object's activity without it.", block ?? ControllerClearActivity ?? CommandBand.ClearActivityReason(HasActivityValue(identity)),
                            () => host.Edits.Edit(FeedbackPlace.Activity, "Clearing the activity's mod value", (current, inspection) => current.ClearActivity(identity, inspection))),
                        host.Duplicate.DuplicateAct() };
                }
            }
        }

        internal TrackLocationRow TrackLocationActs(string block) {
            var identity = host.Selected?.Identity;
            var structure = identity?.Structure;
            if (structure == StarterPlacementScene.Structure) {
                var confirmedTrack = ConfirmedForInspected?.Identity;
                var picked = confirmedTrack != null && confirmedTrack.Kind == SelectionKind.TrackSegment;
                return new TrackLocationRow(
                    ScenePatcherUi.Typed(ScenePatcherUi.Slot("Set", "Set where the front of the car cut starts. The patcher checks the whole cut first. The marker object stays in place.", null, ApplyStarterLocation, "Set track location"),
                        () => CommandBand.FieldReason(block, host.Fields.Binding, host.Fields.CurrentBinding(), CommandBand.SameLocation, CommandBand.BindingIds)),
                    ScenePatcherUi.Slot("Detach", "Detach the marker from its track.", block ?? StarterPlacements.NoDetach, () => { }, "Detach track location"),
                    ScenePatcherUi.Slot(CommandBand.ClearLocation, "Clear this mod's track location to restore the marker's location without it.", block ?? CommandBand.ClearLocationReason(HasStarterTrack(identity)),
                        () => host.Edits.Edit(FeedbackPlace.Binding, "Clearing the track location's mod value", (current, inspection) => current.ClearStarterTrack(identity, inspection))),
                    host.Picked.Shown ? ScenePatcherUi.Slot("Cancel", "Restore the current track location in the fields.", null, host.Picked.Cancel) :
                    ScenePatcherUi.Slot("Picked", "Fill the segment field with the confirmed segment.", block ?? (picked ? null : "Choose a segment with Segment and confirm it first."), () => { host.Fields.Binding[0] = confirmedTrack.Identifier; host.PadBinding.UseFields(); }, "Picked segment"));
            }
            if (host.Kind.HoldsConstructionSegments) {
                var current = host.Fields.CurrentSegments();
                var chosen = ConfirmedForInspected?.Identity;
                var pickedSegment = chosen != null && chosen.Kind == SelectionKind.TrackSegment;
                return new TrackLocationRow(
                    ScenePatcherUi.Typed(ScenePatcherUi.Slot("Set", "Use the entered segments' construction state to show or hide bridge parts. The bridge stays in place.", null, ApplySegments, "Set construction segments"),
                        () => CommandBand.SegmentsReason(block, host.Fields.Segments[0], current)),
                    ScenePatcherUi.Slot("Detach", "Detach the construction from its segments.", block ?? CommandBand.SegmentDetachReason, () => { }, "Detach construction segments"),
                    ScenePatcherUi.Slot(CommandBand.ClearSegments, "Clear this mod's construction segments to restore the segments the bridge uses without this setting.", block ?? CommandBand.ClearSegmentsReason(HasSegmentValue(identity)),
                        () => host.Edits.Edit(FeedbackPlace.Segments, "Clearing the construction segments value", (edit, inspection) => edit.SetConstructionSegments(identity, null, inspection))),
                    ScenePatcherUi.Slot("Picked", "Add the confirmed segment to the segments field and remove segments that no longer exist.", block ?? (pickedSegment ? null : "Click Segment to choose a segment, then confirm it."),
                        () => { host.Fields.Segments[0] = CommandBand.AddSegment(host.Fields.Segments[0], chosen.Identifier, host.Selected?.MissingConstructionSegments); ui.FieldsChanged(); }, "Picked segment"));
            }
            var pad = structure == CrossingPadScene.Structure;
            var unavailable = pad || structure == TrackMarkerScene.Structure || structure == MilepostScene.Structure ? block : host.Selected == null ? block : BindingUnavailable();
            var confirmed = ConfirmedForInspected?.Identity;
            var segment = confirmed != null && confirmed.Kind == SelectionKind.TrackSegment;
            return new TrackLocationRow(
                ScenePatcherUi.Typed(ScenePatcherUi.Slot("Set", pad ? "Register the pad's marker at the entered track location and regenerate the pad there." : "Register the marker at the entered track location. The object does not move.", null, ApplyBinding, "Set binding"),
                    () => CommandBand.FieldReason(unavailable, host.Fields.Binding, host.Fields.CurrentBinding(), CommandBand.SameBinding, CommandBand.BindingIds)),
                ScenePatcherUi.Slot("Detach", "Detach the marker from its track.", unavailable ?? (pad ? "A crossing pad can't be detached. To hide it, disable it on the Object tab." : host.Fields.CurrentBinding()[0].Length == 0 ? CommandBand.AlreadyDetached : null),
                    () => host.Edits.Edit(FeedbackPlace.Binding, "Track detachment", (current, inspection) => current.Bind(identity, MarkerBinding.Detached, inspection)), "Detach binding"),
                ScenePatcherUi.Slot(CommandBand.ClearBinding, "Clear this mod's binding to restore the marker's binding without this setting.", unavailable ?? CommandBand.ClearBindingReason(HasBindingValue(identity)),
                    () => host.Edits.Edit(FeedbackPlace.Binding, "Clearing the binding's mod value", (current, inspection) => current.Bind(identity, null, inspection))),
                host.Picked.Shown ? ScenePatcherUi.Slot("Cancel", "Restore the current binding in the fields.", null, host.Picked.Cancel) :
                ScenePatcherUi.Slot("Picked", "Fill the segment field with the confirmed segment.", unavailable ?? (segment ? null : "Choose a replacement segment and confirm it first."), () => { host.Fields.Binding[0] = confirmed.Identifier; host.PadBinding.UseFields(); }, "Picked segment"));
        }

        bool IsController => host.Selected?.Identity.Structure == ConstructionSceneryScene.Structure;
        string ControllerClearActivity => IsController ? CommandBand.ControllerNoClearActivity : CommandBand.EditsCoverage(host.Selected?.Identity) ? CommandBand.CrossingNoClearActivity : null;

        internal static bool OwnActivity(SceneObservation observation) {
            var target = observation?.Handle as GameObject;
            return target != null && (SceneObjectRules.InFamilies(observation.Family) || observation.Family == ExistingEquipmentScene.MastFamily ? observation.Enabled : GroupWorld.ProgressionEnabled(target) ?? target.activeSelf);
        }

        static double[] EnteredRotation(double x, double y, double z) {
            var rotation = Quaternion.Euler((float)x, (float)y, (float)z);
            return new double[] { rotation.x, rotation.y, rotation.z, rotation.w };
        }

        internal Placement EnteredPlacement(string[] fields, double[] own, SceneObservation observation) {
            var entered = EnteredEditValues.Placement(fields, own, observation?.Rotation, EnteredRotation);
            var middle = host.GroupPiece.Inspected(observation)?.Center;
            return entered != null && middle.HasValue ? GizmoDrag.AtRoot(entered, middle.Value) : entered;
        }

        void ApplyStarterLocation() {
            var identity = host.Selected.Identity;
            var location = EnteredEditValues.TrackLocation(host.Fields.Binding);
            if (location == null) { host.Feedback.Refuse(FeedbackPlace.Binding, "Track location", "one or more track location values are missing or invalid. " + WindowGuidance.EnterTrackLocation); return; }
            host.Edits.Edit(FeedbackPlace.Binding, CommandBand.StarterAction(location.Segment, location.End, location.Distance), (current, inspection) => current.PlaceStarter(identity, location, inspection), true, submitted: host.Fields.Binding);
        }

        void ApplyPlacement() {
            var identity = host.Selected.Identity;
            var placement = EnteredPlacement(host.Fields.Placement, host.Fields.PlacementValues(), host.Selected);
            if (placement == null) { host.Feedback.Refuse(FeedbackPlace.Placement, "Placement", "one or more position or rotation values are invalid. " + WindowGuidance.EnterPlacement); return; }
            host.Edits.Edit(FeedbackPlace.Placement, "Placement", (current, inspection) => current.Edit(identity, placement, null, inspection), submitted: host.Fields.Placement);
        }

        internal void ApplyBinding() {
            var identity = host.Selected.Identity;
            var location = EnteredEditValues.TrackLocation(host.Fields.Binding);
            if (location == null) { host.Feedback.Refuse(FeedbackPlace.Binding, "Track binding", "one or more track location values are missing or invalid. " + WindowGuidance.EnterTrackLocation); return; }
            location = host.PadBinding.StoredBinding(location);
            var value = MarkerBinding.At(location);
            host.Edits.Edit(FeedbackPlace.Binding, CommandBand.BindingAction(location.Segment, location.End, location.Distance), (current, inspection) => current.Bind(identity, value, inspection), true, submitted: host.Fields.Binding);
        }

        void DrawChoice(UIPanelBuilder builder) {
            var pending = host.Input.Selection?.Pending;
            if (pending == null) return;
            ui.Section(builder, "World choice", divider: false);
            ui.PlainLabel(builder, (host.Snapping.Choosing ? "Select physical snap target" : pending.Purpose) + ".");
            if (pending.Source != null) ui.PlainLabel(builder, ScenePatcherUi.Breakable("Object: " + ReferenceReadout.Selection(pending.Source.Identity,
                ReferenceReadout.Current(ReferenceStatus.Observed, host.Scan.Inventory?.IsStale == true))));
            if (pending.Problem != null) builder.AddLabel(PendingSelection.IsInstruction(pending.Problem) ? ScenePatcherUi.Literal(pending.Problem) : ScenePatcherUi.Tint(ScenePatcherUi.Red, pending.Problem));
            var candidate = host.Input.Selection.Find(pending.Candidate);
            if (candidate == null && pending.Offers.Count == 0) ui.Line(builder, "Select a marking or track in the world.", null, null);
            if (candidate != null) {
                builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Blue, CommandBand.ChoiceTag("Candidate", pending.Number(candidate.Choice), pending.Offers.Count) + ": " + CommandBand.ChoiceLabel(candidate.Choice.Label, pending.Offers.Select(o => o.Label), 60, candidate.Observation)));
                ui.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.Selection(candidate.Choice.Identity, ReferenceStatus.Observed)));
                ui.PlainLabel(builder, candidate.Details);
                ui.Button(builder, "Inspect candidate", () => { if (candidate.Observation == null) return; host.PlacementGizmo.Cancel(); host.Inspection.Inspect(candidate.Observation); })
                    .Inactive(candidate.Observation == null).Tooltip("Inspect candidate", CommandBand.Tooltip("Inspect the candidate without confirming it.", candidate.Observation == null ? "Only a scene object can be inspected." : null));
            }
            var labels = pending.Offers.Select(offer => offer.Label).ToArray();
            foreach (var offer in pending.Offers) {
                if (ReferenceEquals(offer, pending.Candidate)) continue;
                var choice = offer;
                var button = ui.Button(builder, CommandBand.ChoiceTag("Choose", pending.Number(choice), pending.Offers.Count) + ": " + CommandBand.ChoiceLabel(choice.Label, labels, observation: host.Input.Selection.Find(choice)?.Observation), () => pending.Choose(choice));
                button.Tooltip("Choose this candidate", ReferenceReadout.Selection(choice.Identity, ReferenceStatus.Observed));
                button.RectTransform.gameObject.AddComponent<HoverReport>().Changed = over => {
                    if (over) pending.Highlight = choice; else if (ReferenceEquals(pending.Highlight, choice)) pending.Highlight = null;
                };
            }
        }

        internal void DrawSession(UIPanelBuilder builder) {
            if (host.Editor.Attachment?.Session.VersionState == FileVersionState.Repair) {
                ui.Section(builder, "Scene patch file", divider: false);
                ui.PlainLabel(builder, ScenePatchFileRecoveryPanel.FullDiagnosis(host.Editor.Attachment.Session));
                host.Recovery.DrawReferenceButtons(builder);
                ui.Button(builder, "Copy to clipboard", () => GUIUtility.systemCopyBuffer = ScenePatchFileRecoveryPanel.FullDiagnosis(host.Editor.Attachment.Session))
                    .Tooltip("Copy to clipboard", "Copy the full diagnosis.");
                DrawReloadButton(builder);
                return;
            }
            DrawChoice(builder);
            ui.Section(builder, "Inventory", divider: host.Input.Selection?.Pending != null);
            ui.PlainLabel(builder, host.Reports.Status);
            if (host.World.LocationSigns != null) ui.PlainLabel(builder, host.World.LocationSigns.Status);
            ui.Section(builder, "Editing");
            builder.AddLabel(ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(String.IsNullOrEmpty(host.Editor.EditingStatus) ? "Editing is unavailable." : PatcherLog.WithoutAbsolutePaths(host.Editor.EditingStatus))));
            if (host.Editor.Attachment != null) {
                var session = host.Editor.Attachment.Session;
                host.EmptyFileCleanup.Draw(builder, session);
                if (host.Editor.ReloadRequirement != null) ui.PlainLabel(builder, "Reload required: " + host.Editor.ReloadRequirement);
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
                if (host.Editor.Attachment.Fault.Text != null) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, host.Editor.Attachment.Fault.Text));
            }
            host.Recovery.Draw(builder);
            ui.Section(builder, "Supplied definitions");
            if (String.IsNullOrEmpty(host.Definitions.SessionDetails)) ui.Line(builder, host.Definitions.Stale ? "Not read yet. " + WindowGuidance.ClickRefresh : "None", null, null);
            else ui.PlainLabel(builder, host.Definitions.SessionDetails);
            ui.Section(builder, "Diagnostics");
            if (host.Reports.Diagnostics.Count == 0 && ui.Presentation.Entry.Problem == null) ui.Line(builder, "None", null, null);
            if (ui.Presentation.Entry.Problem != null) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, ui.Presentation.Entry.Problem));
            foreach (var diagnostic in host.Reports.Diagnostics) ui.PlainLabel(builder, diagnostic);
        }

        void DrawReloadButton(UIPanelBuilder builder) {
            ui.Button(builder, "Reload Map Editor...", () => MapEditorReload.Request(host.Editor.Attachment, MapEditorReload.ActiveMapId))
                .Disable(MapEditorReload.Error != null).Tooltip("Reload Map Editor", CommandBand.Tooltip(ReloadTip, MapEditorReload.Error == null ? null : CommandBand.Sentence(MapEditorReload.Error)));
            if (MapEditorReload.Error != null) ui.PlainLabel(builder, MapEditorReload.Error);
        }
    }
}
