// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System;

namespace RailroaderScenePatcher.Core.Runtime {
    public enum LogLevel { Debug, Warning, Error }
    public interface ILogOutput { void Write(LogLevel level, string text); }

    // Single logging entry point: enforces debug gating, strips absolute paths, and prefixes active load IDs.
    public static class PatcherLog {
        static readonly object gate = new object();
        static readonly List<KeyValuePair<string, string>> roots = new List<KeyValuePair<string, string>>();
        public static ILogOutput Output { get; set; }
        public static bool DebugEnabled { get; set; }
        public const string ReportToAuthor = "Report this to the Scene Patcher author.";
        public const string ReportToModAuthor = "Report this to the mod author.";
        static string ReportInstruction(string text) {
            if (text?.EndsWith(" " + ReportToAuthor, StringComparison.Ordinal) == true) return ReportToAuthor;
            if (text?.EndsWith(" " + ReportToModAuthor, StringComparison.Ordinal) == true) return ReportToModAuthor;
            return null;
        }
        internal static string WithoutReportToAuthor(string text) => text?.EndsWith(" " + ReportToAuthor, StringComparison.Ordinal) == true
            ? text.Substring(0, text.Length - ReportToAuthor.Length - 1) : text;
        static string WithoutReportInstruction(string text) {
            var instruction = ReportInstruction(text);
            return instruction == null ? text : text.Substring(0, text.Length - instruction.Length - 1);
        }
        public static void Warning(string text) => Write(LogLevel.Warning, text);
        public static void Error(string text) => Write(LogLevel.Error, text);
        public static void Error(string text, Exception failure) => WriteFailure(LogLevel.Error, text, failure);
        public static void Warning(string text, Exception failure) => WriteFailure(LogLevel.Warning, text, failure);
        static void WriteFailure(LogLevel level, string text, Exception failure) {
            Write(level, WithReason(text, failure));
            if (failure != null) Debug(() => ExceptionDetail + failure);
        }
        // Unwrap TargetInvocationException from reflected game calls and log the full inner exception once in debug mode.
        public static string Reason(Exception failure) => Reason(failure, useBaseException: false);
        public static string Reason(Exception failure, bool useBaseException) {
            if (failure == null) return null;
            var inner = Unwrapped(failure);
            if (ReferenceEquals(inner, failure)) return (useBaseException ? failure.GetBaseException() : failure).Message;
            var game = failure.GetBaseException();
            lock (gate) {
                if (!reasoned.TryGetValue(failure, out _)) {
                    reasoned.Add(failure, game);
                    Debug(() => GameCallDetail + game);
                }
            }
            return (useBaseException ? game : inner).Message;
        }
        static readonly ConditionalWeakTable<Exception, Exception> reasoned = new ConditionalWeakTable<Exception, Exception>();
        static Exception Unwrapped(Exception failure) {
            while (failure is System.Reflection.TargetInvocationException && failure.InnerException != null)
                failure = failure.InnerException;
            return failure;
        }
        // A programming fault, not a refusal: user-facing text keeps only its message, so its stack goes to the debug log.
        public static bool IsUnexpected(Exception failure) {
            var inner = Unwrapped(failure);
            return inner is NullReferenceException || inner is IndexOutOfRangeException || inner is InvalidCastException
                || inner is ArgumentException || inner is KeyNotFoundException || inner is NotImplementedException;
        }
        // Logs an unexpected exception with its stack once in debug mode, so the next report shows where it came from.
        public static void Unexpected(string during, Exception failure) {
            // A failed game call already logs its stack through Reason (GameCallDetail).
            if (failure == null || failure is System.Reflection.TargetInvocationException || !IsUnexpected(failure)) return;
            lock (gate) {
                if (stacked.TryGetValue(failure, out _)) return;
                stacked.Add(failure, failure);
            }
            Debug(() => UnexpectedDetail + during + ": " + failure);
        }
        static readonly ConditionalWeakTable<Exception, Exception> stacked = new ConditionalWeakTable<Exception, Exception>();
        public const string UnexpectedDetail = "Unexpected exception while ";
        public const string GameCallDetail = "Game call exception: ";
        public const string ExceptionDetail = "Exception detail for the line above: ";
        // Keep trailing report instructions after the appended exception reason.
        internal static string WithReason(string text, Exception failure) {
            if (failure == null) return text;
            var message = Reason(failure, useBaseException: true);
            if (String.IsNullOrEmpty(text)) return message;
            var instruction = ReportInstruction(text);
            if (instruction == null) return text.TrimEnd().TrimEnd('.') + ": " + message;
            var reason = WithoutReportInstruction(message).TrimEnd().TrimEnd('.');
            return WithoutReportInstruction(text).TrimEnd('.') + ": " + reason + ". " + instruction;
        }
        // Flatten embedded line breaks to " | " so each log entry stays one physical line.
        internal static string OneLine(string text) =>
            text.IndexOfAny(LineBreaks) < 0 ? text
            : String.Join(" | ", text.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries));
        static readonly char[] LineBreaks = { '\r', '\n' };
        public static void Debug(string text) { if (DebugEnabled) Write(LogLevel.Debug, text); }
        public static void Debug(string text, Exception failure) {
            if (DebugEnabled) WriteFailure(LogLevel.Debug, text, failure);
        }
        // Avoid building expensive diagnostic strings unless debug logging is enabled.
        public static void Debug(Func<string> text) {
            if (!DebugEnabled || text == null) return;
            string built;
            try {
                built = text();
            } catch {
                return;
            }
            Write(LogLevel.Debug, built);
        }
        // Known roots sort longest-first so nested prefixes strip cleanly before falling back to generic path patterns.
        public static void HideRoot(string root, string label) {
            lock (gate) {
                if (root == null) {
                    roots.Clear();
                    return;
                }
                var trimmed = root.TrimEnd('\\', '/');
                if (trimmed.Length == 0) return;
                roots.Add(new KeyValuePair<string, string>(trimmed, label ?? ""));
                roots.Sort((a, b) => b.Key.Length.CompareTo(a.Key.Length));
            }
        }
        static void Write(LogLevel level, string text) {
            var output = Output;
            if (output == null || text == null) return;
            // Logging cannot stop the work it reports.
            try { output.Write(level, OneLine(WithoutAbsolutePaths(LoadAttempt.Prefixed(text)))); } catch { }
        }
        // Allow apostrophes inside folder names (e.g. O'Neil) without consuming closing quotes around paths.
        const string Folder = @"(?:[^\\/\r\n""'<>|:*?]|'(?=[^\s\\/'""]))*";
        static readonly Regex drivePath = new Regex(
            @"(?<![A-Za-z0-9])[A-Za-z]:[\\/](?:" + Folder + @"[\\/])*", RegexOptions.CultureInvariant);
        static readonly Regex sharePath = new Regex(
            @"(?<![\\/\w])\\\\" + Folder + @"\\(?:" + Folder + @"\\)*", RegexOptions.CultureInvariant);
        static readonly Regex homePath = new Regex(
            @"(?<![\w.~])/(?:home|Users|mnt|media|Volumes|var|tmp|opt|private|usr|run|root)/(?:" + Folder.Replace(@"\\/", "/") + @"/)*",
            RegexOptions.CultureInvariant);
        // Redact known roots first (longest-first), then generic OS paths, so logs never leak user folders.
        public static string WithoutAbsolutePaths(string text) {
            if (String.IsNullOrEmpty(text)) return text;
            KeyValuePair<string, string>[] known;
            lock (gate) known = roots.ToArray();
            foreach (var root in known)
                foreach (var separator in new[] { '\\', '/' })
                    foreach (var form in new[] { root.Key, root.Key.Replace('\\', '/'), root.Key.Replace('/', '\\') }.Distinct()) {
                        var prefix = form + separator;
                        var replacement = root.Value.Length == 0 ? "" : root.Value + separator;
                        var at = text.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
                        while (at >= 0) {
                            text = text.Substring(0, at) + replacement + text.Substring(at + prefix.Length);
                            at = text.IndexOf(prefix, at + replacement.Length, StringComparison.OrdinalIgnoreCase);
                        }
                    }
            return homePath.Replace(sharePath.Replace(drivePath.Replace(text, ""), ""), "");
        }
    }

    // Deduplicates recurring (e.g. per-frame) warnings by key until Clear on a new load attempt.
    public sealed class LogOnce {
        readonly HashSet<string> written = new HashSet<string>(StringComparer.Ordinal);
        public bool First(string key) { lock (written) return written.Add(key ?? ""); }
        public void Warning(string key, string text) { if (First(key)) PatcherLog.Warning(text); }
        public void Warning(string key, string text, Exception failure) { if (First(key)) PatcherLog.Warning(text, failure); }
        public void Error(string key, string text) { if (First(key)) PatcherLog.Error(text); }
        public void Debug(string key, Func<string> text) { if (PatcherLog.DebugEnabled && First(key)) PatcherLog.Debug(text); }
        public void Clear() { lock (written) written.Clear(); }
    }

    // Emits recurring debug lines only when output changes for a key.
    public sealed class LogOnChange {
        readonly Dictionary<string, string> last = new Dictionary<string, string>(StringComparer.Ordinal);
        // Include instance identity because distinct objects (e.g. crossing pads) can share path and label.
        public static string ObjectKey(string path, string label, int identity) =>
            (path ?? "") + "|" + (label ?? "") + "#" + identity.ToString(System.Globalization.CultureInfo.InvariantCulture);
        public bool Changed(string key, string text) {
            lock (last) {
                key = key ?? "";
                if (last.TryGetValue(key, out var known) && String.Equals(known, text, StringComparison.Ordinal)) return false;
                last[key] = text;
                return true;
            }
        }
        public void Debug(string key, Func<string> text) {
            if (!PatcherLog.DebugEnabled || text == null) return;
            string built;
            try {
                built = text();
            } catch {
                return;
            }
            if (built != null && Changed(key, built)) PatcherLog.Debug(built);
        }
        public void Clear() { lock (last) last.Clear(); }
    }
}
