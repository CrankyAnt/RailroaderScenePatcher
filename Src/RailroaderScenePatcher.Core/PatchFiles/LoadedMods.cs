// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles {
    public sealed class LoadedMod {
        public const string PatcherId = "crankyant/scene-patcher";
        public LoadedMod(PatchSource source, string json, IEnumerable<string> dependencies, bool editTarget = false, string error = null) {
            Source = source ?? throw new ArgumentNullException(nameof(source));
            (Json, EditTarget, Error) = (json, editTarget, error);
            Dependencies = (dependencies ?? Enumerable.Empty<string>())
                .Where(d => !String.IsNullOrWhiteSpace(d))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }
        public PatchSource Source { get; }
        public string Json { get; }
        public IReadOnlyList<string> Dependencies { get; }
        // Map editor target loads before Save adds the patcher dependency.
        public bool EditTarget { get; }
        public string Error { get; }
        public bool DeclaresPatcher => Dependencies.Contains(PatcherId, StringComparer.Ordinal);
        public bool Applicable => Error == null && (EditTarget || DeclaresPatcher);
        internal string Label => $"{Source.Name ?? Source.Identifier} [{Source.Identifier}]";
        public static LoadedMod Read(string identifier, string info, string json, bool editTarget = false) {
            if (String.IsNullOrWhiteSpace(identifier)) throw new ArgumentException("A loaded mod needs its identifier", nameof(identifier));
            try {
                var metadata = JObject.Parse(info);
                // A required dependency is a mod ID, optionally followed by a version after a space.
                var dependencies = (metadata["dependencies"]?["required"] as JArray)?
                    .Where(d => d.Type == JTokenType.String)
                    .Select(d => ((string)d).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault());
                var source = new PatchSource(identifier, Text(metadata, "name") ?? identifier, Text(metadata, "version"),
                    Text(metadata, "author"), Text(metadata, "website"));
                return new LoadedMod(source, json, dependencies, editTarget, json == null ? "Cannot read scene patch file" : null);
            } catch (Exception e) when (!(e is OutOfMemoryException)) {
                return new LoadedMod(new PatchSource(identifier, identifier, null), json, null, editTarget,
                    "Couldn't read the scene patch file or the supplying mod's details: " + e.GetType().Name);
            }
        }
        static string Text(JObject obj, string name) => obj[name]?.Type == JTokenType.String ? (string)obj[name] : null;
    }
    public sealed class LoadedScenePatchFile {
        const string NotApplied = "Data/scene-patches.json wasn't applied";
        const string ReportToModAuthor = "Report this to the mod author.";
        internal LoadedScenePatchFile(LoadedMod mod) { Mod = mod; }
        public LoadedMod Mod { get; }
        public ScenePatchFileResult Result { get; internal set; }
        public string Skipped { get; internal set; }
        public string PresentationError { get; internal set; }
        // Returns null for unreadable or incompatible formatVersion so logs report the version instead of a map.
        public string MapId {
            get {
                try {
                    if (Mod.Json == null || ScenePatchFile.FormatProblem(Mod.Json) != null) return null;
                    return (string)JObject.Parse(Mod.Json)["sourceMap"]?["mapId"];
                } catch { return null; }
            }
        }
        public void WriteLog(int attempt, IReadOnlyList<string> mapIds) {
            var warning = Warning(mapIds);
            if (warning != null) PatcherLog.Warning(warning);
            PatcherLog.Debug(() => DebugLine(attempt, mapIds));
        }
        bool ForOtherMap(IReadOnlyList<string> maps) {
            var map = MapId;
            return map != null && maps.Count != 0 && !maps.Contains(map, StringComparer.Ordinal);
        }
        // Skip player-mode log warning when the Log window already shows the failure or the file targets another map.
        public string Warning(IReadOnlyList<string> mapIds) {
            var maps = mapIds ?? Array.Empty<string>();
            var name = Mod.Label;
            if (Result == null) {
                if (Mod.Error != null) return $"{name}: {NotApplied}: {Sentence(Mod.Error)} {ReportToModAuthor}";
                if (Mod.Applicable) return null;
                return $"{name}: {NotApplied} because Info.json doesn't list {LoadedMod.PatcherId} under dependencies.required. "
                    + ReportToModAuthor;
            }
            if (Result.Error != null) {
                if (!Result.MapEditorOnly || Result.NotApplicable != null || ForOtherMap(maps)) return null;
                return $"{name}: {NotApplied}: {Sentence(Result.Error)} {ReportToModAuthor}";
            }
            var unsupported = (Result.Outcomes ?? new Dictionary<string, Outcome>())
                .Where(o => !o.Value.Applied && o.Value.MapEditorOnly)
                .ToArray();
            if (unsupported.Length == 0) return null;
            var single = unsupported.Length == 1;
            var which = single
                ? $"modification {unsupported[0].Key} wasn't applied"
                : $"modifications {String.Join(", ", unsupported.Select(o => o.Key))} weren't applied";
            var reasons = String.Join("; ", unsupported.Select(o => o.Key + ": " + (o.Value.Error ?? "").TrimEnd('.')));
            return $"{name}: Data/scene-patches.json {which} because the game can't apply {(single ? "it" : "them")} in play: "
                + $"{Sentence(reasons)} {PatcherLog.ReportToAuthor}";
        }
        static string Sentence(string text) {
            text = (text ?? "").Trim();
            return text.EndsWith(".", StringComparison.Ordinal) ? text : text + ".";
        }
        public static string AttemptLabel(int attempt, IReadOnlyList<string> mapIds) =>
            $"load attempt {attempt}, map {(mapIds == null || mapIds.Count == 0 ? "unknown" : mapIds[0])}";
        public string DebugLine(int attempt, IReadOnlyList<string> mapIds) {
            var maps = mapIds ?? Array.Empty<string>();
            var layers = maps.Count < 2 ? "none" : String.Join(", ", maps.Skip(1));
            var map = MapId;
            var named = $"{AttemptLabel(attempt, maps)} (layers {layers}): {Mod.Label} scene patch file"
                + (map == null ? "" : " for " + map);
            if (Result == null)
                return named + " skipped: "
                    + (Skipped ?? "the patcher recorded neither an application result nor a reason for skipping the file");
            if (ForOtherMap(maps)) return named + " skipped: not the loaded map or one of its layers";
            if (Result.Error != null) return named + " not applied: " + Result.Error;
            var outcomes = Result.Outcomes?.Values.ToArray() ?? Array.Empty<Outcome>();
            var failed = outcomes.Count(o => !o.Applied);
            var unchanged = outcomes.Count(o => o.Applied && o.Unchanged);
            var applied = outcomes.Length - failed - unchanged;
            return $"{named}: {applied} of {outcomes.Length} modifications applied, {failed} failed, {unchanged} unchanged";
        }
    }
    public interface IOverlapNotices { void Notice(OverlapNotice notice); }
    // Informational overlap warning only; never fails or stops load-order application.
    public sealed class OverlapNotice {
        internal OverlapNotice(string key, TargetIdentity target, IReadOnlyList<LoadedMod> mods) {
            (Key, Target) = (key, target);
            Mods = mods.Select(p => p.Source).ToArray();
            Dependencies = mods
                .SelectMany(dependent => mods.Where(prerequisite => !ReferenceEquals(dependent, prerequisite)
                    && dependent.Dependencies.Contains(prerequisite.Source.Identifier, StringComparer.Ordinal))
                    .Select(prerequisite => dependent.Label + " declares a dependency on " + prerequisite.Label))
                .ToList();
            var dependencyNote = Dependencies.Count == 0
                ? ""
                : String.Join("; ", Dependencies) + "; a dependency does not establish that the changes are compatible. ";
            Message = $"Supplying mods {String.Join(", ", mods.Select(m => m.Label))} each modify the existing target {target.Label}. "
                + $"These changes may be incompatible. {dependencyNote}The patcher continued applying modifications in load order.";
        }
        public string Source => "Railroader Scene Patcher";
        public string Key { get; }
        public TargetIdentity Target { get; }
        public IReadOnlyList<PatchSource> Mods { get; }
        public IReadOnlyList<string> Dependencies { get; }
        public string Message { get; }
    }
}
