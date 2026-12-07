// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // Evaluates serialized active state while ignoring runtime culler deactivation.
    public static class SerializedActivity {
        public static bool Of(IEnumerable<KeyValuePair<bool, bool>> chain) {
            if (chain == null) throw new ArgumentNullException(nameof(chain));
            return chain.All(link => link.Value || link.Key);
        }

        // Off only while a culler hides its targets counts as enabled; off while the culler shows them means serialized/patched off.
        public static bool Enabled(bool activeSelf, bool listedByCuller, bool cullerShows) =>
            activeSelf || (listedByCuller && !cullerShows);
    }
}
