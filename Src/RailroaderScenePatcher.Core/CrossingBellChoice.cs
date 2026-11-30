// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;

namespace RailroaderScenePatcher.Core {
    public static class CrossingBellChoice {
        public const string None = "none", Default = "default";
        internal const string Member = "crossingBell";
        internal const string Unavailable = "The bell sound can't be changed on this object.";
        internal const string MissingGuidance = "Install the mod that provides it, or report this to the mod author.";

        public static InvalidPatchDefinitionException Missing(string identifier) {
            var message = "Bell definition " + identifier + " is missing. " + MissingGuidance;
            return new InvalidPatchDefinitionException(message, message);
        }

        internal static string Label(string choice) => choice == None ? "None" : choice == Default ? "Default" : choice;
    }

    public sealed class CrossingBellOption {
        public CrossingBellOption(string identifier, string name) {
            Identifier = identifier;
            Name = System.String.IsNullOrWhiteSpace(name) ? identifier : name;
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

    internal interface ICrossingBellChoiceScene {
        IReadOnlyList<CrossingBellOption> BellOptions(object target);
    }

    public sealed class BellFacts {
        // The definition's kind, such as Bell or Horn.
        public string Kind = "Bell";
        // The game uses the definition at grade crossings: its crossing controllers load it for their own bell.
        public bool CrossingBell = true;
        // The definition names an audio asset, and that asset resolves in the content library without loading anything.
        public bool AudioNamed = true, AudioResolves = true;
        public string Audio = "";
        public double[] Indexes = new double[0];
        public double Volume = 1;
        public int DestinationKeyValueObjects = 1;
    }
    public static class BellPattern {
        public const string NotACrossingBell = "the game doesn't use this bell at grade crossings";

        // Why a bell from the definition beneath the destination controller would not work, or null.
        public static string Problem(BellFacts b) {
            if (b == null) throw new ArgumentNullException(nameof(b));
            if (b.DestinationKeyValueObjects != 1) return "the destination crossing controller has " + (b.DestinationKeyValueObjects == 0 ? "no" : "several") + " key-value objects, so it cannot address the bell";
            if (b.Kind != "Bell") return "it is " + (String.IsNullOrEmpty(b.Kind) ? "a definition of unknown kind" : "a " + b.Kind + " definition") + ", not a bell definition";
            if (!b.CrossingBell) return NotACrossingBell;
            if (!b.AudioNamed) return "its definition does not specify an audio asset";
            if (!b.AudioResolves) return "its audio asset " + b.Audio + " cannot be found in the content library";
            if (Double.IsNaN(b.Volume) || Double.IsInfinity(b.Volume) || b.Volume <= 0) return "its volume " + b.Volume.ToString(CultureInfo.InvariantCulture) + " must be a finite number greater than 0";
            var indexes = b.Indexes ?? new double[0];
            for (var i = 0; i < indexes.Length; i++)
                if (Double.IsNaN(indexes[i]) || Double.IsInfinity(indexes[i]) || indexes[i] <= 0 || (i > 0 && indexes[i] <= indexes[i - 1])) return "its audio indexes must be finite times greater than 0, in strictly increasing order";
            return null;
        }
        // Why the loaded clip does not fit the definition's indexes, or null: the player splits the clip at the sample of each
        // index, so every part between them, the first and the last included, needs at least one sample.
        public static string ClipProblem(int samples, int frequency, double[] indexes) {
            if (samples <= 0 || frequency <= 0) return "its loaded audio clip is empty";
            var previous = 0;
            foreach (var index in indexes ?? new double[0]) {
                var sample = (int)(index * frequency);
                if (sample <= previous || sample >= samples)
                    return "its audio index " + ShownNumber.Text(index) + " s does not split its clip of " + ShownNumber.Text((double)samples / frequency) + " s into parts of at least one sample";
                previous = sample;
            }
            return null;
        }
    }
}
