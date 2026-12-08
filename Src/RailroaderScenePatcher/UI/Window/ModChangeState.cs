// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;

namespace RailroaderScenePatcher.UI.Window {
    // What the edited mod's scene patch file holds for an object. A session that can't answer counts as holding nothing,
    // so an outliner row or a heading never fails on the question.
    internal sealed class ModChangeState {
        internal const string StateTip = "Whether this mod added the object or changed an existing object.";

        readonly EditorLink editor;
        readonly InventoryScan scan;
        readonly InspectedObject inspected;

        internal ModChangeState(EditorLink editor, InventoryScan scan, InspectedObject inspected) {
            this.editor = editor;
            this.scan = scan;
            this.inspected = inspected;
        }

        internal string EditedModId {
            get {
                try {
                    return editor.Attachment?.Session.ScenePatchFileKey;
                } catch {
                    return null;
                }
            }
        }

        internal bool IsAdded(SceneObservation entry) => InventoryPresentationState.IsAdded(entry, EditedModId);

        // Includes the modification of a group the range dissolved, shown on the part left in range.
        internal bool IsChanged(SceneObservation entry) {
            try {
                var entries = scan.Inventory?.Entries;
                return editor.Attachment != null && GroupChanges.IsChanged(editor.Attachment.Session, entries, entry);
            } catch {
                return false;
            }
        }

        // How the object's modification failed; null when it has none or it is applied.
        internal FailureKind? FailureOf(SceneObservation entry) {
            try {
                if (editor.Attachment == null || entry == null) return null;
                var session = editor.Attachment.Session;
                var entries = scan.Inventory?.Entries;
                var changed = GroupChanges.IsChanged(session, entries, entry);
                var notApplied = GroupChanges.NotApplied(session, entries, entry);
                return CommandBand.ShownFailure(changed, notApplied?.Kind);
            } catch {
                return null;
            }
        }

        internal IReadOnlyList<CommandBand.Badge> Badges(SceneObservation entry) =>
            CommandBand.Badges(IsChanged(entry), IsAdded(entry), FailureOf(entry));

        internal string InspectedBadgeMarkup() {
            var markup = Badges(inspected.Row)
                .Select(badge => badge.Markup)
                .DefaultIfEmpty("Unchanged");
            return String.Join(" ", markup);
        }

        // A question to the session about an object; false when there is no session or it can't answer.
        internal bool Holds(TargetIdentity identity, Func<PatchEditingSession, bool> holds) {
            try {
                return editor.Attachment != null && identity != null && holds(editor.Attachment.Session);
            } catch {
                return false;
            }
        }
    }
}
