using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public class GeneratedModelData
{
    public Mesh SolidMesh;
    public Mesh WireframeMesh;
    public int VertexCount;
    public int TriangleCount;
    public float WorldScale;
    public Vector2 ImageCenterPx;
    public int ImageWidth;
    public int ImageHeight;
    public ClassificationResult Classification;
}

public static class MeshBuilder
{
    public static GeneratedModelData Build(
        BinaryImageData img,
        FittedShape fitted,
        ClassificationResult classification,
        int revolutionSegments = 48,
        int curveSamplesPerSegment = 14,
        float extrusionDepthRatio = 0.28f)
    {
        float maxDim = Mathf.Max(img.Width, img.Height);
        float worldScale = 2.0f / maxDim;
        Vector2 centerPx = new Vector2((img.Width - 1) * 0.5f, (img.Height - 1) * 0.5f);

        Mesh solidMesh;
        if (classification.Method == ModelingMethod.HybridRevolutionSweep)
        {
            solidMesh = BuildHybridRevolutionSweepMesh(img, fitted, worldScale, centerPx, revolutionSegments);
        }
        else if (classification.Method == ModelingMethod.Revolution)
        {
            solidMesh = BuildRevolutionMesh(img, fitted, classification, worldScale, centerPx, revolutionSegments, curveSamplesPerSegment);
        }
        else if (classification.Method == ModelingMethod.Sweep)
        {
            solidMesh = BuildSweepMesh(img, fitted, classification, worldScale, centerPx, revolutionSegments, curveSamplesPerSegment);
        }
        else
        {
            float useDepth = classification.SuggestedExtrusionDepth > 0.01f
                ? classification.SuggestedExtrusionDepth
                : extrusionDepthRatio;
            solidMesh = BuildExtrusionMesh(img, fitted, worldScale, centerPx, curveSamplesPerSegment, useDepth);
        }

        Mesh wireMesh = BuildWireframeMesh(solidMesh);

        return new GeneratedModelData
        {
            SolidMesh = solidMesh,
            WireframeMesh = wireMesh,
            VertexCount = solidMesh.vertexCount,
            TriangleCount = solidMesh.triangles.Length / 3,
            WorldScale = worldScale,
            ImageCenterPx = centerPx,
            ImageWidth = img.Width,
            ImageHeight = img.Height,
            Classification = classification
        };
    }

    // ====================== ALT PARÇA BİRLEŞTİRİCİ ======================
    private class MeshAccumulator
    {
        public readonly List<Vector3> Verts = new List<Vector3>();
        public readonly List<Vector2> Uvs = new List<Vector2>();
        public readonly List<int> Tris = new List<int>();
        public readonly List<Vector3> Normals = new List<Vector3>();

        public void AddPart(List<Vector3> pv, List<Vector2> pu, List<int> pt, List<Vector2Int> seamPairs)
        {
            if (pv.Count == 0 || pt.Count == 0) return;
            Vector3[] pn = ComputeNormalsManually(pv, pt, seamPairs);
            int offset = Verts.Count;
            Verts.AddRange(pv);
            Uvs.AddRange(pu);
            Normals.AddRange(pn);
            for (int i = 0; i < pt.Count; i++) Tris.Add(pt[i] + offset);
        }

        public Mesh ToMesh(string name)
        {
            return FinalizeMesh(Verts, Uvs, Tris, Normals.ToArray(), name);
        }
    }

    // ====================== DÖNDÜRME (REVOLUTION) ======================
    private static Mesh BuildRevolutionMesh(
        BinaryImageData img,
        FittedShape fitted,
        ClassificationResult classification,
        float worldScale,
        Vector2 centerPx,
        int radialSegments,
        int curveSamplesPerSegment)
    {
        List<Vector2> poly = fitted.OuterCurves[0].SampleClosed(Mathf.Max(6, curveSamplesPerSegment));
        if (poly.Count < 3) return new Mesh();

        float minY = float.MaxValue, maxY = float.MinValue;
        List<float> yLevels = new List<float>(poly.Count);
        for (int i = 0; i < poly.Count; i++)
        {
            float y = poly[i].y;
            yLevels.Add(y);
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        yLevels.Sort();

        float mergeEps = Mathf.Max(0.25f, (maxY - minY) * 0.004f);
        List<float> uniqueY = new List<float>();
        for (int i = 0; i < yLevels.Count; i++)
            if (uniqueY.Count == 0 || yLevels[i] - uniqueY[uniqueY.Count - 1] > mergeEps)
                uniqueY.Add(yLevels[i]);
        if (uniqueY.Count < 2 || maxY - uniqueY[uniqueY.Count - 1] > 1e-4f)
            uniqueY.Add(maxY);

        List<Vector2> profile = new List<Vector2>();
        for (int yi = 0; yi < uniqueY.Count; yi++)
        {
            float y = uniqueY[yi];
            float leftX = float.MaxValue;
            float rightX = float.MinValue;

            for (int i = 0; i < poly.Count; i++)
            {
                if (Mathf.Abs(poly[i].y - y) <= mergeEps * 0.9f)
                {
                    if (poly[i].x < leftX) leftX = poly[i].x;
                    if (poly[i].x > rightX) rightX = poly[i].x;
                }
            }
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[(i + 1) % poly.Count];
                float dy = b.y - a.y;
                if (Mathf.Abs(dy) < 1e-5f) continue;
                float lo = Mathf.Min(a.y, b.y);
                float hi = Mathf.Max(a.y, b.y);
                if (y >= lo - 1e-4f && y <= hi + 1e-4f)
                {
                    float t = Mathf.Clamp01((y - a.y) / dy);
                    float ix = a.x + t * (b.x - a.x);
                    if (ix < leftX) leftX = ix;
                    if (ix > rightX) rightX = ix;
                }
            }

            if (rightX <= leftX) continue;
            float radiusPx = Mathf.Max(0f, 0.5f * (rightX - leftX));
            profile.Add(new Vector2(radiusPx * worldScale, (y - centerPx.y) * worldScale));
        }

        float axisWorldX = (classification.SymmetryAxisX - centerPx.x) * worldScale;
        MeshAccumulator acc = new MeshAccumulator();
        AddRevolutionPart(acc, profile, axisWorldX, radialSegments);
        return acc.ToMesh($"Revolution_{img.FileName}");
    }

    private static void AddRevolutionPart(
        MeshAccumulator acc, List<Vector2> profile, float axisWorldX, int radialSegments)
    {
        if (profile.Count < 2) return;

        int cols = radialSegments + 1;
        List<Vector3> verts = new List<Vector3>();
        List<Vector2> uvs = new List<Vector2>();
        List<int> tris = new List<int>();
        List<Vector2Int> seamPairs = new List<Vector2Int>();

        float totalHeight = Mathf.Max(1e-5f, profile[profile.Count - 1].y - profile[0].y);
        float yBase = profile[0].y;

        int bandCount = profile.Count - 1;
        Vector2[] segNormals = new Vector2[bandCount];
        for (int b = 0; b < bandCount; b++)
        {
            Vector2 d = profile[b + 1] - profile[b];
            Vector2 n = new Vector2(d.y, -d.x);
            segNormals[b] = n.sqrMagnitude > 1e-8f ? n.normalized : Vector2.right;
        }

        int prevTopRowStart = -1;
        for (int b = 0; b < bandCount; b++)
        {
            Vector2 p0 = profile[b];
            Vector2 p1 = profile[b + 1];
            if ((p1 - p0).sqrMagnitude < 1e-9f)
            {
                prevTopRowStart = -1;
                continue;
            }

            bool sharpFromPrev = (b == 0) || prevTopRowStart < 0 || Vector2.Dot(segNormals[b - 1], segNormals[b]) < 0.78f;
            int rowBottomStart;

            if (sharpFromPrev)
            {
                rowBottomStart = verts.Count;
                float v0 = (p0.y - yBase) / totalHeight;
                for (int s = 0; s < cols; s++)
                {
                    float u = (float)s / radialSegments;
                    float ang = u * Mathf.PI * 2f;
                    verts.Add(new Vector3(axisWorldX + p0.x * Mathf.Cos(ang), p0.y, p0.x * Mathf.Sin(ang)));
                    uvs.Add(new Vector2(u, v0));
                }
                seamPairs.Add(new Vector2Int(rowBottomStart, rowBottomStart + radialSegments));
            }
            else
            {
                rowBottomStart = prevTopRowStart;
            }

            int rowTopStart = verts.Count;
            float v1 = (p1.y - yBase) / totalHeight;
            for (int s = 0; s < cols; s++)
            {
                float u = (float)s / radialSegments;
                float ang = u * Mathf.PI * 2f;
                verts.Add(new Vector3(axisWorldX + p1.x * Mathf.Cos(ang), p1.y, p1.x * Mathf.Sin(ang)));
                uvs.Add(new Vector2(u, v1));
            }
            seamPairs.Add(new Vector2Int(rowTopStart, rowTopStart + radialSegments));

            for (int s = 0; s < radialSegments; s++)
            {
                int bl = rowBottomStart + s;
                int br = rowBottomStart + s + 1;
                int tl = rowTopStart + s;
                int tr = rowTopStart + s + 1;
                tris.Add(bl); tris.Add(tl); tris.Add(tr);
                tris.Add(bl); tris.Add(tr); tris.Add(br);
            }
            prevTopRowStart = rowTopStart;
        }

        if (profile[0].x > 1e-4f)
        {
            int cIdx = verts.Count;
            verts.Add(new Vector3(axisWorldX, profile[0].y, 0f));
            uvs.Add(new Vector2(0.5f, 0.5f));
            int ringStart = verts.Count;
            for (int s = 0; s < cols; s++)
            {
                float ang = (float)s / radialSegments * Mathf.PI * 2f;
                verts.Add(new Vector3(axisWorldX + profile[0].x * Mathf.Cos(ang), profile[0].y, profile[0].x * Mathf.Sin(ang)));
                uvs.Add(new Vector2(0.5f + 0.5f * Mathf.Cos(ang), 0.5f + 0.5f * Mathf.Sin(ang)));
            }
            for (int s = 0; s < radialSegments; s++)
            {
                tris.Add(cIdx);
                tris.Add(ringStart + s);
                tris.Add(ringStart + s + 1);
            }
        }

        Vector2 topP = profile[profile.Count - 1];
        if (topP.x > 1e-4f)
        {
            int cIdx = verts.Count;
            verts.Add(new Vector3(axisWorldX, topP.y, 0f));
            uvs.Add(new Vector2(0.5f, 0.5f));
            int ringStart = verts.Count;
            for (int s = 0; s < cols; s++)
            {
                float ang = (float)s / radialSegments * Mathf.PI * 2f;
                verts.Add(new Vector3(axisWorldX + topP.x * Mathf.Cos(ang), topP.y, topP.x * Mathf.Sin(ang)));
                uvs.Add(new Vector2(0.5f + 0.5f * Mathf.Cos(ang), 0.5f + 0.5f * Mathf.Sin(ang)));
            }
            for (int s = 0; s < radialSegments; s++)
            {
                tris.Add(cIdx);
                tris.Add(ringStart + s + 1);
                tris.Add(ringStart + s);
            }
        }

        acc.AddPart(verts, uvs, tris, seamPairs);
    }

    // ====================== HİBRİT (DÖNDÜRME + SWEEP) ======================
    private static Mesh BuildHybridRevolutionSweepMesh(
        BinaryImageData img, FittedShape fitted, float worldScale, Vector2 centerPx, int radialSegments)
    {
        if (!ShapeClassifier.TryExtractHybridProfile(img, fitted, out HybridProfileData hp))
            return BuildExtrusionMesh(img, fitted, worldScale, centerPx, 14, 0.28f);

        int w = img.Width;
        int h = img.Height;
        int maxDim = Mathf.Max(w, h);
        int rowCount = hp.RadiusAtY.Length;

        // 1) Ana gövde profilini hafif medyan-3 ile yumuşat
        float[] smoothR = new float[rowCount];
        float maxR = 0f;
        for (int i = 0; i < rowCount; i++)
        {
            smoothR[i] = (i == 0 || i == rowCount - 1)
                ? hp.RadiusAtY[i]
                : Median3(hp.RadiusAtY[i - 1], hp.RadiusAtY[i], hp.RadiusAtY[i + 1]);
            if (smoothR[i] > maxR) maxR = smoothR[i];
        }

        // Kulp + ibik gibi çift taraflı uzantıların omuzda oluşturduğu düz rafı yumuşat
        int hMinRow = Mathf.Clamp(Mathf.FloorToInt(hp.HoleMinY) - hp.MinY, 0, rowCount - 1);
        int hMaxRow = Mathf.Clamp(Mathf.CeilToInt(hp.HoleMaxY) - hp.MinY, 0, rowCount - 1);
        int holeRows = Mathf.Max(4, hMaxRow - hMinRow);
        int band = Mathf.Max(2, Mathf.RoundToInt(holeRows * 0.45f));
        BridgeShoulderBump(smoothR, hMaxRow, band, maxR, +1, rowCount);
        BridgeShoulderBump(smoothR, hMinRow, band, maxR, -1, rowCount);

        float GetBodyRadiusAtY(float y)
        {
            int idx = Mathf.Clamp(Mathf.RoundToInt(y) - hp.MinY, 0, rowCount - 1);
            return smoothR[idx];
        }

        int firstNz = 0;
        while (firstNz < rowCount && smoothR[firstNz] <= 0.35f) firstNz++;
        int lastNz = rowCount - 1;
        while (lastNz > firstNz && smoothR[lastNz] <= 0.35f) lastNz--;

        List<Vector2> bodyProfile = new List<Vector2>();
        int step = Mathf.Max(1, (lastNz - firstNz) / 48);
        for (int i = firstNz; i <= lastNz; i++)
        {
            if (i == firstNz || i == lastNz || (i - firstNz) % step == 0)
            {
                float rWorld = Mathf.Max(0f, smoothR[i]) * worldScale;
                float yWorld = (hp.MinY + i + 0.5f - centerPx.y) * worldScale;
                bodyProfile.Add(new Vector2(rWorld, yWorld));
            }
        }

        MeshAccumulator acc = new MeshAccumulator();
        float axisWorldX = (hp.AxisX - centerPx.x) * worldScale;
        AddRevolutionPart(acc, bodyProfile, axisWorldX, Mathf.Clamp(radialSegments, 28, 36));

        // 2) Bézier sınırlarından silüet ve gövde maskelerini üret
        bool[,] bezierMask = new bool[w, h];
        bool[,] bodyMask = new bool[w, h];
        int totalFg = 0;

        for (int y = 0; y < h; y++)
        {
            float yf = y + 0.5f;
            List<Vector2> oInt = ShapeClassifier.GetScanlineIntervals(hp.OuterPoly, yf);
            List<Vector2> hInt = ShapeClassifier.GetScanlineIntervals(hp.HolePoly, yf);
            List<Vector2> spans = ShapeClassifier.SubtractIntervals(oInt, hInt);

            for (int s = 0; s < spans.Count; s++)
            {
                int x0 = Mathf.Clamp(Mathf.CeilToInt(spans[s].x), 0, w - 1);
                int x1 = Mathf.Clamp(Mathf.FloorToInt(spans[s].y), 0, w - 1);
                for (int x = x0; x <= x1; x++)
                {
                    bezierMask[x, y] = true;
                    totalFg++;
                }
            }

            if (y >= hp.MinY && y <= hp.MaxY)
            {
                float rb = smoothR[y - hp.MinY];
                if (rb > 0.35f)
                {
                    int bx0 = Mathf.Clamp(Mathf.FloorToInt(hp.AxisX - rb - 0.8f), 0, w - 1);
                    int bx1 = Mathf.Clamp(Mathf.CeilToInt(hp.AxisX + rb + 0.8f), 0, w - 1);
                    for (int x = bx0; x <= bx1; x++)
                        bodyMask[x, y] = true;
                }
            }
        }

        // 3) Kulp (dairesel Sweep tüp)
        AddHandleSweepPart(acc, hp, bezierMask, w, h, GetBodyRadiusAtY, worldScale, centerPx, 16);

        // 4) Kulp dışındaki belirgin yan uzantılar (ör. çaydanlık ibiği)
        bool[,] residual = new bool[w, h];
        float sideSign = hp.HandleOnRight ? 1f : -1f;
        float holeH = Mathf.Max(2f, hp.HoleMaxY - hp.HoleMinY);
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (!bezierMask[x, y] || bodyMask[x, y]) continue;
                bool onHandleSide = (x - hp.AxisX) * sideSign > 0f &&
                                    y >= hp.HoleMinY - holeH * 0.45f &&
                                    y <= hp.HoleMaxY + holeH * 0.45f;
                if (!onHandleSide)
                    residual[x, y] = true;
            }
        }

        int minCompArea = Mathf.Max(20, Mathf.RoundToInt(totalFg * 0.025f));
        float minProtrusion = Mathf.Max(3.5f, maxDim * 0.055f);
        List<List<Vector2Int>> branches = ExtractConnectedComponents(residual, w, h, minCompArea);
        for (int bi = 0; bi < branches.Count; bi++)
        {
            float maxOut = 0f;
            List<Vector2Int> comp = branches[bi];
            for (int ci = 0; ci < comp.Count; ci++)
            {
                float rb = GetBodyRadiusAtY(comp[ci].y);
                float outDist = Mathf.Abs(comp[ci].x - hp.AxisX) - rb;
                if (outDist > maxOut) maxOut = outDist;
            }
            if (maxOut < minProtrusion) continue;
            AddBranchSweepPart(acc, comp, hp.AxisX, worldScale, centerPx, 18);
        }

        return acc.ToMesh($"HybridRevSweep_{img.FileName}");
    }

    private static void BridgeShoulderBump(float[] r, int holeEdgeRow, int band, float maxR, int dir, int count)
    {
        int anchorIn = holeEdgeRow - dir;
        if (anchorIn < 0 || anchorIn >= count || r[anchorIn] <= 1f) return;

        float rIn = r[anchorIn];
        float peak = rIn;
        int anchorOut = -1;

        for (int k = 1; k <= band; k++)
        {
            int idx = holeEdgeRow + dir * k;
            if (idx < 0 || idx >= count) break;
            if (r[idx] > peak) peak = r[idx];
            if (r[idx] < rIn - maxR * 0.04f)
            {
                anchorOut = idx;
                break;
            }
        }

        if (anchorOut < 0) return;
        float rOut = r[anchorOut];
        if (peak <= Mathf.Max(rIn, rOut) + maxR * 0.03f) return;

        int span = Mathf.Abs(anchorOut - anchorIn);
        if (span < 2) return;
        for (int s = 1; s < span; s++)
        {
            int idx = anchorIn + dir * s;
            float t = (float)s / span;
            r[idx] = Mathf.Lerp(rIn, rOut, t);
        }
    }

    private static void AddHandleSweepPart(
        MeshAccumulator acc,
        HybridProfileData hp,
        bool[,] bezierMask,
        int w,
        int h,
        Func<float, float> getBodyRadiusAtY,
        float worldScale,
        Vector2 centerPx,
        int tubeRadial)
    {
        float sideSign = hp.HandleOnRight ? 1f : -1f;
        Vector2 hc = hp.HoleCenter;
        float maxDim = Mathf.Max(w, h);
        float maxMarch = maxDim * 0.85f;

        List<float> sampleAngles = new List<float>();
        List<Vector2> sampleCenters = new List<Vector2>();
        List<float> sampleRadii = new List<float>();

        for (float deg = -115f; deg <= 115f; deg += 8.5f)
        {
            float rad = deg * Mathf.Deg2Rad;
            Vector2 dir = new Vector2(sideSign * Mathf.Cos(rad), Mathf.Sin(rad));

            float tInner = -1f;
            for (float t = 0.5f; t < maxMarch; t += 0.5f)
            {
                Vector2 p = hc + dir * t;
                int ix = Mathf.RoundToInt(p.x);
                int iy = Mathf.RoundToInt(p.y);
                if (ix < 0 || ix >= w || iy < 0 || iy >= h) break;
                if (bezierMask[ix, iy])
                {
                    tInner = t;
                    break;
                }
            }
            if (tInner < 0f) continue;

            Vector2 pIn = hc + dir * tInner;
            float rBodyIn = getBodyRadiusAtY(pIn.y);
            if ((pIn.x - hp.AxisX) * sideSign < rBodyIn - 0.5f) continue;

            float tOuter = tInner;
            for (float t = tInner + 0.5f; t < maxMarch; t += 0.5f)
            {
                Vector2 p = hc + dir * t;
                int ix = Mathf.RoundToInt(p.x);
                int iy = Mathf.RoundToInt(p.y);
                if (ix < 0 || ix >= w || iy < 0 || iy >= h) break;
                if (!bezierMask[ix, iy]) break;

                float rBody = getBodyRadiusAtY(p.y);
                if ((p.x - hp.AxisX) * sideSign < rBody - 1.5f) break;
                tOuter = t;
            }

            float thick = tOuter - tInner;
            if (thick < 1.2f) continue;

            sampleAngles.Add(deg);
            sampleCenters.Add(hc + dir * (0.5f * (tInner + tOuter)));
            sampleRadii.Add(0.5f * thick);
        }

        if (sampleCenters.Count < 4) return;

        List<float> midRadii = new List<float>();
        for (int i = 0; i < sampleAngles.Count; i++)
            if (Mathf.Abs(sampleAngles[i]) <= 50f) midRadii.Add(sampleRadii[i]);
        if (midRadii.Count == 0) midRadii.AddRange(sampleRadii);
        midRadii.Sort();
        float medR = midRadii[midRadii.Count / 2];

        List<Vector2> centers = new List<Vector2>();
        List<float> radii = new List<float>();
        for (int i = 0; i < sampleCenters.Count; i++)
        {
            if (sampleRadii[i] <= medR * 2.0f)
            {
                centers.Add(sampleCenters[i]);
                // Ham piksel dalgalanmasını gidermek için medyan kalınlığa yaklaştır
                radii.Add(Mathf.Lerp(medR, sampleRadii[i], 0.35f));
            }
        }
        if (centers.Count < 4) return;

        // Kulp merkezini ve kalınlığını 5 geçişte pürüzsüzleştir
        for (int pass = 0; pass < 5; pass++)
        {
            List<Vector2> sc = new List<Vector2>(centers);
            List<float> sr = new List<float>(radii);
            for (int i = 1; i < centers.Count - 1; i++)
            {
                sc[i] = 0.25f * centers[i - 1] + 0.5f * centers[i] + 0.25f * centers[i + 1];
                sr[i] = 0.25f * radii[i - 1] + 0.5f * radii[i] + 0.25f * radii[i + 1];
            }
            centers = sc;
            radii = sr;
        }

        // Uçları yatay boru yerine kulpun kendi eğri teğeti yönünde gövde içine göm
        Vector2 inStart = centers[0] - centers[1];
        if (inStart.sqrMagnitude < 1e-6f) inStart = new Vector2(-sideSign, 0f);
        inStart.Normalize();
        if (inStart.x * sideSign > -0.25f)
            inStart = new Vector2(-sideSign, inStart.y * 0.5f).normalized;

        Vector2 inEnd = centers[centers.Count - 1] - centers[centers.Count - 2];
        if (inEnd.sqrMagnitude < 1e-6f) inEnd = new Vector2(-sideSign, 0f);
        inEnd.Normalize();
        if (inEnd.x * sideSign > -0.25f)
            inEnd = new Vector2(-sideSign, inEnd.y * 0.5f).normalized;

        Vector2 anchorStart = MarchIntoBody(centers[0], inStart, hp.AxisX, sideSign, getBodyRadiusAtY, medR, maxDim);
        Vector2 anchorEnd = MarchIntoBody(centers[centers.Count - 1], inEnd, hp.AxisX, sideSign, getBodyRadiusAtY, medR, maxDim);

        centers.Insert(0, anchorStart);
        radii.Insert(0, radii[0]);
        centers.Add(anchorEnd);
        radii.Add(radii[radii.Count - 1]);

        List<Vector2> worldCenters = new List<Vector2>(centers.Count);
        List<float> worldRadii = new List<float>(radii.Count);
        for (int i = 0; i < centers.Count; i++)
        {
            worldCenters.Add((centers[i] - centerPx) * worldScale);
            worldRadii.Add(Mathf.Max(0.002f, radii[i] * worldScale));
        }

        AddPlanarTubePart(acc, worldCenters, worldRadii, fixedDirV: null, tubeRadial, capStart: true, capEnd: true);
    }

    private static Vector2 MarchIntoBody(
        Vector2 start, Vector2 dir, float axisX, float sideSign,
        Func<float, float> getBodyRadiusAtY, float medR, float maxDim)
    {
        float maxStep = Mathf.Clamp(medR * 2.8f, 2f, maxDim * 0.15f);
        float targetEmbed = Mathf.Max(1.0f, medR * 0.85f);
        Vector2 p = start;
        for (float d = 0.5f; d <= maxStep; d += 0.5f)
        {
            p = start + dir * d;
            float rBody = getBodyRadiusAtY(p.y);
            float distFromAxis = (p.x - axisX) * sideSign;
            if (rBody > 0.5f && distFromAxis <= rBody - targetEmbed)
                return p;
            if (distFromAxis <= 1.0f)
                return p;
        }
        return p;
    }

    private static void AddBranchSweepPart(
        MeshAccumulator acc,
        List<Vector2Int> pixels,
        float bodyAxisX,
        float worldScale,
        Vector2 centerPx,
        int tubeRadial)
    {
        if (pixels.Count < 10) return;

        float cx = 0f, cy = 0f;
        for (int i = 0; i < pixels.Count; i++) { cx += pixels[i].x; cy += pixels[i].y; }
        cx /= pixels.Count;
        cy /= pixels.Count;

        double cxx = 0, cyy = 0, cxy = 0;
        for (int i = 0; i < pixels.Count; i++)
        {
            double dx = pixels[i].x - cx;
            double dy = pixels[i].y - cy;
            cxx += dx * dx;
            cyy += dy * dy;
            cxy += dx * dy;
        }
        double theta = 0.5 * Math.Atan2(2.0 * cxy, cxx - cyy);
        Vector2 uAxis = new Vector2((float)Math.Cos(theta), (float)Math.Sin(theta)).normalized;

        Vector2 fromBody = new Vector2(cx - bodyAxisX, 0f);
        if (Vector2.Dot(uAxis, fromBody) < 0f) uAxis = -uAxis;
        Vector2 vAxis = new Vector2(-uAxis.y, uAxis.x);

        float sMin = float.MaxValue, sMax = float.MinValue;
        for (int i = 0; i < pixels.Count; i++)
        {
            float s = pixels[i].x * uAxis.x + pixels[i].y * uAxis.y;
            if (s < sMin) sMin = s;
            if (s > sMax) sMax = s;
        }
        float len = sMax - sMin;
        if (len < 4f) return;

        const int bins = 16;
        float[] vMin = new float[bins];
        float[] vMax = new float[bins];
        bool[] hasData = new bool[bins];
        for (int b = 0; b < bins; b++) { vMin[b] = float.MaxValue; vMax[b] = float.MinValue; }

        for (int i = 0; i < pixels.Count; i++)
        {
            float px = pixels[i].x;
            float py = pixels[i].y;
            float s = px * uAxis.x + py * uAxis.y;
            float v = px * vAxis.x + py * vAxis.y;
            int bi = Mathf.Clamp(Mathf.FloorToInt((s - sMin) / len * bins), 0, bins - 1);
            if (v < vMin[bi]) vMin[bi] = v;
            if (v > vMax[bi]) vMax[bi] = v;
            hasData[bi] = true;
        }

        List<float> stS = new List<float>();
        List<float> stC = new List<float>();
        List<float> stR = new List<float>();
        for (int b = 0; b < bins; b++)
        {
            if (!hasData[b]) continue;
            float s = sMin + (b + 0.5f) * (len / bins);
            float c = 0.5f * (vMin[b] + vMax[b]);
            float r = Mathf.Max(0.5f, 0.5f * (vMax[b] - vMin[b]) + 0.25f);
            stS.Add(s);
            stC.Add(c);
            stR.Add(r);
        }
        if (stS.Count < 3) return;

        int baseIdx = 0;
        float maxBaseR = 0f;
        int searchLimit = Mathf.Max(1, Mathf.RoundToInt(stS.Count * 0.45f));
        for (int i = 0; i < searchLimit; i++)
            if (stR[i] > maxBaseR) { maxBaseR = stR[i]; baseIdx = i; }

        List<Vector2> centersPx = new List<Vector2>();
        List<float> radiiPx = new List<float>();

        Vector2 baseCenterPx = uAxis * stS[baseIdx] + vAxis * stC[baseIdx];
        centersPx.Add(baseCenterPx - uAxis * (len * 0.25f));
        radiiPx.Add(maxBaseR);

        for (int i = baseIdx; i < stS.Count; i++)
        {
            centersPx.Add(uAxis * stS[i] + vAxis * stC[i]);
            radiiPx.Add(stR[i]);
        }

        Vector2 tipLast = centersPx[centersPx.Count - 1];
        float tipProj = Vector2.Dot(tipLast, uAxis);
        centersPx[centersPx.Count - 1] = tipLast + uAxis * (sMax - tipProj);

        // İbik yüzeyindeki piksel boğumlarını gider
        if (centersPx.Count >= 4)
        {
            for (int pass = 0; pass < 4; pass++)
            {
                List<Vector2> sc = new List<Vector2>(centersPx);
                List<float> sr = new List<float>(radiiPx);
                for (int i = 1; i < centersPx.Count - 1; i++)
                {
                    sc[i] = 0.25f * centersPx[i - 1] + 0.5f * centersPx[i] + 0.25f * centersPx[i + 1];
                    sr[i] = 0.25f * radiiPx[i - 1] + 0.5f * radiiPx[i] + 0.25f * radiiPx[i + 1];
                }
                centersPx = sc;
                radiiPx = sr;
            }
        }

        List<Vector2> worldCenters = new List<Vector2>(centersPx.Count);
        List<float> worldRadii = new List<float>(radiiPx.Count);
        for (int i = 0; i < centersPx.Count; i++)
        {
            worldCenters.Add((centersPx[i] - centerPx) * worldScale);
            worldRadii.Add(Mathf.Max(0.002f, radiiPx[i] * worldScale));
        }

        AddPlanarTubePart(acc, worldCenters, worldRadii, fixedDirV: vAxis, tubeRadial, capStart: true, capEnd: true);
    }

    private static void AddPlanarTubePart(
        MeshAccumulator acc,
        List<Vector2> centers,
        List<float> radii,
        Vector2? fixedDirV,
        int radialSegments,
        bool capStart,
        bool capEnd)
    {
        int n = centers.Count;
        if (n < 2) return;

        int cols = radialSegments + 1;
        List<Vector3> verts = new List<Vector3>();
        List<Vector2> uvs = new List<Vector2>();
        List<int> tris = new List<int>();
        List<Vector2Int> seamPairs = new List<Vector2Int>();

        Vector2[] dirVs = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            if (fixedDirV.HasValue)
            {
                dirVs[i] = fixedDirV.Value.normalized;
            }
            else
            {
                Vector2 tan;
                if (i == 0) tan = centers[1] - centers[0];
                else if (i == n - 1) tan = centers[n - 1] - centers[n - 2];
                else tan = centers[i + 1] - centers[i - 1];
                if (tan.sqrMagnitude < 1e-10f) tan = Vector2.up;
                tan.Normalize();
                dirVs[i] = new Vector2(-tan.y, tan.x);
            }
        }

        for (int i = 0; i < n; i++)
        {
            int rowStart = verts.Count;
            Vector2 c = centers[i];
            Vector2 dv = dirVs[i];
            float r = radii[i];
            float v = (float)i / (n - 1);

            for (int s = 0; s < cols; s++)
            {
                float u = (float)s / radialSegments;
                float ang = u * Mathf.PI * 2f;
                float cosA = Mathf.Cos(ang);
                float sinA = Mathf.Sin(ang);
                verts.Add(new Vector3(c.x + dv.x * (r * cosA), c.y + dv.y * (r * cosA), r * sinA));
                uvs.Add(new Vector2(u, v));
            }
            seamPairs.Add(new Vector2Int(rowStart, rowStart + radialSegments));
        }

        for (int i = 0; i < n - 1; i++)
        {
            int r0 = i * cols;
            int r1 = (i + 1) * cols;
            for (int s = 0; s < radialSegments; s++)
            {
                int bl = r0 + s;
                int br = r0 + s + 1;
                int tl = r1 + s;
                int tr = r1 + s + 1;
                tris.Add(bl); tris.Add(br); tris.Add(tr);
                tris.Add(bl); tris.Add(tr); tris.Add(tl);
            }
        }

        if (capStart && radii[0] > 1e-4f)
            AddSweepCap(verts, uvs, tris, new Vector3(centers[0].x, centers[0].y, 0f), dirVs[0], radii[0], radialSegments, invertOrder: true);

        if (capEnd && radii[n - 1] > 1e-4f)
            AddSweepCap(verts, uvs, tris, new Vector3(centers[n - 1].x, centers[n - 1].y, 0f), dirVs[n - 1], radii[n - 1], radialSegments, invertOrder: false);

        acc.AddPart(verts, uvs, tris, seamPairs);
    }

    private static List<List<Vector2Int>> ExtractConnectedComponents(bool[,] mask, int w, int h, int minArea)
    {
        bool[,] visited = new bool[w, h];
        List<List<Vector2Int>> comps = new List<List<Vector2Int>>();
        Queue<Vector2Int> q = new Queue<Vector2Int>();

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (!mask[x, y] || visited[x, y]) continue;
                List<Vector2Int> comp = new List<Vector2Int>();
                visited[x, y] = true;
                q.Enqueue(new Vector2Int(x, y));

                while (q.Count > 0)
                {
                    Vector2Int p = q.Dequeue();
                    comp.Add(p);
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int nx = p.x + dx;
                            int ny = p.y + dy;
                            if (nx >= 0 && nx < w && ny >= 0 && ny < h && mask[nx, ny] && !visited[nx, ny])
                            {
                                visited[nx, ny] = true;
                                q.Enqueue(new Vector2Int(nx, ny));
                            }
                        }
                    }
                }
                if (comp.Count >= minArea) comps.Add(comp);
            }
        }
        return comps;
    }

    private static float Median3(float a, float b, float c)
    {
        if (a > b) { float t = a; a = b; b = t; }
        if (b > c) { float t = b; b = c; c = t; }
        if (a > b) { b = a; }
        return b;
    }

    // ====================== EĞRİ BOYUNCA KESİT TAŞIMA (SWEEP - YAY UZUNLUĞU TABAN TESPİTLİ) ======================
    private static Mesh BuildSweepMesh(
        BinaryImageData img,
        FittedShape fitted,
        ClassificationResult classification,
        float worldScale,
        Vector2 centerPx,
        int radialSegments,
        int curveSamplesPerSegment)
    {
        List<Vector2> rawPoly = CleanPolygon(fitted.OuterCurves[0].SampleClosed(Mathf.Max(24, curveSamplesPerSegment)), 0.05f);
        if (rawPoly.Count < 6) return new Mesh();

        // Çözünürlük ve segment uzunluğundan bağımsız eşit yay-uzunluğu örneklemesi
        List<Vector2> poly = ResampleClosedUniform(rawPoly, 160);

        Vector2 uAxis = classification.SweepAxisU.sqrMagnitude > 1e-6f
            ? classification.SweepAxisU.normalized
            : Vector2.right;

        ExtractSweepSides(poly, uAxis, out List<Vector2> sideA, out List<Vector2> sideB, out bool hasFlatBase, out int cornerCount);
        if (sideA.Count < 2 || sideB.Count < 2) return new Mesh();

        const int stationCount = 24;
        int sweepRadial = Mathf.Clamp(radialSegments, 20, 24);

        List<Vector2> ptsA = ResamplePolyline(sideA, stationCount);
        List<Vector2> ptsB = ResamplePolyline(sideB, stationCount);

        Vector2[] centersPx = new Vector2[stationCount];
        float[] radii = new float[stationCount];
        Vector2[] dirVs = new Vector2[stationCount];

        Vector2 fallbackDir = new Vector2(-uAxis.y, uAxis.x);
        for (int i = 0; i < stationCount; i++)
        {
            centersPx[i] = 0.5f * (ptsA[i] + ptsB[i]);
            Vector2 span = ptsB[i] - ptsA[i];
            float len = span.magnitude;
            radii[i] = 0.5f * len * worldScale;
            if (len > 1e-4f)
            {
                dirVs[i] = span / len;
                fallbackDir = dirVs[i];
            }
            else
            {
                dirVs[i] = fallbackDir;
            }
        }
        for (int i = stationCount - 2; i >= 0; i--)
            if (radii[i] < 1e-5f && radii[i + 1] >= 1e-5f) dirVs[i] = dirVs[i + 1];

        // Düz tabanı (0) ve sivri ucu (son) sabit tutarak ara istasyonları hafif yumuşat
        for (int pass = 0; pass < 2; pass++)
        {
            Vector2[] sc = (Vector2[])centersPx.Clone();
            float[] sr = (float[])radii.Clone();
            for (int i = 1; i < stationCount - 1; i++)
            {
                sc[i] = 0.25f * centersPx[i - 1] + 0.5f * centersPx[i] + 0.25f * centersPx[i + 1];
                sr[i] = 0.25f * radii[i - 1] + 0.5f * radii[i] + 0.25f * radii[i + 1];
            }
            centersPx = sc;
            radii = sr;
        }

        Vector2 tan0 = centersPx[Mathf.Min(1, stationCount - 1)] - centersPx[0];
        if (tan0.sqrMagnitude < 1e-6f) tan0 = centersPx[stationCount - 1] - centersPx[0];
        float chirality = tan0.x * dirVs[0].y - tan0.y * dirVs[0].x;
        bool flipWinding = chirality >= 0f;

        Debug.Log($"[Sweep] {img.FileName}: hasFlatBase={hasFlatBase}, corners={cornerCount}, r0={radii[0]:F3}, rEnd={radii[stationCount - 1]:F3}");

        int cols = sweepRadial + 1;
        List<Vector3> verts = new List<Vector3>();
        List<Vector2> uvs = new List<Vector2>();
        List<int> tris = new List<int>();
        List<Vector2Int> seamPairs = new List<Vector2Int>();

        Vector3 ToWorld(Vector2 pPx)
        {
            Vector2 wp = (pPx - centerPx) * worldScale;
            return new Vector3(wp.x, wp.y, 0f);
        }

        for (int i = 0; i < stationCount; i++)
        {
            int rowStart = verts.Count;
            Vector3 c = ToWorld(centersPx[i]);
            float r = radii[i];
            Vector2 dv = dirVs[i];
            float v = (float)i / (stationCount - 1);

            for (int s = 0; s < cols; s++)
            {
                float u = (float)s / sweepRadial;
                float ang = u * Mathf.PI * 2f;
                float cosA = Mathf.Cos(ang);
                float sinA = Mathf.Sin(ang);
                verts.Add(new Vector3(c.x + dv.x * (r * cosA), c.y + dv.y * (r * cosA), r * sinA));
                uvs.Add(new Vector2(u, v));
            }
            seamPairs.Add(new Vector2Int(rowStart, rowStart + sweepRadial));
        }

        for (int i = 0; i < stationCount - 1; i++)
        {
            int row0 = i * cols;
            int row1 = (i + 1) * cols;
            for (int s = 0; s < sweepRadial; s++)
            {
                int bl = row0 + s;
                int br = row0 + s + 1;
                int tl = row1 + s;
                int tr = row1 + s + 1;
                if (!flipWinding)
                {
                    tris.Add(bl); tris.Add(tl); tris.Add(tr);
                    tris.Add(bl); tris.Add(tr); tris.Add(br);
                }
                else
                {
                    tris.Add(bl); tris.Add(br); tris.Add(tr);
                    tris.Add(bl); tris.Add(tr); tris.Add(tl);
                }
            }
        }

        if (hasFlatBase || radii[0] > 1e-4f)
            AddSweepCap(verts, uvs, tris, ToWorld(centersPx[0]), dirVs[0], radii[0], sweepRadial, invertOrder: flipWinding);
        if (radii[stationCount - 1] > 1e-4f)
            AddSweepCap(verts, uvs, tris, ToWorld(centersPx[stationCount - 1]), dirVs[stationCount - 1], radii[stationCount - 1], sweepRadial, invertOrder: !flipWinding);

        Vector3[] normals = ComputeNormalsManually(verts, tris, seamPairs);
        return FinalizeMesh(verts, uvs, tris, normals, $"Sweep_{img.FileName}");
    }

    private static void AddSweepCap(
        List<Vector3> verts, List<Vector2> uvs, List<int> tris,
        Vector3 center, Vector2 dirV, float radius, int radialSegments, bool invertOrder)
    {
        if (radius <= 1e-4f) return;
        int cIdx = verts.Count;
        verts.Add(center);
        uvs.Add(new Vector2(0.5f, 0.5f));
        int ringStart = verts.Count;
        int cols = radialSegments + 1;
        for (int s = 0; s < cols; s++)
        {
            float ang = (float)s / radialSegments * Mathf.PI * 2f;
            float cosA = Mathf.Cos(ang);
            float sinA = Mathf.Sin(ang);
            verts.Add(new Vector3(center.x + dirV.x * (radius * cosA), center.y + dirV.y * (radius * cosA), radius * sinA));
            uvs.Add(new Vector2(0.5f + 0.5f * cosA, 0.5f + 0.5f * sinA));
        }
        for (int s = 0; s < radialSegments; s++)
        {
            tris.Add(cIdx);
            if (!invertOrder) { tris.Add(ringStart + s); tris.Add(ringStart + s + 1); }
            else { tris.Add(ringStart + s + 1); tris.Add(ringStart + s); }
        }
    }

    private static void ExtractSweepSides(
        List<Vector2> poly, Vector2 uAxis,
        out List<Vector2> sideA, out List<Vector2> sideB,
        out bool hasFlatBase, out int cornerCount)
    {
        int n = poly.Count;
        float sMin = float.MaxValue, sMax = float.MinValue;
        int idxMin = 0, idxMax = 0;
        for (int i = 0; i < n; i++)
        {
            float s = Vector2.Dot(poly[i], uAxis);
            if (s < sMin) { sMin = s; idxMin = i; }
            if (s > sMax) { sMax = s; idxMax = i; }
        }
        float totalLen = Mathf.Max(1e-4f, sMax - sMin);

        // Sabit çevre oranlı pencere (160 noktanın ~%3.1'i)
        int k = Mathf.Max(3, n / 32);
        float maxDot = -2f;
        int startShift = 0;
        float[] dots = new float[n];
        for (int i = 0; i < n; i++)
        {
            Vector2 prev = poly[i] - poly[(i - k + n) % n];
            Vector2 next = poly[(i + k) % n] - poly[i];
            float d = (prev.sqrMagnitude > 1e-6f && next.sqrMagnitude > 1e-6f)
                ? Vector2.Dot(prev.normalized, next.normalized)
                : 1f;
            dots[i] = d;
            if (d > maxDot) { maxDot = d; startShift = i; }
        }

        List<int> corners = new List<int>();
        bool inCorner = false;
        int bestIdx = -1;
        float bestDot = 2f;
        for (int step = 0; step < n; step++)
        {
            int idx = (startShift + step) % n;
            if (dots[idx] < 0.80f)
            {
                if (!inCorner || dots[idx] < bestDot)
                {
                    bestIdx = idx;
                    bestDot = dots[idx];
                    inCorner = true;
                }
            }
            else if (inCorner)
            {
                corners.Add(bestIdx);
                inCorner = false;
            }
        }
        if (inCorner) corners.Add(bestIdx);
        cornerCount = corners.Count;

        int baseIdxA = -1, baseIdxB = -1, tipIdx = -1;
        float bestScore = -1f;

        if (corners.Count >= 3)
        {
            for (int c = 0; c < corners.Count; c++)
            {
                int a = corners[c];
                int b = corners[(c + 1) % corners.Count];

                float arcLen = 0f;
                int cur = a;
                while (cur != b)
                {
                    int nxt = (cur + 1) % n;
                    arcLen += Vector2.Distance(poly[cur], poly[nxt]);
                    cur = nxt;
                }
                float chordLen = Vector2.Distance(poly[a], poly[b]);
                if (arcLen < 1e-4f) continue;

                float straightness = chordLen / arcLen;
                if (straightness < 0.95f || chordLen < totalLen * 0.10f || chordLen > totalLen * 0.65f)
                    continue;

                Vector2 mid = 0.5f * (poly[a] + poly[b]);
                int farIdx = a;
                float farDist = 0f;
                for (int i = 0; i < n; i++)
                {
                    float d = Vector2.Distance(poly[i], mid);
                    if (d > farDist) { farDist = d; farIdx = i; }
                }
                if (farDist < totalLen * 0.65f || IsOnForwardArc(farIdx, a, b)) continue;

                float score = straightness * straightness * chordLen * (farDist / totalLen);
                if (score > bestScore)
                {
                    bestScore = score;
                    baseIdxA = a;
                    baseIdxB = b;
                    tipIdx = farIdx;
                }
            }
        }

        if (baseIdxA >= 0)
        {
            hasFlatBase = true;
            sideA = ExtractPolyline(poly, baseIdxB, tipIdx, forward: true);
            sideB = ExtractPolyline(poly, baseIdxA, tipIdx, forward: false);
        }
        else
        {
            hasFlatBase = false;
            sideA = ExtractPolyline(poly, idxMin, idxMax, forward: true);
            sideB = ExtractPolyline(poly, idxMin, idxMax, forward: false);
        }
    }

    private static bool IsOnForwardArc(int idx, int start, int end)
    {
        if (start <= end) return idx >= start && idx <= end;
        return idx >= start || idx <= end;
    }

    private static List<Vector2> ResampleClosedUniform(List<Vector2> closed, int count)
    {
        int m = closed.Count;
        List<Vector2> outPts = new List<Vector2>(count);
        if (m < 3 || count < 3) return new List<Vector2>(closed);

        float[] cumLen = new float[m + 1];
        cumLen[0] = 0f;
        for (int i = 0; i < m; i++)
            cumLen[i + 1] = cumLen[i] + Vector2.Distance(closed[i], closed[(i + 1) % m]);

        float total = cumLen[m];
        if (total < 1e-6f) return new List<Vector2>(closed);

        int seg = 0;
        for (int i = 0; i < count; i++)
        {
            float target = total * ((float)i / count);
            while (seg < m - 1 && cumLen[seg + 1] < target) seg++;
            float segLen = cumLen[seg + 1] - cumLen[seg];
            float t = segLen > 1e-6f ? Mathf.Clamp01((target - cumLen[seg]) / segLen) : 0f;
            outPts.Add(Vector2.Lerp(closed[seg], closed[(seg + 1) % m], t));
        }
        return outPts;
    }

    private static List<Vector2> ExtractPolyline(List<Vector2> poly, int startIdx, int endIdx, bool forward)
    {
        List<Vector2> result = new List<Vector2>();
        int n = poly.Count;
        int cur = startIdx;
        int guard = 0;
        while (guard++ <= n)
        {
            result.Add(poly[cur]);
            if (cur == endIdx) break;
            cur = forward ? (cur + 1) % n : (cur - 1 + n) % n;
        }
        return result;
    }

    private static List<Vector2> ResamplePolyline(List<Vector2> pts, int count)
    {
        List<Vector2> outPts = new List<Vector2>(count);
        if (pts.Count == 0) return outPts;
        if (pts.Count == 1 || count <= 1)
        {
            for (int i = 0; i < count; i++) outPts.Add(pts[0]);
            return outPts;
        }

        float[] cumLen = new float[pts.Count];
        cumLen[0] = 0f;
        for (int i = 1; i < pts.Count; i++)
            cumLen[i] = cumLen[i - 1] + Vector2.Distance(pts[i - 1], pts[i]);
        float total = cumLen[pts.Count - 1];
        if (total < 1e-6f)
        {
            for (int i = 0; i < count; i++) outPts.Add(pts[0]);
            return outPts;
        }

        int seg = 0;
        for (int i = 0; i < count; i++)
        {
            float target = total * ((float)i / (count - 1));
            while (seg < pts.Count - 2 && cumLen[seg + 1] < target) seg++;
            float segLen = cumLen[seg + 1] - cumLen[seg];
            float t = segLen > 1e-6f ? Mathf.Clamp01((target - cumLen[seg]) / segLen) : 0f;
            outPts.Add(Vector2.Lerp(pts[seg], pts[seg + 1], t));
        }
        return outPts;
    }

    // ====================== DERİNLİK KAZANDIRMA (EXTRUSION) ======================
    private static Mesh BuildExtrusionMesh(
        BinaryImageData img,
        FittedShape fitted,
        float worldScale,
        Vector2 centerPx,
        int curveSamplesPerSegment,
        float depthRatio)
    {
        List<List<Vector2>> outers = new List<List<Vector2>>();
        foreach (var oc in fitted.OuterCurves)
        {
            List<Vector2> poly = CleanPolygon(oc.SampleClosed(curveSamplesPerSegment), 0.05f);
            if (poly.Count >= 3)
            {
                if (SignedArea2D(poly) < 0f) poly.Reverse();
                outers.Add(poly);
            }
        }

        List<List<Vector2>> holes = new List<List<Vector2>>();
        foreach (var hc in fitted.HoleCurves)
        {
            List<Vector2> poly = CleanPolygon(hc.SampleClosed(Mathf.Max(12, curveSamplesPerSegment)), 0.05f);
            if (poly.Count >= 3)
            {
                if (SignedArea2D(poly) > 0f) poly.Reverse();
                holes.Add(poly);
            }
        }

        List<List<List<Vector2>>> outerHoles = new List<List<List<Vector2>>>();
        for (int i = 0; i < outers.Count; i++) outerHoles.Add(new List<List<Vector2>>());

        foreach (var h in holes)
        {
            int bestOuter = -1;
            float bestArea = float.MaxValue;
            Vector2 testPt = h[0];
            for (int i = 0; i < outers.Count; i++)
            {
                float area = Mathf.Abs(SignedArea2D(outers[i]));
                if (area < bestArea && PointInPolygon(testPt, outers[i]))
                {
                    bestArea = area;
                    bestOuter = i;
                }
            }
            if (bestOuter >= 0) outerHoles[bestOuter].Add(h);
        }

        float maxBbox = Mathf.Max(img.Width, img.Height);
        float halfDepth = 0.5f * Mathf.Clamp(depthRatio, 0.06f, 0.6f) * maxBbox * worldScale;

        List<Vector3> verts = new List<Vector3>();
        List<Vector2> uvs = new List<Vector2>();
        List<int> tris = new List<int>();

        for (int oi = 0; oi < outers.Count; oi++)
        {
            List<Vector2> outerPoly = outers[oi];
            List<List<Vector2>> myHoles = outerHoles[oi];

            List<Vector2> allPts = new List<Vector2>();
            List<int> outerIdxList = new List<int>(outerPoly.Count);
            foreach (var p in outerPoly)
            {
                outerIdxList.Add(allPts.Count);
                allPts.Add(p);
            }

            List<List<int>> holeIdxLists = new List<List<int>>(myHoles.Count);
            foreach (var h in myHoles)
            {
                List<int> hi = new List<int>(h.Count);
                foreach (var p in h)
                {
                    hi.Add(allPts.Count);
                    allPts.Add(p);
                }
                holeIdxLists.Add(hi);
            }

            List<int> merged = BridgeHoles(allPts, outerIdxList, holeIdxLists);
            List<int> capTris = EarClipTriangulate(allPts, merged);

            int frontBase = verts.Count;
            for (int i = 0; i < allPts.Count; i++)
            {
                Vector2 wp = (allPts[i] - centerPx) * worldScale;
                verts.Add(new Vector3(wp.x, wp.y, -halfDepth));
                uvs.Add(new Vector2(allPts[i].x / img.Width, allPts[i].y / img.Height));
            }
            int backBase = verts.Count;
            for (int i = 0; i < allPts.Count; i++)
            {
                Vector2 wp = (allPts[i] - centerPx) * worldScale;
                verts.Add(new Vector3(wp.x, wp.y, halfDepth));
                uvs.Add(new Vector2(allPts[i].x / img.Width, allPts[i].y / img.Height));
            }

            for (int t = 0; t < capTris.Count; t += 3)
            {
                int a = capTris[t];
                int b = capTris[t + 1];
                int c = capTris[t + 2];
                float area2 = Cross2D(allPts[b] - allPts[a], allPts[c] - allPts[a]);

                if (area2 < 0f)
                {
                    tris.Add(frontBase + a); tris.Add(frontBase + b); tris.Add(frontBase + c);
                    tris.Add(backBase + a); tris.Add(backBase + c); tris.Add(backBase + b);
                }
                else
                {
                    tris.Add(frontBase + a); tris.Add(frontBase + c); tris.Add(frontBase + b);
                    tris.Add(backBase + a); tris.Add(backBase + b); tris.Add(backBase + c);
                }
            }

            List<Vector2> outerCw = new List<Vector2>(outerPoly);
            outerCw.Reverse();
            AddSideWalls(verts, uvs, tris, outerCw, centerPx, worldScale, halfDepth);

            foreach (var h in myHoles)
            {
                List<Vector2> holeCcw = new List<Vector2>(h);
                holeCcw.Reverse();
                AddSideWalls(verts, uvs, tris, holeCcw, centerPx, worldScale, halfDepth);
            }
        }

        Vector3[] normals = ComputeNormalsManually(verts, tris, null);
        return FinalizeMesh(verts, uvs, tris, normals, $"Extrusion_{img.FileName}");
    }

    private static void AddSideWalls(
        List<Vector3> verts, List<Vector2> uvs, List<int> tris,
        List<Vector2> ring, Vector2 centerPx, float worldScale, float halfDepth)
    {
        int n = ring.Count;
        if (n < 3) return;

        Vector2[] edgeNormals = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            Vector2 d = ring[(i + 1) % n] - ring[i];
            Vector2 en = new Vector2(-d.y, d.x);
            edgeNormals[i] = en.sqrMagnitude > 1e-8f ? en.normalized : Vector2.right;
        }

        float perimeter = 0f;
        for (int i = 0; i < n; i++)
        {
            Vector2 aPx = ring[i];
            Vector2 bPx = ring[(i + 1) % n];
            float edgeLen = Vector2.Distance(aPx, bPx);
            if (edgeLen < 1e-4f) continue;

            bool smoothPrev = Vector2.Dot(edgeNormals[(i - 1 + n) % n], edgeNormals[i]) >= 0.85f;
            if (!smoothPrev || i == 0)
            {
                Vector2 wa = (aPx - centerPx) * worldScale;
                Vector2 wb = (bPx - centerPx) * worldScale;

                int i0 = verts.Count;
                verts.Add(new Vector3(wa.x, wa.y, -halfDepth)); uvs.Add(new Vector2(perimeter, 0f));
                verts.Add(new Vector3(wa.x, wa.y, halfDepth)); uvs.Add(new Vector2(perimeter, 1f));
                verts.Add(new Vector3(wb.x, wb.y, halfDepth)); uvs.Add(new Vector2(perimeter + edgeLen * worldScale, 1f));
                verts.Add(new Vector3(wb.x, wb.y, -halfDepth)); uvs.Add(new Vector2(perimeter + edgeLen * worldScale, 0f));

                tris.Add(i0); tris.Add(i0 + 1); tris.Add(i0 + 2);
                tris.Add(i0); tris.Add(i0 + 2); tris.Add(i0 + 3);
            }
            else
            {
                int prevBack = verts.Count - 2;
                int prevFront = verts.Count - 1;
                Vector2 wb = (bPx - centerPx) * worldScale;

                int newBack = verts.Count;
                verts.Add(new Vector3(wb.x, wb.y, halfDepth)); uvs.Add(new Vector2(perimeter + edgeLen * worldScale, 1f));
                int newFront = verts.Count;
                verts.Add(new Vector3(wb.x, wb.y, -halfDepth)); uvs.Add(new Vector2(perimeter + edgeLen * worldScale, 0f));

                tris.Add(prevFront); tris.Add(prevBack); tris.Add(newBack);
                tris.Add(prevFront); tris.Add(newBack); tris.Add(newFront);
            }
            perimeter += edgeLen * worldScale;
        }
    }

    // ====================== MANUEL NORMAL HESABI ======================
    public static Vector3[] ComputeNormalsManually(
        List<Vector3> verts, List<int> tris, List<Vector2Int> seamPairs)
    {
        Vector3[] normals = new Vector3[verts.Count];
        for (int i = 0; i < tris.Count; i += 3)
        {
            int i0 = tris[i];
            int i1 = tris[i + 1];
            int i2 = tris[i + 2];
            Vector3 faceNormal = Vector3.Cross(verts[i1] - verts[i0], verts[i2] - verts[i0]);
            normals[i0] += faceNormal;
            normals[i1] += faceNormal;
            normals[i2] += faceNormal;
        }

        if (seamPairs != null)
        {
            for (int i = 0; i < seamPairs.Count; i++)
            {
                int a = seamPairs[i].x;
                int b = seamPairs[i].y;
                if (a >= 0 && b >= 0 && a < normals.Length && b < normals.Length)
                {
                    Vector3 avg = normals[a] + normals[b];
                    normals[a] = avg;
                    normals[b] = avg;
                }
            }
        }

        for (int i = 0; i < normals.Length; i++)
        {
            float sq = normals[i].sqrMagnitude;
            normals[i] = sq > 1e-12f ? (normals[i] / Mathf.Sqrt(sq)) : Vector3.up;
        }
        return normals;
    }

    private static Mesh FinalizeMesh(
        List<Vector3> verts, List<Vector2> uvs, List<int> tris, Vector3[] normals, string name)
    {
        Mesh mesh = new Mesh { name = name };
        if (verts.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.SetNormals(normals);
        mesh.RecalculateBounds();
        return mesh;
    }

    // ====================== TEL KAFES (DX12 UYUMLU) ======================
    public static Mesh BuildWireframeMesh(Mesh solid)
    {
        Vector3[] verts = solid.vertices;
        int[] tris = solid.triangles;
        HashSet<long> uniqueEdges = new HashSet<long>();
        List<int> lineIndices = new List<int>(tris.Length * 2);

        void TryAdd(int a, int b)
        {
            int lo = a < b ? a : b;
            int hi = a < b ? b : a;
            long key = ((long)lo << 32) | (uint)hi;
            if (uniqueEdges.Add(key))
            {
                lineIndices.Add(lo);
                lineIndices.Add(hi);
            }
        }

        for (int i = 0; i < tris.Length; i += 3)
        {
            TryAdd(tris[i], tris[i + 1]);
            TryAdd(tris[i + 1], tris[i + 2]);
            TryAdd(tris[i + 2], tris[i]);
        }

        Mesh wire = new Mesh { name = solid.name + "_Wire" };
        if (verts.Length > 65000) wire.indexFormat = IndexFormat.UInt32;
        wire.vertices = verts;
        wire.SetIndices(lineIndices, MeshTopology.Lines, 0);
        wire.RecalculateBounds();
        return wire;
    }

    // ====================== DELİK KÖPRÜLEME & EAR-CLIPPING ======================
    private static List<int> BridgeHoles(List<Vector2> pts, List<int> outer, List<List<int>> holes)
    {
        if (holes.Count == 0) return new List<int>(outer);

        List<Tuple<float, int, List<int>>> sorted = new List<Tuple<float, int, List<int>>>();
        foreach (var h in holes)
        {
            int maxIdx = 0;
            float maxX = pts[h[0]].x;
            for (int i = 1; i < h.Count; i++)
                if (pts[h[i]].x > maxX) { maxX = pts[h[i]].x; maxIdx = i; }
            sorted.Add(Tuple.Create(maxX, maxIdx, h));
        }
        sorted.Sort((a, b) => b.Item1.CompareTo(a.Item1));

        List<int> poly = new List<int>(outer);
        foreach (var entry in sorted)
        {
            int holeLocalIdx = entry.Item2;
            List<int> hole = entry.Item3;
            Vector2 M = pts[hole[holeLocalIdx]];

            float closestX = float.MaxValue;
            int hitA = -1, hitB = -1;
            Vector2 I = M;

            for (int i = 0; i < poly.Count; i++)
            {
                int ai = poly[i];
                int bi = poly[(i + 1) % poly.Count];
                Vector2 a = pts[ai];
                Vector2 b = pts[bi];

                if ((a.y <= M.y && b.y > M.y) || (b.y <= M.y && a.y > M.y))
                {
                    float t = (M.y - a.y) / (b.y - a.y);
                    float ix = a.x + t * (b.x - a.x);
                    if (ix >= M.x - 1e-4f && ix < closestX)
                    {
                        closestX = ix;
                        I = new Vector2(ix, M.y);
                        hitA = i;
                        hitB = (i + 1) % poly.Count;
                    }
                }
            }

            if (hitA < 0)
            {
                int best = 0;
                float bestDist = float.MaxValue;
                for (int i = 0; i < poly.Count; i++)
                {
                    float d = (pts[poly[i]] - M).sqrMagnitude;
                    if (d < bestDist) { bestDist = d; best = i; }
                }
                poly = SpliceHole(poly, best, hole, holeLocalIdx);
                continue;
            }

            int pPos = pts[poly[hitA]].x >= pts[poly[hitB]].x ? hitA : hitB;
            Vector2 P = pts[poly[pPos]];

            if (Vector2.Distance(I, P) > 1e-3f)
            {
                float bestSlope = float.MaxValue;
                float bestDistSq = float.MaxValue;
                int chosenPos = pPos;

                for (int i = 0; i < poly.Count; i++)
                {
                    if (i == pPos) continue;
                    Vector2 R = pts[poly[i]];
                    if (R.x < M.x - 1e-4f) continue;

                    if (PointInTriangleInclusive(R, M, I, P))
                    {
                        Vector2 diff = R - M;
                        float slope = Mathf.Abs(diff.y) / Mathf.Max(1e-5f, diff.x);
                        float distSq = diff.sqrMagnitude;
                        if (slope < bestSlope - 1e-5f || (Mathf.Abs(slope - bestSlope) <= 1e-5f && distSq < bestDistSq))
                        {
                            bestSlope = slope;
                            bestDistSq = distSq;
                            chosenPos = i;
                        }
                    }
                }
                pPos = chosenPos;
            }

            poly = SpliceHole(poly, pPos, hole, holeLocalIdx);
        }
        return poly;
    }

    private static List<int> SpliceHole(List<int> outer, int outerPos, List<int> hole, int holeLocalIdx)
    {
        List<int> merged = new List<int>(outer.Count + hole.Count + 2);
        for (int i = 0; i <= outerPos; i++) merged.Add(outer[i]);
        for (int i = 0; i < hole.Count; i++) merged.Add(hole[(holeLocalIdx + i) % hole.Count]);
        merged.Add(hole[holeLocalIdx]);
        merged.Add(outer[outerPos]);
        for (int i = outerPos + 1; i < outer.Count; i++) merged.Add(outer[i]);
        return merged;
    }

    private static List<int> EarClipTriangulate(List<Vector2> pts, List<int> polygon)
    {
        List<int> work = new List<int>(polygon);
        List<int> tris = new List<int>(Mathf.Max(0, (work.Count - 2) * 3));
        int maxIters = work.Count * 6;
        int iters = 0;

        while (work.Count > 3 && iters++ < maxIters)
        {
            bool clipped = false;
            int n = work.Count;
            for (int i = 0; i < n; i++)
            {
                int iPrev = work[(i - 1 + n) % n];
                int iCur = work[i];
                int iNext = work[(i + 1) % n];
                Vector2 a = pts[iPrev], b = pts[iCur], c = pts[iNext];
                if (Cross2D(b - a, c - b) <= 1e-6f) continue;

                bool containsOther = false;
                for (int j = 0; j < n; j++)
                {
                    int idx = work[j];
                    if (idx == iPrev || idx == iCur || idx == iNext) continue;
                    Vector2 p = pts[idx];
                    if ((p - a).sqrMagnitude < 1e-8f || (p - b).sqrMagnitude < 1e-8f || (p - c).sqrMagnitude < 1e-8f) continue;
                    if (PointInTriangleInclusive(p, a, b, c)) { containsOther = true; break; }
                }
                if (!containsOther)
                {
                    tris.Add(iPrev); tris.Add(iCur); tris.Add(iNext);
                    work.RemoveAt(i);
                    clipped = true;
                    break;
                }
            }

            if (!clipped)
            {
                int fallbackIdx = -1;
                float bestCross = -1f;
                for (int i = 0; i < work.Count; i++)
                {
                    Vector2 a = pts[work[(i - 1 + work.Count) % work.Count]];
                    Vector2 b = pts[work[i]];
                    Vector2 c = pts[work[(i + 1) % work.Count]];
                    float cr = Cross2D(b - a, c - b);
                    if (cr > bestCross) { bestCross = cr; fallbackIdx = i; }
                }
                if (fallbackIdx < 0) break;
                tris.Add(work[(fallbackIdx - 1 + work.Count) % work.Count]);
                tris.Add(work[fallbackIdx]);
                tris.Add(work[(fallbackIdx + 1) % work.Count]);
                work.RemoveAt(fallbackIdx);
            }
        }

        if (work.Count == 3) { tris.Add(work[0]); tris.Add(work[1]); tris.Add(work[2]); }
        return tris;
    }

    private static List<Vector2> CleanPolygon(List<Vector2> pts, float minDist)
    {
        List<Vector2> clean = new List<Vector2>(pts.Count);
        float minSq = minDist * minDist;
        for (int i = 0; i < pts.Count; i++)
            if (clean.Count == 0 || (pts[i] - clean[clean.Count - 1]).sqrMagnitude >= minSq)
                clean.Add(pts[i]);
        while (clean.Count > 2 && (clean[0] - clean[clean.Count - 1]).sqrMagnitude < minSq)
            clean.RemoveAt(clean.Count - 1);
        return clean;
    }

    private static float Cross2D(Vector2 u, Vector2 v) => u.x * v.y - u.y * v.x;

    private static float SignedArea2D(List<Vector2> pts)
    {
        double area = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            Vector2 a = pts[i];
            Vector2 b = pts[(i + 1) % pts.Count];
            area += (double)a.x * b.y - (double)b.x * a.y;
        }
        return (float)(area * 0.5);
    }

    private static bool PointInPolygon(Vector2 p, List<Vector2> poly)
    {
        bool inside = false;
        int n = poly.Count;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            Vector2 a = poly[i], b = poly[j];
            if (((a.y > p.y) != (b.y > p.y)) &&
                (p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y + 1e-12f) + a.x))
                inside = !inside;
        }
        return inside;
    }

    private static bool PointInTriangleInclusive(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        float c1 = Cross2D(b - a, p - a);
        float c2 = Cross2D(c - b, p - b);
        float c3 = Cross2D(a - c, p - c);
        bool hasNeg = (c1 < -1e-5f) || (c2 < -1e-5f) || (c3 < -1e-5f);
        bool hasPos = (c1 > 1e-5f) || (c2 > 1e-5f) || (c3 > 1e-5f);
        return !(hasNeg && hasPos);
    }
}