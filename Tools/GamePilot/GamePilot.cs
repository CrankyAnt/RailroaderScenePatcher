// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Game.Mow;
using Game.Save;
using Game.State;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Railroader.Modding;
using TMPro;
using Track;
using UI.Common;
using UnityEngine;

namespace GamePilot;

public sealed class GamePilotEntry : IModEntryPoint
{
    public void OnModLoad(IModContext context)
    {
        // The Map Editor's Load Mod unloads and loads every mod; one pilot object per process is enough.
        if (UnityEngine.Object.FindFirstObjectByType<GamePilotBehaviour>() != null)
            return;
        var path = Path.Combine(context.ModDirectory, "GamePilot.config.json");
        if (!File.Exists(path))
        {
            GamePilotBehaviour.Log("No GamePilot.config.json; requests are off");
            return;
        }
        var dir = (string?)JObject.Parse(File.ReadAllText(path))["requestDirectory"] ?? "";
        if (dir.Length == 0)
        {
            GamePilotBehaviour.Log("GamePilot.config.json lacks requestDirectory");
            return;
        }
        var host = new GameObject("GameTest game pilot");
        UnityEngine.Object.DontDestroyOnLoad(host);
        host.AddComponent<GamePilotBehaviour>().Init(dir);
    }

    public void OnModUnload() { }
}

// Answers requests in the order they come. One that takes time, such as a train that drives, doesn't hold up the next.
// Request: <dir>/Game-<32 hex>.request.json {"id","action","target"?,...}. Result: <dir>/Game-<id>.result.json.
public sealed class GamePilotBehaviour : MonoBehaviour
{
    const string TestHome = @"C:\TMP\RailroaderMapResearch\RuntimeHome";
    string dir = "";
    float next;
    readonly List<(string id, float deadline, IEnumerator<JObject?> steps)> running =
        new List<(string, float, IEnumerator<JObject?>)>();

    static readonly Dictionary<string, Func<JObject, JObject>> AtOnce = new Dictionary<string, Func<JObject, JObject>>(
        StringComparer.OrdinalIgnoreCase
    )
    {
        ["Save"] = Railroad.Save,
        ["SetTime"] = Railroad.SetTime,
        ["PassTime"] = Railroad.PassTime,
        ["ClearLog"] = Railroad.ClearLog,
        ["PlaceTrain"] = Trains.Place,
        ["ShowTrains"] = Trains.Show,
        ["RemoveTrains"] = Trains.Remove,
        ["Supply"] = Loads.Supply,
        ["EmptyLoads"] = Loads.Empty,
        ["FillCars"] = Loads.Fill,
        ["StartMilestone"] = Milestones.Start,
        ["CompleteMilestone"] = Milestones.Complete,
        ["BuildPhase"] = Milestones.BuildPhase,
        ["TrackState"] = Milestones.TrackState,
        ["MapFeature"] = Milestones.Feature,
        ["Materials"] = Reports.Materials,
        ["Report"] = Reports.Report,
    };

    // These yield null until they yield their result.
    static readonly Dictionary<string, Func<JObject, IEnumerator<JObject?>>> TakesTime = new Dictionary<
        string,
        Func<JObject, IEnumerator<JObject?>>
    >(StringComparer.OrdinalIgnoreCase)
    {
        ["OpenEditor"] = Railroad.OpenEditor,
        ["New"] = Railroad.New,
        ["Load"] = Railroad.Load,
        ["DriveTrain"] = Trains.Drive,
    };
    static readonly HashSet<string> NeedsNoWorld = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "OpenEditor",
        "New",
        "Load",
    };

    internal static void Log(string text) => Debug.Log("[GamePilot] " + text);

    internal void Init(string requestDirectory)
    {
        dir = requestDirectory;
        Directory.CreateDirectory(dir);
        Log("Ready; requests in " + dir);
    }

    void Update()
    {
        if (Time.realtimeSinceStartup < next)
            return;
        next = Time.realtimeSinceStartup + 0.2f;
        foreach (var file in Directory.GetFiles(dir, "Game-*.request.json").OrderBy(File.GetCreationTimeUtc))
            Take(file);
        foreach (var action in running.ToArray())
            if (Advance(action.id, action.deadline, action.steps))
                running.Remove(action);
    }

    void Take(string file)
    {
        var match = Regex.Match(Path.GetFileName(file), "\\AGame-([a-f0-9]{32})\\.request\\.json\\z");
        var id = match.Success ? match.Groups[1].Value : null;
        try
        {
            JObject q;
            try
            {
                q = JObject.Parse(File.ReadAllText(file, Encoding.UTF8));
            }
            finally
            {
                File.Delete(file);
            }
            if (id == null || (string?)q["id"] != id)
                throw new InvalidDataException("request id must be 32 lowercase hex digits and match the file name");
            if (
                !Path.GetFullPath(SaveStore.DefaultSavesRoot)
                    .StartsWith(TestHome + @"\", StringComparison.OrdinalIgnoreCase)
            )
                throw new InvalidOperationException("refused: not the test home " + SaveStore.DefaultSavesRoot);
            var action = Request.Text(q, "action");
            Log($"request {id} {action}");
            if (!NeedsNoWorld.Contains(action) && !Railroad.WorldOpen)
                throw new InvalidOperationException("no world loaded");
            if (AtOnce.TryGetValue(action, out var atOnce))
                Answer(id, atOnce(q));
            else if (TakesTime.TryGetValue(action, out var takesTime))
                // Gives up before the script does, so that the script gets the reason.
                running.Add(
                    (id, Time.realtimeSinceStartup + (float)Request.Number(q, "timeoutSeconds") - 2f, takesTime(q))
                );
            else
                throw new InvalidDataException("unknown action " + action);
        }
        catch (Exception e)
        {
            if (id != null)
                Reject(id, e);
            else
                Log("request rejected: " + e.Message);
        }
    }

    // True when the action has ended.
    bool Advance(string id, float deadline, IEnumerator<JObject?> steps)
    {
        try
        {
            if (OpenDialog() is string dialog)
                throw new InvalidOperationException("the game shows a dialog: " + dialog);
            if (Time.realtimeSinceStartup > deadline)
                throw new TimeoutException("not finished in time");
            if (steps.MoveNext() && steps.Current == null)
                return false;
            Answer(id, steps.Current ?? throw new InvalidOperationException("the action ended without a result"));
        }
        catch (Exception e)
        {
            Reject(id, e);
        }
        return true;
    }

    // The game waits for an answer to a dialog, such as the one about a mod that a save misses. Nothing here answers it.
    static string? OpenDialog()
    {
        var alert = FindFirstObjectByType<ModalAlert>();
        return alert == null
            ? null
            : string.Join(
                " | ",
                alert
                    .GetComponentsInChildren<TMP_Text>()
                    .Select(t => Regex.Replace(t.text, "<[^>]*>|\n", " ").Trim())
                    .Where(t => t.Length > 0)
            );
    }

    void Reject(string id, Exception e)
    {
        var error = e is TargetInvocationException t && t.InnerException != null ? t.InnerException : e;
        Log("rejected: " + error);
        Write(id, new JObject { ["status"] = "rejected", ["error"] = error.Message });
    }

    void Answer(string id, JObject result)
    {
        result["status"] = "ok";
        Log("done: " + (string?)result["line"]);
        Write(id, result);
    }

    void Write(string id, JObject result)
    {
        result["id"] = id;
        result["utc"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
        var target = Path.Combine(dir, "Game-" + id + ".result.json");
        File.WriteAllText(target + ".tmp", result.ToString(Formatting.None), new UTF8Encoding(false));
        File.Move(target + ".tmp", target);
    }
}

static class Found
{
    internal static T OrThrow<T>(this T? found, string problem)
        where T : UnityEngine.Object => found != null ? found : throw new InvalidOperationException(problem);
}

// Reads the values of a request. Names are the parameter names of Request-Game.ps1.
static class Request
{
    internal static string Text(JObject q, string name) =>
        q[name] is JValue { Value: string { Length: > 0 } text }
            ? text
            : throw new InvalidDataException($"give {name}");

    internal static double Number(JObject q, string name) =>
        q[name] is JValue { Type: JTokenType.Float or JTokenType.Integer } number
            ? (double)number
            : throw new InvalidDataException($"give {name}, a number");

    internal static bool On(JObject q, string name) => (bool?)q[name] == true;

    internal static List<string> Texts(JObject q, string name) =>
        (q[name] as JArray)?.Select(t => (string?)t ?? "").Where(s => s.Length > 0).ToList() ?? new List<string>();

    internal static JObject Line(string line) => new JObject { ["line"] = line };
}
