// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core.PatchFiles;

internal enum ModSettingsState
{
    Absent,
    Unreadable,
    ValuesUnreadable,
    Readable,
}

internal sealed class EditedModSettings
{
    internal static readonly EditedModSettings Absent = new(ModSettingsState.Absent, ModFeatureCatalogue.Empty);

    EditedModSettings(ModSettingsState state, ModFeatureCatalogue catalogue, string? problem = null)
    {
        State = state;
        Catalogue = catalogue;
        Problem = problem;
    }

    internal ModSettingsState State { get; }
    internal ModFeatureCatalogue Catalogue { get; }
    internal string? Problem { get; }
    internal bool Any => State != ModSettingsState.Absent;

    internal static EditedModSettings Unreadable(string problem) =>
        new(ModSettingsState.Unreadable, ModFeatureCatalogue.Unreadable, problem);

    internal static EditedModSettings Of(ModFeatureCatalogue catalogue, string? valuesProblem) =>
        valuesProblem == null
            ? new(ModSettingsState.Readable, catalogue)
            : new(ModSettingsState.ValuesUnreadable, catalogue, valuesProblem);
}
