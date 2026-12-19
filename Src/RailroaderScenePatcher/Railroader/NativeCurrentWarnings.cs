// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Game.Diagnostics;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Railroader;

internal class NativeCurrentWarnings : ICurrentWarnings
{
    public IEnumerable<CurrentWarning> Current =>
        MessageCollector.Shared == null
            ? Enumerable.Empty<CurrentWarning>()
            : MessageCollector
                .Shared.Messages.Where(m => !m.IsRemoved && m.Severity == MessageSeverity.Warning)
                .Select(Snapshot)
                .ToArray();

    internal static CurrentWarning Snapshot(DiagnosticMessage message) =>
        new CurrentWarning(message, message.Source, message.DeduplicationKey, message.Originator, message.Description);

    public void Remove(CurrentWarning row)
    {
        if (
            row.Token is DiagnosticMessage message
            && MessageCollector.Shared != null
            && MessageCollector.Shared.Messages.Contains(message)
        )
            MessageCollector.Shared.RemoveMessage(message);
    }
}

internal sealed class NativePatchDiagnostics : NativeCurrentWarnings, IPatchDiagnostics
{
    readonly Action<string, string, string> report;

    internal NativePatchDiagnostics(Action<string, string, string> report)
    {
        this.report = report;
    }

    public void Warning(PatchFailure failure) =>
        report(failure.DiagnosticKey, failure.Message, failure.ModIdentifier + ":Data/scene-patches.json");
}
