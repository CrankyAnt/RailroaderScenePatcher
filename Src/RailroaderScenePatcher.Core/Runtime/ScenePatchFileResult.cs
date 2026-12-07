// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Runtime {
    public sealed class ScenePatchFileResult {
        public string Error { get; internal set; }
        public IReadOnlyDictionary<string, Outcome> Outcomes { get; internal set; }
        public bool MapEditorOnly { get; internal set; }
        public string EarlyRouteUnavailable { get; internal set; }
        // Skipped as a whole for another map context; not a failure of the file or patcher.
        public string NotApplicable { get; internal set; }
    }
}
