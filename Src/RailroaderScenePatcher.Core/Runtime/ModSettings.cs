// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT

namespace RailroaderScenePatcher.Core.Runtime {
    // The mod's settings file in its mod folder. Each option reads and rewrites only its own key.
    public static class ModSettings {
        public const string FileName = "settings.json";
    }

    // Read returns null while the settings file does not exist.
    public interface ISettingsStore {
        string? Read();
        void Write(string text);
    }
}
