// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core.Editing {
    // Shared repair-action hints appended to refusal and recovery messages.
    public static class WindowGuidance {
        public const string RemovePadMarkerId = "Remove padMarkerId from this target.";
        public const string ChooseAnotherId = "Choose another ID.";
        public const string TryAfterMapLoaded = "Try again after the map has loaded.";
        public const string ChangeDependentFirst = "Change or remove that modification first.";
        public const string ChangeDependentsFirst = "Change or remove those modifications first.";
        public const string ReloadMapEditorBeforeEditing = "Reload the Map Editor before editing it.";
        public const string ReloadBeforeEditing = "Reload before editing it.";
        public const string SelectSpanTracks = "Pick the start and the end of a circuit route, then check the island span.";
        public const string Recheck = "Click Recheck or reload the Map Editor.";
        public const string RecheckBeforeEditing = "Click Recheck or reload the Map Editor before editing it again.";
        public const string RecheckBeforeFileVersion = "Click Recheck or reload the Map Editor before using the file version.";
        public const string ReloadMapEditor = "Reload the Map Editor.";
        public const string ReviewUpdatedChoice = "Review the updated choice before continuing.";
        public const string DeleteBackup = "Delete it when you no longer need it.";
        public const string SaveStillAvailable = "Save is still available.";
        public const string UseSpecificTarget = "Use a more specific path or component so the target matches only one object.";
        public const string RefreshAndInspect = "Refresh and inspect again.";
        public const string ClickRefreshAndInspect = "Click Refresh and inspect it again.";
        public const string ClickRefresh = "Click Refresh.";
        public const string CancelAndStartAgain = "Cancel and start a new selection.";
        public const string SelectAgain = "Select it again.";
        public const string EnterTrackLocation = "Enter the segment ID, end a or b, and a distance. Use a decimal point.";
        public const string EnterPlacement = "Enter a number in each of the six fields. Use a decimal point.";
        public const string EnterByHand = "Type the end and distance.";
        public const string SelectActionAgain = "Select the action again.";
        public const string ReloadMap = "Reload the map.";
        public const string ReloadMapBeforeRetrying = "Reload the map before trying again.";
        public const string PlacementKeptUntilReload =
            "The object stays at its current placement. Reload the map to regenerate the output.";
        public const string RetryOnChanges = "Click Retry on the Changes tab.";
    }
}
