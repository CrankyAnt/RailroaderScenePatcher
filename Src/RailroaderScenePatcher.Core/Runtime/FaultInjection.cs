// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
#if SCENE_PATCHER_FAULTS
using System;

namespace RailroaderScenePatcher.Core.Runtime {
    // Test-only fault injection (-p:SceneFaults=true). Mutation faults trip once and disarm; unreadable-group/parts stay armed per root.
    public static class FaultInjection {
        public const string AfterMutation = "after-mutation", DuringRestoration = "during-restoration";
        public const string BetweenAdditionSteps = "between-addition-steps";
        static readonly object gate = new object();
        static string armed;
        static bool failRestoration;
        public static string Armed { get { lock (gate) return armed; } }
        public static string LastTrip { get; private set; }
        // between-addition-steps interrupts crossing-coverage addition after creating spans and before creating the circuit,
        // skipping cleanup/restoration.
        public static void Arm(string point) {
            if (point != AfterMutation && point != DuringRestoration && point != BetweenAdditionSteps)
                throw new ArgumentException("Unknown fault point: " + point);
            lock (gate) {
                armed = point;
                failRestoration = false;
            }
        }
        public static void Disarm() {
            lock (gate) {
                armed = null;
                failRestoration = false;
                unreadableGroup = null;
                unreadableParts = null;
            }
        }
        static string unreadableGroup;
        public static string UnreadableGroup { get { lock (gate) return unreadableGroup; } }
        // Keep root as typed because scene object names may have leading or trailing spaces.
        public static void ArmUnreadableGroup(string root) {
            if (String.IsNullOrWhiteSpace(root)) throw new ArgumentException("A top scene object is required", nameof(root));
            lock (gate) unreadableGroup = root;
        }
        static string unreadableParts;
        public static string UnreadableParts { get { lock (gate) return unreadableParts; } }
        public static void ArmUnreadableParts(string root) {
            if (String.IsNullOrWhiteSpace(root)) throw new ArgumentException("A top scene object is required", nameof(root));
            lock (gate) unreadableParts = root;
        }
        internal static void TripUnreadableGroup(Func<string> root) {
            if (TripsFor(root, () => unreadableGroup, "unreadable-group")) throw new InjectedFault("Injected unreadable group", false);
        }
        internal static void TripUnreadableParts(Func<string> root) {
            if (TripsFor(root, () => unreadableParts, "unreadable-parts")) throw new InjectedFault("Injected unreadable parts", false);
        }
        static bool TripsFor(Func<string> root, Func<string> armedAt, string point) {
            string armedRoot;
            lock (gate) armedRoot = armedAt();
            if (armedRoot == null) return false;
            var read = root();
            lock (gate) {
                if (read == null || !String.Equals(read, armedAt(), StringComparison.Ordinal)) return false;
                LastTrip = "Tripped " + point + " for " + read + " at " + DateTime.UtcNow.ToString("O");
            }
            return true;
        }
        internal static void TripAfterMutation() {
            lock (gate) {
                if (armed != AfterMutation && armed != DuringRestoration) return;
                failRestoration = armed == DuringRestoration;
                LastTrip = "Tripped " + armed + " at " + DateTime.UtcNow.ToString("O");
                armed = null;
            }
            throw new InjectedFault("Injected fault after mutation", false);
        }
        internal static void TripBetweenAdditionSteps() {
            lock (gate) {
                if (armed != BetweenAdditionSteps) return;
                failRestoration = true;
                LastTrip = "Tripped " + armed + " at " + DateTime.UtcNow.ToString("O");
                armed = null;
            }
            throw new InjectedFault("Injected interruption between the steps of a detection addition", true);
        }
        internal static void TripRestoration() {
            lock (gate) {
                if (!failRestoration) return;
                failRestoration = false;
            }
            throw new InjectedFault("Injected fault during restoration", false);
        }
        // Clear pending failRestoration if an attempt ended without restoring (e.g. inside Recheck).
        internal static void EndAttempt() { lock (gate) failRestoration = false; }
        internal static bool IsInterruption(Exception e) => e is InjectedFault fault && fault.Interruption;
        sealed class InjectedFault : Exception {
            internal InjectedFault(string message, bool interruption) : base(message) { Interruption = interruption; }
            internal bool Interruption { get; }
        }
    }
}
#endif
