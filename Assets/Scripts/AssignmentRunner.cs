using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEngine;

public class AssignmentRunner : MonoBehaviour
{
    [Header("Shader Referanslari (Build icin mutlaka ata)")]
    public Shader phongShader;
    public Shader unlitColorShader;

    [Header("Modelleme Parametreleri")]
    [Range(0.4f, 2.5f)]
    public float toleranceMultiplier = 1.0f;
    [Range(16, 96)]
    public int revolutionSegments = 48;
    public bool autoRunOnStart = true;

    private enum ViewMode { Phong, Wireframe, Both, Analysis2D }
    private ViewMode _viewMode = ViewMode.Phong;

    private class ProcessedEntry
    {
        public ReportItemData Report;
        public Mesh SolidMesh;
        public Mesh WireMesh;
        public Texture2D TexInput;
        public Texture2D TexBezier;
        public Texture2D TexOverlap;
    }

    private readonly List<ProcessedEntry> _entries = new List<ProcessedEntry>();
    private int _selectedIndex = -1;
    private bool _isProcessing = false;

    private string _inputFolder = "";
    private string _outputFolder = "";
    private string _statusText = "Hazır.";
    private Vector2 _listScroll = Vector2.zero;

    private Camera _cam;
    private GameObject _solidObj;
    private GameObject _wireObj;
    private Material _solidMat;
    private Material _wireMat;

    private float _yaw = 28f;
    private float _pitch = 16f;
    private float _distance = 4.0f;
    private bool _dragging = false;
    private Vector2 _lastMouse;

    private const float TopBarHeight = 84f;
    private const float LeftPanelWidth = 270f;

    private void Awake()
    {
        if (phongShader == null) phongShader = Shader.Find("Custom/PhongShader");
        if (unlitColorShader == null) unlitColorShader = Shader.Find("Unlit/Color");

        string baseRoot = Application.isEditor
            ? Application.dataPath
            : (Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath);

        _inputFolder = Path.Combine(baseRoot, "TestImages");
        _outputFolder = Path.Combine(baseRoot, "Output");
        if (!Directory.Exists(_inputFolder)) Directory.CreateDirectory(_inputFolder);
        if (!Directory.Exists(_outputFolder)) Directory.CreateDirectory(_outputFolder);

        _cam = Camera.main;
        if (_cam != null)
        {
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.14f, 0.17f, 0.22f);
        }

        CreatePreviewObjects();
    }

    private void Start()
    {
        UpdateCameraRect();
        UpdateCameraTransform();

        if (autoRunOnStart && HasSupportedImages(_inputFolder))
            StartCoroutine(ProcessFolderCoroutine());
    }

    private void CreatePreviewObjects()
    {
        _solidObj = new GameObject("ActiveModel_Phong");
        _solidObj.AddComponent<MeshFilter>();
        MeshRenderer mr = _solidObj.AddComponent<MeshRenderer>();
        _solidMat = new Material(phongShader != null ? phongShader : Shader.Find("Standard"));
        if (_solidMat.HasProperty("_Color")) _solidMat.SetColor("_Color", new Color(0.28f, 0.62f, 0.82f));
        if (_solidMat.HasProperty("_Ka")) _solidMat.SetFloat("_Ka", 0.34f);
        if (_solidMat.HasProperty("_Kd")) _solidMat.SetFloat("_Kd", 0.85f);
        if (_solidMat.HasProperty("_Ks")) _solidMat.SetFloat("_Ks", 0.62f);
        if (_solidMat.HasProperty("_Shininess")) _solidMat.SetFloat("_Shininess", 30f);
        if (_solidMat.HasProperty("_FillStrength")) _solidMat.SetFloat("_FillStrength", 0.20f);
        mr.material = _solidMat;

        _wireObj = new GameObject("ActiveModel_Wire");
        _wireObj.transform.SetParent(_solidObj.transform, false);
        _wireObj.transform.localScale = Vector3.one * 1.003f;
        _wireObj.AddComponent<MeshFilter>();
        MeshRenderer wmr = _wireObj.AddComponent<MeshRenderer>();
        _wireMat = new Material(unlitColorShader != null ? unlitColorShader : Shader.Find("Standard"));
        _wireMat.color = new Color(0.95f, 0.98f, 1f);
        wmr.material = _wireMat;

        _solidObj.SetActive(false);
    }

    private bool HasSupportedImages(string folder)
    {
        if (!Directory.Exists(folder)) return false;
        return Directory.GetFiles(folder).Any(f =>
        {
            string ext = Path.GetExtension(f).ToLowerInvariant();
            return ext == ".png" || ext == ".bmp";
        });
    }

    private void ClearPreviousEntries()
    {
        foreach (var e in _entries)
        {
            if (e.SolidMesh != null) Destroy(e.SolidMesh);
            if (e.WireMesh != null) Destroy(e.WireMesh);
            if (e.TexInput != null) Destroy(e.TexInput);
            if (e.TexBezier != null) Destroy(e.TexBezier);
            if (e.TexOverlap != null) Destroy(e.TexOverlap);
        }
        _entries.Clear();
        _selectedIndex = -1;
        if (_solidObj != null) _solidObj.SetActive(false);
    }

    private IEnumerator ProcessFolderCoroutine()
    {
        if (_isProcessing) yield break;
        if (!Directory.Exists(_inputFolder))
        {
            _statusText = "Hata: Seçilen klasör bulunamadı!";
            yield break;
        }

        _isProcessing = true;
        ClearPreviousEntries();

        string modelsDir = Path.Combine(_outputFolder, "Models");
        string imagesDir = Path.Combine(_outputFolder, "Images");
        Directory.CreateDirectory(modelsDir);
        Directory.CreateDirectory(imagesDir);

        string[] allFiles = Directory.GetFiles(_inputFolder)
            .Where(f =>
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                return ext == ".png" || ext == ".bmp" || ext == ".jpg" || ext == ".jpeg";
            })
            .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (allFiles.Length == 0)
        {
            _statusText = "Klasörde desteklenen .png veya .bmp dosyası bulunamadı.";
            _isProcessing = false;
            yield break;
        }

        List<ReportItemData> reportItems = new List<ReportItemData>(allFiles.Length);
        float sumIoU = 0f;

        for (int i = 0; i < allFiles.Length; i++)
        {
            string filePath = allFiles[i];
            string fileName = Path.GetFileName(filePath);
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            string stem = Path.GetFileNameWithoutExtension(filePath);

            _statusText = $"İşleniyor ({i + 1}/{allFiles.Length}): {fileName} ...";
            yield return null;

            ReportItemData rItem = new ReportItemData
            {
                Index = i + 1,
                FileName = fileName,
                Succeeded = false,
                IoU = 0f
            };
            ProcessedEntry entry = new ProcessedEntry { Report = rItem };

            try
            {
                if (ext == ".jpg" || ext == ".jpeg")
                    throw new NotSupportedException("JPEG formatı ödev gereği desteklenmiyor (yalnızca PNG/BMP).");

                BinaryImageData img = BinaryImageLoader.Load(filePath);
                ShapeContours contours = ContourExtractor.Extract(img);
                if (contours.OuterContours.Count == 0)
                    throw new Exception("Görüntüde geçerli nesne sınırı bulunamadı.");

                FittedShape fitted = BezierFitter.FitShape(contours, img.Width, img.Height, toleranceMultiplier);
                ClassificationResult cls = ShapeClassifier.Classify(img, fitted);
                GeneratedModelData model = MeshBuilder.Build(img, fitted, cls, revolutionSegments);

                if (model.SolidMesh == null || model.TriangleCount == 0)
                    throw new Exception("3D üçgen ağ oluşturulamadı.");

                // OBJ kaydet
                string objPath = Path.Combine(modelsDir, stem + ".obj");
                ObjExporter.Save(model.SolidMesh, objPath, stem);

                // İzdüşüm, IoU ve 9 görseli üret
                EvaluationResult eval = ModelEvaluator.EvaluateAndRender(
                    img, contours, fitted, model, phongShader, unlitColorShader, 640, 480);

                // PNG'leri diske yaz ve rapora bellekte ekle
                rItem.InputPng = SaveAndGetPng(eval.InputImage, Path.Combine(imagesDir, stem + "_01_input.png"));
                rItem.InputW = eval.InputImage.width; rItem.InputH = eval.InputImage.height;

                rItem.ContoursPng = SaveAndGetPng(eval.ContoursImage, Path.Combine(imagesDir, stem + "_02_contours.png"));
                rItem.ContoursW = eval.ContoursImage.width; rItem.ContoursH = eval.ContoursImage.height;

                rItem.BezierPng = SaveAndGetPng(eval.BezierImage, Path.Combine(imagesDir, stem + "_03_bezier.png"));
                rItem.BezierW = eval.BezierImage.width; rItem.BezierH = eval.BezierImage.height;

                rItem.WireframePng = SaveAndGetPng(eval.WireframeImage, Path.Combine(imagesDir, stem + "_04_wireframe.png"));
                rItem.WireW = eval.WireframeImage.width; rItem.WireH = eval.WireframeImage.height;

                rItem.FrontPng = SaveAndGetPng(eval.ShadedFrontImage, Path.Combine(imagesDir, stem + "_05_front_phong.png"));
                rItem.FrontW = eval.ShadedFrontImage.width; rItem.FrontH = eval.ShadedFrontImage.height;

                rItem.SidePng = SaveAndGetPng(eval.ShadedSideImage, Path.Combine(imagesDir, stem + "_06_side_phong.png"));
                rItem.SideW = eval.ShadedSideImage.width; rItem.SideH = eval.ShadedSideImage.height;

                rItem.IsoPng = SaveAndGetPng(eval.ShadedIsoImage, Path.Combine(imagesDir, stem + "_07_iso_phong.png"));
                rItem.IsoW = eval.ShadedIsoImage.width; rItem.IsoH = eval.ShadedIsoImage.height;

                rItem.ProjectionPng = SaveAndGetPng(eval.ProjectionImage, Path.Combine(imagesDir, stem + "_08_projection.png"));
                rItem.ProjW = eval.ProjectionImage.width; rItem.ProjH = eval.ProjectionImage.height;

                rItem.OverlapPng = SaveAndGetPng(eval.OverlapImage, Path.Combine(imagesDir, stem + "_09_overlap.png"));
                rItem.OverlapW = eval.OverlapImage.width; rItem.OverlapH = eval.OverlapImage.height;

                float maxErr = 0f, sumErr = 0f;
                int curveCount = 0;
                foreach (var c in fitted.OuterCurves) { maxErr = Mathf.Max(maxErr, c.MaxErrorPx); sumErr += c.MeanErrorPx; curveCount++; }
                foreach (var h in fitted.HoleCurves) { maxErr = Mathf.Max(maxErr, h.MaxErrorPx); sumErr += h.MeanErrorPx; curveCount++; }

                rItem.Succeeded = true;
                rItem.ImageWidth = img.Width;
                rItem.ImageHeight = img.Height;
                rItem.RawBoundaryPoints = fitted.TotalOriginalPoints;
                rItem.OuterContourCount = contours.OuterContours.Count;
                rItem.HoleContourCount = contours.HoleContours.Count;
                rItem.BezierSegmentCount = fitted.TotalSegments;
                rItem.UniqueControlPoints = fitted.TotalUniqueControlPoints;
                rItem.MeshVertexCount = model.VertexCount;
                rItem.MeshTriangleCount = model.TriangleCount;
                rItem.MaxCurveErrorPx = maxErr;
                rItem.MeanCurveErrorPx = curveCount > 0 ? sumErr / curveCount : 0f;
                rItem.MethodName = cls.MethodNameTr;
                rItem.MethodReason = cls.ReasonTr;
                rItem.Assumptions = cls.AssumptionsTr;
                rItem.IntersectionCount = eval.IntersectionCount;
                rItem.UnionCount = eval.UnionCount;
                rItem.IoU = eval.IoU;

                sumIoU += eval.IoU;

                // Canlı önizleme için saklanacak küçük dokular ve mesh'ler
                entry.SolidMesh = model.SolidMesh;
                entry.WireMesh = model.WireframeMesh;
                entry.TexInput = CloneTextureFromPng(rItem.InputPng);
                entry.TexBezier = CloneTextureFromPng(rItem.BezierPng);
                entry.TexOverlap = CloneTextureFromPng(rItem.OverlapPng);

                eval.DisposeTextures();
            }
            catch (Exception ex)
            {
                rItem.Succeeded = false;
                rItem.ErrorMessage = ex.Message;
                rItem.IoU = 0f;
                UnityEngine.Debug.LogWarning($"[{fileName}] İşlenemedi: {ex.Message}");
            }

            reportItems.Add(rItem);
            _entries.Add(entry);
        }

        string docxPath = Path.Combine(_outputFolder, "Sonuç.docx");
        try
        {
            DocxReportWriter.WriteReport(docxPath, reportItems, _inputFolder);
            float avgIoU = reportItems.Count > 0 ? sumIoU / reportItems.Count : 0f;
            _statusText = $"Tamamlandı! {reportItems.Count} dosya | Ortalama IoU: {avgIoU:F4} | Rapor: {docxPath}";
            UnityEngine.Debug.Log(_statusText);
        }
        catch (Exception ex)
        {
            _statusText = $"Rapor yazma hatası: {ex.Message}";
            UnityEngine.Debug.LogError(_statusText);
        }

        int firstOk = _entries.FindIndex(e => e.Report.Succeeded);
        if (firstOk >= 0) SelectEntry(firstOk);

        _isProcessing = false;
    }

    private byte[] SaveAndGetPng(Texture2D tex, string path)
    {
        byte[] bytes = tex.EncodeToPNG();
        File.WriteAllBytes(path, bytes);
        return bytes;
    }

    private Texture2D CloneTextureFromPng(byte[] png)
    {
        Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        tex.LoadImage(png);
        return tex;
    }

    private void SelectEntry(int idx)
    {
        if (idx < 0 || idx >= _entries.Count || !_entries[idx].Report.Succeeded) return;
        _selectedIndex = idx;
        ProcessedEntry e = _entries[idx];
        _solidObj.GetComponent<MeshFilter>().sharedMesh = e.SolidMesh;
        _wireObj.GetComponent<MeshFilter>().sharedMesh = e.WireMesh;
        _solidObj.SetActive(true);
        ApplyViewMode();
    }

    private void ApplyViewMode()
    {
        if (_solidObj == null) return;
        bool show3D = _selectedIndex >= 0 && _viewMode != ViewMode.Analysis2D;
        _solidObj.SetActive(show3D);
        if (!show3D) return;
        _solidObj.GetComponent<MeshRenderer>().enabled = (_viewMode == ViewMode.Phong || _viewMode == ViewMode.Both);
        _wireObj.SetActive(_viewMode == ViewMode.Wireframe || _viewMode == ViewMode.Both);
    }

    private void UpdateCameraRect()
    {
        if (_cam == null || Screen.width < 10 || Screen.height < 10) return;
        float vx = Mathf.Clamp01(LeftPanelWidth / Screen.width);
        float vh = Mathf.Clamp01(1f - TopBarHeight / Screen.height);
        _cam.rect = new Rect(vx, 0f, 1f - vx, vh);
    }

    private void UpdateCameraTransform()
    {
        if (_cam == null) return;
        Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
        _cam.transform.position = rot * new Vector3(0f, 0f, -_distance);
        _cam.transform.LookAt(Vector3.zero);
    }

    private void BrowseFolderWindows()
    {
        try
        {
            string script =
                "Add-Type -AssemblyName System.Windows.Forms; " +
                "$d = New-Object System.Windows.Forms.FolderBrowserDialog; " +
                "$d.Description = 'İkili PNG/BMP test görsellerinin bulunduğu klasörü seçin'; " +
                $"$d.SelectedPath = '{_inputFolder.Replace("'", "''")}'; " +
                "if ($d.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) { Write-Output $d.SelectedPath }";

            ProcessStartInfo psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -STA -Command \"{script}\"")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using (Process p = Process.Start(psi))
            {
                string selected = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit();
                if (!string.IsNullOrEmpty(selected) && Directory.Exists(selected))
                    _inputFolder = selected;
            }
        }
        catch (Exception ex)
        {
            _statusText = "Klasör seçici açılamadı, yolu doğrudan yazabilirsiniz: " + ex.Message;
        }
    }

    private void OnDestroy()
    {
        ClearPreviousEntries();
        if (_solidMat != null) Destroy(_solidMat);
        if (_wireMat != null) Destroy(_wireMat);
    }

    private void OnGUI()
    {
        UpdateCameraRect();
        HandleViewportMouse();

        // Üst Araç Çubuğu
        GUI.Box(new Rect(0, 0, Screen.width, TopBarHeight), "");
        GUI.Label(new Rect(12, 10, 88, 24), "Girdi Klasörü:");
        _inputFolder = GUI.TextField(new Rect(100, 10, Mathf.Max(160, Screen.width - 560), 24), _inputFolder);

        float rx = Screen.width - 448;
        GUI.enabled = !_isProcessing;
        if (GUI.Button(new Rect(rx, 8, 92, 28), "Klasör Seç")) BrowseFolderWindows();
        if (GUI.Button(new Rect(rx + 98, 8, 185, 28), "Tümünü İşle & Raporla")) StartCoroutine(ProcessFolderCoroutine());
        GUI.enabled = true;
        if (GUI.Button(new Rect(rx + 289, 8, 146, 28), "Çıktı Klasörünü Aç"))
        {
            if (Directory.Exists(_outputFolder))
                Process.Start("explorer.exe", _outputFolder);
        }

        // İkinci satır: Durum + Görünüm Modu
        GUI.Label(new Rect(12, 46, Mathf.Max(200, Screen.width - 460), 28), _statusText);

        float mx = Screen.width - 436;
        if (GUI.Button(new Rect(mx, 46, 86, 26), _viewMode == ViewMode.Phong ? "[Phong]" : "Phong"))
        { _viewMode = ViewMode.Phong; ApplyViewMode(); }
        if (GUI.Button(new Rect(mx + 90, 46, 100, 26), _viewMode == ViewMode.Wireframe ? "[Tel Kafes]" : "Tel Kafes"))
        { _viewMode = ViewMode.Wireframe; ApplyViewMode(); }
        if (GUI.Button(new Rect(mx + 194, 46, 102, 26), _viewMode == ViewMode.Both ? "[İkisi Birden]" : "İkisi Birden"))
        { _viewMode = ViewMode.Both; ApplyViewMode(); }
        if (GUI.Button(new Rect(mx + 300, 46, 122, 26), _viewMode == ViewMode.Analysis2D ? "[2D Analiz]" : "2D Analiz"))
        { _viewMode = ViewMode.Analysis2D; ApplyViewMode(); }

        // Sol Liste Paneli
        GUI.Box(new Rect(0, TopBarHeight, LeftPanelWidth, Screen.height - TopBarHeight), "");
        GUI.Label(new Rect(12, TopBarHeight + 8, LeftPanelWidth - 24, 22), $"İşlenen Örnekler ({_entries.Count})");

        Rect scrollOuter = new Rect(6, TopBarHeight + 34, LeftPanelWidth - 12, Screen.height - TopBarHeight - 170);
        Rect scrollInner = new Rect(0, 0, LeftPanelWidth - 34, Mathf.Max(scrollOuter.height - 4, _entries.Count * 36f));
        _listScroll = GUI.BeginScrollView(scrollOuter, _listScroll, scrollInner);
        for (int i = 0; i < _entries.Count; i++)
        {
            var r = _entries[i].Report;
            string title = r.Succeeded
                ? $"{r.Index}. {r.FileName}  (IoU: {r.IoU:F2})"
                : $"{r.Index}. {r.FileName}  [HATA]";
            if (i == _selectedIndex) title = "▶ " + title;
            if (GUI.Button(new Rect(2, i * 36f, scrollInner.width - 4, 32f), title))
                if (r.Succeeded) SelectEntry(i);
        }
        GUI.EndScrollView();

        // Seçili nesnenin özet bilgisi
        if (_selectedIndex >= 0 && _selectedIndex < _entries.Count)
        {
            var r = _entries[_selectedIndex].Report;
            string info =
                $"Yöntem: {r.MethodName}\n" +
                $"Kontrol Noktası: {r.UniqueControlPoints} ({r.BezierSegmentCount} seg)\n" +
                $"Köşe / Üçgen: {r.MeshVertexCount} / {r.MeshTriangleCount}\n" +
                $"IoU: {r.IoU:F4} ({r.IntersectionCount}/{r.UnionCount})\n" +
                "Sol tık sürükle: Döndür | Tekerlek: Yakınlaştır";
            GUI.Box(new Rect(8, Screen.height - 126, LeftPanelWidth - 16, 118), "");
            GUI.Label(new Rect(14, Screen.height - 120, LeftPanelWidth - 28, 108), info);
        }

        // 2D Analiz modu görünümü
        if (_viewMode == ViewMode.Analysis2D && _selectedIndex >= 0 && _selectedIndex < _entries.Count)
        {
            ProcessedEntry e = _entries[_selectedIndex];
            float vx = LeftPanelWidth + 10;
            float vy = TopBarHeight + 10;
            float vw = Screen.width - vx - 10;
            float vh = Screen.height - vy - 10;
            float cw = (vw - 20f) / 3f;

            DrawPreviewCard(vx, vy, cw, vh, "Giriş Görüntüsü", e.TexInput);
            DrawPreviewCard(vx + cw + 10f, vy, cw, vh, $"Bézier Eğrisi ({e.Report.UniqueControlPoints} nokta)", e.TexBezier);
            DrawPreviewCard(vx + (cw + 10f) * 2f, vy, cw, vh, $"Örtüşme — IoU: {e.Report.IoU:F4}", e.TexOverlap);
        }
    }

    private void DrawPreviewCard(float x, float y, float w, float h, string title, Texture2D tex)
    {
        GUI.Box(new Rect(x, y, w, h), "");
        GUI.Label(new Rect(x + 10, y + 6, w - 20, 24), title);
        if (tex != null)
            GUI.DrawTexture(new Rect(x + 8, y + 32, w - 16, h - 42), tex, ScaleMode.ScaleToFit);
    }

    private void HandleViewportMouse()
    {
        if (_viewMode == ViewMode.Analysis2D || _selectedIndex < 0) return;
        Event e = Event.current;
        if (e.type == EventType.MouseDown && e.button == 0 && e.mousePosition.x > LeftPanelWidth && e.mousePosition.y > TopBarHeight)
        {
            _dragging = true;
            _lastMouse = e.mousePosition;
        }
        else if (e.type == EventType.MouseUp && e.button == 0)
        {
            _dragging = false;
        }
        else if (e.type == EventType.MouseDrag && _dragging)
        {
            Vector2 delta = e.mousePosition - _lastMouse;
            _lastMouse = e.mousePosition;
            _yaw += delta.x * 0.45f;
            _pitch = Mathf.Clamp(_pitch + delta.y * 0.45f, -85f, 85f);
            UpdateCameraTransform();
        }
        else if (e.type == EventType.ScrollWheel && e.mousePosition.x > LeftPanelWidth && e.mousePosition.y > TopBarHeight)
        {
            _distance = Mathf.Clamp(_distance + e.delta.y * 0.2f, 1.8f, 10f);
            UpdateCameraTransform();
        }
    }
}