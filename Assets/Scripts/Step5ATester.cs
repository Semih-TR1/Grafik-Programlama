using System.IO;
using System.Linq;
using UnityEngine;

public class Step5ATester : MonoBehaviour
{
    public string fileName = "Çark.png";
    [Range(0.4f, 2.5f)]
    public float toleranceMultiplier = 1.0f;
    public int revolutionSegments = 48;

    private EvaluationResult _eval;
    private string _hud = "";

    private void Start()
    {
        string folder = Path.Combine(Application.dataPath, "TestImages");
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
        FittedShape fitted = BezierFitter.FitShape(contours, img.Width, img.Height, toleranceMultiplier);
        ClassificationResult cls = ShapeClassifier.Classify(img, fitted);
        GeneratedModelData model = MeshBuilder.Build(img, fitted, cls, revolutionSegments);

        _eval = ModelEvaluator.EvaluateAndRender(
            img, contours, fitted, model,
            Shader.Find("Custom/PhongShader"),
            Shader.Find("Unlit/Color"));

        _hud = $"[{img.FileName}] {cls.MethodNameTr} | IoU = {_eval.IoU:F4} " +
               $"(Kesiþim: {_eval.IntersectionCount}, Birleþim: {_eval.UnionCount}) | " +
               $"Kontrol: {fitted.TotalUniqueControlPoints} | Köþe: {model.VertexCount} | Üçgen: {model.TriangleCount}";
        Debug.Log(_hud);
    }

    private void OnDestroy()
    {
        _eval?.DisposeTextures();
    }

    private void OnGUI()
    {
        if (_eval == null) return;

        GUI.Box(new Rect(10, 8, Screen.width - 20, 32), "");
        GUIStyle hs = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleCenter };
        hs.normal.textColor = Color.white;
        GUI.Label(new Rect(10, 8, Screen.width - 20, 32), _hud, hs);

        float top = 48f;
        float pad = 10f;
        float cellW = (Screen.width - pad * 4f) / 3f;
        float cellH = (Screen.height - top - pad * 3f) / 2f;

        DrawCell(pad, top, cellW, cellH, "Referans (A)", _eval.InputImage);
        DrawCell(pad * 2 + cellW, top, cellW, cellH, "Ýzdüþüm (B)", _eval.ProjectionImage);
        DrawCell(pad * 3 + cellW * 2, top, cellW, cellH, $"Örtüþme — IoU: {_eval.IoU:F4}", _eval.OverlapImage);

        float row2 = top + cellH + pad;
        DrawCell(pad, row2, cellW, cellH, "Tel Kafes", _eval.WireframeImage);
        DrawCell(pad * 2 + cellW, row2, cellW, cellH, "Yan (Phong)", _eval.ShadedSideImage);
        DrawCell(pad * 3 + cellW * 2, row2, cellW, cellH, "Çapraz (Phong)", _eval.ShadedIsoImage);
    }

    private void DrawCell(float x, float y, float w, float h, string label, Texture2D tex)
    {
        GUI.Box(new Rect(x, y, w, h), "");
        GUI.Label(new Rect(x + 8, y + 4, w - 16, 20), label);
        if (tex != null)
            GUI.DrawTexture(new Rect(x + 6, y + 24, w - 12, h - 30), tex, ScaleMode.ScaleToFit);
    }
}