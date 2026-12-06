namespace PvAutopilot.Ai.OpenAi;

public sealed class OpenAiOptions
{
    public const string SectionName = "OpenAI";

    /// <summary>API-Key (Account des Kunden), nur über Umgebungsvariable <c>OpenAI__ApiKey</c>. Leer = KI-Auslesen aus.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Modell der Responses API (z. B. ein Modell mit PDF-Eingabe und Structured Outputs). Kein Default: Pflicht, sobald ein Key gesetzt ist.</summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>Höchstdauer eines Aufrufs in Sekunden (PDF-Auslesen dauert länger als ein Chat).</summary>
    public int TimeoutSeconds { get; set; } = 120;

    public bool IsEnabled => !string.IsNullOrWhiteSpace(ApiKey);
}
