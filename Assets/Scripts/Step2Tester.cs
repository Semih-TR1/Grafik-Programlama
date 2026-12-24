using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

public class Step2Tester : MonoBehaviour
{
    [Tooltip("Boþ býrakýrsan Assets/TestImages içindeki ilk PNG/BMP dosyasýný açar.")]
    public string fileName = "";
    [Range(0.4f, 3.0f)]
    public float toleranceMultiplier = 1.0f;
    public float cornerAngleDeg = 55f;
    public bool showControlPolygon = true;

    private Texture2D _preview;
    private string _statusText = "";

    private void Start()
    {
        string folder = Path.Combine(Application.dataPath, "TestImages");
        if (!Directory.Exists(folder))
            Directory.CreateDirectory(folder);

        string targetPath = string.IsNullOrWhiteSpace(fileName)
            ? Directory.GetFiles(folder)
                .Where(f => f.EndsWith(".png", System.StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".bmp", System.StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f)
                .FirstOrDefault()
            : Path.Combine(folder, fileName);

        if (string.IsNullOrEmpty(targetPath) || !File.Exists(targetPath))
        {
            Debug.LogError($"Test görseli bulunamadý: {targetPath}");
            return;
        }

        BinaryImageData img = BinaryImageLoader.Load(targetPath);
        ShapeContours contours = ContourExtractor.Extract(img);
        FittedShape fitted = BezierFitter.FitShape(contours, img.Width, img.Height, toleranceMultiplier, cornerAngleDeg);

        float worstMaxErr = 0f;
        foreach (var c in fitted.OuterCurves) worstMaxErr = Mathf.Max(worstMaxErr, c.MaxErrorPx);
        foreach (var h in fitted.HoleCurves) worstMaxErr = Mathf.Max(worstMaxErr, h.MaxErrorPx);

        _statusText =
            $"[{img.FileName}] {img.Width}x{img.Height} | " +
            $"Ham sýnýr: {fitted.TotalOriginalPoints} px -> " +
            $"Segment: {fitted.TotalSegments} | " +
            $"Tekil Kontrol Noktasý (3xS): {fitted.TotalUniqueControlPoints} | " +
            $"Maks Hata: {worstMaxErr:F2} px";

        Debug.Log(_statusText);
        for (int i = 0; i < fitted.OuterCurves.Count; i++)
        {
            var c = fitted.OuterCurves[i];
            Debug.Log($"  Dýþ {i + 1}: {c.OriginalPoints.Count} px -> {c.Segments.Count} seg ({c.UniqueControlPointCount} nokta) | tol={c.TolerancePx:F2}, maxErr={c.MaxErrorPx:F2}, meanErr={c.MeanErrorPx:F2}");
        }
        for (int i = 0; i < fitted.HoleCurves.Count; i++)
        {
            var h = fitted.HoleCurves[i];
            Debug.Log($"  Delik {i + 1}: {h.OriginalPoints.Count} px -> {h.Segments.Count} seg ({h.UniqueControlPointCount} nokta) | tol={h.TolerancePx:F2}, maxErr={h.MaxErrorPx:F2}, meanErr={h.MeanErrorPx:F2}");
        }

        _preview = RenderFitPreview(img, fitted, 900);
    }

    public static Texture2D RenderFitPreview(BinaryImageData img, FittedShape fitted, int targetWidth, bool showPolygon = true)
    {
        float marginFrac = 0.16f;
        float scale = targetWidth / (img.Width * (1f + 2f * marginFrac));
        int cw = targetWidth;
        int ch = Mathf.Max(200, Mathf.RoundToInt(img.Height * (1f + 2f * marginFrac) * scale));
        float ox = img.Width * marginFrac * scale;
        float oy = img.Height * marginFrac * scale;

        Color32[] pixels = new Color32[cw * ch];
        Color32 white = new Color32(255, 255, 255, 255);
        for (int i = 0; i < pixels.Length; i++) pixels[i] = white;

        // Orijinal silüeti açýk gri arka plan olarak çiz
        Color32 silCol = new Color32(228, 228, 228, 255);
        for (int py = 0; py < ch; py++)
        {
            int iy = Mathf.FloorToInt((py - oy) / scale);
            if (iy < 0 || iy >= img.Height) continue;
            for (int px = 0; px < cw; px++)
            {
                int ix = Mathf.FloorToInt((px - ox) / scale);
                if (ix < 0 || ix >= img.Width) continue;
                if (img.Foreground[ix, iy])
                    pixels[py * cw + px] = silCol;
            }
        }

        Vector2 Map(Vector2 p) => new Vector2(ox + (p.x + 0.5f) * scale, oy + (p.y + 0.5f) * scale);

        List<FittedContour> all = new List<FittedContour>();
        all.AddRange(fitted.OuterCurves);
        all.AddRange(fitted.HoleCurves);

        Color32 rawPtCol = new Color32(120, 120, 120, 255);
        Color32 outerCurveCol = new Color32(25, 100, 190, 255);
        Color32 holeCurveCol = new Color32(0, 165, 185, 255);
        Color32 polyCol = new Color32(190, 65, 65, 255);
        Color32 anchorCol = new Color32(180, 25, 25, 255);
        Color32 handleCol = new Color32(235, 95, 75, 255);

        foreach (var curve in all)
        {
            // Ham sýnýr noktalarý
            foreach (var p in curve.OriginalPoints)
            {
                Vector2 m = Map(p);
                DrawCircle(pixels, cw, ch, Mathf.RoundToInt(m.x), Mathf.RoundToInt(m.y), 2, rawPtCol);
            }

            // Kontrol poligonu (kesik kýrmýzý çizgi)
            if (showPolygon)
            {
                foreach (var seg in curve.Segments)
                {
                    DrawLineDashed(pixels, cw, ch, Map(seg.P0), Map(seg.P1), polyCol, 1, 7, 5);
                    DrawLineDashed(pixels, cw, ch, Map(seg.P1), Map(seg.P2), polyCol, 1, 7, 5);
                    DrawLineDashed(pixels, cw, ch, Map(seg.P2), Map(seg.P3), polyCol, 1, 7, 5);
                }
            }

            // Uydurulan kübik Bézier eðrisi
            Color32 cCol = curve.IsHole ? holeCurveCol : outerCurveCol;
            foreach (var seg in curve.Segments)
            {
                int steps = 20;
                Vector2 prev = Map(seg.Evaluate(0f));
                for (int s = 1; s <= steps; s++)
                {
                    Vector2 cur = Map(seg.Evaluate((float)s / steps));
                    DrawLine(pixels, cw, ch, prev, cur, cCol, 2);
                    prev = cur;
                }
            }

            // Kontrol noktalarý
            if (showPolygon)
            {
                foreach (var seg in curve.Segments)
                {
                    Vector2 m0 = Map(seg.P0);
                    Vector2 m1 = Map(seg.P1);
                    Vector2 m2 = Map(seg.P2);
                    DrawCircle(pixels, cw, ch, Mathf.RoundToInt(m1.x), Mathf.RoundToInt(m1.y), 4, handleCol);
                    DrawCircle(pixels, cw, ch, Mathf.RoundToInt(m2.x), Mathf.RoundToInt(m2.y), 4, handleCol);
                    DrawCircle(pixels, cw, ch, Mathf.RoundToInt(m0.x), Mathf.RoundToInt(m0.y), 6, anchorCol);
                }
            }
        }

        Texture2D tex = new Texture2D(cw, ch, TextureFormat.RGBA32, false);
        tex.SetPixels32(pixels);
        tex.Apply();
        return tex;
    }

    private static void DrawCircle(Color32[] px, int w, int h, int cx, int cy, int r, Color32 c)
    {
        int r2 = r * r;
        for (int dy = -r; dy <= r; dy++)
        {
            int y = cy + dy;
            if (y < 0 || y >= h) continue;
            for (int dx = -r; dx <= r; dx++)
            {
                int x = cx + dx;
                if (x < 0 || x >= w) continue;
                if (dx * dx + dy * dy <= r2) px[y * w + x] = c;
            }
        }
    }

    private static void DrawLine(Color32[] px, int w, int h, Vector2 a, Vector2 b, Color32 c, int radius)
    {
        float dist = Vector2.Distance(a, b);
        int steps = Mathf.Max(1, Mathf.CeilToInt(dist));
        for (int i = 0; i <= steps; i++)
        {
            Vector2 p = Vector2.Lerp(a, b, (float)i / steps);
            DrawCircle(px, w, h, Mathf.RoundToInt(p.x), Mathf.RoundToInt(p.y), radius, c);
        }
    }

    private static void DrawLineDashed(Color32[] px, int w, int h, Vector2 a, Vector2 b, Color32 c, int radius, int dash, int gap)
    {
        float dist = Vector2.Distance(a, b);
        int steps = Mathf.Max(1, Mathf.CeilToInt(dist));
        int cycle = dash + gap;
        for (int i = 0; i <= steps; i++)
        {
            if (i % cycle >= dash) continue;
            Vector2 p = Vector2.Lerp(a, b, (float)i / steps);
            DrawCircle(px, w, h, Mathf.RoundToInt(p.x), Mathf.RoundToInt(p.y), radius, c);
        }
    }

    private void OnGUI()
    {
        if (_preview == null) return;
        float pad = 20f;
        GUI.DrawTexture(new Rect(pad, 48f, Screen.width - pad * 2, Screen.height - 68f), _preview, ScaleMode.ScaleToFit);

        GUI.Box(new Rect(pad, 10f, Screen.width - pad * 2, 32f), "");
        GUIStyle style = new GUIStyle(GUI.skin.label) { fontSize = 15, alignment = TextAnchor.MiddleCenter };
        style.normal.textColor = Color.white;
        GUI.Label(new Rect(pad, 10f, Screen.width - pad * 2, 32f), _statusText, style);
    }
}