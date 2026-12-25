// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Helpers;

namespace RailroaderScenePatcher.Railroader;

internal static class MilepostAccess
{
    static readonly bool hasOriginCache = MemberCheck.Field<MilePost>("_originMilePosts", typeof(IDictionary));

    internal static void RequireCompatibleMilePost()
    {
        MemberCheck.Require(hasOriginCache, typeof(MilePost), "_originMilePosts");
        var update = HarmonyHost.FindMethod(typeof(MilePost), nameof(MilePost.UpdateMileage))
            ?? throw new MissingMethodException(typeof(MilePost).FullName, nameof(MilePost.UpdateMileage));
        if (!EmptyBody(update.GetMethodBody()?.GetILAsByteArray()))
            throw new InvalidOperationException(
                "For mileposts, the patcher expects an empty UpdateMileage method. This game build doesn't match that pattern"
            );
        var listener = HarmonyHost.FindMethod(typeof(MilePost), "TrackMarkerOnOnLocationChanged")
            ?? throw new MissingMethodException(typeof(MilePost).FullName, "TrackMarkerOnOnLocationChanged");
        if (!CallsOnly(listener, update))
            throw new InvalidOperationException(
                "For mileposts, the patcher expects TrackMarkerOnOnLocationChanged to do nothing except call UpdateMileage. This game build doesn't match that pattern"
            );
    }

    static bool EmptyBody(byte[]? il) =>
        il != null && (il.SequenceEqual(new byte[] { 0x2A }) || il.SequenceEqual(new byte[] { 0x00, 0x2A }));

    static bool CallsOnly(MethodInfo method, MethodInfo target)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray();
        if (il == null)
            return false;
        var start = il.Length == 8 && il[0] == 0x00 ? 1 : 0;
        if (
            il.Length - start != 7
            || il[start] != 0x02
            || (il[start + 1] != 0x28 && il[start + 1] != 0x6F)
            || il[start + 6] != 0x2A
        )
            return false;
        try
        {
            return method.Module.ResolveMethod(BitConverter.ToInt32(il, start + 2)) == target;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static IDictionary OriginMilePosts() => MilePost._originMilePosts;
}
