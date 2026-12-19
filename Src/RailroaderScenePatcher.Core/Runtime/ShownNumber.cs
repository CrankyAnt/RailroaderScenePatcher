// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Globalization;

namespace RailroaderScenePatcher.Core.Runtime;

public static class ShownNumber {
    public static string Text(double value) {
        var text = value.ToString("0.###", CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }
}
