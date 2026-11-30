// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;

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
}
