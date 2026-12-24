using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

public class ReportItemData
{
    public int Index;
    public string FileName;
    public bool Succeeded;
    public string ErrorMessage;

    public int ImageWidth;
    public int ImageHeight;
    public int RawBoundaryPoints;
    public int OuterContourCount;
    public int HoleContourCount;
    public int BezierSegmentCount;
    public int UniqueControlPoints;
    public int MeshVertexCount;
    public int MeshTriangleCount;
    public float MaxCurveErrorPx;
    public float MeanCurveErrorPx;

    public string MethodName;
    public string MethodReason;
    public string Assumptions;

    public int IntersectionCount;
    public int UnionCount;
    public float IoU;

    public byte[] InputPng;
    public int InputW, InputH;
    public byte[] ContoursPng;
    public int ContoursW, ContoursH;
    public byte[] BezierPng;
    public int BezierW, BezierH;
    public byte[] WireframePng;
    public int WireW, WireH;
    public byte[] FrontPng;
    public int FrontW, FrontH;
    public byte[] SidePng;
    public int SideW, SideH;
    public byte[] IsoPng;
    public int IsoW, IsoH;
    public byte[] ProjectionPng;
    public int ProjW, ProjH;
    public byte[] OverlapPng;
    public int OverlapW, OverlapH;
}

public static class DocxReportWriter
{
    private const string WNs = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string RNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string WpNs = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private const string ANs = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string PicNs = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private const string RelPkgNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string CtNs = "http://schemas.openxmlformats.org/package/2006/content-types";

    private const int CmToEmu = 360000;
    private const int ContentWidthTwips = 10206; // A4 (21 cm) - 2 x 1.5 cm kenar boþluðu

    private struct MediaEntry
    {
        public string RelId;
        public string PathInZip;
        public byte[] Data;
    }

    public static void WriteReport(string outputPath, List<ReportItemData> items, string inputFolder)
    {
        string dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        List<MediaEntry> media = new List<MediaEntry>();
        int nextImgIdx = 1;
        int nextDocPrId = 1;

        string RegisterImage(byte[] png)
        {
            if (png == null || png.Length == 0) return null;
            string rId = "rId" + (nextImgIdx + 1); // rId1 = styles.xml
            string zipPath = "word/media/img_" + nextImgIdx.ToString("D3") + ".png";
            media.Add(new MediaEntry { RelId = rId, PathInZip = zipPath, Data = png });
            nextImgIdx++;
            return rId;
        }

        StringBuilder body = new StringBuilder(65536);

        // Kapak / Baþlýk bölümü
        AppendParagraph(body, "BÝL301S Bilgisayar Grafik Programlamaya Giriþ", true, false, 16, "1B3A5C", "center", 60, 40);
        AppendParagraph(body, "2D Ýkili Görüntülerden Parametrik Eðrilerle 3D Nesne Modellemesi — Sonuç Raporu", true, false, 13, "2B5B84", "center", 0, 120);
        AppendParagraph(body, "Tarih: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm") + "  |  Kaynak Klasör: " + inputFolder, false, false, 9, "555555", "center", 0, 180);

        float sumIoU = 0f;
        int failedCount = 0;
        List<ReportItemData> failedItems = new List<ReportItemData>();

        foreach (var item in items)
        {
            if (!item.Succeeded)
            {
                failedCount++;
                failedItems.Add(item);
            }
            else
            {
                sumIoU += item.IoU;
            }
        }
        float avgIoU = items.Count > 0 ? sumIoU / items.Count : 0f;

        AppendParagraph(body,
            $"Toplam Dosya: {items.Count}  |  Baþarýlý: {items.Count - failedCount}  |  " +
            $"Ýþlenemeyen: {failedCount}  |  Ortalama IoU: {avgIoU:F4}",
            true, false, 10, "1F2937", "center", 40, 220);

        // Her nesne için ayrý bölüm
        foreach (var item in items)
        {
            AppendParagraph(body, $"Örnek {item.Index}: {item.FileName}", true, false, 13, "1B3A5C", "left", 200, 80, keepNext: true);

            if (!item.Succeeded)
            {
                AppendParagraph(body,
                    $"Durum: Ýþlenemedi (IoU = 0.0000). Sebep: {item.ErrorMessage}",
                    true, false, 10, "B91C1C", "left", 20, 140);
                continue;
            }

            // Bilgi tablosu
            AppendInfoTable(body, new[]
            {
                new[] { "Dosya Adý", item.FileName, "Çözünürlük", $"{item.ImageWidth} x {item.ImageHeight} px" },
                new[] { "Yüzey Yöntemi", item.MethodName, "Dýþ / Ýç Sýnýr", $"{item.OuterContourCount} dýþ, {item.HoleContourCount} iç boþluk" },
                new[] { "Ham Sýnýr Pikseli", $"{item.RawBoundaryPoints} px", "Bézier Segment", $"{item.BezierSegmentCount} (kübik)" },
                new[] { "Kontrol Noktasý (3×S)", $"{item.UniqueControlPoints}", "Eðri Hata (Maks / Ort)", $"{item.MaxCurveErrorPx:F2} / {item.MeanCurveErrorPx:F2} px" },
                new[] { "Að Köþe / Üçgen", $"{item.MeshVertexCount} köþe / {item.MeshTriangleCount} üçgen", "IoU (Kesiþim / Birleþim)", $"{item.IoU:F4} ({item.IntersectionCount} / {item.UnionCount})" }
            });

            AppendParagraph(body, "Yöntem Seçim Gerekçesi: " + item.MethodReason, false, false, 9, "222222", "left", 60, 30);
            AppendParagraph(body, "Geometrik Varsayýmlar: " + item.Assumptions, false, true, 9, "444444", "left", 0, 90);

            // Satýr 1: Giriþ | Sýnýrlar | Bézier ve Kontrol Noktalarý
            AppendImageRow(body, new[]
            {
                MakeCell("Giriþ Görüntüsü", RegisterImage(item.InputPng), item.InputW, item.InputH, 5.4f, 4.6f),
                MakeCell("Dýþ ve Ýç Sýnýrlar", RegisterImage(item.ContoursPng), item.ContoursW, item.ContoursH, 5.4f, 4.6f),
                MakeCell($"Bézier Eðrisi ({item.UniqueControlPoints} kontrol noktasý)", RegisterImage(item.BezierPng), item.BezierW, item.BezierH, 5.4f, 4.6f)
            }, ref nextDocPrId);

            // Satýr 2: Tel Kafes | Ön (Referans) Phong | Yan Phong | Çapraz Phong
            AppendImageRow(body, new[]
            {
                MakeCell($"Tel Kafes ({item.MeshTriangleCount} üçgen)", RegisterImage(item.WireframePng), item.WireW, item.WireH, 4.1f, 3.3f),
                MakeCell("Referans Açý (Phong)", RegisterImage(item.FrontPng), item.FrontW, item.FrontH, 4.1f, 3.3f),
                MakeCell("Yan Açý (Phong)", RegisterImage(item.SidePng), item.SideW, item.SideH, 4.1f, 3.3f),
                MakeCell("Çapraz Açý (Phong)", RegisterImage(item.IsoPng), item.IsoW, item.IsoH, 4.1f, 3.3f)
            }, ref nextDocPrId);

            // Satýr 3: Referans | Ýzdüþüm | Renkli Örtüþme
            AppendImageRow(body, new[]
            {
                MakeCell("Referans Maske (A)", RegisterImage(item.InputPng), item.InputW, item.InputH, 5.4f, 4.6f),
                MakeCell("Ortografik Ýzdüþüm (B)", RegisterImage(item.ProjectionPng), item.ProjW, item.ProjH, 5.4f, 4.6f),
                MakeCell($"Örtüþme — IoU = {item.IoU:F4} (Yeþil: ortak, Kýrmýzý: fark)", RegisterImage(item.OverlapPng), item.OverlapW, item.OverlapH, 5.4f, 4.6f)
            }, ref nextDocPrId);

            AppendParagraph(body, "", false, false, 6, "000000", "left", 0, 120);
        }

        // Özet tablo bölümü (yeni sayfadan baþlasýn)
        AppendPageBreak(body);
        AppendParagraph(body, "Genel Özet Tablosu", true, false, 14, "1B3A5C", "left", 40, 120, keepNext: true);

        AppendSummaryTable(body, items, avgIoU);

        AppendParagraph(body,
            $"Ortalama IoU Deðeri: {avgIoU:F4}",
            true, false, 10, "1B3A5C", "left", 140, 120);

        AppendParagraph(body, "Ýþlenemeyen Dosyalar", true, false, 11, "1B3A5C", "left", 120, 50, keepNext: true);
        if (failedItems.Count == 0)
        {
            AppendParagraph(body, "Klasördeki tüm desteklenen görüntüler baþarýyla iþlenmiþtir; iþlenemeyen dosya yoktur.", false, false, 10, "2E7D32", "left", 20, 80);
        }
        else
        {
            foreach (var f in failedItems)
                AppendParagraph(body, $"• {f.FileName}: {f.ErrorMessage} (IoU = 0.0000)", false, false, 10, "B91C1C", "left", 10, 30);
        }

        // A4 sayfa düzeni (sectPr)
        body.Append("<w:sectPr>");
        body.Append("<w:pgSz w:w=\"11906\" w:h=\"16838\"/>");
        body.Append("<w:pgMar w:top=\"850\" w:right=\"850\" w:bottom=\"850\" w:left=\"850\" w:header=\"400\" w:footer=\"400\" w:gutter=\"0\"/>");
        body.Append("</w:sectPr>");

        string documentXml = BuildDocumentXml(body.ToString());
        string contentTypesXml = BuildContentTypesXml();
        string rootRelsXml = BuildRootRelsXml();
        string docRelsXml = BuildDocumentRelsXml(media);
        string stylesXml = BuildStylesXml();

        Encoding utf8 = new UTF8Encoding(false);
        SimpleZipWriter zip = new SimpleZipWriter();
        zip.AddEntry("[Content_Types].xml", utf8.GetBytes(contentTypesXml));
        zip.AddEntry("_rels/.rels", utf8.GetBytes(rootRelsXml));
        zip.AddEntry("word/styles.xml", utf8.GetBytes(stylesXml));
        zip.AddEntry("word/_rels/document.xml.rels", utf8.GetBytes(docRelsXml));
        zip.AddEntry("word/document.xml", utf8.GetBytes(documentXml));
        foreach (var m in media)
            zip.AddEntry(m.PathInZip, m.Data);

        zip.Save(outputPath);
    }

    private struct ImgCell
    {
        public string Caption;
        public string RelId;
        public int PxW, PxH;
        public float MaxCmW, MaxCmH;
    }

    private static ImgCell MakeCell(string caption, string relId, int pxW, int pxH, float maxCmW, float maxCmH)
    {
        return new ImgCell { Caption = caption, RelId = relId, PxW = pxW, PxH = pxH, MaxCmW = maxCmW, MaxCmH = maxCmH };
    }

    private static void AppendImageRow(StringBuilder sb, ImgCell[] cells, ref int nextDocPrId)
    {
        int colCount = cells.Length;
        int colW = ContentWidthTwips / colCount;

        sb.Append("<w:tbl>");
        sb.Append("<w:tblPr>");
        sb.Append($"<w:tblW w:w=\"{ContentWidthTwips}\" w:type=\"dxa\"/>");
        sb.Append("<w:tblBorders>");
        sb.Append("<w:top w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"D0D7DE\"/>");
        sb.Append("<w:left w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"D0D7DE\"/>");
        sb.Append("<w:bottom w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"D0D7DE\"/>");
        sb.Append("<w:right w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"D0D7DE\"/>");
        sb.Append("<w:insideH w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"D0D7DE\"/>");
        sb.Append("<w:insideV w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"D0D7DE\"/>");
        sb.Append("</w:tblBorders>");
        sb.Append("<w:tblLayout w:type=\"fixed\"/>");
        sb.Append("<w:tblCellMar><w:top w:w=\"60\" w:type=\"dxa\"/><w:left w:w=\"60\" w:type=\"dxa\"/><w:bottom w:w=\"60\" w:type=\"dxa\"/><w:right w:w=\"60\" w:type=\"dxa\"/></w:tblCellMar>");
        sb.Append("</w:tblPr>");

        sb.Append("<w:tblGrid>");
        for (int i = 0; i < colCount; i++) sb.Append($"<w:gridCol w:w=\"{colW}\"/>");
        sb.Append("</w:tblGrid>");

        sb.Append("<w:tr>");
        for (int i = 0; i < colCount; i++)
        {
            ImgCell c = cells[i];
            sb.Append("<w:tc>");
            sb.Append($"<w:tcPr><w:tcW w:w=\"{colW}\" w:type=\"dxa\"/><w:vAlign w:val=\"center\"/></w:tcPr>");

            if (!string.IsNullOrEmpty(c.RelId) && c.PxW > 0 && c.PxH > 0)
            {
                float maxEmuW = c.MaxCmW * CmToEmu;
                float maxEmuH = c.MaxCmH * CmToEmu;
                float scale = Mathf.Min(maxEmuW / c.PxW, maxEmuH / c.PxH);
                long cx = Math.Max(10000L, (long)Mathf.Round(c.PxW * scale));
                long cy = Math.Max(10000L, (long)Mathf.Round(c.PxH * scale));
                int id = nextDocPrId++;

                sb.Append("<w:p><w:pPr><w:spacing w:before=\"20\" w:after=\"20\"/><w:jc w:val=\"center\"/></w:pPr><w:r><w:drawing>");
                sb.Append("<wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\">");
                sb.Append($"<wp:extent cx=\"{cx}\" cy=\"{cy}\"/>");
                sb.Append("<wp:effectExtent l=\"0\" t=\"0\" r=\"0\" b=\"0\"/>");
                sb.Append($"<wp:docPr id=\"{id}\" name=\"Resim {id}\"/>");
                sb.Append("<wp:cNvGraphicFramePr><a:graphicFrameLocks noChangeAspect=\"1\"/></wp:cNvGraphicFramePr>");
                sb.Append("<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\">");
                sb.Append("<pic:pic>");
                sb.Append($"<pic:nvPicPr><pic:cNvPr id=\"{id}\" name=\"img_{id}.png\"/><pic:cNvPicPr/></pic:nvPicPr>");
                sb.Append($"<pic:blipFill><a:blip r:embed=\"{c.RelId}\"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill>");
                sb.Append($"<pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{cx}\" cy=\"{cy}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></pic:spPr>");
                sb.Append("</pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>");
            }

            AppendParagraph(sb, c.Caption, false, false, 8, "334155", "center", 20, 20);
            sb.Append("</w:tc>");
        }
        sb.Append("</w:tr></w:tbl>");
        AppendParagraph(sb, "", false, false, 2, "000000", "left", 0, 50);
    }

    private static void AppendInfoTable(StringBuilder sb, string[][] rows)
    {
        int[] colWidths = { 2100, 3003, 2100, 3003 };
        sb.Append("<w:tbl><w:tblPr>");
        sb.Append($"<w:tblW w:w=\"{ContentWidthTwips}\" w:type=\"dxa\"/>");
        sb.Append("<w:tblBorders>");
        sb.Append("<w:top w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"CBD5E1\"/>");
        sb.Append("<w:left w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"CBD5E1\"/>");
        sb.Append("<w:bottom w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"CBD5E1\"/>");
        sb.Append("<w:right w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"CBD5E1\"/>");
        sb.Append("<w:insideH w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"E2E8F0\"/>");
        sb.Append("<w:insideV w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"E2E8F0\"/>");
        sb.Append("</w:tblBorders>");
        sb.Append("<w:tblLayout w:type=\"fixed\"/>");
        sb.Append("<w:tblCellMar><w:top w:w=\"45\" w:type=\"dxa\"/><w:left w:w=\"80\" w:type=\"dxa\"/><w:bottom w:w=\"45\" w:type=\"dxa\"/><w:right w:w=\"80\" w:type=\"dxa\"/></w:tblCellMar>");
        sb.Append("</w:tblPr><w:tblGrid>");
        foreach (int w in colWidths) sb.Append($"<w:gridCol w:w=\"{w}\"/>");
        sb.Append("</w:tblGrid>");

        foreach (var row in rows)
        {
            sb.Append("<w:tr>");
            for (int c = 0; c < 4; c++)
            {
                bool isLabel = (c == 0 || c == 2);
                string fill = isLabel ? "F1F5F9" : "FFFFFF";
                sb.Append($"<w:tc><w:tcPr><w:tcW w:w=\"{colWidths[c]}\" w:type=\"dxa\"/><w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{fill}\"/><w:vAlign w:val=\"center\"/></w:tcPr>");
                AppendParagraph(sb, row[c], isLabel, false, 9, isLabel ? "1E293B" : "0F172A", "left", 10, 10);
                sb.Append("</w:tc>");
            }
            sb.Append("</w:tr>");
        }
        sb.Append("</w:tbl>");
    }

    private static void AppendSummaryTable(StringBuilder sb, List<ReportItemData> items, float avgIoU)
    {
        int[] widths = { 2150, 2656, 1450, 1450, 1300, 1200 };
        string[] headers = { "Dosya Adý", "Yöntem", "Kontrol Noktasý", "Að Köþe", "Üçgen", "IoU" };

        sb.Append("<w:tbl><w:tblPr>");
        sb.Append($"<w:tblW w:w=\"{ContentWidthTwips}\" w:type=\"dxa\"/>");
        sb.Append("<w:tblBorders>");
        sb.Append("<w:top w:val=\"single\" w:sz=\"6\" w:space=\"0\" w:color=\"1B3A5C\"/>");
        sb.Append("<w:left w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"CBD5E1\"/>");
        sb.Append("<w:bottom w:val=\"single\" w:sz=\"6\" w:space=\"0\" w:color=\"1B3A5C\"/>");
        sb.Append("<w:right w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"CBD5E1\"/>");
        sb.Append("<w:insideH w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"E2E8F0\"/>");
        sb.Append("<w:insideV w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"E2E8F0\"/>");
        sb.Append("</w:tblBorders>");
        sb.Append("<w:tblLayout w:type=\"fixed\"/>");
        sb.Append("<w:tblCellMar><w:top w:w=\"60\" w:type=\"dxa\"/><w:left w:w=\"75\" w:type=\"dxa\"/><w:bottom w:w=\"60\" w:type=\"dxa\"/><w:right w:w=\"75\" w:type=\"dxa\"/></w:tblCellMar>");
        sb.Append("</w:tblPr><w:tblGrid>");
        foreach (int w in widths) sb.Append($"<w:gridCol w:w=\"{w}\"/>");
        sb.Append("</w:tblGrid>");

        // Baþlýk satýrý
        sb.Append("<w:tr>");
        for (int c = 0; c < headers.Length; c++)
        {
            sb.Append($"<w:tc><w:tcPr><w:tcW w:w=\"{widths[c]}\" w:type=\"dxa\"/><w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"1B3A5C\"/><w:vAlign w:val=\"center\"/></w:tcPr>");
            AppendParagraph(sb, headers[c], true, false, 9, "FFFFFF", c >= 2 ? "center" : "left", 15, 15);
            sb.Append("</w:tc>");
        }
        sb.Append("</w:tr>");

        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            string fill = (i % 2 == 1) ? "F8FAFC" : "FFFFFF";
            string[] cols = it.Succeeded
                ? new[] { it.FileName, it.MethodName, it.UniqueControlPoints.ToString(), it.MeshVertexCount.ToString(), it.MeshTriangleCount.ToString(), it.IoU.ToString("F4") }
                : new[] { it.FileName, "Ýþlenemedi", "-", "-", "-", "0.0000" };

            sb.Append("<w:tr>");
            for (int c = 0; c < cols.Length; c++)
            {
                string txtColor = !it.Succeeded ? "B91C1C" : "0F172A";
                sb.Append($"<w:tc><w:tcPr><w:tcW w:w=\"{widths[c]}\" w:type=\"dxa\"/><w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{fill}\"/><w:vAlign w:val=\"center\"/></w:tcPr>");
                AppendParagraph(sb, cols[c], false, false, 9, txtColor, c >= 2 ? "center" : "left", 15, 15);
                sb.Append("</w:tc>");
            }
            sb.Append("</w:tr>");
        }

        // Ortalama satýrý
        string[] avgCols = { "Ortalama", $"{items.Count} dosya", "-", "-", "-", avgIoU.ToString("F4") };
        sb.Append("<w:tr>");
        for (int c = 0; c < avgCols.Length; c++)
        {
            sb.Append($"<w:tc><w:tcPr><w:tcW w:w=\"{widths[c]}\" w:type=\"dxa\"/><w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"E2E8F0\"/><w:vAlign w:val=\"center\"/></w:tcPr>");
            AppendParagraph(sb, avgCols[c], true, false, 9, "1B3A5C", c >= 2 ? "center" : "left", 20, 20);
            sb.Append("</w:tc>");
        }
        sb.Append("</w:tr></w:tbl>");
    }

    private static void AppendParagraph(
        StringBuilder sb, string text, bool bold, bool italic, int sizePt, string hexColor,
        string align, int spaceBefore, int spaceAfter, bool keepNext = false)
    {
        int halfPts = sizePt * 2;
        sb.Append("<w:p><w:pPr>");
        if (keepNext) sb.Append("<w:keepNext/>");
        sb.Append($"<w:spacing w:before=\"{spaceBefore}\" w:after=\"{spaceAfter}\"/>");
        sb.Append($"<w:jc w:val=\"{align}\"/>");
        sb.Append("</w:pPr><w:r><w:rPr>");
        sb.Append("<w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\" w:cs=\"Calibri\"/>");
        if (bold) sb.Append("<w:b/>");
        if (italic) sb.Append("<w:i/>");
        sb.Append($"<w:color w:val=\"{hexColor}\"/>");
        sb.Append($"<w:sz w:val=\"{halfPts}\"/><w:szCs w:val=\"{halfPts}\"/>");
        sb.Append("</w:rPr>");
        sb.Append("<w:t xml:space=\"preserve\">");
        sb.Append(EscapeXml(text ?? ""));
        sb.Append("</w:t></w:r></w:p>");
    }

    private static void AppendPageBreak(StringBuilder sb)
    {
        sb.Append("<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>");
    }

    private static string BuildDocumentXml(string bodyContent)
    {
        return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
               $"<w:document xmlns:w=\"{WNs}\" xmlns:r=\"{RNs}\" xmlns:wp=\"{WpNs}\" xmlns:a=\"{ANs}\" xmlns:pic=\"{PicNs}\">" +
               $"<w:body>{bodyContent}</w:body></w:document>";
    }

    private static string BuildContentTypesXml()
    {
        return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
               $"<Types xmlns=\"{CtNs}\">" +
               "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
               "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
               "<Default Extension=\"png\" ContentType=\"image/png\"/>" +
               "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
               "<Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/>" +
               "</Types>";
    }

    private static string BuildRootRelsXml()
    {
        return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
               $"<Relationships xmlns=\"{RelPkgNs}\">" +
               $"<Relationship Id=\"rId1\" Type=\"{RNs}/officeDocument\" Target=\"word/document.xml\"/>" +
               "</Relationships>";
    }

    private static string BuildDocumentRelsXml(List<MediaEntry> media)
    {
        StringBuilder sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
        sb.Append($"<Relationships xmlns=\"{RelPkgNs}\">");
        sb.Append($"<Relationship Id=\"rId1\" Type=\"{RNs}/styles\" Target=\"styles.xml\"/>");
        foreach (var m in media)
        {
            string target = m.PathInZip.StartsWith("word/") ? m.PathInZip.Substring(5) : m.PathInZip;
            sb.Append($"<Relationship Id=\"{m.RelId}\" Type=\"{RNs}/image\" Target=\"{EscapeXml(target)}\"/>");
        }
        sb.Append("</Relationships>");
        return sb.ToString();
    }

    private static string BuildStylesXml()
    {
        return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
               $"<w:styles xmlns:w=\"{WNs}\">" +
               "<w:docDefaults><w:rPrDefault><w:rPr>" +
               "<w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\" w:cs=\"Calibri\"/>" +
               "<w:sz w:val=\"20\"/><w:szCs w:val=\"20\"/>" +
               "</w:rPr></w:rPrDefault></w:docDefaults>" +
               "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>" +
               "</w:styles>";
    }

    private static string EscapeXml(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        StringBuilder sb = new StringBuilder(s.Length + 8);
        foreach (char ch in s)
        {
            if (ch == '&') sb.Append("&amp;");
            else if (ch == '<') sb.Append("&lt;");
            else if (ch == '>') sb.Append("&gt;");
            else if (ch == '"') sb.Append("&quot;");
            else if (ch == '\'') sb.Append("&apos;");
            else if (ch == '\n' || ch == '\r' || ch == '\t' || ch >= 0x20) sb.Append(ch);
        }
        return sb.ToString();
    }

    // Baðýmlýlýksýz ZIP (STORE - sýkýþtýrmasýz, CRC32) yazýcý
    private class SimpleZipWriter
    {
        private class Entry
        {
            public byte[] NameBytes;
            public byte[] Data;
            public uint Crc;
            public uint Offset;
        }

        private readonly List<Entry> _entries = new List<Entry>();
        private static readonly uint[] CrcTable = BuildCrcTable();

        public void AddEntry(string path, byte[] data)
        {
            byte[] buf = data ?? Array.Empty<byte>();
            _entries.Add(new Entry
            {
                NameBytes = Encoding.UTF8.GetBytes(path.Replace('\\', '/')),
                Data = buf,
                Crc = ComputeCrc32(buf)
            });
        }

        public void Save(string filePath)
        {
            DateTime now = DateTime.Now;
            ushort dosDate = (ushort)(((Math.Max(1980, now.Year) - 1980) << 9) | (now.Month << 5) | now.Day);
            ushort dosTime = (ushort)((now.Hour << 11) | (now.Minute << 5) | (now.Second / 2));

            using (FileStream fs = new FileStream(filePath, FileMode.Create, FileAccess.Write))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    Entry e = _entries[i];
                    e.Offset = (uint)fs.Position;

                    bw.Write(0x04034b50u); // Local file header signature
                    bw.Write((ushort)20);  // Version needed
                    bw.Write((ushort)0x0800); // UTF-8 flag
                    bw.Write((ushort)0);   // STORE (no compression)
                    bw.Write(dosTime);
                    bw.Write(dosDate);
                    bw.Write(e.Crc);
                    bw.Write((uint)e.Data.Length);
                    bw.Write((uint)e.Data.Length);
                    bw.Write((ushort)e.NameBytes.Length);
                    bw.Write((ushort)0);   // Extra length
                    bw.Write(e.NameBytes);
                    bw.Write(e.Data);
                }

                uint cdStart = (uint)fs.Position;
                for (int i = 0; i < _entries.Count; i++)
                {
                    Entry e = _entries[i];
                    bw.Write(0x02014b50u); // Central directory signature
                    bw.Write((ushort)20);  // Version made by
                    bw.Write((ushort)20);  // Version needed
                    bw.Write((ushort)0x0800); // UTF-8 flag
                    bw.Write((ushort)0);   // STORE
                    bw.Write(dosTime);
                    bw.Write(dosDate);
                    bw.Write(e.Crc);
                    bw.Write((uint)e.Data.Length);
                    bw.Write((uint)e.Data.Length);
                    bw.Write((ushort)e.NameBytes.Length);
                    bw.Write((ushort)0);   // Extra length
                    bw.Write((ushort)0);   // Comment length
                    bw.Write((ushort)0);   // Disk number
                    bw.Write((ushort)0);   // Internal attr
                    bw.Write(0u);          // External attr
                    bw.Write(e.Offset);
                    bw.Write(e.NameBytes);
                }

                uint cdSize = (uint)fs.Position - cdStart;
                bw.Write(0x06054b50u); // End of central directory
                bw.Write((ushort)0);
                bw.Write((ushort)0);
                bw.Write((ushort)_entries.Count);
                bw.Write((ushort)_entries.Count);
                bw.Write(cdSize);
                bw.Write(cdStart);
                bw.Write((ushort)0);   // Comment length
            }
        }

        private static uint[] BuildCrcTable()
        {
            uint[] table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int j = 0; j < 8; j++)
                    c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
                table[i] = c;
            }
            return table;
        }

        private static uint ComputeCrc32(byte[] data)
        {
            uint crc = 0xFFFFFFFFu;
            for (int i = 0; i < data.Length; i++)
                crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            return crc ^ 0xFFFFFFFFu;
        }
    }
}