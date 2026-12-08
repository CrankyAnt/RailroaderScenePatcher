// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Families;
using RailroaderScenePatcher.Session;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    // Whether the inspected object is enabled, and the actions that enable it, disable it or clear the mod's setting.
    internal sealed class ObjectActivity {
        const string ClearTip = "Clear this mod's activity setting to restore the object's activity without it.";

        readonly InspectedObject inspected;
        readonly EditQueue edits;
        readonly InspectedEdits inspectedEdits;
        readonly ModChangeState modChanges;

        internal ObjectActivity(InspectedObject inspected, EditQueue edits, InspectedEdits inspectedEdits, ModChangeState modChanges) {
            this.inspected = inspected;
            this.edits = edits;
            this.inspectedEdits = inspectedEdits;
            this.modChanges = modChanges;
        }

        // The object's own switch, apart from its parents: a member of a track group takes it from the game's progression.
        internal static bool Own(SceneObservation observation) {
            var target = observation?.Handle as GameObject;
            if (target == null) return false;
            var family = observation.Family;
            var reportsOwnState = SceneObjectRules.InFamilies(family) || family == ExistingEquipmentScene.MastFamily;
            return reportsOwnState ? observation.Enabled : WorldActivity.ProgressionEnabled(target) ?? target.activeSelf;
        }

        internal bool FollowsGroup => SupportedEdits.FollowsGroup(inspected.Row);

        internal string HoldWarning => inspected.Row?.Handle is GameObject held ? WorldActivity.HoldWarning(held, FollowsGroup) : null;

        internal string EnabledText() {
            var selected = inspected.Row;
            var enabled = Own(selected);
            var switchedOff = selected.Handle is GameObject shown && WorldActivity.OffThroughProgression(shown);
            if (!enabled) return "No";
            if (switchedOff) return CommandBand.SwitchedOffByGame;
            return selected.Active ? "Yes" : "Yes (a parent is inactive)";
        }

        internal UiAct ToggleAct(string block) {
            var selected = inspected.Row;
            var identity = selected?.Identity;
            var enabled = Own(selected);
            var unavailable = selected == null ? null : inspectedEdits.Unavailable(SupportedEdits.Activity);
            var label = enabled ? "Disable" : "Enable";
            var other = enabled ? "Enable" : "Disable";
            var tip = enabled ? "Disable this object." : "Enable this object.";
            return ScenePatcherUi.Slot(label, tip, unavailable ?? block, () => SetEnabled(identity, !enabled), other: other);
        }

        internal UiAct ClearAct(string block) {
            var identity = inspected.Row?.Identity;
            var reason = block ?? NoClearReason(identity) ?? CommandBand.ClearActivityReason(HasValue(identity));
            return ScenePatcherUi.Slot(CommandBand.ClearActivity, ClearTip, reason, () => Clear(identity));
        }

        void SetEnabled(TargetIdentity identity, bool enable) {
            edits.Edit(
                FeedbackPlace.Activity,
                enable ? "Enable" : "Disable",
                (session, inspection) => session.Placements.Edit(identity, null, enable, inspection, null));
        }

        void Clear(TargetIdentity identity) {
            edits.Edit(
                FeedbackPlace.Activity,
                "Clearing the activity's mod value",
                (session, inspection) => session.Settings.ClearActivity(identity, inspection));
        }

        // A construction controller and a crossing take their activity from the game, so the mod's value can't be cleared.
        static string NoClearReason(TargetIdentity identity) {
            if (identity?.Structure == ConstructionSceneryScene.Structure) return CommandBand.ControllerNoClearActivity;
            return CommandBand.EditsCoverage(identity) ? CommandBand.CrossingNoClearActivity : null;
        }

        bool HasValue(TargetIdentity identity) => modChanges.Holds(identity, session => session.HasActivityValue(identity));
    }
}
