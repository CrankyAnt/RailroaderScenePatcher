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
using RailroaderScenePatcher.World.Overlay;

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

        string OutlinerChangeKey() => (host.ChangeStamp() ?? "") + "|" + (host.Attachment?.Session.ModificationCount ?? 0);

        internal bool TryPartialRefresh() {
            var compact = ui.Presentation.Compact && !host.FilePanel.Locked;
            if (compact || builtCompact || host.FilePanel.Locked || builtLocked || host.Duplicate.Open || builtDuplicate) return false;
            if (leftBandSection == null || inspectorSection == null) return false;
            var entries = host.Inventory?.Entries;
            if (!ReferenceEquals(builtOutlinerEntries, entries) || builtOutlinerCount != (entries?.Count ?? 0)) return false;
            if (builtOutlinerEmptyReason != InventoryPresentationState.EmptyListReason(host.Inventory)) return false;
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
        internal string ChoiceBlock => host.Selection?.Pending != null ? PendingChoice : null;
        internal string FeedbackView() => inspectorTab.Value + "/" + (inspectorTab.Value == ScenePatcherUi.PlacementTab ? placementMode : 0);
        internal void ResetLiveDragVisuals() { gizmoPlacement = null; gizmoDragMessage = null; padDragMessage = null; }

        internal void DrawWindow(UIPanelBuilder builder) {
            leftBandSection = null; inspectorSection = null; rowsDueFrame = -1;
            if (ui.Presentation.Compact && !host.FilePanel.Locked) { builtCompact = true; host.CompactRail.Draw(builder); return; }
            builtCompact = false;
            builtLocked = host.FilePanel.Locked;
            builtDuplicate = host.Duplicate.Open;
            builtOutlinerEntries = host.Inventory?.Entries;
            builtOutlinerCount = builtOutlinerEntries?.Count ?? 0;
            builtOutlinerEmptyReason = InventoryPresentationState.EmptyListReason(host.Inventory);
            builtOutlinerFilter = host.Outliner.Filter;
            builtOutlinerByPlace = OutlinerGrouping.ByPlace;
            builtOutlinerChangeKey = OutlinerChangeKey();
            builtOutlinerSelected = host.Selected;
            builtOutlinerCrossingKey = host.Outliner.CrossingNodeKey;
            ui.ClearTyped();
            builder.ConfigureLayout(4f);
            var columns = builder.HStack(row => {
                if (ui.Presentation.FirstOpen && !firstOpenDone) { firstOpenDone = true; host.Outliner.ResetWidth(); }
                var width = Mathf.Clamp(host.Outliner.Width, OutlinerPanel.MinimumWidth, OutlinerMaximum());
                var outlinerRect = row.VStack(col => DrawOutlinerColumn(col, width));
                if (host.FilePanel.Locked) host.FilePanel.LockControls(outlinerRect, refreshButton);
                else if (host.Duplicate.Open) host.FilePanel.LockControls(outlinerRect, true);
                var outliner = outlinerRect.gameObject.AddComponent<LayoutElement>();
                outliner.minWidth = width; outliner.preferredWidth = width; outliner.flexibleWidth = 0; outliner.flexibleHeight = 10000;
                ui.Presentation.Divider(row, outliner, OutlinerPanel.MinimumWidth, OutlinerMaximum, () => host.Outliner.Width, w => host.Outliner.Width = w);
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

        float OutlinerMaximum() => Mathf.Max(OutlinerPanel.MinimumWidth, ui.Presentation.ContentWidth - NativePresentation.DividerWidth - ScenePatcherUi.InspectorMinimumWidth - 26);

        internal void DrawLeftBand(UIPanelBuilder builder, float? overrideWidth = null) {
            var bandWidth = overrideWidth ?? currentBandWidth;
            var stale = host.Inventory == null || host.Inventory.IsStale || host.DefinitionsStale;
            var unsaved = Unsaved(out var saveText);
            builder.HStack(row => {
                row.ConfigureLayout(4f);
                var refresh = ui.Button(row, "Refresh", () => { host.CheckFileVersion(); if (!host.FilePanel.Locked) { OutlinerGrouping.InvalidatePlaces(); host.BeginInspectRefresh(); } });
                refreshButton = refresh.RectTransform;
                if (host.FilePanel.Locked) ScenePatcherUi.AllowDuringRepair(refresh.RectTransform);
                refresh.Tooltip("Refresh", "Read the scene and the scene patch files of the enabled mods again, without applying changes.");
                var lamps = new[] { StatusLamps.Inventory(stale, !host.FilePanel.Locked), StatusLamps.Save(unsaved, host.Attachment != null && host.Attachment.Session.SaveRefusal == null) };
                var reasons = new[] { host.FilePanel.Locked ? host.FilePanel.LockReason : InventoryPresentationState.Notice(host.Inventory, host.DefinitionsStale), saveText };
                var reserved = new[] { StatusLamps.InventoryWord, StatusLamps.SaveWord };
                var fit = StatusLamps.WordsFit(bandWidth);
                for (var i = 0; i < 2; i++) {
                    var index = i;
                    var tooltip = StatusLamps.LampTooltip(lamps[i], reasons[i]);
                    var lamp = row.HStack(parts => {
                        parts.ConfigureLayout(StatusLamps.Gap);
                        if (!fit) return;
                        parts.AddLabel(ScenePatcherUi.Tint(lamps[index].Color, lamps[index].Word)).TextWrap(TextOverflowModes.Overflow, TextWrappingModes.NoWrap)
                            .Width(reserved[index]).Height(ScenePatcherUi.RowHeight).Tooltip(tooltip.Title, tooltip.Body);
                    });
                    ScenePatcherUi.AddLampDot(lamp, lamps[i].Color).Tooltip(tooltip.Title, tooltip.Body);
                    lamp.ChildrenKeepHeight().Height(ScenePatcherUi.RowHeight);
                    if (fit) {
                        var own = lamp.Ensure<LayoutElement>();
                        own.minWidth = own.preferredWidth = index == 0 ? StatusLamps.InventoryLamp : StatusLamps.SaveLamp;
                        own.flexibleWidth = 0;
                    }
                }
                row.Spacer();
            }).Height(ScenePatcherUi.RowHeight);
        }

        internal RectTransform DrawRightBand(UIPanelBuilder builder) => builder.HStack(row => {
            row.ConfigureLayout(4f);
            var selected = host.Selected;
            var pending = host.Selection?.Pending != null;
            var select = InspectorActions.SelectInWorld(host.Selection != null, pending);
            ui.Button(row, "Select in world", () => host.BeginSelection(SelectionKind.SceneObject, null)).Inactive(select != null)
                .Tooltip("Select in world", EditReasons.Tooltip("Click a marker in the world to inspect its object.", select));
            var groupNode = selected == null ? host.Outliner.CrossingNode : null;
            var focus = groupNode != null ? (groupNode.Point == null ? "This crossing has no position." : null) : InspectorActions.Focus(selected != null, host.FocusUnavailable());
            var starter = selected != null && selected.Family == StarterPlacements.Family;
            ui.Button(row, "Focus", () => { if (selected != null) host.Focus(selected); else host.Outliner.FocusCrossingNode(); }).Inactive(focus != null)
                .Tooltip("Focus", EditReasons.Tooltip(groupNode != null ? "Move the camera to the selected crossing." : starter ? "Move the camera to the marker's track point, where the start setup places its cars." : "Move the camera to the inspected object.", focus));
            var keepDraft = host.Guided.Enabled && (host.Guided.Step == GuidedTaskStep.Values || host.Guided.Step == GuidedTaskStep.Review);
            var clear = keepDraft && !pending ? "No world choice is pending." : InspectorActions.Clear(selected != null, pending);
            ui.Button(row, "Clear", host.ClearInspection).Inactive(clear != null)
                .Tooltip("Clear", EditReasons.Tooltip(keepDraft ? "Cancel the world choice and keep the object and draft." : "End the inspection and cancel a pending world choice, gizmo, or snap. Applied changes stay.", clear));
            var copy = InspectorActions.CopyId(selected != null, host.Attachment?.Session.CopyIdRefusal);
            ui.Button(row, "Copy ID", CopyIdentity).Inactive(copy != null)
                .Tooltip("Copy ID", EditReasons.Tooltip("Copy the object's ID, placement, and the map ID needed by the scene patch file.", copy));
            row.Spacer();
            windowHelpButton = ui.Presentation.TitleHelp ? null : ui.HelpButton(row, NativePresentation.WindowHelpRegion, "Window");
        }).Height(ScenePatcherUi.RowHeight);

        bool Unsaved(out string text) {
            if (host.Attachment == null) { text = String.IsNullOrEmpty(host.EditingStatus) ? "Editing is unavailable." : host.EditingStatus; return false; }
            try {
                var outstanding = host.Attachment.Session.Outstanding(host.Attachment.NativeDirty);
                text = StatusLamps.SaveNotice(outstanding, host.Attachment.Session.VersionState, host.Attachment.Session.VersionFileMissing);
                return outstanding.Count != 0;
            } catch (Exception e) { text = "Couldn't check for outstanding work: " + PatcherLog.Reason(e, useBaseException: true); return true; }
        }

        void CopyIdentity() {
            if (host.Selected == null) return;
            try {
                GUIUtility.systemCopyBuffer = host.CopyIdText(host.Selected);
                host.Feedback.Report(EditFeedback.CopyIdPlace, "Copied the ID for " + ReferenceReadout.Target(host.Selected.Identity, ReferenceStatus.Observed) + ".", StatusTone.Plain);
            } catch (Exception e) { host.Feedback.Report(EditFeedback.CopyIdPlace, "Couldn't copy the ID: " + PatcherLog.Reason(e, useBaseException: true), StatusTone.Plain); }
        }

        internal string EditedModId { get { try { return host.Attachment?.Session.ModId; } catch { return null; } } }
        internal bool IsAdded(SceneObservation entry) => InventoryPresentationState.IsAdded(entry, EditedModId);
        internal string ChangesBadge(bool changed, FailureKind? failure) =>
            String.Join(" ", ObjectLabels.Badges(changed, IsAdded(host.Selected), failure).Select(ScenePatcherUi.BadgeMarkup).DefaultIfEmpty("Unchanged"));
        // Includes the modification of a group the range dissolved, shown on the part left in range.
        internal bool IsChanged(SceneObservation entry) { try { return host.Attachment != null && InventoryPresentationState.IsChanged(host.Attachment.Session, host.Inventory?.Entries, entry); } catch { return false; } }
        internal FailureKind? FailureOf(SceneObservation entry) {
            try {
                if (host.Attachment == null || entry == null) return null;
                var session = host.Attachment.Session;
                var entries = host.Inventory?.Entries;
                return ObjectLabels.ShownFailure(InventoryPresentationState.IsChanged(session, entries, entry), InventoryPresentationState.NotApplied(session, entries, entry)?.Kind);
            } catch { return null; }
        }

        void DrawInspector(UIPanelBuilder builder) {
            builder.ConfigureLayout(4f);
            host.RefreshSeveralModifications();
            host.FilePanel.LockControls(DrawRightBand(builder), windowHelpButton);
            if (host.Duplicate.Open && !host.FilePanel.Locked) { host.Duplicate.Draw(builder); DrawFooter(builder); return; }
            if (host.FilePanel.Locked && host.Selected == null) { host.FilePanel.Draw(builder); DrawFooter(builder); return; }
            RectTransform headingRow;
            if (host.Selected == null) {
                // The same three lines as an inspected object, so the switch stays in place when an object gets selected.
                var crossingLabel = host.Duplicate.CrossingNodeLabel();
                headingRow = host.Duplicate.EmptyHeading(builder).Height(ScenePatcherUi.RowHeight);
                host.FilePanel.LockControls(headingRow);
                var subtitle = DuplicateState.EmptyInstruction(crossingLabel) ?? DuplicateState.CrossingField;
                ScenePatcherUi.Line(builder, $"<style=Footnote>{ScenePatcherUi.Literal(subtitle)}</style>", DuplicateState.EmptyHeading(crossingLabel), subtitle);
                DrawSwitchRow(builder, row => ScenePatcherUi.Line(row, "", null, null, ScenePatcherUi.RowHeight));
                if (host.Outliner.CrossingNode?.Identity != null && !host.FilePanel.Locked && !host.Guided.Enabled) host.Duplicate.DrawCrossingNode(builder);
            } else {
                headingRow = ObjectHeading(builder).Height(ScenePatcherUi.RowHeight);
                host.FilePanel.LockControls(headingRow);
                DrawStateRows(builder);
            }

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

        // The kind is a small subtitle under the name; the badges share the row below with the switch, close to the tabs.
        // When the badges do not fit beside the switch, the problem count shows as a number only, so nothing wraps or shortens.
        void DrawStateRows(UIPanelBuilder builder) {
            var state = StateOf();
            ScenePatcherUi.Line(builder, state.Kind, "State", state.Plain);
            var full = state.Badges(shortProblems: false);
            DrawSwitchRow(builder, row => {
                var badges = ScenePatcherUi.Line(row, full, "State", state.Plain, ScenePatcherUi.RowHeight);
                ProblemBadgeFit.Attach(badges, full, state.Badges(shortProblems: true));
                return badges;
            });
        }

        // The third heading line: what the caller draws on the left, and the switch at the right, close to the tabs.
        void DrawSwitchRow(UIPanelBuilder builder, Func<UIPanelBuilder, RectTransform> drawLeft) {
            host.FilePanel.LockControls(ScenePatcherUi.HRow(builder, row => {
                drawLeft(row).EqualFlexibleWidth(0);
                DrawModeSwitch(row);
            }, spacing: 12f));
        }

        void DrawModeSwitch(UIPanelBuilder row) => ui.TwoSegmentSwitch(row,
            "Inspector", !host.Guided.Enabled, host.Guided.Leave, "Show the object's values and edits in tabs. An unfinished guided task ends without writing anything.",
            "Guided", host.Guided.Enabled, host.Guided.Open, "Work through Target, Values, Review, and Apply to complete an edit.", compact: true);

        internal RectTransform ObjectHeading(UIPanelBuilder builder) =>
            ScenePatcherUi.Heading(builder, ScenePatcherUi.Literal(OutlinerGrouping.InspectorName(host.Selected, host.Inventory, host.Outliner.TrackPoint)),
                "Object", OutlinerGrouping.InspectorPath(host.Selected, host.Inventory, host.Outliner.TrackPoint));

        // The object's state in two parts: the badges and the problem count, which a row never shortens,
        // and the kind and plain words, which shorten with an ellipsis. ShortFixed is Fixed with the problem count
        // as a number only.
        internal sealed class HeadingState {
            // Two spaces between badges keep CHANGED, the problem count and Inactive beside the switch at the narrowest inspector.
            internal const string Gap = "  ";

            internal string Kind, Fixed, ShortFixed, Rest, Plain;

            internal string RestWith(bool kind) => Joined(kind ? Kind : null, Rest);

            internal string Badges(bool shortProblems) => Joined(shortProblems ? ShortFixed : Fixed, Rest);

            static string Joined(params string[] parts) => String.Join(Gap, parts.Where(part => !String.IsNullOrEmpty(part)));
        }

        internal HeadingState StateOf() {
            var selected = host.Selected;
            if (selected == null) return null;
            var standsAlone = OutlinerGrouping.StandsAlone(host.Inventory?.Entries, selected);
            var family = ObjectLabels.ShownFamily(selected, standsAlone);
            var badges = ObjectLabels.Badges(IsChanged(selected), IsAdded(selected), FailureOf(selected));
            var problemCount = selected.Problems.Count;
            var count = ProblemCount(problemCount);
            var inactive = selected.Active ? null : "Inactive";
            var inspectionOnly = selected.InspectionOnly == null ? null : "Inspection only";
            var restParts = ObjectLabels.StateParts(null, inactive, null, inspectionOnly, null);
            string FixedWith(string problems) {
                var markup = problems == null ? null : $"<color={ScenePatcherUi.Red}>{problems}</color>";
                return String.Join(HeadingState.Gap, ObjectLabels.StateParts(null, null, badges.Select(ScenePatcherUi.BadgeMarkup), null, markup));
            }
            return new HeadingState {
                Kind = $"<style=Footnote>{ScenePatcherUi.Literal(family)}</style>",
                Fixed = FixedWith(count),
                ShortFixed = FixedWith(count == null ? null : $"{problemCount}"),
                Rest = String.Join(HeadingState.Gap, restParts),
                Plain = PlainState(selected, family, badges, count),
            };
        }

        string PlainState(SceneObservation selected, string family, IEnumerable<ObjectLabels.Badge> badges, string count) {
            var text = new List<string> { family };
            if (!selected.Active) text.Add("Inactive");
            text.AddRange(badges.Select(BadgeWords));
            if (selected.InspectionOnly != null) text.Add(ObjectLabels.InspectionOnlyLine(selected.InspectionOnly));
            if (count != null) text.Add(count);
            var current = ReferenceReadout.Current(ReferenceStatus.Observed, host.Inventory?.IsStale == true);
            return $"{String.Join("; ", text)}\n{ReferenceReadout.Target(selected.Identity, current)}";
        }

        static string BadgeWords(ObjectLabels.Badge badge) {
            if (ReferenceEquals(badge, ObjectLabels.Changed)) return "Changed by this mod";
            if (ReferenceEquals(badge, ObjectLabels.Refused)) return "Modification refused";
            if (ReferenceEquals(badge, ObjectLabels.NotApplied)) return "Modification not applied";
            return "Added by this mod";
        }

        static string ProblemCount(int problems) => problems switch {
            0 => null,
            1 => "1 problem",
            _ => $"{problems} problems",
        };

        // One row that never wraps: the badges and the problem count keep their width, and the rest shortens with an ellipsis.
        internal static RectTransform StateRow(UIPanelBuilder builder, HeadingState state, bool kind, float height,
            Action<UIPanelBuilder> trailing = null) {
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
                if (host.Selected == null) content.AddExpandingVerticalSpacer();
                else body(content);
            }, reserveScrollbar: id == ScenePatcherUi.ConnectionsTab);
            var crossing = id == ScenePatcherUi.ConnectionsTab && ObjectOperations.EditsCoverage(host.Selected?.Identity);
            var actions = ui.ActionRow(builder, TabActs(id), ChoiceBlock, fitFullLabels: crossing && host.CrossingConnections.ActiveCircuit != null);
            if (crossing) {
                NativePresentation.BlockBackground(view.GetComponent<ScrollRect>().viewport);
                NativePresentation.BlockBackground(actions);
            }
        }

        // An empty map is a plain fact, not a failure, so its line keeps the neutral status style.
        string SelectionProblemMarkup => host.SelectionProblem == InspectorActions.NothingToSelect
            ? ScenePatcherUi.Literal(host.SelectionProblem) : ScenePatcherUi.Tint(ScenePatcherUi.Red, host.SelectionProblem);
        string HoldWarning => host.Selected?.Handle is GameObject held ? GroupWorld.HoldWarning(held, FollowsGroup) : null;
        bool FollowsGroup => SupportedEdits.FollowsGroup(host.Selected);

        internal void DrawOrigin(UIPanelBuilder builder, bool withCategory = false) {
            var origin = InventoryPresentationState.ObjectOrigin(host.Selected);
            var text = "<style=FieldLabel>" + ScenePatcherUi.Literal(origin.Label) + "</style> " + ScenePatcherUi.Literal(origin.Value);
            var listed = withCategory ? ListedCategory() : null;
            if (listed == null) { ScenePatcherUi.Line(builder, text, origin.Label, origin.Value, ScenePatcherUi.LineHeight); return; }
            ScenePatcherUi.Line(builder, text + "   <style=FieldLabel>Category</style> " + ScenePatcherUi.Literal(listed), "Category", listed + "\n" + CategoryTip, ScenePatcherUi.LineHeight);
        }

        // The category and kind the outliner lists the object under; the state line keeps the family.
        string ListedCategory() => OutlinerGrouping.ListedLine(host.Inventory?.Entries, host.Selected);
        const string CategoryTip = "The category and kind of this object's outliner row.";
        void DrawCategory(UIPanelBuilder builder) {
            var listed = ListedCategory();
            if (listed != null) ScenePatcherUi.Line(builder, "<style=FieldLabel>Category</style> " + ScenePatcherUi.Literal(listed), "Category", listed + "\n" + CategoryTip, ScenePatcherUi.LineHeight);
        }

        void DrawTeleportName(UIPanelBuilder builder) {
            var selected = host.Selected;
            var identity = selected.Identity;
            if (teleportNameFor == null || !TargetIdentity.SameObject(teleportNameFor, identity)) { teleportNameFor = identity; teleportNameEntry = TeleportNameField.Value(selected); }
            var block = host.Attachment != null && !host.Attachment.Session.IsModObject(identity) ? TeleportNameField.OtherMod : host.EditBlock();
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
                    if (refusal != null) { host.Feedback.Refuse(TeleportNamePlace, SetTeleportNameAction, refusal); return; }
                    host.Edit(TeleportNamePlace, SetTeleportNameAction, (session, inspection) => session.SetTeleportName(identity, entered, inspection));
                });
                ScenePatcherUi.FitButton(set, TeleportNameField.SetLabel);
                set.Inactive(block != null).Tooltip(TeleportNameField.SetLabel, EditReasons.Tooltip(TeleportNameField.SetTip, block));
            });
            if (TeleportNameField.Note(selected) is string note) ScenePatcherUi.PlainLabel(builder, note);
        }

        // "Part of: <group>" or "Separate part" for the inspected object and its group's path; both null when it stands alone.
        internal (string PartOf, string GroupPath) PartLine() {
            var selected = host.Selected;
            if (selected == null) return (null, null);
            var groupPath = OutlinerGrouping.GroupPathOf(host.Inventory?.Entries, selected);
            // A separate part shows Separate part and Select group only for a listed group that still stands.
            var partOf = groupPath != null || selected.SeparatePart && OutlinerGrouping.ShowsSeparateGroup(host.Inventory?.Entries, selected) ? InventoryPresentationState.PartOf(selected, groupPath) : null;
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
                ScenePatcherUi.HRow(builder, row => ui.ActButton(row, SelectGroupAct()), spacer: true);
            }
            if (selected.InspectionOnly != null) { ScenePatcherUi.Section(builder, "Inspection only"); ScenePatcherUi.PlainLabel(builder, selected.InspectionOnly); }
            ScenePatcherUi.Section(builder, "Detected problems");
            if (host.Inventory == null || host.Inventory.IsStale || host.DefinitionsStale) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, InventoryPresentationState.StaleProblems));
            if (selected.Problems.Count == 0) {
                var offersRepair = ReplacementMarkerIdState.OffersDuplicateRepair(selected.Identity.Structure, selected.DuplicateMarkerId);
                if (offersRepair) ScenePatcherUi.PlainLabel(builder, ReplacementMarkerIdState.NoDetectedProblems(true)); else ScenePatcherUi.Line(builder, ReplacementMarkerIdState.NoDetectedProblems(false), null, null);
            }
            var repaired = selected.Problems.Count != 0 ? host.MarkerIds.RepairedMarkerId() : null;
            foreach (var problem in selected.ProblemDetails)
                builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, ReplacementMarkerIdState.ProblemText(problem, repaired, selected.MarkerLocation?.Segment)));
            if (selected.Problems.Count != 0) host.Guided.DrawProblemTasks(builder);
            host.MarkerIds.DrawDuplicateIdTasks(builder);
            if (selected.Information.Count != 0) { ScenePatcherUi.Section(builder, "Information"); foreach (var line in selected.Information) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line)); }
            if (selected.Notes.Count != 0) { ScenePatcherUi.Section(builder, "Inspection notes"); foreach (var note in selected.Notes) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(note)); }
            if (selected.InspectionOnly == null && SceneObjectRules.InFamilies(selected.Family)) {
                ScenePatcherUi.Section(builder, "Use in the game");
                ScenePatcherUi.PlainLabel(builder, ObjectUse.UseInGame(selected, selected.GroupPath != null ? InventoryPresentationState.GroupOf(host.Inventory, selected) : null, host.Inventory?.IsStale == true, OutlinerGrouping.StandsAlone(host.Inventory?.Entries, selected),
                    host.Inventory == null ? null : OutlinerGrouping.ListedClass(host.Inventory.Entries, selected).Category));
            }
            if (TeleportNameField.Shows(selected)) DrawTeleportName(builder);
            if (selected.Family == SpawnPoints.Family) {
                ScenePatcherUi.Section(builder, "Use in the game");
                foreach (var use in SpawnPoints.Uses(selected.Bindings, SpawnPointFamily.NativeSpawnCount(), SpawnPoints.Rank(selected, host.Inventory?.Entries))) ScenePatcherUi.PlainLabel(builder, use);
            }
            if (selected.FamilyId == FamilyId.BridgeConstruction) {
                ScenePatcherUi.Section(builder, "Use in the game");
                ScenePatcherUi.PlainLabel(builder, "This controller uses its construction segments' state to show or hide the objects it lists, such as bridge steel and abutments.");
                ScenePatcherUi.PlainLabel(builder, "If you rebuild the track, set the construction segments again on the Connections tab.");
            }
            ScenePatcherUi.Section(builder, "State");
            if (HoldWarning is string warning) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, warning));
            ScenePatcherUi.Field(builder, "Enabled", EnabledText()).Tooltip("Enabled", "Whether this object is active in the scene.");
            if (FollowsGroup) ScenePatcherUi.Field(builder, "Track group", ObjectOperations.TrackGroup(host.Editable));
            ScenePatcherUi.FieldLabel(builder, "Supported edits");
            foreach (var line in SupportedEdits.Lines(InspectedEdits())) ScenePatcherUi.PlainLabel(builder, line);
            if (host.IsRefusedEquipment)
                ui.ActionRow(builder, new[] { ScenePatcherUi.Slot("Why this equipment cannot be edited", "Open the guide's refusal reasons in your browser.", null, () => GuideLinks.Open(GuideLinks.EquipmentRefusal)) }, null);
            if (selected.Family == StarterPlacements.Family) {
                ScenePatcherUi.Section(builder, "Used by");
                var readers = selected.Bindings.Where(IsReader).ToArray();
                if (readers.Length == 0) ScenePatcherUi.Line(builder, "No active setup", null, null);
                foreach (var line in readers) ScenePatcherUi.PlainLabel(builder, line.Substring("Read by ".Length));
            }
            ScenePatcherUi.Section(builder, "Identity");
            ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.Target(selected.Identity, ReferenceReadout.Current(ReferenceStatus.Observed, host.Inventory?.IsStale == true))));
            ScenePatcherUi.Field(builder, "Structure", selected.Identity.Structure ?? "None");
            if (selected.Identity.PadMarkerId != null)
                ScenePatcherUi.Field(builder, "Pad marker ID", ReferenceReadout.Id(ReferenceKind.Marker, selected.Identity.PadMarkerId, ReferenceReadout.Current(ReferenceStatus.Observed, host.Inventory?.IsStale == true), captionNamesKind: true))
                    .Tooltip("Pad marker ID", "The marker ID of this crossing's pad. Other crossbucks share this path, so the scene patch file names this crossbuck by its path and this ID.");
            if (selected.Identity.MarkerId != null)
                ScenePatcherUi.Field(builder, ObjectOperations.KeyMarkerIdField, ReferenceReadout.Id(ReferenceKind.Marker, selected.Identity.MarkerId, ReferenceReadout.Current(ReferenceStatus.Observed, host.Inventory?.IsStale == true), captionNamesKind: true)).Tooltip(ObjectOperations.KeyMarkerIdField, ObjectOperations.KeyMarkerIdTooltip);
            if (selected.Identity.MapPosition != null)
                ScenePatcherUi.Field(builder, ObjectOperations.KeyPositionField, ObjectOperations.KeyPosition(selected.Identity.MapPosition)).Tooltip(ObjectOperations.KeyPositionField, ObjectOperations.KeyPositionTooltip);
            ui.DisclosureSection(builder, "Dependencies", dependenciesLong, () => dependenciesLong = !dependenciesLong);
            if (selected.Dependencies.Count == 0 && selected.DependencyReferences.Count == 0 && selected.HierarchyDependencies.Count == 0) ScenePatcherUi.Line(builder, "None observed", null, null);
            if (selected.MarkerIdNote != null) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(selected.MarkerIdNote));
            foreach (var reference in selected.DependencyReferences) ui.ReferenceField(builder, reference);
            foreach (var line in selected.Dependencies) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
            foreach (var line in HierarchyReference.Describe(selected.HierarchyDependencies, selected.Identity, !dependenciesLong, host.Inventory?.IsStale == true)) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
            ui.DisclosureSection(builder, "Runtime state", runtimeLong, () => runtimeLong = !runtimeLong);
            if (selected.RuntimeState.Count == 0 && selected.RuntimeReferences.Count == 0) ScenePatcherUi.Line(builder, "None observed", null, null);
            foreach (var line in selected.RuntimeState) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
            foreach (var line in HierarchyReference.Describe(selected.RuntimeReferences, selected.Identity, !runtimeLong, host.Inventory?.IsStale == true)) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
        }

        OutlinerGrouping.CrossingHolder CrossingOfSelected() =>
            OutlinerGrouping.GroupPathOf(host.Inventory?.Entries, host.Selected) != null || SelectedSeparateFromGroup ? null : OutlinerGrouping.CrossingOf(host.Inventory?.Entries, host.Selected);
        // A separate part goes back only to a listed group that still stands.
        bool SelectedSeparateFromGroup => host.Selected?.SeparatePart == true && OutlinerGrouping.ShowsSeparateGroup(host.Inventory?.Entries, host.Selected);
        // True for a part of a group, a separate part of a standing group and a part of a crossing: each has a group to go back to.
        internal bool SelectedHasGroup => OutlinerGrouping.GroupPathOf(host.Inventory?.Entries, host.Selected) != null || SelectedSeparateFromGroup || CrossingOfSelected() != null;
        internal UiAct SelectGroupAct() {
            if (CrossingOfSelected() != null)
                return ScenePatcherUi.Slot("Select group", ObjectLabels.SelectGroupTip, null, () => {
                    var crossing = CrossingOfSelected();
                    if (crossing?.Row != null) InspectHolder(crossing.Row);
                    else if (crossing != null) host.Outliner.SelectCrossingNode(crossing.NodeKey, crossing.Node);
                });
            return ScenePatcherUi.Slot("Select group", ObjectLabels.SelectGroupTip,
                InventoryPresentationState.SelectableGroupOf(host.Inventory, host.Selected) == null ? "this part's group isn't in the inventory. " + WindowGuidance.ClickRefresh : null,
                () => InspectHolder(InventoryPresentationState.SelectableGroupOf(host.Inventory, host.Selected)));
        }

        void InspectHolder(SceneObservation entry) {
            if (entry == null || !InventoryPresentationState.CanSelect(host.Inventory, entry)) return;
            host.CrossingConnections.LeaveCircuitEditor(() => {
                host.CancelGizmo(); host.ClearSnap();
                host.Selected = InventoryPresentationState.CurrentSelection(host.Inventory, entry);
                host.ReadPlacement();
            });
        }

        internal string EnabledText() {
            var own = OwnActivity(host.Selected);
            var switchedOff = host.Selected.Handle is GameObject shown && GroupWorld.OffThroughProgression(shown);
            return own ? (switchedOff ? GameSwitchActivity.SwitchedOffByGame : host.Selected.Active ? "Yes" : "Yes (a parent is inactive)") : "No";
        }
        internal static bool IsReader(string line) => line.StartsWith(StarterPlacements.ReaderPrefix, StringComparison.Ordinal);

        // Checked about twice a second: a resolve walks the loaded objects at the path.
        object sharedOf; int sharedFrame = -100; Refusal shared;
        Refusal SharedTarget(SceneObservation selected) {
            if (ReferenceEquals(sharedOf, selected) && Time.frameCount < sharedFrame + 30) return shared;
            sharedOf = selected; sharedFrame = Time.frameCount;
            try {
                var count = host.Capabilities?.Matching(selected.Identity).Count ?? 1;
                shared = count > 1 ? new Refusal(RefusalCode.SharedPath, PatchEngine.InspectedShared(selected.Identity, count).TrimEnd('.')) : null;
            } catch { shared = null; }
            return shared;
        }

        internal IReadOnlyList<SupportedEdits.Edit> InspectedEdits() {
            var selected = host.Selected;
            if (selected == null) return Array.Empty<SupportedEdits.Edit>();
            var target = selected.Handle as GameObject;
            var editable = host.Editable;
            var live = new SupportedEdits.Live {
                Present = selected.Handle is GameObject, Enabled = OwnActivity(selected), HoldsConstructionSegments = host.HoldsConstructionSegments,
                StartersError = NativeSceneObjects.StartersError,
            };
            live.DuplicateReason = DuplicatePanel.RuleRefusal(selected);
            if (editable && target != null) live.SharedTarget = SharedTarget(selected);
            if (editable && target != null) {
                live.ActivitySwitched = selected.GroupPath != null || selected.FamilyId.IsSceneObjectGroup() ? GroupWorld.ActivityProblemRefusal(target) : host.IsEquipment ? CrossingDeviceWorld.ActivityProblemRefusal(target) : null;
                live.DisableProblem = GroupWorld.DisableProblemRefusal(target);
            }
            if (target != null) {
                if (ObjectOperations.EditsCoverage(selected.Identity))
                    live.WholeMoveReason = host.CrossingCoverageScene?.MovesSetup == true ? null : new Refusal(RefusalCode.GameBuild);
                else if (selected.Identity.Structure == CrossingObjectScene.Structure)
                    live.WholeMoveReason = host.CrossingObjectScene?.MovesCrossing == true ? null : new Refusal(RefusalCode.GameBuild);
            }
            if (ObjectOperations.EditsCoverage(selected.Identity) && host.Attachment != null) {
                ReadCrossingBell(selected.Identity, out var bellProblem);
                live.BellSoundReason = bellProblem;
            }
            if (host.MarkerIds.SupportsReplacementId) {
                var reading = host.MarkerIds.ReadSharers();
                live.MarkerIdReason = ReplacementMarkerIdState.MarkerIdUnavailableRefusal(selected.Family, true, reading.Underlying, reading.Sharers.Count, host.MarkerIds.HasMarkerIdValue(selected.Identity));
            }
            return SupportedEdits.Of(selected, live);
        }

        internal string EditUnavailable(string edit) => SupportedEdits.ReasonOf(InspectedEdits(), edit);

        internal void DrawPlacement(UIPanelBuilder builder) {
            if (host.IsPad) {
                ScenePatcherUi.PlainLabel(builder, "The track binding places this pad. Use the Connections tab to move it along the track.");
                return;
            }
            var selected = host.Selected;
            var edits = InspectedEdits();
            var moveBlock = SupportedEdits.ReasonOf(edits, SupportedEdits.Move);
            if (moveBlock != null) placementMode = SupportedEdits.NumericMode;
            if (selected.Family == StarterPlacements.Family) {
                var point = host.InspectedTrackPoint();
                ScenePatcherUi.Field(builder, "Track point", point == null ? "None: " + (host.FocusUnavailable() ?? StarterPlacements.NoTrackPoint) : String.Join(", ", point.Select(ShownNumber.Text)))
                    .Tooltip("Track point", "Where the start setup places the front of this marker's car cut, in map coordinates. Focus goes here.");
            }
            var groupCenter = host.InspectedGroupPiece(selected) != null;
            string Caption(int group) => group == 0 ? EnteredEditValues.PositionCaption(groupCenter) : EnteredEditValues.PlacementGroups[group];
            string ValueTip(int group) => group != 0 ? "Rotation in degrees" : groupCenter ? EnteredEditValues.GroupCenterTip : "Map coordinates";
            var refusal = SupportedEdits.WholeMoveRefusal(selected, moveBlock);
            if (refusal != null) {
                ScenePatcherUi.PlainLabel(builder, refusal);
                for (var group = 0; group < 2; group++) {
                    builder.Spacer(6f);
                    ui.ValueRow(builder, Caption(group), EnteredEditValues.PlacementUnits[group], EnteredEditValues.Axes, host.PlacementFields, group * 3, moveBlock, null, column => true);
                }
                return;
            }
            var tips = new[] { "Enter a position in map coordinates and a rotation in degrees.", "Drag the native map editor's Move or Rotate gizmo in the world.",
                "Move the object once onto a chosen track or endpoint.", "Keep the object's placement relative to a chosen track or endpoint." };
            builder.AddSegmentedControlCompact(segments => {
                foreach (var i in SupportedEdits.PlacementModes(selected)) {
                    var mode = i;
                    var modeBlock = SupportedEdits.ModeBlock(edits, i, !host.IsRefusedEquipment);
                    segments.AddSegment(PlacementModes[i], placementMode == i, ui.Presentation.Action(() => { if (modeBlock == null) host.ChangePlacementMode(mode); }))
                        .Inactive(modeBlock != null).Tooltip(PlacementModes[i], SupportedEdits.ModeTip(i, tips[i], modeBlock, moveBlock ?? host.EditBlock()));
                }
            }, true);
            var block = moveBlock ?? host.EditBlock();
            if (placementMode == 0) {
                for (var group = 0; group < 2; group++) {
                    if (group != 0) builder.Spacer(6f);
                    ui.ValueRow(builder, Caption(group), EnteredEditValues.PlacementUnits[group], EnteredEditValues.Axes, host.PlacementFields, group * 3, block, ValueTip(group), column => true);
                }
            } else if (placementMode == 1) {
                builder.AddSegmentedControlCompact(tools => {
                    foreach (var tool in new[] { global::UI.Gizmos.TransformGizmoMode.Move, global::UI.Gizmos.TransformGizmoMode.Rotate }) {
                        var chosen = tool; var name = tool == global::UI.Gizmos.TransformGizmoMode.Move ? "Move" : "Rotate";
                        var toolBlock = ChoiceBlock;
                        tools.AddSegment(name, gizmoTool == tool, ui.Presentation.Action(() => {
                            if (host.Selection?.Pending != null || toolBlock != null) return;
                            gizmoTool = chosen; host.Gizmo?.SetMode(chosen); WorldInputHooks.PlacementAction();
                        })).Inactive(toolBlock != null).Tooltip(name, EditReasons.Tooltip(tool == global::UI.Gizmos.TransformGizmoMode.Move ? "Drag the native map editor's Move gizmo in the world." : "Drag the native map editor's Rotate gizmo in the world.", toolBlock));
                    }
                }, true);
                var live = new TMP_Text[2];
                for (var group = 0; group < 2; group++) {
                    if (group != 0) builder.Spacer(6f);
                    live[group] = ui.ValueRow(builder, Caption(group), EnteredEditValues.PlacementUnits[group], EnteredEditValues.Axes, host.PlacementFields, group * 3, "The current placement updates as you drag the gizmo.", null, column => true);
                }
                gizmoPlacement = live;
                ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + ScenePatcherUi.Literal(block ?? ChoiceBlock ?? (host.Gizmo?.Shown == true ? host.Gizmo.State : "The gizmo appears on the object in the world.")) + "</style>");
            } else if (placementMode == 2) {
                var offered = host.ChoosingSnap && host.Selection?.Pending != null ? host.Selection.Find(host.Selection.Pending.Candidate) : null;
                ScenePatcherUi.Field(builder, "Target", host.PreparedSnap != null ? ReferenceReadout.Selection(host.PreparedSnap.Identity, ReferenceStatus.Observed)
                    : offered != null ? "Candidate: " + ReferenceReadout.Selection(offered.Choice.Identity, ReferenceStatus.Observed) : "None");
                ScenePatcherUi.Field(builder, "Position", host.PreparedSnap == null ? "None" : String.Join(", ", host.PreparedSnap.Placement.Position.Select(ShownNumber.Text)));
                ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + (host.PreparedSnap != null ? "Click Apply to move the object to this position."
                    : offered != null ? "Click Confirm to select this candidate, then click Apply to move the object."
                    : host.ChoosingSnap ? "Select a track or endpoint in the world."
                    : "Click Track or Node and select it in the world. Click Confirm, then Apply.") + "</style>");
            } else {
                FollowingPlacement following = null;
                if (block == null && host.TrackPoses != null) try { following = host.Attachment.Session.FollowingOf(selected.Identity); } catch { }
                var picked = FollowTarget();
                if (following != null) {
                    ScenePatcherUi.Field(builder, "Following", ScenePatcherUi.Breakable(ReferenceReadout.FollowAnchor(following.Anchor, NativeTrackPoses.FollowAnchorStatus(following.Anchor))));
                    ScenePatcherUi.Field(builder, "Offset", String.Join(", ", following.Offset.Select(ShownNumber.Text)));
                }
                if (picked != null) ScenePatcherUi.Field(builder, "Picked", ScenePatcherUi.Breakable(ReferenceReadout.Selection(picked.Identity, ReferenceStatus.Observed)));
                if (following == null && picked == null) ScenePatcherUi.Field(builder, "Following", "Nothing");
                ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + (picked != null ? "Click Start to keep the object's placement relative to the selected track or endpoint."
                    : following != null ? "Click Stop to end following, or click Track or Node to select a new follow anchor."
                    : "Click Track or Node and select it in the world. Click Confirm, then Start.") + "</style>");
            }
        }

        ConfirmedSelection ConfirmedForInspected => host.Selection?.ConfirmedFor(host.Selected) == true ? host.Selection.Confirmed : null;
        ConfirmedSelection FollowTarget() {
            var confirmed = host.Selection?.Confirmed;
            return confirmed != null && host.Selected != null && confirmed.Identity.Kind != SelectionKind.SceneObject &&
                (confirmed.Source == null || confirmed.Source.Equals(SelectionIdentity.SceneObject(host.Selected.Identity))) ? confirmed : null;
        }

        string ReadCrossingBell(TargetIdentity identity, out Refusal problem) {
            try {
                var sound = host.Attachment.Session.CrossingBell(identity);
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
            var identity = host.Selected.Identity;
            var block = host.EditBlock();
            string current = null;
            IReadOnlyList<CrossingBellOption> options = Array.Empty<CrossingBellOption>();
            if (host.Attachment != null) {
                current = ReadCrossingBell(identity, out var problem);
                block = block ?? EditReasons.Short(problem);
                if (current != null) {
                    try { options = host.Attachment.Session.CrossingBellOptions(identity); }
                    catch (Exception e) { block = block ?? EditReasons.Message(Refusal.CodeOf(e), PatcherLog.Reason(e, useBaseException: true)); }
                }
            }
            if (options.Count == 0) block = block ?? EditReasons.GameBuild;
            var names = options.ToLookup(option => option.Name, StringComparer.OrdinalIgnoreCase);
            var labels = options.Select(option => BellOptionLabel(option, names[option.Name].Count() > 1)).ToList();
            var currentIndex = options.ToList().FindIndex(option => option.Identifier == current);
            var recorded = current == CrossingBellChoice.Default ? host.Attachment?.Session.RecordedCrossingBell(identity) : null;
            if (recorded != null && recorded != current) { currentIndex = labels.Count; labels.Add("Default (saved sound unavailable)"); }
            else if (currentIndex < 0) { currentIndex = labels.Count; labels.Add(current == CrossingBellChoice.None ? "None" : current == CrossingBellChoice.Default ? "Default" : current ?? "Unavailable"); }
            var picker = builder.AddDropdown(labels, currentIndex, index => {
                if (index >= options.Count || index == currentIndex) return;
                ui.Presentation.Action(() => host.Edit(BellSound, SupportedEdits.BellSound,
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
        internal bool HoldsBinding => SupportedEdits.HoldsBinding(host.Selected?.Family);
        internal string CoveragePickBlock => ChoiceBlock ?? host.EditBlock() ?? (host.Selection == null ? "World selection is unavailable." : null);

        void DrawConnections(UIPanelBuilder builder) {
            var selected = host.Selected;
            if (host.IsStarter) { DrawStarterLocation(builder); return; }
            if (host.HoldsConstructionSegments) { DrawConstructionSegments(builder); return; }
            if (ObjectOperations.EditsCoverage(selected.Identity)) { host.CrossingConnections.Draw(builder); return; }
            var pad = selected.Identity.Structure == CrossingPadScene.Structure;
            var marker = pad || selected.Identity.Structure == TrackMarkerScene.Structure || selected.Identity.Structure == MilepostScene.Structure;
            var block = marker ? host.EditBlock() : BindingUnavailable();
            if (HoldsBinding) {
                ScenePatcherUi.Section(builder, "Replacement targets");
                ReplacementRow(builder);
                ScenePatcherUi.Section(builder, pad ? "Crossing pad binding" : "Track binding");
                var locationTip = pad
                    ? "Click Set to rebuild the visible pad at the entered track location. The scene object's position stays the same. Enter a or b in End. Enter the distance from that end in meters. The patcher saves the distance from end a. You can also drag the gizmo to move the pad along the segment."
                    : "The marker's registered track location. Enter a or b in End. Changing the binding leaves the object in place.";
                ui.ValueRow(builder, "Track location", "m", new[] { "Segment", "End", "Distance" }, host.BindingFields, 0, block,
                    locationTip, column => column == 2, pad ? SegmentLengthLabel : (Action<UIPanelBuilder>)null);
                if (pad) host.PadBinding.SetPadEndNote(ScenePatcherUi.Line(builder, "<style=Footnote>" + ScenePatcherUi.Literal(host.PadBinding.PadEndNoteNow()) + "</style>", null, null).GetComponentInChildren<TMP_Text>(true));
                if (pad && host.PadBinding.Shown) ScenePatcherUi.WrappedLine(builder, "<style=Footnote>" + ScenePatcherUi.Literal(PadBindingWindow.PadGizmoState(false)) + "</style>");
                ui.DrawBindingProposal(builder, host.BindingFields, block);
                ui.CurrentMarkerBinding(builder, pad ? "Track binding" : null);
            }
            if (pad) DrawPadLength(builder);
            if (marker) host.MarkerIds.Draw(builder);
            var others = selected.Bindings.Where(line => !line.StartsWith("Marker", StringComparison.Ordinal) && !IsReader(line));
            ui.ObservedBindings(builder, selected.ConnectionReferences, others, showNoneIfEmpty: true,
                beforeReferences: !HoldsBinding && selected.MarkerId != null ? (Action)(() => ui.CurrentMarkerBinding(builder, "Track binding")) : null,
                interactive: selected.Interactive);
        }

        void DrawPadLength(UIPanelBuilder builder) {
            var identity = host.Selected.Identity;
            var block = host.EditBlock() ?? EditUnavailable(SupportedEdits.PadLength);
            var canClear = false;
            if (block == null) try { canClear = host.Attachment.Session.HasPadLength(identity); } catch { }
            ui.ValueRow(builder, PadLengthPlace, "m", new[] { "Length" }, host.PadLengthFields, 0, block,
                "The total length of the pad along the track. Changing it rebuilds the pad at its track location.", _ => true, fieldWidth: 88, valueActions: new[] {
                    ScenePatcherUi.Slot("Set length", "Rebuild the pad with this length.", block, () => SetPadLength(identity)),
                    ScenePatcherUi.Slot("Clear length", "Restore the pad's length without this mod's setting.",
                        block ?? (canClear ? null : "This mod doesn't set a length for this pad."),
                        () => host.Edit(PadLengthPlace, "Clear pad length", (session, inspection) => session.SetPadLength(identity, null, inspection), submitted: host.PadLengthFields)) });
        }

        void SetPadLength(TargetIdentity identity) {
            if (!EnteredEditValues.Entered(host.PadLengthFields[0], host.Selected.PadLength ?? Double.NaN, out var length)) {
                host.Feedback.Refuse(PadLengthPlace, "Set pad length", CrossingPadScene.InvalidLength);
                return;
            }
            host.Edit(PadLengthPlace, "Set pad length", (session, inspection) => session.SetPadLength(identity, length, inspection), submitted: host.PadLengthFields);
        }

        internal UiAct[] ReplacementActs() {
            var selected = host.Selected;
            if (host.IsStarter) {
                var busy = host.EditBlock() ?? (host.Selection == null ? "World selection is unavailable." : ChoiceBlock);
                return new[] { ScenePatcherUi.Slot("Segment", "Click the track where the front of the car cut belongs and confirm the segment. The fields take the segment and the distance of the click from end a.", busy, () => host.BeginSelection(SelectionKind.TrackSegment, selected), "Place on a segment") };
            }
            if (host.HoldsConstructionSegments) {
                var busy = host.EditBlock() ?? (host.Selection == null ? "World selection is unavailable." : ChoiceBlock);
                return new[] { ScenePatcherUi.Slot("Segment", "Select a track segment in the world and click Confirm. Click Picked to add it to the construction segments that control which bridge parts the game shows.", busy, () => host.BeginSelection(SelectionKind.TrackSegment, selected, trackPurpose: TrackPickPurpose.ConstructionBinding), "Replacement segment") };
            }
            var marker = selected.Identity.Structure == CrossingPadScene.Structure || selected.Identity.Structure == TrackMarkerScene.Structure || selected.Identity.Structure == MilepostScene.Structure;
            var reason = selected.FamilyId == FamilyId.StarterPlacement ? "Set this marker's track location with Set track location."
                : !marker ? (HoldsBinding ? BindingUnavailable() : "This object doesn't take a track binding. Replacement targets are only for crossing pads, track markers, and mileposts.") : host.Selection == null ? "World selection is unavailable." : ChoiceBlock;
            // A crossing pad is bound only to track, so no scene object can stand in for its binding.
            var pad = selected.Identity.Structure == CrossingPadScene.Structure;
            return new[] {
                pad ? default(UiAct) : ScenePatcherUi.Slot("Object", "Select a replacement object in the world and click Confirm.", reason, () => host.BeginSelection(SelectionKind.SceneObject, selected), "Replacement object"),
                ScenePatcherUi.Slot("Segment", "Select a track segment in the world and click Confirm.", reason, () => host.BeginSelection(SelectionKind.TrackSegment, selected, trackPurpose: marker ? TrackPickPurpose.MarkerBinding : TrackPickPurpose.Other), "Replacement segment"),
                ScenePatcherUi.Slot("Node", "Select a track node in the world and click Confirm.", reason, () => host.BeginSelection(SelectionKind.TrackNode, selected), "Replacement node")
            }.Where(act => act.Label != null).ToArray();
        }

        void ReplacementRow(UIPanelBuilder builder) => ui.ActionRow(builder, ReplacementActs(), null);

        void DrawConstructionSegments(UIPanelBuilder builder) {
            var block = host.EditBlock();
            ScenePatcherUi.Section(builder, "Replacement targets");
            ReplacementRow(builder);
            ScenePatcherUi.Section(builder, "Construction segments");
            ScenePatcherUi.PlainLabel(builder, ConstructionSegmentEditing.ConstructionSegmentsEffect);
            ui.ValueRow(builder, "Segments", null, new[] { "IDs" }, host.SegmentFields, 0, block,
                "The game uses these segments' construction state to show or hide bridge parts. Enter segment IDs separated by commas and click Set. The bridge stays in place.", column => false);
            ui.ObservedBindings(builder, host.Selected.ConnectionReferences, host.Selected.Bindings.Where(line => !IsReader(line)), showNoneIfEmpty: true,
                interactive: host.Selected.Interactive);
        }

        void ApplySegments() {
            var identity = host.Selected.Identity;
            var ids = ConstructionSegmentEditing.SegmentIds(host.SegmentFields[0]);
            if (ids.Count == 0) { host.Feedback.Refuse(PatcherBehaviour.SegmentsPlace, "Construction segments", "the segment ID list is empty. Enter at least one segment ID."); return; }
            host.Edit(PatcherBehaviour.SegmentsPlace, "Construction segments", (current, inspection) => current.SetConstructionSegments(identity, ids, inspection), true, submitted: host.SegmentFields);
        }

        bool HasBindingValue(TargetIdentity identity) { try { return host.Attachment != null && identity != null && host.Attachment.Session.HasTrackBinding(identity); } catch { return false; } }
        bool HasSegmentValue(TargetIdentity identity) { try { return host.Attachment != null && identity != null && host.Attachment.Session.HasConstructionSegments(identity); } catch { return false; } }
        bool HasStarterTrack(TargetIdentity identity) { try { return host.Attachment != null && identity != null && host.Attachment.Session.HasStarterTrack(identity); } catch { return false; } }
        bool HasActivityValue(TargetIdentity identity) { try { return host.Attachment != null && identity != null && host.Attachment.Session.HasActivityValue(identity); } catch { return false; } }

        void DrawStarterLocation(UIPanelBuilder builder) {
            var selected = host.Selected;
            var block = host.EditBlock();
            ScenePatcherUi.Section(builder, "Place on the track");
            ReplacementRow(builder);
            ScenePatcherUi.Section(builder, "Track location");
            ui.ValueRow(builder, "Track location", "m", new[] { "Segment", "End", "Distance" }, host.BindingFields, 0, block,
                "The front of the car cut starts at this track location. The cut extends toward the end you enter (a or b). When you click Set, the patcher uses the game's placement rule to check this cut with the setup's other cuts.", column => column == 2);
            ui.DrawBindingProposal(builder, host.BindingFields, block);
            ui.CurrentMarkerBinding(builder, "Current track location");
            foreach (var reference in selected.ConnectionReferences) ui.ReferenceField(builder, reference);
            host.MarkerIds.Draw(builder);
            var readers = selected.Bindings.Where(IsReader).ToArray();
            ScenePatcherUi.Section(builder, "Starting cars");
            var wreckBlock = EditUnavailable(SupportedEdits.Wreck) ?? block;
            var identity = selected.Identity;
            var wreckRow = builder.HStack(row => {
                row.AddToggle(() => host.InspectedWreck() == true, value => host.Edit(PatcherBehaviour.WreckPlace, StarterPlacements.WreckAction(value), (current, inspection) => current.SetStarterWreck(identity, value, inspection)), wreckBlock == null);
                row.AddLabel("Start derailed");
            }).Height(ScenePatcherUi.RowHeight);
            if (wreckBlock != null) foreach (var text in wreckRow.GetComponentsInChildren<TMP_Text>(true)) text.alpha = InactiveStyle.Alpha;
            wreckRow.Tooltip("Start derailed", EditReasons.Tooltip("Start this car cut derailed. To remove the mod's value, choose the setting the car cut has without this mod.", wreckBlock));
            ScenePatcherUi.Section(builder, "Used by");
            if (readers.Length == 0) ScenePatcherUi.Line(builder, "No active setup", null, null);
            foreach (var line in readers) ScenePatcherUi.PlainLabel(builder, line.Substring("Read by ".Length));
        }

        void DrawChanges(UIPanelBuilder builder) {
            var selected = host.Selected;
            ScenePatcherUi.Section(builder, "This mod");
            var changed = IsChanged(selected);
            var shownFailure = FailureOf(selected);
            ScenePatcherUi.FieldMarkup(builder, "Object", ChangesBadge(changed, shownFailure)).Tooltip("Object state", ChangesStateTip);
            // An unchanged part still lists the modification of the group it moves with.
            if (host.Attachment != null) {
                IReadOnlyList<string> lines = null;
                try { lines = InventoryPresentationState.ChangeLines(host.Attachment.Session, host.Inventory?.Entries, selected, host.InspectedGroupPiece(selected) != null); } catch { }
                if (lines != null) foreach (var line in lines) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(line));
            }
            if (!HasTerrain) return;
            ScenePatcherUi.Section(builder, "Terrain");
            var text = TerrainLine(out var failed);
            if (failed) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, text)); else ScenePatcherUi.PlainLabel(builder, text);
        }

        internal string TerrainLine(out bool failed) {
            var problem = (string)null;
            var output = host.Attachment == null || !host.Editable ? DependentOutput.None : host.InspectedOutput.Of(host.Attachment.Session, host.Selected, out problem);
            failed = problem != null;
            var own = TerrainOutput.Line(problem, output.Error, output.Settled, PatcherBehaviour.JoinItems(output.Completed), PatcherBehaviour.JoinItems(output.Outstanding), output.Completed.Count != 0);
            if (problem != null || output.Error != null || output.Completed.Count != 0 || output.Outstanding.Count != 0 || host.Selected.GroupPath == null) return own;
            var group = InventoryPresentationState.GroupOf(host.Inventory, host.Selected);
            if (group == null || host.Attachment == null) return own;
            var groupProblem = (string)null;
            var held = inspectedGroupOutput.Of(host.Attachment.Session, group, out groupProblem);
            if (groupProblem != null || (held.Error == null && held.Completed.Count == 0 && held.Outstanding.Count == 0)) return own;
            var text = TerrainOutput.Line(null, held.Error, held.Settled, PatcherBehaviour.JoinItems(held.Completed), PatcherBehaviour.JoinItems(held.Outstanding), held.Completed.Count != 0);
            return TerrainOutput.GroupLine(ReferenceReadout.Target(group.Identity, ReferenceReadout.Current(ReferenceStatus.Observed, host.Inventory?.IsStale == true)),
                text, held.Error != null, OutlinerGrouping.DissolvedGroupOf(host.Inventory?.Entries, host.Selected) != null);
        }

        internal bool HasTerrain => host.Selected != null && (host.Selected.Identity.Structure == LocationSigns.Structure || host.Selected.GroundMask != null);

        internal void ShowLiveGizmoDrag() {
            var dragging = host.Gizmo?.Active == true;
            if (gizmoDragMessage != null && gizmoDragMessage.activeSelf != dragging) gizmoDragMessage.SetActive(dragging);
            var padDragging = host.PadBinding.Dragging;
            if (padDragMessage != null && padDragMessage.activeSelf != padDragging) padDragMessage.SetActive(padDragging);
        }

        internal void ShowLivePlacement() {
            if (gizmoPlacement == null || host.Selected == null || placementMode != SupportedEdits.GizmoMode) return;
            string[] values = null;
            try {
                if (host.Gizmo != null && host.Gizmo.TryPlacement(out var map, out var rotation)) {
                    var angles = rotation.eulerAngles;
                    values = new[] { map.x, map.y, map.z, angles.x, angles.y, angles.z }.Select(v => ShownNumber.Text(v)).ToArray();
                } else if (host.Selected.Position.Count == 3 && host.Selected.Rotation.Count == 4) values = host.CurrentPlacement();
            } catch { }
            if (values == null) return;
            for (var i = 0; i < gizmoPlacement.Length && i < 2; i++) {
                var text = EnteredEditValues.RunningLine(EnteredEditValues.Axes, values.Skip(i * 3).Take(3).ToArray(), EnteredEditValues.PlacementUnits[i]);
                if (gizmoPlacement[i] != null && gizmoPlacement[i].text != text) gizmoPlacement[i].text = text;
            }
        }

        void SegmentLengthLabel(UIPanelBuilder row) {
            var label = row.AddLabel("<style=FieldLabel>" + ScenePatcherUi.Literal(host.PadBinding.SegmentLengthNow() ?? "") + "</style>", text => text.verticalAlignment = VerticalAlignmentOptions.Bottom);
            label.Tooltip("Segment length", PadBindingWindow.SegmentLengthTip);
            host.PadBinding.SetSegmentLengthText(label.GetComponentInChildren<TMP_Text>(true));
            ui.AddTyped(host.PadBinding.ShowSegmentLength);
        }

        void DrawFooter(UIPanelBuilder builder) {
            DrawMessages(builder, host.FilePanel.Locked ? ScenePatcherUi.FilePanelMessageHeight : ScenePatcherUi.InspectorMessageHeight);
            ui.ActionRow(builder, host.Guided.Enabled && !host.FilePanel.Locked && !host.Duplicate.Open && host.Selection?.Pending == null ? host.Guided.Acts() : FooterActs(), host.WindowLockReason);
        }

        internal LayoutElement DrawMessages(UIPanelBuilder builder, float messageHeight) {
            builder.AddHRule();
            var pending = host.Selection?.Pending;
            string source = null, state = "";
            if (pending == null) candidateDetails = false;
            var session = host.Attachment?.Session;
            var confirmation = host.Selection?.Confirmed;
            var confirmedForInspected = host.Selected != null && confirmation?.Source != null && confirmation.Source.Equals(SelectionIdentity.SceneObject(host.Selected.Identity));
            var primary = host.Feedback.Primary(session, host.Requests.Place != null, pending != null, confirmedForInspected);
            if (primary == EditFeedback.PrimaryMessage.Working) { source = host.Requests.Place; state = "In progress..."; }
            else if (primary == EditFeedback.PrimaryMessage.WorldChoice) {
                var candidate = host.Selection.Find(pending.Candidate);
                source = "World choice";
                var purpose = host.CrossingConnections.Choosing.HasValue ? pending.Purpose
                    : host.ChoosingSnap ? "Choose the snap target"
                    : pending.Kind == SelectionKind.SceneObject ? "Choose an object"
                    : pending.Kind == SelectionKind.TrackSegment ? "Choose a track"
                    : "Choose an endpoint";
                var intro = pending.ListOpen
                    ? ScenePatcherUi.Tint(ScenePatcherUi.Blue, pending.OfferCountText + " ") + ScenePatcherUi.Literal(pending.OfferListInstruction)
                    : ScenePatcherUi.Literal(purpose + " in the world.");
                var paused = pending.InspectOnly ? "" : ScenePatcherUi.Literal(" Map Editor selection is paused. Click Cancel to resume it.");
                var problem = pending.Problem == null || pending.Problem == PendingSelection.SeveralOffers ? ""
                    : " " + (PendingSelection.IsInstruction(pending.Problem) ? ScenePatcherUi.Literal(pending.Problem) : ScenePatcherUi.Tint(ScenePatcherUi.Red, pending.Problem));
                var blocker = host.InputBlocker.WorldInputProblem == null ? "" : " " + ScenePatcherUi.Tint(ScenePatcherUi.Red, host.InputBlocker.WorldInputProblem);
                var selectionError = host.SelectionProblem == null ? "" : " " + SelectionProblemMarkup;
                var candidateLine = "";
                if (candidate != null) {
                    var noun = pending.Kind == SelectionKind.SceneObject ? "Object" : "Candidate";
                    var choice = SelectionOffers.ChoiceLine(noun, pending.Number(candidate.Choice), pending.Offers.Count, candidate.Choice.Identity);
                    var action = host.ChoosingSnap
                        ? (host.Guided.Enabled ? " Click Confirm to choose this target, then click Next to review the snap." : " Click Confirm to choose this target. Click Apply to move the object.")
                        : pending.InspectOnly ? " Click Confirm to inspect this object." : " Click Confirm to select this target.";
                    candidateLine = "\n" + ScenePatcherUi.Tint(ScenePatcherUi.Blue, ScenePatcherUi.Breakable(choice)) + ScenePatcherUi.Literal(action);
                }
                var details = "";
                if (candidate != null && candidateDetails) {
                    if (candidate.Observation != null)
                        details += "\n" + ScenePatcherUi.Literal(ObjectLabels.ShownFamily(candidate.Observation, OutlinerGrouping.StandsAlone(host.Inventory?.Entries, candidate.Observation)) + (candidate.Observation.Active ? "" : " (inactive)"));
                    if (!String.IsNullOrEmpty(candidate.Details))
                        details += "\n" + ScenePatcherUi.Literal(candidate.Details);
                }
                state = intro + paused + problem + blocker + selectionError + candidateLine + details;
            } else if (host.Guided.Enabled && !String.IsNullOrEmpty(host.Guided.Recovery)) { source = "Guided task"; state = ScenePatcherUi.Literal(host.Guided.Recovery); }
            else if (primary == EditFeedback.PrimaryMessage.BackupDiagnosis) { source = ScenePatchFileRecoveryPanel.RecoveryPlace; state = ScenePatcherUi.Literal(EditFeedback.BackupNotice(session)); }
            else if (host.SelectionProblem != null) { source = host.SelectionProblem == WorldMarkingDiagnostics.DrawFailed ? null : "World choice"; state = SelectionProblemMarkup; }
            else if (primary == EditFeedback.PrimaryMessage.Reported) { state = null; }
            else if (primary == EditFeedback.PrimaryMessage.ConfirmedChoice) { source = "World choice"; state = ScenePatcherUi.Tint(ScenePatcherUi.Green, "Confirmed choice: " + ReferenceReadout.Selection(confirmation.Identity, ReferenceStatus.Observed)); }
            else if (!host.Guided.Enabled && host.Selected != null && host.FooterEditBlock() is string block) { source = "Editing"; state = ScenePatcherUi.Tint(ScenePatcherUi.Amber, EditReasons.EditingLine(block)); }
            else if (host.Feedback.Recovery?.Kind != FailureKind.IncompleteCleanup && host.Feedback.Recovery?.Kind != FailureKind.Blocked && CleanupState() is string cleanup) { source = "Editing"; state = ScenePatcherUi.Tint(ScenePatcherUi.Amber, cleanup); }
            else if (!host.Guided.Enabled && HoldWarning is string warning) { source = PatcherBehaviour.ActivityPlace; state = ScenePatcherUi.Tint(ScenePatcherUi.Amber, warning); }

            var messages = host.Feedback.Messages;
            var messageArea = ui.Presentation.Scroll(builder, messageHeight, lines => {
                gizmoDragMessage = ScenePatcherUi.MessageSlot(lines, PatcherBehaviour.GizmoPlace, ScenePatcherUi.Literal(GizmoController.DraggingState), false).gameObject;
                padDragMessage = ScenePatcherUi.MessageSlot(lines, PatcherBehaviour.BindingPlace, ScenePatcherUi.Literal(PadBindingWindow.PadGizmoDragging), false).gameObject;
                ShowLiveGizmoDrag();
                var firstReport = 0;
                if (!String.IsNullOrEmpty(state)) ScenePatcherUi.MessageSlot(lines, source, state, false);
                else if (messages.Count != 0) { ReportSlot(0); firstReport = 1; }
                if (host.PreparedSnap != null && host.Guided.Enabled && host.Guided.Step == GuidedTaskStep.Values)
                    ScenePatcherUi.MessageSlot(lines, GuidedTaskPanel.GuidedPlace, "Click Next to review the snap.", false);
                for (var i = firstReport; i < messages.Count; i++) ReportSlot(i);
                if ((primary == EditFeedback.PrimaryMessage.ConfirmedChoice || primary == EditFeedback.PrimaryMessage.Reported) && EditFeedback.HasBackupNotice(session))
                    ScenePatcherUi.MessageSlot(lines, ScenePatchFileRecoveryPanel.RecoveryPlace, ScenePatcherUi.Literal(EditFeedback.BackupNotice(session)), true);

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
            var pending = host.Selection?.Pending;
            if (pending != null) {
                var candidate = host.Selection.Find(pending.Candidate);
                var none = candidate == null ? "Click a marking or track in the world first." : null;
                return new[] {
                    ScenePatcherUi.Slot("Confirm", "Confirm the current candidate. This leaves the scene unchanged.", none, host.ConfirmSelection),
                    ScenePatcherUi.Slot("Cancel", "Cancel the world choice.", null, host.CancelSelection),
                    ScenePatcherUi.Slot("Focus", "Move the camera to the candidate.", none, () => {
                        try { if (candidate != null) PatcherBehaviour.JumpTo(candidate.Position); }
                        catch (Exception e) { host.SelectionProblem = "Camera focus unavailable: " + PatcherLog.Reason(e, useBaseException: true); }
                    }),
                    ScenePatcherUi.Slot("Details", "Show or hide details about the current candidate in the message area.", InspectorActions.CandidateDetailsReason(pending.Offers.Count), () => candidateDetails = !candidateDetails, "Candidate details")
                };
            }
            if (host.Gizmo?.Active == true) return new[] { ScenePatcherUi.Slot("Cancel", "Cancel the drag and restore the placement.", null, () => host.Gizmo?.Cancel(), "Cancel gizmo drag") };
            return new[] { RemoveModificationAct(), RecheckAct(), GuideAct() };
        }

        string ModificationBlock() => host.FilePanel.Locked ? host.FilePanel.LockReason : host.Selected == null ? "Inspect an object first." : host.IsStarter ? host.StarterBlock() : host.ObjectEditBlock();

        UiAct RemoveModificationAct() {
            var inspected = host.Selected;
            var identity = inspected?.Identity;
            // The part left in a dissolved group owns the group's modification too, so removal takes both.
            var targets = InventoryPresentationState.ChangeTargets(host.Inventory?.Entries, inspected);
            var unchanged = ModificationBlock() ?? (IsChanged(inspected) ? null : "This mod does not change this object.") ?? host.SeveralModificationsText;
            var modObject = false;
            try { modObject = identity != null && host.Attachment != null && host.Attachment.Session.IsModObject(identity); } catch { }
            var removeTip = modObject ? DuplicateState.RemoveTip
                : inspected != null && inspected.Identity.Structure == CrossingCoverageScene.Structure
                    ? "Remove this mod's modification. Each circuit returns to the coverage it would have without this modification. This mod's detection additions are deleted."
                    : "Remove this mod's modification. The object returns to its underlying state.";
            if (targets.Count > 1) return ScenePatcherUi.Slot(InspectorActions.RemoveModification, removeTip, unchanged, () => RemoveWithDissolvedGroup(inspected, targets));
            return ScenePatcherUi.Slot(InspectorActions.RemoveModification, removeTip, unchanged,
                () => host.CrossingConnections.ConfirmDiscard(() => host.EmptyFileCleanup.RemoveWithCleanup(identity, PatcherBehaviour.ModificationPlace, () => ReferenceEquals(inspected, host.Selected),
                    (choice, validateReview) => host.Edit(PatcherBehaviour.ModificationPlace, "Removal", (current, inspection) => {
                        validateReview?.Invoke();
                        var removed = EmptyFileCleanupPanel.RemoveModification(current, identity, inspection, choice);
                        if (removed?.Applied == true) host.CrossingConnections.CloseForm();
                        return removed;
                    }))));
        }

        void RemoveWithDissolvedGroup(SceneObservation inspected, IReadOnlyList<TargetIdentity> targets) {
            var session = host.Attachment?.Session;
            var own = false; var group = false;
            try { own = session != null && session.IsChanged(targets[0]); group = session != null && session.IsChanged(targets[1]); } catch { }
            var result = InventoryPresentationState.RemovalResult(own, group, targets[1]);
            host.CrossingConnections.ConfirmDiscard(() => host.EmptyFileCleanup.RemoveWithCleanup(targets, PatcherBehaviour.ModificationPlace, () => ReferenceEquals(inspected, host.Selected),
                (choice, validateReview) => host.Edit(PatcherBehaviour.ModificationPlace, "Removal", (current, inspection) => {
                    validateReview?.Invoke();
                    var removed = current.RemoveTogether(targets, inspection, choice);
                    if (removed?.Applied == true) host.CrossingConnections.CloseForm();
                    return removed;
                }, result: result)));
        }

        internal UiAct RecheckAct() {
            var identity = host.Selected?.Identity;
            var block = host.Attachment?.Session?.CleanupNeedsReload(identity) == true
                ? ModObjects.UnfinishedRemoval + " " + WindowGuidance.ReloadMapEditor : ModificationBlock();
            return ScenePatcherUi.Slot("Recheck", "Compare the object with the scene patch file after a failed edit. Apply the file's settings wherever they differ.", block, () => {
                host.Inspect();
                host.Edit(PatcherBehaviour.ModificationPlace, "Recheck", (current, inspection) => current.Recheck(identity, inspection), guarded: false);
            });
        }

        string CleanupState() {
            var session = host.Attachment?.Session;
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
            var block = selected == null ? "Inspect an object first." : host.EditBlock();
            var identity = selected?.Identity;
            switch (id) {
                case ScenePatcherUi.PlacementTab:
                    if (host.IsPad) return Array.Empty<UiAct>();
                    block = (selected == null ? null : EditUnavailable(SupportedEdits.Move)) ?? block;
                    if (selected != null && SupportedEdits.PlacementModes(selected, block).Count == 0) return Array.Empty<UiAct>();
                    if (placementMode == 0) {
                        var placementBlock = block;
                        return new[] {
                            ScenePatcherUi.Typed(ScenePatcherUi.Slot("Apply", "Apply the entered position and rotation. Placement does not change a track binding.", null, ApplyPlacement),
                                () => EnteredEditValues.NumericActionReasons(placementBlock, placementBlock == null ? EnteredEditValues.FieldReason(null, host.PlacementFields, host.CurrentPlacement(), EnteredEditValues.SamePlacement) : null).Apply),
                            ScenePatcherUi.Slot("Read", "Fill the fields with the object's current placement.", EnteredEditValues.NumericActionReasons(placementBlock, null).Read, host.ReadNumericPlacement), default(UiAct), default(UiAct) };
                    }
                    if (placementMode == 1) return Array.Empty<UiAct>();
                    if (placementMode == 2) {
                        var unavailable = block ?? (host.Snap == null ? "Snapping is unavailable." : null);
                        var unprepared = unavailable ?? (host.PreparedSnap == null ? "Choose a track or endpoint and confirm it first." : null);
                        return new[] {
                            ScenePatcherUi.Slot("Track", "Choose the track to snap to.", unavailable, () => host.BeginSnap(SelectionKind.TrackSegment)),
                            ScenePatcherUi.Slot("Node", "Choose the endpoint to snap to.", unavailable, () => host.BeginSnap(SelectionKind.TrackNode)),
                            ScenePatcherUi.Slot("Apply", "Move the object once to the snap position. Rotation and binding stay.", unprepared, () => {
                                var request = host.PreparedSnap;
                                host.Edit(PatcherBehaviour.SnapPlace, "Physical snap", (session, inspection) => host.Snap.Apply(request), true);
                            }),
                            ScenePatcherUi.Slot(InspectorActions.DiscardPrepared, "Discard the prepared snap. The object stays where it is.", unprepared, host.DiscardSnap, "Discard prepared snap") };
                    } else {
                        var unavailable = block ?? (host.TrackPoses == null ? "Follow is unavailable in this game build." : null);
                        var picked = FollowTarget();
                        FollowingPlacement following = null;
                        if (unavailable == null) try { following = host.Attachment.Session.FollowingOf(identity); } catch { }
                        return new[] {
                            ScenePatcherUi.Slot("Track", "Choose the track to follow.", unavailable, () => host.BeginSelection(SelectionKind.TrackSegment, selected, trackPurpose: TrackPickPurpose.Follow)),
                            ScenePatcherUi.Slot("Node", "Choose the endpoint to follow.", unavailable, () => host.BeginSelection(SelectionKind.TrackNode, selected)),
                            ScenePatcherUi.Slot("Start", "Keep the current placement relative to the selected track or endpoint.", unavailable ?? (picked == null ? "Choose a track or endpoint and confirm it first." : null), () => {
                                var maps = picked.MapIds.ToArray();
                                host.Edit(PatcherBehaviour.FollowPlace, "Follow", (current, inspection) => {
                                    if (!maps.SequenceEqual(host.Capabilities.MapIds)) throw new InvalidOperationException("The map context changed after the track was selected. Select the track again.");
                                    var anchor = picked.Identity.Kind == SelectionKind.TrackNode ? FollowAnchor.Endpoint(picked.Identity.Identifier)
                                        : FollowAnchor.At(host.TrackPoses.Nearest(picked.Identity.Identifier, ((GameObject)selected.Handle).transform.position));
                                    return current.Follow(identity, anchor, inspection);
                                }, true);
                            }, "Start following"),
                            picked != null ? ScenePatcherUi.Slot("Cancel", "Cancel the confirmed track or endpoint.", null, () => { host.Selection.Consume(); host.EndWorldEditAction(); }) :
                            ScenePatcherUi.Slot("Stop", "Stop following and keep the current placement.", unavailable ?? (following == null ? "This object does not follow a track." : null),
                                () => host.Edit(PatcherBehaviour.FollowPlace, "Stop following", (current, inspection) => current.StopFollowing(identity, inspection)), "Stop following") };
                    }
                case ScenePatcherUi.ConnectionsTab: {
                    if (ObjectOperations.EditsCoverage(identity)) return host.CrossingConnections.EditorActs(ChoiceBlock ?? block);
                    if (!host.IsStarter && !host.HoldsConstructionSegments && !HoldsBinding) return Array.Empty<UiAct>();
                    var row = TrackLocationActs(block);
                    return new[] { row.Set, row.Detach, row.Clear, row.Pick };
                }
                case ScenePatcherUi.ChangesTab: {
                    if (!HasTerrain) return Array.Empty<UiAct>();
                    var idle = block;
                    var retried = identity;
                    if (idle == null) {
                        var output = host.InspectedOutput.Of(host.Attachment.Session, selected, out _);
                        // The part left in a dissolved group retries the group's terrain, which no other row can reach.
                        var dissolved = output.Outstanding.Count == 0 ? OutlinerGrouping.DissolvedGroupOf(host.Inventory?.Entries, selected) : null;
                        if (dissolved != null && inspectedGroupOutput.Of(host.Attachment.Session, dissolved, out _).Outstanding.Count != 0) retried = dissolved.Identity;
                        else if (output.Outstanding.Count == 0) idle = "No terrain output is pending.";
                    }
                    return new[] {
                        ScenePatcherUi.Slot("Retry", "Ask the game to rebuild the pending terrain output.", idle, () => {
                            var outcome = host.TrackEditTerrain(() => host.Attachment.Session.RetryOutput(retried));
                            host.Feedback.Report(PatcherBehaviour.TerrainPlace, outcome.Applied ? "Terrain requested again." : "Terrain retry refused: " + outcome.Error, outcome.Applied ? StatusTone.Good : StatusTone.Bad);
                        }, "Retry terrain output") };
                }
                default: {
                    var enabled = OwnActivity(selected);
                    var activity = selected == null ? null : EditUnavailable(SupportedEdits.Activity);
                    return new[] {
                        ScenePatcherUi.Slot(enabled ? "Disable" : "Enable", enabled ? "Disable this object." : "Enable this object.", activity ?? block, () => { var enable = !enabled; host.Edit(PatcherBehaviour.ActivityPlace, enable ? "Enable" : "Disable", (current, inspection) => current.Edit(identity, null, enable, inspection)); }, other: enabled ? "Enable" : "Disable"),
                        ScenePatcherUi.Slot(InspectorActions.ClearActivity, "Clear this mod's activity setting to restore the object's activity without it.", block ?? ControllerClearActivity ?? InspectorActions.ClearActivityReason(HasActivityValue(identity)),
                            () => host.Edit(PatcherBehaviour.ActivityPlace, "Clearing the activity's mod value", (current, inspection) => current.ClearActivity(identity, inspection))),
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
                        () => EnteredEditValues.FieldReason(block, host.BindingFields, host.CurrentBinding(), EnteredEditValues.SameLocation, EnteredEditValues.BindingIds)),
                    ScenePatcherUi.Slot("Detach", "Detach the marker from its track.", block ?? StarterPlacements.NoDetach, () => { }, "Detach track location"),
                    ScenePatcherUi.Slot(InspectorActions.ClearLocation, "Clear this mod's track location to restore the marker's location without it.", block ?? InspectorActions.ClearLocationReason(HasStarterTrack(identity)),
                        () => host.Edit(PatcherBehaviour.BindingPlace, "Clearing the track location's mod value", (current, inspection) => current.ClearStarterTrack(identity, inspection))),
                    host.HasPickedBinding ? ScenePatcherUi.Slot("Cancel", "Restore the current track location in the fields.", null, host.CancelPickedBinding) :
                    ScenePatcherUi.Slot("Picked", "Fill the segment field with the confirmed segment.", block ?? (picked ? null : "Choose a segment with Segment and confirm it first."), () => { host.BindingFields[0] = confirmedTrack.Identifier; host.PadBinding.UseFields(); }, "Picked segment"));
            }
            if (host.HoldsConstructionSegments) {
                var current = host.CurrentSegments();
                var chosen = ConfirmedForInspected?.Identity;
                var pickedSegment = chosen != null && chosen.Kind == SelectionKind.TrackSegment;
                return new TrackLocationRow(
                    ScenePatcherUi.Typed(ScenePatcherUi.Slot("Set", "Use the entered segments' construction state to show or hide bridge parts. The bridge stays in place.", null, ApplySegments, "Set construction segments"),
                        () => ConstructionSegmentEditing.SegmentsReason(block, host.SegmentFields[0], current)),
                    ScenePatcherUi.Slot("Detach", "Detach the construction from its segments.", block ?? ConstructionSegmentEditing.SegmentDetachReason, () => { }, "Detach construction segments"),
                    ScenePatcherUi.Slot(ConstructionSegmentEditing.ClearSegments, "Clear this mod's construction segments to restore the segments the bridge uses without this setting.", block ?? ConstructionSegmentEditing.ClearSegmentsReason(HasSegmentValue(identity)),
                        () => host.Edit(PatcherBehaviour.SegmentsPlace, "Clearing the construction segments value", (edit, inspection) => edit.SetConstructionSegments(identity, null, inspection))),
                    ScenePatcherUi.Slot("Picked", "Add the confirmed segment to the segments field and remove segments that no longer exist.", block ?? (pickedSegment ? null : "Click Segment to choose a segment, then confirm it."),
                        () => { host.SegmentFields[0] = ConstructionSegmentEditing.AddSegment(host.SegmentFields[0], chosen.Identifier, host.Selected?.MissingConstructionSegments); ui.FieldsChanged(); }, "Picked segment"));
            }
            var pad = structure == CrossingPadScene.Structure;
            var unavailable = pad || structure == TrackMarkerScene.Structure || structure == MilepostScene.Structure ? block : host.Selected == null ? block : BindingUnavailable();
            var confirmed = ConfirmedForInspected?.Identity;
            var segment = confirmed != null && confirmed.Kind == SelectionKind.TrackSegment;
            return new TrackLocationRow(
                ScenePatcherUi.Typed(ScenePatcherUi.Slot("Set", pad ? "Register the pad's marker at the entered track location and regenerate the pad there." : "Register the marker at the entered track location. The object does not move.", null, ApplyBinding, "Set binding"),
                    () => EnteredEditValues.FieldReason(unavailable, host.BindingFields, host.CurrentBinding(), EnteredEditValues.SameBinding, EnteredEditValues.BindingIds)),
                ScenePatcherUi.Slot("Detach", "Detach the marker from its track.", unavailable ?? (pad ? "A crossing pad can't be detached. To hide it, disable it on the Object tab." : host.CurrentBinding()[0].Length == 0 ? EnteredEditValues.AlreadyDetached : null),
                    () => host.Edit(PatcherBehaviour.BindingPlace, "Track detachment", (current, inspection) => current.Bind(identity, MarkerBinding.Detached, inspection)), "Detach binding"),
                ScenePatcherUi.Slot(InspectorActions.ClearBinding, "Clear this mod's binding to restore the marker's binding without this setting.", unavailable ?? InspectorActions.ClearBindingReason(HasBindingValue(identity)),
                    () => host.Edit(PatcherBehaviour.BindingPlace, "Clearing the binding's mod value", (current, inspection) => current.Bind(identity, null, inspection))),
                host.HasPickedBinding ? ScenePatcherUi.Slot("Cancel", "Restore the current binding in the fields.", null, host.CancelPickedBinding) :
                ScenePatcherUi.Slot("Picked", "Fill the segment field with the confirmed segment.", unavailable ?? (segment ? null : "Choose a replacement segment and confirm it first."), () => { host.BindingFields[0] = confirmed.Identifier; host.PadBinding.UseFields(); }, "Picked segment"));
        }

        bool IsController => host.Selected?.Identity.Structure == ConstructionSceneryScene.Structure;
        string ControllerClearActivity => IsController ? InspectorActions.ControllerNoClearActivity : ObjectOperations.EditsCoverage(host.Selected?.Identity) ? InspectorActions.CrossingNoClearActivity : null;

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
            var middle = host.InspectedGroupPiece(observation)?.Center;
            return entered != null && middle.HasValue ? GizmoDrag.AtRoot(entered, middle.Value) : entered;
        }

        void ApplyStarterLocation() {
            var identity = host.Selected.Identity;
            var location = EnteredEditValues.TrackLocation(host.BindingFields);
            if (location == null) { host.Feedback.Refuse(PatcherBehaviour.BindingPlace, "Track location", "one or more track location values are missing or invalid. " + WindowGuidance.EnterTrackLocation); return; }
            host.Edit(PatcherBehaviour.BindingPlace, EnteredEditValues.StarterAction(location.Segment, location.End, location.Distance), (current, inspection) => current.PlaceStarter(identity, location, inspection), true, submitted: host.BindingFields);
        }

        void ApplyPlacement() {
            var identity = host.Selected.Identity;
            var placement = EnteredPlacement(host.PlacementFields, host.PlacementValues(), host.Selected);
            if (placement == null) { host.Feedback.Refuse(PatcherBehaviour.PlacementPlace, "Placement", "one or more position or rotation values are invalid. " + WindowGuidance.EnterPlacement); return; }
            host.Edit(PatcherBehaviour.PlacementPlace, "Placement", (current, inspection) => current.Edit(identity, placement, null, inspection), submitted: host.PlacementFields);
        }

        internal void ApplyBinding() {
            var identity = host.Selected.Identity;
            var location = EnteredEditValues.TrackLocation(host.BindingFields);
            if (location == null) { host.Feedback.Refuse(PatcherBehaviour.BindingPlace, "Track binding", "one or more track location values are missing or invalid. " + WindowGuidance.EnterTrackLocation); return; }
            location = host.PadBinding.StoredBinding(location);
            var value = MarkerBinding.At(location);
            host.Edit(PatcherBehaviour.BindingPlace, EnteredEditValues.BindingAction(location.Segment, location.End, location.Distance), (current, inspection) => current.Bind(identity, value, inspection), true, submitted: host.BindingFields);
        }

        void DrawChoice(UIPanelBuilder builder) {
            var pending = host.Selection?.Pending;
            if (pending == null) return;
            ScenePatcherUi.Section(builder, "World choice", divider: false);
            ScenePatcherUi.PlainLabel(builder, (host.ChoosingSnap ? "Select physical snap target" : pending.Purpose) + ".");
            if (pending.Source != null) ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable("Object: " + ReferenceReadout.Selection(pending.Source.Identity,
                ReferenceReadout.Current(ReferenceStatus.Observed, host.Inventory?.IsStale == true))));
            if (pending.Problem != null) builder.AddLabel(PendingSelection.IsInstruction(pending.Problem) ? ScenePatcherUi.Literal(pending.Problem) : ScenePatcherUi.Tint(ScenePatcherUi.Red, pending.Problem));
            var candidate = host.Selection.Find(pending.Candidate);
            if (candidate == null && pending.Offers.Count == 0) ScenePatcherUi.Line(builder, "Select a marking or track in the world.", null, null);
            if (candidate != null) {
                builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Blue, SelectionOffers.ChoiceTag("Candidate", pending.Number(candidate.Choice), pending.Offers.Count) + ": " + SelectionOffers.ChoiceLabel(candidate.Choice.Label, pending.Offers.Select(o => o.Label), 60, candidate.Observation)));
                ScenePatcherUi.PlainLabel(builder, ScenePatcherUi.Breakable(ReferenceReadout.Selection(candidate.Choice.Identity, ReferenceStatus.Observed)));
                ScenePatcherUi.PlainLabel(builder, candidate.Details);
                ui.Button(builder, "Inspect candidate", () => { if (candidate.Observation == null) return; host.CancelGizmo(); host.InspectObservation(candidate.Observation); })
                    .Inactive(candidate.Observation == null).Tooltip("Inspect candidate", EditReasons.Tooltip("Inspect the candidate without confirming it.", candidate.Observation == null ? "Only a scene object can be inspected." : null));
            }
            var labels = pending.Offers.Select(offer => offer.Label).ToArray();
            foreach (var offer in pending.Offers) {
                if (ReferenceEquals(offer, pending.Candidate)) continue;
                var choice = offer;
                var button = ui.Button(builder, SelectionOffers.ChoiceTag("Choose", pending.Number(choice), pending.Offers.Count) + ": " + SelectionOffers.ChoiceLabel(choice.Label, labels, observation: host.Selection.Find(choice)?.Observation), () => pending.Choose(choice));
                button.Tooltip("Choose this candidate", ReferenceReadout.Selection(choice.Identity, ReferenceStatus.Observed));
                button.RectTransform.gameObject.AddComponent<HoverReport>().Changed = over => {
                    if (over) pending.Highlight = choice; else if (ReferenceEquals(pending.Highlight, choice)) pending.Highlight = null;
                };
            }
        }

        internal void DrawSession(UIPanelBuilder builder) {
            if (host.Attachment?.Session.VersionState == FileVersionState.Repair) {
                ScenePatcherUi.Section(builder, "Scene patch file", divider: false);
                ScenePatcherUi.PlainLabel(builder, ScenePatchFileRecoveryPanel.FullDiagnosis(host.Attachment.Session));
                host.Recovery.DrawReferenceButtons(builder);
                ui.Button(builder, "Copy to clipboard", () => GUIUtility.systemCopyBuffer = ScenePatchFileRecoveryPanel.FullDiagnosis(host.Attachment.Session))
                    .Tooltip("Copy to clipboard", "Copy the full diagnosis.");
                DrawReloadButton(builder);
                return;
            }
            DrawChoice(builder);
            ScenePatcherUi.Section(builder, "Inventory", divider: host.Selection?.Pending != null);
            ScenePatcherUi.PlainLabel(builder, host.StatusText);
            if (host.LocationSignsScene != null) ScenePatcherUi.PlainLabel(builder, host.LocationSignsScene.Status);
            ScenePatcherUi.Section(builder, "Editing");
            builder.AddLabel(ScenePatcherUi.PathBreaks(ScenePatcherUi.Literal(String.IsNullOrEmpty(host.EditingStatus) ? "Editing is unavailable." : PatcherLog.WithoutAbsolutePaths(host.EditingStatus))));
            if (host.Attachment != null) {
                var session = host.Attachment.Session;
                host.EmptyFileCleanup.Draw(builder, session);
                if (host.ReloadRequirement != null) ScenePatcherUi.PlainLabel(builder, "Reload required: " + host.ReloadRequirement);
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
                if (host.Attachment.Fault.Text != null) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Red, host.Attachment.Fault.Text));
            }
            host.Recovery.Draw(builder);
            ScenePatcherUi.Section(builder, "Supplied definitions");
            if (String.IsNullOrEmpty(host.ScenePatchFileInspection)) ScenePatcherUi.Line(builder, host.DefinitionsStale ? "Not read yet. " + WindowGuidance.ClickRefresh : "None", null, null);
            else ScenePatcherUi.PlainLabel(builder, host.ScenePatchFileInspection);
            ScenePatcherUi.Section(builder, "Diagnostics");
            if (host.Diagnostics.Count == 0 && ui.Presentation.EntryProblem == null) ScenePatcherUi.Line(builder, "None", null, null);
            if (ui.Presentation.EntryProblem != null) builder.AddLabel(ScenePatcherUi.Tint(ScenePatcherUi.Amber, ui.Presentation.EntryProblem));
            foreach (var diagnostic in host.Diagnostics) ScenePatcherUi.PlainLabel(builder, diagnostic);
        }

        void DrawReloadButton(UIPanelBuilder builder) {
            ui.Button(builder, "Reload Map Editor...", () => MapEditorReload.Request(host.Attachment, MapEditorReload.ActiveMapId))
                .Disable(MapEditorReload.Error != null).Tooltip("Reload Map Editor", EditReasons.Tooltip(ReloadTip, MapEditorReload.Error == null ? null : EditReasons.Sentence(MapEditorReload.Error)));
            if (MapEditorReload.Error != null) ScenePatcherUi.PlainLabel(builder, MapEditorReload.Error);
        }
    }
}
