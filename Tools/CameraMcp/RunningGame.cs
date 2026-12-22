// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CameraMcp;

internal sealed class RunningGame
{
    static readonly Version MinimumHelper = new(2, 0, 0);
    static readonly string[] HelperIdentifiers = ["crankyant/gametest-camera-helper", "crankyant/camera-helper"];
    static readonly string[] ModRoots = ["Mods", "ModDev"];
    static readonly Regex HomeArgument = new(
        @"(?:^|\s)-homedir\s+(?:""([^""]+)""|(\S+))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    );
    const string Install =
        "Close the game, build Tools/CameraHelper of the RailroaderScenePatcher repository, copy CameraHelper.dll and "
        + "Info.json to Mods\\CameraHelper in the test home and start the game again. Tools/CameraHelper/README.md has the "
        + "commands.";

    RunningGame(int processId, string? home, string requestDirectory, string? problem)
    {
        ProcessId = processId;
        Home = home;
        RequestDirectory = requestDirectory;
        Problem = problem;
    }

    public int ProcessId { get; }
    public string? Home { get; }
    public string RequestDirectory { get; }
    string? Problem { get; }
    string Label => $"{Home ?? "personal game home"} (process {ProcessId})";

    public static RunningGame Find(string? wanted)
    {
        var games = new List<RunningGame>();
        foreach (var process in Process.GetProcessesByName("Railroader"))
            using (process)
                games.Add(Inspect(process));
        if (games.Count == 0)
            throw new CameraProblemException(
                "No game is running. Start Railroader with its test home (-homedir) and load a world, then try again."
            );
        if (!string.IsNullOrWhiteSpace(wanted))
        {
            var chosen = games.Where(g => g.Matches(wanted.Trim())).ToList();
            if (chosen.Count != 1)
                throw new CameraProblemException($"No single running game matches '{wanted}'. Running: {List(games)}.");
            games = chosen;
        }
        var ready = games.Where(g => g.Problem == null).ToList();
        if (ready.Count == 1)
            return ready[0];
        if (ready.Count > 1)
            throw new CameraProblemException(
                $"More than one game is running. Give 'game' with the test home or process id of one: {List(ready)}."
            );
        throw new CameraProblemException(string.Join("\n", games.Select(g => $"{g.Label}: {g.Problem}")));
    }

    static string List(IEnumerable<RunningGame> games) => string.Join("; ", games.Select(g => g.Label));

    bool Matches(string wanted) =>
        wanted == ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)
        || Home != null
            && string.Equals(wanted.Replace('/', '\\').TrimEnd('\\'), Home, StringComparison.OrdinalIgnoreCase);

    static RunningGame Inspect(Process process)
    {
        string? home = null;
        RunningGame Unusable(string problem) => new(process.Id, home, "", problem);
        try
        {
            var argument = HomeArgument.Match(CommandLine(process));
            if (!argument.Success)
                return Unusable(
                    "this game runs without a test home (-homedir), so it may be the user's own game: leave it alone. "
                        + "Use a game that was started with a test home."
                );
            home = Path.GetFullPath(argument.Groups[1].Value + argument.Groups[2].Value).TrimEnd('\\');
            if (FindHelper(home) is not { } helper)
                return Unusable("the camera helper mod is not installed in this test home. " + Install);
            if (helper.Version < MinimumHelper)
                return Unusable(
                    $"the camera helper mod is version {helper.Version}, and this server needs {MinimumHelper} or newer. "
                        + Install
                );
            var log = Path.Combine(helper.Folder, "CameraHelper.log");
            if (!File.Exists(log) || File.GetLastWriteTimeUtc(log) < process.StartTime.ToUniversalTime())
                return Unusable(
                    "the camera helper mod is installed but has not started in this game. If the game is still starting, "
                        + "wait for the main menu and try again. Otherwise the mod or Unsafe DLL Mods is off under "
                        + "Preferences > Mods; ask the user to turn it on."
                );
            return new(process.Id, home, RequestFolder(helper.Folder), null);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException or JsonException)
        {
            return Unusable("this game could not be inspected: " + e.Message);
        }
    }

    static (string Folder, Version Version)? FindHelper(string home)
    {
        var found = new List<(string Folder, Version Version)>();
        foreach (var root in ModRoots.Select(name => Path.Combine(home, name)).Where(Directory.Exists))
        foreach (var folder in Directory.GetDirectories(root))
        {
            var file = Path.Combine(folder, "Info.json");
            if (!File.Exists(file))
                continue;
            try
            {
                using var info = JsonDocument.Parse(File.ReadAllText(file));
                if (
                    info.RootElement.TryGetProperty("identifier", out var identifier)
                    && HelperIdentifiers.Contains(identifier.ToString())
                    && info.RootElement.TryGetProperty("version", out var text)
                    && Version.TryParse(text.ToString(), out var version)
                )
                    found.Add((folder, version));
            }
            catch (JsonException) { }
        }
        return found.Count == 0 ? null : found.MaxBy(helper => helper.Version);
    }

    static string RequestFolder(string helperFolder)
    {
        var config = Path.Combine(helperFolder, "CameraHelper.config.json");
        if (!File.Exists(config))
            return Path.Combine(helperFolder, "Requests");
        using var settings = JsonDocument.Parse(File.ReadAllText(config));
        return settings.RootElement.GetProperty("requestDirectory").ToString();
    }

    static string CommandLine(Process process)
    {
        const int commandLineInformation = 60;
        _ = NtQueryInformationProcess(process.Handle, commandLineInformation, 0, 0, out var size);
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            var status = NtQueryInformationProcess(process.Handle, commandLineInformation, buffer, size, out _);
            if (status != 0)
                throw new InvalidOperationException($"its command line can't be read (status 0x{status:X8})");
            return Marshal.PtrToStringUni(
                Marshal.ReadIntPtr(buffer, IntPtr.Size),
                (ushort)Marshal.ReadInt16(buffer) / 2
            );
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("ntdll.dll")]
    static extern int NtQueryInformationProcess(nint process, int kind, nint buffer, int size, out int needed);
}
