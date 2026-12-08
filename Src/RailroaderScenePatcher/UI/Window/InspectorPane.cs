// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Session;
using TMPro;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;
using TabView = UI.TabView.TabView;

namespace RailroaderScenePatcher.UI.Window {
    // The inspector column: the right command band, the heading, then the tabs or the panel that replaces them
    // (duplicate form, locked file, guided task), and the footer.
    internal sealed class InspectorPane {
        const float IntroHeight = 32;
        const float TabTitleMargin = 8;

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly InspectorLayout inspector;
        readonly UIState<string> activeTab;

        internal InspectorPane(PatcherBehaviour host, ScenePatcherUi ui, InspectorLayout inspector, UIState<string> activeTab) {
            this.host = host;
            this.ui = ui;
            this.inspector = inspector;
            this.activeTab = activeTab;
        }

        internal void Draw(UIPanelBuilder builder) {
            builder.ConfigureLayout(4f);
            host.Blocks.ReadSeveralModifications();
            var rightBand = inspector.Bands.DrawRight(builder);
            host.FilePanel.LockControls(rightBand, inspector.Bands.HelpButton);
            DrawBody(builder);
            inspector.Footer.Draw(builder);
        }

        void DrawBody(UIPanelBuilder builder) {
            if (host.Duplicate.Open && !host.FilePanel.Locked) {
                host.Duplicate.Draw(builder);
                return;
            }
            if (host.FilePanel.Locked && host.Inspected.Row == null) {
                host.FilePanel.Draw(builder);
                return;
            }
            var headingRow = inspector.Heading.Draw(builder);
            if (host.FilePanel.Locked) host.FilePanel.Draw(builder);
            else if (host.Guided.Enabled) host.Guided.Draw(builder);
            else DrawTabs(builder);
            var tabView = headingRow.parent.GetComponentInChildren<TabView>(true);
            if (tabView != null) StyleTabView(tabView);
        }

        void DrawTabs(UIPanelBuilder builder) {
            builder.AddTabbedPanels(activeTab, tabs => {
                foreach (var tab in inspector.Tabs) {
                    tabs.AddTab(tab.Title, tab.Id, body => DrawTab(body, tab));
                }
            });
        }

        void DrawTab(UIPanelBuilder builder, IInspectorTab tab) {
            var connections = tab.Id == ScenePatcherUi.ConnectionsTab;
            var view = ui.ScrollBody(builder, ScenePatcherUi.TabBodyMinimumHeight, content => {
                DrawIntro(content, inspector.HelpRegionOf(tab.Id));
                if (host.Inspected.Row == null) content.AddExpandingVerticalSpacer();
                else tab.Draw(content);
            }, reserveScrollbar: connections);
            var crossing = connections && CommandBand.EditsCoverage(host.Inspected.Row?.Identity);
            var editsCircuit = crossing && host.CrossingConnections.ActiveCircuit != null;
            var actions = ui.ActionRow(builder, tab.Acts(), host.Blocks.ChoiceBlock, fitFullLabels: editsCircuit);
            if (!crossing) return;
            ScrollViews.BlockBackground(view.GetComponent<ScrollRect>().viewport);
            ScrollViews.BlockBackground(actions);
        }

        // What the tab is for, with the ? that opens its help.
        void DrawIntro(UIPanelBuilder content, string region) {
            var help = HelpCatalog.Regions[region];
            content.HStack(row => {
                row.AddLabel($"<style=Footnote>{help.Intro}</style>")
                    .TextWrap(TextOverflowModes.Ellipsis, TextWrappingModes.Normal)
                    .Height(IntroHeight)
                    .FlexibleWidth();
                ui.HelpButton(row, region, help.Title);
            }).Height(IntroHeight);
        }

        // The tab view takes the height the inspector has left, and a tab title shortens instead of wrapping.
        // A guided task shows its steps as tabs that the user can't click.
        void StyleTabView(TabView tabView) {
            var layout = tabView.Ensure<LayoutElement>();
            var minimumHeight = ScenePatcherUi.TabStripHeight + ScenePatcherUi.TabBodyMinimumHeight + ScenePatcherUi.RowHeight;
            layout.minHeight = minimumHeight;
            layout.preferredHeight = minimumHeight;
            layout.flexibleHeight = 10000;
            foreach (var toggle in tabView.GetComponentsInChildren<Toggle>(true)) {
                var strip = toggle.transform.parent as RectTransform;
                if (strip != null && strip.parent == tabView.transform) strip.Height(ScenePatcherUi.TabStripHeight);
                if (host.Guided.Enabled) toggle.enabled = false;
                var title = toggle.GetComponentInChildren<TMP_Text>(true);
                if (title == null) continue;
                title.overflowMode = TextOverflowModes.Ellipsis;
                title.textWrappingMode = TextWrappingModes.NoWrap;
                title.margin = new Vector4(TabTitleMargin, title.margin.y, TabTitleMargin, title.margin.w);
            }
        }
    }
}
