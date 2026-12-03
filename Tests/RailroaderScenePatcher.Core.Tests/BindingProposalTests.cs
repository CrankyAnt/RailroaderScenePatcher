// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Linq;
using System;
using RailroaderScenePatcher.Core.Editing;

static class BindingProposalTests {
    internal static void Run() {
        // A 100 m line split at 40 m. The marker was at 65 m from the original end A.
        var replacement = new[] { ("west", 0d, 40d), ("east", 40d, 100d), ("siding", 110d, 130d) };
        BindingProposal At(double x) => BindingProposal.Find(replacement.Select(segment => {
            var point = Math.Max(segment.Item2, Math.Min(segment.Item3, x));
            return (new TrackLocation(segment.Item1, "a", point - segment.Item2), Math.Abs(point - x));
        }));
        var proposed = At(65).Candidates.Single();
        if (proposed.Segment != "east" || proposed.End != "a" || proposed.Distance != 25)
            throw new Exception("The original track point must resolve to east, end a, at 25 m.");
        if (!At(40).Candidates.Select(at => at.Segment).SequenceEqual(new[] { "east", "west" }))
            throw new Exception("At the split point, both locations must be offered.");
        if (At(200).Candidates.Count != 0)
            throw new Exception("A distant track must not be proposed.");
    }
}
