// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families.Crossings;
using RailroaderScenePatcher.Core.Runtime;

static class CrossingBellChoiceTests
{
    const string Custom = "example/dutch-bell";

    public static void Run()
    {
        ChoicesChangeOnlyTheChosenCrossingAndSurviveReload();
        AMissingDefinitionIsRefusedWithoutChangingTheCrossing();
        AFailureAfterTheChoiceRestoresTheEarlierBell();
        Console.WriteLine("PASS: crossing bell choice");
    }

    static void ChoicesChangeOnlyTheChosenCrossingAndSurviveReload()
    {
        foreach (var choice in new[] { Custom, CrossingBellChoice.None, CrossingBellChoice.Default })
        {
            var (f, bells, session, mapEditor, store) = Make();
            Check(
                session
                    .CrossingBellOptions(CoverageKit.Crossing)
                    .Select(o => o.Identifier)
                    .SequenceEqual(new[] { CrossingBellChoice.None, CrossingBellChoice.Default, Custom }),
                "The crossing offers both built-in identifiers and the pack definition"
            );
            var outcome = session.SetCrossingBell(CoverageKit.Crossing, choice);
            Check(outcome.Applied, choice + " applies: " + outcome.Error);
            Check(session.CrossingBell(CoverageKit.Crossing) == choice, choice + " is the crossing's bell");
            Check(session.RecordedCrossingBell(CoverageKit.Crossing) == choice, choice + " is recorded in the file");
            Check(bells.Selected[f.Other] == CrossingBellChoice.Default, choice + " leaves the other crossing alone");
            Check(mapEditor.Save() == null, choice + " saves");

            var fresh = Make(store.Patch);
            var reloaded = new PatchEngine(fresh.f.Scene).Apply(store.Patch);
            Check(reloaded.Outcomes.Values.Single().Applied, choice + " reloads");
            Check(fresh.bells.Selected[fresh.f.Crossing] == choice, choice + " is the bell after reload");
            Check(
                fresh.bells.Selected[fresh.f.Other] == CrossingBellChoice.Default,
                choice + " reloads onto the chosen crossing only"
            );
        }
    }

    static void AMissingDefinitionIsRefusedWithoutChangingTheCrossing()
    {
        foreach (
            var (name, items) in new (string Case, string Items)[]
            {
                ("only the bell", Bell("missing-bell", "example/missing-bell", null)),
                (
                    "the bell with a coverage detach",
                    Bell("missing-bell", "example/missing-bell", "{\"Pipr\":{\"detach\":true}}")
                ),
            }
        )
        {
            var (f, bells, _, _, _) = Make();
            var before = Snapshot(f, bells);
            var outcome = CoverageKit.ApplyOne(f, items, "missing-bell");
            Check(!outcome.Applied && outcome.Cause == FailureCause.InvalidDefinition, name + " is refused");
            Check(Snapshot(f, bells) == before, name + " changes neither the bell nor the coverage");
        }
    }

    static void AFailureAfterTheChoiceRestoresTheEarlierBell()
    {
        foreach (
            var (earlier, choice) in new[]
            {
                (CrossingBellChoice.Default, Custom),
                (CrossingBellChoice.None, CrossingBellChoice.Default),
            }
        )
        {
            var (f, bells, session, _, _) = Make();
            bells.Selected[f.Crossing] = earlier;
            bells.FailAfterSet = true;
            var outcome = session.SetCrossingBell(CoverageKit.Crossing, choice);
            Check(!outcome.Applied, "A failure after " + choice + " is reported through the session");
            Check(bells.Selected[f.Crossing] == earlier, "The session restores " + earlier + " after " + choice);
            Check(bells.Selected[f.Other] == CrossingBellChoice.Default, "The other crossing keeps its bell");

            var engine = Make();
            engine.bells.Selected[engine.f.Crossing] = earlier;
            engine.bells.FailAfterSet = true;
            var result = new PatchEngine(engine.f.Scene).Apply(Doc(Bell("bell", choice, null)));
            Check(!result.Outcomes["bell"].Applied, "A failure after " + choice + " is reported by the engine");
            Check(
                engine.bells.Selected[engine.f.Crossing] == earlier,
                "The engine restores " + earlier + " after " + choice
            );
        }
    }

    static (
        CoverageKit.Fixture f,
        FakeBellWorld bells,
        PatchEditingSession session,
        NativeMapEditor mapEditor,
        Store store
    ) Make(string? patch = null)
    {
        var f = new CoverageKit.Fixture();
        var bells = new FakeBellWorld();
        bells.Selected[f.Crossing] = CrossingBellChoice.Default;
        bells.Selected[f.Other] = CrossingBellChoice.Default;
        f.Scene.Dispose();
        f.Scene = new CrossingCoverageScene(f.World, Capability.Unchecked, bellChoice: bells);
        var (_, session, mapEditor, store) = CoverageKit.Session(patch, f);
        return (f, bells, session, mapEditor, store);
    }

    static string Bell(string id, string bell, string? circuits) =>
        "\""
        + id
        + "\":{"
        + CoverageKit.Target()
        + ",\"relationships\":{\"crossingBell\":\""
        + bell
        + "\""
        + (circuits == null ? "" : ",\"crossingCoverage\":{\"circuits\":" + circuits + "}")
        + "},\"dependsOn\":[]}";

    static string Snapshot(CoverageKit.Fixture f, FakeBellWorld bells) =>
        bells.Selected[f.Crossing]
        + "|"
        + bells.Selected[f.Other]
        + "|"
        + String.Join(";", f.Crossing.Circuits.Select(CoverageKit.Fixture.Spans));

    internal sealed class FakeBellWorld : ICrossingBellChoiceWorld
    {
        public readonly Dictionary<object, string?> Selected = new Dictionary<object, string?>();
        public bool FailAfterSet;

        public string? BellDefinition(object target) => Selected.TryGetValue(target, out var bell) ? bell : null;

        public void CheckBellDefinition(object target, string identifier)
        {
            if (
                identifier != CrossingBellChoice.None
                && identifier != CrossingBellChoice.Default
                && identifier != Custom
            )
                throw CrossingBellChoice.Missing(identifier);
        }

        public void SetBellDefinition(object target, string? identifier)
        {
            Selected[target] = identifier;
            if (FailAfterSet)
                throw new InjectedFailureException("injected after the bell choice");
        }

        public IReadOnlyList<CrossingBellOption> BellOptions(object target) =>
            new[] { new CrossingBellOption(Custom, "Dutch crossing bell") };
    }
}
