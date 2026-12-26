// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core.PatchFiles;

public sealed class ModificationEntry
{
    readonly string id;
    readonly JToken content;
    readonly bool native;

    internal ModificationEntry(string id, JToken content, bool native = false)
    {
        this.id = id;
        this.content = content.DeepClone();
        this.native = native;
    }

    internal bool HeldBy(ScenePatchFile file) =>
        (native ? file.Native(id) : file.Modifications[id]) is { } now && PreservingJson.SameModification(now, content);
}
