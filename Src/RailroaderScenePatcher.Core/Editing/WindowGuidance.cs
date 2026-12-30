// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Globalization;
using RailroaderScenePatcher.Core.Families.Crossings;

namespace RailroaderScenePatcher.Core.Editing;

public static class WindowGuidance
{
    public const string RemovePadMarkerId = "Remove padMarkerId from this target.";
    public const string ChooseAnotherId = "Choose another ID.";
    public const string TryAfterMapLoaded = "Try again after the map has loaded.";
    public const string ChangeDependentFirst = "Change or remove that modification first.";
    public const string ChangeDependentsFirst = "Change or remove those modifications first.";
    const string ImportBeforeHistory = " in the scene patch file, click Import, and then click Undo or Redo again.";
    internal const string ImportDependentFirst = "Change or remove that modification" + ImportBeforeHistory;
    internal const string ImportDependentsFirst = "Change or remove those modifications" + ImportBeforeHistory;
    public const string ReloadMapEditorBeforeEditing = "Reload the Map Editor before editing it.";
    public const string ReloadBeforeEditing = "Reload before editing it.";
    public const string SelectSpanTracks = "Pick the start and the end of a circuit route, then check the island span.";
    public const string Recheck = "Click Recheck or reload the Map Editor.";
    public const string RecheckBeforeEditing = "Click Recheck or reload the Map Editor before editing it again.";
    public const string RecheckBeforeFileVersion =
        "Click Recheck or reload the Map Editor before using the file version.";
    public const string OpenRecoveryOptions = "Open Session details for recovery options.";
    public const string ReloadMapEditor = "Reload the Map Editor.";
    public const string ReviewUpdatedChoice = "Review the updated choice before continuing.";
    public const string SaveStillAvailable = "Save is still available.";
    public const string FixAndSaveAgain = "Fix the problem and click Save again.";
    public const string UseSpecificTarget =
        "Use a more specific path or component so the target matches only one object.";
    internal const string RefreshAction = "Click Refresh";
    public const string ClickRefresh = RefreshAction + ".";
    public const string RefreshAndInspect = RefreshAction + ", then inspect the object again.";
    internal const string RefreshAfterEdits = RefreshAction + " after Map Editor edits";
    internal const string FocusFailed = "The camera couldn't move to the selection. " + RefreshAndInspect;
    public const string CancelAndStartAgain = "Cancel and start a new selection.";
    public const string SelectAgain = "Select it again.";
    public static string EnterTrackLocation =>
        "Enter the segment ID, the end (a or b), and a distance. " + DecimalSeparator;
    public static string EnterPlacement => "Enter a number in each of the six fields. " + DecimalSeparator;
    internal static string EnterPadLength => CrossingPadScene.InvalidLength + " " + DecimalSeparator;
    internal static string DecimalSeparator =>
        NumberFormatInfo.CurrentInfo.NumberDecimalSeparator switch
        {
            "," => "Use a decimal comma.",
            "." => "Use a decimal point.",
            var separator => "Use " + separator + " as the decimal separator.",
        };
    public const string EnterByHand = "Enter the segment ID, the end (a or b), and a distance, then click Set.";
    internal const string SetBindingByHand = "To move the pad, type the end and distance, then click Set.";
    public const string SelectActionAgain = "Select the action again.";
    public const string ReloadMap = "Reload the map.";
    public const string ReloadMapBeforeRetrying = "Reload the map before trying again.";
    public const string PlacementKeptUntilReload =
        "The object stays at its current placement. Reload the map to regenerate the output.";
    public const string RetryOnDetails = "Click Retry on the Details tab.";
}
