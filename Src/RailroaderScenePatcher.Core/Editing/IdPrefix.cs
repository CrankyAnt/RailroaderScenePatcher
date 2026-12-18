// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing;

/// <summary>
/// The ID prefix starts every generated marker ID. Replacing it in a generated ID teaches Scene Patcher the modder's own
/// prefix, which the mod's settings file keeps beside the other settings.
/// </summary>
public static class IdPrefix {
    public const string Default = "SP", Key = "idPrefix";
    public const char Separator = '_';
    static ModSettings? settings;
    public static bool SaveFailed { get; private set; }
    public static string Current { get; private set; } = Default;

    public static void Install(ModSettings source) {
        settings = source ?? throw new ArgumentNullException(nameof(source));
        SaveFailed = false;
        Current = Default;
        var value = source.InitialValue(Key);
        if (value == null) return;
        if (value.Type == JTokenType.String && (string?)value is { } stored && IsValid(stored)) Current = stored;
        else PatcherLog.Warning("The patcher couldn't read " + Key + " in " + ModSettings.FileName + ". An ID prefix can contain " + Allowed + ". Generated IDs start with " + Default + Separator + ". " + PatcherLog.ReportToAuthor);
    }
    public static void Remove() { settings = null; Current = Default; SaveFailed = false; }

    /// <summary>The part before the first underscore; null when the ID has no underscore.</summary>
    public static string? Of(string? id) {
        if (id == null) return null;
        var at = id.IndexOf(Separator);
        return at < 0 ? null : id.Substring(0, at);
    }
    /// <summary>Whether the prefix holds only ASCII letters and digits, like the base-game map's own marker IDs.</summary>
    public static bool IsValid([NotNullWhen(true)] string? prefix) => !String.IsNullOrEmpty(prefix) && prefix.All(c => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'));
    const string Allowed = "only unaccented letters (A-Z and a-z) and digits (0-9)";
    public static bool IsGenerated([NotNullWhen(true)] string? id) {
        if (id == null) return false;
        var prefix = Of(id);
        if (!IsValid(prefix)) return false;
        var code = id.Substring(prefix.Length + 1);
        return code.Length == ReplacementMarkerIds.GeneratedCodeLetter.Length + ReplacementMarkerIds.GeneratedDraws
            && code.StartsWith(ReplacementMarkerIds.GeneratedCodeLetter, StringComparison.Ordinal)
            && code.Substring(ReplacementMarkerIds.GeneratedCodeLetter.Length).All(c => ReplacementMarkerIds.GeneratedCharacters.IndexOf(c) >= 0);
    }

    /// <summary>
    /// Returns the prefix to remember when <paramref name="committed"/> replaces the prefix of the generated ID it came from. A changed code
    /// alone, an ID without an underscore, or a source that is not a generated ID teach nothing. A replaced prefix with other
    /// characters than unaccented letters and digits is not remembered, and <paramref name="problem"/> says why.
    /// </summary>
    public static string? Recognize(string? generated, string? committed, out string? problem) {
        problem = null;
        if (!IsGenerated(generated) || committed == null || committed == generated) return null;
        var prefix = Of(committed);
        if (prefix == null || prefix == Of(generated)) return null;
        if (IsValid(prefix)) return prefix;
        problem = "Scene Patcher couldn't save " + (prefix.Length == 0 ? "the empty ID prefix" : "the ID prefix " + prefix)
            + " because an ID prefix can contain " + Allowed + ". " + LaterIds;
        return null;
    }

    static string LaterIds => "Scene Patcher will generate IDs starting with " + Current + Separator + ".";

    internal static string? Learn(string? generated, string committed) {
        var prefix = Recognize(generated, committed, out var problem);
        return prefix == null ? problem : Remember(prefix);
    }

    /// <summary>Applies the prefix for this session, even when the settings file can't be saved, and returns the window notice.</summary>
    public static string Remember(string prefix) {
        if (!IsValid(prefix)) throw new ArgumentException("An ID prefix can contain " + Allowed, nameof(prefix));
        Current = prefix;
        if (settings == null) return LaterIds;
        try {
            settings.Save(Key, prefix == Default ? null : new JValue(prefix));
            SaveFailed = false;
        } catch (Exception e) {
            SaveFailed = true;
            PatcherLog.Error("The patcher couldn't save the ID prefix in " + ModSettings.FileName + "; generated IDs start with " + prefix + Separator + " for this session only. " + PatcherLog.ReportToAuthor, e);
            return "Scene Patcher couldn't save the ID prefix, so generated IDs start with " + prefix + Separator + " only until you close the game.";
        }
        return LaterIds;
    }
}
