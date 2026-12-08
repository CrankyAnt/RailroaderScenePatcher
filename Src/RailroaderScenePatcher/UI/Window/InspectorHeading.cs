// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // The top of the inspector: the inspected object's name, its state and the Inspector/Guided switch,
    // or the instruction that shows while nothing is inspected.
    internal sealed class InspectorHeading {
        const string InspectorModeTip =
            "Show the object's values and edits in tabs. An unfinished guided task ends without writing anything.";
        const string GuidedModeTip = "Work through Target, Values, Review, and Apply to complete an edit.";

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly ModChangeState modChanges;

        internal InspectorHeading(PatcherBehaviour host, ScenePatcherUi ui, ModChangeState modChanges) {
            this.host = host;
            this.ui = ui;
            this.modChanges = modChanges;
        }

        // Returns the first row, from which the caller finds the views built after it.
        internal RectTransform Draw(UIPanelBuilder builder) => host.Inspected.Row == null ? DrawEmpty(builder) : DrawInspected(builder);

        internal RectTransform DrawName(UIPanelBuilder builder) {
            var name = OutlinerNames.InspectorName(host.Inspected.Row, host.Scan.Inventory, host.Outliner.TrackPoint);
            var path = OutlinerNames.InspectorPath(host.Inspected.Row, host.Scan.Inventory, host.Outliner.TrackPoint);
            return ui.Heading(builder, ScenePatcherUi.Literal(name), "Object", path);
        }

        // Null while nothing is inspected.
        internal HeadingState State() {
            var selected = host.Inspected.Row;
            if (selected == null) return null;
            var standsAlone = ObjectGroups.StandsAlone(host.Scan.Inventory?.Entries, selected);
            var family = CommandBand.ShownFamily(selected, standsAlone);
            var badges = modChanges.Badges(selected);
            var problemCount = selected.Problems.Count;
            var count = ProblemCount(problemCount);
            var inactive = selected.Active ? null : "Inactive";
            var inspectionOnly = selected.InspectionOnly == null ? null : "Inspection only";
            var restParts = CommandBand.StateParts(null, inactive, null, inspectionOnly, null);
            string FixedWith(string problems) {
                var markup = problems == null ? null : $"<color={ScenePatcherUi.Red}>{problems}</color>";
                var parts = CommandBand.StateParts(null, null, badges.Select(badge => badge.Markup), null, markup);
                return String.Join(HeadingState.Gap, parts);
            }
            return new HeadingState {
                Kind = $"<style=Footnote>{ScenePatcherUi.Literal(family)}</style>",
                Fixed = FixedWith(count),
                ShortFixed = FixedWith(count == null ? null : $"{problemCount}"),
                Rest = String.Join(HeadingState.Gap, restParts),
                Plain = PlainState(selected, family, badges, count),
            };
        }

        // One row that never wraps: the badges and the problem count keep their width, and the rest shortens with an ellipsis.
        internal RectTransform StateRow(UIPanelBuilder builder, HeadingState state, bool kind, float height) {
            return ui.HRow(builder, row => {
                if (state.Fixed.Length != 0) ui.FittedLine(row, state.Fixed, "State", state.Plain, height);
                ui.Line(row, state.RestWith(kind), "State", state.Plain, height).EqualFlexibleWidth(0);
            }, height, spacing: 12f);
        }

        // The same three lines as an inspected object, so the switch stays in place when an object gets selected.
        RectTransform DrawEmpty(UIPanelBuilder builder) {
            var crossingLabel = host.Duplicate.CrossingNodeLabel();
            var headingRow = host.Duplicate.EmptyHeading(builder).Height(ScenePatcherUi.RowHeight);
            host.FilePanel.LockControls(headingRow);
            var subtitle = DuplicateState.EmptyInstruction(crossingLabel) ?? DuplicateState.CrossingField;
            var markup = $"<style=Footnote>{ScenePatcherUi.Literal(subtitle)}</style>";
            ui.Line(builder, markup, DuplicateState.EmptyHeading(crossingLabel), subtitle);
            DrawSwitchRow(builder, row => ui.Line(row, "", null, null, ScenePatcherUi.RowHeight));
            var crossingSelected = host.Outliner.CrossingNode?.Identity != null;
            if (crossingSelected && !host.FilePanel.Locked && !host.Guided.Enabled) host.Duplicate.DrawCrossingNode(builder);
            return headingRow;
        }

        RectTransform DrawInspected(UIPanelBuilder builder) {
            var headingRow = DrawName(builder).Height(ScenePatcherUi.RowHeight);
            host.FilePanel.LockControls(headingRow);
            DrawStateRows(builder);
            return headingRow;
        }

        // The kind is a small subtitle under the name; the badges share the row below with the switch, close to the tabs.
        // When the badges do not fit beside the switch, the problem count shows as a number only, so nothing wraps or shortens.
        void DrawStateRows(UIPanelBuilder builder) {
            var state = State();
            ui.Line(builder, state.Kind, "State", state.Plain);
            var full = state.Badges(shortProblems: false);
            DrawSwitchRow(builder, row => {
                var badges = ui.Line(row, full, "State", state.Plain, ScenePatcherUi.RowHeight);
                ProblemBadgeFit.Attach(badges, full, state.Badges(shortProblems: true));
                return badges;
            });
        }

        // The third heading line: what the caller draws on the left, and the switch at the right, close to the tabs.
        void DrawSwitchRow(UIPanelBuilder builder, Func<UIPanelBuilder, RectTransform> drawLeft) {
            var switchRow = ui.HRow(builder, row => {
                drawLeft(row).EqualFlexibleWidth(0);
                DrawModeSwitch(row);
            }, spacing: 12f);
            host.FilePanel.LockControls(switchRow);
        }

        void DrawModeSwitch(UIPanelBuilder row) {
            var guided = host.Guided.Enabled;
            ui.TwoSegmentSwitch(
                row,
                "Inspector", !guided, host.Guided.Leave, InspectorModeTip,
                "Guided", guided, host.Guided.Open, GuidedModeTip,
                compact: true);
        }

        string PlainState(SceneObservation selected, string family, IEnumerable<CommandBand.Badge> badges, string count) {
            var words = new List<string> { family };
            if (!selected.Active) words.Add("Inactive");
            words.AddRange(badges.Select(BadgeWords));
            if (selected.InspectionOnly != null) words.Add(CommandBand.InspectionOnlyLine(selected.InspectionOnly));
            if (count != null) words.Add(count);
            var target = ReferenceReadout.Target(selected.Identity, host.Scan.ObservedStatus);
            return $"{String.Join("; ", words)}\n{target}";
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
    }

    // The inspected object's state in two parts: the badges and the problem count, which a row never shortens,
    // and the kind and plain words, which shorten with an ellipsis. ShortFixed is Fixed with the problem count
    // as a number only. Plain is the same state as tooltip text.
    internal sealed class HeadingState {
        // Two spaces between badges keep CHANGED, the problem count and Inactive beside the switch at the narrowest inspector.
        internal const string Gap = "  ";

        internal string Kind;
        internal string Fixed;
        internal string ShortFixed;
        internal string Rest;
        internal string Plain;

        internal string RestWith(bool kind) => Joined(kind ? Kind : null, Rest);

        internal string Badges(bool shortProblems) => Joined(shortProblems ? ShortFixed : Fixed, Rest);

        static string Joined(params string[] parts) => String.Join(Gap, parts.Where(part => !String.IsNullOrEmpty(part)));
    }
}
