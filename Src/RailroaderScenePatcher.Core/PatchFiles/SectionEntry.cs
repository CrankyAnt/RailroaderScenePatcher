// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles;

internal sealed class EntrySection
{
    internal static readonly EntrySection NativeObjects =
            new(
                name: "nativeObjects",
                mark: "removed",
                otherMembers: new[] { MilestoneLink.Member, LinkVariants.Member },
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
    ObjectVariants? links = null,
    IReadOnlyList<ModFeature>? mark = null,
    string? error = null,
    LastDecides? decided = null
)
{
    internal EntrySection Section { get; } = section;
    internal string Name { get; } = name;
    internal string Key => Section.Key(Name);
    internal JToken Source { get; } = source;
    internal ObjectVariants Links { get; } = links ?? LinkVariants.None(name);
    internal MilestoneLink? Link { get; } = PatchEngine.LinkIn(links?.Shown);
    internal bool HasLink => Links.Values.Any(value => value[MilestoneLink.Member] != null);
    internal bool Marked => mark != null;
    internal IReadOnlyList<ModFeature> MarkModFeatures { get; } = mark ?? Array.Empty<ModFeature>();
    internal bool NamesModFeatures => MarkModFeatures.Count != 0 || Links.NamesModFeatures;
    internal string? Error { get; } = error;
    internal LastDecides? Decided { get; } = decided;

    internal SectionEntry Showing(IReadOnlyList<ModFeature> chosen) =>
        new(Section, Name, Source, Links.ShowingAs(chosen), mark, Error);

    internal SectionEntry With(ModFeaturesOn on) =>
        new(
            Section,
            Name,
            Source,
            ObjectVariants.Of(Name, Links.Applied(on)),
            on.Applies(MarkModFeatures) ? mark : null,
            Error,
            Links.DecidedByLast(on)
        );
}

internal static class LinkVariants
{
    internal const string Member = "variants";

    internal static ObjectVariants None(string native) => ObjectVariants.Of(native, (JObject?)null);

    internal static ObjectVariants Edited(ObjectVariants links, MilestoneLink? link)
    {
        var value = links.Shown is { } shown ? PreservingJson.Copy(shown) : new JObject();
        if (link == null)
            value.Remove(MilestoneLink.Member);
        else
            value[MilestoneLink.Member] = link.ToJson();
        return PreservingJson.SameValue(links.Shown, value)
            ? links
            : links.Edited(PatchEditingSession.Empty(value) ? null : value);
    }

    internal static void Write(JObject entry, ObjectVariants links)
    {
        entry.Remove(MilestoneLink.Member);
        entry.Remove(Member);
        var named = new JArray();
        foreach (var value in links.Values.Select(value => PreservingJson.Copy(value)))
            if (value[ModFeature.Member] != null)
                named.Add(value);
            else if (value[MilestoneLink.Member] is { } link)
                entry[MilestoneLink.Member] = link;
        if (named.Count != 0)
            entry[Member] = named;
    }
}
