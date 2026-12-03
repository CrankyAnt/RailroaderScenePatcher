// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Globalization;
using System.Reflection;

namespace RailroaderScenePatcher {
    // Reads serialized fields from interactive building components (pickable toggle keys and global key-value object ids).
    internal static class NativeInteractiveFields {
        static object Member(object owner, string name) {
            if (owner == null) return null;
            for (var type = owner.GetType(); type != null; type = type.BaseType) {
                var field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null) return field.GetValue(owner);
            }
            throw new MissingFieldException(owner.GetType().FullName, name);
        }

        // The key a pickable toggle flips and the global id of a key-value object, as the game serializes them. A
        // component without the field fails the readout (MissingFieldException).
        internal static string ToggleKeyOf(object toggle) => Convert.ToString(Member(toggle ?? throw new ArgumentNullException(nameof(toggle)), "key"), CultureInfo.InvariantCulture);
        internal static string GlobalIdOf(object globalObject) => Convert.ToString(Member(globalObject ?? throw new ArgumentNullException(nameof(globalObject)), "globalObjectId"), CultureInfo.InvariantCulture);
    }
}
