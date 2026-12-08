// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using RailroaderScenePatcher.UI.Panels;

namespace RailroaderScenePatcher.UI.Window {
    // The footer actions on the inspected object's modification: remove it, recheck it against the scene patch file,
    // and open the guide for an edit that failed.
    internal sealed class ModificationActs {
        const string CoverageRemoveTip = "Remove this mod's modification. Each circuit returns to the coverage it would have " +
            "without this modification. This mod's detection additions are deleted.";
        const string RemoveTip = "Remove this mod's modification. The object returns to its underlying state.";
        const string RecheckTip = "Compare the object with the scene patch file after a failed edit. " +
            "Apply the file's settings wherever they differ.";

        readonly PatcherBehaviour host;
        readonly ModChangeState modChanges;

        internal ModificationActs(PatcherBehaviour host, ModChangeState modChanges) {
            this.host = host;
            this.modChanges = modChanges;
        }

        internal UiAct RemoveAct() {
            var inspected = host.Inspected.Row;
            var identity = inspected?.Identity;
            // The part left in a dissolved group owns the group's modification too, so removal takes both.
            var targets = GroupChanges.ChangeTargets(host.Scan.Inventory?.Entries, inspected);
            var unchanged = modChanges.IsChanged(inspected) ? null : "This mod does not change this object.";
            var block = Block() ?? unchanged ?? host.Blocks.SeveralModifications;
            var tip = RemoveTipFor(inspected);
            if (targets.Count > 1) {
                return ScenePatcherUi.Slot(CommandBand.RemoveModification, tip, block, () => RemoveWithGroup(inspected, targets));
            }
            return ScenePatcherUi.Slot(CommandBand.RemoveModification, tip, block, () => Remove(inspected, identity));
        }

        internal UiAct RecheckAct() {
            var identity = host.Inspected.Row?.Identity;
            var needsReload = host.Editor.Attachment?.Session?.CleanupNeedsReload(identity) == true;
            var block = needsReload ? $"{ModObjects.UnfinishedRemoval} {WindowGuidance.ReloadMapEditor}" : Block();
            return ScenePatcherUi.Slot("Recheck", RecheckTip, block, () => Recheck(identity));
        }

        internal UiAct GuideAct() {
            var block = host.Feedback.Recovery == null ? "No failed action to show here." : null;
            return ScenePatcherUi.Slot("Guide", "Open the guide for the failed action.", block, OpenGuide, "Guide for the failed action");
        }

        // Why the inspected object's modification can't be changed now; null when it can.
        string Block() {
            if (host.FilePanel.Locked) return host.FilePanel.LockReason;
            if (host.Inspected.Row == null) return "Inspect an object first.";
            return host.Inspected.IsStarter ? host.Blocks.StarterBlock() : host.Blocks.ObjectEditBlock();
        }

        string RemoveTipFor(SceneObservation inspected) {
            var identity = inspected?.Identity;
            var modObject = modChanges.Holds(identity, session => session.ModObjectEdits.IsModObject(identity));
            if (modObject) return DuplicateState.RemoveTip;
            var coverage = inspected != null && inspected.Identity.Structure == CrossingCoverageScene.Structure;
            return coverage ? CoverageRemoveTip : RemoveTip;
        }

        void Remove(SceneObservation inspected, TargetIdentity identity) {
            host.CrossingConnections.ConfirmDiscard(() => host.EmptyFileCleanup.RemoveWithCleanup(
                identity,
                FeedbackPlace.Modification,
                () => ReferenceEquals(inspected, host.Inspected.Row),
                (choice, validateReview) => RunRemoval(
                    validateReview,
                    (session, inspection) => EmptyFileCleanupPanel.RemoveModification(session, identity, inspection, choice))));
        }

        void RemoveWithGroup(SceneObservation inspected, IReadOnlyList<TargetIdentity> targets) {
            var session = host.Editor.Attachment?.Session;
            var own = false;
            var group = false;
            try {
                own = session != null && session.IsChanged(targets[0]);
                group = session != null && session.IsChanged(targets[1]);
            } catch { }
            var result = GroupChanges.RemovalResult(own, group, targets[1]);
            host.CrossingConnections.ConfirmDiscard(() => host.EmptyFileCleanup.RemoveWithCleanup(
                targets,
                FeedbackPlace.Modification,
                () => ReferenceEquals(inspected, host.Inspected.Row),
                (choice, validateReview) => RunRemoval(
                    validateReview,
                    (current, inspection) => current.Cleanup.RemoveTogether(targets, inspection, choice),
                    result)));
        }

        // One edit: the review of the file that would end up empty is checked again just before the removal,
        // and a removal that went through closes the circuit form.
        void RunRemoval(Action validateReview, Func<PatchEditingSession, InspectedTarget, Outcome> remove, string result = null) {
            host.Edits.Edit(FeedbackPlace.Modification, "Removal", (session, inspection) => {
                validateReview?.Invoke();
                var removed = remove(session, inspection);
                if (removed?.Applied == true) host.CrossingConnections.CloseForm();
                return removed;
            }, result: result);
        }

        void Recheck(TargetIdentity identity) {
            host.InventoryRefresh.Inspect();
            host.Edits.Edit(
                FeedbackPlace.Modification,
                "Recheck",
                (session, inspection) => session.Commits.Recheck(identity, inspection),
                guarded: false);
        }

        void OpenGuide() {
            if (host.Feedback.Recovery != null) GuideLinks.Open(GuideLinks.FailedAction);
        }
    }
}
