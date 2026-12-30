// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.Families.Crossings;

public enum CircuitIntent
{
    Cover,
    Detach,
    Clear,
}

public sealed class CircuitForm
{
    (string Draft, CircuitIntent Intent)? chosen;

    public CircuitDraft Draft { get; } = new CircuitDraft();
    public CircuitKey? Circuit { get; private set; }
    public string AdditionId { get; set; } = "";
    public CircuitIntent Intent =>
        chosen is { } choice && choice.Draft == Draft.Stamp ? choice.Intent : CircuitIntent.Cover;
    internal bool Changed => AdditionId.Length != 0 || Draft.Changed;

    public void Open(CircuitKey? circuit, CircuitCoverage? value, ICircuitTrack? routes)
    {
        Circuit = circuit;
        AdditionId = "";
        Draft.Open(value, routes);
    }

    public void Choose(CircuitIntent intent) => chosen = (Draft.Stamp, intent);

    internal (string, CircuitIntent, string, string?) Stamp(string? surroundings) =>
        (AdditionId, Intent, Draft.Stamp, surroundings);
}

public sealed class CircuitPreview
{
    readonly (string, CircuitIntent, string, string?) stamp;

    internal CircuitPreview(
        TargetIdentity crossing,
        CircuitKey circuit,
        CircuitCoverage? value,
        CircuitFault? fault,
        CoveragePreview? coverage,
        (string, CircuitIntent, string, string?) stamp
    )
    {
        Crossing = crossing;
        Circuit = circuit;
        Value = value;
        Fault = fault;
        Coverage = coverage;
        this.stamp = stamp;
    }

    internal TargetIdentity Crossing { get; }
    public CircuitKey Circuit { get; }
    public CircuitCoverage? Value { get; }
    public CircuitFault? Fault { get; }
    public CoveragePreview? Coverage { get; }
    public bool Applies => Fault == null && Coverage is { Unchanged: false };

    public bool Shows(CircuitForm form, string? surroundings) => stamp.Equals(form.Stamp(surroundings));
}
