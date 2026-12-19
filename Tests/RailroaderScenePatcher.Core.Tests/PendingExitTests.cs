// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Editing;

static class PendingExitTests
{
    internal static void Run()
    {
        OneExitQuestionContinuesOnlyItsOwnRequest();
        Console.WriteLine("PASS: one exit question at a time continues only the request that opened it");
    }

    static void OneExitQuestionContinuesOnlyItsOwnRequest()
    {
        foreach (
            var (name, steps, expected) in new (string, Action<PendingExit, Func<string, Action>>, string)[]
            {
                ("Exit continues the request", (exit, leave) => exit.Answer(exit.Ask(leave("A")), true), "A"),
                ("Cancel continues nothing", (exit, leave) => exit.Answer(exit.Ask(leave("A")), false), ""),
                (
                    "a fresh request after Cancel opens its own question",
                    (exit, leave) =>
                    {
                        exit.Answer(exit.Ask(leave("A")), false);
                        exit.Answer(exit.Ask(leave("B")), true);
                    },
                    "B"
                ),
                (
                    "a second request while the question is open gets no question",
                    (exit, leave) =>
                    {
                        var first = exit.Ask(leave("A"));
                        Assert(exit.Ask(leave("B")) == 0, "the second request is refused");
                        exit.Answer(first, true);
                    },
                    "A"
                ),
                (
                    "a refused request leaves nothing behind after Cancel",
                    (exit, leave) =>
                    {
                        var first = exit.Ask(leave("A"));
                        exit.Ask(leave("B"));
                        exit.Answer(first, false);
                        exit.Answer(first + 1, true);
                    },
                    ""
                ),
                (
                    "a second answer runs nothing",
                    (exit, leave) =>
                    {
                        var first = exit.Ask(leave("A"));
                        exit.Answer(first, true);
                        exit.Answer(first, true);
                    },
                    "A"
                ),
                (
                    "withdrawing invalidates the open question",
                    (exit, leave) =>
                    {
                        var first = exit.Ask(leave("A"));
                        exit.Withdraw();
                        exit.Answer(first, true);
                    },
                    ""
                ),
                (
                    "an answer to a withdrawn question doesn't continue a newer one",
                    (exit, leave) =>
                    {
                        var first = exit.Ask(leave("A"));
                        exit.Withdraw();
                        var b = leave("B");
                        var bRan = false;
                        var second = exit.Ask(() =>
                        {
                            bRan = true;
                            b();
                        });
                        exit.Answer(first, true);
                        Assert(exit.Open && !bRan, "the answer to the withdrawn question leaves B open and not run");
                        exit.Answer(second, true);
                    },
                    "B"
                ),
                (
                    "a failing continuation closes the question",
                    (exit, leave) =>
                    {
                        try
                        {
                            exit.Answer(exit.Ask(() => throw new InvalidOperationException("fails")), true);
                        }
                        catch (InvalidOperationException) { }
                        exit.Answer(exit.Ask(leave("B")), true);
                    },
                    "B"
                ),
            }
        )
        {
            var exit = new PendingExit();
            var ran = new List<string>();
            steps(exit, request => () => ran.Add(request));
            var continued = String.Join(",", ran);
            Assert(continued == expected && !exit.Open, name + ": continued " + continued + ", expected " + expected);
        }
    }
}
