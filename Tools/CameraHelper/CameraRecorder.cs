// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;

namespace CameraHelper;

internal sealed class CameraRecorder
{
    public const double MaxSeconds = 120;
    const double FocusSeconds = 60,
        SavedSeconds = 3;
    const int ExpectedFrames = 30000;

    readonly struct Sample
    {
        public Sample(double seconds, CameraView view, PointerPlace pointer)
        {
            Seconds = seconds;
            View = view;
            Pointer = pointer;
        }

        public readonly double Seconds;
        public readonly CameraView View;
        public readonly PointerPlace Pointer;
    }

    sealed class Run
    {
        public Run(string id, string file, double limit, double countdown, double giveUp)
        {
            Id = id;
            File = file;
            Limit = limit;
            Countdown = countdown;
            GiveUp = giveUp;
        }

        public readonly string Id,
            File;
        public readonly double Limit,
            Countdown,
            GiveUp;
        public readonly List<Sample> Samples = new List<Sample>(ExpectedFrames);
        public double? CountsFrom,
            Started;
        public DateTime StartUtc;
        public double Elapsed;
    }

    readonly CameraCommands commands;
    readonly Func<DateTime> clock;
    readonly Func<double> seconds;
    readonly Action<string, JObject> answer;
    readonly Action<string, string> reject;
    Run? run;
    string noticeText = "";
    int noticeNumber = -1;
    double noticeUntil;

    public CameraRecorder(
        CameraCommands commands,
        Func<DateTime> clock,
        Func<double> seconds,
        Action<string, JObject> answer,
        Action<string, string> reject
    )
    {
        this.commands = commands;
        this.clock = clock;
        this.seconds = seconds;
        this.answer = answer;
        this.reject = reject;
    }

    public bool Running => run != null;

    public string? Notice => run != null || seconds() < noticeUntil ? noticeText : null;

    public void Start(string id, JObject q, string file)
    {
        var limit = JsonFields.Number(q, "seconds");
        var countdown = JsonFields.Number(q, "countdownSeconds");
        if (!(limit >= 1 && limit <= MaxSeconds))
            throw new InvalidDataException("seconds must be from 1 to 120");
        if (!(countdown >= 0 && countdown <= 30))
            throw new InvalidDataException("countdownSeconds must be from 0 to 30");
        commands.Shown();
        run = new Run(id, file, limit, countdown, seconds() + FocusSeconds);
    }

    public void Tick()
    {
        if (!(run is { } r))
            return;
        var now = seconds();
        var focused = commands.Focused;
        if (r.Started == null)
        {
            if (!focused)
            {
                r.CountsFrom = null;
                Say("Alt+Tab or click the title bar to start", -1);
                if (now >= r.GiveUp)
                    Abort("the game got no focus within 60 seconds");
                return;
            }
            r.CountsFrom ??= now;
            var left = r.Countdown - (now - r.CountsFrom.Value);
            if (left > 0)
            {
                Say("Recording starts in ", (int)Math.Ceiling(left));
                return;
            }
            r.Started = now;
            r.StartUtc = clock();
        }
        r.Elapsed = now - r.Started.Value;
        if (!focused)
            Finish(r, "the game lost focus");
        else if (r.Elapsed > r.Limit)
            Finish(r, "the set length was reached");
        else
            Say("Recording, seconds left: ", (int)Math.Ceiling(r.Limit - r.Elapsed));
    }

    public void LateTick()
    {
        if (!(run is { Started: { } } r))
            return;
        CameraView view;
        try
        {
            view = commands.Shown();
        }
        catch (InvalidOperationException e)
        {
            Finish(r, e.Message);
            return;
        }
        if (commands.Pointer() is { } pointer)
            r.Samples.Add(new Sample(r.Elapsed, view, pointer));
    }

    public void Abort(string reason)
    {
        if (!(run is { } r))
            return;
        run = null;
        reject(r.Id, reason);
    }

    void Finish(Run r, string ended)
    {
        if (r.Samples.Count < 2)
        {
            Abort("nothing was recorded: " + ended);
            return;
        }
        run = null;
        try
        {
            File.WriteAllText(r.File, Csv(r), new UTF8Encoding(false));
        }
        catch (Exception e)
        {
            reject(r.Id, "the recording could not be written: " + e.Message);
            return;
        }
        Say("Recording saved", -1);
        noticeUntil = seconds() + SavedSeconds;
        var last = r.Samples[r.Samples.Count - 1];
        answer(
            r.Id,
            new JObject
            {
                ["action"] = "record",
                ["file"] = r.File,
                ["frames"] = r.Samples.Count,
                ["durationSeconds"] = Math.Round(last.Seconds - r.Samples[0].Seconds, 3),
                ["ended"] = ended,
                ["line"] = CameraMath.Line(last.View),
            }
        );
    }

    static string Csv(Run r)
    {
        var text = new StringBuilder("utc,x,y,z,yaw,pitch,distance,pointerX,pointerY\n");
        foreach (var s in r.Samples)
        {
            var at = r.StartUtc.TimeOfDay + TimeSpan.FromTicks((long)Math.Round(s.Seconds * TimeSpan.TicksPerSecond));
            var v = s.View;
            text.AppendFormat(
                CultureInfo.InvariantCulture,
                "{0:hh\\:mm\\:ss\\.fffffff},{1:0.####},{2:0.####},{3:0.####},{4:0.####},{5:0.####},{6:0.####},{7:0.######},{8:0.######}\n",
                at,
                v.X,
                v.Y,
                v.Z,
                v.Yaw,
                v.Pitch,
                v.Distance,
                s.Pointer.FromLeft,
                s.Pointer.FromTop
            );
        }
        return text.ToString();
    }

    void Say(string text, int number)
    {
        if (number == noticeNumber && (number >= 0 || text == noticeText))
            return;
        noticeNumber = number;
        noticeText = number < 0 ? text : text + number.ToString(CultureInfo.InvariantCulture);
    }
}
