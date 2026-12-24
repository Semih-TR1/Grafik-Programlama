using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

public static class ObjExporter
{
    public static void Save(Mesh mesh, string filePath, string objectName = null)
    {
        if (mesh == null) return;

        string dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        string name = string.IsNullOrWhiteSpace(objectName) ? mesh.name : objectName;
        name = SanitizeName(name);

        Vector3[] verts = mesh.vertices;
        Vector3[] normals = mesh.normals;
        int[] tris = mesh.triangles;
        bool hasNormals = normals != null && normals.Length == verts.Length;

        CultureInfo inv = CultureInfo.InvariantCulture;
        StringBuilder sb = new StringBuilder(verts.Length * 64 + tris.Length * 24);

        sb.AppendLine("# BIL301S - Otomatik Uretilen 3D Model");
        sb.AppendLine($"# Kose Sayisi: {verts.Length}, Ucgen Sayisi: {tris.Length / 3}");
        sb.AppendLine($"o {name}");

        // Unity (sol-elli) -> standart OBJ (sag-elli): Z isareti ters, ucgen sarimi ters
        for (int i = 0; i < verts.Length; i++)
        {
            Vector3 v = verts[i];
            sb.AppendFormat(inv, "v {0:F6} {1:F6} {2:F6}\n", v.x, v.y, -v.z);
        }

        if (hasNormals)
        {
            for (int i = 0; i < normals.Length; i++)
            {
                Vector3 n = normals[i];
                sb.AppendFormat(inv, "vn {0:F6} {1:F6} {2:F6}\n", n.x, n.y, -n.z);
            }
        }

        sb.AppendLine("s off");
        for (int i = 0; i < tris.Length; i += 3)
        {
            int a = tris[i] + 1;
            int b = tris[i + 1] + 1;
            int c = tris[i + 2] + 1;

            if (hasNormals)
                sb.AppendFormat(inv, "f {0}//{0} {1}//{1} {2}//{2}\n", a, c, b);
            else
                sb.AppendFormat(inv, "f {0} {1} {2}\n", a, c, b);
        }

        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(false));
    }

    private static string SanitizeName(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "Model";
        StringBuilder sb = new StringBuilder(raw.Length);
        foreach (char ch in raw)
        {
            if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '-') sb.Append(ch);
            else sb.Append('_');
        }
        return sb.ToString();
    }
}