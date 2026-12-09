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
/// Schneidet aus dem PDF-Export einer Checkliste die Seiten heraus, deren Text den Marker enthält. Text lesen mit PdfPig, Seiten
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
}
