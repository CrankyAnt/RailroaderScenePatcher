// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Panels {
    internal sealed class ReplacementMarkerIdPanel {
        internal const string MarkerIdPlace = "Marker ID";
        internal sealed class SharerReading { internal object Handle; internal int Frame; internal string Underlying; internal IReadOnlyList<string> Sharers; }

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly string[] markerIdFields = { "" };
        readonly System.Random markerIdRandom = new System.Random();
        SharerReading sharerReading;

        internal ReplacementMarkerIdPanel(PatcherBehaviour host, ScenePatcherUi ui) { this.host = host; this.ui = ui; }

        internal string[] Fields => markerIdFields;
        internal System.Random Random => markerIdRandom;
        internal bool SupportsReplacementId => ObjectOperations.TakesMarkerId(host.Selected?.Identity);

        internal string CurrentMarkerId() {
            if (host.Selected == null) return "";
            try { var read = host.Attachment?.Session.MarkerIdOf(host.Selected.Identity); if (read != null) return read; } catch { }
            return InventoryPresentationState.MarkerIdOf(host.Selected) ?? "";
        }

        internal SharerReading ReadSharers() {
            var handle = host.Selected?.Handle;
            if (sharerReading != null && ReferenceEquals(sharerReading.Handle, handle) && sharerReading.Frame == Time.frameCount) return sharerReading;
            var reading = new SharerReading { Handle = handle, Frame = Time.frameCount, Sharers = Array.Empty<string>() };
            if (SupportsReplacementId && host.Attachment != null) {
                try {
                    reading.Underlying = host.Attachment.Session.UnderlyingMarkerId(host.Selected.Identity);
                    if (reading.Underlying != null) reading.Sharers = host.Attachment.Session.MarkerIdUsers(host.Selected.Identity, reading.Underlying);
                } catch { }
            }
            return sharerReading = reading;
        }

        internal string RepairedMarkerId() {
            if (!SupportsReplacementId || host.Attachment == null) return null;
            try { return host.Attachment.Session.RepairedMarkerId(host.Selected.Identity); } catch { return null; }
        }

        internal bool HasMarkerIdValue(TargetIdentity identity) {
            try { return host.Attachment != null && identity != null && host.Attachment.Session.HasMarkerId(identity); } catch { return false; }
        }

        internal string MarkerIdBlock() =>
            host.Inspector.EditUnavailable(SupportedEdits.MarkerId) ?? (host.IsStarter ? host.StarterEditBlock() : host.EditBlock())
            ?? (SupportsReplacementId ? null : ReplacementMarkerIdState.MarkerIdUnavailable(host.Selected?.Family, false, null, 0, false));

        internal void Draw(UIPanelBuilder builder) {
            var identity = host.Selected.Identity;
            var reading = ReadSharers();
            var block = MarkerIdBlock();
            var current = CurrentMarkerId();
            ScenePatcherUi.Section(builder, "Replacement marker ID");
            DrawRow(builder, markerIdFields, block, identity);
            if (block == null) ScenePatcherUi.PlainLabel(builder, ReplacementMarkerIdState.ReplacementIdInstruction);
            var clear = ReplacementMarkerIdState.ClearMarkerIdReason(host.IsStarter ? host.StarterEditBlock() : host.EditBlock() ?? (host.Attachment?.Session.IsModObject(identity) == true ? ModObjects.KeepsMarkerId : null), HasMarkerIdValue(identity));
            ui.ActionRow(builder, new[] {
                ScenePatcherUi.Typed(
                    ScenePatcherUi.Slot(ReplacementMarkerIdState.SetMarkerId, "Register this marker with the ID in the field. Other markers or objects keep the old ID.", null, Apply, "Set replacement marker ID"),
                    () => ReplacementMarkerIdState.MarkerIdSetReason(block, markerIdFields[0], current)),
                ScenePatcherUi.Slot(ReplacementMarkerIdState.ClearMarkerId, "Clear this mod's replacement ID to return the marker to its underlying ID.", clear,
                    () => host.Edit(MarkerIdPlace, "Clearing the marker ID value", (edit, inspection) => edit.SetMarkerId(identity, null, inspection)), "Clear replacement marker ID") }, null);
            if (reading.Underlying != null && reading.Sharers.Count != 0) {
                ScenePatcherUi.FieldLabel(builder, ReplacementMarkerIdState.SharersCaption(reading.Underlying, current));
                DrawSharers(builder, reading.Underlying, reading.Sharers);
            }
        }

        void DrawSharers(UIPanelBuilder builder, string id, IReadOnlyList<string> sharers) {
            foreach (var name in sharers) {
                var entry = SharerEntry(name, id);
                var shown = entry != null ? ReferenceReadout.Target(entry.Identity, ReferenceStatus.Observed)
                    : name == ReplacementMarkerIds.ForeignOwner ? name
                    : ReferenceReadout.TargetPath(name, TrackMarkerWorld.MarkerType, ReferenceStatus.Unverified);
                ScenePatcherUi.HRow(builder, row => {
                    ScenePatcherUi.Line(row, ScenePatcherUi.Literal(shown), "Scene marker", shown, ScenePatcherUi.RowHeight).EqualFlexibleWidth(0);
                    var select = ui.Button(row, "Select", () => SelectSharer(entry));
                    ScenePatcherUi.FitButton(select, "Select");
                    select.Inactive(entry == null)
                        .Tooltip("Select scene marker", EditReasons.Tooltip("Inspect this scene marker. Its Connections tab can give it the replacement ID instead.",
                            entry != null ? null : name == ReplacementMarkerIds.ForeignOwner ? "This registration belongs to an object that isn't a scene marker." : "The inventory couldn't match this registration to a supported scene marker."));
                });
            }
        }

        SceneObservation SharerEntry(string name, string id) {
            var matches = host.Inventory?.Entries.Where(e => ObjectOperations.TakesMarkerId(e.Identity)
                && !ReferenceEquals(e.Handle, host.Selected?.Handle) && e.MarkerId == id && e.Identity.Scene + "/" + e.Identity.Path == name).Take(2).ToArray();
            return matches?.Length == 1 ? matches[0] : null;
        }

        void SelectSharer(SceneObservation entry) {
            if (entry == null || !InventoryPresentationState.CanSelect(host.Inventory, entry)) return;
            host.CancelGizmo(); host.ClearSnap();
            host.CrossingConnections.ClearCircuitSelection();
            host.Selected = InventoryPresentationState.CurrentSelection(host.Inventory, entry);
            host.ReadPlacement();
            host.Inspector.ActiveTab = ScenePatcherUi.ConnectionsTab;
        }

        internal void DrawRow(UIPanelBuilder builder, string[] fields, string block, TargetIdentity target) =>
            ui.IdRow(builder, "Replacement ID", fields[0], value => fields[0] = value, block, ReplacementMarkerIdState.ReplacementIdTip,
                "Generate replacement ID", ReplacementMarkerIdState.GenerateMarkerIdTip, () => Generate(target));

        string Generate(TargetIdentity target) {
            string reason = "inspect an object first. If it isn't listed, click Refresh.", id = null;
            if (host.Attachment != null && target != null) id = host.Attachment.Session.GenerateMarkerId(target, markerIdRandom.Next, out reason);
            if (id == null) host.Feedback.Refuse(MarkerIdPlace, "Generate replacement ID", reason);
            return id;
        }

        void Apply() {
            var identity = host.Selected.Identity;
            var id = markerIdFields[0];
            var reason = ReplacementMarkerIdState.MarkerIdSetReason(null, id, CurrentMarkerId());
            if (reason != null) { host.Feedback.Refuse(MarkerIdPlace, "Set marker ID", reason); return; }
            host.Edit(MarkerIdPlace, "Set marker ID " + id, (edit, inspection) => edit.SetMarkerId(identity, id, inspection), submitted: markerIdFields);
        }

        internal void DrawDuplicateIdTasks(UIPanelBuilder builder) {
            var offers = ReplacementMarkerIdState.OffersDuplicateRepair(host.Selected?.Identity.Structure, host.Selected?.DuplicateMarkerId == true);
            if (!ReplacementMarkerIdState.ShowsDuplicateRepairs(host.Selected?.Identity.Structure, offers, HasMarkerIdValue(host.Selected?.Identity))) return;
            var reason = ReplacementMarkerIdState.DuplicateRepairReason(offers, host.Guided.Block(GuidedTaskKind.MarkerId), CurrentMarkerId());
            var section = MarkerIdBlock();
            ScenePatcherUi.HRow(builder, row => {
                ui.ProblemButton(row, ReplacementMarkerIdState.RepairDuplicateId, () => host.Guided.Start(GuidedTaskKind.MarkerId)).Inactive(reason != null)
                    .Tooltip(ReplacementMarkerIdState.RepairDuplicateId, EditReasons.Tooltip("Start a guided task that gives this marker a replacement ID.", reason));
                ui.ProblemButton(row, ReplacementMarkerIdState.SetIdOnConnections, () => host.Inspector.ActiveTab = ScenePatcherUi.ConnectionsTab).Inactive(section != null)
                    .Tooltip(ReplacementMarkerIdState.SetIdOnConnections, EditReasons.Tooltip(ReplacementMarkerIdState.SetIdOnConnectionsTip, section));
            }, spacer: true);
            var reading = ReadSharers();
            if (!offers || reading.Sharers.Count == 0) return;
            ScenePatcherUi.FieldLabel(builder, "Or give the replacement ID to");
            DrawSharers(builder, reading.Underlying, reading.Sharers);
        }
    }
}
