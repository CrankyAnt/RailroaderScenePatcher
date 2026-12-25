// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Editing;

namespace RailroaderScenePatcher.Core.Runtime;

public sealed class ReloadLocation
{
    internal ReloadLocation(JObject value, int controller)
    {
        RequestId = (string?)value["id"];
        Point = ((JArray)ReloadReturn.Member(value, "point")).Values<double>().ToArray<double>();
        View = (value["view"] as JArray)?.Values<double>().ToArray<double>();
        Requested = (int?)value["arriving"] == controller;
    }

    public string? RequestId { get; }
    public IReadOnlyList<double> Point { get; }
    public IReadOnlyList<double>? View { get; }
    public bool Requested { get; }

    const double ArrivalTolerance = 0.05;

    public bool ArrivedAt(IReadOnlyList<double> measured)
    {
        var dx = measured[0] - Point[0];
        var dz = measured[2] - Point[2];
        return dx * dx + dz * dz <= ArrivalTolerance * ArrivalTolerance;
    }
}

public sealed class ReloadReturn
{
    readonly string key;

    public ReloadReturn(string key = "crankyant/scene-patcher/editor-return")
    {
        this.key = key;
    }

    public string Capture(string mapId, int originController, double[] point, double[]? view, DateTime now)
    {
        if (String.IsNullOrEmpty(mapId) || !Finite(point) || (view != null && !Finite(view)))
            throw new ArgumentException("A return needs a map and finite map location");
        var id = Guid.NewGuid().ToString("N");
        Write(
            new JObject
            {
                ["id"] = id,
                ["map"] = mapId,
                ["origin"] = originController,
                ["point"] = new JArray(point),
                ["view"] = view == null ? null : new JArray(view),
                ["created"] = now.Ticks,
                ["expires"] = now.AddMinutes(5).Ticks,
            }
        );
        return id;
    }

    JObject? Read()
    {
        var text = AppDomain.CurrentDomain.GetData(key) as string;
        return text == null ? null : JObject.Parse(text);
    }

    void Write(JObject value)
    {
        AppDomain.CurrentDomain.SetData(key, value.ToString(Newtonsoft.Json.Formatting.None));
    }

    public ReloadLocation? Pending(string mapId, int controller, DateTime now)
    {
        var value = Read();
        if (value == null)
            return null;
        if (
            (string?)value["map"] != mapId
            || now.Ticks < Ticks(value, "created")
            || now.Ticks >= Ticks(value, "expires")
        )
        {
            Cancel();
            return null;
        }
        return controller == (int)Member(value, "origin") ? null : new ReloadLocation(value, controller);
    }

    public bool Active(DateTime now)
    {
        var value = Read();
        if (value == null)
            return false;
        if (now.Ticks < Ticks(value, "created") || now.Ticks >= Ticks(value, "expires"))
        {
            Cancel();
            return false;
        }
        return true;
    }

    public bool CanReload(DateTime now, Action<string>? feedback)
    {
        if (!Active(now))
            return true;
        feedback?.Invoke(
            "The Map Editor is still returning to your previous location. Wait for it to arrive or time out before reloading again."
        );
        return false;
    }

    public bool MarkRequested(string? requestId, string mapId, int controller, DateTime now)
    {
        var pending = Pending(mapId, controller, now);
        if (pending == null || pending.RequestId != requestId)
            return false;
        var value = Read();
        if (value == null)
            return false;
        value["arriving"] = controller;
        Write(value);
        return true;
    }

    internal static JToken Member(JObject value, string name) => value[name] ?? throw new ArgumentNullException(name);

    static long Ticks(JObject value, string name) => (long)Member(value, name);

    static bool Finite(double[]? point) =>
        point != null && point.Length == 3 && point.All(x => !Double.IsNaN(x) && !Double.IsInfinity(x));

    public void Cancel()
    {
        AppDomain.CurrentDomain.SetData(key, null);
    }
}
