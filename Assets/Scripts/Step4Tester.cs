using System.IO;
using System.Linq;
using UnityEngine;

public class Step4Tester : MonoBehaviour
{
    public string fileName = "Vazo.png";
    [Range(0.4f, 2.5f)]
    public float toleranceMultiplier = 1.0f;
    public int revolutionSegments = 48;

    private enum ViewMode { Shaded, Wireframe, Both }
    private ViewMode _mode = ViewMode.Shaded;

    private GeneratedModelData _model;
    private GameObject _solidObj;
    private GameObject _wireObj;
    private Camera _cam;
    private string _currentFileName = "";
    private string _hud = "";
    private float _yaw = 28f;
    private float _pitch = 16f;
    private float _distance = 4.0f;
    private Vector2 _lastMousePos;
    private bool _dragging = false;

    private void Start()
    {
        _cam = Camera.main;
        if (_cam != null)
        {
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.14f, 0.17f, 0.22f);
        }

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
        _currentFileName = img.FileName;
        ShapeContours contours = ContourExtractor.Extract(img);
        FittedShape fitted = BezierFitter.FitShape(contours, img.Width, img.Height, toleranceMultiplier);
        ClassificationResult cls = ShapeClassifier.Classify(img, fitted);
        _model = MeshBuilder.Build(img, fitted, cls, revolutionSegments);

        Shader phong = Shader.Find("Custom/PhongShader");
        if (phong == null)
        {
            Debug.LogError("Custom/PhongShader bulunamadý! Dosya Assets/Shaders/PhongShader.shader konumunda mý?");
            phong = Shader.Find("Standard");
        }

        _solidObj = new GameObject("GeneratedModel_Phong");
        _solidObj.AddComponent<MeshFilter>().mesh = _model.SolidMesh;
        Material solidMat = new Material(phong);
        solidMat.SetColor("_Color", new Color(0.28f, 0.62f, 0.82f));
        solidMat.SetFloat("_Shininess", 36f);
        solidMat.SetFloat("_Ks", 0.55f);
        _solidObj.AddComponent<MeshRenderer>().material = solidMat;

        _wireObj = new GameObject("Wireframe");
        _wireObj.transform.SetParent(_solidObj.transform, false);
        _wireObj.transform.localScale = Vector3.one * 1.003f;
        _wireObj.AddComponent<MeshFilter>().mesh = _model.WireframeMesh;
        Material wireMat = new Material(Shader.Find("Unlit/Color"));
        wireMat.color = new Color(0.95f, 0.98f, 1f);
        _wireObj.AddComponent<MeshRenderer>().material = wireMat;

        ApplyViewMode();
        UpdateCamera();

        _hud = $"[{img.FileName}] {cls.MethodNameTr} | Kontrol: {fitted.TotalUniqueControlPoints} | " +
               $"Köþe: {_model.VertexCount} | Üçgen: {_model.TriangleCount} | Shader: {phong.name}";
        Debug.Log(_hud);
    }

    private void ApplyViewMode()
    {
        if (_solidObj != null) _solidObj.GetComponent<MeshRenderer>().enabled = (_mode != ViewMode.Wireframe);
        if (_wireObj != null) _wireObj.SetActive(_mode != ViewMode.Shaded);
    }

    private void UpdateCamera()
    {
        if (_cam == null) return;
        Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
        _cam.transform.position = rot * new Vector3(0f, 0f, -_distance);
        _cam.transform.LookAt(Vector3.zero);
    }

    private void OnGUI()
    {
        Event e = Event.current;
        if (e.type == EventType.MouseDown && e.button == 0 && e.mousePosition.y > 55f)
        {
            _dragging = true;
            _lastMousePos = e.mousePosition;
        }
        else if (e.type == EventType.MouseUp && e.button == 0)
        {
            _dragging = false;
        }
        else if (e.type == EventType.MouseDrag && _dragging)
        {
            Vector2 delta = e.mousePosition - _lastMousePos;
            _lastMousePos = e.mousePosition;
            _yaw += delta.x * 0.45f;
            _pitch = Mathf.Clamp(_pitch + delta.y * 0.45f, -85f, 85f);
            UpdateCamera();
        }
        else if (e.type == EventType.ScrollWheel)
        {
            _distance = Mathf.Clamp(_distance + e.delta.y * 0.2f, 1.8f, 10f);
            UpdateCamera();
        }

        GUI.Box(new Rect(12, 10, Screen.width - 24, 38), "");
        GUIStyle s = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.MiddleLeft };
        s.normal.textColor = Color.white;
        GUI.Label(new Rect(24, 10, Screen.width - 370, 38), _hud, s);

        string modeLabel = _mode == ViewMode.Shaded ? "Mod: Phong"
            : _mode == ViewMode.Wireframe ? "Mod: Tel Kafes"
            : "Mod: Ýkisi Birden";

        if (GUI.Button(new Rect(Screen.width - 335, 15, 155, 28), modeLabel))
        {
            _mode = (ViewMode)(((int)_mode + 1) % 3);
            ApplyViewMode();
        }

        if (GUI.Button(new Rect(Screen.width - 170, 15, 145, 28), "OBJ Kaydet") && _model != null)
        {
            string stem = Path.GetFileNameWithoutExtension(_currentFileName);
            string outPath = Path.Combine(Application.dataPath, "Output", "Models", stem + ".obj");
            ObjExporter.Save(_model.SolidMesh, outPath, stem);
            Debug.Log($"OBJ kaydedildi: {outPath}");
        }
    }
}