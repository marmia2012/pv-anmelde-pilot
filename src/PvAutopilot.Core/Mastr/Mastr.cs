using PvAutopilot.Core.Processes;

namespace PvAutopilot.Core.Mastr;

/// <param name="Credentials">Der Login; <c>null</c>, wenn er fehlt.</param>
/// <param name="Problem">Grund ohne personenbezogene Daten, warum kein Login gelesen werden konnte; <c>null</c> = kein besonderer Grund (Werte leer).</param>
public sealed record MastrCredentialLookup(MastrCredentials? Credentials, string? Problem);

/// <summary>Registrierung von Anlage und Speicher im Marktstammdatenregister.</summary>
public interface IMastrRegistrar
{
    Task<MastrRegistration> RegisterAsync(AnmeldeProcess process, MastrCredentials credentials, CancellationToken ct);
}

/// <summary>Kundenlogin für das MaStR-Webportal.</summary>
public interface IMastrCredentialStore
{
    /// <returns><c>null</c>, wenn Benutzername oder Passwort fehlen.</returns>
    Task<MastrCredentials?> GetAsync(string crmProjectId, CancellationToken ct);

    /// <summary>
    /// Wie <see cref="GetAsync"/>, nennt aber den Grund, wenn kein Login gelesen werden konnte (z. B. kein oder mehrere
    /// verknüpfte Deals), für die Aufgabe an den Menschen. Default: ohne Grund.
    /// </summary>
    async Task<MastrCredentialLookup> LookupAsync(string crmProjectId, CancellationToken ct) =>
        new(await GetAsync(crmProjectId, ct), null);

    /// <summary>
    /// Wird nach erfolgreicher Registrierung aufgerufen (idempotent). Ob tatsächlich gelöscht wird, entscheidet die
    /// Implementierung: der HubSpot-Adapter löscht derzeit bewusst nicht (docs/konzept/hubspot-adapter.md).
    /// </summary>
    Task DeleteAsync(string crmProjectId, CancellationToken ct);
}

public sealed record MastrRegistration(string? AnlagenMastrNummer, string? SpeicherMastrNummer)
{
    /// <summary>
    /// Kodiert beide Nummern für <see cref="Submission.SubmissionRecord.ExternalReference"/>, damit sie nach
    /// einem Abbruch aus dem Ledger wiederhergestellt werden: <c>anlage=SEE…;speicher=SSE…</c>.
    /// Fehlende Teile entfallen; MaStR-Nummern enthalten weder <c>;</c> noch <c>=</c>.
    /// </summary>
    public string ToReference() => string.Join(';',
        new[] { ("anlage", AnlagenMastrNummer), ("speicher", SpeicherMastrNummer) }
            .Where(p => !string.IsNullOrWhiteSpace(p.Item2))
            .Select(p => $"{p.Item1}={p.Item2}"));

    public static MastrRegistration FromReference(string? reference)
    {
        var parts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in (reference ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Split('=', 2) is [var name, var value] && value.Length > 0)
                parts[name.Trim()] = value.Trim();
        }
        return new MastrRegistration(parts.GetValueOrDefault("anlage"), parts.GetValueOrDefault("speicher"));
    }
}

public sealed record MastrCredentials(string Username, string Password)
{
    public override string ToString() => "MastrCredentials { *** }";
}
