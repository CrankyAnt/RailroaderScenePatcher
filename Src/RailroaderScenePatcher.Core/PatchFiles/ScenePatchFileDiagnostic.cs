// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core.PatchFiles;

public sealed class ScenePatchFileDiagnostic
{
    public const int FragmentLines = 8,
        FragmentCharacters = 1200;
    public const string EndOfFile = "(The file ends here.)";

    ScenePatchFileDiagnostic(
        string path,
        int startLine,
        int endLine,
        string fragment,
        bool truncated,
        string message,
        string? expected,
        string? technicalDetail,
        ModificationEntry? modification
    )
    {
        Path = path;
        StartLine = startLine;
        EndLine = endLine;
        Fragment = fragment;
        Truncated = truncated;
        Message = message;
        Expected = expected;
        TechnicalDetail = technicalDetail;
        Modification = modification;
    }

    public string Path { get; }
    public int StartLine { get; }
    public int EndLine { get; }
    public string Fragment { get; }
    public bool Truncated { get; }
    public string Message { get; }
    public string? Expected { get; }
    public string? TechnicalDetail { get; }
    internal ModificationEntry? Modification { get; }

    internal static ScenePatchFileDiagnostic Create(
        string? text,
        string? path,
        string message,
        string? expected,
        JToken? token = null,
        int line = 0,
        string? technicalDetail = null,
        bool unreadable = false,
        ModificationEntry? modification = null
    )
    {
        var start = token is IJsonLineInfo info && info.HasLineInfo() ? info.LineNumber : line;
        var end = start;
        if (start > 0 && token is JContainer container)
            end = Math.Max(
                start,
                container
                    .DescendantsAndSelf()
                    .Select(t => (t as IJsonLineInfo)?.LineNumber ?? 0)
                    .DefaultIfEmpty(start)
                    .Max()
            );
        var lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
        var span = Math.Max(1, end - start + 1);
        var fragment =
            start > 0 && start <= lines.Length
                ? String.Join("\n", lines.Skip(start - 1).Take(Math.Min(FragmentLines, span)))
            : text == null ? ""
            : "No line in the file corresponds to this problem.";
        var cut = start > 0 && span > FragmentLines;
        if (cut)
            fragment +=
                "\n... "
                + (span - FragmentLines)
                + " more "
                + (span - FragmentLines == 1 ? "line" : "lines")
                + ", to line "
                + end;
        if (fragment.Length > FragmentCharacters)
        {
            fragment = fragment.Substring(0, FragmentCharacters) + "...";
            cut = true;
        }
        else if (
            unreadable
            && start > 0
            && start <= lines.Length
            && start + Math.Min(FragmentLines, span) - 1 >= lines.Length
        )
            fragment += "\n" + EndOfFile;
        return new ScenePatchFileDiagnostic(
            path ?? "",
            start,
            end,
            fragment,
            cut,
            message,
            expected,
            technicalDetail,
            modification
        );
    }
}
