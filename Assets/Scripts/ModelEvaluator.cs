using System;
using System.Collections.Generic;
using UnityEngine;

public class EvaluationResult
{
    public bool[,] ProjectedMask;
    public int IntersectionCount;
    public int UnionCount;
    public int ReferencePixels;
    public int ProjectedPixels;
    public float IoU;

    // Rapor ve PNG kaydý için görseller
    public Texture2D InputImage;
    public Texture2D ContoursImage;
    public Texture2D BezierImage;
    public Texture2D WireframeImage;
    public Texture2D ShadedFrontImage;
    public Texture2D ShadedSideImage;
    public Texture2D ShadedIsoImage;
    public Texture2D ProjectionImage;
    public Texture2D OverlapImage;

    public void DisposeTextures()
    {
        DestroyTex(ref InputImage);
        DestroyTex(ref ContoursImage);
        DestroyTex(ref BezierImage);
        DestroyTex(ref WireframeImage);
        DestroyTex(ref ShadedFrontImage);
        DestroyTex(ref ShadedSideImage);
        DestroyTex(ref ShadedIsoImage);
        DestroyTex(ref ProjectionImage);
        DestroyTex(ref OverlapImage);
    }

    private static void DestroyTex(ref Texture2D tex)
    {
        if (tex != null)
        {
            UnityEngine.Object.DestroyImmediate(tex);
            tex = null;
        }
    }
}

public static class ModelEvaluator
{
    private const int TempLayer = 31;

    public static EvaluationResult EvaluateAndRender(
        BinaryImageData img,
        ShapeContours contours,
        FittedShape fitted,
        GeneratedModelData model,
        Shader phongShader,
        Shader unlitColorShader,
        int viewWidth = 640,
        int viewHeight = 480)
    {
        if (phongShader == null) phongShader = Shader.Find("Custom/PhongShader") ?? Shader.Find("Standard");
        if (unlitColorShader == null) unlitColorShader = Shader.Find("Unlit/Color");

        EvaluationResult res = new EvaluationResult();

        // 1) Ortografik ikili izdüþüm (referansla birebir ayný çözünürlük)
        res.ProjectedMask = RenderOrthographicProjection(model, unlitColorShader);

        // 2) IoU hesabý ve renkli örtüþme görseli (yeþil / kýrmýzý / beyaz)
        int w = img.Width;
        int h = img.Height;
        int inter = 0, union = 0, refPx = 0, projPx = 0;

        Color32[] overlapPx = new Color32[w * h];
        Color32 colMatch = new Color32(46, 160, 75, 255);  // Örtüþen (Yeþil)
        Color32 colDiff = new Color32(220, 48, 48, 255);   // Yalnýzca tek maskede (Kýrmýzý)
        Color32 colBg = new Color32(255, 255, 255, 255);   // Ortak arka plan (Beyaz)

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                bool a = img.Foreground[x, y];
                bool b = res.ProjectedMask[x, y];
                if (a) refPx++;
                if (b) projPx++;
                if (a && b)
                {
                    inter++;
                    union++;
                    overlapPx[y * w + x] = colMatch;
                }
                else if (a || b)
                {
                    union++;
                    overlapPx[y * w + x] = colDiff;
                }
                else
                {
                    overlapPx[y * w + x] = colBg;
                }
            }
        }

        res.IntersectionCount = inter;
        res.UnionCount = union;
        res.ReferencePixels = refPx;
        res.ProjectedPixels = projPx;
        res.IoU = union > 0 ? (float)inter / union : 0f;

        // 3) 2D görseller (raporda keskin görünmeleri için küçük görselleri nearest-neighbor büyüt)
        int scale2D = CalculateIntegerScale(w, h, 420);
        res.InputImage = BuildBinaryTexture(img.Foreground, w, h, scale2D);
        res.ProjectionImage = BuildBinaryTexture(res.ProjectedMask, w, h, scale2D);
        res.OverlapImage = BuildScaledTexture(overlapPx, w, h, scale2D);
        res.ContoursImage = BuildContoursPreview(img, contours, 640);
        res.BezierImage = Step2Tester.RenderFitPreview(img, fitted, 640, showPolygon: true);

        // 4) 3D Tel kafes ve 3 açý Phong ýþýklandýrýlmýþ görüntüler
        Color bgLight = new Color(0.95f, 0.96f, 0.98f, 1f);
        res.WireframeImage = RenderModelView(
            model.WireframeMesh, unlitColorShader, new Color(0.11f, 0.17f, 0.27f, 1f),
            bgLight, yawDeg: 32f, pitchDeg: 22f, viewWidth, viewHeight, useLight: false);

        res.ShadedFrontImage = RenderModelView(
            model.SolidMesh, phongShader, new Color(0.28f, 0.62f, 0.82f, 1f),
            bgLight, yawDeg: 0f, pitchDeg: 0f, viewWidth, viewHeight, useLight: true);

        res.ShadedSideImage = RenderModelView(
            model.SolidMesh, phongShader, new Color(0.28f, 0.62f, 0.82f, 1f),
            bgLight, yawDeg: 90f, pitchDeg: 8f, viewWidth, viewHeight, useLight: true);

        res.ShadedIsoImage = RenderModelView(
            model.SolidMesh, phongShader, new Color(0.28f, 0.62f, 0.82f, 1f),
            bgLight, yawDeg: 32f, pitchDeg: 22f, viewWidth, viewHeight, useLight: true);

        return res;
    }

    private static bool[,] RenderOrthographicProjection(GeneratedModelData model, Shader unlitColorShader)
    {
        int w = model.ImageWidth;
        int h = model.ImageHeight;

        GameObject go = new GameObject("_TempOrthoMesh");
        go.layer = TempLayer;
        go.AddComponent<MeshFilter>().sharedMesh = model.SolidMesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        Material mat = new Material(unlitColorShader);
        mat.color = Color.black;
        mr.sharedMaterial = mat;

        GameObject camGo = new GameObject("_TempOrthoCam");
        Camera cam = camGo.AddComponent<Camera>();
        cam.enabled = false;
        cam.orthographic = true;
        cam.orthographicSize = h * model.WorldScale * 0.5f;
        cam.aspect = (float)w / h;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.white;
        cam.cullingMask = 1 << TempLayer;
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = 20f;
        cam.allowHDR = false;
        cam.allowMSAA = false;
        cam.transform.position = new Vector3(0f, 0f, -5f);
        cam.transform.LookAt(Vector3.zero, Vector3.up);

        RenderTexture rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
        rt.antiAliasing = 1;
        rt.filterMode = FilterMode.Point;

        RenderTexture prevActive = RenderTexture.active;
        Texture2D readTex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        bool[,] mask = new bool[w, h];

        try
        {
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            readTex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            readTex.Apply();

            Color32[] pixels = readTex.GetPixels32();
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    Color32 c = pixels[row + x];
                    float lum = 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
                    mask[x, y] = lum < 128f;
                }
            }
        }
        finally
        {
            cam.targetTexture = null;
            RenderTexture.active = prevActive;
            RenderTexture.ReleaseTemporary(rt);
            UnityEngine.Object.DestroyImmediate(readTex);
            UnityEngine.Object.DestroyImmediate(camGo);
            UnityEngine.Object.DestroyImmediate(mat);
            UnityEngine.Object.DestroyImmediate(go);
        }

        return mask;
    }

    private static Texture2D RenderModelView(
        Mesh mesh,
        Shader shader,
        Color baseColor,
        Color backgroundColor,
        float yawDeg,
        float pitchDeg,
        int width,
        int height,
        bool useLight)
    {
        GameObject go = new GameObject("_TempViewMesh");
        go.layer = TempLayer;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        Material mat = new Material(shader);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
        if (mat.HasProperty("_Ka")) mat.SetFloat("_Ka", 0.34f);
        if (mat.HasProperty("_Kd")) mat.SetFloat("_Kd", 0.85f);
        if (mat.HasProperty("_Ks")) mat.SetFloat("_Ks", 0.62f);
        if (mat.HasProperty("_Shininess")) mat.SetFloat("_Shininess", 30f);
        if (mat.HasProperty("_FillStrength")) mat.SetFloat("_FillStrength", 0.20f);
        mr.sharedMaterial = mat;

        Bounds b = mesh.bounds;
        Vector3 center = b.center;
        float radius = Mathf.Max(0.25f, b.extents.magnitude);
        float fov = 36f;
        float dist = (radius / Mathf.Sin(fov * 0.5f * Mathf.Deg2Rad)) * 1.18f;

        GameObject camGo = new GameObject("_TempViewCam");
        Camera cam = camGo.AddComponent<Camera>();
        cam.enabled = false;
        cam.orthographic = false;
        cam.fieldOfView = fov;
        cam.aspect = (float)width / height;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = backgroundColor;
        cam.cullingMask = 1 << TempLayer;
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = dist * 4f + 5f;
        cam.allowHDR = false;

        Quaternion camRot = Quaternion.Euler(pitchDeg, yawDeg, 0f);
        cam.transform.position = center + camRot * new Vector3(0f, 0f, -dist);
        cam.transform.LookAt(center, Vector3.up);

        // Diðer sahne ýþýklarýný geçici olarak kapat ve kameraya göre konumlanmýþ temiz ýþýk kullan
        List<Light> disabledLights = new List<Light>();
        GameObject lightGo = null;
        if (useLight)
        {
            foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (l.enabled)
                {
                    l.enabled = false;
                    disabledLights.Add(l);
                }
            }
            lightGo = new GameObject("_TempDirLight");
            Light tempLight = lightGo.AddComponent<Light>();
            tempLight.type = LightType.Directional;
            tempLight.color = Color.white;
            tempLight.intensity = 1.15f;
            tempLight.cullingMask = 1 << TempLayer;
            // Iþýðý kameraya göre hafif sað-üst çaprazdan ver ki Phong parlamasý her açýdan görünsün
            lightGo.transform.rotation = cam.transform.rotation * Quaternion.Euler(26f, -28f, 0f);
        }

        RenderTexture rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
        rt.antiAliasing = 4;
        RenderTexture prevActive = RenderTexture.active;
        Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);

        try
        {
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
        }
        finally
        {
            cam.targetTexture = null;
            RenderTexture.active = prevActive;
            RenderTexture.ReleaseTemporary(rt);

            if (lightGo != null) UnityEngine.Object.DestroyImmediate(lightGo);
            foreach (var l in disabledLights)
                if (l != null) l.enabled = true;

            UnityEngine.Object.DestroyImmediate(camGo);
            UnityEngine.Object.DestroyImmediate(mat);
            UnityEngine.Object.DestroyImmediate(go);
        }

        return tex;
    }

    private static Texture2D BuildContoursPreview(BinaryImageData img, ShapeContours contours, int targetWidth)
    {
        float marginFrac = 0.08f;
        float scale = targetWidth / (img.Width * (1f + 2f * marginFrac));
        int cw = targetWidth;
        int ch = Mathf.Max(200, Mathf.RoundToInt(img.Height * (1f + 2f * marginFrac) * scale));
        float ox = img.Width * marginFrac * scale;
        float oy = img.Height * marginFrac * scale;

        Color32[] cols = new Color32[cw * ch];
        Color32 white = new Color32(255, 255, 255, 255);
        Color32 sil = new Color32(215, 215, 215, 255);
        for (int i = 0; i < cols.Length; i++) cols[i] = white;

        for (int py = 0; py < ch; py++)
        {
            int iy = Mathf.FloorToInt((py - oy) / scale);
            if (iy < 0 || iy >= img.Height) continue;
            for (int px = 0; px < cw; px++)
            {
                int ix = Mathf.FloorToInt((px - ox) / scale);
                if (ix < 0 || ix >= img.Width) continue;
                if (img.Foreground[ix, iy]) cols[py * cw + px] = sil;
            }
        }

        int dotR = Mathf.Clamp(Mathf.RoundToInt(scale * 0.55f), 2, 4);
        Color32 outerCol = new Color32(220, 35, 35, 255);
        Color32 holeCol = new Color32(0, 155, 235, 255);

        foreach (var c in contours.OuterContours)
            foreach (var p in c)
                DrawDot(cols, cw, ch, Mathf.RoundToInt(ox + (p.x + 0.5f) * scale), Mathf.RoundToInt(oy + (p.y + 0.5f) * scale), dotR, outerCol);

        foreach (var h in contours.HoleContours)
            foreach (var p in h)
                DrawDot(cols, cw, ch, Mathf.RoundToInt(ox + (p.x + 0.5f) * scale), Mathf.RoundToInt(oy + (p.y + 0.5f) * scale), dotR, holeCol);

        Texture2D tex = new Texture2D(cw, ch, TextureFormat.RGBA32, false);
        tex.SetPixels32(cols);
        tex.Apply();
        return tex;
    }

    private static int CalculateIntegerScale(int w, int h, int minTarget)
    {
        int maxSide = Mathf.Max(w, h);
        if (maxSide >= minTarget) return 1;
        return Mathf.Clamp(Mathf.CeilToInt((float)minTarget / maxSide), 1, 6);
    }

    private static Texture2D BuildBinaryTexture(bool[,] mask, int w, int h, int scale)
    {
        Color32[] px = new Color32[w * h];
        Color32 fg = new Color32(0, 0, 0, 255);
        Color32 bg = new Color32(255, 255, 255, 255);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                px[y * w + x] = mask[x, y] ? fg : bg;
        return BuildScaledTexture(px, w, h, scale);
    }

    private static Texture2D BuildScaledTexture(Color32[] src, int w, int h, int scale)
    {
        int sw = w * scale;
        int sh = h * scale;
        Color32[] dst = scale == 1 ? src : new Color32[sw * sh];

        if (scale > 1)
        {
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Color32 c = src[y * w + x];
                    for (int dy = 0; dy < scale; dy++)
                    {
                        int row = (y * scale + dy) * sw + x * scale;
                        for (int dx = 0; dx < scale; dx++)
                            dst[row + dx] = c;
                    }
                }
            }
        }

        Texture2D tex = new Texture2D(sw, sh, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.SetPixels32(dst);
        tex.Apply();
        return tex;
    }

    private static void DrawDot(Color32[] px, int w, int h, int cx, int cy, int r, Color32 c)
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
}