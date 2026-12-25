// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Railroader.Modding;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Session;

internal sealed class ModLogOutput : ILogOutput
{
    readonly IModLogger log;

    internal ModLogOutput(IModLogger log)
    {
        this.log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public void Write(LogLevel level, string text)
    {
        var line =
            "Scene Patcher " + PatcherBehaviour.Version + (level == LogLevel.Debug ? " [debug]" : "") + ": " + text;
        line = line.Replace("{", "{{").Replace("}", "}}");
        switch (level)
        {
            case LogLevel.Error:
                log.Error(line);
                break;
            case LogLevel.Warning:
                log.Warning(line);
                break;
            default:
                log.Info(line);
                break;
        }
    }
}

internal sealed class LogWindowOutput : ILogWindowOutput
{
    internal const string Source = "Railroader Scene Patcher";
    readonly Func<string> loadId;

    internal LogWindowOutput(Func<string> loadId)
    {
        this.loadId = loadId;
    }

    public bool Ready => Game.Diagnostics.MessageCollector.Shared != null;

    public void Warning(string originator, string message, string key) =>
        Game.Diagnostics.MessageLog.Warning(originator, message, Source, loadId() + key);

    public void Notice(string originator, string message, string key) =>
        Game.Diagnostics.MessageLog.Info(originator, message, Source, loadId() + key);
}
