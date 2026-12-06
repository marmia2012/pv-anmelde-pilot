using PvAutopilot.Core.DataCard;

namespace PvAutopilot.Netzbetreiber.NetzeDuisburg.Channels;

/// <summary>
/// Alle Selektoren des PV-Anmeldeportals Netze Duisburg (SAP UI5) an einer Stelle.
/// <para>
/// TEMPORÄR: Die Klickstrecke ist noch nicht aufgenommen – alle Werte sind leer, bis Martins
/// <c>playwright codegen</c>-Skript vorliegt. Solange <see cref="IsComplete"/> <c>false</c> ist, überspringt der
/// Portal-Kanal den DryRun-Probelauf (Warnung im Log) und verweigert den Versand (<c>SubmissionNotSentException</c>).
/// </para>
/// </summary>
internal static class NetzeDuisburgSelectors
{
    public static class Login
    {
        public const string User = "";        // aus codegen-Skript
        public const string Password = "";    // aus codegen-Skript
        public const string Submit = "";      // aus codegen-Skript
        /// <summary>Element, das nur nach erfolgreichem Login sichtbar ist (z. B. Startseite/Kachel).</summary>
        public const string LoggedIn = "";    // aus codegen-Skript
    }

    public static class Antrag
    {
        /// <summary>Neuen Antrag anlegen.</summary>
        public const string Neu = "";               // aus codegen-Skript
        /// <summary>Auswahl „Netzanmeldung / Anmeldung Erzeugungsanlage &lt; 25 kWp“.</summary>
        public const string Netzanmeldung = "";     // aus codegen-Skript
        /// <summary>„Weiter“ zwischen den Seiten des Antrags.</summary>
        public const string Weiter = "";            // aus codegen-Skript
    }

    /// <summary>Eingabefelder je Portalseite; Zuordnung zur Datenkarte in docs/konzept/netze-duisburg-adapter.md.</summary>
    public static class Seiten
    {
        // aus codegen-Skript: je Seite die Felder (Anlagenbetreiber, Anlagenanschrift, Module, Wechselrichter,
        // Speicher, Zähler, Errichter …) als eigene Konstanten ergänzen und in IsComplete aufnehmen.
    }

    public static class Upload
    {
        /// <summary>Datei-Input für die erzeugten Formulare (E.1/E.2/E.3).</summary>
        public const string Formulare = "";   // aus codegen-Skript

        /// <summary>Datei-Input je Anhangsart; fehlt eine Art, geht sie über <see cref="Sonstige"/>.</summary>
        public static readonly IReadOnlyDictionary<DocumentKind, string> Anhaenge = new Dictionary<DocumentKind, string>
        {
            // aus codegen-Skript, z. B. [DocumentKind.Lageplan] = "…",
        };

        /// <summary>Datei-Input für Anhänge ohne eigenes Feld.</summary>
        public const string Sonstige = "";    // aus codegen-Skript
    }

    public static class Entwurf
    {
        /// <summary>„Entwurf speichern“; leer = Portal kann keine Entwürfe (beim codegen klären).</summary>
        public const string Speichern = "";   // aus codegen-Skript
        /// <summary>Anzeige der Entwurfsnummer nach dem Speichern; leer = keine Nummer.</summary>
        public const string Nummer = "";      // aus codegen-Skript
    }

    public static class Absenden
    {
        public const string Button = "";          // aus codegen-Skript
        /// <summary>Anzeige der Vorgangsnummer nach dem Absenden.</summary>
        public const string Vorgangsnummer = "";  // aus codegen-Skript
    }

    /// <summary>Pflichtselektoren: erst wenn alle gesetzt sind, gilt die Klickstrecke als aufgenommen.</summary>
    private static IEnumerable<string> Required =>
    [
        Login.User, Login.Password, Login.Submit, Login.LoggedIn,
        Antrag.Neu, Antrag.Netzanmeldung, Antrag.Weiter,
        Upload.Formulare, Upload.Sonstige,
        Absenden.Button, Absenden.Vorgangsnummer,
    ];

    /// <summary>
    /// <c>true</c>, sobald die Klickstrecke aus dem codegen-Skript übernommen ist. TEMPORÄR <c>false</c>.
    /// </summary>
    public static bool IsComplete => Required.All(s => !string.IsNullOrWhiteSpace(s));

    public static bool SupportsDraft => !string.IsNullOrWhiteSpace(Entwurf.Speichern);

    public static string UploadFor(DocumentKind? kind) =>
        kind is null ? Upload.Formulare
        : Upload.Anhaenge.TryGetValue(kind.Value, out var selector) ? selector
        : Upload.Sonstige;
}
