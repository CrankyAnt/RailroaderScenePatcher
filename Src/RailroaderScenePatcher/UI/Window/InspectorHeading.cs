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
        readonly InspectorLayout inspector;

        internal InspectorHeading(PatcherBehaviour host, ScenePatcherUi ui, InspectorLayout inspector) {
            this.host = host;
            this.ui = ui;
            this.inspector = inspector;
        }

        // Returns the first row, from which the caller finds the views built after it.
        internal RectTransform Draw(UIPanelBuilder builder) => host.Selected == null ? DrawEmpty(builder) : DrawInspected(builder);

        internal RectTransform DrawName(UIPanelBuilder builder) {
            var name = OutlinerNames.InspectorName(host.Selected, host.Scan.Inventory, host.Outliner.TrackPoint);
            var path = OutlinerNames.InspectorPath(host.Selected, host.Scan.Inventory, host.Outliner.TrackPoint);
            return ui.Heading(builder, ScenePatcherUi.Literal(name), "Object", path);
        }

        // Null while nothing is inspected.
        internal HeadingState State() {
            var selected = host.Selected;
            if (selected == null) return null;
            var standsAlone = ObjectGroups.StandsAlone(host.Scan.Inventory?.Entries, selected);
            var family = CommandBand.ShownFamily(selected, standsAlone);
            var badges = inspector.ModChanges.Badges(selected);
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

        // One row that never wraps: the badges and the problem count keep their width, and the rest shortens with an ellipsis.
        internal RectTransform StateRow(UIPanelBuilder builder, HeadingState state, bool kind, float height) {
            return ui.HRow(builder, row => {
                if (state.Fixed.Length != 0) ui.FittedLine(row, state.Fixed, "State", state.Plain, height);
                ui.Line(row, state.RestWith(kind), "State", state.Plain, height).EqualFlexibleWidth(0);
            }, height, spacing: 12f);
        }

        RectTransform DrawEmpty(UIPanelBuilder builder) {
            var headingRow = ui.HRow(builder, row => {
                host.Duplicate.EmptyHeading(row).EqualFlexibleWidth(0);
                DrawModeSwitch(row);
            }, spacing: 0f);
            host.FilePanel.LockControls(headingRow);
            var instruction = DuplicateState.EmptyInstruction(host.Duplicate.CrossingNodeLabel());
            if (instruction != null) ui.Heading(builder, instruction, null, null, wrap: true);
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

        // The kind is a small subtitle under the name, beside the switch; the state row below has the full width,
        // so the badges and the problem count fit even at the narrowest window.
        void DrawStateRows(UIPanelBuilder builder) {
            var state = State();
            var kindRow = ui.HRow(builder, row => {
                ui.Line(row, state.Kind, "State", state.Plain, ScenePatcherUi.RowHeight).EqualFlexibleWidth(0);
                DrawModeSwitch(row);
            }, spacing: 0f);
            host.FilePanel.LockControls(kindRow);
            StateRow(builder, state, kind: false, ScenePatcherUi.LineHeight);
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
            var target = ReferenceReadout.Target(selected.Identity, inspector.ObservedStatus);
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
}
