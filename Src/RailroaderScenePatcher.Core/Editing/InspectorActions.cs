// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core.Editing;

internal static class InspectorActions {
    internal const string ClearActivity = "Clear activity", DiscardPrepared = "Discard", RemoveModification = "Remove modification",
        ClearBinding = "Clear binding", ClearCircuit = "Clear circuit", ClearLocation = "Clear location", CloseCircuitEditor = "Close editor";
    internal const string NothingToSelect = "The loaded map has no objects that the patcher can edit, so there is nothing to select in the world.";
    internal const string ControllerNoClearActivity = "This mod can't change a construction controller's activity, so there's nothing to clear.",
        CrossingNoClearActivity = "This mod can't change a crossing controller's activity, so there's nothing to clear.";

    internal static string? SelectInWorld(bool available, bool pending) =>
        !available ? "World selection is unavailable." : pending ? "Confirm or cancel the current selection first." : null;
    internal static string? Focus(bool inspected, string? noTarget = null) =>
        !inspected ? "Inspect an object first." : String.IsNullOrEmpty(noTarget) ? null : noTarget;
    internal static string? CopyId(bool inspected, string? refusal = null) => inspected ? refusal : "Inspect an object first.";
    internal static string? Clear(bool inspected, bool pending) => inspected || pending ? null : "There is no selection to clear.";
    internal static string? CandidateDetailsReason(int offered) => offered == 0 ? "Select a marking or track in the world first." : null;

    internal static string? NothingToClear(bool hasValue, string subject) => hasValue ? null : "This mod sets no " + subject + ".";
    internal static string? ClearBindingReason(bool hasValue) => NothingToClear(hasValue, "track binding for this object");
    internal static string? ClearLocationReason(bool hasValue) => NothingToClear(hasValue, "track location for this marker");
    internal static string? ClearActivityReason(bool hasValue) => NothingToClear(hasValue, "activity for this object");

    internal static string? CoverageApplyBlock(bool previewed, bool unchanged) =>
        !previewed ? "Click Preview first." : unchanged ? EditFeedback.UnchangedResult : null;
}
