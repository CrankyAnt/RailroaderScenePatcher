// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Runtime {
    // Text rules shared by every message.
    public static class Prose {
        // Names in running text: "a", "a and b", "a, b, and c", with the serial comma. Empty for no names.
        public static string Join(IEnumerable<string> items) {
            var names = (items ?? Enumerable.Empty<string>()).ToArray();
            if (names.Length < 2) return String.Join("", names);
            return String.Join(", ", names.Take(names.Length - 1)) + (names.Length == 2 ? " and " : ", and ") + names[names.Length - 1];
        }
    }

    // Every number the window shows or fills a field with: metres and degrees to three decimals, without trailing
    // zeros, never in scientific notation, and no negative zero. A value below half a thousandth reads 0. Stored
    // values and key forms keep their full precision; only the shown text follows this rule.
    public static class ShownNumber {
        public static string Text(double value) {
            var text = value.ToString("0.###", CultureInfo.InvariantCulture);
            return text == "-0" ? "0" : text;
        }
    }
}
