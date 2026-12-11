// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

namespace RailroaderScenePatcher.Core.Runtime;

public static class ModSettings {
    public const string FileName = "settings.json";
}

public interface ISettingsStore {
    /// <summary>Returns the settings file text, or null while the file does not exist.</summary>
    string? Read();
    void Write(string text);
}
