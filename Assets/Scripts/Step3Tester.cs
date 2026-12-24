using System.IO;
using System.Linq;
using UnityEngine;

public class Step3Tester : MonoBehaviour
{
    [Tooltip("Boþ býrakýrsan Assets/TestImages içindeki ilk PNG/BMP dosyasýný açar.")]
    public string fileName = "Vazo.png";
    [Range(0.4f, 2.5f)]
    public float toleranceMultiplier = 1.0f;
    public int revolutionSegments = 48;
    public bool showWireframe = false;

    private GameObject _solidObj;
    private GameObject _wireObj;
    private Camera _cam;
    private float _yaw = 25f;
    private float _pitch = 15f;
    private float _distance = 4.0f;
    private string _hud = "";
    private Vector2 _lastMousePos;
    private bool _dragging = false;

    private void Start()
    {
        _cam = Camera.main;
        if (_cam != null)
        {
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0.16f, 0.19f, 0.24f);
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
        ShapeContours contours = ContourExtractor.Extract(img);
        FittedShape fitted = BezierFitter.FitShape(contours, img.Width, img.Height, toleranceMultiplier);
        ClassificationResult cls = ShapeClassifier.Classify(img, fitted);
        GeneratedModelData model = MeshBuilder.Build(img, fitted, cls, revolutionSegments);

        // Iþýklandýrýlmýþ yüzey
        _solidObj = new GameObject("GeneratedModel");
        MeshFilter mf = _solidObj.AddComponent<MeshFilter>();
        mf.mesh = model.SolidMesh;
        MeshRenderer mr = _solidObj.AddComponent<MeshRenderer>();
        Material mat = new Material(Shader.Find("Standard"));
        mat.color = new Color(0.28f, 0.60f, 0.80f);
        mr.material = mat;

        // Tel kafes overlay
        _wireObj = new GameObject("Wireframe");
        _wireObj.transform.SetParent(_solidObj.transform, false);
        MeshFilter wmf = _wireObj.AddComponent<MeshFilter>();
        wmf.mesh = model.WireframeMesh;
        MeshRenderer wmr = _wireObj.AddComponent<MeshRenderer>();
        Material wMat = new Material(Shader.Find("Unlit/Color"));
        wMat.color = new Color(0.95f, 0.98f, 1f);
        wmr.material = wMat;

        ApplyViewMode();
        UpdateCamera();

        _hud = $"[{img.FileName}] {cls.MethodNameTr} | Kontrol Noktasý: {fitted.TotalUniqueControlPoints} | " +
               $"Að Köþe: {model.VertexCount} | Üçgen: {model.TriangleCount} | Ayna Sim: {cls.MirrorSymmetryIoU:F2}";
        Debug.Log(_hud);
        Debug.Log($"  Gerekçe: {cls.ReasonTr}");
    }

    private void ApplyViewMode()
    {
        if (_solidObj != null)
            _solidObj.GetComponent<MeshRenderer>().enabled = !showWireframe;
        if (_wireObj != null)
            _wireObj.SetActive(showWireframe);
    }

    private void UpdateCamera()
    {
        if (_cam == null) return;
        Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
        Vector3 dir = rot * new Vector3(0f, 0f, -_distance);
        _cam.transform.position = dir;
        _cam.transform.LookAt(Vector3.zero);
    }

    private void OnGUI()
    {
        // Input System farkýndan etkilenmemek için fare/tekerlek olaylarýný doðrudan OnGUI üzerinden al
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

        GUI.Box(new Rect(15, 10, Screen.width - 30, 36), "");
        GUIStyle s = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleLeft };
        s.normal.textColor = Color.white;
        GUI.Label(new Rect(28, 10, Screen.width - 240, 36), _hud, s);

        string btnText = showWireframe ? "Mod: Tel Kafes (Deðiþtir)" : "Mod: Iþýklandýrýlmýþ (Deðiþtir)";
        if (GUI.Button(new Rect(Screen.width - 210, 14, 185, 28), btnText))
        {
            showWireframe = !showWireframe;
            ApplyViewMode();
        }
    }
}