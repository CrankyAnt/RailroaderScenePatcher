// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Railroader.Modding;
using RailroaderScenePatcher.Core.Runtime;
using UnityEngine;

namespace SceneFaultSwitch;

// Test-only mod: a small window that arms one failure in a Scene Patcher fault build. It works only in the isolated test
// home and only when the loaded patcher was built with -p:SceneFaults=true; a normal patcher build has nothing to arm.
public sealed class FaultSwitchEntry : IModEntryPoint
{
    GameObject? host;

    public void OnModLoad(IModContext context)
    {
        host = new GameObject("Scene fault switch");
        UnityEngine.Object.DontDestroyOnLoad(host);
        host.AddComponent<FaultSwitch>();
    }

    public void OnModUnload()
    {
        if (host != null)
            UnityEngine.Object.Destroy(host);
    }
}

// Every reference to FaultInjection stays here. The tool compiles against the fault build of the core library; a normal
// build lacks the type, so the first call into this class throws and the window reports that nothing can be armed.
static class FaultPoints
{
    internal static readonly string[] Mutation =
    {
        FaultInjection.AfterMutation,
        FaultInjection.DuringRestoration,
        FaultInjection.BetweenAdditionSteps,
        FaultInjection.AfterTakingOver,
    };

    internal static bool Loaded()
    {
        try
        {
            return Touch();
        }
        catch (TypeLoadException)
        {
            return false;
        }
        catch (MissingMemberException)
        {
            return false;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool Touch()
    {
        _ = FaultInjection.Armed;
        return true;
    }

    internal static string? Armed => FaultInjection.Armed;
    internal static string? LastTrip => FaultInjection.LastTrip;
    internal static string? UnreadableGroup => FaultInjection.UnreadableGroup;
    internal static string? UnreadableParts => FaultInjection.UnreadableParts;

    internal static void Arm(string point) => FaultInjection.Arm(point);

    internal static void ArmUnreadableGroup(string root) => FaultInjection.ArmUnreadableGroup(root);

    internal static void ArmUnreadableParts(string root) => FaultInjection.ArmUnreadableParts(root);

    internal static void Disarm() => FaultInjection.Disarm();
}

public sealed class FaultSwitch : MonoBehaviour
{
    const string Home = @"C:\TMP\RailroaderMapResearch\RuntimeHome";
    Rect window = new Rect(20, 200, 360, 0);

    // The top scene object for the unreadable-group and unreadable-parts points, as the group preparation failure line names it:
    // scene name/path.
    string topObject = "";

    // Why the last Arm unreadable-group or Arm unreadable-parts failed; the Last line shows it until an arm succeeds or
    // Disarm is clicked.
    string? armFailure;
    bool visible = true;
    string? problem;
    bool? faultBuild;

    void Start()
    {
        try
        {
            var args = Environment.GetCommandLineArgs();
            var homes = Enumerable
                .Range(0, args.Length)
                .Where(i => String.Equals(args[i], "-homedir", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (
                homes.Length != 1
                || homes[0] + 1 >= args.Length
                || !String.Equals(
                    Path.GetFullPath(args[homes[0] + 1]).TrimEnd('\\', '/'),
                    Home,
                    StringComparison.OrdinalIgnoreCase
                )
            )
                problem = "Inactive: the game was not started with the single -homedir " + Home;
        }
        catch (Exception e)
        {
            problem = "Inactive: " + e.GetBaseException().Message;
        }
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.F9))
            visible = !visible;
    }

    void OnGUI()
    {
        if (!visible)
            return;
        // The window takes the height of its content, so a long top scene object cannot push Disarm out of view.
        window = GUILayout.Window(
            0x52FA,
            window,
            Draw,
            "Scene Patcher fault switch (test only, F9 hides)",
            GUILayout.Width(window.width)
        );
    }

    void ArmGroup(Action<string> arm, string point)
    {
        try
        {
            arm(topObject);
            armFailure = null;
            Debug.Log("[SceneFaultSwitch] Armed " + point + " " + topObject);
        }
        catch (Exception e)
        {
            armFailure = "Arm " + point + " failed: " + e.GetBaseException().Message;
            Debug.LogWarning("[SceneFaultSwitch] " + armFailure);
        }
    }

    void Draw(int id)
    {
        GUILayout.BeginVertical();
        if (problem != null)
        {
            GUILayout.Label(problem);
            GUILayout.EndVertical();
            GUI.DragWindow();
            return;
        }
        faultBuild ??= FaultPoints.Loaded();
        if (faultBuild != true)
        {
            GUILayout.Label(
                "The loaded Scene Patcher is not a fault build (-p:SceneFaults=true). Nothing can be armed."
            );
            GUILayout.EndVertical();
            GUI.DragWindow();
            return;
        }
        try
        {
            GUILayout.Label("Armed: " + (FaultPoints.Armed ?? "none"));
            GUILayout.Label("Last: " + (armFailure ?? FaultPoints.LastTrip ?? "nothing tripped yet"));
            foreach (var point in FaultPoints.Mutation)
                if (GUILayout.Button("Arm " + point))
                {
                    FaultPoints.Arm(point);
                    Debug.Log("[SceneFaultSwitch] Armed " + point);
                }
            GUILayout.Label("Unreadable group: " + (FaultPoints.UnreadableGroup ?? "none"));
            GUILayout.Label("Unreadable parts: " + (FaultPoints.UnreadableParts ?? "none"));
            topObject = GUILayout.TextField(topObject ?? "");
            var typed = !String.IsNullOrWhiteSpace(topObject);
            var enabled = GUI.enabled;
            GUI.enabled = enabled && typed;
            if (
                GUILayout.Button(
                    new GUIContent("Arm unreadable-group", typed ? "" : "Unavailable: type a top scene object")
                )
            )
                ArmGroup(FaultPoints.ArmUnreadableGroup, "unreadable-group");
            if (
                GUILayout.Button(
                    new GUIContent("Arm unreadable-parts", typed ? "" : "Unavailable: type a top scene object")
                )
            )
                ArmGroup(FaultPoints.ArmUnreadableParts, "unreadable-parts");
            GUI.enabled = enabled;
            if (GUILayout.Button("Disarm"))
            {
                FaultPoints.Disarm();
                armFailure = null;
                Debug.Log("[SceneFaultSwitch] Disarmed");
            }
            // The tooltip of the control under the pointer, such as the reason a button is unavailable.
            GUILayout.Label(GUI.tooltip);
        }
        catch (Exception e)
        {
            GUILayout.Label("Error: " + e.GetBaseException().Message);
        }
        GUILayout.EndVertical();
        GUI.DragWindow();
    }
}
