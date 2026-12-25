// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace RailroaderScenePatcher.Core.Runtime;

public interface ILogWindowOutput
{
    bool Ready { get; }
    void Warning(string originator, string message, string key);
    void Notice(string originator, string message, string key);
}

public sealed class LogWindowMessages
{
    sealed class Row
    {
        internal Row(string key, string originator, string message, bool notice, string? load)
        {
            Key = key;
            Originator = originator;
            Message = message;
            Notice = notice;
            Load = load;
        }

        internal string Key { get; }
        internal string Originator { get; set; }
        internal string Message { get; set; }
        internal bool Notice { get; }
        internal string? Load { get; }
    }

    static string In(Row row) => row.Load == null ? "" : row.Load + ": ";

    readonly ILogWindowOutput output;
    readonly List<Row> pending = new List<Row>();
    readonly HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);

    public LogWindowMessages(ILogWindowOutput output)
    {
        this.output = output ?? throw new ArgumentNullException(nameof(output));
    }

    public void Warning(string key, string originator, string message) => Add(key, originator, message, false);

    public void Notice(string key, string originator, string message)
    {
        var waiting = pending.FirstOrDefault(r => r.Notice && r.Key == key);
        if (waiting != null)
        {
            waiting.Originator = originator;
            waiting.Message = message;
            Flush();
            return;
        }
        Add(key, originator, message, true, true);
    }

    void Add(string key, string originator, string message, bool notice, bool replace = false)
    {
        if (!replace && !seen.Add("w/" + key))
            return;
        pending.Add(new Row(key, originator, message, notice, LoadAttempt.Current));
        Flush();
    }

    public bool HasPending => pending.Count != 0;

    public void Flush()
    {
        bool ready;
        try
        {
            ready = output.Ready;
        }
        catch
        {
            ready = false;
        }
        if (!ready)
            return;
        while (pending.Count != 0)
        {
            var row = pending[0];
            try
            {
                if (row.Notice)
                    output.Notice(row.Originator, row.Message, row.Key);
                else
                    output.Warning(row.Originator, row.Message, row.Key);
            }
            catch (Exception e)
            {
                PatcherLog.Debug(() =>
                    In(row)
                    + "Couldn't show a message in the Log window. Row "
                    + row.Key
                    + " from "
                    + row.Originator
                    + ": "
                    + e
                );
                Abandon();
                return;
            }
            pending.RemoveAt(0);
        }
    }

    public void Abandon()
    {
        var rows = pending.ToArray();
        pending.Clear();
        foreach (var row in rows)
        {
            var warning = In(row) + "Couldn't show a message in the Log window: " + row.Originator + ": " + row.Message;
            PatcherLog.Warning(
                warning.EndsWith(PatcherLog.ReportToAuthor, StringComparison.Ordinal)
                    ? warning
                    : warning + " " + PatcherLog.ReportToAuthor
            );
        }
    }
}
