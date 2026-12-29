// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.PatchFiles;

public sealed class ModificationEntry
{
    readonly string id;
    readonly JToken content;
    readonly EntrySection? section;

    internal ModificationEntry(string id, JToken content, EntrySection? section = null)
    {
        this.id = id;
        this.content = content.DeepClone();
        this.section = section;
    }

    internal bool HeldBy(ScenePatchFile file) =>
        (section == null ? file.Modifications[id] : file.Entry(section, id)) is { } now
        && PreservingJson.SameModification(now, content);
}
