using System;
using System.Collections.Generic;
using UnityEngine;

public enum ModelingMethod
{
    Revolution,            // Döndürme (vazo, piyon, kadeh, kale, vb.)
    Extrusion,             // Derinlik Kazandýrma (diþli, yapboz, kelebek, vb.)
    Sweep,                 // Eðri Boyunca Kesit Taþýma (boynuz, kavisli boru, vb.)
    HybridRevolutionSweep  // Hibrit: Döndürme gövde + Sweep kulp/ibik (fincan, çaydanlýk, vb.)
}

public class ClassificationResult
{
    public ModelingMethod Method;
    public float MirrorSymmetryIoU;
    public float SymmetryAxisX;
    public float BoundingAspectRatio;
    public float MultiSpanRowRatio;
    public float Solidarity;
    public int HoleCount;
    public int OuterCount;
    public int TotalSegments;

    public Vector2 SweepAxisU;
    public float SweepSingleSpanRatio;
    public float SweepSlendernessMax;
    public float SweepSlendernessMean;
    public float SweepBendRatio;

    public float HybridAxisX;
    public bool HybridHandleOnRight;
    public float HybridBodySymScore;

    public float SuggestedExtrusionDepth = 0.28f;

    public string MethodNameTr;
    public string ReasonTr;
    public string AssumptionsTr;
}

public class HybridProfileData
{
    public float AxisX;
    public bool HandleOnRight;
    public float BodySymScore;
    public int MinY;
    public int MaxY;
    public float[] RadiusAtY; // index = y - MinY
    public Vector2 HoleCenter;
    public float HoleMinX, HoleMaxX, HoleMinY, HoleMaxY;
    public List<Vector2> OuterPoly;
    public List<Vector2> HolePoly;
}

public static class ShapeClassifier
{
    public static ClassificationResult Classify(BinaryImageData img, FittedShape fitted)
    {
        int w = img.Width;
        int h = img.Height;

        int minX = w, maxX = -1, minY = h, maxY = -1;
        long fgArea = 0;
        double sumX = 0, sumY = 0;

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (!img.Foreground[x, y]) continue;
                fgArea++;
                sumX += x;
                sumY += y;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        }

        if (fgArea == 0)
        {
            return new ClassificationResult
            {
                Method = ModelingMethod.Extrusion,
                SuggestedExtrusionDepth = 0.28f,
                MethodNameTr = "Derinlik Kazandýrma (Extrusion)",
                ReasonTr = "Görüntüde ön plan pikseli tespit edilemedi.",
                AssumptionsTr = "Varsayýlan derinlik uygulandý."
            };
        }

        float bboxW = maxX - minX + 1f;
        float bboxH = maxY - minY + 1f;
        float aspect = bboxW / Mathf.Max(1f, bboxH);
        float solidarity = fgArea / Mathf.Max(1f, bboxW * bboxH);

        float bboxCenterX = 0.5f * (minX + maxX);
        float centroidX = (float)(sumX / fgArea);
        float centroidY = (float)(sumY / fgArea);

        float symBbox = ComputeMirrorIoU(img, bboxCenterX, minX, maxX, minY, maxY);
        float symCent = ComputeMirrorIoU(img, centroidX, minX, maxX, minY, maxY);
        float bestSym = Mathf.Max(symBbox, symCent);
        float bestAxisX = symBbox >= symCent ? bboxCenterX : centroidX;

        int totalRows = 0;
        int multiSpanRows = 0;
        for (int y = minY; y <= maxY; y++)
        {
            int spans = 0;
            bool inFg = false;
            for (int x = minX; x <= maxX; x++)
            {
                bool v = img.Foreground[x, y];
                if (v && !inFg) spans++;
                inFg = v;
            }
            if (spans > 0) totalRows++;
            if (spans > 1) multiSpanRows++;
        }
        float multiSpanRatio = totalRows > 0 ? (float)multiSpanRows / totalRows : 0f;

        int holeCount = fitted.HoleCurves.Count;
        int outerCount = fitted.OuterCurves.Count;
        int totalSegs = fitted.TotalSegments;

        HybridProfileData hybrid = null;
        bool useHybrid = outerCount == 1 && holeCount == 1 &&
                         TryExtractHybridProfile(img, fitted, out hybrid);

        Vector2 axisU = ComputePrincipalAxis(img, centroidX, centroidY);
        AnalyzeSweepFeatures(
            fitted, axisU,
            out float singleSpanRatio,
            out float slendernessMax,
            out float slendernessMean,
            out float bendRatio);

        bool likelyGearOrRadial = totalSegs >= 28 && multiSpanRatio > 0.25f;

        bool useRevolution =
            !useHybrid &&
            outerCount == 1 &&
            holeCount == 0 &&
            bestSym >= 0.89f &&
            aspect <= 1.25f &&
            multiSpanRatio <= 0.24f &&
            !likelyGearOrRadial;

        bool useSweep =
            !useHybrid &&
            !useRevolution &&
            outerCount == 1 &&
            holeCount == 0 &&
            bestSym < 0.78f &&
            singleSpanRatio >= 0.88f &&
            slendernessMax >= 2.2f &&
            solidarity <= 0.48f &&
            (bendRatio >= 0.03f || slendernessMean >= 4.0f);

        ModelingMethod chosen = useHybrid
            ? ModelingMethod.HybridRevolutionSweep
            : (useRevolution ? ModelingMethod.Revolution : (useSweep ? ModelingMethod.Sweep : ModelingMethod.Extrusion));

        bool slimOrganic = (chosen == ModelingMethod.Extrusion) && holeCount >= 2 && bestSym >= 0.82f && outerCount == 1;
        float depthRatio = slimOrganic ? 0.10f : 0.28f;

        ClassificationResult res = new ClassificationResult
        {
            Method = chosen,
            MirrorSymmetryIoU = bestSym,
            SymmetryAxisX = bestAxisX,
            BoundingAspectRatio = aspect,
            MultiSpanRowRatio = multiSpanRatio,
            Solidarity = solidarity,
            HoleCount = holeCount,
            OuterCount = outerCount,
            TotalSegments = totalSegs,
            SweepAxisU = axisU,
            SweepSingleSpanRatio = singleSpanRatio,
            SweepSlendernessMax = slendernessMax,
            SweepSlendernessMean = slendernessMean,
            SweepBendRatio = bendRatio,
            HybridAxisX = hybrid != null ? hybrid.AxisX : bestAxisX,
            HybridHandleOnRight = hybrid != null && hybrid.HandleOnRight,
            HybridBodySymScore = hybrid != null ? hybrid.BodySymScore : 0f,
            SuggestedExtrusionDepth = depthRatio
        };

        if (chosen == ModelingMethod.HybridRevolutionSweep)
        {
            string sideTr = hybrid.HandleOnRight ? "sað" : "sol";
            res.MethodNameTr = "Hibrit: Döndürme + Eðri Boyunca Taþýma (Rev + Sweep)";
            res.ReasonTr =
                $"Tek dýþ sýnýr ile ana gövde ekseninin {sideTr} tarafýnda yer alan eksen dýþý 1 iç boþluk tespit edildi. " +
                $"Gövde kesitlerinin düþey eksen etrafýndaki simetrisi yüksek ({hybrid.BodySymScore:F2}) olduðundan " +
                $"ana gövde Döndürme (Revolution), ayrýþtýrýlan yan uzantýlar (kulp ve varsa ibik) ise Eðri Boyunca Kesit Taþýma (Sweep) ile hibrit modellendi.";
            res.AssumptionsTr =
                "Bézier sýnýr eðrilerinden ana gövdenin yarýçap profili çýkarýlarak 360° dairesel kesitle döndürülmüþ; " +
                "kulp ve varsa karþý taraftaki uzantýlarýn dairesel kesitli tüpler olarak gövdeye birleþtiði varsayýlmýþtýr.";
        }
        else if (chosen == ModelingMethod.Revolution)
        {
            res.MethodNameTr = "Döndürme (Revolution)";
            res.ReasonTr =
                $"Tek dýþ sýnýr, iç boþluk yok, düþey eksende yüksek ayna simetrisi (IoU={bestSym:F2}), " +
                $"uygun en-boy oraný ({aspect:F2}) ve düþük çoklu parça oraný ({multiSpanRatio:F2}) nedeniyle döndürme yöntemi seçildi.";
            res.AssumptionsTr =
                "Nesnenin düþey simetri ekseni etrafýnda 360° dairesel kesitlere sahip olduðu ve alt/üst kapaklarýn düz kapalý olduðu varsayýldý.";
        }
        else if (chosen == ModelingMethod.Sweep)
        {
            res.MethodNameTr = "Eðri Boyunca Kesit Taþýma (Sweep)";
            res.ReasonTr =
                $"Tek dýþ sýnýr ve iç boþluk olmamasý, düþük ayna simetrisi (IoU={bestSym:F2}), " +
                $"yüksek incelik oraný (uzunluk/maks kalýnlýk={slendernessMax:F2}), düþük kutu doluluðu ({solidarity:F2}), " +
                $"tek parçalý kesit oraný ({singleSpanRatio:F2}) ve eðrisel omurga sapmasý ({bendRatio:F2}) nedeniyle eðri boyunca kesit taþýma yöntemi seçildi.";
            res.AssumptionsTr =
                "Bézier dýþ sýnýrýndan çýkarýlan iki yan profil eðrisi (düz taban kenarý varsa tabandan uca) eþleþtirilerek merkez omurga ve yerel yarýçap profili oluþturuldu; kesitlerin dairesel olduðu varsayýldý.";
        }
        else
        {
            res.MethodNameTr = "Derinlik Kazandýrma (Extrusion)";
            string reasonDetail;
            if (holeCount > 0)
                reasonDetail = $"Nesnede {holeCount} adet iç boþluk bulunmasý (eksen merkezli delik veya simetrik kanat boþluklarý)";
            else if (outerCount > 1)
                reasonDetail = $"Birden fazla ({outerCount}) ayrý dýþ bileþen bulunmasý";
            else if (aspect > 1.25f)
                reasonDetail = $"Nesnenin yatayda geniþ olmasý (en/boy={aspect:F2})";
            else if (bestSym < 0.89f)
                reasonDetail = $"Düþey ayna simetrisinin düþük olmasý (IoU={bestSym:F2}) ve þeklin prizmatik yapýya daha uygun olmasý";
            else
                reasonDetail = $"Yatay taramada yüksek girinti/çoklu parça oraný ({multiSpanRatio:F2})";

            res.ReasonTr =
                $"{reasonDetail} nedeniyle 2D silüeti ve iç boþluklarý birebir koruyan derinlik kazandýrma yöntemi seçildi.";
            int pct = Mathf.RoundToInt(depthRatio * 100f);
            res.AssumptionsTr =
                $"Nesnenin ön-arka eksende sabit kalýnlýða sahip prizmatik bir gövdeden oluþtuðu varsayýldý; " +
                (slimOrganic
                    ? $"yüksek simetrili çok boþluklu ince form nedeniyle kalýnlýk, nesne boyutunun %{pct}'u olarak alýndý."
                    : $"kalýnlýk, nesne boyutunun %{pct}'i olarak alýndý.");
        }

        return res;
    }

    // ============ Bézier eðrilerinden hibrit ana gövde profili çýkarma ============
    public static bool TryExtractHybridProfile(BinaryImageData img, FittedShape fitted, out HybridProfileData result)
    {
        result = null;
        if (fitted.OuterCurves.Count != 1 || fitted.HoleCurves.Count != 1)
            return false;

        List<Vector2> outerPoly = fitted.OuterCurves[0].SampleClosed(16);
        List<Vector2> holePoly = fitted.HoleCurves[0].SampleClosed(16);
        if (outerPoly.Count < 6 || holePoly.Count < 6)
            return false;

        float oMinX = float.MaxValue, oMaxX = float.MinValue, oMinY = float.MaxValue, oMaxY = float.MinValue;
        for (int i = 0; i < outerPoly.Count; i++)
        {
            Vector2 p = outerPoly[i];
            if (p.x < oMinX) oMinX = p.x;
            if (p.x > oMaxX) oMaxX = p.x;
            if (p.y < oMinY) oMinY = p.y;
            if (p.y > oMaxY) oMaxY = p.y;
        }
        float bboxW = Mathf.Max(1f, oMaxX - oMinX);
        float bboxH = Mathf.Max(1f, oMaxY - oMinY);

        float hMinX = float.MaxValue, hMaxX = float.MinValue, hMinY = float.MaxValue, hMaxY = float.MinValue;
        float hSumX = 0f, hSumY = 0f;
        for (int i = 0; i < holePoly.Count; i++)
        {
            Vector2 p = holePoly[i];
            hSumX += p.x;
            hSumY += p.y;
            if (p.x < hMinX) hMinX = p.x;
            if (p.x > hMaxX) hMaxX = p.x;
            if (p.y < hMinY) hMinY = p.y;
            if (p.y > hMaxY) hMaxY = p.y;
        }
        Vector2 holeCenter = new Vector2(hSumX / holePoly.Count, hSumY / holePoly.Count);

        int yStart = Mathf.Clamp(Mathf.FloorToInt(oMinY), 0, img.Height - 1);
        int yEnd = Mathf.Clamp(Mathf.FloorToInt(oMaxY), 0, img.Height - 1);
        int rowCount = yEnd - yStart + 1;
        if (rowCount < 8) return false;

        List<Vector2>[] rowSpans = new List<Vector2>[rowCount];
        float maxRunLen = 0f;
        for (int i = 0; i < rowCount; i++)
        {
            float yf = yStart + i + 0.5f; // Yarým piksel merkez: üst/alt kenar kaçmaz
            List<Vector2> outerInt = GetScanlineIntervals(outerPoly, yf);
            List<Vector2> holeInt = GetScanlineIntervals(holePoly, yf);
            List<Vector2> spans = SubtractIntervals(outerInt, holeInt);
            rowSpans[i] = spans;
            for (int s = 0; s < spans.Count; s++)
            {
                float len = spans[s].y - spans[s].x;
                if (len > maxRunLen) maxRunLen = len;
            }
        }

        if (maxRunLen < bboxW * 0.30f) return false;

        // Kulp ayrýþtýrýlmýþ delik satýrlarýndan baskýn gövde orta noktalarýný topla
        List<float> holeRowMids = new List<float>();
        List<float> allMids = new List<float>();
        for (int i = 0; i < rowCount; i++)
        {
            float yf = yStart + i + 0.5f;
            List<Vector2> spans = rowSpans[i];
            float bestLen = 0f;
            float bestMid = 0f;
            for (int s = 0; s < spans.Count; s++)
            {
                float len = spans[s].y - spans[s].x;
                if (len > bestLen)
                {
                    bestLen = len;
                    bestMid = 0.5f * (spans[s].x + spans[s].y);
                }
            }
            if (bestLen >= maxRunLen * 0.40f)
            {
                allMids.Add(bestMid);
                if (yf >= hMinY && yf <= hMaxY && spans.Count >= 2)
                    holeRowMids.Add(bestMid);
            }
        }

        List<float> seedList = holeRowMids.Count >= 4 ? holeRowMids : allMids;
        if (seedList.Count < 4) return false;
        seedList.Sort();
        float initAxis = seedList[seedList.Count / 2];

        // Sýký ve çözünürlüðe oranlý simetri taramasý (eksene oturan kapak topuzunu ve gövdeyi korur)
        float searchHalf = Mathf.Clamp(bboxW * 0.16f, 4f, bboxW * 0.25f);
        float candStep = Mathf.Max(0.25f, bboxW * 0.004f);
        float symTol = Mathf.Max(1.5f, 0.032f * maxRunLen);

        float bestAxis = initAxis;
        float bestScore = -1f;
        float bestDiffSum = float.MaxValue;

        for (float cand = initAxis - searchHalf; cand <= initAxis + searchHalf; cand += candStep)
        {
            float score = 0f;
            float diffSum = 0f;
            for (int i = 0; i < rowCount; i++)
            {
                if (!FindContainingSpan(rowSpans[i], cand, out Vector2 sp)) continue;
                float dL = cand - sp.x;
                float dR = sp.y - cand;
                if (dL < 1.0f || dR < 1.0f) continue;

                float diff = Mathf.Abs(dL - dR);
                if (diff <= symTol)
                {
                    float q = 1.0f - 0.4f * (diff / symTol);
                    // Küçük yuvarlak tutamak/tepelik gibi dar simetrik kesitleri merkeze kilitle
                    if (Mathf.Min(dL, dR) < maxRunLen * 0.22f)
                        q += 0.65f * (1.0f - diff / symTol);
                    score += q;
                    diffSum += diff;
                }
            }

            if (score > bestScore + 1e-4f || (Mathf.Abs(score - bestScore) <= 1e-4f && diffSum < bestDiffSum))
            {
                bestScore = score;
                bestDiffSum = diffSum;
                bestAxis = cand;
            }
        }

        // Delik eksenin kesinlikle tek tarafýnda mý? (Çark gibi merkez delikleri reddet)
        bool strictlyRight = hMinX > bestAxis - 0.02f * bboxW;
        bool strictlyLeft = hMaxX < bestAxis + 0.02f * bboxW;
        if (!strictlyRight && !strictlyLeft) return false;
        if (Mathf.Abs(holeCenter.x - bestAxis) < 0.20f * bboxW) return false;

        float[] radii = new float[rowCount];
        int validRows = 0;
        int symRows = 0;
        float maxDiameter = 0f;
        float strictTol = Mathf.Max(2.0f, 0.075f * maxRunLen);

        for (int i = 0; i < rowCount; i++)
        {
            if (FindContainingSpan(rowSpans[i], bestAxis, out Vector2 sp))
            {
                float dL = Mathf.Max(0f, bestAxis - sp.x);
                float dR = Mathf.Max(0f, sp.y - bestAxis);
                float r = Mathf.Min(dL, dR);
                radii[i] = r;
                if (r > 0.5f)
                {
                    validRows++;
                    if (r * 2f > maxDiameter) maxDiameter = r * 2f;
                    if (Mathf.Abs(dL - dR) <= strictTol) symRows++;
                }
            }
            else
            {
                radii[i] = 0f;
            }
        }

        if (validRows < 6) return false;
        float symScore = (float)symRows / validRows;
        float bodyHeightRatio = (float)validRows / bboxH;

        if (symScore < 0.42f || bodyHeightRatio < 0.80f || maxDiameter < bboxW * 0.28f)
            return false;

        result = new HybridProfileData
        {
            AxisX = bestAxis,
            HandleOnRight = holeCenter.x > bestAxis,
            BodySymScore = symScore,
            MinY = yStart,
            MaxY = yEnd,
            RadiusAtY = radii,
            HoleCenter = holeCenter,
            HoleMinX = hMinX,
            HoleMaxX = hMaxX,
            HoleMinY = hMinY,
            HoleMaxY = hMaxY,
            OuterPoly = outerPoly,
            HolePoly = holePoly
        };
        return true;
    }

    public static List<Vector2> GetScanlineIntervals(List<Vector2> poly, float y)
    {
        List<float> xs = new List<float>(8);
        int n = poly.Count;
        for (int i = 0; i < n; i++)
        {
            Vector2 a = poly[i];
            Vector2 b = poly[(i + 1) % n];
            if ((a.y <= y && b.y > y) || (b.y <= y && a.y > y))
            {
                float t = (y - a.y) / (b.y - a.y);
                xs.Add(a.x + t * (b.x - a.x));
            }
        }
        xs.Sort();
        List<Vector2> intervals = new List<Vector2>(xs.Count / 2);
        for (int i = 0; i + 1 < xs.Count; i += 2)
            intervals.Add(new Vector2(xs[i], xs[i + 1]));
        return intervals;
    }

    public static List<Vector2> SubtractIntervals(List<Vector2> outer, List<Vector2> hole)
    {
        if (hole.Count == 0) return outer;
        List<Vector2> cur = outer;
        for (int h = 0; h < hole.Count; h++)
        {
            float hx0 = hole[h].x;
            float hx1 = hole[h].y;
            List<Vector2> next = new List<Vector2>(cur.Count + 1);
            for (int i = 0; i < cur.Count; i++)
            {
                float a = cur[i].x;
                float b = cur[i].y;
                if (hx1 <= a || hx0 >= b)
                {
                    next.Add(cur[i]);
                }
                else
                {
                    if (hx0 > a) next.Add(new Vector2(a, hx0));
                    if (hx1 < b) next.Add(new Vector2(hx1, b));
                }
            }
            cur = next;
        }
        return cur;
    }

    private static bool FindContainingSpan(List<Vector2> spans, float x, out Vector2 found)
    {
        for (int i = 0; i < spans.Count; i++)
        {
            if (x >= spans[i].x && x <= spans[i].y)
            {
                found = spans[i];
                return true;
            }
        }
        found = Vector2.zero;
        return false;
    }

    private static Vector2 ComputePrincipalAxis(BinaryImageData img, float cx, float cy)
    {
        double cxx = 0, cyy = 0, cxy = 0;
        int w = img.Width;
        int h = img.Height;
        for (int y = 0; y < h; y++)
        {
            double dy = y - cy;
            for (int x = 0; x < w; x++)
            {
                if (!img.Foreground[x, y]) continue;
                double dx = x - cx;
                cxx += dx * dx;
                cyy += dy * dy;
                cxy += dx * dy;
            }
        }
        double theta = 0.5 * Math.Atan2(2.0 * cxy, cxx - cyy);
        return new Vector2((float)Math.Cos(theta), (float)Math.Sin(theta)).normalized;
    }

    private static void AnalyzeSweepFeatures(
        FittedShape fitted, Vector2 axisU,
        out float singleSpanRatio, out float slendernessMax,
        out float slendernessMean, out float bendRatio)
    {
        singleSpanRatio = 0f;
        slendernessMax = 0f;
        slendernessMean = 0f;
        bendRatio = 0f;

        if (fitted.OuterCurves.Count == 0) return;
        List<Vector2> poly = fitted.OuterCurves[0].SampleClosed(16);
        if (poly.Count < 4) return;

        Vector2 axisV = new Vector2(-axisU.y, axisU.x);
        float sMin = float.MaxValue, sMax = float.MinValue;
        for (int i = 0; i < poly.Count; i++)
        {
            float s = Vector2.Dot(poly[i], axisU);
            if (s < sMin) sMin = s;
            if (s > sMax) sMax = s;
        }
        float len = sMax - sMin;
        if (len < 1e-4f) return;

        const int slices = 40;
        int validSlices = 0;
        int singleSpanSlices = 0;
        float maxWidth = 0f;
        float sumWidth = 0f;
        List<Vector2> centers = new List<Vector2>(slices);
        List<float> hits = new List<float>(8);

        for (int k = 1; k < slices; k++)
        {
            float s = sMin + len * ((float)k / slices);
            hits.Clear();
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[(i + 1) % poly.Count];
                float da = Vector2.Dot(a, axisU) - s;
                float db = Vector2.Dot(b, axisU) - s;
                if ((da <= 0f && db > 0f) || (db <= 0f && da > 0f))
                {
                    float tFrac = da / (da - db);
                    Vector2 ipt = a + (b - a) * tFrac;
                    hits.Add(Vector2.Dot(ipt, axisV));
                }
            }
            if (hits.Count < 2) continue;
            hits.Sort();

            int realSpans = 0;
            float spanMinWidth = Mathf.Max(1.0f, len * 0.01f);
            for (int j = 0; j + 1 < hits.Count; j += 2)
                if (hits[j + 1] - hits[j] > spanMinWidth) realSpans++;

            validSlices++;
            if (realSpans <= 1) singleSpanSlices++;

            float vMin = hits[0];
            float vMax = hits[hits.Count - 1];
            float width = vMax - vMin;
            if (width > maxWidth) maxWidth = width;
            sumWidth += width;
            centers.Add(new Vector2(s, 0.5f * (vMin + vMax)));
        }

        if (validSlices == 0) return;

        singleSpanRatio = (float)singleSpanSlices / validSlices;
        float meanWidth = sumWidth / validSlices;
        slendernessMax = maxWidth > 1e-3f ? len / maxWidth : 0f;
        slendernessMean = meanWidth > 1e-3f ? len / meanWidth : 0f;

        if (centers.Count >= 3)
        {
            Vector2 cStart = centers[0];
            Vector2 cEnd = centers[centers.Count - 1];
            float maxOffset = 0f;
            for (int i = 1; i < centers.Count - 1; i++)
            {
                float d = BezierFitter.DistanceToSegment(centers[i], cStart, cEnd);
                if (d > maxOffset) maxOffset = d;
            }
            bendRatio = maxOffset / len;
        }
    }

    private static float ComputeMirrorIoU(BinaryImageData img, float axisX, int minX, int maxX, int minY, int maxY)
    {
        long inter = 0;
        long union = 0;
        int w = img.Width;
        int pad = 2;
        int xStart = Mathf.Max(0, minX - pad);
        int xEnd = Mathf.Min(w - 1, maxX + pad);

        for (int y = minY; y <= maxY; y++)
        {
            for (int x = xStart; x <= xEnd; x++)
            {
                bool a = img.Foreground[x, y];
                int mx = Mathf.RoundToInt(2f * axisX - x);
                bool b = (mx >= 0 && mx < w) && img.Foreground[mx, y];
                if (a && b) inter++;
                if (a || b) union++;
            }
        }
        return union > 0 ? (float)inter / union : 0f;
    }
}