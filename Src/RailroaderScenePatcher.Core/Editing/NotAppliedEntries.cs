// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing {
    // Knows which modifications are in the scene patch file but not in the scene: the ones that failed when the file
    // was applied, and the ones an Undo or Redo put back in the file without being able to apply them.
    internal sealed class NotAppliedEntries {
        readonly PatchEditingSession session;
        // Per key: the modification as it was refused, with the refusal. A later change to the modification ends it.
        readonly Dictionary<string, (JObject Entry, NotAppliedModification Refusal)> refused =
            new Dictionary<string, (JObject, NotAppliedModification)>(StringComparer.Ordinal);
        // The modifications as the engine last applied the whole file; its failures hold only for these.
        JObject applied;
        // Keys the session applied itself since then, so the engine's earlier failure no longer holds.
        readonly HashSet<string> superseded = new HashSet<string>(StringComparer.Ordinal);

        internal NotAppliedEntries(PatchEditingSession session) {
            this.session = session;
        }

        internal void Refuse(string key, JObject entry, string reason) =>
            Refuse(key, entry, new NotAppliedModification(FailureKind.Refused, reason));

        internal void Refuse(string key, JObject entry, NotAppliedModification refusal) {
            if (entry != null) refused[key] = ((JObject)entry.DeepClone(), refusal);
        }

        internal void Forget(string key) => refused.Remove(key);

        // Starts again from a file the engine applied as a whole.
        internal void Reset(JObject modifications) {
            applied = modifications == null ? null : (JObject)modifications.DeepClone();
            refused.Clear();
            superseded.Clear();
        }

        internal void Reapplied(string key) {
            if (key == null) return;
            refused.Remove(key);
            superseded.Add(key);
        }

        // Why the modification under this key is not applied; null when it is applied or the file has none.
        internal NotAppliedModification Of(string key) {
            if (key == null || !(session.Document?.Modifications[key] is JObject now)) return null;
            if (refused.TryGetValue(key, out var refusal) && PreservingJson.SameModification(now, refusal.Entry)) return refusal.Refusal;
            if (superseded.Contains(key)) return null;
            var unchangedSinceApplied = applied?[key] is JObject loaded && PreservingJson.SameModification(now, loaded);
            if (!unchangedSinceApplied) return null;
            var failure = session.Engine.Failure(session.ScenePatchFileKey, key);
            var shows = failure != null && !failure.Applied && FailureLabels.ShowsAsNotApplied(failure.Failure);
            return shows ? new NotAppliedModification(failure.Failure, failure.Error) : null;
        }

        // The same for the one modification of a target; null when several modifications target it.
        internal NotAppliedModification For(TargetIdentity target) {
            if (session.Document == null || target == null) return null;
            NotAppliedModification found = null;
            var count = 0;
            foreach (var item in session.Document.Items) {
                if (!ModificationJson.Targets(item, target)) continue;
                count++;
                found = Of(ScenePatchFile.Key(item));
            }
            return count == 1 ? found : null;
        }
    }
}
