// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.IO;
using Newtonsoft.Json.Linq;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.UI.Window;
using UI.Common;
using UI.Menu;
using UnityEngine;
using UnityEngine.Networking;

namespace RailroaderScenePatcher.Session;

internal sealed class UpdateCheck : MonoBehaviour
{
    const string LatestRelease = "https://api.github.com/repos/CrankyAnt/RailroaderScenePatcher/releases/latest";
    const int TimeoutSeconds = 15;
    static bool started;
    static UpdateCheck? current;
    UpdateNotice? notice;
    UnityWebRequest? request;
    string modDirectory = "";
    string? version;

    internal static void Install(string modDirectory, UpdateNotice notice)
    {
        if (started)
            return;
        started = true;
        if (!notice.On)
            return;
        try
        {
            var host = new GameObject("CrankyAnt Scene Patcher update check");
            DontDestroyOnLoad(host);
            current = host.AddComponent<UpdateCheck>();
            current.modDirectory = modDirectory;
            current.notice = notice;
            current.request = UnityWebRequest.Get(LatestRelease);
            current.request.timeout = TimeoutSeconds;
            current.request.SetRequestHeader("User-Agent", "RailroaderScenePatcher");
            current.request.SendWebRequest();
        }
        catch (Exception e)
        {
            Remove();
            Warn(e);
        }
    }

    internal static void Remove()
    {
        if (current != null)
            Destroy(current.gameObject);
        current = null;
    }

    void Update()
    {
        try
        {
            if (Finished())
                Remove();
        }
        catch (Exception e)
        {
            Remove();
            Warn(e);
        }
    }

    void OnDestroy() => request?.Dispose();

    bool Finished()
    {
        if (notice == null || !notice.On)
            return true;
        if (request != null)
        {
            if (!request.isDone)
                return false;
            if (request.result == UnityWebRequest.Result.Success)
                version = notice.NewVersion(request.downloadHandler.text);
            else
                PatcherLog.Debug("The update check got no release from GitHub: " + request.error);
            request.Dispose();
            request = null;
        }
        if (version == null)
            return true;
        if (!InMainMenu())
            return false;
        Present(version, DownloadPage());
        notice.MarkAnnounced(version);
        return true;
    }

    static bool InMainMenu()
    {
        var progress = ProgressScreen.Shared;
        return MenuManager.IsVisible
            && ModalAlertController.Shared != null
            && (progress == null || !progress.IsVisible);
    }

    string DownloadPage() =>
        JObject.Parse(File.ReadAllText(Path.Combine(modDirectory, "Info.json")))["url"] is JValue { Value: string page }
            ? page
            : throw new InvalidOperationException("Info.json has no url");

    static void Present(string version, string downloadPage) =>
        ConfirmDialog.Show(
            "Scene Patcher update",
            "Scene Patcher " + version + " is available. You have " + PatcherBehaviour.Version + ".",
            480,
            (buttons, dismiss) =>
            {
                buttons.AddButtonMedium("Open download page", () =>
                {
                    Application.OpenURL(downloadPage);
                    dismiss();
                });
                buttons.AddButtonMedium("Later", dismiss);
            }
        );

    static void Warn(Exception e) =>
        PatcherLog.Warning("The patcher couldn't check for updates. " + PatcherLog.ReportToAuthor, e);
}
