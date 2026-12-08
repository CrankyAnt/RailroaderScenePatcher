// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Families.Crossings;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Panels;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // The edits the inspected object supports right now: the rules of its family, narrowed by what the loaded scene
    // and the game build allow at this moment.
    internal sealed class InspectedEdits {
        // A resolve walks the loaded objects at the path, so the shared-path check runs about twice a second.
        const int SharedCheckFrames = 30;

        readonly InspectedObject inspected;
        readonly EditorLink editor;
        readonly ReplacementMarkerIdPanel markerIds;
        readonly WorldRuntime world;
        readonly CrossingBellRow bell;
        object sharedCheckedFor;
        int sharedCheckedFrame = -100;
        Refusal sharedRefusal;

        internal InspectedEdits(
            InspectedObject inspected, EditorLink editor, ReplacementMarkerIdPanel markerIds, WorldRuntime world, CrossingBellRow bell) {
            this.inspected = inspected;
            this.editor = editor;
            this.markerIds = markerIds;
            this.world = world;
            this.bell = bell;
        }

        // Why the edit can't be made now; null when it can.
        internal string Unavailable(string edit) => SupportedEdits.ReasonOf(Read(), edit);

        // Why the binding can't be edited now; never null for an object the patcher can't bind.
        internal string BindingUnavailable() => Unavailable(SupportedEdits.Binding) ?? CommandBand.NoTrackBinding;

        internal IReadOnlyList<SupportedEdits.Edit> Read() {
            var selected = inspected.Row;
            if (selected == null) return Array.Empty<SupportedEdits.Edit>();
            var target = selected.Handle as GameObject;
            var editable = inspected.Editable;
            var live = new SupportedEdits.Live {
                Present = selected.Handle is GameObject,
                Enabled = ObjectActivity.Own(selected),
                HoldsConstructionSegments = inspected.HoldsConstructionSegments,
                StartersError = NativeSceneObjects.StartersError,
            };
            live.DuplicateReason = DuplicatePanel.RuleRefusal(selected);
            if (editable && target != null) {
                live.SharedTarget = SharedTarget(selected);
                live.ActivitySwitched = ActivitySwitched(selected, target);
                live.DisableProblem = GroupRefusals.ForDisabling(target);
            }
            if (target != null) live.WholeMoveReason = WholeMoveReason(selected.Identity);
            if (CommandBand.EditsCoverage(selected.Identity) && editor.Attachment != null) {
                bell.Read(selected.Identity, out var bellProblem);
                live.BellSoundReason = bellProblem;
            }
            if (markerIds.SupportsReplacementId) live.MarkerIdReason = MarkerIdReason(selected);
            return SupportedEdits.Of(selected, live);
        }

        // Set when the inspected identity matches more than one loaded object, so that no edit can single it out.
        Refusal SharedTarget(SceneObservation selected) {
            var checkedRecently = ReferenceEquals(sharedCheckedFor, selected) && Time.frameCount < sharedCheckedFrame + SharedCheckFrames;
            if (checkedRecently) return sharedRefusal;
            sharedCheckedFor = selected;
            sharedCheckedFrame = Time.frameCount;
            try {
                var count = world.Capabilities?.Matching(selected.Identity).Count ?? 1;
                sharedRefusal = count > 1 ? SharedPathRefusal(selected.Identity, count) : null;
            } catch {
                sharedRefusal = null;
            }
            return sharedRefusal;
        }

        static Refusal SharedPathRefusal(TargetIdentity identity, int count) {
            var reason = TargetResolution.InspectedShared(identity, count).TrimEnd('.');
            return new Refusal(RefusalCode.SharedPath, reason);
        }

        Refusal ActivitySwitched(SceneObservation selected, GameObject target) {
            var inGroup = selected.GroupPath != null || selected.FamilyId.IsSceneObjectGroup();
            if (inGroup) return GroupRefusals.ForActivity(target);
            return inspected.IsEquipment ? CrossingDeviceWorld.ActivityProblemRefusal(target) : null;
        }

        // A crossing moves as a whole only where the game build supports it.
        Refusal WholeMoveReason(TargetIdentity identity) {
            bool supported;
            if (CommandBand.EditsCoverage(identity)) supported = world.CrossingCoverageScene?.MovesSetup == true;
            else if (identity.Structure == CrossingObjectScene.Structure) supported = world.CrossingObjectScene?.MovesCrossing == true;
            else return null;
            return supported ? null : new Refusal(RefusalCode.GameBuild);
        }

        Refusal MarkerIdReason(SceneObservation selected) {
            var reading = markerIds.ReadSharers();
            var hasValue = markerIds.HasMarkerIdValue(selected.Identity);
            return CommandBand.MarkerIdUnavailableRefusal(true, reading.Underlying, reading.Sharers.Count, hasValue);
        }
    }
}
