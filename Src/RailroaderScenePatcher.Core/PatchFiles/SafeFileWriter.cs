// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Threading;

namespace RailroaderScenePatcher.Core.PatchFiles;

static class SafeFileWriter
{
    internal static void Sleep(int milliseconds) => Thread.Sleep(milliseconds);

    internal static void Write(IModFiles files, string path, string text, Action<int> pause)
    {
        var pending = path + ".saving";
        try
        {
            if (files.Exists(pending))
                files.Delete(pending);
            files.Write(pending, ModStorage.Utf8.GetBytes(text));
            TakePlace(files, pending, path, pause);
        }
        catch
        {
            try
            {
                if (files.Exists(pending))
                    files.Delete(pending);
            }
            catch { }
            throw;
        }
    }

    static void TakePlace(IModFiles files, string pending, string path, Action<int> pause)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (files.Exists(path))
                    files.Replace(pending, path);
                else
                    files.Move(pending, path);
                return;
            }
            catch (IOException) when (attempt < ModStorage.ReplaceAttempts)
            {
                pause(50 * attempt);
            }
        }
    }
}
