// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles;

public sealed class LoadedMod
{
    public const string PatcherId = "crankyant/scene-patcher";
    const string Unreadable = "Cannot read scene patch file";
    static readonly char[] VersionSeparator = { ' ' };

    public LoadedMod(
        PatchSource source,
        string? json,
        IEnumerable<string?>? dependencies,
        bool editTarget = false,
        string? error = null
    )
    {
        Source = source ?? throw new ArgumentNullException(nameof(source));
        Json = json;
        EditTarget = editTarget;
        Error = error ?? (json == null ? Unreadable : null);
        Dependencies = (dependencies ?? Enumerable.Empty<string?>())
            .OfType<string>()
            .Where(d => !String.IsNullOrWhiteSpace(d))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    public PatchSource Source { get; }
    public string? Json { get; }
    public IReadOnlyList<string> Dependencies { get; }
    public bool EditTarget { get; }
    public string? Error { get; }
    public bool DeclaresPatcher => Dependencies.Contains(PatcherId, StringComparer.Ordinal);

    [MemberNotNullWhen(true, nameof(Json))]
    public bool Applicable => Error == null && Json != null && (EditTarget || DeclaresPatcher);

    public static LoadedMod Read(
        string identifier,
        string? info,
        string? json,
        bool editTarget = false,
        bool underlying = false
    )
    {
        if (String.IsNullOrWhiteSpace(identifier))
            throw new ArgumentException("A loaded mod needs its identifier", nameof(identifier));
        try
        {
            var metadata = JObject.Parse(info ?? throw new ArgumentNullException(nameof(info)));
            var required = metadata["dependencies"]?["required"] as JArray;
            var dependencies = required
                ?.Where(d => d.Type == JTokenType.String)
                .Select(d => (string?)d)
                .OfType<string>()
                .Select(d => d.Split(VersionSeparator, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault())
                ?? Enumerable.Empty<string?>();
            var source = new PatchSource(
                identifier,
                Text(metadata, "name") ?? identifier,
                Text(metadata, "version"),
                Text(metadata, "author"),
                Text(metadata, "website"),
                underlying
            );
            return new LoadedMod(source, json, dependencies, editTarget);
        }
        catch (Exception e) when (!(e is OutOfMemoryException))
        {
            return new LoadedMod(
                new PatchSource(identifier, identifier, null, underlying: underlying),
                json,
                null,
                editTarget,
                "Couldn't read the scene patch file or the supplying mod's details: " + e.GetType().Name
            );
        }
    }

    static string? Text(JObject obj, string name) => obj[name]?.Type == JTokenType.String ? (string?)obj[name] : null;
}

public sealed class LoadedScenePatchFile
{
    internal LoadedScenePatchFile(LoadedMod mod)
    {
        Mod = mod;
    }

    public LoadedMod Mod { get; }
    public ScenePatchFileResult? Result { get; internal set; }
    public string? Skipped { get; internal set; }
    public string? PresentationError { get; internal set; }
    public string? MapId
    {
        get
        {
            try
            {
                return Mod.Json == null || ScenePatchFile.FormatProblem(Mod.Json) != null
                    ? null
                    : (string?)JObject.Parse(Mod.Json)["sourceMap"]?["mapId"];
            }
            catch
            {
                return null;
            }
        }
    }

    public void WriteLog(int attempt, IReadOnlyList<string>? mapIds)
    {
        var warning = Warning(mapIds);
        if (warning != null)
            PatcherLog.Warning(warning);
        PatcherLog.Debug(() => DebugLine(attempt, mapIds));
    }

    bool ForOtherMap(IReadOnlyList<string> maps)
    {
        var map = MapId;
        return map != null && maps.Count != 0 && !maps.Contains(map, StringComparer.Ordinal);
    }

    public string? Warning(IReadOnlyList<string>? mapIds)
    {
        var maps = mapIds ?? Array.Empty<string>();
        var name = (Mod.Source.Name ?? Mod.Source.Identifier) + " [" + Mod.Source.Identifier + "]";
        var advice = " " + (Mod.Source.Underlying ? PatchSource.UnderlyingFailure : PatcherLog.ReportToModAuthor);
        if (Result == null)
        {
            if (Mod.Error != null)
                return name + ": Data/scene-patches.json wasn't applied: " + Sentence(Mod.Error) + advice;
            if (!Mod.Applicable)
                return name
                    + ": Data/scene-patches.json wasn't applied because Info.json doesn't list "
                    + LoadedMod.PatcherId
                    + " under dependencies.required."
                    + advice;
            return null;
        }
        if (Result.Error != null)
        {
            if (!Result.MapEditorOnly || Result.NotApplicable != null || ForOtherMap(maps))
                return null;
            return name + ": Data/scene-patches.json wasn't applied: " + Sentence(Result.Error) + advice;
        }
        var unsupported = (Result.Outcomes ?? new Dictionary<string, Outcome>())
            .Where(o => !o.Value.Applied && o.Value.MapEditorOnly)
            .ToArray();
        if (unsupported.Length == 0)
            return null;
        string Reason(Outcome outcome) => ScenePatchFile.WithoutFinalPeriod(outcome.Error);
        return name
            + ": "
            + (
                unsupported.Length == 1
                    ? "Data/scene-patches.json modification "
                        + unsupported[0].Key
                        + " wasn't applied: "
                        + Reason(unsupported[0].Value)
                    : unsupported.Length
                        + " modifications in Data/scene-patches.json weren't applied: "
                        + String.Join("; ", unsupported.Select(o => o.Key + " (" + Reason(o.Value) + ")"))
            )
            + ". "
            + PatcherLog.ReportToAuthor;
    }

    static string Sentence(string text)
    {
        text = (text ?? "").Trim();
        return text.EndsWith(".", StringComparison.Ordinal) ? text : text + ".";
    }

    public static string AttemptLabel(int attempt, IReadOnlyList<string>? mapIds) =>
        "load attempt " + attempt + ", map " + (mapIds == null || mapIds.Count == 0 ? "unknown" : mapIds[0]);

    public string DebugLine(int attempt, IReadOnlyList<string>? mapIds)
    {
        var maps = mapIds ?? Array.Empty<string>();
        var source = Mod.Source;
        var start =
            AttemptLabel(attempt, maps)
            + " (layers "
            + (maps.Count < 2 ? "none" : String.Join(", ", maps.Skip(1)))
            + "): "
            + (source.Name ?? source.Identifier)
            + " ["
            + source.Identifier
            + "] scene patch file";
        var map = MapId;
        var named = start + (map == null ? "" : " for " + map);
        if (Result == null)
            return named
                + " skipped: "
                + (Skipped ?? "the patcher recorded neither an application result nor a reason for skipping the file");
        if (ForOtherMap(maps))
            return named + " skipped: not the loaded map or one of its layers";
        if (Result.Error != null)
            return named + " not applied: " + Result.Error;
        var outcomes = Result.Outcomes?.Values.ToArray() ?? Array.Empty<Outcome>();
        int failed = outcomes.Count(o => !o.Applied),
            unchanged = outcomes.Count(o => o.Applied && o.Unchanged);
        return named
            + ": "
            + (outcomes.Length - failed - unchanged)
            + " of "
            + outcomes.Length
            + " modifications applied, "
            + failed
            + " failed, "
            + unchanged
            + " unchanged";
    }
}

public interface IOverlapNotices
{
    void Notice(OverlapNotice notice);
}

public sealed class OverlapNotice
{
    internal OverlapNotice(string key, TargetIdentity target, IReadOnlyList<LoadedMod> mods)
    {
        Key = key;
        Target = target;
        Mods = mods.Select(p => p.Source).ToArray();
        var dependencies = new List<string>();
        foreach (var dependent in mods)
        foreach (var prerequisite in mods)
            if (
                !ReferenceEquals(dependent, prerequisite)
                && dependent.Dependencies.Contains(prerequisite.Source.Identifier, StringComparer.Ordinal)
            )
                dependencies.Add(Name(dependent.Source) + " declares a dependency on " + Name(prerequisite.Source));
        Dependencies = dependencies;
        Message =
            "Supplying mods "
            + String.Join(", ", Mods.Select(Name))
            + " each modify the existing target "
            + target.Label
            + ". "
            + "These changes may be incompatible. "
            + (
                dependencies.Count == 0
                    ? ""
                    : String.Join("; ", dependencies)
                        + "; a dependency does not establish that the changes are compatible. "
            )
            + "The patcher continued applying modifications in load order.";
    }

    static string Name(PatchSource source) => (source.Name ?? source.Identifier) + " [" + source.Identifier + "]";

    public string Key { get; }
    public TargetIdentity Target { get; }
    public IReadOnlyList<PatchSource> Mods { get; }
    public IReadOnlyList<string> Dependencies { get; }
    public string Message { get; }
}
