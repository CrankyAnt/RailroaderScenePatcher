// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Loader;
using RailroaderScenePatcher.Core.Runtime;

static class ReloadReturnTests {
    sealed class Copy : IDisposable {
        readonly AssemblyLoadContext context = new AssemblyLoadContext("reload-return-" + Guid.NewGuid(), true);
        readonly object owner;
        internal Copy(string key) {
            var assembly = context.LoadFromAssemblyPath(typeof(PatchEngine).Assembly.Location);
            owner = Activator.CreateInstance(assembly.GetType("RailroaderScenePatcher.Core.Runtime.ReloadReturn", true), key);
        }
        internal object Call(string method, params object[] arguments) => owner.GetType().GetMethod(method).Invoke(owner, arguments);
        public void Dispose() { context.Unload(); }
    }
    static object Read(object value, string property) => value.GetType().GetProperty(property).GetValue(value);
    static readonly DateTime Now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    static readonly double[] Point = { 112.0, 2.0, 33.0 };

    internal static void Run() {
        CapturedLocationSurvivesProductCopyReplacement();
        MapWorldExpiryAndCancellationGuardReturn();
        JumpRequestNeedsMeasuredArrivalAndCannotCompleteNewerReturn();
        Console.WriteLine("PASS: reload return survives product-copy replacement with map isolation, expiry and measured arrival");
    }
    static void CapturedLocationSurvivesProductCopyReplacement() {
        var key = "reload-return-test/" + Guid.NewGuid();
        using (var first = new Copy(key)) first.Call("Capture", "map-a", 17, Point, Now);
        using (var next = new Copy(key)) {
            try {
                var pending = next.Call("Pending", "map-a", 28, Now.AddSeconds(10));
                Check(pending != null && ((IEnumerable<double>)Read(pending, "Point")).SequenceEqual(Point), "Replacement copy recovers captured location");
                Check((bool)next.Call("MarkRequested", Read(pending, "RequestId"), "map-a", 28, Now.AddSeconds(10)), "Replacement copy requests the return");
            } finally { next.Call("Cancel"); }
        }
    }
    static void MapWorldExpiryAndCancellationGuardReturn() {
        var owner = new ReloadReturn("reload-return-test/" + Guid.NewGuid());
        try {
            owner.Capture("map-a", 17, Point, Now);
            Check(owner.Pending("map-a", 17, Now) == null && owner.Pending("map-a", 28, Now) != null, "Only the new controller recovers the pending return");
            Check(owner.Pending("map-b", 28, Now) == null && owner.Pending("map-a", 29, Now) == null, "Different map discards stale return");
            owner.Capture("map-a", 17, Point, Now);
            Check(owner.Pending("map-a", 28, Now.AddMinutes(6)) == null && owner.Pending("map-a", 29, Now) == null, "Expired relaunch is removed");
            owner.Capture("map-a", 17, Point, Now); owner.Cancel();
            Check(new ReloadReturn("reload-return-test/unused").Pending("map-a", 28, Now) == null && owner.Pending("map-a", 28, Now) == null, "Cancellation releases pending return");
        } finally { owner.Cancel(); }
    }
    static void JumpRequestNeedsMeasuredArrivalAndCannotCompleteNewerReturn() {
        var key = "reload-return-test/" + Guid.NewGuid();
        var owner = new ReloadReturn(key);
        try {
            var id = owner.Capture("map-a", 17, Point, Now);
            Check(!owner.Complete(id, "map-a", 28, Point, Now), "Captured point alone is not completed");
            Check(owner.MarkRequested(id, "map-a", 28, Now) && new ReloadReturn(key).Pending("map-a", 28, Now).Requested, "In-flight request survives owner replacement");
            using (var replacement = new Copy(key))
                Check((bool)Read(replacement.Call("Pending", "map-a", 28, Now), "Requested"), "Separate core copy recovers in-flight request");
            Check(!owner.Complete(id, "map-a", 28, new[] { 120.0, 2.0, 33.0 }, Now) && owner.Pending("map-a", 28, Now) != null, "Distant location does not complete return");
            Check(!owner.Complete(id, "map-a", 28, new[] { Double.NaN, 2.0, 33.0 }, Now), "NaN camera measurement cannot establish arrival");
            Check(owner.Complete(id, "map-a", 28, new[] { 112.1, 2.0, 33.1 }, Now) && owner.Pending("map-a", 28, Now) == null, "Measured arrival completes and removes request");
            var nextId = owner.Capture("map-a", 17, new[] { 200.0, 3.0, 50.0 }, Now);
            Check(!owner.MarkRequested(id, "map-a", 28, Now) && !owner.Complete(id, "map-a", 28, new[] { 200.0, 3.0, 50.0 }, Now)
                && owner.Pending("map-a", 28, Now).RequestId == nextId, "Late callback cannot claim or clear newer return");
        } finally { owner.Cancel(); }
    }
}
