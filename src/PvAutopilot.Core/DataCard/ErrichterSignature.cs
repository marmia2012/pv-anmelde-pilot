using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PvAutopilot.Core.DataCard;

public enum SignatureImageFormat { Png, Jpeg }

/// <summary>Unterschrift des Errichters als Bild. Personenbezogen: nie loggen.</summary>
public sealed record SignatureImage(byte[] Content, SignatureImageFormat Format)
{
    public override string ToString() => $"{nameof(SignatureImage)}({Format}, {Content.Length} Bytes)";
}

/// <summary>
/// Unterschriftsbild des Errichters aus <c>Errichter__UnterschriftBildPfad</c> (Datei, z. B. auf dem Railway-Volume) oder
/// <c>Errichter__UnterschriftBildBase64</c> (Umgebungsvariable); die Datei hat Vorrang. Nie im Repo. Fehlt das Bild oder ist es
/// nicht lesbar, ist <see cref="Image"/> <c>null</c>: Die Unterschriftsfelder bleiben leer, es gibt keinen Fehler.
/// Das Ergebnis wird einmal ermittelt und gemerkt; Log und <see cref="Problem"/> enthalten nie Pfad oder Inhalt.
/// </summary>
public sealed class ErrichterSignature(IOptions<ErrichterOptions> options, ILogger<ErrichterSignature> logger)
{
    private readonly Lazy<(SignatureImage? Image, string? Problem)> _loaded = new(() => Load(options.Value, logger));

    public SignatureImage? Image => _loaded.Value.Image;

    /// <summary>Grund, warum kein Bild geladen wurde (<c>null</c>, wenn geladen oder nichts konfiguriert).</summary>
    public string? Problem => _loaded.Value.Problem;

    /// <summary>Ist überhaupt ein Bild konfiguriert (Pfad oder Base64)?</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(options.Value.UnterschriftBildPfad) || !string.IsNullOrWhiteSpace(options.Value.UnterschriftBildBase64);

    private static (SignatureImage?, string?) Load(ErrichterOptions o, ILogger logger)
    {
        byte[] bytes;
        if (!string.IsNullOrWhiteSpace(o.UnterschriftBildPfad))
        {
            try
            {
                bytes = File.ReadAllBytes(o.UnterschriftBildPfad.Trim());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return Fail("Errichter:UnterschriftBildPfad: Datei nicht lesbar", logger);
            }
        }
        else if (!string.IsNullOrWhiteSpace(o.UnterschriftBildBase64))
        {
            try
            {
                bytes = Convert.FromBase64String(o.UnterschriftBildBase64.Trim());
            }
            catch (FormatException)
            {
                return Fail("Errichter:UnterschriftBildBase64: kein gültiges Base64", logger);
            }
        }
        else
        {
            return (null, null);
        }

        if (Detect(bytes) is not { } format)
            return Fail("Errichter-Unterschrift: weder PNG noch JPEG", logger);
        return (new SignatureImage(bytes, format), null);
    }

    private static (SignatureImage?, string?) Fail(string problem, ILogger logger)
    {
        logger.LogWarning("{Problem}: Unterschriftsfelder bleiben leer", problem);
        return (null, problem);
    }

    /// <summary>Format an den Dateikopf (Magic Bytes), nicht an der Endung.</summary>
    internal static SignatureImageFormat? Detect(byte[] bytes)
    {
        if (bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
            return SignatureImageFormat.Png;
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return SignatureImageFormat.Jpeg;
        return null;
    }
}
