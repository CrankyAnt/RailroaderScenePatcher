// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RailroaderScenePatcher.Core.Runtime;

public static class DisplayText
{
    public static string Number(double value) => Format(value, NumberFormatInfo.CurrentInfo);

    public static string InvariantNumber(double value) => Format(value, NumberFormatInfo.InvariantInfo);

    internal static bool TryParseInvariant(string? text, out double value) =>
        Double.TryParse(text, NumberStyles.Float, NumberFormatInfo.InvariantInfo, out value);

    static string Format(double value, NumberFormatInfo notation)
    {
        var text = value.ToString("0.###", notation);
        return text == notation.NegativeSign + "0" ? "0" : text;
    }

    public static string List(IEnumerable<string> items)
    {
        var names = (items ?? Enumerable.Empty<string>()).ToArray();
        if (names.Length < 2)
            return String.Join("", names);
        return String.Join(", ", names.Take(names.Length - 1))
            + (names.Length == 2 ? " and " : ", and ")
            + names[names.Length - 1];
    }
}
