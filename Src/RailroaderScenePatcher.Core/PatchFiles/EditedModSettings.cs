// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Core.PatchFiles;

internal enum ModSettingsState
{
    Absent,
    Unreadable,
    ValuesUnreadable,
    ModSettingsMissing,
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
    internal string? FileFault { get; private set; }
    internal bool Any => State != ModSettingsState.Absent;

    internal static EditedModSettings Unreadable(string problem, string? fileFault = null) =>
        new(ModSettingsState.Unreadable, ModFeatureCatalogue.Unreadable, problem) { FileFault = fileFault };

    internal static EditedModSettings Of(ModFeatureCatalogue catalogue, string? valuesProblem, bool hasModSettings) =>
        valuesProblem == null
            ? new(ModSettingsState.Readable, catalogue)
            : new(
                hasModSettings ? ModSettingsState.ValuesUnreadable : ModSettingsState.ModSettingsMissing,
                catalogue,
                valuesProblem
            );
}
