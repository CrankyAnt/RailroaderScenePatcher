// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Runtime;

static class OverlapNoticeTests
{
    sealed class Notices : IOverlapNotices
    {
        public readonly List<OverlapNotice> Rows = new List<OverlapNotice>();

        public void Notice(OverlapNotice notice) => Rows.Add(notice);
    }

    static readonly Dictionary<string, (string Value, string Second, string Equal)> Values = new Dictionary<
        string,
        (string, string, string)
    >
    {
        ["fixed placement"] = ("placement", Fixed("30"), Fixed("10.0001")),
        ["following placement"] = (
            "placement",
            Fixed("30"),
            FollowingPlacementJson(TrackNodeAnchor("N1"), "[5.0001,0,0]", "[0,0,0,-1]")
        ),
        ["activity"] = ("activity", "\"active\":true", "\"active\":false"),
        ["track binding"] = ("track binding", Binding("S9sc", "a", 9), ""),
        ["pad track binding"] = ("track binding", Binding("Sj7c", "a", 41), Binding("Sj7c", "b", 360)),
        ["pad length"] = ("pad length", "\"padLength\":15", "\"padLength\":12.0"),
        ["circuit"] = (
            "detection circuit Pipr",
            Circuits(CoverageKit.Tracks("Pipr", "Sspur")),
            Circuits(CoverageKit.Tracks("Pipr"))
        ),
        ["detached circuit"] = (
            "detection circuit Pipr",
            Circuits(CoverageKit.Tracks("Pipr")),
            Circuits(CoverageKit.Detached("Pipr"))
        ),
        ["construction segments"] = ("construction segments", Segments("S-bryson-b"), Segments("S-bryson-a")),
        ["starter track location"] = ("track location", Starter("\"track\":" + At("S2", "a", 80)), ""),
        ["starter wreck"] = ("Start derailed setting", Starter("\"wreck\":false"), Starter("\"wreck\":true")),
        ["crossing bell"] = (
            "bell sound",
            "\"relationships\":{\"crossingBell\":\"none\"}",
            "\"relationships\":{\"crossingBell\":\"example/dutch-bell\"}"
        ),
    };

    static string Fixed(string x) =>
        "\"placement\":{\"mode\":\"fixed\",\"position\":[" + x + ",0,0],\"rotation\":[0,0,0,1]}";

    static string At(string segment, string end, double distance) =>
        "{\"segment\":\""
        + segment
        + "\",\"end\":\""
        + end
        + "\",\"distance\":"
        + UnderlyingModTests.Text(distance)
        + "}";

    static string Binding(string segment, string end, double distance) =>
        "\"relationships\":{\"trackMarker\":" + At(segment, end, distance) + "}";

    static string Circuits(string circuits) =>
        "\"relationships\":{\"crossingCoverage\":{\"circuits\":{" + circuits + "}}}";

    static string Segments(string segment) =>
        "\"relationships\":{\"constructionSegments\":{\"segments\":[\"" + segment + "\"]}}";

    static string Starter(string field) => "\"starterPlacement\":{\"setup\":\"ewh-steam\"," + field + "}";

    static string File(TargetIdentity target, string value) =>
        Doc("\"m\":{\"target\":" + LayeredMap.TargetJson(target) + "," + value + ",\"dependsOn\":[]}");

    static LoadedMod Mod(string id, string file, params string[] requires) =>
        LoadedMod.Read(
            id,
            LayeredMap.Info(id, requires.Select(r => r + " >=1.0").Append(LayeredMap.Patcher).ToArray()),
            file
        );

    static string[] Overlaps(
        SceneTargetHandler scene,
        IEnumerable<LoadedMod> mods,
        Func<string, IEnumerable<string>>? requires = null
    )
    {
        var notices = new Notices();
        new PatchRuntime(new PatchEngine(scene), new TestDiagnostics(), "0.6.0", "game").ApplyLoaded(
            mods,
            notices,
            requires
        );
        return notices
            .Rows.Select(notice =>
                String.Join(
                    "; ",
                    notice.Overlaps.Select(overlap =>
                        overlap.Value + ": " + overlap.Unused.Identifier + " < " + overlap.Used.Identifier
                    )
                )
            )
            .ToArray();
    }

    static void Expect(string[] found, string when, params string[] expected) =>
        Assert(found.SequenceEqual(expected), when + ": " + String.Join(" | ", found));

    public static void Run()
    {
        EveryModValueGivesANoticeOnlyWhenItDiffers();
        TheLastLoadedModIsNamedAsUsed();
        ARequiredModGivesNoNotice();
        APackWithoutReadableRequirementsKeepsTheNotices();
        OnlyAppliedValuesOfTheSameObjectOverlap();
        Console.WriteLine("PASS: overlap notices");
    }

    static void EveryModValueGivesANoticeOnlyWhenItDiffers()
    {
        var covered = 0;
        foreach (var make in UnderlyingModTests.Settings())
        {
            var setting = make();
            (setting.Scene as IDisposable)?.Dispose();
            if (!Values.TryGetValue(setting.Name, out var value))
                continue;
            covered++;
            foreach (
                var (second, expected) in new[]
                {
                    (value.Second, new[] { value.Value + ": a/first < b/second" }),
                    (value.Equal.Length == 0 ? setting.Value : value.Equal, Array.Empty<string>()),
                }
            )
            {
                var each = make();
                using var disposable = each.Scene as IDisposable;
                Expect(
                    Overlaps(
                        each.Scene,
                        new[]
                        {
                            Mod("a/first", File(each.Target, each.Value)),
                            Mod("b/second", File(each.Target, second)),
                        }
                    ),
                    setting.Name + ", " + second,
                    expected
                );
            }
        }
        Assert(covered == Values.Count, "Every mod value is covered: " + covered);
    }

    static readonly TargetIdentity Box = new TargetIdentity("s", "p", "c");

    static readonly string[] Between =  { "between" },
        Both =  { "a", "b" },
        Three =  { "a", "b", "c" };

    static string[] OnBox(params LoadedMod[] mods) => Overlaps(UnderlyingModTests.BoxScene().Scene, mods);

    static void TheLastLoadedModIsNamedAsUsed()
    {
        const string off = ",\"active\":false",
            on = ",\"active\":true";
        Expect(
            OnBox(
                Mod("a", File(Box, Fixed("1") + off)),
                Mod("b", File(Box, Fixed("2") + on)),
                Mod("c", File(Box, Fixed("3")))
            ),
            "Three mods",
            "activity: a < b; placement: a < c; placement: b < c"
        );
        Expect(
            OnBox(Mod("a", File(Box, Fixed("3"))), Mod("b", File(Box, Fixed("2"))), Mod("c", File(Box, Fixed("3")))),
            "An earlier mod with the used value",
            "placement: b < c"
        );
        Expect(OnBox(Mod("a", File(Box, Fixed("1"))), Mod("b", File(Box, "\"active\":false"))), "Different settings");
        var notices = new Notices();
        new PatchRuntime(
            new PatchEngine(UnderlyingModTests.BoxScene().Scene),
            new TestDiagnostics(),
            "0.6.0",
            "game"
        ).ApplyLoaded(new[] { Mod("first", File(Box, Fixed("1"))), Mod("second", File(Box, Fixed("2"))) }, notices);
        var overlap = notices.Rows.Single().Overlaps.Single();
        Assert(
            (overlap.Value, overlap.Unused.Name, overlap.Used.Name) == ("placement", "first", "second"),
            "The notice names the value, both mods and the mod whose value is used: " + notices.Rows.Single().Message
        );
    }

    static void ARequiredModGivesNoNotice()
    {
        LoadedMod First() => Mod("a", File(Box, Fixed("1")));
        Expect(OnBox(First(), Mod("b", File(Box, Fixed("2")), "a")), "A direct requirement");
        Expect(
            Overlaps(
                UnderlyingModTests.BoxScene().Scene,
                new[] { First(), Mod("b", File(Box, Fixed("2")), "between") },
                id =>
                    id == "b" ? Between
                    : id == "between" ? Both
                    : Array.Empty<string>()
            ),
            "A requirement through a mod without a scene patch file"
        );
        Expect(
            OnBox(First(), Mod("b", File(Box, Fixed("2")), "a"), Mod("c", File(Box, Fixed("3")))),
            "A mod that no one requires",
            "placement: b < c"
        );
        Expect(
            OnBox(First(), Mod("b", File(Box, Fixed("2"))), Mod("c", File(Box, Fixed("3")), "a")),
            "Only one of two mods is required",
            "placement: b < c"
        );
    }

    static void APackWithoutReadableRequirementsKeepsTheNotices()
    {
        var packs = new Dictionary<string, Func<string?[]?>>
        {
            ["no dependencies"] = () => null,
            ["unreadable"] = () => throw new InvalidOperationException("pack injected"),
            ["a"] = () => null,
            ["b"] = () => new[] { "between >=1.0", null },
            ["between"] = () => new[] { "a" },
            ["c"] = () => null,
        };
        Expect(
            Overlaps(
                UnderlyingModTests.BoxScene().Scene,
                Three.Select((id, i) => Mod(id, File(Box, Fixed(UnderlyingModTests.Text(i + 1))))),
                LoadedMod.Requirements(() => packs, pack => pack.Key, pack => pack.Value())
            ),
            "Packs without readable requirements",
            "placement: b < c"
        );
    }

    static void OnlyAppliedValuesOfTheSameObjectOverlap()
    {
        var other = new TargetIdentity("s", "q", "c");
        Expect(OnBox(Mod("a", File(Box, Fixed("1"))), Mod("b", File(other, Fixed("2")))), "Different objects");
        Expect(
            OnBox(
                Mod("a", File(Box, Fixed("1"))),
                Mod("b", File(Box, FollowingPlacementJson(TrackNodeAnchor("Ngone"), "[0,0,0]", "[0,0,0,1]")))
            ),
            "A later modification that isn't applied"
        );
        Expect(
            OnBox(
                Mod("a", File(Box, FollowingPlacementJson(TrackNodeAnchor("Ngone"), "[0,0,0]", "[0,0,0,1]"))),
                Mod("b", File(Box, Fixed("1")))
            ),
            "An earlier modification that isn't applied"
        );
        var twice = Doc(
            "\"m\":{\"target\":"
                + LayeredMap.TargetJson(Box)
                + ","
                + Fixed("1")
                + ",\"dependsOn\":[]},\"n\":{\"target\":"
                + LayeredMap.TargetJson(Box)
                + ","
                + Fixed("2")
                + ",\"dependsOn\":[\"m\"]}"
        );
        Expect(OnBox(Mod("a", twice)), "Two modifications of one mod");
        Expect(OnBox(Mod("a", twice), Mod("b", File(Box, Fixed("2")))), "The last value of a mod counts");
    }
}
