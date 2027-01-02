// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing;

internal sealed class EditBatch
{
    List<Action>? captured,
        restored;

    internal bool TryCapture(Action step)
    {
        if (captured == null)
            return false;
        captured.Add(step);
        return true;
    }

    internal void WhenRefused(Action restore) => restored?.Add(restore);

    internal (Outcome Outcome, IReadOnlyList<Action> Steps) Run(Func<Outcome> edits, Action? rolledBack)
    {
        var steps = new List<Action>();
        var restores = restored = new List<Action>();
        Outcome outcome;
        try
        {
            outcome = Capture(steps, edits);
        }
        finally
        {
            restored = null;
        }
        if (outcome.Applied)
            return (outcome, steps);
        Reverse(steps);
        foreach (var restore in restores)
            restore();
        rolledBack?.Invoke();
        return (outcome, Array.Empty<Action>());
    }

    internal IReadOnlyList<Action> Reverse(IReadOnlyList<Action> steps)
    {
        var inverse = new List<Action>();
        return Capture(inverse, () =>
        {
            for (var i = steps.Count - 1; i >= 0; i--)
                steps[i]();
            return inverse;
        });
    }

    T Capture<T>(List<Action> into, Func<T> run)
    {
        captured = into;
        try
        {
            return run();
        }
        finally
        {
            captured = null;
        }
    }
}
