// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace RailroaderScenePatcher.World.Overlay;

internal sealed class OverlayCoverage : OverlayMesh, IMaterialModifier
{
    const int StencilBit = 128;
    Material? paint,
        clear;

    public Material GetModifiedMaterial(Material baseMaterial)
    {
        var painting = StencilMaterial.Add(
            baseMaterial,
            StencilBit,
            StencilOp.Replace,
            CompareFunction.NotEqual,
            ColorWriteMask.All,
            StencilBit,
            StencilBit
        );
        var clearing = StencilMaterial.Add(
            baseMaterial,
            StencilBit,
            StencilOp.Zero,
            CompareFunction.Always,
            0,
            StencilBit,
            StencilBit
        );
        Forget();
        paint = painting;
        clear = clearing;
        canvasRenderer.hasPopInstruction = true;
        canvasRenderer.popMaterialCount = 1;
        canvasRenderer.SetPopMaterial(clearing, 0);
        return painting;
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        if (canvasRenderer != null)
        {
            canvasRenderer.hasPopInstruction = false;
            canvasRenderer.popMaterialCount = 0;
        }
        Forget();
    }

    void Forget()
    {
        StencilMaterial.Remove(paint);
        StencilMaterial.Remove(clear);
        paint = clear = null;
    }
}
