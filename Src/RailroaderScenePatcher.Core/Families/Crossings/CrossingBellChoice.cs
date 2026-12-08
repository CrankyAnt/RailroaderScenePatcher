// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Globalization;
using System;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families.Crossings {
    public static class CrossingBellChoice {
        public const string None = "none", Default = "default";
        internal const string Member = "crossingBell";
        internal const string Unavailable = "You can't change the bell sound on this object.";
        internal const string MissingGuidance = "Install the mod that provides it, or report this to the mod author.";

        public static InvalidPatchDefinitionException Missing(string identifier) =>
            new InvalidPatchDefinitionException($"Bell definition {identifier} is missing. {MissingGuidance}");

        internal static string Label(string choice) => choice switch { None => "None", Default => "Default", _ => choice };
    }

    public sealed class CrossingBellOption {
        public CrossingBellOption(string identifier, string name) {
            Identifier = identifier;
            Name = String.IsNullOrWhiteSpace(name) ? identifier : name;
        }
        public string Identifier { get; }
        public string Name { get; }
    }

    public interface ICrossingBellChoiceWorld {
        string BellDefinition(object target);
        void CheckBellDefinition(object target, string identifier);
        void SetBellDefinition(object target, string identifier);
        IReadOnlyList<CrossingBellOption> BellOptions(object target);
    }

    public sealed class BellFacts {
        public string Kind = "Bell";
        public bool CrossingBell = true;
        public bool AudioNamed = true, AudioResolves = true;
        public string Audio = "";
        public double[] Indexes = new double[0];
        public double Volume = 1;
        public int DestinationKeyValueObjects = 1;
    }
    public static class BellPattern {
        public const string NotACrossingBell = "the game doesn't use this bell at grade crossings";

        public static string Problem(BellFacts b) {
            if (b == null) throw new ArgumentNullException(nameof(b));
            var count = b.DestinationKeyValueObjects == 0 ? "no" : "several";
            if (b.DestinationKeyValueObjects != 1)
                return $"the destination crossing controller has {count} key-value objects, so it cannot address the bell";
            var kind = String.IsNullOrEmpty(b.Kind) ? "a definition of unknown kind" : $"a {b.Kind} definition";
            if (b.Kind != "Bell") return $"it is {kind}, not a bell definition";
            if (!b.CrossingBell) return NotACrossingBell;
            if (!b.AudioNamed) return "the definition doesn't name an audio asset";
            if (!b.AudioResolves) return $"audio asset {b.Audio} is missing from the content library";
            var volume = b.Volume.ToString(CultureInfo.InvariantCulture);
            if (!Positive(b.Volume)) return $"its volume {volume} must be a finite number greater than 0";
            var indexes = b.Indexes ?? new double[0];
            for (var i = 0; i < indexes.Length; i++)
                if (!Positive(indexes[i]) || (i > 0 && indexes[i] <= indexes[i - 1]))
                    return "its audio indexes must be finite times above zero, each later than the previous one";
            return null;
        }
        static bool Positive(double value) => !Double.IsNaN(value) && !Double.IsInfinity(value) && value > 0;
        // Clip indexes must split the audio into non-empty sample segments (first and last included).
        public static string ClipProblem(int samples, int frequency, double[] indexes) {
            if (samples <= 0 || frequency <= 0) return "its loaded audio clip is empty";
            var previous = 0;
            foreach (var index in indexes ?? new double[0]) {
                var sample = (int)(index * frequency);
                if (sample <= previous || sample >= samples)
                    return $"its audio index {ShownNumber.Text(index)} s does not split its clip of "
                        + $"{ShownNumber.Text((double)samples / frequency)} s into parts of at least one audio sample each";
                previous = sample;
            }
            return null;
        }
    }
}
