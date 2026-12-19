// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using RailroaderScenePatcher.Core.Scene;

namespace RailroaderScenePatcher.Core.Editing;

internal sealed class LastReadScenePatchFiles
{
    Dictionary<string, KeyValuePair<string?, string?>>? baseline;
    internal bool Stale { get; private set; } = true;
    internal bool ShownOutdated { get; private set; }

    internal void Reset()
    {
        baseline = null;
        Stale = true;
        ShownOutdated = false;
    }

    internal void Read(IEnumerable<LoadedMod> scenePatchFiles)
    {
        baseline = Copy(scenePatchFiles);
        Stale = false;
        ShownOutdated = false;
    }

    internal void Shown()
    {
        ShownOutdated = false;
    }

    internal void Edited()
    {
        if (baseline != null)
            ShownOutdated = true;
    }

    internal void Compare(IEnumerable<LoadedMod> scenePatchFiles)
    {
        if (baseline == null)
        {
            Stale = true;
            return;
        }
        var current = Copy(scenePatchFiles);
        if (current.Count != baseline.Count)
        {
            Stale = true;
            return;
        }
        foreach (var mod in current)
        {
            if (
                !baseline.TryGetValue(mod.Key, out var known)
                || known.Value != mod.Value.Value
                || !ScenePatchFile.SameContent(known.Key, mod.Value.Key)
            )
            {
                Stale = true;
                return;
            }
            if (!ReferenceEquals(known.Key, mod.Value.Key))
                baseline[mod.Key] = mod.Value;
        }
    }

    internal void Unreadable()
    {
        Stale = true;
    }

    internal void Written(string? mod, string? text)
    {
        if (baseline == null || mod is not { Length: > 0 } written)
            return;
        if (text == null)
            baseline.Remove(written);
        else
            baseline[written] = new KeyValuePair<string?, string?>(text, null);
        Edited();
    }

    internal string SessionDetails(SceneInventory inventory, string? editedMod, string? editedJson)
    {
        if (baseline == null)
            return "";
        var lines = new List<string>();
        if (editedMod is { Length: > 0 } edited)
            AddLines(lines, inventory, edited, editedJson, null);
        foreach (var mod in baseline)
            if (mod.Key != editedMod)
                AddLines(lines, inventory, mod.Key, mod.Value.Key, mod.Value.Value);
        return String.Join("\n", lines);
    }

    static void AddLines(List<string> lines, SceneInventory inventory, string mod, string? json, string? error)
    {
        if (error != null)
        {
            lines.Add(mod + ": " + error);
            return;
        }
        foreach (var item in inventory.InspectScenePatchFile(json))
        {
            if (item.Id == null)
            {
                lines.Add(mod + ": " + String.Join("; ", item.Problems));
                continue;
            }
            var summary =
                mod + "/" + item.Id + ": matches " + item.MatchCount + (item.MatchCount == 1 ? " object" : " objects");
            var dependencies =
                item.Dependencies.Count == 0 ? null : "depends on " + String.Join(", ", item.Dependencies);
            lines.Add(
                String.Join(
                    "; ",
                    new[] { summary, dependencies }.Concat(item.Problems).Where(f => !String.IsNullOrEmpty(f))
                )
            );
        }
    }

    static Dictionary<string, KeyValuePair<string?, string?>> Copy(IEnumerable<LoadedMod> scenePatchFiles)
    {
        var copy = new Dictionary<string, KeyValuePair<string?, string?>>(StringComparer.Ordinal);
        foreach (var mod in scenePatchFiles)
            copy[mod.Source.Identifier] = new KeyValuePair<string?, string?>(mod.Json, mod.Error);
        return copy;
    }
}
