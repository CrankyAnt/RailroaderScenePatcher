// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Runtime;

namespace RailroaderScenePatcher.Core.PatchFiles;

public sealed class DiskSettings : ISettingsStore
{
    readonly string? path;
    readonly IModFiles files;
    readonly Action<int> pause;

    public DiskSettings(string? path, IModFiles? files = null, Action<int>? pause = null)
    {
        this.path = path;
        this.files = files ?? new DiskFiles();
        this.pause = pause ?? SafeFileWriter.Sleep;
    }

    public string? Read() => path != null && files.Exists(path) ? ModStorage.Decode(files.Read(path)) : null;

    public void Write(string text) =>
        SafeFileWriter.Write(
            files,
            path ?? throw new InvalidOperationException("the patcher's mod folder is unknown"),
            text,
            pause
        );
}
