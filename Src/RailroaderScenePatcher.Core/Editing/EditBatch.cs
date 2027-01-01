// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Editing;

internal sealed class EditBatch
{
    List<Action>? captured;

    internal bool TryCapture(Action step)
    {
        if (captured == null)
            return false;
        captured.Add(step);
        return true;
    }

    internal (Outcome Outcome, IReadOnlyList<Action> Steps) Run(Func<Outcome> edits, Action? rolledBack)
    {
        var steps = new List<Action>();
        var outcome = Capture(steps, edits);
        if (outcome.Applied)
            return (outcome, steps);
        Reverse(steps);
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
