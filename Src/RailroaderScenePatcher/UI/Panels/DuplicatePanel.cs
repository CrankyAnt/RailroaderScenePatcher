// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Outliner;
using RailroaderScenePatcher.UI.Window;
using RailroaderScenePatcher.World;
using RailroaderScenePatcher.World.Overlay;
using TMPro;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Panels;

internal sealed class DuplicatePanel(
    ScenePatcherUi ui,
    Func<SceneObservation?> selected,
    Func<SceneInventory?> inventory,
    Func<MapEditorAttachment?> attachment,
    EditFeedback feedback,
    OutlinerPanel outliner,
    EmptyFileCleanupPanel cleanup,
    Func<int, int> nextRandom,
    (
        Action<SceneObservation, InspectorTab> InspectOn,
        Func<string?> EditingBlock,
        Func<bool> Pending,
        Func<bool> Busy,
        Func<bool> FileLocked,
        Action EndEdits,
        Func<Func<Outcome>, Outcome> TrackTerrain,
        Func<Vector2?> WorldClick
    ) session
)
{
    const InspectorTab TabWithoutFirstClickEdits = InspectorTab.Placement;
    static readonly FeedbackPlace DuplicatePlace = new("Duplicate");
    const string NoEditing = "editing is unavailable";

    sealed class PlacingPointer : IPlacingPointer
    {
        internal Vector2? At,
            Click;
        public double[]? Pointer => At is Vector2 point ? new double[] { point.x, point.y } : null;
        public double[]? WorldClick => Click is Vector2 point ? new double[] { point.x, point.y } : null;

        public double[]? MapPoint(double[] click)
        {
            var camera = Camera.main;
            var terrain = LayerMask.NameToLayer("Terrain");
            if (camera == null || terrain < 0)
                return null;
            var ray = camera.ScreenPointToRay(new Vector3((float)click[0], Screen.height - (float)click[1], 0));
            if (!Physics.Raycast(ray, out var hit, 20000f, 1 << terrain))
                return null;
            var map = NativeInventory.MapPosition(hit.point, true);
            return new double[] { map.x, map.y, map.z };
        }
    }

    readonly DuplicateState duplicate = new DuplicateState();
    readonly PlacingPointer placingPointer = new PlacingPointer();
    readonly PlacingGhost placingGhost = new PlacingGhost();
    PlacingMark? placingMark;
    TargetIdentity? placedModObject;
    SpatialCandidate? crossingNodeFrame;
    OutlinerGrouping.GroupNode? crossingNodeFramed;

    internal bool Open => duplicate.Open;
    internal bool Placing => duplicate.Step == DuplicateStep.Placing;

    internal bool ReleasePlacing() => duplicate.Release();

    internal void Detach()
    {
        duplicate.End();
        placingGhost.Clear();
        placedModObject = null;
    }

    string? Reason()
    {
        var subject = selected() ?? CrossingNodeSource();
        if (subject == null)
            return "Inspect an object first.";
        return DuplicateState.Inactive(
            Rule(subject),
            attachment()?.Session.Blocked,
            session.EditingBlock(),
            PatcherBehaviour.Alive(subject),
            session.Pending()
        );
    }

    internal static Refusal? RuleRefusal(SceneObservation subject)
    {
        try
        {
            return DuplicateState.ReasonRefusal(subject, NativeInventory.FamiliesBelowOf(subject.Handle));
        }
        catch (Exception e)
        {
            return new Refusal(
                RefusalCode.State,
                "The object couldn't be read: "
                    + (PatcherLog.Reason(e, useBaseException: true) ?? "").TrimEnd('.')
                    + "."
            );
        }
    }

    static string? Rule(SceneObservation subject)
    {
        try
        {
            return DuplicateState.Reason(subject, NativeInventory.FamiliesBelowOf(subject.Handle));
        }
        catch (Exception e)
        {
            return "The object couldn't be read: "
                + (PatcherLog.Reason(e, useBaseException: true) ?? "").TrimEnd('.')
                + ".";
        }
    }

    SceneObservation? CrossingNodeSource()
    {
        var node = selected() == null ? outliner.CrossingNode : null;
        if (
            node?.Identity == null
            || !(node.Member?.Handle is GameObject member)
            || member == null
            || member.transform.parent == null
        )
            return null;
        var crossing = member.transform.parent.gameObject;
        var at = NativeInventory.MapPosition(crossing.transform);
        var turn = crossing.transform.rotation;
        return new SceneObservation(
            crossing,
            node.Identity,
            CrossingObjectScene.Family,
            crossing.activeInHierarchy,
            new double[] { at.x, at.y, at.z },
            new double[] { turn.x, turn.y, turn.z, turn.w },
            Array.Empty<ObservedBinding>(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            null,
            new SceneObservationDetails { DisplayName = node.Label }
        );
    }

    internal SpatialCandidate? CrossingNodeFrame()
    {
        var node = selected() == null ? outliner.CrossingNode : null;
        if (node == null)
            return null;
        if (
            ReferenceEquals(node, crossingNodeFramed)
            && crossingNodeFrame?.Choice.Handle is GameObject held
            && held != null
        )
            return crossingNodeFrame;
        crossingNodeFramed = node;
        crossingNodeFrame = null;
        var crossing = CrossingNodeSource();
        if (crossing == null || node.Point == null || node.Point.Length != 3)
            return null;
        GameObject[] Handles(Func<SceneObservation, bool> which) =>
            node.Members.Where(which).Select(m => m.Handle).OfType<GameObject>().Where(go => go != null).ToArray();
        var observed = SpatialSelectionScene.Observe(crossing);
        return crossingNodeFrame = new SpatialCandidate(
            observed.Choice,
            new[] { new Vector3((float)node.Point[0], (float)node.Point[1], (float)node.Point[2]) },
            observed.Details,
            crossing,
            parts: Handles(m => true),
            uncutParts: Handles(m => m.Family == SceneFamilies.CrossingPad)
        );
    }

    internal string? CrossingNodeLabel() =>
        selected() == null && outliner.CrossingNode?.Identity != null ? outliner.CrossingNode.Label : null;

    internal RectTransform EmptyHeading(UIPanelBuilder builder)
    {
        var label = CrossingNodeLabel();
        var identity = outliner.CrossingNode?.Identity;
        var reference =
            identity == null
                ? null
                : ReferenceReadout.SceneObject(
                    identity,
                    ReferenceReadout.Current(ReferenceStatus.Observed, inventory()?.IsStale == true)
                );
        return ScenePatcherUi.Heading(
            builder,
            ScenePatcherUi.Literal(DuplicateState.EmptyHeading(label)),
            "Object",
            DuplicateState.EmptyHeadingTooltip(label, reference)
        );
    }

    internal void DrawCrossingNode(UIPanelBuilder builder)
    {
        var node = outliner.CrossingNode;
        var identity = node?.Identity;
        var key = outliner.CrossingNodeKey;
        if (identity == null)
            return;
        ScenePatcherUi.Field(
            builder,
            DuplicateState.CrossingField,
            ScenePatcherUi.Breakable(
                ReferenceReadout.Target(
                    identity,
                    ReferenceReadout.Current(ReferenceStatus.Observed, inventory()?.IsStale == true)
                )
            )
        );
        var made = false;
        try
        {
            made = attachment() is { } editor && editor.Session.IsModObject(identity);
        }
        catch { }
        var remove = !made ? DuplicateState.NotThisMods : cleanup.CleanupCommandBlock();
        ui.ActionRow(
            builder,
            new[]
            {
                DuplicateAct(),
                ScenePatcherUi.Slot(InspectorLayout.RemoveModification, DuplicateState.RemoveTip, remove, () =>
                    cleanup.RemoveWithCleanup(
                        identity,
                        DuplicatePlace,
                        () => key == outliner.CrossingNodeKey,
                        (choice, _) => RemoveCrossing(identity, choice)
                    )
                ),
            },
            null
        );
    }

    void RemoveCrossing(TargetIdentity identity, EmptyFileChoice? choice)
    {
        string? refused = null;
        var tone = StatusTone.Plain;
        try
        {
            if (attachment() is not { } editor)
                throw new InvalidOperationException(NoEditing);
            var outcome = editor.Session.Remove(identity, null, choice);
            if (!outcome.Applied)
            {
                refused = outcome.Error;
                if (refused == null)
                {
                    refused = "The patcher doesn't know the cause. " + PatcherLog.ReportToAuthor;
                    tone = StatusTone.Bad;
                }
            }
        }
        catch (Exception e)
        {
            refused = PatcherLog.Reason(e);
        }
        if (refused != null)
            feedback.Report(DuplicatePlace, "Couldn't remove the crossing. " + refused.TrimEnd('.') + ".", tone);
        else
        {
            outliner.ClearCrossingNode();
            feedback.Report(DuplicatePlace, DuplicateState.Removed, StatusTone.Plain);
        }
        ui.Presentation?.RequestRefresh();
    }

    internal UiAct DuplicateAct() => ScenePatcherUi.Slot(DuplicateState.Label, DuplicateState.Tip, Reason(), Begin);

    void Begin()
    {
        var subject = selected() ?? CrossingNodeSource();
        if (subject == null || Open || Reason() != null)
            return;
        session.EndEdits();
        duplicate.Begin(subject);
        ui.Presentation?.RequestRefresh();
    }

    void Cancel()
    {
        duplicate.Cancel();
        ui.Presentation?.RequestRefresh();
    }

    static string SourceName(SceneObservation source) =>
        source.Family == CrossingObjectScene.Family ? source.DisplayName : OutlinerGrouping.RowName(source);

    internal bool AskBeforeOutlinerSelection(object target, string name, Action select)
    {
        if (duplicate.Source is not { } source || !duplicate.AskBeforeSelecting(target))
            return false;
        ui.Presentation?.RequestRefresh();
        var answered = false;
        void Choose(bool cancel, Action dismiss)
        {
            if (answered)
                return;
            answered = true;
            dismiss();
            if (!ReferenceEquals(duplicate.Selecting, target))
                return;
            if (!cancel)
            {
                duplicate.KeepDuplicate();
                ui.Presentation?.RequestRefresh();
                return;
            }
            duplicate.CancelForSelection();
            ui.Presentation?.RequestRefresh();
            select();
        }
        try
        {
            ConfirmDialog.Show(
                DuplicateState.SelectTitle,
                DuplicateState.SelectQuestion(SourceName(source), name),
                600,
                (buttons, dismiss) =>
                {
                    buttons.AddButtonMedium(DuplicateState.KeepChoice, () => Choose(false, dismiss));
                    buttons.AddButtonMedium(DuplicateState.CancelChoice, () => Choose(true, dismiss));
                },
                onCancel: dismiss => Choose(false, dismiss)
            );
        }
        catch (Exception e)
        {
            duplicate.KeepDuplicate();
            feedback.Report(
                DuplicatePlace,
                "Couldn't open the confirmation to cancel Duplicate. "
                    + (PatcherLog.Reason(e, useBaseException: true) ?? "").TrimEnd('.')
                    + ". Click Cancel to discard the unplaced mod object.",
                StatusTone.Plain
            );
        }
        return true;
    }

    internal void End()
    {
        if (!Open)
            return;
        duplicate.End();
        ui.Presentation?.RequestRefresh();
    }

    void DrawContents(UIPanelBuilder builder, SceneObservation source)
    {
        ScenePatcherUi.FieldLabel(builder, "Source");
        Notice(builder, ScenePatcherUi.Breakable(SourceName(source)));
        var crossing = DuplicateState.IsCrossingSource(source);
        foreach (var notice in DuplicateState.ContentsNotices(source))
            Notice(builder, notice);
        if (source.Handle is GameObject root && root != null && inventory() is { } current)
        {
            var excluded = crossing ? ModObjectWorld.NotHeld(root) : new List<GameObject>();
            var parts = current
                .Entries.Where(entry =>
                    entry.Handle is GameObject part
                    && part != null
                    && part != root
                    && part.transform.IsChildOf(root.transform)
                    && (!crossing || entry.Family != SceneFamilies.TrackSpan)
                    && !excluded.Any(left => left != null && part.transform.IsChildOf(left.transform))
                )
                .ToArray();
            if (parts.Length > 0)
            {
                ScenePatcherUi.FieldLabel(builder, "Parts included");
                var labels = crossing
                    ? OutlinerGrouping.CrossingPartLabels(parts)
                    : parts.Select(OutlinerGrouping.RowName);
                foreach (var label in labels)
                    Notice(builder, ScenePatcherUi.Breakable(label));
            }
        }
    }

    static void Notice(UIPanelBuilder builder, string text) => builder.AddLabel(text, label =>
        {
            label.richText = false;
            label.textWrappingMode = TextWrappingModes.Normal;
        });

    internal void Draw(UIPanelBuilder builder)
    {
        if (duplicate.Source is not { } source)
            return;
        ScenePatcherUi
            .Heading(
                builder,
                ScenePatcherUi.Literal(DuplicateState.Title(SourceName(source))),
                DuplicatePlace.Name,
                ReferenceReadout.SceneObject(source.Identity, ReferenceStatus.Observed)
            )
            .Height(ScenePatcherUi.RowHeight);
        ScenePatcherUi.Line(
            builder,
            ScenePatcherUi.Literal(
                InventoryPresentationState.ShownFamily(
                    source,
                    OutlinerGrouping.StandsAlone(inventory()?.Entries, source)
                )
            )
                + "   "
                + DuplicateState.NotPlaced,
            "State",
            null,
            ScenePatcherUi.RowHeight
        );
        ScenePatcherUi.Heading(builder, "Object", null, null).Height(30);
        ui.ScrollBody(builder, ScenePatcherUi.TabBodyMinimumHeight, content =>
        {
            if (duplicate.Instruction != null)
                ScenePatcherUi.PlainLabel(content, duplicate.Instruction);
            if (duplicate.Message != null)
                ScenePatcherUi.PlainLabel(content, duplicate.Message);
            for (var i = 0; i < duplicate.MastChoices.Count; i++)
            {
                var controller = duplicate.MastChoices[i];
                var label = SelectionOffers.Shortened(ModObjects.NameOf(controller.Path));
                var reference = ReferenceReadout.SceneObject(controller, ReferenceStatus.Observed);
                if (ReferenceEquals(controller, duplicate.SelectedMastController))
                    ScenePatcherUi.Field(content, "Crossing controller", ScenePatcherUi.Breakable(reference));
                else
                    ui.Button(
                            content,
                            SelectionOffers.ChoiceTag("Choose", i + 1, duplicate.MastChoices.Count)
                                + ": "
                                + ScenePatcherUi.Literal(label),
                            () =>
                            {
                                duplicate.SelectMastController(controller);
                                ui.Presentation?.RequestRefresh();
                            }
                        )
                        .Tooltip("Crossing controller", reference);
            }
            DrawContents(content, source);
            ScenePatcherUi.Field(
                content,
                "Family",
                InventoryPresentationState.ShownFamily(
                    source,
                    OutlinerGrouping.StandsAlone(inventory()?.Entries, source)
                )
            );
            ScenePatcherUi.Field(content, "Position", DuplicateState.NotPlaced);
        });
        ui.ActionRow(
            builder,
            new[]
            {
                Placing ? ScenePatcherUi.Slot(DuplicateState.ReleaseLabel, DuplicateState.ReleaseTip, null, () =>
                    {
                        duplicate.Release();
                        ui.Presentation?.RequestRefresh();
                    })
                : duplicate.MastChoices.Count > 0
                    ? ScenePatcherUi.Slot(
                        DuplicateState.PlaceLabel,
                        "Place the mast at the point you chose.",
                        duplicate.CanConfirmMast ? null : ModObjects.ChooseMastController,
                        () => Run(() => duplicate.ConfirmMast(Place))
                    )
                : ScenePatcherUi.Slot(DuplicateState.PlaceLabel, DuplicateState.PlaceTip, null, () =>
                {
                    duplicate.Place();
                    ui.Presentation?.RequestRefresh();
                }),
                ScenePatcherUi.Slot(
                    DuplicateState.CancelLabel,
                    DuplicateState.CancelTip,
                    null,
                    Cancel,
                    "Cancel Duplicate"
                ),
            },
            null
        );
    }

    internal void Tick(bool open)
    {
        if (!Open)
        {
            placingGhost.Clear();
            return;
        }
        var source = duplicate.Source?.Handle as GameObject;
        if (
            !open
            || attachment() is not { } editor
            || session.FileLocked()
            || ui.LivePresentation.Compact
            || source == null
        )
        {
            End();
            placingGhost.Clear();
            return;
        }
        if (!Placing || session.Busy())
        {
            placingGhost.Hide();
            return;
        }
        var mouse = Input.mousePosition;
        var pointer = new Vector2(mouse.x, Screen.height - mouse.y);
        placingPointer.At = ui.LivePresentation.PanelBounds.Contains(pointer) ? (Vector2?)null : pointer;
        placingPointer.Click = session.WorldClick();
        var message = duplicate.Message;
        Run(() =>
            duplicate.Tick(
                placingPointer,
                (from, placement) => Place(from, placement, null),
                editor.Session.MastControllersAt
            )
        );
        if (
            Placing
            && duplicate.Ghost != null
            && duplicate.Source is { } placing
            && !StationMapIconRules.ShowsMapIcon(placing)
        )
        {
            var turn = placing.Rotation;
            try
            {
                placingGhost.Show(
                    source,
                    duplicate.Ghost,
                    new Quaternion((float)turn[0], (float)turn[1], (float)turn[2], (float)turn[3])
                );
            }
            catch (Exception e)
            {
                placingGhost.Clear();
                PatcherLog.Debug(
                    "The placement preview is unavailable: " + PatcherLog.Reason(e, useBaseException: true)
                );
            }
        }
        else
            placingGhost.Hide();
        if (!Placing || duplicate.Message != message)
            ui.Presentation?.RequestRefresh();
    }

    Outcome? Place(SceneObservation from, Placement placement, TargetIdentity? controller)
    {
        var editor = attachment() ?? throw new InvalidOperationException(NoEditing);
        var outcome = session.TrackTerrain(() =>
            editor.Session.PlaceModObject(from.Identity, placement, null, from.HomeGroup, nextRandom, controller)
        );
        if (outcome != null && !outcome.Applied)
            PatcherLog.Debug(
                "Duplicate couldn't place a mod object made from "
                    + ReferenceReadout.Target(from.Identity, ReferenceStatus.Observed)
                    + ": "
                    + outcome.Error
            );
        return outcome;
    }

    void Run(Func<TargetIdentity?> place)
    {
        TargetIdentity? placed = null;
        try
        {
            placed = place();
        }
        catch (Exception e)
        {
            duplicate.End();
            feedback.Report(
                DuplicatePlace,
                "The object couldn't be placed: " + (PatcherLog.Reason(e) ?? "").TrimEnd('.') + ".",
                StatusTone.Plain
            );
        }
        if (placed != null)
        {
            placedModObject = placed;
            feedback.Report(DuplicatePlace, DuplicateState.Placed, StatusTone.Plain);
        }
        if (!Placing)
            ui.Presentation?.RequestRefresh();
    }

    internal void InspectPlaced()
    {
        var placed = placedModObject;
        placedModObject = null;
        if (placed == null || inventory() is not { } current)
            return;
        var entry = current.Entries.FirstOrDefault(e =>
            TargetIdentity.SameObject(e.Identity, placed)
            && (placed.Structure == null || e.Identity.Structure == placed.Structure)
        );
        if (entry == null && placed.Structure == CrossingObjectScene.Structure)
            outliner.CrossingNodeKey = OutlinerGrouping.CrossingNodeKey(placed.Scene, placed.Path, null);
        if (entry != null)
            session.InspectOn(entry, TabWithoutFirstClickEdits);
        feedback.Report(DuplicatePlace, DuplicateState.Placed, StatusTone.Plain);
    }

    static float UiScale()
    {
        try
        {
            return Game.Settings.CanvasSettingsApplicator.EffectiveCanvasScale;
        }
        catch (Exception)
        {
            return 1f;
        }
    }

    internal void DrawPlacingMark(OverlayCanvas canvas)
    {
        if (!Placing || ui.Presentation == null || !ui.Presentation.IsOpen)
            return;
        var mouse = Input.mousePosition;
        var pointer = new Vector2(mouse.x, Screen.height - mouse.y);
        if (ui.Presentation.PanelBounds.Contains(pointer))
            return;
        var layer = canvas.Layer(OverlayLayerId.PlacingMark);
        layer.Show();
        if (placingMark?.On(canvas) != true)
            placingMark = new PlacingMark(canvas, layer.Root);
        if (
            duplicate.Source is { } placing
            && StationMapIconRules.ShowsMapIcon(placing)
            && duplicate.Ghost is double[] ghost
            && placing.Handle is GameObject icon
            && icon != null
        )
            placingMark.Ghost.Show(
                icon,
                NativeInventory.ScenePosition(
                    new Vector3((float)ghost[0], (float)ghost[1], (float)ghost[2]),
                    NativeInventory.MovesWithOrigin(icon.transform)
                )
            );
        else
            placingMark.Ghost.Hide();
        var text = DuplicateState.PointerInstruction;
        var mark = DuplicateState.PointerMark(
            new double[] { pointer.x, pointer.y },
            UiScale(),
            size => placingMark.Measure(text, size),
            Screen.width,
            Screen.height
        );
        placingMark.Set(pointer, mark, text);
    }
}
