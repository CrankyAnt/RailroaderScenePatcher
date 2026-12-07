// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;
using RollingStock.Controls;
using TMPro;
using UnityEngine;

namespace RailroaderScenePatcher.Families {
    // The pickable toggles, key-value objects and name texts a group or part holds, as inspector bindings.
    internal static class InteractiveBindings {
        const string ToggleDependency =
            "The game uses this toggle's collider to detect clicks. It reads the toggle's setting from the key-value object above it.";

        // Reads them only below a top scene object that holds toggles; root is that top scene object.
        internal static void Collect(GameObject go, GameObject root, List<string> bindings, List<string> dependencies) {
            if (!SceneVerdicts.HoldsToggles(root)) return;
            var owned = new List<GameObject>();
            Own(go.transform, owned);
            var toggles = 0;
            var holders = 0;
            foreach (var at in owned) {
                var counted = AddOwnBindings(at, bindings);
                toggles += counted.Toggles;
                holders += counted.Holders;
            }
            if (toggles != 0) dependencies.Add(ToggleDependency);
            var saved = go.GetComponentsInChildren<Component>(true)
                .Where(c => c != null && (c.gameObject.hideFlags & HideFlags.DontSave) == 0)
                .Select(c => c.GetType().FullName)
                .ToArray();
            var holdersBelow = saved.Count(type => type == CommandBand.KeyValueObject) - holders;
            if (holdersBelow > 0) bindings.Add(CommandBand.KeyObjectsBelowBinding(holdersBelow));
            var togglesBelow = saved.Count(type => type == CommandBand.PickableToggle) - toggles;
            if (togglesBelow > 0) bindings.Add(CommandBand.TogglesBelowBinding(togglesBelow));
        }

        // The saved objects at and below t that no part below it owns.
        static void Own(Transform t, List<GameObject> owned) {
            if ((t.gameObject.hideFlags & HideFlags.DontSave) != 0) return;
            owned.Add(t.gameObject);
            foreach (Transform child in t) {
                if (!SceneVerdicts.IsPart(child.gameObject)) Own(child, owned);
            }
        }

        static (int Toggles, int Holders) AddOwnBindings(GameObject at, List<string> bindings) {
            var components = at.GetComponents<Component>()
                .Where(c => c != null)
                .ToArray();
            var types = components
                .Select(c => c.GetType().FullName)
                .ToArray();
            var toggles = 0;
            var holders = 0;
            foreach (var toggle in components.OfType<KeyValuePickableToggle>()) {
                bindings.Add(CommandBand.ToggleBinding(CommandBand.ToggleKind(types), toggle.key));
                toggles++;
            }
            if (types.Contains(CommandBand.KeyValueObject)) {
                var keyObject = components.OfType<GlobalKeyValueObject>().FirstOrDefault();
                bindings.Add(CommandBand.KeyObjectBinding(keyObject?.globalObjectId));
                holders++;
            }
            foreach (var text in components.OfType<TextMeshPro>()) {
                if (!String.IsNullOrWhiteSpace(text.text)) bindings.Add(CommandBand.NameTextBinding(OneLine(text.text)));
            }
            return (toggles, holders);
        }

        static string OneLine(string text) {
            var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return String.Join(" ", lines).Trim();
        }
    }
}
