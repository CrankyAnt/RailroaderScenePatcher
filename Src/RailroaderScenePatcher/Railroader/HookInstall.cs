// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
namespace RailroaderScenePatcher.Railroader;

internal enum HookStatus
{
    NotInstalled,
    Installed,
    Failed,
}

internal sealed class HookInstall
{
    HookInstall(HookStatus status, string reason)
    {
        Status = status;
        Reason = reason;
    }

    internal static readonly HookInstall NotInstalled = new HookInstall(HookStatus.NotInstalled, "");
    internal static readonly HookInstall Installed = new HookInstall(HookStatus.Installed, "");

    internal static HookInstall Failed(string reason) => new HookInstall(HookStatus.Failed, reason);

    internal HookStatus Status { get; }
    internal string Reason { get; }
    internal bool HasFailed => Status == HookStatus.Failed;

    internal HookInstall Removed() => HasFailed ? this : NotInstalled;
}
