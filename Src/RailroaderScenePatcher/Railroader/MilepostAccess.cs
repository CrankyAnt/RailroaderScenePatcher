// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Helpers;

namespace RailroaderScenePatcher {
    // JIT-isolated access and IL compatibility verification for Helpers.MilePost (ADR 0004).
    internal static class MilepostAccess {
        static readonly bool hasOriginCache = CheckOriginCache();

        static bool CheckOriginCache() {
            var field = typeof(MilePost).GetField("_originMilePosts", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            return field != null && typeof(IDictionary).IsAssignableFrom(field.FieldType);
        }

        internal static void RequireCompatibleMilePost() {
            if (!hasOriginCache) throw new MissingFieldException(typeof(MilePost).FullName, "_originMilePosts");
            // The milepost's location listener calls UpdateMileage. The capability relies on that recalculating nothing; a build
            // whose listener or UpdateMileage does more is a different milepost and this capability is incompatible with it.
            var update = typeof(MilePost).GetMethod(nameof(MilePost.UpdateMileage), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null)
                ?? throw new MissingMethodException(typeof(MilePost).FullName, nameof(MilePost.UpdateMileage));
            if (!EmptyBody(update.GetMethodBody()?.GetILAsByteArray()))
                throw new InvalidOperationException("The milepost capability expects an empty UpdateMileage method. This game build's implementation does not match");
            var listener = typeof(MilePost).GetMethod("TrackMarkerOnOnLocationChanged", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, Type.EmptyTypes, null)
                ?? throw new MissingMethodException(typeof(MilePost).FullName, "TrackMarkerOnOnLocationChanged");
            if (!CallsOnly(listener, update))
                throw new InvalidOperationException("The milepost capability expects TrackMarkerOnOnLocationChanged to contain only a call to UpdateMileage. This game build's implementation does not match");
        }

        // The IL of an empty method: ret, optionally after one nop.
        internal static bool EmptyBody(byte[] il) => il != null && (il.SequenceEqual(new byte[] { 0x2A }) || il.SequenceEqual(new byte[] { 0x00, 0x2A }));

        // The IL of a method that does nothing but call the target on this instance: ldarg.0, call or callvirt with the
        // target's token, ret, optionally after one nop.
        static bool CallsOnly(MethodInfo method, MethodInfo target) {
            var il = method.GetMethodBody()?.GetILAsByteArray();
            if (il == null) return false;
            var start = il.Length == 8 && il[0] == 0x00 ? 1 : 0;
            if (il.Length - start != 7 || il[start] != 0x02 || (il[start + 1] != 0x28 && il[start + 1] != 0x6F) || il[start + 6] != 0x2A) return false;
            try { return method.Module.ResolveMethod(BitConverter.ToInt32(il, start + 2)) == target; }
            catch (ArgumentException) { return false; }
        }

        internal static IDictionary OriginMilePosts() {
            if (!hasOriginCache) throw new MissingFieldException(typeof(MilePost).FullName, "_originMilePosts");
            return ReadOriginMilePosts();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static IDictionary ReadOriginMilePosts() => MilePost._originMilePosts;
    }
}
