using System.IO;
using System.Linq;
using UnityEngine;

public class Step1Tester : MonoBehaviour
{
    [Tooltip("Boþ býrakýrsan Assets/TestImages içindeki ilk PNG/BMP dosyasýný açar.")]
    public string fileName = "";
    public int minContourPoints = 12;
    public int minHoleArea = 10;

    private Texture2D _preview;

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
            Debug.LogError($"Test görseli bulunamadý! {folder} içine siyah-beyaz bir .png veya .bmp koy.");
            return;
        }

        BinaryImageData img = BinaryImageLoader.Load(targetPath);
        ShapeContours contours = ContourExtractor.Extract(img, minContourPoints, minHoleArea);

        Debug.Log($"[{img.FileName}] Boyut: {img.Width}x{img.Height} | " +
                  $"Dýþ sýnýr: {contours.OuterContours.Count} | Ýç boþluk: {contours.HoleContours.Count}");

        for (int i = 0; i < contours.OuterContours.Count; i++)
            Debug.Log($"  Dýþ sýnýr {i + 1}: {contours.OuterContours[i].Count} piksel");
        for (int i = 0; i < contours.HoleContours.Count; i++)
            Debug.Log($"  Delik {i + 1}: {contours.HoleContours[i].Count} piksel");

        _preview = BuildPreview(img, contours);
    }

    private Texture2D BuildPreview(BinaryImageData img, ShapeContours contours)
    {
        Texture2D tex = new Texture2D(img.Width, img.Height, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        Color32[] cols = new Color32[img.Width * img.Height];

        for (int y = 0; y < img.Height; y++)
            for (int x = 0; x < img.Width; x++)
                cols[y * img.Width + x] = img.Foreground[x, y]
                    ? new Color32(75, 75, 75, 255)   // Nesne koyu gri (sýnýrlar net görünsün)
                    : new Color32(255, 255, 255, 255); // Arka plan beyaz

        // Dýþ sýnýrlarý kýrmýzý çiz
        foreach (var c in contours.OuterContours)
            foreach (var p in c)
                DrawThick(cols, img.Width, img.Height, p.x, p.y, new Color32(230, 30, 30, 255));

        // Ýç delik sýnýrlarýný mavi/camgöbeði çiz
        foreach (var h in contours.HoleContours)
            foreach (var p in h)
                DrawThick(cols, img.Width, img.Height, p.x, p.y, new Color32(0, 175, 255, 255));

        tex.SetPixels32(cols);
        tex.Apply();
        return tex;
    }

    private void DrawThick(Color32[] cols, int w, int h, int px, int py, Color32 c)
    {
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int x = px + dx, y = py + dy;
                if (x >= 0 && x < w && y >= 0 && y < h)
                    cols[y * w + x] = c;
            }
    }

    private void OnGUI()
    {
        if (_preview == null) return;
        float pad = 20f;
        GUI.DrawTexture(new Rect(pad, pad, Screen.width - pad * 2, Screen.height - pad * 2), _preview, ScaleMode.ScaleToFit);
    }
}