namespace PvAutopilot.Sources.Reonic;

/// <summary>Feld der Reonic-Komponente, aus dem die ZEREZ-ID gelesen wird.</summary>
public enum ZerezIdField { ArticleNumber, Gtin, Description, TechnicalInfo }

/// <summary>
/// Quelle der ZEREZ-ID. Michael trägt die ID an der Reonic-Komponente ein; ein eigenes Feld gibt es dort nicht, deshalb legt
/// <see cref="Field"/> fest, welches Feld sie enthält (Katalogversion zuerst, bei <c>ArticleNumber</c> danach die Position der Variante).
/// </summary>
public sealed class ZerezIdOptions
{
    /// <summary><c>articleNumber</c> (Default), <c>gtin</c>, <c>description</c> oder <c>technicalInfo</c>.</summary>
    public ZerezIdField Field { get; set; } = ZerezIdField.ArticleNumber;

    /// <summary>
    /// Regulärer Ausdruck, der die ID aus dem Feld herauslöst (Gruppe <c>id</c>, sonst erste Gruppe, sonst der ganze Treffer).
    /// Leer = der ganze, getrimmte Feldwert ist die ID.
    /// </summary>
    public string? Pattern { get; set; }
}

public sealed class ReonicOptions
{
    public const string SectionName = "Reonic";

    public Uri BaseUrl { get; set; } = new("https://api.reonic.com/rest/v3/");

    /// <summary>v3-Key (<c>rnc_v3_…</c>), nur über Umgebungsvariable <c>Reonic__ApiKey</c>.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Reonic cacht GET-Antworten bis zu 1 h. Für Checklisten-Werte deshalb ohne Cache lesen
    /// (zählt gegen das kleinere „uncached“-Rate-Limit).
    /// </summary>
    public bool BypassCache { get; set; } = true;

    /// <summary>
    /// ID der Checklisten-Vorlage „Beratung“, aus der die Netzanmeldungsdaten gelesen werden
    /// (<c>GET /checklists/{projectId}/{checklistTemplateId}</c>; der Endpunkt je Phase ist bei Reonic veraltet). Pflicht.
    /// </summary>
    public string ChecklistTemplateId { get; set; } = string.Empty;

    /// <summary>Wo an der Reonic-Komponente die ZEREZ-ID (Einheiten-Code) eingetragen ist.</summary>
    public ZerezIdOptions ZerezId { get; set; } = new();

    /// <summary>
    /// Secret des Reonic-Webhooks (HMAC-SHA256, Header <c>X-Reonic-Signature</c>), nur über Umgebungsvariable
    /// <c>Reonic__WebhookSecret</c>. Leer = Webhook aus: <c>POST /webhooks/reonic</c> lehnt alles mit 401 ab.
    /// </summary>
    public string WebhookSecret { get; set; } = string.Empty;
}
