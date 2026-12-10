using PdfSharp.Drawing;
using PdfSharp.Pdf.IO;
using PigDocument = UglyToad.PdfPig.PdfDocument;
using SharpDocument = PdfSharp.Pdf.PdfDocument;

namespace PvAutopilot.Sources.Reonic.Schaltplan;

public enum SchaltplanCutStatus
{
    Ok,

    /// <summary>Keine Seite enthält den Marker-Text.</summary>
    MarkerNotFound,

    /// <summary>Kein lesbares PDF (beschädigt, verschlüsselt, kein PDF).</summary>
    Unreadable,
}

/// <param name="Pages">Nummern (ab 1) der übernommenen Seiten.</param>
public sealed record SchaltplanCut(SchaltplanCutStatus Status, byte[]? Pdf, IReadOnlyList<int> Pages, int TotalPages);

/// <summary>
/// <see cref="Assemble"/>: setzt hochgeladene Schaltplan-Dateien zu einem PDF zusammen (Direktweg). <see cref="Cut"/>: schneidet aus dem
/// PDF-Export einer Checkliste die Seiten heraus, deren Text den Marker enthält (Rückfall). Text lesen mit PdfPig, Seiten
/// zusammensetzen mit PDFsharp. Vergleich ohne Leerraum und ohne Groß-/Kleinschreibung (PdfPig setzt zwischen Glyphen nicht immer
/// Leerzeichen). Seiten ohne Textebene (reiner Scan) erkennt der Marker nicht.
/// </summary>
public static class SchaltplanPdf
{
    public static SchaltplanCut Cut(byte[] pdf, string marker)
    {
        var needle = Normalize(marker);
        List<int> pages;
        int total;
        try
        {
            using var document = PigDocument.Open(pdf);
            total = document.NumberOfPages;
            pages = document.GetPages()
                .Where(page => Normalize(page.Text).Contains(needle, StringComparison.OrdinalIgnoreCase))
                .Select(page => page.Number)
                .ToList();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new SchaltplanCut(SchaltplanCutStatus.Unreadable, null, [], 0);
        }

        if (pages.Count == 0)
            return new SchaltplanCut(SchaltplanCutStatus.MarkerNotFound, null, [], total);

        try
        {
            using var input = PdfReader.Open(new MemoryStream(pdf, writable: false), PdfDocumentOpenMode.Import);
            using var output = new SharpDocument();
            foreach (var number in pages)
                output.AddPage(input.Pages[number - 1]);
            using var buffer = new MemoryStream();
            output.Save(buffer, closeStream: false);
            return new SchaltplanCut(SchaltplanCutStatus.Ok, buffer.ToArray(), pages, total);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new SchaltplanCut(SchaltplanCutStatus.Unreadable, null, [], total);
        }
    }

    private static string Normalize(string text) =>
        string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    /// <summary>
    /// Setzt die hochgeladenen Schaltplan-Dateien in Reihenfolge zu einem PDF zusammen: PDFs mit allen Seiten, Bilder je auf eine
    /// A4-Seite (Hoch- oder Querformat nach Bild, Rand 10 mm, Seitenverhältnis bleibt).
    /// </summary>
    public static SchaltplanAssembly Assemble(IReadOnlyList<(SchaltplanFileType Type, byte[] Content)> files)
    {
        using var output = new SharpDocument();
        foreach (var (type, content) in files)
        {
            if (type == SchaltplanFileType.Pdf)
            {
                try
                {
                    using var input = PdfReader.Open(new MemoryStream(content, writable: false), PdfDocumentOpenMode.Import);
                    foreach (var page in input.Pages)
                        output.AddPage(page);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    return new SchaltplanAssembly(SchaltplanAssemblyStatus.UnreadablePdf, null, 0);
                }
            }
            else if (!TryAddImage(output, content))
                return new SchaltplanAssembly(SchaltplanAssemblyStatus.UnsupportedImage, null, 0);
        }

        var pageCount = output.PageCount;
        using var buffer = new MemoryStream();
        output.Save(buffer, closeStream: false);
        return new SchaltplanAssembly(SchaltplanAssemblyStatus.Ok, buffer.ToArray(), pageCount);
    }

    private static bool TryAddImage(SharpDocument output, byte[] content)
    {
        XImage image;
        try
        {
            // PDFsharp liest den Puffer direkt (GetBuffer): MemoryStream muss ihn freigeben.
            image = XImage.FromStream(new MemoryStream(content, 0, content.Length, writable: false, publiclyVisible: true));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }

        using (image)
        {
            var page = output.AddPage();
            page.Size = PdfSharp.PageSize.A4;
            if (image.PixelWidth > image.PixelHeight)
                page.Orientation = PdfSharp.PageOrientation.Landscape;
            var margin = XUnit.FromMillimeter(10).Point;
            var maxWidth = page.Width.Point - 2 * margin;
            var maxHeight = page.Height.Point - 2 * margin;
            var scale = Math.Min(maxWidth / image.PixelWidth, maxHeight / image.PixelHeight);
            var width = image.PixelWidth * scale;
            var height = image.PixelHeight * scale;
            using var graphics = XGraphics.FromPdfPage(page);
            graphics.DrawImage(image, (page.Width.Point - width) / 2, (page.Height.Point - height) / 2, width, height);
        }
        return true;
    }
}

public enum SchaltplanAssemblyStatus
{
    Ok,

    /// <summary>Ein PDF-Anhang ist nicht lesbar (fachlich).</summary>
    UnreadablePdf,

    /// <summary>Ein Bild-Anhang hat ein Format, das PDFsharp nicht einbetten kann (z. B. HEIC/WebP) → Export als Rückfall.</summary>
    UnsupportedImage,
}

public sealed record SchaltplanAssembly(SchaltplanAssemblyStatus Status, byte[]? Pdf, int PageCount);
