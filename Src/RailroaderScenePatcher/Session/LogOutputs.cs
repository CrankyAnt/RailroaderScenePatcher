// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Game.Diagnostics;
using Railroader.Modding;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Session {
    // The two places where the patcher hands a line to Railroader. Everything else logs through PatcherLog.

    // Writes to the Player log. A debug line goes out at info level with a [debug] tag, because Railroader drops a
    // mod's debug lines unless it runs with -logLevelDebug.
    internal sealed class ModLogOutput : ILogOutput {
        readonly IModLogger log;

        internal ModLogOutput(IModLogger log) {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
        }

        public void Write(LogLevel level, string text) {
            var line = "Scene Patcher " + PatcherBehaviour.Version + (level == LogLevel.Debug ? " [debug]" : "") + ": " + text;
            // Escape braces because the game's mod logger formats lines as message templates.
            line = line.Replace("{", "{{").Replace("}", "}}");
            switch (level) {
                case LogLevel.Error: log.Error(line); break;
                case LogLevel.Warning: log.Warning(line); break;
                default: log.Info(line); break;
            }
        }
    }

    // Writes rows to Railroader's Log window, and with them to the Player log, under this mod's source name.
    internal sealed class NativeRowOutput : INativeRowOutput {
        internal const string Source = "Railroader Scene Patcher";

        readonly Func<string> loadId;

        internal NativeRowOutput(Func<string> loadId) {
            this.loadId = loadId;
        }

        // Before the game's message collector exists, a row would reach only the log file.
        public bool Ready => MessageCollector.Shared != null;

        public void Warning(string originator, string message, string key) =>
            MessageLog.Warning(originator, message, Source, loadId() + key);

        public void Notice(string originator, string message, string key) => MessageLog.Info(originator, message, Source, loadId() + key);
    }
}
