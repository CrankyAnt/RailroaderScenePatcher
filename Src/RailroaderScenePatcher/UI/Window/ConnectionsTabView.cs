// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Panels;
using RailroaderScenePatcher.World;
using TMPro;
using UI.Builder;

namespace RailroaderScenePatcher.UI.Window;

internal sealed class ConnectionsTabView(
    ScenePatcherUi ui,
    InspectorActions act,
    EnteredEdits entered,
    CrossingConnectionsPanel crossingPanel,
    ReplacementMarkerIdPanel markerIdPanel,
    PadBindingController padBinding
)
{
    const string ClearBinding = "Clear binding",
        ClearLocation = "Clear location",
        BellSound = "Bell sound",
        BellSoundTip = "Choose the crossing's bell sound. Choose None to silence the bell.";
    static readonly FeedbackPlace BellSoundPlace = new(BellSound);
    static readonly ValueColumn[] LengthColumn = EnteredEditValues.Columns("Length"),
        IdsColumn = EnteredEditValues.Columns("IDs");

    TMP_Text? segmentLengthText;
    TMP_Text? padEndNote;

    internal void ShowSegmentLength()
    {
        if (padEndNote != null)
        {
            var note = PadEndNoteMarkup();
            if (padEndNote.text != note)
                padEndNote.text = note;
        }
        if (segmentLengthText == null)
            return;
        var text = SegmentLengthMarkup();
        if (segmentLengthText.text != text)
            segmentLengthText.text = text;
    }

    internal void Draw(
        UIPanelBuilder builder,
        InspectorSnapshot view,
        IReadOnlyList<SupportedEdits.Edit> edits,
        string? choiceBlock
    )
    {
        if (view.Inspected.Selected is not { } selected)
            return;
        if (selected.Identity.Structure == StarterPlacementScene.Structure)
        {
            DrawStarterLocation(builder, selected, view, edits, choiceBlock);
            return;
        }
        if (view.Inspected.HoldsConstructionSegments)
        {
            DrawConstructionSegments(builder, selected, view, edits, choiceBlock);
            return;
        }
        if (ObjectOperations.EditsCoverage(selected.Identity))
        {
            crossingPanel.Draw(builder, selected);
            return;
        }
        if (SupportedEdits.HoldsBinding(selected.FamilyId))
            DrawBinding(builder, selected, view, edits, choiceBlock);
    }

    internal UiAct[] Actions(InspectorSnapshot view, IReadOnlyList<SupportedEdits.Edit> edits, string? choiceBlock)
    {
        if (view.Inspected.Selected is not { } selected)
            return Array.Empty<UiAct>();
        var block = view.Save.EditBlock;
        var identity = selected.Identity;
        if (ObjectOperations.EditsCoverage(identity))
            return crossingPanel.EditorActs(choiceBlock ?? block, selected);
        if (identity.Structure == StarterPlacementScene.Structure)
        {
            var locationBlock = SupportedEdits.Find(edits, EditKind.TrackLocation)?.Reason ?? block;
            return new[]
            {
                ScenePatcherUi.Slot(
                    ClearLocation,
                    "Clear this mod's track location and restore the one the marker would use without this setting.",
                    locationBlock ?? EditReasons.ClearLocationReason(view.Inspected.HasStarterTrack),
                    () =>
                        EditTarget(
                            identity,
                            PatcherBehaviour.BindingPlace,
                            "Clearing the track location's mod value",
                            SessionEdits.ClearStarterTrack,
                            submitted: entered.Binding
                        )
                ),
            };
        }
        if (view.Inspected.HoldsConstructionSegments)
        {
            var segmentsBlock = SupportedEdits.Find(edits, EditKind.Segments)?.Reason ?? block;
            return new[]
            {
                ScenePatcherUi.Slot(
                    ConstructionSegmentEditing.ClearSegments,
                    "Clear this mod's construction segments and restore the ones the bridge would use without this setting.",
                    segmentsBlock
                        ?? ConstructionSegmentEditing.ClearSegmentsReason(view.Inspected.HasConstructionSegments),
                    () =>
                        EditTarget(
                            identity,
                            PatcherBehaviour.SegmentsPlace,
                            "Clearing the construction segments value",
                            target => SessionEdits.SetConstructionSegments(target, null),
                            submitted: entered.Segments
                        )
                ),
            };
        }
        if (SupportedEdits.Find(edits, EditKind.Binding) is not { Never: false } bindingEdit)
            return Array.Empty<UiAct>();
        var bindingBlock = bindingEdit.Reason ?? block;
        var acts = new List<UiAct>(2);
        if (SupportedEdits.CanEverDetach(identity.Structure))
            acts.Add(
                ScenePatcherUi.Slot(
                    "Detach",
                    "Detach the marker from its track.",
                    bindingBlock
                        ?? (
                            EnteredEdits.CurrentBinding(selected)[0].Length == 0
                                ? EnteredEditValues.AlreadyDetached
                                : null
                        ),
                    () =>
                        EditTarget(
                            identity,
                            PatcherBehaviour.BindingPlace,
                            "Track detachment",
                            target => SessionEdits.Bind(target, MarkerBinding.Detached),
                            submitted: entered.Binding
                        ),
                    "Detach binding"
                )
            );
        var clearRefusal = view.Inspected.ClearBindingRefusal;
        if (SupportedEdits.CanEverClearBinding(clearRefusal))
            acts.Add(
                ScenePatcherUi.Slot(
                    ClearBinding,
                    "Clear this mod's binding and restore the one the marker would use without this setting.",
                    bindingBlock ?? clearRefusal?.ShortText,
                    () =>
                        EditTarget(
                            identity,
                            PatcherBehaviour.BindingPlace,
                            "Clearing the binding's mod value",
                            target => SessionEdits.Bind(target, null),
                            submitted: entered.Binding
                        )
                )
            );
        return acts.ToArray();
    }

    internal UiAct[] CompactActs(
        InspectorSnapshot view,
        IReadOnlyList<SupportedEdits.Edit> edits,
        string? choiceBlock
    ) => TrackPickAct(view, edits, choiceBlock) is { } track ? new[] { track } : Array.Empty<UiAct>();

    internal void DrawCrossingBell(
        UIPanelBuilder builder,
        InspectorSnapshot view,
        IReadOnlyList<SupportedEdits.Edit> edits
    )
    {
        var bell = SupportedEdits.Find(edits, EditKind.BellSound);
        if (bell is { Never: true })
        {
            DrawOmittedGroup(builder, BellSound, bell.Reason);
            return;
        }
        ScenePatcherUi.Section(builder, BellSound);
        if (view.Inspected.Selected?.Identity is not { } identity)
            return;
        var block = bell?.Reason ?? view.Save.EditBlock;
        string? current = null;
        IReadOnlyList<CrossingBellOption> options = Array.Empty<CrossingBellOption>();
        if (view.Save.Attached)
        {
            (current, var problem) = view.Inspected.Bell;
            block = block ?? EditReasons.Short(problem);
            if (current != null)
            {
                try
                {
                    options = view.Inspected.BellOptions;
                }
                catch (Exception e)
                {
                    block = block
                        ?? EditReasons.Message(Refusal.CodeOf(e), PatcherLog.Reason(e, useBaseException: true));
                }
            }
        }
        if (options.Count == 0)
            block = block ?? EditReasons.GameBuild;
        var names = options.ToLookup(option => option.Name, StringComparer.OrdinalIgnoreCase);
        var labels = options.Select(option => BellOptionLabel(option, names[option.Name].Count() > 1)).ToList();
        var currentIndex = options.ToList().FindIndex(option => option.Identifier == current);
        var recorded = current == CrossingBellChoice.Default ? view.Inspected.RecordedBell : null;
        if (recorded != null && recorded != current)
        {
            currentIndex = labels.Count;
            labels.Add("Default (saved sound unavailable)");
        }
        else if (currentIndex < 0)
        {
            currentIndex = labels.Count;
            labels.Add(
                current == CrossingBellChoice.None ? "None"
                : current == CrossingBellChoice.Default ? "Default"
                : current ?? "Unavailable"
            );
        }
        ui.Dropdown(builder, labels, currentIndex, BellSound, BellSoundTip, block, index =>
        {
            if (index < options.Count)
                act.Edit(
                    BellSoundPlace,
                    SupportedEdits.NameOf(EditKind.BellSound),
                    SessionEdits.SetCrossingBell(identity, options[index].Identifier)
                );
        });
    }

    internal static void DrawUsedBy(UIPanelBuilder builder, SceneObservation selected)
    {
        ScenePatcherUi.Section(builder, "Used by");
        if (selected.SetupReaders.Count == 0)
            ScenePatcherUi.Line(builder, "No active setup", null, null);
        foreach (var reader in selected.SetupReaders)
            ScenePatcherUi.PlainLabel(builder, reader.Description);
    }

    void DrawBinding(
        UIPanelBuilder builder,
        SceneObservation selected,
        InspectorSnapshot view,
        IReadOnlyList<SupportedEdits.Edit> edits,
        string? choiceBlock
    )
    {
        var pad = selected.Identity.Structure == CrossingPadScene.Structure;
        var bindingEdit = SupportedEdits.Find(edits, EditKind.Binding);
        var block = bindingEdit?.Reason ?? view.Save.EditBlock;
        var hasProposal = ui.DrawBindingProposal(
            builder,
            location => PlaceOnTrack(selected, location),
            block,
            divider: false
        );
        SectionWithTrack(
            builder,
            pad ? "Crossing pad binding" : "Track binding",
            TrackPickAct(view, edits, choiceBlock),
            divider: hasProposal
        );
        var locationTip = pad
            ? "Changing this track location rebuilds the visible pad there. The scene object's position stays the same. Enter a or b in End, and the distance from that end in meters. The patcher saves the distance from End A. You can also drag the gizmo to move the pad along the segment."
            : "The track location stored on the marker. Enter a or b in End. Changing the binding leaves the object in place.";
        ui.ValueRow(
            builder,
            "Track location",
            "m",
            EnteredEditValues.TrackLocationColumns,
            entered.Binding,
            0,
            block,
            locationTip,
            column => column == 2,
            pad ? SegmentLengthLabel : null
        );
        if (pad)
            padEndNote = ScenePatcherUi
                .Line(builder, PadEndNoteMarkup(), null, null)
                .GetComponentInChildren<TMP_Text>(true);
        if (pad && padBinding.Shown)
            ScenePatcherUi.WrappedLine(
                builder,
                "<style=Footnote>" + ScenePatcherUi.Literal(PadBindingWindow.PadGizmoState(false)) + "</style>"
            );
        ui.CurrentMarkerBinding(builder, pad ? "Track binding" : null);
        if (pad)
            DrawPadLength(builder, selected, view, edits);
        DrawMarkerId(builder, selected, edits);
        ui.ObservedBindings(
            builder,
            selected.ConnectionReferences,
            selected.OtherBindings,
            showNoneIfEmpty: false,
            interactive: selected.Interactive
        );
    }

    void DrawPadLength(
        UIPanelBuilder builder,
        SceneObservation selected,
        InspectorSnapshot view,
        IReadOnlyList<SupportedEdits.Edit> edits
    )
    {
        var padLength = SupportedEdits.Find(edits, EditKind.PadLength);
        if (padLength is { Never: true })
        {
            DrawOmittedGroup(builder, EnteredEdits.PadLengthPlace.Name, padLength.Reason);
            return;
        }
        var identity = selected.Identity;
        var block = padLength?.Reason ?? view.Save.EditBlock;
        var canClear = block == null && view.Inspected.HasPadLength;
        ui.ValueRow(
            builder,
            EnteredEdits.PadLengthPlace.Name,
            "m",
            LengthColumn,
            entered.PadLength,
            0,
            block,
            "The total length of the pad along the track. Changing it rebuilds the pad at its track location.",
            _ => true,
            fieldWidth: 88,
            valueActions: new[]
            {
                ScenePatcherUi.Slot(
                    "Clear length",
                    "Restore the pad's length without this mod's setting.",
                    block ?? (canClear ? null : "This mod doesn't set a length for this pad."),
                    () =>
                        act.Edit(
                            EnteredEdits.PadLengthPlace,
                            "Clear pad length",
                            SessionEdits.SetPadLength(identity, null),
                            submitted: entered.PadLength
                        )
                ),
            }
        );
    }

    void DrawConstructionSegments(
        UIPanelBuilder builder,
        SceneObservation selected,
        InspectorSnapshot view,
        IReadOnlyList<SupportedEdits.Edit> edits,
        string? choiceBlock
    )
    {
        var block = SupportedEdits.Find(edits, EditKind.Segments)?.Reason ?? view.Save.EditBlock;
        SectionWithTrack(builder, "Construction segments", TrackPickAct(view, edits, choiceBlock), divider: false);
        ScenePatcherUi.PlainLabel(builder, ConstructionSegmentEditing.ConstructionSegmentsEffect);
        ui.ValueRow(
            builder,
            "Segments",
            null,
            IdsColumn,
            entered.Segments,
            0,
            block,
            "Enter segment IDs separated by commas. An empty field restores the old list; click Clear segments to remove this mod's list. The bridge stays in place.",
            column => false
        );
        ui.ObservedBindings(
            builder,
            selected.ConnectionReferences,
            selected.MarkerBindings.Concat(selected.OtherBindings),
            showNoneIfEmpty: false,
            interactive: selected.Interactive
        );
    }

    void DrawStarterLocation(
        UIPanelBuilder builder,
        SceneObservation selected,
        InspectorSnapshot view,
        IReadOnlyList<SupportedEdits.Edit> edits,
        string? choiceBlock
    )
    {
        var block = SupportedEdits.Find(edits, EditKind.TrackLocation)?.Reason ?? view.Save.EditBlock;
        var hasProposal = ui.DrawBindingProposal(
            builder,
            location => PlaceOnTrack(selected, location),
            block,
            divider: false
        );
        if (hasProposal)
            builder.AddHRule();
        var trackAct = TrackPickAct(view, edits, choiceBlock);
        ui.ValueRow(
            builder,
            "Track location",
            "m",
            EnteredEditValues.TrackLocationColumns,
            entered.Binding,
            0,
            block,
            "The front of the car cut starts at this location and extends toward the end you enter (a or b). When it applies, the patcher checks the setup's cuts with the game's placement rule and refuses a cut that doesn't fit.",
            column => column == 2,
            accessory: trackAct is { } pick ? row => ui.ActButton(row, pick) : null
        );
        ui.CurrentMarkerBinding(builder, "Current track location");
        foreach (var reference in selected.ConnectionReferences)
            ui.ReferenceField(builder, reference);
        DrawMarkerId(builder, selected, edits);
        var wreck = SupportedEdits.Find(edits, EditKind.Wreck);
        if (wreck is { Never: true })
            DrawOmittedGroup(builder, "Start derailed", wreck.Reason);
        else if (wreck != null)
        {
            ScenePatcherUi.Section(builder, "Starting cars");
            var identity = selected.Identity;
            ScenePatcherUi.Toggle(
                builder,
                "Start derailed",
                "Start this car cut derailed. To remove the mod's value, choose the setting the car cut has without this mod.",
                wreck.Reason ?? view.Save.EditBlock,
                () => act.Wreck() == true,
                value =>
                    act.Edit(
                        PatcherBehaviour.WreckPlace,
                        StarterPlacements.WreckAction(value),
                        SessionEdits.SetStarterWreck(identity, value)
                    )
            );
        }
        DrawUsedBy(builder, selected);
    }

    void DrawMarkerId(UIPanelBuilder builder, SceneObservation selected, IReadOnlyList<SupportedEdits.Edit> edits)
    {
        var markerId = SupportedEdits.Find(edits, EditKind.MarkerId);
        if (markerId == null)
            return;
        if (markerId.Never)
        {
            DrawOmittedGroup(builder, "Replacement ID", markerId.Reason);
            return;
        }
        markerIdPanel.Draw(builder, selected);
    }

    void SectionWithTrack(UIPanelBuilder builder, string title, UiAct? trackAct, bool divider)
    {
        if (divider)
            builder.AddHRule();
        ScenePatcherUi.HRow(
            builder,
            row =>
            {
                row.AddLabel("<b>" + ScenePatcherUi.Literal(title) + "</b>").EqualFlexibleWidth(0);
                if (trackAct is { } pick)
                    ui.ActButton(row, pick);
            },
            ScenePatcherUi.RowHeight
        );
    }

    static void DrawOmittedGroup(UIPanelBuilder builder, string label, string? reason)
    {
        var text = EditReasons.Sentence(reason);
        ScenePatcherUi.WrappedLine(
            builder,
            "<style=FieldLabel>" + ScenePatcherUi.Literal(label) + "</style> " + ScenePatcherUi.Literal(text)
        );
    }

    UiAct? TrackPickAct(InspectorSnapshot view, IReadOnlyList<SupportedEdits.Edit> edits, string? choiceBlock)
    {
        if (view.Inspected.Selected is not { } selected)
            return null;
        var identity = selected.Identity;
        var starter = identity.Structure == StarterPlacementScene.Structure;
        var segments = view.Inspected.HoldsConstructionSegments;
        if (!starter && !segments && !SupportedEdits.HoldsBinding(selected.FamilyId))
            return null;
        var edit = SupportedEdits.Find(
            edits,
            starter ? EditKind.TrackLocation
                : segments ? EditKind.Segments
                : EditKind.Binding
        );
        if (edit is not { Never: false })
            return null;
        var (tip, title) =
            starter
                ? (
                    "Click the track where the front of the car cut starts to set its track location. The patcher checks the whole cut first. The marker object stays in place.",
                    "Place on a segment"
                )
            : segments
                ? (
                    "Select a track segment in the world to add it. This removes segments in the list that no longer exist and tries any refused text in the field again with the new segment. The bridge stays in place.",
                    "Add construction segment"
                )
            : (
                "Click a track in the world to bind the object to that point. A crossing pad moves there. A track marker or milepost stays in place.",
                "Bind to track"
            );
        var reason = edit.Reason
            ?? (
                !view.World.SelectionAvailable ? "World selection is unavailable." : choiceBlock ?? view.Save.EditBlock
            );
        return ScenePatcherUi.Slot(
            "Track",
            tip,
            reason,
            () =>
            {
                if (segments)
                    act.BeginPick(SelectionKind.TrackSegment, TrackPickPurpose.ConstructionSegment, picked =>
                        AddSegment(identity, picked)
                    );
                else
                    act.BeginPick(SelectionKind.TrackSegment, TrackPickPurpose.TrackLocation, picked =>
                    {
                        if (act.LocationOf(picked) is { } location)
                            PlaceOnTrack(selected, location);
                    });
            },
            title
        );
    }

    void AddSegment(TargetIdentity identity, PickedTrack picked) =>
        SetSegments(
            identity,
            ConstructionSegmentEditing.SegmentIds(
                ConstructionSegmentEditing.AddSegment(
                    entered.Segments[0],
                    picked.Identity.Identifier,
                    act.Selected()?.MissingConstructionSegments
                )
            )
        );

    void SetSegments(TargetIdentity identity, IReadOnlyList<string> ids) =>
        act.Edit(
            PatcherBehaviour.SegmentsPlace,
            "Construction segments",
            SessionEdits.SetConstructionSegments(identity, ids),
            submitted: entered.Segments
        );

    void PlaceOnTrack(SceneObservation target, TrackLocation location)
    {
        var (action, change) = entered.AtTrackLocation(target, location);
        act.Edit(PatcherBehaviour.BindingPlace, action, change, submitted: entered.Binding);
    }

    void EditTarget(
        TargetIdentity? identity,
        FeedbackPlace place,
        string action,
        Func<TargetIdentity, SessionEdit> change,
        string[]? submitted = null
    )
    {
        if (identity != null)
            act.Edit(place, action, change(identity), submitted: submitted);
    }

    void SegmentLengthLabel(UIPanelBuilder row)
    {
        var label = row.AddLabel(SegmentLengthMarkup(), text =>
            text.verticalAlignment = VerticalAlignmentOptions.Bottom
        );
        label.Tooltip("Segment length", PadBindingWindow.SegmentLengthTip);
        segmentLengthText = label.GetComponentInChildren<TMP_Text>(true);
        ui.AddTyped(ShowSegmentLength);
    }

    string SegmentLengthMarkup() =>
        "<style=FieldLabel>" + ScenePatcherUi.Literal(padBinding.SegmentLengthNow() ?? "") + "</style>";

    string PadEndNoteMarkup() => "<style=Footnote>" + ScenePatcherUi.Literal(padBinding.PadEndNoteNow()) + "</style>";

    static string BellOptionLabel(CrossingBellOption option, bool sharedName) =>
        sharedName && option.Identifier != CrossingBellChoice.None && option.Identifier != CrossingBellChoice.Default
            ? option.Name + " (" + option.Identifier + ")"
            : option.Name;
}
