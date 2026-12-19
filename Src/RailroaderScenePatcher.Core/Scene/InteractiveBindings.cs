// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace RailroaderScenePatcher.Core.Scene;

internal enum ToggleKind
{
    Toggle,
    DoorToggle,
    LanternSwitch,
}

internal abstract class InteractiveBinding
{
    private protected InteractiveBinding() { }

    internal abstract string Label { get; }
    internal abstract string Value { get; }
    internal abstract JArray Fingerprint { get; }
    internal abstract bool SameFingerprint(InteractiveBinding other);

    private protected static JValue Token(string? text) => text == null ? JValue.CreateNull() : new JValue(text);
}

internal sealed class ToggleBinding : InteractiveBinding
{
    internal ToggleBinding(ToggleKind kind, string? key)
    {
        Kind = kind;
        Key = String.IsNullOrWhiteSpace(key) ? null : key;
    }

    internal ToggleKind Kind { get; }
    internal string? Key { get; }
    internal override string Label => "Toggle";
    internal override string Value => Name + (Key == null ? ", no key" : ", key " + Key);
    internal override JArray Fingerprint => new(nameof(ToggleBinding), (int)Kind, Token(Key));

    internal override bool SameFingerprint(InteractiveBinding other) =>
        other is ToggleBinding toggle && toggle.Kind == Kind && toggle.Key == Key;

    internal string Use =>
        Name
        + (Key == null ? " (state not saved)." : " (saved under key " + Key + ").")
        + " Disabled objects cannot be clicked.";
    string Name =>
        Kind == ToggleKind.LanternSwitch ? "Lantern switch"
        : Kind == ToggleKind.DoorToggle ? "Door toggle"
        : "Toggle";

    internal static ToggleKind KindOf(IEnumerable<string>? components)
    {
        var types = (components ?? Enumerable.Empty<string>()).ToArray();
        return types.Contains(InteractiveBindings.LanternControl) ? ToggleKind.LanternSwitch
            : SceneObjectRules.Animates(types) ? ToggleKind.DoorToggle
            : ToggleKind.Toggle;
    }
}

internal sealed class SavedStatesBinding : InteractiveBinding
{
    internal SavedStatesBinding(string? id)
    {
        Id = String.IsNullOrWhiteSpace(id) ? null : id;
    }

    internal string? Id { get; }
    internal override string Label => "Saved states";
    internal override string Value => Id == null ? "no id" : "id " + Id;
    internal override JArray Fingerprint => new(nameof(SavedStatesBinding), Token(Id));

    internal override bool SameFingerprint(InteractiveBinding other) =>
        other is SavedStatesBinding saved && saved.Id == Id;

    internal string Use =>
        Id == null
            ? "This object holds toggle states but has no saved ID. The states aren't saved."
            : "Stores toggle states under saved ID " + Id + ". Saving while disabled may erase those states.";
}

internal sealed class NameTextBinding : InteractiveBinding
{
    internal NameTextBinding(string text)
    {
        Text = text;
    }

    internal string Text { get; }
    internal override string Label => "Name text";
    internal override string Value => Text;
    internal override JArray Fingerprint => new(nameof(NameTextBinding), Text);

    internal override bool SameFingerprint(InteractiveBinding other) =>
        other is NameTextBinding name && name.Text == Text;

    internal string Use => "Stores name text \"" + Text + "\", which moves with this object.";
}

internal sealed class InteractiveBindings
{
    internal const string PickableToggle = "RollingStock.Controls.KeyValuePickableToggle",
        LanternControl = "Effects.LanternController",
        KeyValueObject = "KeyValue.Runtime.KeyValueObject";
    internal static readonly InteractiveBindings None = new(Array.Empty<InteractiveBinding>(), 0, 0);

    internal InteractiveBindings(IEnumerable<InteractiveBinding> owned, int savedStatesBelow, int togglesBelow)
    {
        Owned = Array.AsReadOnly(owned.ToArray());
        SavedStatesBelow = savedStatesBelow;
        TogglesBelow = togglesBelow;
    }

    internal IReadOnlyList<InteractiveBinding> Owned { get; }
    internal int SavedStatesBelow { get; }
    internal int TogglesBelow { get; }

    internal IEnumerable<KeyValuePair<string, string>> Fields
    {
        get
        {
            foreach (var binding in Owned)
                yield return new(binding.Label, binding.Value);
            if (SavedStatesBelow > 0)
                yield return new("Saved states below", Count(SavedStatesBelow));
            if (TogglesBelow > 0)
                yield return new("Toggles below", Count(TogglesBelow));
        }
    }

    internal IReadOnlyList<string> Lines => Fields.Select(pair => pair.Key + "=" + pair.Value).ToArray();

    internal JArray Fingerprint =>
        new(new JArray(Owned.Select(binding => binding.Fingerprint)), SavedStatesBelow, TogglesBelow);

    internal bool SameFingerprint(InteractiveBindings other) => ChangedField(other) == null;

    internal string? ChangedField(InteractiveBindings other)
    {
        if (Owned.Count != other.Owned.Count)
            return "interactive bindings";
        for (var i = 0; i < Owned.Count; i++)
            if (!Owned[i].SameFingerprint(other.Owned[i]))
                return Owned[i].Label.ToLowerInvariant() + " binding";
        return SavedStatesBelow != other.SavedStatesBelow ? "saved states below"
            : TogglesBelow != other.TogglesBelow ? "toggles below"
            : null;
    }

    internal string? Use
    {
        get
        {
            var said = new List<string>();
            said.AddRange(Owned.OfType<ToggleBinding>().Select(toggle => toggle.Use));
            said.AddRange(Owned.OfType<SavedStatesBinding>().Select(saved => saved.Use));
            if (SavedStatesBelow > 0)
                said.Add(
                    "Disabling this object stops its parts from storing toggle states. Saving while disabled may erase those states."
                );
            said.AddRange(Owned.OfType<NameTextBinding>().Select(name => name.Use));
            if (TogglesBelow > 0)
                said.Add(
                    "Interactive toggles in this object: " + Count(TogglesBelow) + ". They work at the new location."
                );
            return said.Count == 0 ? null : String.Join(" ", said);
        }
    }

    static string Count(int count) => count.ToString(CultureInfo.InvariantCulture);
}
