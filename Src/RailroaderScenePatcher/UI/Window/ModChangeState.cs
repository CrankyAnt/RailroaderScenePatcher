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

        readonly PatcherBehaviour host;

        internal ModChangeState(PatcherBehaviour host) {
            this.host = host;
        }

        internal string EditedModId {
            get {
                try {
                    return host.Editor.Attachment?.Session.ScenePatchFileKey;
                } catch {
                    return null;
                }
            }
        }

        internal bool IsAdded(SceneObservation entry) => InventoryPresentationState.IsAdded(entry, EditedModId);

        // Includes the modification of a group the range dissolved, shown on the part left in range.
        internal bool IsChanged(SceneObservation entry) {
            try {
                var entries = host.Scan.Inventory?.Entries;
                return host.Editor.Attachment != null && GroupChanges.IsChanged(host.Editor.Attachment.Session, entries, entry);
            } catch {
                return false;
            }
        }

        // How the object's modification failed; null when it has none or it is applied.
        internal FailureKind? FailureOf(SceneObservation entry) {
            try {
                if (host.Editor.Attachment == null || entry == null) return null;
                var session = host.Editor.Attachment.Session;
                var entries = host.Scan.Inventory?.Entries;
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
            var markup = Badges(host.Selected)
                .Select(badge => badge.Markup)
                .DefaultIfEmpty("Unchanged");
            return String.Join(" ", markup);
        }

        // A question to the session about an object; false when there is no session or it can't answer.
        internal bool Holds(TargetIdentity identity, Func<PatchEditingSession, bool> holds) {
            try {
                return host.Editor.Attachment != null && identity != null && holds(host.Editor.Attachment.Session);
            } catch {
                return false;
            }
        }
    }
}
