// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using RailroaderScenePatcher.Core.PatchFiles;

namespace RailroaderScenePatcher.Core.Runtime;

public static class LoadAttempt
{
    public const string Prefix = "load attempt ";
    static readonly object gate = new();
    static int number;
    static string? map;
    static bool active;

    public static int Number
    {
        get
        {
            lock (gate)
                return number;
        }
    }
    public static string Label
    {
        get
        {
            lock (gate)
                return FormatLocked();
        }
    }
    public static string? Current
    {
        get
        {
            lock (gate)
                return active ? FormatLocked() : null;
        }
    }

    public static void Begin(string? mapId)
    {
        lock (gate)
        {
            number++;
            map = mapId;
            active = true;
        }
    }

    public static void Resume()
    {
        lock (gate)
            if (number > 0)
                active = true;
    }

    public static void End()
    {
        lock (gate)
            active = false;
    }

    public static void Reset()
    {
        lock (gate)
        {
            number = 0;
            map = null;
            active = false;
        }
    }

    static string FormatLocked() =>
        LoadedScenePatchFile.AttemptLabel(number, map == null ? Array.Empty<string>() : new[] { map });

    internal static string Prefixed(string text)
    {
        var current = Current;
        return
            current == null
            || text.StartsWith(Prefix, StringComparison.Ordinal)
            || text.StartsWith(PatchEngine.AttemptTrace, StringComparison.Ordinal)
            ? text
            : current + ": " + text;
    }
}

public enum LogLevel
{
    Debug,
    Warning,
    Error,
}

public interface ILogOutput
{
    void Write(LogLevel level, string text);
}

public static class PatcherLog
{
    static readonly object gate = new();
    static readonly List<KeyValuePair<string, string>> roots = new();
    static readonly ConditionalWeakTable<Exception, Exception> reasoned = new(),
        stacked = new();
    static readonly char[] LineBreaks =  { '\r', '\n' },
        PathSeparators =  { '\\', '/' };
    static readonly string[] LineBreakStrings = { "\r\n", "\n", "\r" };
    const string Folder = @"(?:[^\\/\r\n""'<>|:*?]|'(?=[^\s\\/'""]))*";
    static readonly Regex drivePath = new(
        @"(?<![A-Za-z0-9])[A-Za-z]:[\\/](?:" + Folder + @"[\\/])*",
        RegexOptions.CultureInvariant
    );
    static readonly Regex sharePath = new(
        @"(?<![\\/\w])\\\\" + Folder + @"\\(?:" + Folder + @"\\)*",
        RegexOptions.CultureInvariant
    );
    static readonly Regex homePath = new(
        @"(?<![\w.~])/(?:home|Users|mnt|media|Volumes|var|tmp|opt|private|usr|run|root)/(?:"
            + Folder.Replace(@"\\/", "/")
            + @"/)*",
        RegexOptions.CultureInvariant
    );

    public static ILogOutput? Output { get; set; }
    public static bool DebugEnabled { get; set; }
    public const string UnexpectedDetail = "Unexpected exception while ";
    public const string GameCallDetail = "Game call exception: ";
    public const string ExceptionDetail = "Exception detail for the line above: ";

    public static void Warning(string? text, Exception? failure = null) =>
        WriteFailure(LogLevel.Warning, text, ReportTo.Nobody, failure);

    public static void Warning(string text, ReportTo reportTo, Exception? failure = null) =>
        WriteFailure(LogLevel.Warning, text, reportTo, failure);

    public static void Error(string? text, Exception? failure = null) =>
        WriteFailure(LogLevel.Error, text, ReportTo.Nobody, failure);

    public static void Error(string text, ReportTo reportTo, Exception? failure = null) =>
        WriteFailure(LogLevel.Error, text, reportTo, failure);

    public static void Debug(string? text)
    {
        if (DebugEnabled)
            Write(LogLevel.Debug, text);
    }

    public static void Debug(string? text, Exception? failure)
    {
        if (DebugEnabled)
            WriteFailure(LogLevel.Debug, text, ReportTo.Nobody, failure);
    }

    public static void Debug(Func<string?>? text)
    {
        if (DebugEnabled && TryBuild(text) is string built)
            Write(LogLevel.Debug, built);
    }

    internal static string? TryBuild(Func<string?>? text)
    {
        if (text == null)
            return null;
        try
        {
            return text();
        }
        catch
        {
            return null;
        }
    }

    static void WriteFailure(LogLevel level, string? text, ReportTo reportTo, Exception? failure)
    {
        if (failure == null)
        {
            Write(level, text == null ? null : new ReportableText(text, reportTo).Shown);
            return;
        }
        Write(level, WithReason(text, reportTo, failure));
        Debug(() => ExceptionDetail + failure);
    }

    static Exception Unwrap(Exception failure)
    {
        var inner = failure;
        while (inner is System.Reflection.TargetInvocationException && inner.InnerException != null)
            inner = inner.InnerException;
        return inner;
    }

    [return: NotNullIfNotNull(nameof(failure))]
    public static string? Reason(Exception? failure) => Reason(failure, useBaseException: false);

    [return: NotNullIfNotNull(nameof(failure))]
    public static string? Reason(Exception? failure, bool useBaseException) =>
        failure == null ? null : Cause(failure, useBaseException).Shown;

    public static ReportableText Cause(Exception failure, bool useBaseException = false)
    {
        var inner = Unwrap(failure);
        if (ReferenceEquals(inner, failure))
            return ReportableText.Of(useBaseException ? failure.GetBaseException() : failure);
        var game = failure.GetBaseException();
        lock (gate)
            if (!reasoned.TryGetValue(failure, out _))
            {
                reasoned.Add(failure, game);
                Debug(() => GameCallDetail + game);
            }
        return ReportableText.Of(useBaseException ? game : inner);
    }

    public static bool IsUnexpected(Exception? failure) =>
        failure != null
        && Unwrap(failure)
            is NullReferenceException
                or IndexOutOfRangeException
                or InvalidCastException
                or ArgumentException
                or KeyNotFoundException
                or NotImplementedException;

    public static void Unexpected(string during, Exception? failure)
    {
        if (failure == null || failure is System.Reflection.TargetInvocationException || !IsUnexpected(failure))
            return;
        lock (gate)
        {
            if (stacked.TryGetValue(failure, out _))
                return;
            stacked.Add(failure, failure);
        }
        Debug(() => UnexpectedDetail + during + ": " + failure);
    }

    static string WithReason(string? text, ReportTo reportTo, Exception failure)
    {
        var cause = Cause(failure, useBaseException: true);
        if (text is not { Length: > 0 })
            return cause.Shown;
        return reportTo == ReportTo.Nobody
            ? text.TrimEnd().TrimEnd('.') + ": " + cause.Shown
            : new ReportableText(
                text.TrimEnd('.') + ": " + cause.Embedded.TrimEnd().TrimEnd('.') + ".",
                reportTo
            ).Shown;
    }

    internal static string OneLine(string text) =>
        text.IndexOfAny(LineBreaks) < 0
            ? text
            : String.Join(" | ", text.Split(LineBreakStrings, StringSplitOptions.RemoveEmptyEntries));

    public static void HideRoot(string? root, string? label)
    {
        lock (gate)
        {
            if (root == null)
            {
                roots.Clear();
                return;
            }
            var trimmed = root.TrimEnd('\\', '/');
            if (trimmed.Length == 0)
                return;
            roots.Add(new KeyValuePair<string, string>(trimmed, label ?? ""));
            roots.Sort((a, b) => b.Key.Length.CompareTo(a.Key.Length));
        }
    }

    static void Write(LogLevel level, string? text)
    {
        var output = Output;
        if (output == null || text == null)
            return;
        try
        {
            output.Write(level, OneLine(WithoutAbsolutePaths(LoadAttempt.Prefixed(text))));
        }
        catch { }
    }

    public static string WithoutAbsolutePaths(string text)
    {
        if (String.IsNullOrEmpty(text))
            return text;
        KeyValuePair<string, string>[] known;
        lock (gate)
            known = roots.ToArray();
        foreach (var root in known)
        foreach (var separator in PathSeparators)
        foreach (var form in new[] { root.Key, root.Key.Replace('\\', '/'), root.Key.Replace('/', '\\') }.Distinct())
        {
            var prefix = form + separator;
            var replacement = root.Value.Length == 0 ? "" : root.Value + separator;
            for (
                var at = text.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
                at >= 0;
                at = text.IndexOf(prefix, at + replacement.Length, StringComparison.OrdinalIgnoreCase)
            )
                text = text.Substring(0, at) + replacement + text.Substring(at + prefix.Length);
        }
        return homePath.Replace(sharePath.Replace(drivePath.Replace(text, ""), ""), "");
    }
}

public sealed class LogOnce
{
    readonly HashSet<string> written = new(StringComparer.Ordinal);

    public bool First(string? key)
    {
        lock (written)
            return written.Add(key ?? "");
    }

    public void Warning(string? key, string text, Exception? failure = null) =>
        Warning(key, text, ReportTo.Nobody, failure);

    public void Warning(string? key, string text, ReportTo reportTo, Exception? failure = null)
    {
        if (First(key))
            PatcherLog.Warning(text, reportTo, failure);
    }

    public void Error(string? key, string text, ReportTo reportTo = ReportTo.Nobody)
    {
        if (First(key))
            PatcherLog.Error(text, reportTo);
    }

    public void Debug(string? key, Func<string?> text)
    {
        if (PatcherLog.DebugEnabled && First(key))
            PatcherLog.Debug(text);
    }

    public void Clear()
    {
        lock (written)
            written.Clear();
    }
}

public sealed class LogOnChange
{
    readonly Dictionary<string, string> last = new(StringComparer.Ordinal);

    public static string ObjectKey(string? path, string? label, int identity) =>
        (path ?? "") + "|" + (label ?? "") + "#" + identity.ToString(CultureInfo.InvariantCulture);

    public bool Changed(string? key, string text)
    {
        lock (last)
        {
            key ??= "";
            if (last.TryGetValue(key, out var known) && String.Equals(known, text, StringComparison.Ordinal))
                return false;
            last[key] = text;
            return true;
        }
    }

    public void Debug(string? key, Func<string?>? text)
    {
        if (PatcherLog.DebugEnabled && PatcherLog.TryBuild(text) is string built && Changed(key, built))
            PatcherLog.Debug(built);
    }

    public void Clear()
    {
        lock (last)
            last.Clear();
    }
}
