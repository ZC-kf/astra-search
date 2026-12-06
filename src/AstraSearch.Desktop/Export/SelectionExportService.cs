// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstraSearch.Core.Export;
using AstraSearch.Core.Session;
using AstraSearch.Desktop.Imaging;
using SkiaSharp;

namespace AstraSearch.Desktop.Export;

public static class SelectionExportService
{
    public static string Extension(SelectionExportFormat format) => format switch
    {
        SelectionExportFormat.Markdown => ".md",
        SelectionExportFormat.Docx => ".docx",
        SelectionExportFormat.Pdf => ".pdf",
        _ => ".txt"
    };

    public static string Filter(SelectionExportFormat format) => format switch
    {
        SelectionExportFormat.Markdown => "Markdown (*.md)|*.md",
        SelectionExportFormat.Docx => "Word 文档 (*.docx)|*.docx",
        SelectionExportFormat.Pdf => "PDF (*.pdf)|*.pdf",
        _ => "文本 (*.txt)|*.txt"
    };

    public static string FormatName(SelectionExportFormat format) => format switch
    {
        SelectionExportFormat.Markdown => "Markdown",
        SelectionExportFormat.Docx => "Word",
        SelectionExportFormat.Pdf => "PDF",
        _ => "TXT"
    };

    public static BitmapSource? FromCaptured(AstraSearch.Core.Model.CapturedImage? image) =>
        image is { IsEmpty: false } ? BitmapSourceFactory.FromCaptured(image) : null;

    public static BitmapSource? RenderAnswerImage(SelectionSession session, bool night)
    {
        var text = SelectionExportContent.AnswerText(session);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        const double width = 720;
        const double padding = 28;
        var background = night ? Color.FromRgb(0x17, 0x13, 0x1D) : Color.FromRgb(0xF9, 0xF5, 0xEC);
        var foreground = night ? Color.FromRgb(0xF7, 0xF2, 0xE8) : Color.FromRgb(0x14, 0x13, 0x11);
        var dim = night ? Color.FromRgb(0xA1, 0x98, 0x8B) : Color.FromRgb(0x6F, 0x6A, 0x60);
        var accent = night ? Color.FromRgb(0xE0, 0x60, 0x3F) : Color.FromRgb(0xC2, 0x45, 0x2D);
        var typeface = new Typeface(new FontFamily("Microsoft YaHei"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var titleFace = new Typeface(new FontFamily("Microsoft YaHei"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var title = new FormattedText("ASTRA / 答案", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            titleFace, 14, new SolidColorBrush(accent), 1.0);
        var body = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            typeface, 15, new SolidColorBrush(foreground), 1.0)
        {
            MaxTextWidth = width - padding * 2
        };
        var height = Math.Max(120, padding * 2 + title.Height + 14 + body.Height);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(background), null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x33, accent.R, accent.G, accent.B)), null,
                new Rect(padding, padding, 2, Math.Max(1, height - padding * 2)));
            dc.DrawText(title, new Point(padding + 12, padding));
            dc.DrawText(body, new Point(padding + 12, padding + title.Height + 14));
            dc.DrawText(new FormattedText("Astra Search · 本地选区", CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, typeface, 10, new SolidColorBrush(dim), 1.0),
                new Point(padding + 12, height - padding + 2));
        }

        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width), (int)Math.Ceiling(height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    public static void SaveImage(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    public static void SaveContent(SelectionSession session, SelectionExportContentKind kind,
        SelectionExportFormat format, string path)
    {
        var content = SelectionExportContent.Build(session, kind);
        switch (format)
        {
            case SelectionExportFormat.Docx:
                WriteDocx(path, content);
                break;
            case SelectionExportFormat.Pdf:
                WritePdf(path, content);
                break;
            case SelectionExportFormat.Markdown:
                File.WriteAllText(path, "# Astra Search\n\n" + content + "\n", new UTF8Encoding(false));
                break;
            default:
                File.WriteAllText(path, content + "\n", new UTF8Encoding(false));
                break;
        }
    }

    private static void WriteDocx(string path, string content)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        WriteEntry(zip, "[Content_Types].xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
            "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
            "</Types>");
        WriteEntry(zip, "_rels/.rels",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
            "</Relationships>");
        var paragraphs = new StringBuilder();
        foreach (var line in content.Replace("\r\n", "\n").Split('\n'))
        {
            paragraphs.Append("<w:p><w:r><w:t xml:space=\"preserve\">")
                .Append(EscapeXml(line))
                .Append("</w:t></w:r></w:p>");
        }

        WriteEntry(zip, "word/document.xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">" +
            "<w:body>" + paragraphs +
            "<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1134\" w:right=\"1134\" w:bottom=\"1134\" w:left=\"1134\"/></w:sectPr>" +
            "</w:body></w:document>");
    }

    private static void WriteEntry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content);
    }

    private static void WritePdf(string path, string content)
    {
        const float pageWidth = 595f;
        const float pageHeight = 842f;
        const float margin = 46f;
        const float lineHeight = 16f;

        using var document = SKDocument.CreatePdf(path);
        using var typeface = SKTypeface.FromFamilyName("Microsoft YaHei", SKFontStyle.Normal)
                             ?? SKTypeface.FromFamilyName("Arial")
                             ?? SKTypeface.Default;
        using var boldTypeface = SKTypeface.FromFamilyName("Microsoft YaHei", SKFontStyle.Bold)
                                 ?? typeface;
        using var bodyFont = new SKFont(typeface, 11f);
        using var titleFont = new SKFont(boldTypeface, 15f);
        using var footerFont = new SKFont(typeface, 8.5f);
        using var bodyPaint = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(0x14, 0x13, 0x11)
        };
        using var titlePaint = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(0xC2, 0x45, 0x2D)
        };
        using var footerPaint = new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(0x6F, 0x6A, 0x60)
        };

        var lines = WrapPdfLines(content, pageWidth - margin * 2, bodyFont);
        SKCanvas? canvas = null;
        var pageNumber = 0;
        var y = 0f;

        void NewPage()
        {
            if (canvas is not null)
            {
                DrawFooter(canvas, footerFont, footerPaint, pageNumber, pageWidth, pageHeight, margin);
                document.EndPage();
            }

            pageNumber++;
            canvas = document.BeginPage(pageWidth, pageHeight);
            y = margin + 16f;
            canvas.DrawText("ASTRA / 导出", margin, y, SKTextAlign.Left, titleFont, titlePaint);
            y += 24f;
        }

        NewPage();
        foreach (var line in lines)
        {
            if (y + lineHeight > pageHeight - margin - 18f)
            {
                NewPage();
            }

            if (line.Length > 0)
            {
                canvas!.DrawText(line, margin, y, SKTextAlign.Left, bodyFont, bodyPaint);
            }

            y += lineHeight;
        }

        if (canvas is not null)
        {
            DrawFooter(canvas, footerFont, footerPaint, pageNumber, pageWidth, pageHeight, margin);
            document.EndPage();
        }

        document.Close();
    }

    private static string EscapeXml(string text) => text
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal);

    private static List<string> WrapPdfLines(string content, float maxWidth, SKFont font)
    {
        var lines = new List<string>();
        foreach (var paragraph in content.Replace("\r\n", "\n", StringComparison.Ordinal)
                     .Replace('\r', '\n')
                     .Split('\n'))
        {
            if (paragraph.Length == 0)
            {
                lines.Add(string.Empty);
                continue;
            }

            var line = new System.Text.StringBuilder();
            foreach (var ch in paragraph)
            {
                line.Append(ch);
                if (line.Length <= 1 || font.MeasureText(line.ToString()) <= maxWidth)
                {
                    continue;
                }

                line.Length--;
                lines.Add(line.ToString());
                line.Clear();
                line.Append(ch);
            }

            if (line.Length > 0)
            {
                lines.Add(line.ToString());
            }
        }

        return lines;
    }

    private static void DrawFooter(
        SKCanvas canvas,
        SKFont font,
        SKPaint paint,
        int pageNumber,
        float pageWidth,
        float pageHeight,
        float margin)
    {
        var footer = $"Astra Search · 第 {pageNumber} 页";
        var width = font.MeasureText(footer);
        canvas.DrawText(footer, pageWidth - margin - width, pageHeight - margin + 14f, SKTextAlign.Left, font, paint);
    }


}
