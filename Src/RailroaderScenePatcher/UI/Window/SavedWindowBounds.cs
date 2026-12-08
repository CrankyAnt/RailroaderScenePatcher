// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Railroader;
using UnityEngine;
using GameWindow = UI.Windows.Window;

namespace RailroaderScenePatcher.UI.Window {
    // What the game's preferences hold about one window's place, size and shown state.
    internal readonly struct SavedWindowBounds {
        internal readonly bool Exists;
        internal readonly bool Shown;
        internal readonly Vector2? Size;

        SavedWindowBounds(bool exists, bool shown, Vector2? size) {
            Exists = exists;
            Shown = shown;
            Size = size;
        }

        internal static SavedWindowBounds Read(string windowIdentifier) {
            var record = Record(windowIdentifier);
            if (string.IsNullOrEmpty(record)) return default;
            return new SavedWindowBounds(true, ReadShown(record), ReadSize(record));
        }

        internal static void Forget(string windowIdentifier) {
            try {
                SetRecord(windowIdentifier, "");
            } catch { }
        }

        // The record as the game keeps it. Both throw while the game's preferences are unavailable.
        internal static string Record(string windowIdentifier) => Game.GlobalPreferences.GetString(Key(windowIdentifier));

        internal static void SetRecord(string windowIdentifier, string record) =>
            Game.GlobalPreferences.SetString(Key(windowIdentifier), record);

        // Asks the game to save where the window is now.
        internal static void Save(GameWindow window) {
            try {
                UiAccess.TryNotifyWindowPositioned(window, out _);
            } catch { }
        }

        static string Key(string windowIdentifier) => $"window.{windowIdentifier}";

        static bool ReadShown(string record) {
            try {
                return (bool?)JObject.Parse(record)["Shown"] == true;
            } catch {
                return false;
            }
        }

        static Vector2? ReadSize(string record) {
            try {
                var size = JObject.Parse(record)["Size"] as JObject;
                if (size == null) return null;
                var width = (float)size["x"];
                var height = (float)size["y"];
                var positive = width > 0 && height > 0;
                return positive ? new Vector2(width, height) : (Vector2?)null;
            } catch {
                return null;
            }
        }
    }
}
