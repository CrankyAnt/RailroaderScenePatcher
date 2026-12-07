// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;

namespace RailroaderScenePatcher.Core.Editing {
    // The Map Editor's Undo and Redo history, as far as an editing session reads it and adds steps to it.
    public interface INativeHistory {
        IReadOnlyList<object> UndoGroups { get; }
        IReadOnlyList<object> RedoGroups { get; }
        void Register(Action inverse, string name);
    }
}
