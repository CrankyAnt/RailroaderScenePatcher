// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.UI.Window;

internal static class StatusLamps {
    internal const float RefreshWidth = 75, Spacing = 4, Dot = 10, Gap = 3, InventoryWord = 66, SaveWord = 72;
    internal const float InventoryLamp = Dot + Gap + InventoryWord, SaveLamp = Dot + Gap + SaveWord;
    internal const float LeftBandWidth = RefreshWidth + InventoryLamp + SaveLamp + 3 * Spacing;

    internal sealed class Lamp {
        internal Lamp(string word, string reserve, bool good) { Word = word; Reserve = reserve; Good = good; }
        internal string Word { get; }
        internal string Reserve { get; }
        internal bool Good { get; }
        internal string Color => Good ? ScenePatcherUi.Green : ScenePatcherUi.Amber;
    }

    internal static Lamp Inventory(bool stale, bool available = true) =>
        new(!available ? "Paused" : stale ? "Stale" : "Current", "Current", available && !stale);
    internal static Lamp Save(bool unsaved, bool available = true) =>
        new(unsaved ? "Unsaved" : available ? "Saved" : "Blocked", "Unsaved", available && !unsaved);

    internal static bool WordsFit(float band) => LeftBandWidth <= band + 0.5f;
    internal static (string Title, string Body) LampTooltip(Lamp lamp, string? reason) => (lamp.Word, EditReasons.Sentence(reason));

    internal static string SaveNotice(IReadOnlyList<string> outstanding, FileVersionState version, bool fileMissing) {
        var reason = version == FileVersionState.Changed ? "Choose a file version before saving."
            : version != FileVersionState.Repair ? null
            : fileMissing ? "Restore the scene patch file or click Keep editor version before saving."
            : "Resolve the scene patch file issue before saving.";
        if (outstanding.Count == 0) return reason ?? "No changes to save.";
        var writes = PatchEditingSession.OutstandingWriteList(outstanding);
        return reason == null ? "Click Save to write " + writes + "." : "Unsaved " + writes + ". " + reason;
    }
}
