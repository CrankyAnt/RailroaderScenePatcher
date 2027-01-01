// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.PatchFiles;

internal sealed class EntrySection
{
    internal static readonly EntrySection NativeObjects =
            new(
                name: "nativeObjects",
                mark: "removed",
                otherMembers: new[] { MilestoneLink.Member },
                subject: "Map Editor object",
                keyedBy: "name",
                expected: "\"nativeObjects\": { \"<Map Editor object name>\": { \"milestoneLink\": { ... } } }, or \"removed\": true instead of the link"
            ),
        Milestones =
            new(
                name: "milestones",
                mark: "completed",
                otherMembers: Array.Empty<string>(),
                subject: "milestone",
                keyedBy: "ID",
                expected: "\"milestones\": { \"<milestone ID>\": { \"completed\": true } }"
            );

    internal static readonly IReadOnlyList<EntrySection> All = new[] { NativeObjects, Milestones };

    EntrySection(string name, string mark, string[] otherMembers, string subject, string keyedBy, string expected)
    {
        Name = name;
        Mark = mark;
        Members = otherMembers.Append(mark).ToArray();
        Subject = subject;
        Unreadable = "Set " + name + " to a JSON object keyed by " + subject + " " + keyedBy + ".";
        Expected = expected;
    }

    internal string Name { get; }
    internal string Mark { get; }
    internal string[] Members { get; }
    internal string Subject { get; }
    internal string Unreadable { get; }
    internal string Expected { get; }

    internal string Key(string entry) => Name + "/" + entry;
}

internal sealed class SectionEntry(
    EntrySection section,
    string name,
    JToken source,
    MilestoneLink? link = null,
    IReadOnlyList<ModFeature>? mark = null,
    string? error = null
)
{
    internal EntrySection Section { get; } = section;
    internal string Name { get; } = name;
    internal string Key => Section.Key(Name);
    internal JToken Source { get; } = source;
    internal MilestoneLink? Link { get; } = link;
    internal bool Marked => mark != null;
    internal IReadOnlyList<ModFeature> MarkModFeatures { get; } = mark ?? Array.Empty<ModFeature>();
    internal string? Error { get; } = error;

    internal SectionEntry WithoutMark() => new(Section, Name, Source, Link, error: Error);
}
