// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core.Editing;

/// <summary>
/// The one exit question a Map Editor attachment can have open. Only the request that opened the question can continue,
/// and only once; a withdrawn or answered question continues nothing.
/// </summary>
public sealed class PendingExit {
    Action? leave;
    int asked;

    public bool Open => leave != null;

    /// <summary>Opens a question that continues <paramref name="request"/> on Exit; returns 0 while another question is open.</summary>
    public int Ask(Action request) {
        if (leave != null) return 0;
        leave = request ?? throw new ArgumentNullException(nameof(request));
        return ++asked;
    }

    /// <summary>
    /// Closes the open question if it is <paramref name="question"/>, then continues its request when <paramref name="exit"/> is true.
    /// </summary>
    public void Answer(int question, bool exit) {
        if (question != asked || leave is not { } request) return;
        leave = null;
        if (exit) request();
    }

    /// <summary>Closes the open question without continuing its request; a later answer to it does nothing.</summary>
    public void Withdraw() { leave = null; asked++; }
}
