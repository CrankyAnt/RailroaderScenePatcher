// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles;

public sealed class LoadedMod
{
    public const string PatcherId = "crankyant/scene-patcher";
    const string Unreadable = "Cannot read scene patch file";
    readonly Lazy<ScenePatchFileReading> reading;
    ApplyingPatches? applying;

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
        reading = new Lazy<ScenePatchFileReading>(() => ScenePatchFile.Load(json ?? ""));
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

    internal string? SettingsProblem { get; private set; }

    internal bool Reads(
        [NotNullWhen(true)] out ApplyingPatches? patches,
        [NotNullWhen(false)] out UnreadableScenePatchFile? unreadable
    )
    {
        patches = reading.Value.IsRead(out var file, out unreadable)
            ? applying ??= ApplyingPatches.AsShown(file)
            : null;
        return patches != null;
    }

    public LoadedMod Following(Func<ModFeaturesOn> modFeaturesOn)
    {
        if (EditTarget || !Applicable || !reading.Value.IsRead(out var file, out _) || !file.NamesModFeatures)
            return this;
        var on = modFeaturesOn();
        return new LoadedMod(Source, Json, Dependencies)
        {
            applying = ApplyingPatches.With(file, on),
            SettingsProblem = on.Problem,
        };
    }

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
            var dependencies = DependencyMetadata.RequiredEntries(metadata).Select(entry => entry.Text);
            var source = new PatchSource(
                identifier,
                Text(metadata, "name") ?? identifier,
                Text(metadata, "version"),
                Text(metadata, "author"),
                Text(metadata, "website"),
                underlying
            );
            return new LoadedMod(source, json, RequiredIds(dependencies), editTarget);
        }
        catch (Exception e) when (!(e is OutOfMemoryException))
        {
            if (editTarget && info != null)
                PatcherLog.Debug(() => "Reading the edited mod's Info.json: " + PatcherLog.Reason(e));
            return new LoadedMod(
                new PatchSource(identifier, identifier, null, underlying: underlying),
                json,
                null,
                editTarget,
                editTarget
                    ? null
                    : "Couldn't read the scene patch file or the supplying mod's details: " + e.GetType().Name
            );
        }
    }

    public static IEnumerable<string> RequiredIds(IEnumerable<string?>? required) =>
        (required ?? Enumerable.Empty<string?>()).OfType<string>().Select(DependencyMetadata.ModId).OfType<string>();

    public static Func<string, IEnumerable<string>> Requirements<TPack>(
        Func<IEnumerable<TPack>> packs,
        Func<TPack, string> identifier,
        Func<TPack, IEnumerable<string?>?> required
    )
    {
        var read = new Lazy<ILookup<string, string>>(() =>
            packs().SelectMany(ReadPack).ToLookup(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
        );
        return id => read.Value[id];

        IReadOnlyList<KeyValuePair<string, string>> ReadPack(TPack pack)
        {
            try
            {
                var id = identifier(pack);
                return RequiredIds(required(pack))
                    .Select(requirement => new KeyValuePair<string, string>(id, requirement))
                    .ToArray();
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                PatcherLog.Debug("Couldn't read the requirements of a loaded mod: " + PatcherLog.Reason(e));
                return Array.Empty<KeyValuePair<string, string>>();
            }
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
    public ReportableText? PresentationError { get; internal set; }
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
            PatcherLog.Warning(warning.Value.Shown);
        var maps = mapIds ?? Array.Empty<string>();
        if (Mod.SettingsProblem is { } problem && Mod.Applicable && !ForOtherMap(maps))
            PatcherLog.Warning(
                Name
                    + ": the changes in Data/scene-patches.json that go with mod features weren't applied, because the patcher couldn't read the settings of this mod: "
                    + Sentence(problem)
            );
        PatcherLog.Debug(() => DebugLine(maps), AttemptHeading(attempt, maps));
    }

    string Name => (Mod.Source.Name ?? Mod.Source.Identifier) + " [" + Mod.Source.Identifier + "]";

    bool ForOtherMap(IReadOnlyList<string> maps)
    {
        var map = MapId;
        return map != null && maps.Count != 0 && !maps.Contains(map, StringComparer.Ordinal);
    }

    public ReportableText? Warning(IReadOnlyList<string>? mapIds)
    {
        var maps = mapIds ?? Array.Empty<string>();
        ReportableText WithAdvice(string text) =>
            Mod.Source.Underlying
                ? text + " " + PatchSource.UnderlyingFailure
                : new ReportableText(text, ReportTo.ModAuthor);
        if (Result == null)
        {
            if (Mod.Error != null)
                return WithAdvice(Name + ": Data/scene-patches.json wasn't applied: " + Sentence(Mod.Error));
            if (!Mod.Applicable)
                return WithAdvice(
                    Name
                        + ": Data/scene-patches.json wasn't applied because Info.json doesn't list "
                        + LoadedMod.PatcherId
                        + " under dependencies.required."
                );
            return null;
        }
        if (Result.Error != null)
        {
            if (!Result.MapEditorOnly || Result.NotApplicable != null || ForOtherMap(maps))
                return null;
            return WithAdvice(Name + ": Data/scene-patches.json wasn't applied: " + Sentence(Result.Error));
        }
        var unsupported = (Result.Outcomes ?? new Dictionary<string, Outcome>())
            .Where(o => !o.Value.Applied && o.Value.MapEditorOnly)
            .ToArray();
        if (unsupported.Length == 0)
            return null;
        string Reason(Outcome outcome) => ScenePatchFile.WithoutFinalPeriod(outcome.Error);
        return new ReportableText(
            Name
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
                + ".",
            ReportTo.PatcherAuthor
        );
    }

    static string Sentence(string text)
    {
        text = (text ?? "").Trim();
        return text.EndsWith(".", StringComparison.Ordinal) ? text : text + ".";
    }

    public static string AttemptLabel(int attempt, IReadOnlyList<string>? mapIds) =>
        "load attempt " + attempt + ", map " + (mapIds == null || mapIds.Count == 0 ? "unknown" : mapIds[0]);

    static string AttemptHeading(int attempt, IReadOnlyList<string> maps) =>
        AttemptLabel(attempt, maps) + " (layers " + (maps.Count < 2 ? "none" : String.Join(", ", maps.Skip(1))) + ")";

    string DebugLine(IReadOnlyList<string> maps)
    {
        var source = Mod.Source;
        var start = (source.Name ?? source.Identifier) + " [" + source.Identifier + "] scene patch file";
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

public enum ModValue
{
    Activity,
    Placement,
    TrackBinding,
    PadLength,
    BellSound,
    ConstructionSegments,
    MilestoneLink,
    StarterTrackLocation,
    StartDerailed,
    DetectionCircuit,
}

public sealed class ModValueOverlap
{
    internal ModValueOverlap(ModValue value, CircuitKey? circuit, PatchSource unused, PatchSource used)
    {
        Value = value;
        Circuit = circuit;
        Unused = unused;
        Used = used;
    }

    public ModValue Value { get; }
    public CircuitKey? Circuit { get; }
    public PatchSource Unused { get; }
    public PatchSource Used { get; }
}

public sealed class OverlapNotice
{
    internal OverlapNotice(string key, TargetIdentity target, IReadOnlyList<ModValueOverlap> overlaps)
    {
        Key = key;
        Target = target;
        Overlaps = overlaps;
        Message =
            "Mods set different values for "
            + target.Label
            + ". "
            + String.Join(
                " ",
                overlaps.Select(overlap =>
                    Name(overlap.Unused)
                    + " and "
                    + Name(overlap.Used)
                    + " both set its "
                    + Name(overlap.Value, overlap.Circuit)
                    + ". The patcher uses the value from "
                    + Name(overlap.Used)
                    + "."
                )
            );
    }

    static string Name(ModValue value, CircuitKey? circuit) =>
        value switch
        {
            ModValue.Activity => "activity",
            ModValue.Placement => "placement",
            ModValue.TrackBinding => "track binding",
            ModValue.PadLength => "pad length",
            ModValue.BellSound => "bell sound",
            ModValue.ConstructionSegments => "construction segments",
            ModValue.MilestoneLink => "milestone link",
            ModValue.StarterTrackLocation => "track location",
            ModValue.StartDerailed => "Start derailed setting",
            _ => "detection circuit " + circuit?.Id,
        };

    static string Name(PatchSource source) => (source.Name ?? source.Identifier) + " [" + source.Identifier + "]";

    public string Key { get; }
    public TargetIdentity Target { get; }
    public IReadOnlyList<ModValueOverlap> Overlaps { get; }
    public string Message { get; }
}
