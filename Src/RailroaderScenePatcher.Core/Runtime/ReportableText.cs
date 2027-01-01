// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;

namespace RailroaderScenePatcher.Core.Runtime;

public enum ReportTo
{
    Nobody,
    PatcherAuthor,
    PatcherAuthorWithPlayerLog,
    ModAuthor,
    ModAuthorOtherwise,
    ListedModAuthors,
}

public readonly struct ReportableText
{
    readonly string? text;
    readonly PatchSource? mod;

    public ReportableText(string? text, ReportTo reportTo = ReportTo.Nobody, PatchSource? mod = null)
    {
        this.text = text;
        ReportTo = reportTo;
        this.mod = mod;
    }

    public string Text => text ?? "";
    public ReportTo ReportTo { get; }

    public string Shown =>
        ReportTo switch
        {
            ReportTo.Nobody => Text,
            ReportTo.PatcherAuthor => Text + " Report this to the Scene Patcher author.",
            ReportTo.PatcherAuthorWithPlayerLog => Text
                + " Report this to the Scene Patcher author and include the game's Player.log file.",
            ReportTo.ModAuthor => Text
                + " Report this to the mod author"
                + (String.IsNullOrWhiteSpace(mod?.Author) ? "" : ": " + mod?.Author)
                + "."
                + mod?.PublishedWebsite,
            ReportTo.ModAuthorOtherwise => Text + ", or report this to the mod author.",
            ReportTo.ListedModAuthors => Text + " Report this to the author of each listed mod.",
            _ => throw new ArgumentOutOfRangeException(nameof(ReportTo)),
        };

    internal string Embedded => ReportTo == ReportTo.PatcherAuthor ? Text : Shown;

    public static ReportableText Of(Exception failure) =>
        failure is ReportedException reported ? reported.Report : failure.Message;

    internal ReportableText After(string prefix) => new(prefix + Text, ReportTo, mod);

    public static implicit operator ReportableText(string? text) => new(text);
}

public class ReportedException : InvalidOperationException
{
    public ReportedException(string text, ReportTo reportTo)
        : this(new ReportableText(text, reportTo)) { }

    internal ReportedException(ReportableText report)
        : base(report.Shown)
    {
        Report = report;
    }

    public ReportableText Report { get; }
}
