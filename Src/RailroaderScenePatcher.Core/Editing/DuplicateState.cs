// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing {
    internal interface IPlacingPointer {
        double[] Pointer { get; }
        double[] WorldClick { get; }
        double[] MapPoint(double[] screen);
    }
    internal enum DuplicateStep { None, Blank, Placing }
    // Unplaced mod object exists only in UI state until the placing click.
    internal sealed class DuplicateState {
        internal const string Label = "Duplicate", Tip = "Create a mod object from this object and place it in the world.";
        internal const string PlaceLabel = "Place",
            PlaceTip = "Show a preview of the object at the pointer. Left-click the ground to place the object there.";
        internal const string ReleaseLabel = "Release", ReleaseTip = "Hide the preview and return to Place without placing the object.";
        internal const string CancelLabel = "Cancel", CancelTip = "Discard the unplaced mod object and return to the source object.";
        internal const string BlankInstruction = "Move the camera to the new location, then click Place.";
        internal const string PlacingInstruction = "Left-click the ground to place the object. Click Release or press Esc to stop placing.";
        internal const string PointerInstruction = "Left-click to place";
        internal const int PointerFontSize = 14;
        internal sealed class PointerMarkLayout {
            internal int FontSize;
            internal double[] Box, Label;
            internal double CrossGap, CrossArm, CrossThickness;
        }
        // Matches UITooltipController.UpdateCallout offset at EffectiveCanvasScale, clamped inside screen without flipping sides.
        internal static PointerMarkLayout PointerMark(
            double[] pointer, double scale, Func<int, (double Width, double Height)> measure, double screenWidth, double screenHeight) {
            if (!(scale > 0) || Double.IsInfinity(scale)) scale = 1;
            double Px(double units) => Math.Max(1, Math.Round(units * scale));
            var font = Math.Max(1, (int)Math.Round(PointerFontSize * scale));
            var text = measure(font);
            double labelWidth = Math.Ceiling(text.Width) + 1, labelHeight = Math.Ceiling(text.Height);
            double padX = Px(6), padY = Px(3);
            double boxWidth = labelWidth + 2 * padX, boxHeight = labelHeight + 2 * padY;
            var x = pointer[0] + CalloutRight * scale;
            var y = pointer[1] + CalloutBelow * scale;
            if (x + boxWidth > screenWidth) x = screenWidth - boxWidth;
            if (y + boxHeight > screenHeight) y = screenHeight - boxHeight;
            return new PointerMarkLayout {
                FontSize = font, CrossGap = Px(4), CrossArm = Px(10), CrossThickness = Math.Max(2, Px(2)),
                Box = new[] { x, y, boxWidth, boxHeight }, Label = new[] { x + padX, y + padY, labelWidth, labelHeight } };
        }
        internal const double CalloutRight = 12, CalloutBelow = 4;
        internal const string LockReason = "Place the object or click Cancel first.";
        internal const string NoGround = "Move the pointer over the ground and left-click to place the object.";
        internal const string NotPlaced = "Not placed";
        internal const string Placed = "Mod object placed. Click Save when you're done.";
        internal const string RemoveTip = "Remove this mod object and any edits you made to its parts.";
        internal const string CrossingField = "Crossing", NotThisMods = "This mod doesn't change this object.",
            Removed = "Mod object removed. Click Save when you're done.";
        // A copy is a marker no new-game setup reads: excluded below a setup (SceneObjectRules.ScopeExclusion) and outside the
        // starter family (StarterSetups.Use), so no family could resolve the copy's target to save or edit it again.
        internal const string StarterMarker = "No new-game setup would read the new starter placement marker. "
                + "Scene Patcher couldn't find it again to save or edit it.",
            InspectionOnly = "You can only inspect this object.";
        // Each refusal names its real risk. A copy keeps every reference that points outside the copied objects, so a copied
        // construction controller would drive the same objects as its source.
        internal const string ConstructionController = "Both construction controllers would show and hide the same objects. "
            + "The objects could stop reflecting the construction state of their track segments.";
        // A copied marker registers its ID on enable (ModObjectWorld.Build), and the copy of a group keeps the IDs of the
        // markers it holds.
        internal const string HeldMarkers = "The new mod object would reuse the original track markers' IDs. "
            + "The game registers each ID only once, so the new markers would replace the originals on the track.";
        // Only the families in Copied, Marked and the crossings have a saved form for a copy.
        internal static string NoCopyForm(string family) => $"Scene Patcher can't save or apply a mod object made from a {Lower(family)}.";
        internal static string HeldNoCopyForm(string family) =>
            $"It contains a {Lower(family)}. Scene Patcher can't save or apply a mod object made from it.";
        static string Lower(string family) =>
            String.IsNullOrEmpty(family) ? "object" : Char.ToLowerInvariant(family[0]) + family.Substring(1);
        // The real risk of copying an object that holds the given family.
        internal static string HoldsRisk(string family) =>
            Marked.Contains(family, StringComparer.Ordinal) ? HeldMarkers
            : family == SceneFamilies.StarterPlacement ? StarterMarker
            : family == SceneFamilies.BridgeConstruction ? ConstructionController
            : HeldNoCopyForm(family);
        // The real risk of copying an object of this family itself, for the families without a copy.
        internal static string OwnRisk(string family) =>
            family == SceneFamilies.BridgeConstruction ? ConstructionController : NoCopyForm(family);
        internal static bool IsCrossingSource(SceneObservation source) =>
            source.Family == SceneFamilies.CrossingController || source.Family == CrossingObjectScene.Family;
        internal static IEnumerable<string> ContentsNotices(SceneObservation source) {
            if (source.Family == SceneFamilies.CrossingMast) {
                yield return "The mod object keeps the mast's lights and any gate.";
                yield break;
            }
            yield return "Props near the object come from the Map Editor, so the mod object doesn't include them. "
                + "To add props at the new place, use the Map Editor.";
            if (IsCrossingSource(source)) yield return "The mod object starts without detection.";
        }
        // Copied families rebuild cleanly; bridges lose construction controllers and spawn points take lower priority.
        static readonly string[] Copied = {
            SceneFamilies.SceneObject, SceneFamilies.ChildObject, SceneFamilies.StationMapIcon, SceneFamilies.LocationSign,
            SceneFamilies.Bridge, SceneFamilies.SpawnPoint
        };
        // Marked families get a new marker ID and bind by placed position.
        static readonly string[] Marked = { SceneFamilies.TrackMarker, SceneFamilies.Milepost, SceneFamilies.CrossingPad };
        // Duplicated crossings omit detection spans, whistle signs, and mod-added children.
        static readonly string[] CrossingHolds = Copied.Concat(SceneFamilies.Crossing).Append(SceneFamilies.TrackMarker).ToArray();
        internal static string EmptyHeading(string crossingNodeLabel) =>
            String.IsNullOrEmpty(crossingNodeLabel) ? "No selection" : crossingNodeLabel;
        internal static string EmptyHeadingTooltip(string crossingNodeLabel, string crossingPath) =>
            String.IsNullOrEmpty(crossingNodeLabel) || String.IsNullOrEmpty(crossingPath) ? null : crossingPath;
        internal static string EmptyInstruction(string crossingNodeLabel) =>
            String.IsNullOrEmpty(crossingNodeLabel) ? CommandBand.SelectInstruction : null;
        internal const string Gone = "This object no longer exists. " + WindowGuidance.ClickRefresh;
        internal static string Inactive(string rule, string sessionBlocked, string editBlock, bool sourceExists, bool checkPending) =>
            rule ?? (sessionBlocked != null ? sessionBlocked + " Open Session details for recovery options." : null) ?? editBlock
            ?? (!sourceExists ? Gone : null) ?? (checkPending ? "Wait for the scene check to finish." : null);
        internal static Refusal ReasonRefusal(SceneObservation selected, IEnumerable<string> familiesBelow) {
            if (selected == null) return null;
            if (selected.FamilyId == FamilyId.StarterPlacement) return Refusal.Custom(StarterMarker);
            // An inspection-only object keeps the refusal that names why it can't be edited.
            if (selected.InspectionOnly != null) return selected.Refusal ?? Refusal.Custom(InspectionOnly);
            if (selected.FamilyId == FamilyId.CrossingMast)
                return selected.Identity.Structure == ExistingEquipmentScene.MastStructure ? null : Uneditable(selected);
            var below = familiesBelow ?? Enumerable.Empty<string>();
            var crossingObject = selected.FamilyId == FamilyId.CrossingObject;
            if (selected.FamilyId == FamilyId.CrossingController || crossingObject) {
                // Uneditable crossings cannot receive detection either.
                if (!crossingObject && !CommandBand.EditableStructure(selected.Identity.Structure)) return Uneditable(selected);
                return Holding(below.FirstOrDefault(family => family != null && !CrossingHolds.Contains(family, StringComparer.Ordinal)));
            }
            // An uneditable object has no structure a mod object could name as its source, and an uneditable marker can't
            // take a new marker ID.
            if (!CommandBand.EditableStructure(selected.Identity.Structure)) return Uneditable(selected);
            var family = selected.Family;
            if (!Copied.Contains(family, StringComparer.Ordinal) && !Marked.Contains(family, StringComparer.Ordinal))
                return Refusal.Custom(OwnRisk(family));
            return Holding(below.FirstOrDefault(held => held != null && held != family && !Copied.Contains(held, StringComparer.Ordinal)));
        }
        internal static Refusal Uneditable(SceneObservation selected) => selected.Refusal ?? (String.IsNullOrWhiteSpace(selected.Operations)
            ? new Refusal(RefusalCode.State) : new Refusal(RefusalCode.Structure, selected.Operations));
        static Refusal Holding(string family) => family == null ? null : Refusal.Custom(HoldsRisk(family));
        internal static string Reason(SceneObservation selected, IEnumerable<string> familiesBelow) {
            var refusal = ReasonRefusal(selected, familiesBelow);
            return EditReasons.Shown(refusal);
        }
        internal const string SelectTitle = "Cancel Duplicate?", KeepChoice = "Keep duplicating", CancelChoice = "Cancel Duplicate";
        internal static string SelectQuestion(SceneObservation source, string selectedName) =>
            "Discard the unplaced mod object made from " + source.DisplayName + " and inspect " + selectedName + "?";
        internal static string Title(SceneObservation source) => "Duplicating " + source.DisplayName;

        internal DuplicateStep Step { get; private set; }
        internal bool Open => Step != DuplicateStep.None;
        internal SceneObservation Source { get; private set; }
        internal double[] Ghost { get; private set; }
        internal object Selecting { get; private set; }
        internal string Message { get; private set; }
        Placement pendingMastPlacement;
        internal IReadOnlyList<TargetIdentity> MastChoices { get; private set; } = Array.Empty<TargetIdentity>();
        internal TargetIdentity SelectedMastController { get; private set; }
        internal bool CanConfirmMast => SelectedMastController != null && Selecting == null;
        internal string Instruction => MastChoices.Count > 0 ? null : Step switch {
            DuplicateStep.Placing => PlacingInstruction,
            DuplicateStep.Blank => BlankInstruction,
            _ => null
        };
        internal string[] Actions => Step switch {
            DuplicateStep.Placing => new[] { ReleaseLabel, CancelLabel },
            DuplicateStep.Blank => new[] { PlaceLabel, CancelLabel },
            _ => new string[0]
        };

        // The group a copy of this source stands beside: the part's group, or for a separate part the group it came from.
        internal static string GroupOf(SceneObservation source) => source?.GroupPath ?? source?.SeparateFrom;

        internal void Begin(SceneObservation source) {
            if (source == null || Open) return;
            Source = source; Step = DuplicateStep.Blank; Message = null;
        }
        internal void Place() {
            if (Step != DuplicateStep.Blank || Selecting != null || MastChoices.Count != 0) return;
            Step = DuplicateStep.Placing;
            Message = null;
        }
        internal bool Release() {
            if (Step != DuplicateStep.Placing) return false;
            Step = DuplicateStep.Blank; Ghost = null;
            return true;
        }
        internal SceneObservation Cancel() {
            var source = Source;
            End();
            return source;
        }
        internal bool AskBeforeSelecting(object selection) {
            if (!Open || selection == null) return false;
            Release();
            Selecting = selection;
            return true;
        }
        internal void KeepDuplicate() { Selecting = null; }
        internal object CancelForSelection() {
            var chosen = Selecting;
            End();
            return chosen;
        }
        internal void End() {
            Step = DuplicateStep.None;
            Source = null;
            Message = null;
            Ghost = null;
            Selecting = null;
            ClearMastChoices();
        }
        void ClearMastChoices() {
            pendingMastPlacement = null;
            MastChoices = Array.Empty<TargetIdentity>();
            SelectedMastController = null;
        }
        internal void SelectMastController(TargetIdentity controller) {
            if (MastChoices.Contains(controller)) SelectedMastController = controller;
        }
        internal TargetIdentity ConfirmMast(Func<SceneObservation, Placement, TargetIdentity, Outcome> place) {
            if (!CanConfirmMast) return null;
            var outcome = place(Source, pendingMastPlacement, SelectedMastController);
            ClearMastChoices();
            return CompletePlacement(outcome);
        }
        internal TargetIdentity Tick(IPlacingPointer pointer, Func<SceneObservation, Placement, Outcome> place,
            Func<Placement, IReadOnlyList<TargetIdentity>> mastControllers = null) {
            if (Step != DuplicateStep.Placing || pointer == null || place == null) return null;
            var at = pointer.Pointer;
            Ghost = at == null ? null : pointer.MapPoint(at);
            var click = pointer.WorldClick;
            if (click == null) return null;
            var point = pointer.MapPoint(click);
            if (point == null) { Message = NoGround; return null; }
            var placement = new Placement(point, Source.Rotation.ToArray());
            if (Source.Identity.Structure == ExistingEquipmentScene.MastStructure && mastControllers != null) {
                var nearest = mastControllers(placement);
                if (nearest.Count > 1) {
                    pendingMastPlacement = placement;
                    MastChoices = nearest;
                    Step = DuplicateStep.Blank;
                    Ghost = null;
                    Message = ModObjects.ChooseMastController;
                    return null;
                }
            }
            return CompletePlacement(place(Source, placement));
        }
        TargetIdentity CompletePlacement(Outcome outcome) {
            if (outcome == null || !outcome.Applied) {
                Step = DuplicateStep.Blank; Ghost = null;
                Message = outcome?.Error ?? "Couldn't place the object.";
                if (outcome?.Failure == FailureKind.IncompleteCleanup) {
                    Message = CommandBand.Sentence(Message) + " What remains: "
                        + String.Join("; ", outcome.Remaining.Select(line => line.TrimEnd('.'))) + ". " + WindowGuidance.ReloadMapEditor;
                }
                return null;
            }
            var placed = outcome.Target;
            End();
            return placed;
        }
    }
}
