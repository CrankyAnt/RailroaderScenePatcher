// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Runtime {
    public static class Prose {
        public static string Join(IEnumerable<string> items) {
            var names = (items ?? Enumerable.Empty<string>()).ToArray();
            if (names.Length < 2) return String.Join("", names);
            return String.Join(", ", names.Take(names.Length - 1)) + (names.Length == 2 ? " and " : ", and ") + names[names.Length - 1];
        }
    }

    // Display precision only (3 decimals, no -0 or scientific notation); stored values keep full precision.
    public static class ShownNumber {
        public static string Text(double value) {
            var text = value.ToString("0.###", CultureInfo.InvariantCulture);
            return text == "-0" ? "0" : text;
        }
    }
}
