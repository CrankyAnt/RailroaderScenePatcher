// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core.Editing {
    // Where a remembered history state is now. Pruned past states still count as Stands.
    public enum HistoryStep { Stands, Undone, Discarded }
}
