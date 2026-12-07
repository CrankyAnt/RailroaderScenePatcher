// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Outliner;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window {
    // The content of the main window: the outliner column, the divider and the inspector column, or the compact rail
    // in their place. It creates the parts that draw the inspector, holds what those parts share, and rebuilds only
    // the left command band and the inspector when the outliner would come out the same.
    internal sealed class InspectorLayout {
        const string PendingChoice = "Confirm or cancel the pending world choice first.";
        // The width the window keeps free around the two columns.
        const float WindowMargin = 26;
        const float Fill = 10000;

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly UIState<string> activeTab = new UIState<string>(ScenePatcherUi.ObjectTab);
        readonly InspectorPane pane;
        UIPanel leftBandSection;
        UIPanel inspectorSection;
        // Null until the full window is built, and again while the compact rail shows.
        BuiltWindow built;
        int rowsDueFrame = -1;
        bool firstOpenDone;

        internal InspectorLayout(PatcherBehaviour host, ScenePatcherUi ui) {
            this.host = host;
            this.ui = ui;
            Bands = new WindowCommandBand(host, ui);
            ModChanges = new ModChangeState(host);
            Heading = new InspectorHeading(host, ui, this);
            Edits = new InspectedEdits(host, this);
            Activity = new ObjectActivity(host, this);
            Group = new GroupLink(host);
            Bell = new CrossingBellRow(host, ui);
            Terrain = new TerrainReadout(host, this);
            ObjectTab = new ObjectTab(host, ui, this);
            PlacementTab = new PlacementTab(host, ui, this);
            ConnectionsTab = new ConnectionsTab(host, ui, this);
            ChangesTab = new ChangesTab(host, ui, this);
            Tabs = new IInspectorTab[] { ObjectTab, PlacementTab, ConnectionsTab, ChangesTab };
            Choice = new PendingChoiceFooter(host);
            Messages = new MessageArea(host, ui, this);
            Modification = new ModificationActs(host, this);
            Footer = new InspectorFooter(host, ui, this);
            SessionDetails = new SessionDetailsBody(host, ui, this);
            pane = new InspectorPane(host, ui, this, activeTab);
        }

        internal WindowCommandBand Bands { get; }
        internal ModChangeState ModChanges { get; }
        internal InspectorHeading Heading { get; }
        internal InspectedEdits Edits { get; }
        internal ObjectActivity Activity { get; }
        internal GroupLink Group { get; }
        internal CrossingBellRow Bell { get; }
        internal TerrainReadout Terrain { get; }
        internal ObjectTab ObjectTab { get; }
        internal PlacementTab PlacementTab { get; }
        internal ConnectionsTab ConnectionsTab { get; }
        internal ChangesTab ChangesTab { get; }
        // In the order of the tab strip.
        internal IReadOnlyList<IInspectorTab> Tabs { get; }
        internal PendingChoiceFooter Choice { get; }
        internal MessageArea Messages { get; }
        internal ModificationActs Modification { get; }
        internal InspectorFooter Footer { get; }
        internal SessionDetailsBody SessionDetails { get; }

        internal string ActiveTab {
            get => activeTab.Value;
            set => activeTab.Value = value;
        }

        // Why no control that starts something new can run: a world choice waits for Confirm or Cancel.
        internal string ChoiceBlock => host.Input.Selection?.Pending != null ? PendingChoice : null;

        // Why no tab action can run: nothing is inspected, or the inspected object can't be edited now.
        internal string EditBlock => host.Selected == null ? "Inspect an object first." : host.Blocks.EditBlock();

        // How current a value read from the inventory is.
        internal ReferenceStatus ObservedStatus => ReferenceReadout.Current(ReferenceStatus.Observed, host.Scan.Inventory?.IsStale == true);

        // The help region a tab's ? opens: the circuit editor's own help while it fills the Connections tab.
        internal string HelpRegionOf(string tab) {
            var editsCircuit = tab == ScenePatcherUi.ConnectionsTab && host.CrossingConnections.ActiveCircuit != null;
            return editsCircuit ? ScenePatcherUi.CircuitEditorHelp : tab;
        }

        // The view that edit feedback belongs to: a change of view drops the reports of the view that was left.
        internal string FeedbackView() {
            var mode = ActiveTab == ScenePatcherUi.PlacementTab ? PlacementTab.Mode : 0;
            return $"{ActiveTab}/{mode}";
        }

        internal void DrawWindow(UIPanelBuilder builder) {
            leftBandSection = null;
            inspectorSection = null;
            rowsDueFrame = -1;
            if (ShowsCompactRail) {
                built = null;
                host.CompactRail.Draw(builder);
                return;
            }
            built = new BuiltWindow(host);
            ui.ClearTyped();
            builder.ConfigureLayout(4f);
            var columns = builder.HStack(DrawColumns).gameObject.AddComponent<LayoutElement>();
            columns.flexibleWidth = Fill;
            columns.flexibleHeight = Fill;
        }

        // The outliner draws the left command band above its rows, as a section that rebuilds on its own.
        internal void DrawLeftBandSection(UIPanelBuilder builder) {
            leftBandSection = builder.AddRebuildableSection(section => {
                section.ConfigureLayout(0f);
                Bands.DrawLeft(section, OutlinerWidth());
            });
        }

        // Rebuilds the left command band and the inspector alone; false when the whole window has to be built.
        internal bool TryPartialRefresh() {
            if (built == null || ShowsCompactRail || leftBandSection == null || inspectorSection == null) return false;
            var searchDrawn = (host.Outliner.SearchText ?? "") == (host.Outliner.DrawnSearch ?? "");
            if (!built.OutlinerUnchanged(host) || !searchDrawn) return false;
            var outliner = host.Outliner;
            var sameCrossing = built.CrossingKey == outliner.CrossingNodeKey;
            var sameSelection = ReferenceEquals(built.Selected, host.Selected) && sameCrossing;
            var clickedInOutliner = sameSelection || outliner.SelectionMatchesOutlinerClick(host.Selected, outliner.CrossingNodeKey);
            // A selection made outside the outliner, such as a confirm in the world, and a requested scroll to its row
            // need the rows built again. The rows follow a frame later, so that the first draw of the picked object
            // and the rows' rebuild don't share one frame. A new crossing node takes a full build: the rows resolve it
            // before the inspector draws it.
            if (outliner.ScrollRequested || !clickedInOutliner) {
                if (!sameCrossing) return false;
                rowsDueFrame = Time.frameCount + 1;
            }
            built.ShowSelection(host);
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

        // A locked scene patch file always shows the full window, which holds its repair panel.
        bool ShowsCompactRail => ui.Presentation.Rail.Compact && !host.FilePanel.Locked;

        void DrawColumns(UIPanelBuilder row) {
            if (ui.Presentation.Layout.FirstOpen && !firstOpenDone) {
                firstOpenDone = true;
                host.Outliner.ResetWidth();
            }
            var width = OutlinerWidth();
            var outlinerRect = row.VStack(host.Outliner.Draw);
            LockOutliner(outlinerRect);
            var outliner = outlinerRect.gameObject.AddComponent<LayoutElement>();
            SetColumnWidth(outliner, width, flexibleWidth: 0);
            ui.Presentation.Divider.Add(
                row, outliner, OutlinerPanel.MinimumWidth, OutlinerMaximum, () => host.Outliner.Width, w => host.Outliner.Width = w);
            var inspectorRect = row.VStack(DrawInspectorColumn);
            var inspector = inspectorRect.gameObject.AddComponent<LayoutElement>();
            SetColumnWidth(inspector, ScenePatcherUi.InspectorMinimumWidth, flexibleWidth: Fill);
        }

        void DrawInspectorColumn(UIPanelBuilder column) {
            column.ConfigureLayout(0f);
            inspectorSection = column.AddRebuildableSection(section => {
                ui.ClearTyped();
                pane.Draw(section);
            });
        }

        // A locked file leaves only Refresh usable in the outliner; an open duplicate form leaves its rows.
        void LockOutliner(RectTransform outlinerRect) {
            if (host.FilePanel.Locked) host.FilePanel.LockControls(outlinerRect, Bands.RefreshButton);
            else if (host.Duplicate.Open) host.FilePanel.LockControls(outlinerRect, true);
        }

        static void SetColumnWidth(LayoutElement column, float width, float flexibleWidth) {
            column.minWidth = width;
            column.preferredWidth = width;
            column.flexibleWidth = flexibleWidth;
            column.flexibleHeight = Fill;
        }

        float OutlinerWidth() => Mathf.Clamp(host.Outliner.Width, OutlinerPanel.MinimumWidth, OutlinerMaximum());

        // The outliner leaves the inspector its minimum width.
        float OutlinerMaximum() {
            var available = ui.Presentation.ContentWidth - OutlinerDivider.Width - ScenePatcherUi.InspectorMinimumWidth - WindowMargin;
            return Mathf.Max(OutlinerPanel.MinimumWidth, available);
        }
    }
}
