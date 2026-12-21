// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core.PatchFiles;

public sealed class ModificationEntry
{
    readonly string id;
    readonly JObject content;

    internal ModificationEntry(string id, JObject content)
    {
        this.id = id;
        this.content = (JObject)content.DeepClone();
    }

    internal bool HeldBy(JObject modifications) =>
        modifications[id] is JObject now && PreservingJson.SameModification(now, content);
}
