// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core.Editing;

public sealed class PendingExit
{
    Action? leave;
    int asked;

    public bool Open => leave != null;

    public int Ask(Action request)
    {
        if (leave != null)
            return 0;
        leave = request ?? throw new ArgumentNullException(nameof(request));
        return ++asked;
    }

    public void Answer(int question, bool exit)
    {
        if (question != asked || leave is not { } request)
            return;
        leave = null;
        if (exit)
            request();
    }

    public void Withdraw()
    {
        leave = null;
        asked++;
    }
}
