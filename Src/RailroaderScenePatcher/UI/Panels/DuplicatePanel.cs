// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Window;
using RailroaderScenePatcher.World.Overlay;
using RailroaderScenePatcher.World;
using TMPro;
using UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Panels {
    internal sealed class DuplicatePanel {
        const string DuplicatePlace = "Duplicate";

        sealed class PlacingPointer : IPlacingPointer {
            internal Vector2? At, Click;
            public double[] Pointer => At is Vector2 point ? new double[] { point.x, point.y } : null;
            public double[] WorldClick => Click is Vector2 point ? new double[] { point.x, point.y } : null;
            public double[] MapPoint(double[] click) {
                var camera = Camera.main;
                var terrain = LayerMask.NameToLayer("Terrain");
                if (camera == null || terrain < 0) return null;
                var ray = camera.ScreenPointToRay(new Vector3((float)click[0], Screen.height - (float)click[1], 0));
                if (!Physics.Raycast(ray, out var hit, 20000f, 1 << terrain)) return null;
                var map = NativeInventory.MapPosition(hit.point, true);
                return new double[] { map.x, map.y, map.z };
            }
        }

        readonly PatcherBehaviour host;
        readonly ScenePatcherUi ui;
        readonly DuplicateState duplicate = new DuplicateState();
        readonly PlacingPointer placingPointer = new PlacingPointer();
        readonly PlacingGhost placingGhost = new PlacingGhost();
        PlacingMark placingMark;
        TargetIdentity placedModObject;
        SpatialCandidate crossingNodeFrame;
        OutlinerGrouping.GroupNode crossingNodeFramed;

        internal DuplicatePanel(PatcherBehaviour host, ScenePatcherUi ui) {
            this.host = host;
            this.ui = ui;
        }

        internal bool Open => duplicate.Open;
        internal bool Placing => duplicate.Step == DuplicateStep.Placing;
        internal bool ReleasePlacing() => duplicate.Release();

        internal void Detach() {
            duplicate.End();
            placingGhost.Clear();
            placedModObject = null;
        }

        static IEnumerable<string> FamiliesBelow(SceneObservation entry) {
            if (!(entry?.Handle is GameObject go) || go == null) return null;
            return go.GetComponentsInChildren<Component>(true)
                .Where(c => c != null && !(c is Transform))
                .Select(NativeSceneObjects.FamilyOf)
                .Where(family => family != null)
                .Distinct()
                .ToArray();
        }

        string Reason() {
            var subject = host.Inspected.Row ?? CrossingNodeSource();
            if (subject == null) return "Inspect an object first.";
            return DuplicateState.Inactive(Rule(subject), host.Editor.Attachment?.Session.Blocked, host.Blocks.EditingBlock(),
                InspectedObject.Alive(subject), host.Requests.Pending);
        }

        internal static Refusal RuleRefusal(SceneObservation subject) {
            try { return DuplicateState.ReasonRefusal(subject, FamiliesBelow(subject)); }
            catch (Exception e) { return new Refusal(RefusalCode.State, Unreadable(e)); }
        }

        static string Rule(SceneObservation subject) {
            try { return DuplicateState.Reason(subject, FamiliesBelow(subject)); }
            catch (Exception e) { return Unreadable(e); }
        }

        static string Unreadable(Exception e) =>
            $"The object couldn't be read: {PatcherLog.Reason(e, useBaseException: true).TrimEnd('.')}.";

        SceneObservation CrossingNodeSource() {
            var node = host.Inspected.Row == null ? host.Outliner.CrossingNode : null;
            var member = node?.Member?.Handle as GameObject;
            if (node?.Identity == null || member == null || member.transform.parent == null) return null;
            var crossing = member.transform.parent.gameObject;
            var at = NativeInventory.MapPosition(crossing.transform);
            var turn = crossing.transform.rotation;
            return new SceneObservation(
                crossing, node.Identity, CrossingObjectScene.Family, crossing.activeInHierarchy,
                new double[] { at.x, at.y, at.z }, new double[] { turn.x, turn.y, turn.z, turn.w },
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), null,
                new SceneObservationDetails { DisplayName = node.Label });
        }

        internal SpatialCandidate CrossingNodeFrame() {
            var node = host.Inspected.Row == null ? host.Outliner.CrossingNode : null;
            if (node == null) return null;
            var framed = ReferenceEquals(node, crossingNodeFramed) && crossingNodeFrame?.Choice.Handle is GameObject held && held != null;
            if (framed) return crossingNodeFrame;
            crossingNodeFramed = node;
            crossingNodeFrame = null;
            var crossing = CrossingNodeSource();
            if (crossing == null || node.Point == null || node.Point.Length != 3) return null;
            GameObject[] Handles(Func<SceneObservation, bool> which) => node.Members
                .Where(which)
                .Select(m => m.Handle as GameObject)
                .Where(go => go != null)
                .ToArray();
            var observed = SpatialSelectionScene.Observe(crossing);
            var point = new Vector3((float)node.Point[0], (float)node.Point[1], (float)node.Point[2]);
            crossingNodeFrame = new SpatialCandidate(observed.Choice, new[] { point }, observed.Details, crossing,
                parts: Handles(m => true), uncutParts: Handles(m => m.Family == SceneFamilies.CrossingPad));
            return crossingNodeFrame;
        }

        internal string CrossingNodeLabel() =>
            host.Inspected.Row == null && host.Outliner.CrossingNode?.Identity != null ? host.Outliner.CrossingNode.Label : null;

        string CrossingNodeReference(TargetIdentity identity) =>
            ReferenceReadout.Target(identity, ReferenceReadout.Current(ReferenceStatus.Observed, host.Scan.Inventory?.IsStale == true));

        internal RectTransform EmptyHeading(UIPanelBuilder builder) {
            var label = CrossingNodeLabel();
            var identity = host.Outliner.CrossingNode?.Identity;
            var reference = identity == null ? null : CrossingNodeReference(identity);
            var heading = ScenePatcherUi.Literal(DuplicateState.EmptyHeading(label));
            return ui.Heading(builder, heading, "Object", DuplicateState.EmptyHeadingTooltip(label, reference));
        }

        internal void DrawCrossingNode(UIPanelBuilder builder) {
            var identity = host.Outliner.CrossingNode?.Identity;
            var key = host.Outliner.CrossingNodeKey;
            if (identity == null) return;
            ui.Field(builder, DuplicateState.CrossingField, ScenePatcherUi.Breakable(CrossingNodeReference(identity)));
            var made = false;
            try { made = host.Editor.Attachment != null && host.Editor.Attachment.Session.ModObjectEdits.IsModObject(identity); } catch { }
            var removeBlock = !made ? DuplicateState.NotThisMods : host.EmptyFileCleanup.CleanupCommandBlock();
            var remove = ScenePatcherUi.Slot(CommandBand.RemoveModification, DuplicateState.RemoveTip, removeBlock,
                () => host.EmptyFileCleanup.RemoveWithCleanup(identity, DuplicatePlace, () => key == host.Outliner.CrossingNodeKey,
                    (choice, _) => RemoveCrossing(identity, choice)));
            ui.ActionRow(builder, new[] { DuplicateAct(), remove }, null);
        }

        void RemoveCrossing(TargetIdentity identity, EmptyFileChoice? choice) {
            string refused = null;
            try {
                var outcome = EmptyFileCleanupPanel.RemoveModification(host.Editor.Attachment.Session, identity, null, choice);
                if (outcome == null || !outcome.Applied) refused = outcome?.Error ?? "The crossing could not be removed.";
            } catch (Exception e) { refused = PatcherLog.Reason(e); }
            if (refused != null) host.Feedback.Report(DuplicatePlace, $"Couldn't remove the crossing. {refused.TrimEnd('.')}.");
            else {
                host.Outliner.ClearCrossingNode();
                host.Feedback.Report(DuplicatePlace, DuplicateState.Removed);
                host.EditRefresh.ModObjectsChanged();
            }
            host.Window.Presentation?.RequestRefresh();
        }

        internal UiAct DuplicateAct() => ScenePatcherUi.Slot(DuplicateState.Label, DuplicateState.Tip, Reason(), Begin);

        void Begin() {
            var subject = host.Inspected.Row ?? CrossingNodeSource();
            if (subject == null || Open || Reason() != null) return;
            host.PlacementGizmo.Cancel();
            host.Snapping.Clear();
            host.CrossingConnections.CloseForm();
            host.WorldEdit.End();
            duplicate.Begin(subject);
            host.Window.Presentation?.RequestRefresh();
        }

        void Cancel() {
            duplicate.Cancel();
            host.Window.Presentation?.RequestRefresh();
        }

        internal bool AskBeforeOutlinerSelection(object target, string name, Action select) {
            if (!duplicate.AskBeforeSelecting(target)) return false;
            host.Window.Presentation?.RequestRefresh();
            var source = duplicate.Source;
            var answered = false;
            void Choose(bool cancel, Action dismiss) {
                if (answered) return;
                answered = true;
                dismiss();
                if (!ReferenceEquals(duplicate.Selecting, target)) return;
                if (!cancel) {
                    duplicate.KeepDuplicate();
                    host.Window.Presentation?.RequestRefresh();
                    return;
                }
                duplicate.CancelForSelection();
                host.Window.Presentation?.RequestRefresh();
                select();
            }
            try {
                ConfirmDialog.Show(
                    DuplicateState.SelectTitle,
                    DuplicateState.SelectQuestion(source, name),
                    600,
                    (buttons, dismiss) => {
                        buttons.AddButtonMedium(DuplicateState.KeepChoice, () => Choose(false, dismiss));
                        buttons.AddButtonMedium(DuplicateState.CancelChoice, () => Choose(true, dismiss));
                    },
                    onCancel: dismiss => Choose(false, dismiss));
            } catch (Exception e) {
                duplicate.KeepDuplicate();
                var reason = PatcherLog.Reason(e, useBaseException: true).TrimEnd('.');
                host.Feedback.Report(DuplicatePlace,
                    $"Couldn't open the confirmation to cancel Duplicate. {reason}. Click Cancel to discard the unplaced mod object.");
            }
            return true;
        }

        internal void End() {
            if (!Open) return;
            duplicate.End();
            host.Window.Presentation?.RequestRefresh();
        }

        void DrawContents(UIPanelBuilder builder, SceneObservation source) {
            ui.FieldLabel(builder, "Source");
            var name = source.Family == CrossingObjectScene.Family ? source.DisplayName : OutlinerNames.RowName(source);
            Notice(builder, ScenePatcherUi.Breakable(name));
            var crossing = DuplicateState.IsCrossingSource(source);
            foreach (var notice in DuplicateState.ContentsNotices(source)) Notice(builder, notice);
            if (!(source.Handle is GameObject root) || root == null || host.Scan.Inventory == null) return;
            var excluded = crossing ? ModObjectPreparation.NotHeld(root) : new List<GameObject>();
            var parts = host.Scan.Inventory.Entries.Where(entry => entry.Handle is GameObject part
                && part != null && part != root && part.transform.IsChildOf(root.transform)
                && (!crossing || entry.Family != SceneFamilies.TrackSpan)
                && !excluded.Any(left => left != null && part.transform.IsChildOf(left.transform))).ToArray();
            if (parts.Length == 0) return;
            ui.FieldLabel(builder, "Parts included");
            var labels = crossing ? CrossingMembers.PartLabels(parts) : parts.Select(OutlinerNames.RowName);
            foreach (var label in labels) Notice(builder, ScenePatcherUi.Breakable(label));
        }

        static void Notice(UIPanelBuilder builder, string text) => builder.AddLabel(text, label => {
            label.richText = false;
            label.textWrappingMode = TextWrappingModes.Normal;
        });

        internal void Draw(UIPanelBuilder builder) {
            var source = duplicate.Source;
            var family = CommandBand.ShownFamily(source, ObjectGroups.StandsAlone(host.Scan.Inventory?.Entries, source));
            var reference = ReferenceReadout.Target(source.Identity, ReferenceStatus.Observed);
            var title = ScenePatcherUi.Literal(DuplicateState.Title(source));
            ui.Heading(builder, title, DuplicatePlace, reference).Height(ScenePatcherUi.RowHeight);
            ui.Line(builder, $"{ScenePatcherUi.Literal(family)}   {DuplicateState.NotPlaced}", "State", null, ScenePatcherUi.RowHeight);
            ui.Heading(builder, "Object", null, null).Height(30);
            ui.ScrollBody(builder, ScenePatcherUi.TabBodyMinimumHeight, content => {
                if (duplicate.Instruction != null) ui.PlainLabel(content, duplicate.Instruction);
                if (duplicate.Message != null) ui.PlainLabel(content, duplicate.Message);
                for (var i = 0; i < duplicate.MastChoices.Count; i++) {
                    var controller = duplicate.MastChoices[i];
                    var label = CommandBand.ChoiceLabel(ModObjects.NameOf(controller.Path),
                        duplicate.MastChoices.Select(choice => ModObjects.NameOf(choice.Path)));
                    var controllerReference = ReferenceReadout.Target(controller, ReferenceStatus.Observed);
                    if (ReferenceEquals(controller, duplicate.SelectedMastController)) {
                        ui.Field(content, "Crossing controller", ScenePatcherUi.Breakable(controllerReference));
                        continue;
                    }
                    var tag = CommandBand.ChoiceTag("Choose", i + 1, duplicate.MastChoices.Count);
                    ui.Button(content, $"{tag}: {ScenePatcherUi.Literal(label)}", () => {
                        duplicate.SelectMastController(controller);
                        host.Window.Presentation?.RequestRefresh();
                    }).Tooltip("Crossing controller", controllerReference);
                }
                DrawContents(content, source);
                ui.Field(content, "Family", family);
                ui.Field(content, "Position", DuplicateState.NotPlaced);
            });
            var cancel = ScenePatcherUi.Slot(DuplicateState.CancelLabel, DuplicateState.CancelTip, null, Cancel, "Cancel Duplicate");
            ui.ActionRow(builder, new[] { PlaceAct(), cancel }, null);
        }

        // Release while the copy follows the pointer; else place it, at a chosen mast controller when the source is a mast.
        UiAct PlaceAct() {
            if (Placing) return ScenePatcherUi.Slot(DuplicateState.ReleaseLabel, DuplicateState.ReleaseTip, null, () => {
                duplicate.Release();
                host.Window.Presentation?.RequestRefresh();
            });
            if (duplicate.MastChoices.Count > 0) {
                var block = duplicate.CanConfirmMast ? null : ModObjects.ChooseMastController;
                return ScenePatcherUi.Slot(DuplicateState.PlaceLabel, "Place the mast at the point you chose.", block,
                    () => Run(() => duplicate.ConfirmMast(Place)));
            }
            return ScenePatcherUi.Slot(DuplicateState.PlaceLabel, DuplicateState.PlaceTip, null, () => {
                duplicate.Place();
                host.Window.Presentation?.RequestRefresh();
            });
        }

        internal void Tick(bool open) {
            if (!Open) {
                placingGhost.Clear();
                return;
            }
            var source = duplicate.Source?.Handle as GameObject;
            var ends = !open || host.Editor.Attachment == null || host.FilePanel.Locked || host.Window.Presentation.Rail.Compact;
            if (ends || source == null) {
                End();
                placingGhost.Clear();
                return;
            }
            if (!Placing || host.Requests.Busy) {
                placingGhost.Hide();
                return;
            }
            var pointer = ScreenPointer();
            placingPointer.At = host.Window.Presentation.PanelBounds.Contains(pointer) ? (Vector2?)null : pointer;
            placingPointer.Click = host.Input.Blocker?.WorldClick;
            var message = duplicate.Message;
            Run(() => duplicate.Tick(placingPointer, (from, placement) => Place(from, placement, null),
                host.Editor.Attachment.Session.ModObjectEdits.MastControllersAt));
            if (Placing && duplicate.Ghost != null && !StationMapIconRules.ShowsMapIcon(duplicate.Source)) {
                var turn = duplicate.Source.Rotation;
                var rotation = new Quaternion((float)turn[0], (float)turn[1], (float)turn[2], (float)turn[3]);
                try { placingGhost.Show(source, duplicate.Ghost, rotation); }
                catch (Exception e) {
                    placingGhost.Clear();
                    PatcherLog.Debug($"The placement preview is unavailable: {PatcherLog.Reason(e, useBaseException: true)}");
                }
            }
            else placingGhost.Hide();
            if (!Placing || duplicate.Message != message) host.Window.Presentation?.RequestRefresh();
        }

        Outcome Place(SceneObservation from, Placement placement, TargetIdentity controller) {
            var outcome = host.Terrain.TrackEdit(() => host.Editor.Attachment.Session.ModObjectEdits.Place(
                from.Identity, placement, null, DuplicateState.GroupOf(from), host.MarkerIds.Random.Next, controller));
            if (outcome != null && !outcome.Applied) {
                var copied = ReferenceReadout.Target(from.Identity, ReferenceStatus.Observed);
                PatcherLog.Debug($"Duplicate couldn't place a copy of {copied}: {outcome.Error}");
            }
            return outcome;
        }

        void Run(Func<TargetIdentity> place) {
            TargetIdentity placed = null;
            try { placed = place(); }
            catch (Exception e) {
                duplicate.End();
                host.Feedback.Report(DuplicatePlace, $"The object couldn't be placed: {PatcherLog.Reason(e).TrimEnd('.')}.");
            }
            if (placed != null) {
                placedModObject = placed;
                host.Feedback.Report(DuplicatePlace, DuplicateState.Placed);
                host.EditRefresh.ModObjectsChanged();
            }
            if (!Placing) host.Window.Presentation?.RequestRefresh();
        }

        internal void InspectPlaced() {
            var placed = placedModObject;
            placedModObject = null;
            if (placed == null || host.Scan.Inventory == null) return;
            var entry = host.Scan.Inventory.Entries.FirstOrDefault(e => TargetIdentity.SameObject(e.Identity, placed)
                && (placed.Structure == null || e.Identity.Structure == placed.Structure));
            if (entry == null && placed.Structure == CrossingObjectScene.Structure)
                host.Outliner.CrossingNodeKey = CrossingGrouping.NodeKey(placed.Scene, placed.Path, null);
            if (entry != null) {
                host.Snapping.Clear();
                host.Inspected.Row = entry;
                // The Placement tab, not the Object tab: the Object tab's first action, Disable, would sit where Release just was,
                // so a click meant for Release would disable the new object. No Placement action changes anything on its first click.
                host.Inspector.ActiveTab = ScenePatcherUi.PlacementTab;
                host.Feedback.Inspecting(entry.Handle);
                host.Feedback.View(host.Inspector.FeedbackView());
            }
            // The refresh after placing cleared the messages, and so would inspecting the new object: report the placing
            // again as the confirmation.
            host.Feedback.Report(DuplicatePlace, DuplicateState.Placed);
        }

        static float UiScale() {
            try {
                return Game.Settings.CanvasSettingsApplicator.EffectiveCanvasScale;
            } catch (Exception) {
                return 1f;
            }
        }

        // The mouse position with its origin at the top left of the screen, as the window and the overlay measure.
        static Vector2 ScreenPointer() {
            var mouse = Input.mousePosition;
            return new Vector2(mouse.x, Screen.height - mouse.y);
        }

        // Puts the pointer mark on the canvas's PlacingMark layer for this frame; a frame without it leaves the layer hidden.
        internal void DrawPlacingMark(OverlayCanvas canvas) {
            if (!Placing || host.Window.Presentation == null || !host.Window.Presentation.IsOpen) return;
            var pointer = ScreenPointer();
            if (host.Window.Presentation.PanelBounds.Contains(pointer)) return;
            var layer = canvas.Layer(OverlayLayerId.PlacingMark);
            layer.Show();
            if (placingMark?.On(canvas) != true) placingMark = new PlacingMark(canvas, layer.Root);
            if (StationMapIconRules.ShowsMapIcon(duplicate.Source) && duplicate.Ghost is double[] ghost
                && duplicate.Source.Handle is GameObject icon && icon != null) {
                var mapPoint = new Vector3((float)ghost[0], (float)ghost[1], (float)ghost[2]);
                placingMark.Ghost.Show(icon, NativeInventory.ScenePosition(mapPoint, NativeInventory.MovesWithOrigin(icon.transform)));
            }
            else placingMark.Ghost.Hide();
            var text = DuplicateState.PointerInstruction;
            var mark = DuplicateState.PointerMark(new double[] { pointer.x, pointer.y }, UiScale(), size => placingMark.Measure(text, size),
                Screen.width, Screen.height);
            placingMark.Set(pointer, mark, text);
        }
    }
}
