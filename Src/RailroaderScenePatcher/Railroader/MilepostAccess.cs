// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System;
using Helpers;

namespace RailroaderScenePatcher.Railroader {
    // JIT-isolated access and IL compatibility verification for Helpers.MilePost (ADR 0004).
    internal static class MilepostAccess {
        const string Mismatch = "This game build's implementation does not match";
        static readonly bool hasOriginCache = MemberCheck.Field<MilePost>("_originMilePosts", typeof(IDictionary));

        internal static void RequireCompatibleMilePost() {
            MemberCheck.Require(hasOriginCache, typeof(MilePost), "_originMilePosts");
            // Verify MilePost location listener only calls UpdateMileage and UpdateMileage is empty; other builds are incompatible.
            var update = HarmonyHost.FindMethod(typeof(MilePost), nameof(MilePost.UpdateMileage))
                ?? throw new MissingMethodException(typeof(MilePost).FullName, nameof(MilePost.UpdateMileage));
            if (!EmptyBody(update.GetMethodBody()?.GetILAsByteArray()))
                throw new InvalidOperationException($"The milepost capability expects an empty UpdateMileage method. {Mismatch}");
            var listener = HarmonyHost.FindMethod(typeof(MilePost), "TrackMarkerOnOnLocationChanged")
                ?? throw new MissingMethodException(typeof(MilePost).FullName, "TrackMarkerOnOnLocationChanged");
            if (!CallsOnly(listener, update))
                throw new InvalidOperationException(
                    $"The milepost capability expects TrackMarkerOnOnLocationChanged to contain only a call to UpdateMileage. {Mismatch}");
        }

        // Match IL for an empty method (optional nop + ret).
        static bool EmptyBody(byte[] il) =>
            il != null && (il.SequenceEqual(new byte[] { 0x2A }) || il.SequenceEqual(new byte[] { 0x00, 0x2A }));

        // Match IL for a single `this.target()` call (optional nop + ldarg.0 + call/callvirt + ret).
        static bool CallsOnly(MethodInfo method, MethodInfo target) {
            var il = method.GetMethodBody()?.GetILAsByteArray();
            if (il == null) return false;
            var start = il.Length == 8 && il[0] == 0x00 ? 1 : 0;
            if (il.Length - start != 7 || il[start] != 0x02 || il[start + 6] != 0x2A) return false;
            if (il[start + 1] != 0x28 && il[start + 1] != 0x6F) return false;
            try { return method.Module.ResolveMethod(BitConverter.ToInt32(il, start + 2)) == target; }
            catch (ArgumentException) { return false; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)] internal static IDictionary OriginMilePosts() => MilePost._originMilePosts;
    }
}
