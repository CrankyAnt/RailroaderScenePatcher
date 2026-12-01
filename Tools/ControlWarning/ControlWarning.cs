// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
// GameTest helper for the ticket #47 native journey: adds one unrelated structured native warning per loaded
// world, so the journey can check that the patcher leaves rows it does not own intact. It never removes,
// updates or closes anything. Installed game API (Railroader 0.6.2 build 26335745):
// Game.Diagnostics.MessageLog.Warning(originator, description, source, deduplicationKey).
using System;
using System.IO;
using System.Runtime.CompilerServices;
using Game.Diagnostics;
using Railroader.Modding;
using UnityEngine;

public sealed class ControlWarningEntry : IModEntryPoint, IWorldLifecycle {
    public const string Source = "Issue47 control";
    public const string Key = "unrelated-control";
    public const string Description = "Unrelated warning must remain";
    public const string Originator = "GameTest control helper";
    const string Tag = "[GameTest ControlWarning] ";

    string logPath;
    int worldLoads;
    bool emittedThisWorld;

    public void OnModLoad(IModContext context) {
        logPath = Path.Combine(context.ModDirectory, "ControlWarning.log");
        Write("OnModLoad");
    }

    // One emission per loaded world. A repeated OnWorldLoad without an unload does not touch the row again,
    // because re-collecting the same source and key would update the existing entry.
    public void OnWorldLoad() {
        worldLoads++;
        if (emittedThisWorld) { Write("OnWorldLoad #" + worldLoads + " skipped: already emitted in this world"); return; }
        emittedThisWorld = true;
        try {
            var message = MessageLog.Warning(Originator, Description, Source, Key);
            var identity = message == null ? "null" : RuntimeHelpers.GetHashCode(message).ToString();
            Write("OnWorldLoad #" + worldLoads + " emitted source=" + Source + " key=" + Key + " originator=" + Originator +
                  " description=" + Description + " retained=" + (message != null) + " objectHash=" + identity +
                  " collector=" + (MessageCollector.Active == null ? "null" : MessageCollector.Active.GetType().FullName));
        } catch (Exception e) {
            Write("OnWorldLoad #" + worldLoads + " emit failed: " + e.GetType().FullName + ": " + e.Message);
        }
    }

    public void OnWorldUnload() { emittedThisWorld = false; Write("OnWorldUnload"); }

    public void OnModUnload() { Write("OnModUnload"); }

    void Write(string text) {
        var line = Tag + text;
        Debug.Log(line);
        try { if (logPath != null) File.AppendAllText(logPath, DateTime.UtcNow.ToString("O") + " " + text + Environment.NewLine); } catch { }
    }
}
