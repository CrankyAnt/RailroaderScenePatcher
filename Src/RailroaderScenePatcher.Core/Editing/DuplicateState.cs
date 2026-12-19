// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal interface IPlacingPointer
{
    double[]? Pointer { get; }
    double[]? WorldClick { get; }
    double[]? MapPoint(double[] screen);
}

internal enum DuplicateStep
{
    None,
    Blank,
    Placing,
}

internal sealed class DuplicateState
{
    internal const string SelectInstruction = "Select an object in the outliner or click Select in world.";
    internal const string Label = "Duplicate",
        Tip = "Create a mod object from this object and place it in the world.";
    internal const string PlaceLabel = "Place",
        PlaceTip = "Show a preview of the object at the pointer. Left-click the ground to place the object there.";
    internal const string ReleaseLabel = "Release",
        ReleaseTip = "Hide the preview and return to Place without placing the object.";
    internal const string CancelLabel = "Cancel",
        CancelTip = "Discard the unplaced mod object and return to the source object.";
    internal const string BlankInstruction = "Move the camera to the new location, then click Place.";
    internal const string PlacingInstruction =
        "Left-click the ground to place the object. Click Release or press Esc to stop placing.";
    internal const string PointerInstruction = "Left-click to place";
    internal const int PointerFontSize = 14;

    internal sealed class PointerMarkLayout
    {
        internal PointerMarkLayout(
            int fontSize,
            double[] box,
            double[] label,
            double crossGap,
            double crossArm,
            double crossThickness
        )
        {
            FontSize = fontSize;
            Box = box;
            Label = label;
            CrossGap = crossGap;
            CrossArm = crossArm;
            CrossThickness = crossThickness;
        }

        internal int FontSize { get; }
        internal double[] Box { get; }
        internal double[] Label { get; }
        internal double CrossGap { get; }
        internal double CrossArm { get; }
        internal double CrossThickness { get; }
    }

    internal static PointerMarkLayout PointerMark(
        double[] pointer,
        double scale,
        Func<int, (double Width, double Height)> measure,
        double screenWidth,
        double screenHeight
    )
    {
        if (!(scale > 0) || Double.IsInfinity(scale))
            scale = 1;
        double Px(double units) => Math.Max(1, Math.Round(units * scale));
        var font = Math.Max(1, (int)Math.Round(PointerFontSize * scale));
        var text = measure(font);
        double labelWidth = Math.Ceiling(text.Width) + 1,
            labelHeight = Math.Ceiling(text.Height);
        double padX = Px(6),
            padY = Px(3);
        double boxWidth = labelWidth + 2 * padX,
            boxHeight = labelHeight + 2 * padY;
        var x = pointer[0] + CalloutRight * scale;
        var y = pointer[1] + CalloutBelow * scale;
        if (x + boxWidth > screenWidth)
            x = screenWidth - boxWidth;
        if (y + boxHeight > screenHeight)
            y = screenHeight - boxHeight;
        return new PointerMarkLayout(
            font,
            new[] { x, y, boxWidth, boxHeight },
            new[] { x + padX, y + padY, labelWidth, labelHeight },
            Px(4),
            Px(10),
            Math.Max(2, Px(2))
        );
    }

    internal const double CalloutRight = 12,
        CalloutBelow = 4;
    internal const string LockReason = "Place the object or click Cancel first.";
    internal const string NoGround = "Move the pointer over the ground and left-click to place the object.";
    internal const string NotPlaced = "Not placed";
    internal const string Placed = "Mod object placed. Click Save when you're done.";
    internal const string RemoveTip = "Remove this mod object and any edits you made to its parts.";
    internal const string CrossingField = "Crossing",
        NotThisMods = "This mod doesn't change this object.",
        Removed = "Mod object removed. Click Save when you're done.";
    internal const string StarterMarker =
            "No new-game setup would read the new starter placement marker. Scene Patcher couldn't find it again to save or edit it.",
        InspectionOnly = "You can only inspect this object.";
    internal const string ConstructionController =
        "Both construction controllers would show and hide the same objects. The objects could stop reflecting the construction state of their track segments.";
    internal const string HeldMarkers =
        "The new mod object would reuse the original track markers' IDs. The game registers each ID only once, so the new markers would replace the originals on the track.";

    internal static string NoCopyForm(string family) =>
        "Scene Patcher can't save or apply a mod object made from a " + Lower(family) + ".";

    internal static string HeldNoCopyForm(string family) =>
        "It contains a " + Lower(family) + ". Scene Patcher can't save or apply a mod object made from it.";

    static string Lower(string family) =>
        String.IsNullOrEmpty(family) ? "object" : Char.ToLowerInvariant(family[0]) + family.Substring(1);

    internal static string HoldsRisk(string family) =>
        Marked.Contains(family, StringComparer.Ordinal) ? HeldMarkers
        : family == SceneFamilies.StarterPlacement ? StarterMarker
        : family == SceneFamilies.BridgeConstruction ? ConstructionController
        : HeldNoCopyForm(family);

    internal static string OwnRisk(string family) =>
        family == SceneFamilies.BridgeConstruction ? ConstructionController : NoCopyForm(family);

    internal static bool IsCrossingSource(SceneObservation source) =>
        source.Family == SceneFamilies.CrossingController || source.Family == CrossingObjectScene.Family;

    internal static IEnumerable<string> ContentsNotices(SceneObservation source)
    {
        if (source.Family == SceneFamilies.CrossingMast)
        {
            yield return "The mod object keeps the mast's lights and any gate.";
            yield break;
        }
        yield return "The mod object doesn't include props that were placed near this object in the Map Editor. To add props at the new location, use the Map Editor.";
        if (IsCrossingSource(source))
            yield return "The mod object starts without detection.";
    }

    static readonly string[] Copied =
    {
        SceneFamilies.SceneObject,
        SceneFamilies.ChildObject,
        SceneFamilies.StationMapIcon,
        SceneFamilies.LocationSign,
        SceneFamilies.Bridge,
        SceneFamilies.SpawnPoint,
    };
    static readonly string[] Marked = { SceneFamilies.TrackMarker, SceneFamilies.Milepost, SceneFamilies.CrossingPad };
    static readonly string[] CrossingHolds = Copied
        .Concat(SceneFamilies.Crossing)
        .Concat(new[] { SceneFamilies.TrackMarker })
        .ToArray();

    internal static string EmptyHeading(string? crossingNodeLabel) =>
        crossingNodeLabel is { Length: > 0 } label ? label : "No selection";

    internal static string? EmptyHeadingTooltip(string? crossingNodeLabel, string? crossingPath) =>
        String.IsNullOrEmpty(crossingNodeLabel) || String.IsNullOrEmpty(crossingPath) ? null : crossingPath;

    internal static string? EmptyInstruction(string? crossingNodeLabel) =>
        String.IsNullOrEmpty(crossingNodeLabel) ? DuplicateState.SelectInstruction : null;

    internal const string Gone = "This object no longer exists. " + WindowGuidance.ClickRefresh;

    internal static string? Inactive(
        string? rule,
        string? sessionBlocked,
        string? editBlock,
        bool sourceExists,
        bool checkPending
    ) =>
        rule
        ?? (sessionBlocked != null ? sessionBlocked + " Open Session details for recovery options." : null)
        ?? editBlock
        ?? (!sourceExists ? Gone : null)
        ?? (checkPending ? "Wait for the scene check to finish." : null);

    internal static Refusal? ReasonRefusal(SceneObservation? selected, IEnumerable<string?>? familiesBelow)
    {
        if (selected == null)
            return null;
        if (selected.FamilyId == FamilyId.StarterPlacement)
            return Refusal.Custom(StarterMarker);
        if (selected.InspectionOnly != null)
            return selected.Refusal ?? Refusal.Custom(InspectionOnly);
        if (selected.FamilyId == FamilyId.CrossingMast)
            return selected.Identity.Structure == ExistingEquipmentScene.MastStructure
                ? null
                : selected.Refusal
                    ?? (
                        String.IsNullOrWhiteSpace(selected.Operations)
                            ? new Refusal(RefusalCode.State)
                            : new Refusal(RefusalCode.Structure, selected.Operations)
                    );
        var crossingObject = selected.FamilyId == FamilyId.CrossingObject;
        if (selected.FamilyId == FamilyId.CrossingController || crossingObject)
        {
            if (!crossingObject && !ObjectOperations.EditableStructure(selected.Identity.Structure))
                return selected.Refusal
                    ?? (
                        String.IsNullOrWhiteSpace(selected.Operations)
                            ? new Refusal(RefusalCode.State)
                            : new Refusal(RefusalCode.Structure, selected.Operations)
                    );
            return Holding(
                (familiesBelow ?? Enumerable.Empty<string>()).FirstOrDefault(family =>
                    family != null && !CrossingHolds.Contains(family, StringComparer.Ordinal)
                )
            );
        }
        if (!ObjectOperations.EditableStructure(selected.Identity.Structure))
            return selected.Refusal
                ?? (
                    String.IsNullOrWhiteSpace(selected.Operations)
                        ? new Refusal(RefusalCode.State)
                        : new Refusal(RefusalCode.Structure, selected.Operations)
                );
        if (
            !Copied.Contains(selected.Family, StringComparer.Ordinal)
            && !Marked.Contains(selected.Family, StringComparer.Ordinal)
        )
            return Refusal.Custom(OwnRisk(selected.Family));
        return Holding(
            (familiesBelow ?? Enumerable.Empty<string>()).FirstOrDefault(family =>
                family != null && family != selected.Family && !Copied.Contains(family, StringComparer.Ordinal)
            )
        );
    }

    static Refusal? Holding(string? family) => family == null ? null : Refusal.Custom(HoldsRisk(family));

    internal static string? Reason(SceneObservation? selected, IEnumerable<string?>? familiesBelow)
    {
        var refusal = ReasonRefusal(selected, familiesBelow);
        return EditReasons.Shown(refusal);
    }

    internal const string SelectTitle = "Cancel Duplicate?",
        KeepChoice = "Keep duplicating",
        CancelChoice = "Cancel Duplicate";

    internal static string SelectQuestion(string sourceName, string selectedName) =>
        "Discard the unplaced mod object made from " + sourceName + " and inspect " + selectedName + "?";

    internal static string Title(string sourceName) => "Duplicating " + sourceName;

    internal DuplicateStep Step { get; private set; }
    internal bool Open => Step != DuplicateStep.None;
    internal SceneObservation? Source { get; private set; }
    internal double[]? Ghost { get; private set; }
    internal object? Selecting { get; private set; }
    internal string? Message { get; private set; }
    Placement? pendingMastPlacement;
    internal IReadOnlyList<TargetIdentity> MastChoices { get; private set; } = Array.Empty<TargetIdentity>();
    internal TargetIdentity? SelectedMastController { get; private set; }
    internal bool CanConfirmMast => SelectedMastController != null && Selecting == null;
    internal string? Instruction =>
        MastChoices.Count > 0 ? null
        : Step == DuplicateStep.Placing ? PlacingInstruction
        : Step == DuplicateStep.Blank ? BlankInstruction
        : null;
    internal string[] Actions =>
        Step == DuplicateStep.Placing ? new[] { ReleaseLabel, CancelLabel }
        : Step == DuplicateStep.Blank ? new[] { PlaceLabel, CancelLabel }
        : Array.Empty<string>();

    internal void Begin(SceneObservation? source)
    {
        if (source == null || Open)
            return;
        Source = source;
        Step = DuplicateStep.Blank;
        Message = null;
    }

    internal void Place()
    {
        if (Step == DuplicateStep.Blank && Selecting == null && MastChoices.Count == 0)
        {
            Step = DuplicateStep.Placing;
            Message = null;
        }
    }

    internal bool Release()
    {
        if (Step != DuplicateStep.Placing)
            return false;
        Step = DuplicateStep.Blank;
        Ghost = null;
        return true;
    }

    internal SceneObservation? Cancel()
    {
        var source = Source;
        End();
        return source;
    }

    internal bool AskBeforeSelecting(object? selection)
    {
        if (!Open || selection == null)
            return false;
        Release();
        Selecting = selection;
        return true;
    }

    internal void KeepDuplicate()
    {
        Selecting = null;
    }

    internal object? CancelForSelection()
    {
        var chosen = Selecting;
        End();
        return chosen;
    }

    internal void End()
    {
        Step = DuplicateStep.None;
        Source = null;
        Message = null;
        Ghost = null;
        Selecting = null;
        ClearMastChoices();
    }

    void ClearMastChoices()
    {
        pendingMastPlacement = null;
        MastChoices = Array.Empty<TargetIdentity>();
        SelectedMastController = null;
    }

    internal void SelectMastController(TargetIdentity controller)
    {
        if (MastChoices.Contains(controller))
            SelectedMastController = controller;
    }

    internal TargetIdentity? ConfirmMast(Func<SceneObservation, Placement, TargetIdentity, Outcome?> place)
    {
        if (
            !CanConfirmMast
            || Source is not { } source
            || pendingMastPlacement is not { } placement
            || SelectedMastController is not { } controller
        )
            return null;
        var outcome = place(source, placement, controller);
        ClearMastChoices();
        return CompletePlacement(outcome);
    }

    internal TargetIdentity? Tick(
        IPlacingPointer? pointer,
        Func<SceneObservation, Placement, Outcome?>? place,
        Func<Placement, IReadOnlyList<TargetIdentity>>? mastControllers = null
    )
    {
        if (Step != DuplicateStep.Placing || pointer == null || place == null || Source is not { } source)
            return null;
        var at = pointer.Pointer;
        Ghost = at == null ? null : pointer.MapPoint(at);
        var click = pointer.WorldClick;
        if (click == null)
            return null;
        var point = pointer.MapPoint(click);
        if (point == null)
        {
            Message = NoGround;
            return null;
        }
        var placement = new Placement(point, source.Rotation.ToArray());
        if (source.Identity.Structure == ExistingEquipmentScene.MastStructure && mastControllers != null)
        {
            var nearest = mastControllers(placement);
            if (nearest.Count > 1)
            {
                pendingMastPlacement = placement;
                MastChoices = nearest;
                Step = DuplicateStep.Blank;
                Ghost = null;
                Message = ModObjects.ChooseMastController;
                return null;
            }
        }
        return CompletePlacement(place(source, placement));
    }

    TargetIdentity? CompletePlacement(Outcome? outcome)
    {
        if (outcome == null || !outcome.Applied)
        {
            Step = DuplicateStep.Blank;
            Ghost = null;
            Message = outcome?.Error ?? "Couldn't place the object.";
            if (outcome?.Failure == FailureKind.IncompleteCleanup)
            {
                Message =
                    EditReasons.Sentence(Message)
                    + " What remains: "
                    + String.Join("; ", outcome.Remaining.Select(line => line.TrimEnd('.')))
                    + ". "
                    + WindowGuidance.ReloadMapEditor;
            }
            return null;
        }
        var placed = outcome.Target;
        End();
        return placed;
    }
}
