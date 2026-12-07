// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime {
    public sealed class Outcome {
        public bool Applied { get; internal set; }
        public string Error { get; internal set; }
        public object ResolvedTarget { get; internal set; }
        public FailureCause Cause { get; internal set; }
        public bool MapEditorOnly { get; internal set; }
        public TargetIdentity Target { get; internal set; }
        public bool UpdatesPadGeometry { get; internal set; }
        public bool Unchanged { get; internal set; }
        // Edit reverted the value back to the object's state without this mod.
        public bool Reverted { get; internal set; }
        public FailureKind Failure { get; internal set; }
        public RefusalCode RefusalCode { get; internal set; }
        internal bool WasGuarded { get; set; }
        internal bool ExternalMarkerIdConflict { get; set; }
        internal bool GroupedMarkerIdConflict { get; set; }
        // One line per setting remaining or uncertain after an incomplete cleanup.
        public IReadOnlyList<string> Remaining { get; internal set; } = Array.Empty<string>();
        // A follow-up line for the window after an applied edit, such as the ID prefix it taught.
        public string Notice { get; internal set; }
    }
}
