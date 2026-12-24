using System;
using System.Collections.Generic;
using UnityEngine;

public struct CubicBezier
{
    public Vector2 P0;
    public Vector2 P1;
    public Vector2 P2;
    public Vector2 P3;

    public Vector2 Evaluate(float t)
    {
        float u = 1f - t;
        float u2 = u * u;
        float t2 = t * t;
        return (u2 * u) * P0 + (3f * u2 * t) * P1 + (3f * u * t2) * P2 + (t2 * t) * P3;
    }

    public Vector2 Derivative(float t)
    {
        float u = 1f - t;
        return 3f * u * u * (P1 - P0) + 6f * u * t * (P2 - P1) + 3f * t * t * (P3 - P2);
    }

    public Vector2 SecondDerivative(float t)
    {
        float u = 1f - t;
        return 6f * u * (P2 - 2f * P1 + P0) + 6f * t * (P3 - 2f * P2 + P1);
    }

    public static CubicBezier MakeLine(Vector2 a, Vector2 b)
    {
        return new CubicBezier
        {
            P0 = a,
            P1 = a + (b - a) / 3f,
            P2 = a + (b - a) * (2f / 3f),
            P3 = b
        };
    }

    public bool IsNearlyStraight(float tol)
    {
        float d1 = BezierFitter.DistanceToSegment(P1, P0, P3);
        float d2 = BezierFitter.DistanceToSegment(P2, P0, P3);
        return d1 <= tol && d2 <= tol;
    }
}

public class FittedContour
{
    public bool IsHole;
    public List<Vector2> OriginalPoints = new List<Vector2>();
    public List<CubicBezier> Segments = new List<CubicBezier>();
    public List<int> InitialCornerIndices = new List<int>();
    public float MaxErrorPx;
    public float MeanErrorPx;
    public float TolerancePx;

    // Kapalý zincirde her segment bir sonrakiyle uç noktasýný paylaþýr: P3(i) = P0(i+1)
    public int UniqueControlPointCount => Segments.Count * 3;
    public int SegmentEndpointCount => Segments.Count * 4;

    public List<Vector2> SampleClosed(int samplesPerSegment = 12)
    {
        List<Vector2> pts = new List<Vector2>(Segments.Count * samplesPerSegment);
        for (int s = 0; s < Segments.Count; s++)
        {
            CubicBezier b = Segments[s];
            int steps = b.IsNearlyStraight(0.05f) ? 1 : Mathf.Max(2, samplesPerSegment);
            for (int i = 0; i < steps; i++)
            {
                float t = (float)i / steps;
                pts.Add(b.Evaluate(t));
            }
        }
        return pts;
    }
}

public class FittedShape
{
    public List<FittedContour> OuterCurves = new List<FittedContour>();
    public List<FittedContour> HoleCurves = new List<FittedContour>();
    public float GlobalTolerancePx;

    public int TotalSegments
    {
        get
        {
            int total = 0;
            foreach (var c in OuterCurves) total += c.Segments.Count;
            foreach (var h in HoleCurves) total += h.Segments.Count;
            return total;
        }
    }

    public int TotalUniqueControlPoints
    {
        get
        {
            int total = 0;
            foreach (var c in OuterCurves) total += c.UniqueControlPointCount;
            foreach (var h in HoleCurves) total += h.UniqueControlPointCount;
            return total;
        }
    }

    public int TotalOriginalPoints
    {
        get
        {
            int total = 0;
            foreach (var c in OuterCurves) total += c.OriginalPoints.Count;
            foreach (var h in HoleCurves) total += h.OriginalPoints.Count;
            return total;
        }
    }
}

public static class BezierFitter
{
    public static FittedShape FitShape(
        ShapeContours contours,
        int imageWidth,
        int imageHeight,
        float toleranceMultiplier = 1f,
        float cornerAngleDeg = 55f)
    {
        int maxDim = Mathf.Max(imageWidth, imageHeight);
        float globalTol = Mathf.Clamp(maxDim * 0.014f, 1.0f, 4.5f) * toleranceMultiplier;

        FittedShape shape = new FittedShape { GlobalTolerancePx = globalTol };

        foreach (var outer in contours.OuterContours)
            shape.OuterCurves.Add(FitClosedContour(outer, isHole: false, globalTol, cornerAngleDeg, toleranceMultiplier));

        foreach (var hole in contours.HoleContours)
            shape.HoleCurves.Add(FitClosedContour(hole, isHole: true, globalTol, cornerAngleDeg, toleranceMultiplier));

        return shape;
    }

    public static FittedContour FitClosedContour(
        List<Vector2Int> pixelPoints,
        bool isHole,
        float globalTol,
        float cornerAngleDeg = 55f,
        float toleranceMultiplier = 1f)
    {
        int n = pixelPoints.Count;
        List<Vector2> pts = new List<Vector2>(n);
        Vector2 minB = new Vector2(float.MaxValue, float.MaxValue);
        Vector2 maxB = new Vector2(float.MinValue, float.MinValue);

        for (int i = 0; i < n; i++)
        {
            Vector2 p = new Vector2(pixelPoints[i].x, pixelPoints[i].y);
            pts.Add(p);
            if (p.x < minB.x) minB.x = p.x;
            if (p.y < minB.y) minB.y = p.y;
            if (p.x > maxB.x) maxB.x = p.x;
            if (p.y > maxB.y) maxB.y = p.y;
        }

        float diag = Vector2.Distance(minB, maxB);
        // Küçük deliklerde detay kaybetmemek için sýnýrý kendi çapýna göre de ölçekle
        float tol = Mathf.Clamp(Mathf.Min(globalTol, diag * 0.025f * toleranceMultiplier), 0.85f * toleranceMultiplier, 4.5f * toleranceMultiplier);
        tol = Mathf.Max(0.4f, tol);

        FittedContour result = new FittedContour
        {
            IsHole = isHole,
            OriginalPoints = pts,
            TolerancePx = tol
        };

        if (n < 4)
        {
            for (int i = 0; i < n; i++)
                result.Segments.Add(CubicBezier.MakeLine(pts[i], pts[(i + 1) % n]));
            return result;
        }

        // 1) RDP ile gürültüsüz köþe indekslerini bul
        float rdpEps = Mathf.Clamp(diag * 0.008f, 1.0f, 3.0f);
        List<int> corners = FindCornerIndices(pts, rdpEps, cornerAngleDeg);
        result.InitialCornerIndices = new List<int>(corners);

        // 2) Her köþe çifti arasýndaki açýk alt-eðriye kübik Bézier uydur
        float tanStep = Mathf.Clamp(diag * 0.025f, 2.5f, 10f);
        for (int c = 0; c < corners.Count; c++)
        {
            int startIdx = corners[c];
            int endIdx = corners[(c + 1) % corners.Count];

            List<Vector2> sub = ExtractSubPolyline(pts, startIdx, endIdx);
            if (sub.Count < 2) continue;

            if (sub.Count == 2)
            {
                result.Segments.Add(CubicBezier.MakeLine(sub[0], sub[1]));
                continue;
            }

            Vector2 t1 = ComputeLeftTangent(sub, 0, tanStep);
            Vector2 t2 = ComputeRightTangent(sub, sub.Count - 1, tanStep);
            FitCubic(sub, 0, sub.Count - 1, t1, t2, tol, cornerAngleDeg - 10f, tanStep, 0, result.Segments);
        }

        // 3) Gereksiz ardýþýk düz segmentleri birleþtir (minimum kontrol noktasý için)
        MergeCollinearSegments(result.Segments, tol * 0.85f);

        // 4) Hata metriklerini hesapla
        EvaluateFitErrors(result);
        return result;
    }

    private static List<int> FindCornerIndices(List<Vector2> pts, float rdpEps, float cornerAngleDeg)
    {
        int n = pts.Count;
        List<int> rdpIndices = RdpClosed(pts, rdpEps);
        List<int> corners = new List<int>();

        int m = rdpIndices.Count;
        if (m >= 3)
        {
            int minSpacing = Mathf.Max(2, n / 85);
            for (int i = 0; i < m; i++)
            {
                int prevIdx = rdpIndices[(i - 1 + m) % m];
                int curIdx = rdpIndices[i];
                int nextIdx = rdpIndices[(i + 1) % m];

                Vector2 vPrev = pts[curIdx] - pts[prevIdx];
                Vector2 vNext = pts[nextIdx] - pts[curIdx];
                if (vPrev.sqrMagnitude < 1e-4f || vNext.sqrMagnitude < 1e-4f) continue;

                float dot = Mathf.Clamp(Vector2.Dot(vPrev.normalized, vNext.normalized), -1f, 1f);
                float angleDeg = Mathf.Acos(dot) * Mathf.Rad2Deg;

                if (angleDeg >= cornerAngleDeg)
                {
                    if (corners.Count == 0 || CircularDistance(curIdx, corners[corners.Count - 1], n) >= minSpacing)
                    {
                        corners.Add(curIdx);
                    }
                    else
                    {
                        // Yakýn iki köþeden daha keskin olanýný tut
                        int lastC = corners[corners.Count - 1];
                        float prevAngle = EstimateTurningAngle(pts, lastC, rdpIndices);
                        if (angleDeg > prevAngle)
                            corners[corners.Count - 1] = curIdx;
                    }
                }
            }
        }

        corners.Sort();

        // Hiç köþe yoksa (ör. daire) veya tek köþe varsa kapalý döngüyü iki karþýt noktadan böl
        if (corners.Count == 0)
        {
            int idxA = 0;
            for (int i = 1; i < n; i++)
                if (pts[i].x < pts[idxA].x) idxA = i;

            int idxB = FindFarthestIndex(pts, idxA);
            corners.Add(idxA);
            corners.Add(idxB);
            corners.Sort();
        }
        else if (corners.Count == 1)
        {
            int idxB = FindFarthestIndex(pts, corners[0]);
            if (idxB != corners[0])
            {
                corners.Add(idxB);
                corners.Sort();
            }
        }

        return corners;
    }

    private static float EstimateTurningAngle(List<Vector2> pts, int targetIdx, List<int> rdpIndices)
    {
        int m = rdpIndices.Count;
        int pos = rdpIndices.IndexOf(targetIdx);
        if (pos < 0 || m < 3) return 0f;
        Vector2 vPrev = pts[rdpIndices[pos]] - pts[rdpIndices[(pos - 1 + m) % m]];
        Vector2 vNext = pts[rdpIndices[(pos + 1) % m]] - pts[rdpIndices[pos]];
        if (vPrev.sqrMagnitude < 1e-4f || vNext.sqrMagnitude < 1e-4f) return 0f;
        return Mathf.Acos(Mathf.Clamp(Vector2.Dot(vPrev.normalized, vNext.normalized), -1f, 1f)) * Mathf.Rad2Deg;
    }

    private static int CircularDistance(int a, int b, int n)
    {
        int d = Mathf.Abs(a - b);
        return Mathf.Min(d, n - d);
    }

    private static int FindFarthestIndex(List<Vector2> pts, int fromIdx)
    {
        int best = fromIdx;
        float bestSq = -1f;
        Vector2 p0 = pts[fromIdx];
        for (int i = 0; i < pts.Count; i++)
        {
            float sq = (pts[i] - p0).sqrMagnitude;
            if (sq > bestSq) { bestSq = sq; best = i; }
        }
        return best;
    }

    public static List<int> RdpClosed(List<Vector2> pts, float eps)
    {
        int n = pts.Count;
        if (n <= 3)
        {
            List<int> all = new List<int>();
            for (int i = 0; i < n; i++) all.Add(i);
            return all;
        }

        int split = FindFarthestIndex(pts, 0);
        bool[] keep = new bool[n];
        keep[0] = true;
        keep[split] = true;

        // Ýteratif RDP (StackOverflow riski yok)
        Stack<Vector2Int> stack = new Stack<Vector2Int>();
        stack.Push(new Vector2Int(0, split));
        // Ýkinci yarý için index n-1 yerine baþlangýç olan 0'a baðlan
        List<int> secondHalf = new List<int>();
        for (int i = split; i < n; i++) secondHalf.Add(i);
        secondHalf.Add(0);

        while (stack.Count > 0)
        {
            Vector2Int range = stack.Pop();
            int start = range.x, end = range.y;
            if (end - start <= 1) continue;

            float maxDist = -1f;
            int idx = start;
            for (int i = start + 1; i < end; i++)
            {
                float d = DistanceToSegment(pts[i], pts[start], pts[end]);
                if (d > maxDist) { maxDist = d; idx = i; }
            }

            if (maxDist > eps)
            {
                keep[idx] = true;
                stack.Push(new Vector2Int(start, idx));
                stack.Push(new Vector2Int(idx, end));
            }
        }

        stack.Push(new Vector2Int(0, secondHalf.Count - 1));
        while (stack.Count > 0)
        {
            Vector2Int range = stack.Pop();
            int s = range.x, e = range.y;
            if (e - s <= 1) continue;

            float maxDist = -1f;
            int idx = s;
            for (int i = s + 1; i < e; i++)
            {
                float d = DistanceToSegment(pts[secondHalf[i]], pts[secondHalf[s]], pts[secondHalf[e]]);
                if (d > maxDist) { maxDist = d; idx = i; }
            }

            if (maxDist > eps)
            {
                keep[secondHalf[idx]] = true;
                stack.Push(new Vector2Int(s, idx));
                stack.Push(new Vector2Int(idx, e));
            }
        }

        List<int> result = new List<int>();
        for (int i = 0; i < n; i++)
            if (keep[i]) result.Add(i);
        return result;
    }

    private static List<Vector2> ExtractSubPolyline(List<Vector2> pts, int startIdx, int endIdx)
    {
        List<Vector2> sub = new List<Vector2>();
        int n = pts.Count;
        int idx = startIdx;
        sub.Add(pts[idx]);
        for (int step = 0; step < n; step++)
        {
            idx = (idx + 1) % n;
            sub.Add(pts[idx]);
            if (idx == endIdx) break;
        }
        return sub;
    }

    private static Vector2 ComputeLeftTangent(List<Vector2> d, int index, float tanStep)
    {
        float acc = 0f;
        int target = index;
        int limit = Mathf.Min(d.Count - 1, index + Mathf.Max(1, (d.Count - 1) / 3));
        for (int i = index + 1; i <= limit; i++)
        {
            acc += Vector2.Distance(d[i], d[i - 1]);
            target = i;
            if (acc >= tanStep) break;
        }
        Vector2 v = d[target] - d[index];
        return v.sqrMagnitude > 1e-8f ? v.normalized : Vector2.right;
    }

    private static Vector2 ComputeRightTangent(List<Vector2> d, int index, float tanStep)
    {
        float acc = 0f;
        int target = index;
        int limit = Mathf.Max(0, index - Mathf.Max(1, index / 3));
        for (int i = index - 1; i >= limit; i--)
        {
            acc += Vector2.Distance(d[i], d[i + 1]);
            target = i;
            if (acc >= tanStep) break;
        }
        Vector2 v = d[target] - d[index];
        return v.sqrMagnitude > 1e-8f ? v.normalized : Vector2.left;
    }

    private static Vector2 ComputeCenterTangent(List<Vector2> d, int center, int first, int last, float tanStep)
    {
        int li = center;
        float acc = 0f;
        while (li > first && acc < tanStep * 0.7f)
        {
            acc += Vector2.Distance(d[li], d[li - 1]);
            li--;
        }

        int ri = center;
        acc = 0f;
        while (ri < last && acc < tanStep * 0.7f)
        {
            acc += Vector2.Distance(d[ri], d[ri + 1]);
            ri++;
        }

        Vector2 v = d[li] - d[ri];
        if (v.sqrMagnitude < 1e-8f)
            return ComputeRightTangent(d, center, tanStep);
        return v.normalized;
    }

    private static void FitCubic(
        List<Vector2> d,
        int first,
        int last,
        Vector2 tHat1,
        Vector2 tHat2,
        float errorTol,
        float splitCornerDeg,
        float tanStep,
        int depth,
        List<CubicBezier> outSegments)
    {
        int nPts = last - first + 1;
        if (nPts <= 2)
        {
            outSegments.Add(CubicBezier.MakeLine(d[first], d[last]));
            return;
        }

        // Önce düz çizgi yeterli mi kontrol et (minimum kontrol noktasý ve temiz köþe)
        float lineMaxErr = 0f;
        int lineSplit = first + nPts / 2;
        for (int i = first + 1; i < last; i++)
        {
            float dist = DistanceToSegment(d[i], d[first], d[last]);
            if (dist > lineMaxErr)
            {
                lineMaxErr = dist;
                lineSplit = i;
            }
        }
        if (lineMaxErr <= errorTol)
        {
            outSegments.Add(CubicBezier.MakeLine(d[first], d[last]));
            return;
        }

        if (depth >= 10)
        {
            outSegments.Add(GenerateBezier(d, first, last, ChordLengthParameterize(d, first, last), tHat1, tHat2));
            return;
        }

        float[] u = ChordLengthParameterize(d, first, last);
        CubicBezier bezCurve = GenerateBezier(d, first, last, u, tHat1, tHat2);
        float maxError = ComputeMaxError(d, first, last, bezCurve, u, out int splitPoint);

        if (maxError <= errorTol)
        {
            outSegments.Add(bezCurve);
            return;
        }

        // Hata fazla büyük deðilse Newton-Raphson ile parametreleri iyileþtir
        if (maxError < errorTol * 4f)
        {
            for (int iter = 0; iter < 4; iter++)
            {
                float[] uPrime = Reparameterize(d, first, last, u, bezCurve);
                CubicBezier candidate = GenerateBezier(d, first, last, uPrime, tHat1, tHat2);
                float candErr = ComputeMaxError(d, first, last, candidate, uPrime, out int candSplit);
                if (candErr <= errorTol)
                {
                    outSegments.Add(candidate);
                    return;
                }
                if (candErr < maxError)
                {
                    maxError = candErr;
                    splitPoint = candSplit;
                    u = uPrime;
                    bezCurve = candidate;
                }
                else
                {
                    break;
                }
            }
        }

        // Güvenli bölme indeksi
        if (splitPoint <= first || splitPoint >= last)
            splitPoint = lineSplit;
        if (splitPoint <= first || splitPoint >= last)
        {
            outSegments.Add(bezCurve);
            return;
        }

        // Bölme noktasýnda keskin bir dönüþ varsa sol/sað teðetleri baðýmsýz hesapla
        Vector2 vL = ComputeLeftTangent(d, splitPoint, tanStep);   // ileri bakar
        Vector2 vR = ComputeRightTangent(d, splitPoint, tanStep);  // geri bakar
        float angleBetween = Mathf.Acos(Mathf.Clamp(Vector2.Dot(-vR, vL), -1f, 1f)) * Mathf.Rad2Deg;

        Vector2 tLeftEnd;
        Vector2 tRightStart;
        if (angleBetween >= splitCornerDeg)
        {
            tLeftEnd = vR;
            tRightStart = vL;
        }
        else
        {
            Vector2 tCenter = ComputeCenterTangent(d, splitPoint, first, last, tanStep);
            tLeftEnd = tCenter;
            tRightStart = -tCenter;
        }

        FitCubic(d, first, splitPoint, tHat1, tLeftEnd, errorTol, splitCornerDeg, tanStep, depth + 1, outSegments);
        FitCubic(d, splitPoint, last, tRightStart, tHat2, errorTol, splitCornerDeg, tanStep, depth + 1, outSegments);
    }

    private static float[] ChordLengthParameterize(List<Vector2> d, int first, int last)
    {
        int len = last - first + 1;
        float[] u = new float[len];
        u[0] = 0f;
        for (int i = 1; i < len; i++)
            u[i] = u[i - 1] + Vector2.Distance(d[first + i], d[first + i - 1]);

        float total = u[len - 1];
        if (total > 1e-6f)
            for (int i = 1; i < len; i++) u[i] /= total;
        else
            for (int i = 1; i < len; i++) u[i] = (float)i / (len - 1);

        u[len - 1] = 1f;
        return u;
    }

    private static CubicBezier GenerateBezier(
        List<Vector2> d, int first, int last, float[] uPrime, Vector2 tHat1, Vector2 tHat2)
    {
        int nPts = last - first + 1;
        double c00 = 0, c01 = 0, c11 = 0;
        double x0 = 0, x1 = 0;

        Vector2 p0 = d[first];
        Vector2 p3 = d[last];

        for (int i = 0; i < nPts; i++)
        {
            float t = uPrime[i];
            float u = 1f - t;
            float b0 = u * u * u;
            float b1 = 3f * t * u * u;
            float b2 = 3f * t * t * u;
            float b3 = t * t * t;

            Vector2 a1 = tHat1 * b1;
            Vector2 a2 = tHat2 * b2;

            c00 += Vector2.Dot(a1, a1);
            c01 += Vector2.Dot(a1, a2);
            c11 += Vector2.Dot(a2, a2);

            Vector2 tmp = d[first + i] - (p0 * (b0 + b1) + p3 * (b2 + b3));
            x0 += Vector2.Dot(a1, tmp);
            x1 += Vector2.Dot(a2, tmp);
        }

        double detC0C1 = c00 * c11 - c01 * c01;
        double detC0X = c00 * x1 - c01 * x0;
        double detXC1 = x0 * c11 - x1 * c01;

        float segLen = Vector2.Distance(p0, p3);
        float alphaL = 0f, alphaR = 0f;
        if (Math.Abs(detC0C1) > 1e-10)
        {
            alphaL = (float)(detXC1 / detC0C1);
            alphaR = (float)(detC0X / detC0C1);
        }

        // Wu/Barsky güvenlik kontrolü (ters veya aþýrý uzayan kollarý önler)
        float eps = 1e-6f * segLen;
        if (alphaL < eps || alphaR < eps || float.IsNaN(alphaL) || float.IsNaN(alphaR) ||
            alphaL > segLen * 2.5f || alphaR > segLen * 2.5f)
        {
            float fallback = segLen / 3f;
            alphaL = fallback;
            alphaR = fallback;
        }

        return new CubicBezier
        {
            P0 = p0,
            P1 = p0 + tHat1 * alphaL,
            P2 = p3 + tHat2 * alphaR,
            P3 = p3
        };
    }

    private static float[] Reparameterize(List<Vector2> d, int first, int last, float[] u, CubicBezier bez)
    {
        int len = last - first + 1;
        float[] uPrime = new float[len];
        uPrime[0] = 0f;
        uPrime[len - 1] = 1f;

        for (int i = 1; i < len - 1; i++)
        {
            float t = u[i];
            Vector2 p = d[first + i];
            Vector2 q = bez.Evaluate(t);
            Vector2 q1 = bez.Derivative(t);
            Vector2 q2 = bez.SecondDerivative(t);

            Vector2 diff = q - p;
            float num = Vector2.Dot(diff, q1);
            float den = Vector2.Dot(q1, q1) + Vector2.Dot(diff, q2);

            float nextT = Mathf.Abs(den) > 1e-8f ? (t - num / den) : t;
            uPrime[i] = Mathf.Clamp01(nextT);
        }
        return uPrime;
    }

    private static float ComputeMaxError(
        List<Vector2> d, int first, int last, CubicBezier bez, float[] u, out int splitPoint)
    {
        float maxDist = 0f;
        splitPoint = (first + last) / 2;

        for (int i = first + 1; i < last; i++)
        {
            Vector2 p = bez.Evaluate(u[i - first]);
            float dist = Vector2.Distance(p, d[i]);
            if (dist > maxDist)
            {
                maxDist = dist;
                splitPoint = i;
            }
        }
        return maxDist;
    }

    private static void MergeCollinearSegments(List<CubicBezier> segments, float mergeTol)
    {
        bool merged = true;
        while (merged && segments.Count > 3)
        {
            merged = false;
            for (int i = 0; i < segments.Count; i++)
            {
                int j = (i + 1) % segments.Count;
                if (i == j) break;

                CubicBezier a = segments[i];
                CubicBezier b = segments[j];

                float dJoin = DistanceToSegment(a.P3, a.P0, b.P3);
                float dA1 = DistanceToSegment(a.P1, a.P0, b.P3);
                float dA2 = DistanceToSegment(a.P2, a.P0, b.P3);
                float dB1 = DistanceToSegment(b.P1, a.P0, b.P3);
                float dB2 = DistanceToSegment(b.P2, a.P0, b.P3);

                if (dJoin <= mergeTol && dA1 <= mergeTol && dA2 <= mergeTol && dB1 <= mergeTol && dB2 <= mergeTol)
                {
                    segments[i] = CubicBezier.MakeLine(a.P0, b.P3);
                    segments.RemoveAt(j);
                    merged = true;
                    break;
                }
            }
        }
    }

    private static void EvaluateFitErrors(FittedContour contour)
    {
        List<Vector2> samples = contour.SampleClosed(16);
        if (samples.Count == 0 || contour.OriginalPoints.Count == 0) return;

        float maxErr = 0f;
        float sumErr = 0f;
        for (int i = 0; i < contour.OriginalPoints.Count; i++)
        {
            Vector2 p = contour.OriginalPoints[i];
            float best = float.MaxValue;
            for (int j = 0; j < samples.Count; j++)
            {
                float d = DistanceToSegment(p, samples[j], samples[(j + 1) % samples.Count]);
                if (d < best) best = d;
            }
            if (best > maxErr) maxErr = best;
            sumErr += best;
        }
        contour.MaxErrorPx = maxErr;
        contour.MeanErrorPx = sumErr / contour.OriginalPoints.Count;
    }

    public static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float sqLen = ab.sqrMagnitude;
        if (sqLen < 1e-8f) return Vector2.Distance(p, a);
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / sqLen);
        return Vector2.Distance(p, a + ab * t);
    }
}