// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families.Crossings;

public static class CrossingBellChoice
{
    public const string None = "none",
        Default = "default";
    internal const string Member = "crossingBell";
    internal const string Unavailable = "You can't change the bell sound on this object.";
    internal const string MissingGuidance = "Install the mod that provides it, or report this to the mod author.";

    public static InvalidPatchDefinitionException Missing(string identifier) =>
        new InvalidPatchDefinitionException(
            "Bell definition " + identifier + " is missing. " + MissingGuidance,
            includesReportingGuidance: true
        );

    internal static string Label(string choice) =>
        choice == None ? "None"
        : choice == Default ? "Default"
        : choice;
}

public sealed class CrossingBellOption
{
    public CrossingBellOption(string identifier, string name)
    {
        Identifier = identifier;
        Name = System.String.IsNullOrWhiteSpace(name) ? identifier : name;
    }

    public string Identifier { get; }
    public string Name { get; }
}

public interface ICrossingBellChoiceWorld
{
    string? BellDefinition(object target);
    void CheckBellDefinition(object target, string identifier);
    void SetBellDefinition(object target, string? identifier);
    IReadOnlyList<CrossingBellOption> BellOptions(object target);
}

public sealed class BellFacts
{
    public string Kind { get; set; } = "Bell";
    public bool CrossingBell { get; set; } = true;
    public bool AudioNamed { get; set; } = true;
    public bool AudioResolves { get; set; } = true;
    public string Audio { get; set; } = "";
    public double[] Indexes { get; set; } = Array.Empty<double>();
    public double Volume { get; set; } = 1;
    public int DestinationKeyValueObjects { get; set; } = 1;
}

public static class BellPattern
{
    public const string NotACrossingBell = "the game doesn't use this bell at grade crossings";

    public static string? Problem(BellFacts b)
    {
        if (b == null)
            throw new ArgumentNullException(nameof(b));
        if (b.DestinationKeyValueObjects != 1)
            return "the destination crossing controller has "
                + (b.DestinationKeyValueObjects == 0 ? "no" : "several")
                + " key-value objects, so it cannot address the bell";
        if (b.Kind != "Bell")
            return "it is "
                + (String.IsNullOrEmpty(b.Kind) ? "a definition of unknown kind" : "a " + b.Kind + " definition")
                + ", not a bell definition";
        if (!b.CrossingBell)
            return NotACrossingBell;
        if (!b.AudioNamed)
            return "the definition doesn't name an audio asset";
        if (!b.AudioResolves)
            return "audio asset " + b.Audio + " is missing from the content library";
        if (Double.IsNaN(b.Volume) || Double.IsInfinity(b.Volume) || b.Volume <= 0)
            return "its volume "
                + b.Volume.ToString(CultureInfo.InvariantCulture)
                + " must be a finite number greater than 0";
        var indexes = b.Indexes ?? Array.Empty<double>();
        for (var i = 0; i < indexes.Length; i++)
            if (
                Double.IsNaN(indexes[i])
                || Double.IsInfinity(indexes[i])
                || indexes[i] <= 0
                || (i > 0 && indexes[i] <= indexes[i - 1])
            )
                return "audio indexes must be finite times greater than zero, with each index later than the previous one";
        return null;
    }

    public static string? ClipProblem(int samples, int frequency, double[]? indexes)
    {
        if (samples <= 0)
            return "its loaded audio clip is empty";
        if (frequency <= 0)
            return "its loaded audio clip has an invalid frequency of "
                + frequency.ToString(CultureInfo.InvariantCulture)
                + " Hz";
        var previous = 0;
        foreach (var index in indexes ?? Array.Empty<double>())
        {
            var sample = (int)(index * frequency);
            if (sample <= previous || sample >= samples)
                return "splitting the audio at index "
                    + DisplayText.Number(index)
                    + " s would leave at least one part of the "
                    + DisplayText.Number((double)samples / frequency)
                    + " s clip without any audio samples";
            previous = sample;
        }
        return null;
    }
}
