// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
#if SCENE_PATCHER_FAULTS
using System;

namespace RailroaderScenePatcher.Core.Runtime;

public static class FaultInjection
{
    public const string AfterMutation = "after-mutation",
        DuringRestoration = "during-restoration",
        BetweenAdditionSteps = "between-addition-steps",
        AfterTakingOver = "after-taking-over";
    static readonly object gate = new object();
    static string? armed;
    static bool failRestoration;
    public static string? Armed
    {
        get
        {
            lock (gate)
                return armed;
        }
    }
    public static string? LastTrip { get; private set; }

    public static void Arm(string point)
    {
        if (
            point != AfterMutation
            && point != DuringRestoration
            && point != BetweenAdditionSteps
            && point != AfterTakingOver
        )
            throw new ArgumentException("Unknown fault point: " + point);
        lock (gate)
        {
            armed = point;
            failRestoration = false;
        }
    }

    public static void Disarm()
    {
        lock (gate)
        {
            armed = null;
            failRestoration = false;
            unreadableGroup = null;
            unreadableParts = null;
        }
    }

    static string? unreadableGroup;
    public static string? UnreadableGroup
    {
        get
        {
            lock (gate)
                return unreadableGroup;
        }
    }

    public static void ArmUnreadableGroup(string root)
    {
        if (String.IsNullOrWhiteSpace(root))
            throw new ArgumentException("A top scene object is required", nameof(root));
        lock (gate)
            unreadableGroup = root;
    }

    static string? unreadableParts;
    public static string? UnreadableParts
    {
        get
        {
            lock (gate)
                return unreadableParts;
        }
    }

    public static void ArmUnreadableParts(string root)
    {
        if (String.IsNullOrWhiteSpace(root))
            throw new ArgumentException("A top scene object is required", nameof(root));
        lock (gate)
            unreadableParts = root;
    }

    internal static void TripUnreadableGroup(Func<string?> root)
    {
        if (TripsFor(root, () => unreadableGroup, "unreadable-group"))
            throw new InjectedFault("Injected unreadable group", false);
    }

    internal static void TripUnreadableParts(Func<string?> root)
    {
        if (TripsFor(root, () => unreadableParts, "unreadable-parts"))
            throw new InjectedFault("Injected unreadable parts", false);
    }

    static bool TripsFor(Func<string?> root, Func<string?> armedAt, string point)
    {
        string? armedRoot;
        lock (gate)
            armedRoot = armedAt();
        if (armedRoot == null)
            return false;
        var read = root();
        lock (gate)
        {
            if (read == null || !String.Equals(read, armedAt(), StringComparison.Ordinal))
                return false;
            LastTrip = "Tripped " + point + " for " + read + " at " + DateTime.UtcNow.ToString("O");
        }
        return true;
    }

    internal static void TripAfterMutation()
    {
        string point;
        lock (gate)
        {
            if (armed != AfterMutation && armed != DuringRestoration)
                return;
            point = armed == DuringRestoration ? DuringRestoration : AfterMutation;
            failRestoration = point == DuringRestoration;
            LastTrip = "Tripped " + point + " at " + DateTime.UtcNow.ToString("O");
            armed = null;
        }
        throw new InjectedFault("Injected fault at the " + point + " fault point", false);
    }

    internal static void TripBetweenAdditionSteps()
    {
        lock (gate)
        {
            if (armed != BetweenAdditionSteps)
                return;
            failRestoration = true;
            LastTrip = "Tripped " + armed + " at " + DateTime.UtcNow.ToString("O");
            armed = null;
        }
        throw new InjectedFault("Injected interruption between the steps of a detection addition", true);
    }

    internal static void TripAfterTakingOver()
    {
        lock (gate)
        {
            if (armed != AfterTakingOver)
                return;
            LastTrip = "Tripped " + armed + " at " + DateTime.UtcNow.ToString("O");
            armed = null;
        }
        throw new InjectedFault("Injected fault at the " + AfterTakingOver + " fault point", false);
    }

    internal static void TripRestoration()
    {
        lock (gate)
        {
            if (!failRestoration)
                return;
            failRestoration = false;
        }
        throw new InjectedFault("Injected fault at the " + DuringRestoration + " fault point", false);
    }

    internal static void EndAttempt()
    {
        lock (gate)
            failRestoration = false;
    }

    internal static bool IsInterruption(Exception e) => e is InjectedFault fault && fault.Interruption;

    sealed class InjectedFault : Exception
    {
        internal InjectedFault(string message, bool interruption)
            : base(message)
        {
            Interruption = interruption;
        }

        internal bool Interruption { get; }
    }
}
#endif
