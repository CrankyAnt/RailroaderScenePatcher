// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Panels;

internal sealed class ReplacementMarkerIdPanel(
    ScenePatcherUi ui,
    Func<SceneObservation?> selected,
    Func<SceneInventory?> inventory,
    Func<MapEditorAttachment?> attachment,
    EditFeedback feedback,
    EditSubmit edit,
    (Func<string?> Edit, Func<string?> Starter, Func<EditKind, string?> Unavailable) blocks,
    (
        Action<SceneObservation> Select,
        Action<InspectorTab> ShowTab,
        Func<GuidedTaskKind, string?> GuidedBlock,
        Action<GuidedTaskKind> StartGuided
    ) actions
)
{
    internal static readonly FeedbackPlace MarkerIdPlace = new("Replacement ID");

    internal sealed class SharerReading(object? handle, int frame)
    {
        internal readonly object? Handle = handle;
        internal readonly int Frame = frame;
        internal string? Underlying;
        internal IReadOnlyList<MarkerIdUser> Sharers = Array.Empty<MarkerIdUser>();
    }

    readonly string[] markerIdFields = { "" };
    readonly System.Random markerIdRandom = new System.Random();
    SharerReading? sharerReading;

    internal string[] Fields => markerIdFields;
    internal System.Random Random => markerIdRandom;
    internal bool SupportsReplacementId => ObjectOperations.TakesMarkerId(selected()?.Identity);
    bool IsStarter => selected()?.Identity.Structure == StarterPlacementScene.Structure;

    string? InspectedBlock() => IsStarter ? blocks.Starter() : blocks.Edit();

    internal string CurrentMarkerId()
    {
        if (selected() is not { } current)
            return "";
        try
        {
            var read = attachment()?.Session.MarkerIdOf(current.Identity);
            if (read != null)
                return read;
        }
        catch { }
        return InventoryPresentationState.MarkerIdOf(current) ?? "";
    }

    internal SharerReading ReadSharers()
    {
        var current = selected();
        var handle = current?.Handle;
        if (
            sharerReading != null
            && ReferenceEquals(sharerReading.Handle, handle)
            && sharerReading.Frame == Time.frameCount
        )
            return sharerReading;
        var reading = new SharerReading(handle, Time.frameCount);
        if (
            current is { } inspected
            && ObjectOperations.TakesMarkerId(inspected.Identity)
            && attachment() is { } editor
        )
        {
            try
            {
                reading.Underlying = editor.Session.UnderlyingMarkerId(inspected.Identity);
                if (reading.Underlying != null)
                    reading.Sharers = editor.Session.MarkerIdUsers(inspected.Identity, reading.Underlying);
            }
            catch { }
        }
        return sharerReading = reading;
    }

    internal string? RepairedMarkerId()
    {
        if (
            selected() is not { } current
            || !ObjectOperations.TakesMarkerId(current.Identity)
            || attachment() is not { } editor
        )
            return null;
        try
        {
            return editor.Session.RepairedMarkerId(current.Identity);
        }
        catch
        {
            return null;
        }
    }

    internal bool HasMarkerIdValue(TargetIdentity? identity)
    {
        try
        {
            return attachment() is { } editor && identity != null && editor.Session.HasMarkerId(identity);
        }
        catch
        {
            return false;
        }
    }

    internal string? MarkerIdBlock() =>
        blocks.Unavailable(EditKind.MarkerId)
        ?? InspectedBlock()
        ?? (SupportsReplacementId ? null : ReplacementMarkerIdState.MarkerIdUnavailable(false, null, 0, false));

    internal void Draw(UIPanelBuilder builder, SceneObservation inspected)
    {
        var identity = inspected.Identity;
        var reading = ReadSharers();
        var block = MarkerIdBlock();
        var current = CurrentMarkerId();
        ScenePatcherUi.Section(builder, "Replacement ID");
        DrawRow(builder, markerIdFields, block, identity);
        if (block == null)
            ScenePatcherUi.PlainLabel(builder, ReplacementMarkerIdState.ReplacementIdInstruction);
        var clear = ReplacementMarkerIdState.ClearMarkerIdReason(
            IsStarter
                ? blocks.Starter()
                : blocks.Edit()
                    ?? (attachment()?.Session.IsModObject(identity) == true ? ModObjects.KeepsMarkerId : null),
            HasMarkerIdValue(identity)
        );
        ui.ActionRow(
            builder,
            new[]
            {
                ScenePatcherUi.Typed(
                    ScenePatcherUi.Slot(
                        ReplacementMarkerIdState.SetMarkerId,
                        "Register this marker with the ID in the field. Other markers or objects keep the old ID.",
                        null,
                        () => Apply(identity)
                    ),
                    () => ReplacementMarkerIdState.MarkerIdSetReason(block, markerIdFields[0], current)
                ),
            },
            null
        );
        ui.ActionRow(
            builder,
            new[]
            {
                ScenePatcherUi.Slot(
                    ReplacementMarkerIdState.ClearMarkerId,
                    "Clear this mod's replacement ID to restore the marker's previous ID.",
                    clear,
                    () =>
                        edit(
                            MarkerIdPlace,
                            ReplacementMarkerIdState.ClearMarkerId,
                            SessionEdits.SetMarkerId(identity, null)
                        )
                ),
            },
            null
        );
        if (reading.Underlying != null && reading.Sharers.Count != 0)
        {
            ScenePatcherUi.Field(
                builder,
                ReplacementMarkerIdState.SharersCaption(reading.Underlying, current),
                ReplacementMarkerIdState.SharedId(reading.Underlying, current)
            );
            DrawSharers(builder, reading.Underlying, reading.Sharers);
        }
    }

    void DrawSharers(UIPanelBuilder builder, string id, IReadOnlyList<MarkerIdUser> sharers)
    {
        var entries = sharers.Select(sharer => SharerEntry(sharer, id)).ToArray();
        string Shown(int at, int extra)
        {
            var path = sharers[at].Name;
            if (!sharers[at].IsMarker)
                return path;
            var (listed, place) = entries[at] is { } entry
                ? OutlinerGrouping.ListedName(inventory()?.Entries, entry)
                : (ModObjects.NameOf(path), null);
            var name = extra == 0 && entries[at] is { } plain ? InventoryPresentationState.Name(plain) : listed;
            var above = path.Split('/').Reverse().Skip(1);
            var places = place == null ? above.Take(Math.Max(1, extra)) : above.Take(extra - 1).Prepend(place);
            return name + " at " + String.Join(", ", places);
        }
        for (var at = 0; at < sharers.Count; at++)
        {
            var sharer = sharers[at];
            var entry = entries[at];
            var extra = 0;
            while (
                extra < sharer.Name.Split('/').Length
                && Enumerable
                    .Range(0, sharers.Count)
                    .Any(other => other != at && Shown(other, extra) == Shown(at, extra))
            )
                extra++;
            var shown = Shown(at, extra);
            var full =
                entry != null ? ReferenceReadout.SceneObject(entry.Identity, ReferenceStatus.Observed)
                : sharer.IsMarker ? ReferenceReadout.SceneObjectPath(sharer.Name, ReferenceStatus.Unverified)
                : sharer.Name;
            ScenePatcherUi.HRow(builder, row =>
            {
                ScenePatcherUi
                    .Line(row, ScenePatcherUi.Literal(shown), "Scene marker", full, ScenePatcherUi.RowHeight)
                    .EqualFlexibleWidth(0);
                var select = ui.Button(row, "Select", () => SelectSharer(entry));
                ScenePatcherUi.FitButton(select, "Select");
                select
                    .Inactive(entry == null)
                    .Tooltip(
                        "Select scene marker",
                        EditReasons.Tooltip(
                            "Inspect this scene marker. On its Connections tab, you can give it the replacement ID instead.",
                            entry != null ? null
                                : sharer.IsMarker
                                    ? "The patcher couldn't match this registration to a supported scene marker in the outliner."
                                : "This registration belongs to an object that isn't a scene marker."
                        )
                    );
            });
        }
    }

    SceneObservation? SharerEntry(MarkerIdUser sharer, string id)
    {
        var matches = inventory()
            ?.Entries.Where(e =>
                ObjectOperations.TakesMarkerId(e.Identity)
                && !ReferenceEquals(e.Handle, selected()?.Handle)
                && e.MarkerId == id
                && e.Identity.Scene + "/" + e.Identity.Path == sharer.Marker
            )
            .Take(2)
            .ToArray();
        return matches?.Length == 1 ? matches[0] : null;
    }

    void SelectSharer(SceneObservation? entry)
    {
        if (entry == null || !InventoryPresentationState.CanSelect(inventory(), entry))
            return;
        actions.Select(entry);
        actions.ShowTab(InspectorTab.Connections);
    }

    internal void DrawRow(UIPanelBuilder builder, string[] fields, string? block, TargetIdentity? target) =>
        ui.IdRow(
            builder,
            "Replacement ID",
            fields[0],
            value => fields[0] = value,
            block,
            ReplacementMarkerIdState.ReplacementIdTip,
            "Generate replacement ID",
            ReplacementMarkerIdState.GenerateMarkerIdTip,
            () => Generate(target)
        );

    string? Generate(TargetIdentity? target)
    {
        string? reason = "Inspect an object first. " + WindowGuidance.RefreshAction + " if the object isn't listed.",
            id = null;
        if (attachment() is { } editor && target != null)
            id = editor.Session.GenerateMarkerId(target, markerIdRandom.Next, out reason);
        if (id == null)
            feedback.Refuse(MarkerIdPlace, "Generate replacement ID", reason);
        else
            feedback.ClearPlace(MarkerIdPlace);
        return id;
    }

    void Apply(TargetIdentity identity)
    {
        var id = markerIdFields[0];
        var reason = ReplacementMarkerIdState.MarkerIdSetReason(null, id, CurrentMarkerId());
        if (reason != null)
        {
            feedback.Refuse(MarkerIdPlace, ReplacementMarkerIdState.SetMarkerId, reason);
            return;
        }
        edit(
            MarkerIdPlace,
            ReplacementMarkerIdState.SetMarkerId + " " + id,
            SessionEdits.SetMarkerId(identity, id),
            submitted: markerIdFields
        );
    }

    internal void DrawDuplicateIdTasks(UIPanelBuilder builder)
    {
        var current = selected();
        var offers = ReplacementMarkerIdState.OffersDuplicateRepair(
            current?.Identity.Structure,
            current?.DuplicateMarkerId == true
        );
        if (
            !ReplacementMarkerIdState.ShowsDuplicateRepairs(
                current?.Identity.Structure,
                offers,
                HasMarkerIdValue(current?.Identity)
            )
        )
            return;
        var reason = ReplacementMarkerIdState.DuplicateRepairReason(
            offers,
            actions.GuidedBlock(GuidedTaskKind.MarkerId),
            CurrentMarkerId()
        );
        var section = MarkerIdBlock();
        ScenePatcherUi.HRow(
            builder,
            row =>
            {
                ui.ProblemButton(row, ReplacementMarkerIdState.RepairDuplicateId, () =>
                        actions.StartGuided(GuidedTaskKind.MarkerId)
                    )
                    .Inactive(reason != null)
                    .Tooltip(
                        ReplacementMarkerIdState.RepairDuplicateId,
                        EditReasons.Tooltip("Start a guided task that gives this marker a replacement ID.", reason)
                    );
                ui.ProblemButton(row, ReplacementMarkerIdState.SetIdOnConnections, () =>
                        actions.ShowTab(InspectorTab.Connections)
                    )
                    .Inactive(section != null)
                    .Tooltip(
                        ReplacementMarkerIdState.SetIdOnConnections,
                        EditReasons.Tooltip(ReplacementMarkerIdState.SetIdOnConnectionsTip, section)
                    );
            },
            spacer: true
        );
        var reading = ReadSharers();
        if (!offers || reading.Sharers.Count == 0 || reading.Underlying is not { } underlying)
            return;
        ScenePatcherUi.FieldLabel(builder, "Or give the replacement ID to");
        DrawSharers(builder, underlying, reading.Sharers);
    }
}
