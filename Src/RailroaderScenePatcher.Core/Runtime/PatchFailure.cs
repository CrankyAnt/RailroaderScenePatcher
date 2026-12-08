// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Families.Crossings;

namespace RailroaderScenePatcher.Core.Runtime {
    // NotApplicable means a scene patch file doesn't match the loaded map context; it warns with no report-to author.
    public enum FailureCause { Unknown, InvalidDefinition, PatcherFault, NotApplicable }

    public interface IPatchDiagnostics { void Warning(PatchFailure failure); }

    public sealed class PatchSource {
        public PatchSource(string identifier, string name, string version, string author = null, string website = null) {
            Identifier = identifier ?? throw new ArgumentNullException(nameof(identifier));
            Name = name;
            Version = version;
            Author = author;
            Website = website;
        }
        public string Identifier { get; }
        public string Name { get; }
        public string Version { get; }
        public string Author { get; }
        public string Website { get; }
    }

    public static class ScenePatchFileReport {
        public static string Line(PatchSource mod, string message, string patcherVersion, bool toMaintainer) {
            var reason = PatcherLog.WithoutReportToAuthor((message ?? "").TrimEnd());
            var end = reason.EndsWith(".", StringComparison.Ordinal) ? "" : ".";
            var website = String.IsNullOrWhiteSpace(mod.Website) ? "" : "; website: " + mod.Website;
            var reportTo = toMaintainer ? " " + PatcherLog.ReportToAuthor : $" Mod author: {mod.Author ?? "not supplied"}{website}";
            var file = $"{mod.Name ?? mod.Identifier} [{mod.Identifier} {mod.Version}] Data/scene-patches.json";
            return $"{file}: {reason}{end} Patcher {patcherVersion}.{reportTo}";
        }
    }

    public sealed class PatchFailure {
        internal PatchFailure(
            PatchSource mod, string operation, TargetIdentity target, string error, FailureCause cause, string patcherVersion,
            string gameVersion, string diagnosticKey) {
            DiagnosticKey = diagnosticKey;
            ModIdentifier = mod.Identifier;
            Operation = operation;
            ObjectPath = target?.Path;
            Cause = cause;
            ReportTo = ReportToFor(cause);
            Message = Compose(mod, operation, target, PatcherLog.WithoutReportToAuthor(error), cause, patcherVersion, gameVersion);
        }

        static string ReportToFor(FailureCause cause) {
            switch (cause) {
                case FailureCause.NotApplicable: return null;
                case FailureCause.InvalidDefinition: return "mod author";
                default: return "Scene Patcher author";
            }
        }

        static string Compose(
            PatchSource mod, string operation, TargetIdentity target, string error, FailureCause cause, string patcherVersion,
            string gameVersion) {
            var endOfReason = error?.EndsWith(".", StringComparison.Ordinal) == true ? " " : ". ";
            // File-level NotApplicable rows name only the file, omitting operation and object.
            var location = cause == FailureCause.NotApplicable
                ? "Scene patch file: Data/scene-patches.json. "
                : $"Data/scene-patches.json. Modification {operation}. Object: {(target == null ? "not resolved" : target.Label)}. ";
            var heading = $"{mod.Name ?? mod.Identifier} [{mod.Identifier}; version {mod.Version ?? "not supplied"}]. ";
            var versions = $"Patcher {patcherVersion}; game {gameVersion}.";
            return heading + location + error + endOfReason + versions + AuthorNote(mod, cause, error);
        }

        // Mention only the relevant author once per row.
        static string AuthorNote(PatchSource mod, FailureCause cause, string error) {
            if (cause == FailureCause.Unknown || cause == FailureCause.PatcherFault) return " " + PatcherLog.ReportToAuthor;
            var guided = error?.EndsWith(CrossingBellChoice.MissingGuidance, StringComparison.Ordinal) == true;
            if (cause == FailureCause.InvalidDefinition && guided) return "";
            var author = String.IsNullOrWhiteSpace(mod.Author) ? null : mod.Author;
            string note;
            if (cause != FailureCause.NotApplicable) note = " Report this to the mod author" + (author == null ? "." : $": {author}.");
            else if (author == null) note = "";
            else note = $" Mod author: {author}.";
            var web = Uri.TryCreate(mod.Website, UriKind.Absolute, out var site) && (site.Scheme == "https" || site.Scheme == "http");
            return web ? $"{note} Published website: {mod.Website}." : note;
        }

        public string Source => "Railroader Scene Patcher";
        public string ModIdentifier { get; }
        public string DiagnosticKey { get; }
        public string Operation { get; }
        public string ObjectPath { get; }
        public FailureCause Cause { get; }
        public string ReportTo { get; }
        public string Message { get; }
    }
}
