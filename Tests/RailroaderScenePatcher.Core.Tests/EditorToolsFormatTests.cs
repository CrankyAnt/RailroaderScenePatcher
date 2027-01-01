// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Runtime;

static class EditorToolsFormatTests
{
    const string Prefix = "seado.rr-world-setup/";
    const string Signs = Prefix + "signs-v1",
        Buildings = Prefix + "structures-v1",
        Poles = Prefix + "lights-v1";

    public static void Run()
    {
        AStoredListIsReadByItsVersionAndKind();
        OneEditIsRemovedFromAStoredList();
        TheRemovedObjectsAreReadByTheirVersion();
        OneRemovalIsTakenFromTheList();
        AnObjectIsFoundByTheIdOfItsRemoval();
        Console.WriteLine("PASS: stored lists of RR Editor Tools");
    }

    static string Sign(string id, double x = 1, string more = "") =>
        "{\"Id\":\"" + id + "\",\"X\":" + x + ",\"Y\":2,\"Z\":3,\"Qx\":0,\"Qy\":1,\"Qz\":0,\"Qw\":0" + more + "}";

    static string Pole(string id, int yaw, string more = "") =>
        "{\"Id\":\"" + id + "\",\"Source\":\"" + id + "\",\"X\":1,\"Y\":2,\"Z\":3,\"Yaw\":" + yaw + more + "}";

    static string List(string version, params string[] edits) =>
        "{" + version + "\"Edits\":[" + String.Join(",", edits) + "]}";

    static string Stored(params (string Key, string Value)[] sections) =>
        "{" + String.Join(",", sections.Select(section => "\"" + section.Key + "\":" + section.Value)) + "}";

    static string Text(IEnumerable<double> values) =>
        String.Join(" ", values.Select(value => Math.Round(value, 4).ToString(CultureInfo.InvariantCulture)));

    static string Text(EditorToolsEntry entry) =>
        entry.Id
        + ": "
        + Text(entry.Placement.Position)
        + ", "
        + Text(entry.Placement.Rotation)
        + (entry.Active is { } active ? (active ? ", shown" : ", hidden") : "");

    static void AStoredListIsReadByItsVersionAndKind()
    {
        const string one = "\"Version\":1,";
        const string placed = "a: 1 2 3, 0 1 0 0";
        foreach (
            var (what, stored, kind, supported, entries) in new (string, string, EditorToolsKind, bool?, string[]?)[]
            {
                ("a sign", Stored((Signs, List(one, Sign("a")))), EditorToolsKind.Sign, true, [placed]),
                ("a building", Stored((Buildings, List(one, Sign("a")))), EditorToolsKind.Structure, true, [placed]),
                ("a layer without Version", Stored((Signs, List("", Sign("a")))), EditorToolsKind.Sign, null, [placed]),
                ("a layer without edits", Stored((Signs, "{\"Version\":1}")), EditorToolsKind.Sign, true, null),
                ("a removed layer", Stored((Signs, "null")), EditorToolsKind.Sign, true, []),
                (
                    "other members",
                    Stored(
                        (Prefix + "roads-v1", "[1]"),
                        (Signs, List("\"New\":2," + one, Sign("a", 1, ",\"New\":[]")))
                    ),
                    EditorToolsKind.Sign,
                    true,
                    [placed]
                ),
                (
                    "light poles",
                    Stored(
                        (
                            Poles,
                            List(
                                one,
                                Pole("turned", 90, ",\"Added\":false,\"Hidden\":false"),
                                Pole("hidden", 180, ",\"Hidden\":true"),
                                Pole("added", 0, ",\"Added\":true")
                            )
                        )
                    ),
                    EditorToolsKind.LightPole,
                    true,
                    ["turned: 1 2 3, 0 0.7071 0 0.7071, shown", "hidden: 1 2 3, 0 1 0 0, hidden"]
                ),
                ("version 2 in the list", Stored((Signs, List("\"Version\":2,"))), EditorToolsKind.Sign, false, null),
                ("a version as text", Stored((Signs, List("\"Version\":\"1\","))), EditorToolsKind.Sign, false, null),
                ("version 2 in the key", Stored((Prefix + "signs-v2", List(one))), EditorToolsKind.Sign, false, null),
                (
                    "version 2 beside version 1",
                    Stored((Signs, List(one)), (Prefix + "signs-v2", List(one))),
                    EditorToolsKind.Sign,
                    false,
                    null
                ),
                (
                    "version 1 beside version 2",
                    Stored((Prefix + "signs-v2", List(one)), (Signs, List(one))),
                    EditorToolsKind.Sign,
                    false,
                    null
                ),
                ("an ID twice", Stored((Signs, List(one, Sign("a"), Sign("a")))), EditorToolsKind.Sign, false, null),
                ("no ID", Stored((Signs, List(one, "{\"Qw\":1}"))), EditorToolsKind.Sign, false, null),
                ("no rotation", Stored((Signs, List(one, "{\"Id\":\"a\"}"))), EditorToolsKind.Sign, false, null),
                ("another type", Stored((Signs, "[]")), EditorToolsKind.Sign, false, null),
            }
        )
        {
            var sections = Read(stored, readable: true);
            Assert(sections.Keys.SequenceEqual(new[] { kind }), what + ": " + String.Join(", ", sections.Keys));
            var section = sections[kind];
            Assert(section.Supported == supported, what + ": supported is " + section.Supported);
            var read = section.Entries?.Select(Text).ToArray();
            Assert(
                supported == false || (read == null ? entries == null : entries != null && read.SequenceEqual(entries)),
                what + ": " + (read == null ? "no list" : String.Join("; ", read))
            );
        }
        Assert(
            Read(Stored((Signs, List(one, Sign("a")))), readable: false)[EditorToolsKind.Sign].Supported == false,
            "A kind that the patcher can't follow"
        );
    }

    static Dictionary<EditorToolsKind, EditorToolsSection> Read(string stored, bool readable, bool composed = false) =>
        EditorToolsFormat.Read(
            JObject.Parse(stored).Properties().Select(item => new KeyValuePair<string, JToken>(item.Name, item.Value)),
            _ => readable,
            composed
        );

    static void OneEditIsRemovedFromAStoredList()
    {
        const string more = "\"Version\":1,\"New\":{\"Id\":\"a\"},";
        var hidden = Pole("a", 90, ",\"Hidden\":true");
        var added = Pole("b", 0, ",\"Added\":true,\"New\":[1]");
        foreach (
            var (what, stored, rest) in new[]
            {
                (
                    "a sign",
                    List(more, Sign("b", 4, ",\"New\":2"), Sign("a"), Sign("c")),
                    List(more, Sign("b", 4, ",\"New\":2"), Sign("c"))
                ),
                ("a pole", List("", added, hidden), List("", added)),
                ("the only edit", List(more, Sign("a")), List(more)),
                ("an unknown edit", List(more, Sign("b")), null),
                ("an ID twice", List(more, Sign("a"), Sign("a", 4)), null),
                ("no list", "{\"Version\":1}", null),
            }
        )
        {
            var section = JObject.Parse(stored);
            JToken? result = null;
            try
            {
                result = EditorToolsFormat.Without(EditorToolsKind.Sign, section, "a");
            }
            catch (InvalidOperationException) { }
            Assert(
                rest == null ? result == null : JToken.DeepEquals(result, JObject.Parse(rest)),
                what + ": " + result
            );
            Assert(JToken.DeepEquals(section, JObject.Parse(stored)), what + ": the stored list itself doesn't change");
        }
    }

    const string Removed = "rex.rrtools/removed-scenery-v1";

    static string Items(string items, string version = "\"version\":1,") => "{" + version + "\"items\":" + items + "}";

    static void TheRemovedObjectsAreReadByTheirVersion()
    {
        const string pole = "{\"pole:a\":{\"name\":\"Light pole\"}}";
        foreach (
            var (what, stored, composed, supported, removed, replaces) in new (
                string,
                string,
                bool,
                bool?,
                string?,
                bool
            )[]
            {
                ("a removal", Stored((Removed, Items(pole))), false, true, "pole:a=Light pole", false),
                ("the composed list", Stored((Removed, Items(pole))), true, true, "pole:a=Light pole", true),
                (
                    "a layer without version",
                    Stored((Removed, Items(pole, ""))),
                    false,
                    null,
                    "pole:a=Light pole",
                    false
                ),
                (
                    "a removal that a layer ends",
                    Stored((Removed, Items("{\"pole:a\":null}", ""))),
                    false,
                    null,
                    "pole:a=",
                    false
                ),
                ("a layer without items", Stored((Removed, "{\"new\":1}")), false, null, "", false),
                ("a removed layer", Stored((Removed, "null")), false, true, "", true),
                ("a composed list without items", Stored((Removed, "{\"version\":1}")), true, false, null, false),
                ("version 2", Stored((Removed, Items(pole, "\"version\":2,"))), false, false, null, false),
                ("a version as text", Stored((Removed, Items(pole, "\"version\":\"1\","))), false, false, null, false),
                (
                    "version 2 in the key",
                    Stored(("rex.rrtools/removed-scenery-v2", Items(pole))),
                    false,
                    false,
                    null,
                    false
                ),
                ("a list as items", Stored((Removed, Items("[]"))), false, false, null, false),
                ("a removal without a name", Stored((Removed, Items("{\"pole:a\":{}}"))), false, false, null, false),
                ("a removal of another type", Stored((Removed, Items("{\"pole:a\":true}"))), false, false, null, false),
                ("another type", Stored((Removed, "[]")), false, false, null, false),
            }
        )
        {
            var section = Read(stored, readable: true, composed)[EditorToolsKind.Removed];
            Assert(section.Supported == supported, what + ": supported is " + section.Supported);
            var read =
                section.Removals == null
                    ? null
                    : String.Join(", ", section.Removals.Names.Select(item => item.Key + "=" + item.Value));
            Assert(supported == false || read == removed, what + ": " + read);
            Assert(supported == false || section.Removals?.Replaces == replaces, what + ": replaces the layers below");
        }
    }

    static void OneRemovalIsTakenFromTheList()
    {
        const string rest = "\"sign:b\":{\"name\":\"Sign\",\"new\":2}";
        var section = JObject.Parse(
            Items("{" + rest + ",\"pole:a\":{\"name\":\"Light pole\"}}", "\"version\":1,\"new\":[1],")
        );
        var before = section.DeepClone();
        Assert(
            JToken.DeepEquals(
                EditorToolsFormat.Without(EditorToolsKind.Removed, section, "pole:a"),
                JObject.Parse(Items("{" + rest + "}", "\"version\":1,\"new\":[1],"))
            ),
            "Only the one removal is gone"
        );
        Assert(JToken.DeepEquals(section, before), "The stored list itself doesn't change");
        foreach (var stored in new[] { section, JObject.Parse("{\"version\":1}") })
        {
            var refused = false;
            try
            {
                _ = EditorToolsFormat.Without(EditorToolsKind.Removed, stored, "pole:c");
            }
            catch (InvalidOperationException)
            {
                refused = true;
            }
            Assert(refused, "A removal that isn't listed is refused");
        }
    }

    static void AnObjectIsFoundByTheIdOfItsRemoval()
    {
        var ids = EditorToolsFormat
            .RemovalIds(kind =>
                kind switch
                {
                    EditorToolsKind.Sign => "managed:a",
                    EditorToolsKind.Structure => "scene:World/b[0]",
                    _ => "World/b",
                }
            )
            .ToArray();
        Assert(
            ids.SequenceEqual(
                new[] { "sign:managed:a", "pole:World/b", "structure:scene:World/b[0]", "decor:World/b[0]" }
            ),
            String.Join(", ", ids)
        );
        Assert(!EditorToolsFormat.RemovalIds(_ => null).Any(), "An object without an ID");
    }
}
