// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using TMPro;
using UI.Builder;
using UI.Common;

namespace RailroaderScenePatcher {
    // Local prototype for the crossing controller's Connections tab.
    public sealed partial class PatcherBehaviour {
        const float CrossingStatusHeight = 96;
        string[] coverageInitialFields;
        string coverageInitialId;
        string connectionsStatus, connectionsTone;
        object connectionsStatusFor;
        EditFeedback.Message connectionsReport;
        bool connectionsPreviewDetails, connectionsDiscardOpen;
        bool wasCrossingConnections;

        bool CrossingConnections => CommandBand.EditsCoverage(selected?.Identity);
        bool ShowingCrossingConnections => CrossingConnections && inspectorTab.Value == ConnectionsTab &&
            !guided.Enabled && !FileLocked && !Duplicating;
        bool ConnectionsEditorOpen => coverageCircuit != null || equipmentSource != null;
        bool ConnectionsDraftDirty => coverageCircuit != null
            ? coverageInitialFields != null && (coverageInitialId != newAddition || !coverageInitialFields.SequenceEqual(coverageFields))
            : equipmentSource != null && EquipmentDraftDirty;

        void SetConnectionsStatus(string message, string tone = null) {
            connectionsStatus = message;
            connectionsTone = tone;
            connectionsStatusFor = selected?.Handle;
            connectionsReport = feedback.Messages.FirstOrDefault();
            presentation?.RequestRefresh();
        }

        void SetConnectionsApplyFailure(string operation, string target) {
            var result = feedback.Result;
            if (String.IsNullOrWhiteSpace(result)) result = "The change could not be applied.";
            SetConnectionsStatus("Apply couldn't " + operation + " for " + target + ". " +
                CommandBand.Sentence(result) + " Preview again before applying.", feedback.Recovery != null &&
                CommandBand.RecoveryWarning(feedback.Recovery.Kind) ? Amber : Red);
        }

        void OpenConnectionsEditor() {
            coverageInitialFields = coverageCircuit == null ? null : (string[])coverageFields.Clone();
            coverageInitialId = newAddition;
            ResetConnectionsView();
        }

        void ResetConnectionsView() {
            connectionsPreviewDetails = false;
            feedback.ClearPlace(CoveragePlace);
            feedback.ClearPlace(LightGatePlace);
            feedback.ClearPlace(BellPlace);
            SetConnectionsStatus(null);
            presentation?.ResetTabScroll();
        }

        void LeaveConnectionsEditor() {
            if (!CrossingConnections && !ConnectionsEditorOpen && !EquipmentSourcesOpen) return;
            if (choosingCoverageRole.HasValue && selection?.Pending != null) CancelSelection();
            CloseCoverageForm();
            CloseEquipmentForm();
            ResetConnectionsView();
        }

        void ConfirmConnectionsDiscard(Action action, bool apply = false) {
            if (!ConnectionsDraftDirty) { action(); return; }
            if (connectionsDiscardOpen) return;
            connectionsDiscardOpen = true;
            var target = selected?.Handle;
            var circuit = coverageCircuit;
            var source = equipmentSource;
            void Choose(bool discard, Action dismiss) {
                if (!connectionsDiscardOpen) return;
                connectionsDiscardOpen = false;
                dismiss();
                if (discard && ReferenceEquals(target, selected?.Handle) && circuit == coverageCircuit && Equals(source, equipmentSource)) action();
                presentation?.RequestRefresh();
            }
            try {
                ModalAlertController.Present((builder, dismiss) => {
                    builder.ConfigureLayout(16f);
                    builder.AddLabel("Discard your entered values?", text => {
                        text.fontSize = 22f;
                        text.horizontalAlignment = HorizontalAlignmentOptions.Center;
                    });
                    builder.AlertButtons(buttons => {
                        buttons.AddButtonMedium("Keep editing", () => Choose(false, dismiss));
                        buttons.AddButtonMedium(apply ? "Discard and apply" : "Discard", () => Choose(true, dismiss));
                    });
                }, escapeDismisses: true, width: 520, onCancel: dismiss => Choose(false, dismiss));
            } catch (Exception e) {
                connectionsDiscardOpen = false;
                SetConnectionsStatus("Couldn't show the discard prompt. " + CommandBand.Sentence(e.GetBaseException().Message), Red);
            }
        }

        void CheckConnectionsTabChange() {
            if (wasCrossingConnections && CrossingConnections && (ConnectionsEditorOpen || EquipmentSourcesOpen) &&
                !guided.Enabled && inspectorTab.Value != ConnectionsTab) {
                var next = inspectorTab.Value;
                if (!ConnectionsDraftDirty) LeaveConnectionsEditor();
                else {
                    inspectorTab.Value = ConnectionsTab;
                    presentation?.RequestRefresh();
                    ConfirmConnectionsDiscard(() => {
                        LeaveConnectionsEditor();
                        inspectorTab.Value = next;
                        wasCrossingConnections = false;
                    });
                }
            }
            wasCrossingConnections = ShowingCrossingConnections;
        }

        void DrawCrossingConnections(UIPanelBuilder builder) {
            var rest = !EquipmentSourcesOpen && !ConnectionsEditorOpen;
            builder.HStack(row => {
                if (rest) Section(row, "At this crossing", false);
                row.Spacer();
                HelpButton(row, ConnectionsTab, Help[ConnectionsTab].Title);
            }).ChildrenKeepHeight().Height(RowHeight);
            if (EquipmentSourcesOpen) { DrawEquipmentSources(builder); return; }
            if (coverageCircuit != null) { DrawCoverageEditor(builder); return; }
            if (equipmentSource != null) { DrawEquipmentForm(builder); return; }
            DrawCoverageSummary(builder);
            DrawEquipment(builder);
            Section(builder, "Change this crossing", false);
            DrawCoverageLaunchers(builder);
            DrawEquipmentLaunchers(builder);
            var otherBindings = selected.Bindings.Where(line => !IsCircuitObservation(line) && !IsReader(line)).ToArray();
            if (otherBindings.Length == 0) return;
            Section(builder, "Observed bindings");
            foreach (var line in otherBindings) BindingFields(builder, line);
        }

        void DrawConnectionsActionStrip(UIPanelBuilder builder) {
            if (!ConnectionsEditorOpen || EquipmentSourcesOpen) return;
            var block = ChoiceBlock ?? EditBlock();
            var acts = coverageCircuit != null ? CoverageEditorActs(block) : EquipmentEditorActs(block);
            ActionRow(builder, acts.Take(2).ToArray(), ChoiceBlock);
            if (acts.Length > 2) ActionRow(builder, acts.Skip(2).ToArray(), ChoiceBlock);
            ActionRow(builder, new[] { Slot("Close editor", "Return to the crossing summary.", ChoiceBlock,
                () => ConfirmConnectionsDiscard(LeaveConnectionsEditor)) }, ChoiceBlock);
        }

        void DrawConnectionsStatus(UIPanelBuilder builder) {
            var latest = feedback.Messages.FirstOrDefault();
            var hasStatus = connectionsStatus != null && ReferenceEquals(connectionsStatusFor, selected?.Handle) &&
                (latest == null || ReferenceEquals(latest, connectionsReport));
            if (hasStatus) {
                var text = connectionsTone == null ? Literal(connectionsStatus) : Tint(connectionsTone, connectionsStatus);
                MessageSlot(builder, null, PathBreaks(text), false);
            } else if (latest != null) {
                var tone = latest.Recovery != null ? (CommandBand.RecoveryWarning(latest.Recovery.Kind) ? Amber : Red) : ToneOf(latest.Text);
                var text = CommandBand.WithoutSource(latest.Source, latest.Text);
                MessageSlot(builder, latest.Source, PathBreaks(tone == null ? Literal(text) : Tint(tone, text)), false);
            } else if (EditBlock() is string reason) {
                MessageSlot(builder, "Editing", Tint(Amber, CommandBand.EditingLine(reason)), false);
            }
            var details = (coverageCircuit != null ? CoveragePreviewDetails : EquipmentPreviewDetails)?.ToArray();
            if (details == null || details.Length == 0) return;
            DisclosureSection(builder, "Preview details", connectionsPreviewDetails, () => {
                connectionsPreviewDetails = !connectionsPreviewDetails;
                presentation?.RequestRefresh();
            });
            if (connectionsPreviewDetails)
                foreach (var detail in details) PlainLabel(builder, Breakable(detail));
        }
    }
}
