// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Runtime;

static class UpdateNoticeTests
{
    const string Installed = "0.5.0";

    internal static void Run()
    {
        TheCheckRunsOnlyWhenEnabled();
        OnlyANewerReleaseIsAnnounced();
        EachVersionIsAnnouncedOnce();
        Console.WriteLine("PASS: a newer release is announced once");
    }

    static UpdateNotice Start(SettingsFile file) =>
        new UpdateNotice(new ModSettings(file, new SettingsSession()), Installed);

    static string Release(string tag) => "{\"tag_name\":\"" + tag + "\",\"name\":\"Scene Patcher\",\"assets\":[]}";

    static void TheCheckRunsOnlyWhenEnabled()
    {
        foreach (
            var (stored, expected) in new (string?, bool)[]
            {
                (null, false),
                ("{\"debugLogging\":true}", false),
                ("{\"checkForUpdates\":false}", false),
                ("{\"checkForUpdates\":true}", true),
            }
        )
            Assert(
                Start(new SettingsFile { Text = stored }).On == expected,
                "The update check is " + (expected ? "on" : "off") + " for " + (stored ?? "no settings file")
            );
    }

    static void OnlyANewerReleaseIsAnnounced()
    {
        foreach (
            var (answer, expected) in new (string, string?)[]
            {
                (Release("0.6.0"), "0.6.0"),
                (Release("v0.6.0"), "0.6.0"),
                (Release("0.5.1"), "0.5.1"),
                (Release("0.5.0a"), "0.5.0a"),
                (Release("0.10.0"), "0.10.0"),
                (Release("1.0.0"), "1.0.0"),
                (Release("0.5.0"), null),
                (Release("v0.5.0"), null),
                (Release("0.4.9"), null),
                (Release("0.6.0-rc.1"), null),
                (Release("nightly"), null),
                (Release(""), null),
                ("{\"tag_name\":6}", null),
                ("{\"message\":\"Not Found\",\"status\":\"404\"}", null),
                ("[]", null),
                ("<html>Sign in to the network</html>", null),
                ("", null),
            }
        )
        {
            var newer = Start(new SettingsFile()).NewVersion(answer);
            Assert(newer == expected, "Announces " + (expected ?? "nothing") + ", not " + newer + ", for " + answer);
        }
    }

    static void EachVersionIsAnnouncedOnce()
    {
        var file = new SettingsFile { Text = "{\"debugLogging\":true}" };
        Start(file).MarkAnnounced("0.6.0");
        Assert(Start(file).NewVersion(Release("0.6.0")) == null, "An announced version stays quiet after a restart");
        Assert(Start(file).NewVersion(Release("v0.6.0")) == null, "The tag prefix doesn't make a version new");
        Assert(Start(file).NewVersion(Release("0.5.1")) == null, "A version below the announced one stays quiet");
        Assert(Start(file).NewVersion(Release("0.6.1")) == "0.6.1", "The next version is announced");
    }
}
