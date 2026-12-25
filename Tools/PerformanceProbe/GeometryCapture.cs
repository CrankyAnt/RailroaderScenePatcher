// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static PerformanceProbe.SceneReads;

namespace PerformanceProbe;

internal static class GeometryCapture
{
    internal const int NodeLimit = 5000;
    internal const string CurveBuilderType = "BezierCurveMesh.CurveMeshBuilderBase";

    internal static void Collect(Transform root, JArray nodes, ref bool truncated)
    {
        var stack = new Stack<Transform>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var t = stack.Pop();
            if (nodes.Count >= NodeLimit)
            {
                truncated = true;
                return;
            }
            var g = t.gameObject;
            var meshes = new JArray();
            foreach (var filter in g.GetComponents<MeshFilter>())
                if (filter != null)
                    meshes.Add(MeshInfo(filter));
            var renderers = new JArray();
            foreach (var r in g.GetComponents<Renderer>())
            {
                if (r == null)
                    continue;
                var b = r.bounds;
                renderers.Add(
                    new JObject
                    {
                        ["component"] = r.GetType().FullName,
                        ["enabled"] = r.enabled,
                        ["worldBoundsCenter"] = V(b.center),
                        ["worldBoundsExtents"] = V(b.extents),
                    }
                );
            }
            nodes.Add(
                new JObject
                {
                    ["path"] = FullPath(t),
                    ["instanceId"] = g.GetInstanceID(),
                    ["activeSelf"] = g.activeSelf,
                    ["activeInHierarchy"] = g.activeInHierarchy,
                    ["childCount"] = t.childCount,
                    ["worldPosition"] = V(t.position),
                    ["meshFilters"] = meshes,
                    ["renderers"] = renderers,
                }
            );
            for (int i = t.childCount - 1; i >= 0; i--)
                stack.Push(t.GetChild(i));
        }
    }

    static JObject MeshInfo(MeshFilter filter)
    {
        var m = filter.sharedMesh;
        if (m == null)
            return new JObject { ["mesh"] = null };
        var o = new JObject
        {
            ["mesh"] = m.name,
            ["meshInstanceId"] = m.GetInstanceID(),
            ["vertexCount"] = m.vertexCount,
            ["isReadable"] = m.isReadable,
            ["localBoundsCenter"] = V(m.bounds.center),
            ["localBoundsExtents"] = V(m.bounds.extents),
        };
        if (!m.isReadable)
        {
            o["vertexSha256"] = null;
            return o;
        }
        var vertices = m.vertices;
        var bytes = new byte[vertices.Length * 12];
        for (int i = 0; i < vertices.Length; i++)
        {
            Put(bytes, i * 12, vertices[i].x);
            Put(bytes, i * 12 + 4, vertices[i].y);
            Put(bytes, i * 12 + 8, vertices[i].z);
        }
        using (var sha = SHA256.Create())
            o["vertexSha256"] = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
        return o;
    }

    static void Put(byte[] buffer, int offset, float value)
    {
        var b = BitConverter.GetBytes(value);
        if (!BitConverter.IsLittleEndian)
            Array.Reverse(b);
        Buffer.BlockCopy(b, 0, buffer, offset, 4);
    }

    internal static JObject CullingOf(Component builder, Type b, List<string> errors)
    {
        var o = new JObject { ["component"] = builder.GetType().FullName, ["object"] = FullPath(builder.transform) };
        try
        {
            var center = (Vector3)GetField(b, "_boundsCenterLocal").GetValue(builder);
            var radius = (float)GetField(b, "_boundsRadius").GetValue(builder);
            var generated = GetField(b, "_renderers").GetValue(builder) as Renderer[];
            var container = GetField(b, "meshContainer").GetValue(builder) as Transform;
            var expected = builder.transform.position + center;
            o["meshContainer"] = container == null ? null : FullPath(container);
            o["generatedRenderers"] =
                generated == null
                    ? null
                    : new JArray(generated.Select(r => r == null ? null : (JToken)FullPath(r.transform)));
            o["boundsCenterLocal"] = V(center);
            o["boundsRadius"] = radius;
            o["expectedSphereCenter"] = V(expected);
            var token = GetField(b, "_cullingToken").GetValue(builder);
            if (token == null)
            {
                o["token"] = null;
                return o;
            }
            var tokenType = token.GetType();
            var isRemoved = (bool)tokenType.GetProperty("IsRemoved").GetValue(token, null);
            var index = (int)tokenType.GetProperty("Index").GetValue(token, null);
            var t = new JObject { ["isRemoved"] = isRemoved, ["index"] = index };
            o["token"] = t;
            var manager = tokenType.GetField("Manager").GetValue(token);
            if (manager == null)
            {
                t["sphereError"] = "token has no manager";
                return o;
            }
            if (manager is UnityEngine.Object managerObject && managerObject == null)
            {
                t["sphereError"] = "token manager is destroyed";
                return o;
            }
            var managerType = manager.GetType();
            try
            {
                t["manager"] = (string?)GetField(managerType, "_managerName").GetValue(manager);
            }
            catch (MissingFieldException)
            {
                t["manager"] = null;
            }
            var spheres = GetField(managerType, "_spheres").GetValue(manager) as BoundingSphere[];
            if (spheres == null || index < 0 || index >= spheres.Length)
            {
                t["sphereError"] =
                    "index "
                    + index
                    + " outside _spheres ("
                    + (spheres == null ? "null" : spheres.Length.ToString(CultureInfo.CurrentCulture))
                    + ")";
            }
            else
            {
                var s = spheres[index];
                float centerDelta = (s.position - expected).magnitude,
                    radiusDelta = Math.Abs(s.radius - radius);
                t["sphereCenter"] = V(s.position);
                t["sphereRadius"] = s.radius;
                t["centerDelta"] = centerDelta;
                t["radiusDelta"] = radiusDelta;
                t["aligned"] = centerDelta <= 0.01f && radiusDelta <= 0.01f;
            }
            var pending = GetField(managerType, "_needsUpdate").GetValue(manager);
            if (pending != null)
                t["pendingUpdate"] = (bool)pending.GetType().GetMethod("Contains").Invoke(pending, [token]);
        }
        catch (Exception e)
        {
            var message = e.GetType().Name + ": " + e.Message;
            o["error"] = message;
            errors.Add("culling read failed for " + o["object"] + ": " + message);
        }
        return o;
    }
}
