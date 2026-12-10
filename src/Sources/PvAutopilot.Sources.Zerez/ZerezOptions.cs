namespace PvAutopilot.Sources.Zerez;

/// <summary>Einstellungen des ZEREZ-Lesers (öffentliches Register, kein Login).</summary>
public sealed class ZerezOptions
{
    public const string SectionName = "Zerez";

    /// <summary>Startseite des öffentlichen Registers (Single-Page-App); die Detailseite einer Einheit ist <c>/units/&lt;guid&gt;</c>.</summary>
    public Uri BaseUrl { get; set; } = new("https://www.zerez.net/");

    /// <summary>Höchstdauer je Warteschritt (Suchergebnis, Detailseite) in Sekunden.</summary>
    public int TimeoutSeconds { get; set; } = 30;
}
