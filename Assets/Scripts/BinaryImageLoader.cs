using System;
using System.IO;
using UnityEngine;

public class BinaryImageData
{
    public int Width;
    public int Height;
    // true = nesne (siyah), false = arka plan / iç boþluk (beyaz). y=0 en alt satýr.
    public bool[,] Foreground;
    public string FileName;
}

public static class BinaryImageLoader
{
    public static BinaryImageData Load(string filePath)
    {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        byte[] bytes = File.ReadAllBytes(filePath);

        if (ext == ".png")
            return LoadPng(bytes, Path.GetFileName(filePath));
        if (ext == ".bmp")
            return LoadBmp(bytes, Path.GetFileName(filePath));

        throw new NotSupportedException($"Desteklenmeyen format: {ext} (sadece .png ve .bmp)");
    }

    private static BinaryImageData LoadPng(byte[] bytes, string fileName)
    {
        Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!tex.LoadImage(bytes))
        {
            UnityEngine.Object.DestroyImmediate(tex);
            throw new Exception($"PNG okunamadý: {fileName}");
        }

        int w = tex.width;
        int h = tex.height;
        Color32[] pixels = tex.GetPixels32();
        bool[,] fg = new bool[w, h];

        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                Color32 c = pixels[row + x];
                // Þeffaf PNG piksellerini arka plan kabul et
                if (c.a < 128)
                {
                    fg[x, y] = false;
                    continue;
                }
                float lum = 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
                fg[x, y] = lum < 128f;
            }
        }

        UnityEngine.Object.DestroyImmediate(tex);
        return new BinaryImageData { Width = w, Height = h, Foreground = fg, FileName = fileName };
    }

    private static BinaryImageData LoadBmp(byte[] bytes, string fileName)
    {
        if (bytes.Length < 54 || bytes[0] != 'B' || bytes[1] != 'M')
            throw new Exception($"Geçersiz BMP dosyasý: {fileName}");

        int dataOffset = BitConverter.ToInt32(bytes, 10);
        int dibSize = BitConverter.ToInt32(bytes, 14);
        int width = BitConverter.ToInt32(bytes, 18);
        int rawHeight = BitConverter.ToInt32(bytes, 22);
        bool topDown = rawHeight < 0;
        int height = Mathf.Abs(rawHeight);
        short bpp = BitConverter.ToInt16(bytes, 28);
        int compression = BitConverter.ToInt32(bytes, 30);

        if (compression != 0 && compression != 3)
            throw new NotSupportedException($"Sýkýþtýrýlmýþ BMP desteklenmiyor (compression={compression}): {fileName}");

        // 1, 4 veya 8 bit paletli BMP desteði
        Color32[] palette = null;
        if (bpp <= 8)
        {
            int paletteOffset = 14 + dibSize;
            int colorsUsed = BitConverter.ToInt32(bytes, 46);
            int colorCount = colorsUsed > 0 ? colorsUsed : (1 << bpp);
            palette = new Color32[colorCount];
            for (int i = 0; i < colorCount; i++)
            {
                int p = paletteOffset + i * 4;
                palette[i] = new Color32(bytes[p + 2], bytes[p + 1], bytes[p], 255);
            }
        }

        int rowStride = ((width * bpp + 31) / 32) * 4;
        bool[,] fg = new bool[width, height];

        for (int r = 0; r < height; r++)
        {
            int y = topDown ? (height - 1 - r) : r;
            int rowStart = dataOffset + r * rowStride;

            for (int x = 0; x < width; x++)
            {
                float lum;
                if (bpp == 32)
                {
                    int p = rowStart + x * 4;
                    byte a = bytes[p + 3];
                    lum = (a < 128 && compression == 0 && bytes[p] == 0 && bytes[p + 1] == 0 && bytes[p + 2] == 0)
                        ? 255f
                        : (0.299f * bytes[p + 2] + 0.587f * bytes[p + 1] + 0.114f * bytes[p]);
                }
                else if (bpp == 24)
                {
                    int p = rowStart + x * 3;
                    lum = 0.299f * bytes[p + 2] + 0.587f * bytes[p + 1] + 0.114f * bytes[p];
                }
                else if (bpp == 8)
                {
                    Color32 c = palette[bytes[rowStart + x]];
                    lum = 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
                }
                else if (bpp == 4)
                {
                    byte b = bytes[rowStart + (x >> 1)];
                    int idx = ((x & 1) == 0) ? (b >> 4) : (b & 0x0F);
                    Color32 c = palette[idx];
                    lum = 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
                }
                else if (bpp == 1)
                {
                    byte b = bytes[rowStart + (x >> 3)];
                    int idx = (b >> (7 - (x & 7))) & 1;
                    Color32 c = palette[idx];
                    lum = 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
                }
                else
                {
                    throw new NotSupportedException($"Desteklenmeyen BMP bit derinliði: {bpp}");
                }

                fg[x, y] = lum < 128f;
            }
        }

        return new BinaryImageData { Width = width, Height = height, Foreground = fg, FileName = fileName };
    }
}