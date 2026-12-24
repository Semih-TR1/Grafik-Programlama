using System;
using System.Collections.Generic;
using UnityEngine;

public class ShapeContours
{
    public List<List<Vector2Int>> OuterContours = new List<List<Vector2Int>>();
    public List<List<Vector2Int>> HoleContours = new List<List<Vector2Int>>();
}

public static class ContourExtractor
{
    // Saat yönünde 8 komþu (x saða, y yukarý): W, NW, N, NE, E, SE, S, SW
    private static readonly int[] Dx = { -1, -1, 0, 1, 1, 1, 0, -1 };
    private static readonly int[] Dy = { 0, 1, 1, 1, 0, -1, -1, -1 };
    private static readonly int[] Dx4 = { -1, 1, 0, 0 };
    private static readonly int[] Dy4 = { 0, 0, -1, 1 };

    public static ShapeContours Extract(BinaryImageData img, int minContourPoints = 12, int minHoleArea = 10)
    {
        int w = img.Width;
        int h = img.Height;
        // Sýnýr taþmasýný önlemek için etrafýna 1 piksellik beyaz çerçeve ekle
        int pw = w + 2;
        int ph = h + 2;
        bool[,] fg = new bool[pw, ph];

        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                fg[x + 1, y + 1] = img.Foreground[x, y];

        ShapeContours result = new ShapeContours();

        // 1) Dýþ beyaz arka planý 4-yönlü flood-fill ile iþaretle (0,0 kesinlikle beyaz)
        bool[,] exterior = FloodFill4(fg, targetValue: false, 0, 0, pw, ph);

        // 2) Nesne bileþenlerini bul (8-yönlü) ve her birinin dýþ sýnýrýný çýkar
        bool[,] visitedFg = new bool[pw, ph];
        for (int y = 1; y < ph - 1; y++)
        {
            for (int x = 1; x < pw - 1; x++)
            {
                if (!fg[x, y] || visitedFg[x, y]) continue;

                List<Vector2Int> compPixels = CollectComponent(fg, visitedFg, x, y, pw, ph, use8Connected: true);
                if (compPixels.Count < minHoleArea) continue;

                bool[,] compMask = new bool[pw, ph];
                foreach (var p in compPixels) compMask[p.x, p.y] = true;

                // Ýlk bulunan piksel sol-alt dýþ kenardadýr; Moore tracing sadece dýþ sýnýrý döner
                List<Vector2Int> contour = TraceMoore(compMask, x, y, pw, ph);
                if (contour.Count >= minContourPoints)
                {
                    ShiftBack(contour);
                    EnsureWinding(contour, clockwise: true);
                    result.OuterContours.Add(contour);
                }
            }
        }

        // 3) Dýþ arka plana baðlý olmayan beyaz pikseller = Ýç boþluklar (delikler)
        bool[,] visitedHole = new bool[pw, ph];
        for (int y = 1; y < ph - 1; y++)
        {
            for (int x = 1; x < pw - 1; x++)
            {
                if (fg[x, y] || exterior[x, y] || visitedHole[x, y]) continue;

                bool[,] isHoleCandidate = new bool[pw, ph];
                Queue<Vector2Int> q = new Queue<Vector2Int>();
                List<Vector2Int> holePixels = new List<Vector2Int>();

                q.Enqueue(new Vector2Int(x, y));
                visitedHole[x, y] = true;

                while (q.Count > 0)
                {
                    Vector2Int c = q.Dequeue();
                    holePixels.Add(c);
                    isHoleCandidate[c.x, c.y] = true;

                    for (int i = 0; i < 4; i++)
                    {
                        int nx = c.x + Dx4[i];
                        int ny = c.y + Dy4[i];
                        if (nx >= 0 && nx < pw && ny >= 0 && ny < ph &&
                            !fg[nx, ny] && !exterior[nx, ny] && !visitedHole[nx, ny])
                        {
                            visitedHole[nx, ny] = true;
                            q.Enqueue(new Vector2Int(nx, ny));
                        }
                    }
                }

                if (holePixels.Count < minHoleArea) continue;

                List<Vector2Int> holeContour = TraceMoore(isHoleCandidate, x, y, pw, ph);
                if (holeContour.Count >= minContourPoints)
                {
                    ShiftBack(holeContour);
                    EnsureWinding(holeContour, clockwise: false); // Delikler ters yönlü (CCW)
                    result.HoleContours.Add(holeContour);
                }
            }
        }

        return result;
    }

    private static bool[,] FloodFill4(bool[,] grid, bool targetValue, int sx, int sy, int pw, int ph)
    {
        bool[,] visited = new bool[pw, ph];
        if (grid[sx, sy] != targetValue) return visited;

        Queue<Vector2Int> q = new Queue<Vector2Int>();
        visited[sx, sy] = true;
        q.Enqueue(new Vector2Int(sx, sy));

        while (q.Count > 0)
        {
            Vector2Int c = q.Dequeue();
            for (int i = 0; i < 4; i++)
            {
                int nx = c.x + Dx4[i];
                int ny = c.y + Dy4[i];
                if (nx >= 0 && nx < pw && ny >= 0 && ny < ph &&
                    !visited[nx, ny] && grid[nx, ny] == targetValue)
                {
                    visited[nx, ny] = true;
                    q.Enqueue(new Vector2Int(nx, ny));
                }
            }
        }
        return visited;
    }

    private static List<Vector2Int> CollectComponent(
        bool[,] grid, bool[,] visited, int sx, int sy, int pw, int ph, bool use8Connected)
    {
        List<Vector2Int> pixels = new List<Vector2Int>();
        Queue<Vector2Int> q = new Queue<Vector2Int>();
        visited[sx, sy] = true;
        q.Enqueue(new Vector2Int(sx, sy));

        int count = use8Connected ? 8 : 4;
        int[] ox = use8Connected ? Dx : Dx4;
        int[] oy = use8Connected ? Dy : Dy4;

        while (q.Count > 0)
        {
            Vector2Int c = q.Dequeue();
            pixels.Add(c);
            for (int i = 0; i < count; i++)
            {
                int nx = c.x + ox[i];
                int ny = c.y + oy[i];
                if (nx >= 0 && nx < pw && ny >= 0 && ny < ph &&
                    !visited[nx, ny] && grid[nx, ny])
                {
                    visited[nx, ny] = true;
                    q.Enqueue(new Vector2Int(nx, ny));
                }
            }
        }
        return pixels;
    }

    private static List<Vector2Int> TraceMoore(bool[,] mask, int sx, int sy, int pw, int ph)
    {
        List<Vector2Int> contour = new List<Vector2Int>();
        Vector2Int start = new Vector2Int(sx, sy);
        contour.Add(start);

        Vector2Int cur = start;
        int backDir = 0; // Baþlangýçta (sx-1, sy) boþtur -> yön W (0)
        Vector2Int second = Vector2Int.zero;
        bool hasSecond = false;
        int maxSteps = pw * ph * 4;

        for (int step = 0; step < maxSteps; step++)
        {
            bool found = false;
            Vector2Int next = cur;
            int nextBackDir = backDir;

            for (int i = 1; i <= 8; i++)
            {
                int dir = (backDir + i) % 8;
                int nx = cur.x + Dx[dir];
                int ny = cur.y + Dy[dir];

                if (nx >= 0 && nx < pw && ny >= 0 && ny < ph && mask[nx, ny])
                {
                    int prevDir = (dir + 7) % 8;
                    int ex = cur.x + Dx[prevDir];
                    int ey = cur.y + Dy[prevDir];
                    next = new Vector2Int(nx, ny);
                    nextBackDir = GetDirIndex(ex - nx, ey - ny);
                    found = true;
                    break;
                }
            }

            if (!found) break;

            // Jacob durma kriteri: baþlangýç -> ikinci piksel geçiþi tekrar edince dur
            if (hasSecond && cur == start && next == second)
            {
                if (contour.Count > 1 && contour[contour.Count - 1] == start)
                    contour.RemoveAt(contour.Count - 1);
                break;
            }

            if (!hasSecond)
            {
                second = next;
                hasSecond = true;
            }

            contour.Add(next);
            cur = next;
            backDir = nextBackDir;
        }

        return contour;
    }

    private static int GetDirIndex(int dx, int dy)
    {
        for (int i = 0; i < 8; i++)
            if (Dx[i] == dx && Dy[i] == dy) return i;
        return 0;
    }

    private static void ShiftBack(List<Vector2Int> pts)
    {
        for (int i = 0; i < pts.Count; i++)
            pts[i] = new Vector2Int(pts[i].x - 1, pts[i].y - 1);
    }

    public static float SignedArea(List<Vector2Int> pts)
    {
        double area = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            Vector2Int a = pts[i];
            Vector2Int b = pts[(i + 1) % pts.Count];
            area += (double)a.x * b.y - (double)b.x * a.y;
        }
        return (float)(area * 0.5);
    }

    private static void EnsureWinding(List<Vector2Int> pts, bool clockwise)
    {
        float area = SignedArea(pts);
        bool isCw = area < 0f;
        if (isCw != clockwise) pts.Reverse();
    }
}