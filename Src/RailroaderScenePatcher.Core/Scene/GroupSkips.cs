// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Scene {
    // Reads the objects of a group, and logs once per line each group the patcher skips because a read failed.
    public sealed class GroupSkips {
        readonly HashSet<string> logged = new HashSet<string>(StringComparer.Ordinal);
        readonly Action<string> log;

        public GroupSkips(Action<string> log) {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
        }

        public static string SkippedLine(string root, string reason) {
            var path = root ?? "an unknown path";
            var cause = reason ?? "no reason given";
            return $"The patcher couldn't finish preparing a group of scene objects at {path}: {cause}";
        }

        public void Skip(string root, string reason) {
            var line = SkippedLine(root, reason);
            if (logged.Add(line)) log(line);
        }

        // Computes root lazily only when a read fails so normal frames pay no path-building cost.
        public T Read<T>(Func<string> root, Func<T> read) where T : class {
            if (root == null) throw new ArgumentNullException(nameof(root));
            if (read == null) throw new ArgumentNullException(nameof(read));
            try {
#if SCENE_PATCHER_FAULTS
                FaultInjection.TripUnreadableGroup(root);
#endif
                return read();
            } catch (Exception e) {
                Skip(RootOrNull(root), $"its objects could not be read: {PatcherLog.Reason(e, useBaseException: true)}");
                return null;
            }
        }

        public bool ReadParts(Func<string> root, Action read) {
            if (root == null) throw new ArgumentNullException(nameof(root));
            if (read == null) throw new ArgumentNullException(nameof(read));
            try {
#if SCENE_PATCHER_FAULTS
                FaultInjection.TripUnreadableParts(root);
#endif
                read();
                return true;
            } catch (Exception e) {
                Skip(RootOrNull(root), $"its parts could not be read: {PatcherLog.Reason(e, useBaseException: true)}");
                return false;
            }
        }

        static string RootOrNull(Func<string> root) {
            try {
                return root();
            } catch {
                return null;
            }
        }
    }
}
