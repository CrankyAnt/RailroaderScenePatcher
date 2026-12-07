// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System;

namespace RailroaderScenePatcher.Core.Scene {
    // Case-insensitive natural ordering so numeric suffixes sort by value (e.g., T-2 before T-10).
    internal sealed class NaturalComparer : IComparer<string> {
        internal static readonly NaturalComparer Instance = new NaturalComparer();

        public int Compare(string a, string b) {
            a = a ?? "";
            b = b ?? "";
            var i = 0;
            var j = 0;
            while (i < a.Length && j < b.Length) {
                if (Char.IsDigit(a[i]) && Char.IsDigit(b[j])) {
                    var byNumber = CompareNumbers(a, ref i, b, ref j);
                    if (byNumber != 0) return byNumber;
                    continue;
                }
                var byChar = Char.ToUpperInvariant(a[i]).CompareTo(Char.ToUpperInvariant(b[j]));
                if (byChar != 0) return byChar;
                i++;
                j++;
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }

        // Compares the digit runs at i and j by value and moves both past their run.
        static int CompareNumbers(string a, ref int i, string b, ref int j) {
            var x = DigitRun(a, ref i).TrimStart('0');
            var y = DigitRun(b, ref j).TrimStart('0');
            if (x.Length != y.Length) return x.Length.CompareTo(y.Length);
            return String.CompareOrdinal(x, y);
        }

        static string DigitRun(string text, ref int at) {
            var start = at;
            while (at < text.Length && Char.IsDigit(text[at])) at++;
            return text.Substring(start, at - start);
        }
    }
}
