// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime {
    // Process-wide load attempt shared by PatcherLog so every line during a load carries the same attempt number.
    public static class LoadAttempt {
        public const string Prefix = "load attempt ";
        static readonly object gate = new object();
        static int number;
        static string map;
        static bool active;
        public static int Number { get { lock (gate) return number; } }
        public static string Label { get { lock (gate) return AttemptLabel(); } }
        public static string Current { get { lock (gate) return active ? AttemptLabel() : null; } }
        static string AttemptLabel() => LoadedScenePatchFile.AttemptLabel(number, map == null ? null : new[] { map });
        public static void Begin(string mapId) {
            lock (gate) {
                number++;
                map = mapId;
                active = true;
            }
        }
        public static void Resume() { lock (gate) if (number > 0) active = true; }
        public static void End() { lock (gate) active = false; }
        public static void Reset() {
            lock (gate) {
                number = 0;
                map = null;
                active = false;
            }
        }
        // Keep existing load prefixes and attempt-trace prefixes (parsed by test tools) intact.
        internal static string Prefixed(string text) {
            var current = Current;
            if (current == null) return text;
            var prefixed = text.StartsWith(Prefix, StringComparison.Ordinal)
                || text.StartsWith(PatchEngine.AttemptTrace, StringComparison.Ordinal);
            return prefixed ? text : current + ": " + text;
        }
    }
}
