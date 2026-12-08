// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections.Generic;
using System.Linq;
using System;
using Game.Diagnostics;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Railroader {
    internal sealed class NativePatchDiagnostics : NativeCurrentWarnings, IPatchDiagnostics {
        readonly Action<string, string, string> report;

        internal NativePatchDiagnostics(Action<string, string, string> report) { this.report = report; }
        public void Warning(PatchFailure failure) =>
            report(failure.DiagnosticKey, failure.Message, $"{failure.ModIdentifier}:Data/scene-patches.json");
    }

    internal class NativeCurrentWarnings : ICurrentWarnings {
        public IEnumerable<CurrentWarning> Current {
            get {
                var collector = MessageCollector.Shared;
                if (collector == null) return Enumerable.Empty<CurrentWarning>();
                return collector.Messages
                    .Where(message => !message.IsRemoved && message.Severity == MessageSeverity.Warning)
                    .Select(Snapshot)
                    .ToArray();
            }
        }
        internal static CurrentWarning Snapshot(DiagnosticMessage message) =>
            new CurrentWarning(message, message.Source, message.DeduplicationKey, message.Originator, message.Description);
        public void Remove(CurrentWarning row) {
            var message = row.Token as DiagnosticMessage;
            var collector = MessageCollector.Shared;
            if (message != null && collector != null && collector.Messages.Contains(message)) collector.RemoveMessage(message);
        }
    }
}
