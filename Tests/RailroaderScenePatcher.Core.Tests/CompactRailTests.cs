// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;

static class CompactRailTests {
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    internal static void Run() {
        TheFullRecordIsWrittenBackWhileCompact();
        MovesWaitUntilTheButtonIsUp();
        Console.WriteLine("PASS: compact rail persistence and deferred release");
    }

    static void TheFullRecordIsWrittenBackWhileCompact() {
        var record = new FullWindowRecord();
        Check(record.Rewrite("compact") == null, "Without a kept record nothing is written");
        record.Keep("full");
        Check(record.Rewrite("compact") == "full", "A record the native persistence changed is written back");
        Check(record.Rewrite("full") == null, "An unchanged record is not written again");
        record.Keep(null);
        Check(record.Rewrite("compact") == null, "A record that could not be read is not written");
    }

    static void MovesWaitUntilTheButtonIsUp() {
        var wait = new AfterRelease();
        Check(!wait.Tick(false) && !wait.Pending, "Without a request nothing moves");
        wait.Request();
        Check(!wait.Tick(false), "Nothing moves on the release frame, which the native map editor also reads");
        Check(wait.Tick(false) && !wait.Pending, "The move runs one tick later");
        Check(!wait.Tick(false), "It runs once per request");
        wait.Request();
        Check(!wait.Tick(true) && !wait.Tick(true) && wait.Pending, "Nothing moves while the button is down");
        Check(!wait.Tick(false) && wait.Tick(false), "The move follows the release by a tick");
        wait.Request(); wait.Cancel();
        Check(!wait.Tick(false) && !wait.Tick(false), "A cancelled move does not run");
    }
}
