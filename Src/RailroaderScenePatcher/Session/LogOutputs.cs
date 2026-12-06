// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Railroader.Modding;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Session {
    // Sole integration points handing log lines to Railroader; callers go through PatcherLog.

    // Writes Debug lines at info level with a [debug] tag because Railroader suppresses mod logger Debug without -logLevelDebug.
    internal sealed class ModLogOutput : ILogOutput {
        readonly IModLogger log;
        internal ModLogOutput(IModLogger log) { this.log = log ?? throw new ArgumentNullException(nameof(log)); }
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

    // Writes rows to Railroader's Log window (and player log) under this mod's source name.
    internal sealed class NativeRowOutput : INativeRowOutput {
        internal const string Source = "Railroader Scene Patcher";
        readonly Func<string> loadId;
        internal NativeRowOutput(Func<string> loadId) { this.loadId = loadId; }
        // MessageLog falls back to file-only logging before MessageCollector initializes.
        public bool Ready => Game.Diagnostics.MessageCollector.Shared != null;
        public void Warning(string originator, string message, string key) => Game.Diagnostics.MessageLog.Warning(originator, message, Source, loadId() + key);
        public void Notice(string originator, string message, string key) => Game.Diagnostics.MessageLog.Info(originator, message, Source, loadId() + key);
    }
}
