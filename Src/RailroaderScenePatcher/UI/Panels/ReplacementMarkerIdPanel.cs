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
        // The other markers that use the inspected marker's underlying ID, read at most once a frame.
        internal sealed class SharerReading {
            internal object Handle;
            internal int Frame;
            internal string Underlying;
            internal IReadOnlyList<string> Sharers;
        }

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly string[] markerIdFields = { "" };
        readonly System.Random markerIdRandom = new System.Random();
        SharerReading sharerReading;

        internal ReplacementMarkerIdPanel(PatcherBehaviour host, ScenePatcherUi ui) {
            this.host = host;
            this.ui = ui;
        }

        internal string[] Fields => markerIdFields;
        internal System.Random Random => markerIdRandom;
        internal bool SupportsReplacementId => CommandBand.TakesMarkerId(host.Inspected.Row?.Identity);

        internal string CurrentMarkerId() {
            if (host.Inspected.Row == null) return "";
            string read = null;
            try { read = host.Editor.Attachment?.Session.MarkerIds.Current(host.Inspected.Row.Identity); } catch { }
            return read ?? InventoryPresentationState.MarkerIdOf(host.Inspected.Row) ?? "";
        }

        internal SharerReading ReadSharers() {
            var handle = host.Inspected.Row?.Handle;
            if (sharerReading != null && ReferenceEquals(sharerReading.Handle, handle) && sharerReading.Frame == Time.frameCount)
                return sharerReading;
            var reading = new SharerReading { Handle = handle, Frame = Time.frameCount, Sharers = Array.Empty<string>() };
            if (SupportsReplacementId && host.Editor.Attachment != null) {
                try {
                    reading.Underlying = host.Editor.Attachment.Session.MarkerIds.Underlying(host.Inspected.Row.Identity);
                    if (reading.Underlying != null)
                        reading.Sharers = host.Editor.Attachment.Session.MarkerIds.Users(host.Inspected.Row.Identity, reading.Underlying);
                } catch { }
            }
            return sharerReading = reading;
        }

        internal string RepairedMarkerId() {
            if (!SupportsReplacementId || host.Editor.Attachment == null) return null;
            try {
                return host.Editor.Attachment.Session.MarkerIds.Repaired(host.Inspected.Row.Identity);
            } catch {
                return null;
            }
        }

        internal bool HasMarkerIdValue(TargetIdentity identity) {
            try { return host.Editor.Attachment != null && identity != null && host.Editor.Attachment.Session.HasMarkerId(identity); }
            catch { return false; }
        }

        internal string MarkerIdBlock() =>
            host.Inspector.InspectedEdits.Unavailable(SupportedEdits.MarkerId)
            ?? (host.Inspected.IsStarter ? host.Blocks.StarterEditBlock() : host.Blocks.EditBlock())
            ?? (SupportsReplacementId ? null : EditReasons.Replacement);

        internal void Draw(UIPanelBuilder builder) {
            var identity = host.Inspected.Row.Identity;
            var reading = ReadSharers();
            var block = MarkerIdBlock();
            var current = CurrentMarkerId();
            ui.Section(builder, "Replacement marker ID");
            DrawRow(builder, markerIdFields, block, identity);
            if (block == null) ui.PlainLabel(builder, CommandBand.ReplacementIdInstruction);
            var clearBlock = host.Inspected.IsStarter ? host.Blocks.StarterEditBlock()
                : host.Blocks.EditBlock()
                    ?? (host.Editor.Attachment?.Session.ModObjectEdits.IsModObject(identity) == true ? ModObjects.KeepsMarkerId : null);
            var clear = CommandBand.ClearMarkerIdReason(clearBlock, HasMarkerIdValue(identity));
            var set = ScenePatcherUi.Slot(CommandBand.SetMarkerId,
                "Register this marker with the ID in the field. Other markers or objects keep the old ID.", null, Apply,
                "Set replacement marker ID");
            ui.ActionRow(builder, new[] {
                ScenePatcherUi.Typed(set, () => CommandBand.MarkerIdSetReason(block, markerIdFields[0], current)),
                ScenePatcherUi.Slot(CommandBand.ClearMarkerId, "Clear this mod's replacement ID to return the marker to its underlying ID.",
                    clear, () => host.Edits.Edit(MarkerIdPlace, "Clearing the marker ID value",
                        (edit, inspection) => edit.MarkerIds.Set(identity, null, inspection)), "Clear replacement marker ID") }, null);
            if (reading.Underlying != null && reading.Sharers.Count != 0) {
                ui.FieldLabel(builder, CommandBand.SharersCaption(reading.Underlying, current));
                DrawSharers(builder, reading.Underlying, reading.Sharers);
            }
        }

        void DrawSharers(UIPanelBuilder builder, string id, IReadOnlyList<string> sharers) {
            foreach (var name in sharers) {
                var entry = SharerEntry(name, id);
                var shown = entry != null ? ReferenceReadout.Target(entry.Identity, ReferenceStatus.Observed)
                    : name == ReplacementMarkerIds.ForeignOwner ? name
                    : ReferenceReadout.TargetPath(name, TrackMarkerWorld.MarkerType, ReferenceStatus.Unverified);
                ui.HRow(builder, row => {
                    ui.Line(row, ScenePatcherUi.Literal(shown), "Scene marker", shown, ScenePatcherUi.RowHeight).EqualFlexibleWidth(0);
                    var select = ui.Button(row, "Select", () => SelectSharer(entry));
                    ui.FitButton(select, "Select");
                    string unselectable = null;
                    if (entry == null && name == ReplacementMarkerIds.ForeignOwner)
                        unselectable = "This registration belongs to an object that isn't a scene marker.";
                    else if (entry == null) unselectable = "The inventory couldn't match this registration to a supported scene marker.";
                    var tip = "Inspect this scene marker. Its Connections tab can give it the replacement ID instead.";
                    select.Inactive(entry == null).Tooltip("Select scene marker", CommandBand.Tooltip(tip, unselectable));
                });
            }
        }

        SceneObservation SharerEntry(string name, string id) {
            var matches = host.Scan.Inventory?.Entries
                .Where(e => CommandBand.TakesMarkerId(e.Identity) && !ReferenceEquals(e.Handle, host.Inspected.Row?.Handle)
                    && e.MarkerId == id && $"{e.Identity.Scene}/{e.Identity.Path}" == name)
                .Take(2)
                .ToArray();
            return matches?.Length == 1 ? matches[0] : null;
        }

        void SelectSharer(SceneObservation entry) {
            if (entry == null || !host.InventoryPresentation.CanSelect(host.Scan.Inventory, entry)) return;
            host.PlacementGizmo.Cancel();
            host.Snapping.Clear();
            host.CrossingConnections.ClearCircuitSelection();
            host.Inspected.Row = host.InventoryPresentation.CurrentSelection(host.Scan.Inventory, entry);
            host.Fields.ReadPlacement();
            host.Inspector.ActiveTab = ScenePatcherUi.ConnectionsTab;
        }

        internal void DrawRow(UIPanelBuilder builder, string[] fields, string block, TargetIdentity target) =>
            ui.IdRow(builder, "Replacement ID", fields[0], value => fields[0] = value, block, CommandBand.ReplacementIdTip,
                "Generate replacement ID", CommandBand.GenerateMarkerIdTip, () => Generate(target));

        string Generate(TargetIdentity target) {
            string reason = "inspect an object first. If it isn't listed, click Refresh.", id = null;
            if (host.Editor.Attachment != null && target != null)
                id = host.Editor.Attachment.Session.MarkerIds.Generate(target, markerIdRandom.Next, out reason);
            if (id == null) host.Feedback.Refuse(MarkerIdPlace, "Generate replacement ID", reason);
            return id;
        }

        void Apply() {
            var identity = host.Inspected.Row.Identity;
            var id = markerIdFields[0];
            var reason = CommandBand.MarkerIdSetReason(null, id, CurrentMarkerId());
            if (reason != null) {
                host.Feedback.Refuse(MarkerIdPlace, "Set marker ID", reason);
                return;
            }
            host.Edits.Edit(MarkerIdPlace, $"Set marker ID {id}", (edit, inspection) => edit.MarkerIds.Set(identity, id, inspection),
                submitted: markerIdFields);
        }

        internal void DrawDuplicateIdTasks(UIPanelBuilder builder) {
            var structure = host.Inspected.Row?.Identity.Structure;
            var offers = CommandBand.OffersDuplicateRepair(structure, host.Inspected.Row?.DuplicateMarkerId == true);
            if (!CommandBand.ShowsDuplicateRepairs(structure, offers, HasMarkerIdValue(host.Inspected.Row?.Identity))) return;
            var reason = CommandBand.DuplicateRepairReason(offers, host.Guided.Block(GuidedTaskKind.MarkerId), CurrentMarkerId());
            var section = MarkerIdBlock();
            ui.HRow(builder, row => {
                var repairTip = CommandBand.Tooltip("Start a guided task that gives this marker a replacement ID.", reason);
                ui.ProblemButton(row, CommandBand.RepairDuplicateId, () => host.Guided.Start(GuidedTaskKind.MarkerId))
                    .Inactive(reason != null)
                    .Tooltip(CommandBand.RepairDuplicateId, repairTip);
                ui.ProblemButton(row, CommandBand.SetIdOnConnections, () => host.Inspector.ActiveTab = ScenePatcherUi.ConnectionsTab)
                    .Inactive(section != null)
                    .Tooltip(CommandBand.SetIdOnConnections, CommandBand.Tooltip(CommandBand.SetIdOnConnectionsTip, section));
            }, spacer: true);
            var reading = ReadSharers();
            if (!offers || reading.Sharers.Count == 0) return;
            ui.FieldLabel(builder, "Or give the replacement ID to");
            DrawSharers(builder, reading.Underlying, reading.Sharers);
        }
    }
}
