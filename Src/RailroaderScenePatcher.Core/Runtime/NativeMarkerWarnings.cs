// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;

namespace RailroaderScenePatcher.Core.Runtime {
    // Warning rows emitted by the native check after a verified restoration of a broken underlying binding.
    internal sealed class NativeMarkerWarnings {
        readonly Dictionary<object, CurrentWarning> restored = new Dictionary<object, CurrentWarning>();
        internal void Verified(
            object target, bool locationValid, bool active, ICurrentWarnings warnings, Func<CurrentWarning> nativeCheck) {
            if (!locationValid) {
                var row = active ? nativeCheck() : null;
                if (row != null) restored[target] = row;
                return;
            }
            if (!restored.TryGetValue(target, out var original)) return;
            var current = original.UnchangedIn(warnings);
            if (current == null) return;
            warnings.Remove(current);
            restored.Remove(target);
        }
    }
}
