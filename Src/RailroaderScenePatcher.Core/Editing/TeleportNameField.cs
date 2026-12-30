// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal static class TeleportNameField
{
    internal const string Label = "Teleport name";
    internal const string Tip =
        "To teleport here, type /tp followed by this name in the console. Put names with spaces in quotation marks. Clear the field to remove the teleport name.";
    internal const string OtherMod = "Only the mod that placed this spawn point can name it.";
    internal const string EmptyNote = "Without a teleport name, players must use the full object name with /tp.";

    internal static bool Shows(SceneObservation selected) =>
        selected != null && selected.FamilyId == FamilyId.SpawnPoint && ModObjects.IsRootPath(selected.Identity.Path);

    internal static string Value(SceneObservation selected) => SpawnPoints.TeleportName(selected) ?? "";

    internal static string? Note(SceneObservation selected) =>
        Shows(selected) && SpawnPoints.TeleportName(selected) == null ? EmptyNote : null;

    internal static string? Refusal(string? entered) => ModObjects.TeleportNameProblem(entered?.Trim());
}
