// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core.Runtime {
    // Shape checks on scene patch file JSON that the parsers share.
    internal static class PatchJson {
        internal static bool NonBlankString(JObject holder, string member) => NonBlankString(holder[member]);

        internal static bool NonBlankString(JToken token) => token?.Type == JTokenType.String && !String.IsNullOrWhiteSpace((string)token);

        internal static bool IsNumber(JToken token) => token.Type == JTokenType.Integer || token.Type == JTokenType.Float;

        internal static bool IsFinite(double value) => !Double.IsNaN(value) && !Double.IsInfinity(value);
    }
}
