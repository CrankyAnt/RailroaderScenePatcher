// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // The name fallback: it sets only a sign's kind, where the characteristics left it loose, and never a category or an edit.
    // It reads the text the boards in the object's serialized subtree show and, only where they show none, their names;
    // each string is split into words at non-letters and case changes, and a kind needs all its words in one string.
    internal static class NameFallback {
        static readonly (string Kind, string[] Words)[] SignWords = {
            (SceneSigns.StationSigns, new[] { "station", "sign" }),
            (SceneSigns.YardLimitSigns, new[] { "yard", "limit" }),
            (SceneSigns.CtcSigns, new[] { "ctc" }),
        };

        const string WordBreakPattern = "[^A-Za-z]+|(?<=[a-z])(?=[A-Z])";
        static readonly Regex WordBreak = new Regex(WordBreakPattern, RegexOptions.Compiled | RegexOptions.CultureInvariant);

        // Called only where a sign's kind is read: a painted or text marker, and the single-board rule.
        internal static string SignKind(IHierarchyNode node) {
            var texts = new List<string>();
            var names = new List<string>();
            Strings(node, texts, names);
            return SignKind(texts.Count != 0 ? texts : names);
        }

        static string SignKind(IEnumerable<string> strings) {
            foreach (var text in strings) {
                var words = Words(text);
                var found = SignWords.FirstOrDefault(kind => kind.Words.All(words.Contains)).Kind;
                if (found != null) return found;
            }
            return null;
        }

        static void Strings(IHierarchyNode node, List<string> texts, List<string> names) {
            if (!node.Serialized) return;
            var shown = node.ShownText;
            if (!String.IsNullOrWhiteSpace(shown)) texts.Add(shown);
            names.Add(node.Name);
            foreach (var child in node.Children) Strings(child, texts, names);
        }

        static string[] Words(string text) =>
            WordBreak.Split(text ?? "")
                .Select(word => word.ToLowerInvariant().TrimEnd('s'))
                .ToArray();
    }
}
