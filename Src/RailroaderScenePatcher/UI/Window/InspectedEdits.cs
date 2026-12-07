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

        readonly PatcherBehaviour host;
        readonly InspectorLayout inspector;
        object sharedCheckedFor;
        int sharedCheckedFrame = -100;
        Refusal sharedRefusal;

        internal InspectedEdits(PatcherBehaviour host, InspectorLayout inspector) {
            this.host = host;
            this.inspector = inspector;
        }

        // Why the edit can't be made now; null when it can.
        internal string Unavailable(string edit) => SupportedEdits.ReasonOf(Read(), edit);

        internal IReadOnlyList<SupportedEdits.Edit> Read() {
            var selected = host.Selected;
            if (selected == null) return Array.Empty<SupportedEdits.Edit>();
            var target = selected.Handle as GameObject;
            var editable = host.Kind.Editable;
            var live = new SupportedEdits.Live {
                Present = selected.Handle is GameObject,
                Enabled = ObjectActivity.Own(selected),
                HoldsConstructionSegments = host.Kind.HoldsConstructionSegments,
                StartersError = NativeSceneObjects.StartersError,
            };
            live.DuplicateReason = DuplicatePanel.RuleRefusal(selected);
            if (editable && target != null) {
                live.SharedTarget = SharedTarget(selected);
                live.ActivitySwitched = ActivitySwitched(selected, target);
                live.DisableProblem = GroupRefusals.ForDisabling(target);
            }
            if (target != null) live.WholeMoveReason = WholeMoveReason(selected.Identity);
            if (CommandBand.EditsCoverage(selected.Identity) && host.Editor.Attachment != null) {
                inspector.Bell.Read(selected.Identity, out var bellProblem);
                live.BellSoundReason = bellProblem;
            }
            if (host.MarkerIds.SupportsReplacementId) live.MarkerIdReason = MarkerIdReason(selected);
            return SupportedEdits.Of(selected, live);
        }

        // Set when the inspected identity matches more than one loaded object, so that no edit can single it out.
        Refusal SharedTarget(SceneObservation selected) {
            var checkedRecently = ReferenceEquals(sharedCheckedFor, selected) && Time.frameCount < sharedCheckedFrame + SharedCheckFrames;
            if (checkedRecently) return sharedRefusal;
            sharedCheckedFor = selected;
            sharedCheckedFrame = Time.frameCount;
            try {
                var count = host.World.Capabilities?.Matching(selected.Identity).Count ?? 1;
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
            return host.Kind.IsEquipment ? CrossingDeviceWorld.ActivityProblemRefusal(target) : null;
        }

        // A crossing moves as a whole only where the game build supports it.
        Refusal WholeMoveReason(TargetIdentity identity) {
            bool supported;
            if (CommandBand.EditsCoverage(identity)) supported = host.World.CrossingCoverageScene?.MovesSetup == true;
            else if (identity.Structure == CrossingObjectScene.Structure) supported = host.World.CrossingObjectScene?.MovesCrossing == true;
            else return null;
            return supported ? null : new Refusal(RefusalCode.GameBuild);
        }

        Refusal MarkerIdReason(SceneObservation selected) {
            var reading = host.MarkerIds.ReadSharers();
            var hasValue = host.MarkerIds.HasMarkerIdValue(selected.Identity);
            return CommandBand.MarkerIdUnavailableRefusal(selected.Family, true, reading.Underlying, reading.Sharers.Count, hasValue);
        }
    }
}
