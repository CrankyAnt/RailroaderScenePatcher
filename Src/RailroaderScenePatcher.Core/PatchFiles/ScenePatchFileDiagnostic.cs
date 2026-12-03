// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;

namespace RailroaderScenePatcher.Core.PatchFiles {
    public sealed class ScenePatchFileDiagnostic {
        public const string FormatReference = "https://github.com/CrankyAnt/RailroaderScenePatcher/blob/main/docs/guides/scene-patches/scene-patch-file-v1.md";
        public const string RecoveryReference = "https://github.com/CrankyAnt/RailroaderScenePatcher/blob/main/docs/guides/scene-patches/recover-scene-patch-files.md";
        public const int FragmentLines = 8, FragmentCharacters = 1200;
        public const string EndOfFile = "(The file ends here.)";
        public string Path { get; private set; }
        public int StartLine { get; private set; }
        public int EndLine { get; private set; }
        public string Fragment { get; private set; }
        public bool Truncated { get; private set; }
        public string Message { get; private set; }
        public string Expected { get; private set; }
        public string TechnicalDetail { get; private set; }
        public string Reference => FormatReference;
        public string Corrections => RecoveryReference;
        // unreadable appends EndOfFile when reading stopped at the last line of the file.
        internal static ScenePatchFileDiagnostic Create(string text, string path, string message, string expected, JToken token = null, int line = 0, string technicalDetail = null, bool unreadable = false) {
            var start = (token as IJsonLineInfo)?.HasLineInfo() == true ? ((IJsonLineInfo)token).LineNumber : line;
            var end = start;
            if (start > 0 && token is JContainer container)
                end = Math.Max(start, container.DescendantsAndSelf().Select(t => (t as IJsonLineInfo)?.LineNumber ?? 0).DefaultIfEmpty(start).Max());
            var lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
            var span = Math.Max(1, end - start + 1);
            var fragment = start > 0 && start <= lines.Length
                ? String.Join("\n", lines.Skip(start - 1).Take(Math.Min(FragmentLines, span)))
                : text == null ? "" : "The text has no line for this problem.";
            var cut = start > 0 && span > FragmentLines;
            if (cut) fragment += "\n... " + (span - FragmentLines) + " more " + (span - FragmentLines == 1 ? "line" : "lines") + ", to line " + end;
            // Bound single-line minified files by character count.
            if (fragment.Length > FragmentCharacters) { fragment = fragment.Substring(0, FragmentCharacters) + "..."; cut = true; }
            if (unreadable && start > 0 && start <= lines.Length && start + Math.Min(FragmentLines, span) - 1 >= lines.Length) fragment += "\n" + EndOfFile;
            return new ScenePatchFileDiagnostic { Path = path ?? "", StartLine = start, EndLine = end, Fragment = fragment, Message = message, Expected = expected,
                TechnicalDetail = technicalDetail, Truncated = cut };
        }
    }
}
