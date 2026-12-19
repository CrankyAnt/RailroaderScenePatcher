// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;

namespace RailroaderScenePatcher.Core.Runtime;

public static class Prose {
    public static string Join(IEnumerable<string> items) {
        var names = (items ?? Enumerable.Empty<string>()).ToArray();
        if (names.Length < 2) return String.Join("", names);
        return String.Join(", ", names.Take(names.Length - 1)) + (names.Length == 2 ? " and " : ", and ") + names[names.Length - 1];
    }
}
