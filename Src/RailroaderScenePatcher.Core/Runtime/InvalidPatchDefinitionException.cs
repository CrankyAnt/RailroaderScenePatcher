// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Runtime {
    // Checked definition errors become InvalidDefinition; unexpected exceptions stay Unknown.
    public sealed class InvalidPatchDefinitionException : InvalidOperationException {
        public InvalidPatchDefinitionException(string message, RefusalCode refusalCode = RefusalCode.None) : base(message) {
            RefusalCode = refusalCode;
        }

        public RefusalCode RefusalCode { get; }
    }
}
