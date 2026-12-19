// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Runtime;

static class LogModeTests
{
    static readonly string[] DeduplicatedDeliveredRows =
    {
        "Warning mod/a: First problem.",
        "Notice World/Depot: Possible incompatibility.",
    };

    internal static void Run()
    {
        AbsolutePaths();
        UndeliveredRows();
        Console.WriteLine("PASS: log modes");
    }

    static void AbsolutePaths()
    {
        var log = RecordingLog.Capture(true, () =>
        {
            PatcherLog.HideRoot(@"C:\Users\Player\Documents\My Games\Railroader", "");
            PatcherLog.Warning(
                @"Could not find file 'C:\Users\Player\Documents\My Games\Railroader\Mods\Signs\Data\scene-patches.json'."
            );
            PatcherLog.Warning(@"Access to the path 'D:\Games\Other place\settings.json' is denied.");
            PatcherLog.Warning(@"Read failed at /home/player/.steam/Railroader/Mods/Signs/Info.json: denied");
            PatcherLog.Warning(@"Object World/Signs/Loc: Sylva Int kept its place");
            PatcherLog.Debug(@"stack at C:\build\src\EntryPoint.cs:line 12");
            PatcherLog.HideRoot(null, null);
        });
        var lines = log.Lines.Select(l => l.Value).ToArray();
        Assert(
            lines[0] == @"Could not find file 'Mods\Signs\Data\scene-patches.json'.",
            "Known root stripped: " + lines[0]
        );
        Assert(lines[1] == @"Access to the path 'settings.json' is denied.", "Drive path stripped: " + lines[1]);
        Assert(lines[2] == @"Read failed at Info.json: denied", "Unix home path stripped: " + lines[2]);
        Assert(lines[3] == @"Object World/Signs/Loc: Sylva Int kept its place", "Scene path preserved");
        Assert(lines[4] == @"stack at EntryPoint.cs:line 12", "Debug stack path stripped: " + lines[4]);

        var more = RecordingLog.Capture(false, () =>
        {
            PatcherLog.HideRoot(@"C:\Users\O'Neil", "~");
            PatcherLog.Warning(
                @"Could not find file 'C:\Users\O'Neil\AppData\LocalLow\Stanislaw Szczepanowski\Railroader\Player.log'."
            );
            PatcherLog.HideRoot(null, null);
            PatcherLog.Warning(
                @"Could not find file 'C:\Users\O'Neil\AppData\LocalLow\Stanislaw Szczepanowski\Railroader\Player.log'."
            );
            PatcherLog.Warning(@"Read failed at 'D:\Games (old)\R&R, copy #2\Mods\Info.json'.");
            PatcherLog.Warning(@"Access to the path '\\server\share\Railroader\Mods\settings.json' is denied.");
            PatcherLog.Warning(@"Read failed at /Users/o'neil/Library/Application Support/Railroader/Player.log");
            PatcherLog.Warning(@"The mod's Info.json doesn't list it; object World/Signs/Loc: Sylva Int's sign stays.");
        });
        var other = more.Lines.Select(l => l.Value).ToArray();
        Assert(
            other[0] == @"Could not find file '~\AppData\LocalLow\Stanislaw Szczepanowski\Railroader\Player.log'.",
            "Known root with apostrophe: " + other[0]
        );
        Assert(other[1] == @"Could not find file 'Player.log'.", "Unknown LocalLow path stripped: " + other[1]);
        Assert(other[2] == @"Read failed at 'Info.json'.", "Punctuated folder stripped: " + other[2]);
        Assert(other[3] == @"Access to the path 'settings.json' is denied.", "UNC path stripped: " + other[3]);
        Assert(other[4] == @"Read failed at Player.log", "macOS home path stripped: " + other[4]);
        Assert(
            other[5] == @"The mod's Info.json doesn't list it; object World/Signs/Loc: Sylva Int's sign stays.",
            "Apostrophe prose preserved"
        );
    }

    sealed class Window : ILogWindowOutput
    {
        internal bool Ready = true,
            Fail;
        internal readonly List<string> Rows = new List<string>();
        bool ILogWindowOutput.Ready => Ready;

        public void Warning(string originator, string message, string key)
        {
            if (Fail)
                throw new InvalidOperationException("collector gone");
            Rows.Add("Warning " + originator + ": " + message);
        }

        public void Notice(string originator, string message, string key)
        {
            if (Fail)
                throw new InvalidOperationException("collector gone");
            Rows.Add("Notice " + originator + ": " + message);
        }
    }

    static void UndeliveredRows()
    {
        var window = new Window();
        var rows = new LogWindowMessages(window);
        var delivered = RecordingLog.Capture(true, () =>
        {
            rows.Warning("w1", "mod/a", "First problem.");
            rows.Notice("n1", "World/Depot", "Possible incompatibility.");
            rows.Warning("w1", "mod/a", "First problem.");
        });
        Assert(
            window.Rows.SequenceEqual(DeduplicatedDeliveredRows) && !delivered.PlayerLines.Any(),
            "Delivered rows deduplicate without player lines"
        );

        foreach (var _ in new[] { 0, 1 })
        {
            window = new Window { Ready = false };
            rows = new LogWindowMessages(window);
            var w = RecordingLog
                .Capture(false, () =>
                {
                    rows.Warning("w", "mod/b", "Held problem.");
                    rows.Notice("n", "World/Depot", "Held notice.");
                    rows.Abandon();
                    rows.Abandon();
                    window.Ready = true;
                    rows.Flush();
                })
                .At(LogLevel.Warning)
                .ToArray();
            Assert(
                w.Length == 2
                    && w[0].Contains("mod/b")
                    && w[0].Contains("Held problem.")
                    && w[1].Contains("World/Depot")
                    && w[1].Contains("Held notice.")
                    && window.Rows.Count == 0,
                "Undelivered rows fall back once"
            );
        }

        window = new Window();
        rows = new LogWindowMessages(window);
        var fWarnings = RecordingLog
            .Capture(false, () =>
            {
                window.Fail = true;
                rows.Warning("w1", "mod/c", "One.");
                rows.Warning("w2", "mod/c", "Two.");
                rows.Abandon();
            })
            .At(LogLevel.Warning)
            .ToArray();
        Assert(
            fWarnings.Length == 2
                && fWarnings[0].Contains("One.")
                && fWarnings[1].Contains("Two.")
                && window.Rows.Count == 0,
            "Failing window falls back once"
        );
    }
}
