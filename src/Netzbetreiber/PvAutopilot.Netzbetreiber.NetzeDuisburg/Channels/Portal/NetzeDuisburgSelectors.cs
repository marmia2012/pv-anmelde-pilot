using Microsoft.Playwright;
using PvAutopilot.Core.DataCard;
using PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms;

namespace PvAutopilot.Netzbetreiber.NetzeDuisburg.Channels;

/// <summary>
/// Ein Element im Portal: Rolle + Name (<c>GetByRole</c>), Text (<c>GetByText</c>) oder CSS. <see cref="None"/> =
/// noch nicht aufgenommen (Platzhalter bis zur Nachaufnahme).
/// </summary>
internal sealed record PortalLocator
{
    private PortalLocator() { }

    public AriaRole? Role { get; private init; }
    public string? Name { get; private init; }
    public string? Text { get; private init; }
    public string? Css { get; private init; }
    public bool Exact { get; private init; }

    /// <summary>Noch nicht aufgenommen.</summary>
    public static PortalLocator None { get; } = new();

    /// <param name="name"><c>null</c> = jedes Element der Rolle (z. B. der geöffnete Dialog).</param>
    public static PortalLocator ByRole(AriaRole role, string? name = null, bool exact = false) =>
        new() { Role = role, Name = name, Exact = exact };

    public static PortalLocator ByText(string text, bool exact = false) => new() { Text = text, Exact = exact };

    public static PortalLocator ByCss(string css) => new() { Css = css };

    public bool IsSet => Role is not null || !string.IsNullOrWhiteSpace(Text) || !string.IsNullOrWhiteSpace(Css);

    /// <summary>Löst den Selektor auf der ganzen Seite auf.</summary>
    public ILocator Resolve(IPage page)
    {
        EnsureSet();
        if (Role is { } role)
            return page.GetByRole(role, Name is null ? null : new PageGetByRoleOptions { Name = Name, Exact = Exact });
        if (!string.IsNullOrWhiteSpace(Text))
            return page.GetByText(Text, new PageGetByTextOptions { Exact = Exact });
        return page.Locator(Css!);
    }

    /// <summary>Löst den Selektor innerhalb eines Bereichs auf (z. B. im geöffneten Dialog).</summary>
    public ILocator Resolve(ILocator scope)
    {
        EnsureSet();
        if (Role is { } role)
            return scope.GetByRole(role, Name is null ? null : new LocatorGetByRoleOptions { Name = Name, Exact = Exact });
        if (!string.IsNullOrWhiteSpace(Text))
            return scope.GetByText(Text, new LocatorGetByTextOptions { Exact = Exact });
        return scope.Locator(Css!);
    }

    private void EnsureSet()
    {
        if (!IsSet)
            throw new InvalidOperationException("Portal Netze Duisburg: Selektor noch nicht aufgenommen.");
    }

    /// <summary>Selektoren sind keine personenbezogenen Daten, aber im Log reicht die Form.</summary>
    public override string ToString() =>
        Role is { } r ? $"Role:{r}" : !string.IsNullOrWhiteSpace(Text) ? "Text" : !string.IsNullOrWhiteSpace(Css) ? "Css" : "None";
}

/// <summary>
/// Alle Selektoren des PV-Anmeldeportals Netze Duisburg (SAP UI5) an einer Stelle. Quelle: Martins codegen-Aufzeichnung
/// <c>docs/context/netze-duisburg-formulare/AufzeichnungAnmeldungDuisburg.cs</c> (08.12.2026).
/// <para>
/// Generierte IDs (<c>__xmlview2--streetInput-inner</c>) werden über ihre Endung gesucht (<c>[id$='--streetInput-inner']</c>).
/// Was die Aufzeichnung nicht zeigt, ist <see cref="PortalLocator.None"/> bzw. ein leerer Optionstext (Kommentar
/// <c>// Nachaufnahme</c>): Absenden, Vorgangsnummer, Entwurfsnummer, Optionstexte, Upload-Zeilen außer E.1/E.2.
/// </para>
/// <para>
/// <see cref="CanRehearse"/>: Probelauf bis „Speichern &amp; beenden“ möglich. <see cref="CanSubmit"/>: zusätzlich Absenden,
/// Vorgangsnummer, alle Upload-Zeilen und alle Optionstexte – erst dann versendet der Portal-Kanal.
/// </para>
/// </summary>
internal static class NetzeDuisburgSelectors
{
    /// <summary>Timeout je Playwright-Aktion.</summary>
    public static readonly TimeSpan ActionTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Warten auf Ruhe im Netz (UI5-Busy-Indikator, Nachladen von Ort/Straße).</summary>
    public static readonly TimeSpan NetworkIdleTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Warten auf die Absenden-Schaltfläche, bevor feststeht, dass nicht geklickt wurde.</summary>
    public static readonly TimeSpan SubmitButtonTimeout = TimeSpan.FromSeconds(15);

    public static class Login
    {
        public static readonly PortalLocator User = PortalLocator.ByCss("[id$='--userName-inner']");
        public static readonly PortalLocator Password = PortalLocator.ByCss("[id$='--PasswordInput-inner']");
        public static readonly PortalLocator Submit = PortalLocator.ByRole(AriaRole.Button, "Anmeldung");

        /// <summary>Nur nach erfolgreichem Login sichtbar: die Kachel der Netzanmeldung.</summary>
        public static readonly PortalLocator LoggedIn = Antrag.Netzanmeldung;
    }

    public static class Antrag
    {
        /// <summary>Kachel „Anmeldung PV-Anlagen bis 25 kW“.</summary>
        public static readonly PortalLocator Netzanmeldung = PortalLocator.ByText("Anmeldung PV-Anlagen bis 25 kW", exact: true);

        /// <summary>„Weiter“ zwischen den Seiten des Antrags.</summary>
        public static readonly PortalLocator Weiter = PortalLocator.ByRole(AriaRole.Button, "Weiter");
    }

    /// <summary>Seite „Anlage“ (Adresse, Zähler, Einspeisung, Leistung, Messkonzept).</summary>
    public static class Anlage
    {
        public static readonly PortalLocator AdresseManuell = PortalLocator.ByRole(AriaRole.Radio, "Adresse manuell eingeben");
        public static readonly PortalLocator Zaehlernummer = PortalLocator.ByRole(AriaRole.Textbox, "Zählernummer");
        public static readonly PortalLocator Einspeisung = PortalLocator.ByRole(AriaRole.Combobox, "Einspeisung");
        public static readonly PortalLocator Erzeugungsleistung = PortalLocator.ByRole(AriaRole.Textbox, "Erzeugungsleistung in kW");
        public static readonly PortalLocator Messkonzept = PortalLocator.ByRole(AriaRole.Combobox, "Messkonzept");
    }

    /// <summary>
    /// Adressblock (Seite Anlage und Personen-Dialoge). Die Hausnummer hat in der Aufzeichnung nur eine generierte ID
    /// (<c>__input2</c>): Sie wird nach Tab aus der Straße in das fokussierte Feld getippt.
    /// </summary>
    public static class Adresse
    {
        public static readonly PortalLocator PlzOrt = PortalLocator.ByRole(AriaRole.Textbox, "PLZ / Ort");
        public static readonly PortalLocator Strasse = PortalLocator.ByCss("[id$='--streetInput-inner']");
    }

    /// <summary>Tabellen „Anschlussnehmer (Eigentümer)“, „Anlagenbetreiber“, „Anlagenerrichter“ mit Dialog „Bearbeiten“.</summary>
    public static class Personen
    {
        public static readonly PortalLocator AnschlussnehmerTabelle = PortalLocator.ByRole(AriaRole.Table, "Anschlussnehmer (Eigentümer)");
        public static readonly PortalLocator AnlagenbetreiberTabelle = PortalLocator.ByRole(AriaRole.Table, "Anlagenbetreiber");
        public static readonly PortalLocator ErrichterTabelle = PortalLocator.ByRole(AriaRole.Table, "Anlagenerrichter");

        /// <summary>Titel (Tooltip) der Schaltfläche in der Tabelle, die den Dialog öffnet.</summary>
        public const string BearbeitenTitel = "Bearbeiten";

        /// <summary>Der geöffnete Dialog; alle Felder darin werden nur im Dialog gesucht (Labels stehen mehrfach im DOM).</summary>
        public static readonly PortalLocator Dialog = PortalLocator.ByRole(AriaRole.Dialog);

        public static readonly PortalLocator Anrede = PortalLocator.ByRole(AriaRole.Combobox, "Anrede (Titel)");
        public static readonly PortalLocator Vorname = PortalLocator.ByRole(AriaRole.Textbox, "Vorname");
        public static readonly PortalLocator Nachname = PortalLocator.ByRole(AriaRole.Textbox, "Nachname");
        public static readonly PortalLocator Telefon = PortalLocator.ByRole(AriaRole.Textbox, "Telefonnummer");
        public static readonly PortalLocator Email = PortalLocator.ByRole(AriaRole.Textbox, "E-Mail");
        public static readonly PortalLocator Firma = PortalLocator.ByRole(AriaRole.Textbox, "Firma");
        public static readonly PortalLocator Rechtsform = PortalLocator.ByRole(AriaRole.Combobox, "Rechtsform");
        public static readonly PortalLocator Uebernehmen = PortalLocator.ByRole(AriaRole.Button, "Übernehmen");
    }

    /// <summary>
    /// Datei-Inputs der Upload-Seite. Aufgenommen sind nur die Zeilenindizes 1 = E.1 und 2 = E.2; alle anderen Zeilen
    /// sind Platzhalter, bis ihre Beschriftungen bekannt sind (danach Zeile über ihren Text suchen).
    /// </summary>
    public static class Upload
    {
        public static readonly IReadOnlyDictionary<NetzeDuisburgForm, PortalLocator> Formulare =
            new Dictionary<NetzeDuisburgForm, PortalLocator>
            {
                [NetzeDuisburgForm.E1] = PortalLocator.ByCss("[id$='-__table1-1-fu']"),
                [NetzeDuisburgForm.E2] = PortalLocator.ByCss("[id$='-__table1-2-fu']"),
                [NetzeDuisburgForm.E3] = PortalLocator.None, // Nachaufnahme
            };

        public static readonly IReadOnlyDictionary<DocumentKind, PortalLocator> Anhaenge =
            NetzeDuisburgAdapter.NetzanmeldungAttachments.ToDictionary(k => k, _ => PortalLocator.None); // Nachaufnahme
    }

    public static class Entwurf
    {
        /// <summary>„Speichern &amp; beenden“ auf der letzten Seite (nach „Weiter“ von der Upload-Seite).</summary>
        public static readonly PortalLocator Speichern = PortalLocator.ByRole(AriaRole.Button, "Speichern & beenden");

        /// <summary>Anzeige der Entwurfsnummer; nicht aufgenommen → Probelauf liefert <c>null</c>.</summary>
        public static readonly PortalLocator Nummer = PortalLocator.None; // Nachaufnahme
    }

    public static class Absenden
    {
        public static readonly PortalLocator Button = PortalLocator.None; // Nachaufnahme

        /// <summary>Anzeige der Vorgangsnummer nach dem Absenden.</summary>
        public static readonly PortalLocator Vorgangsnummer = PortalLocator.None; // Nachaufnahme
    }

    /// <summary>
    /// Optionstexte der Comboboxen (Rolle <c>Option</c>, exakter Name). Leer = noch nicht aufgenommen: Die Auswahl wird
    /// übersprungen (Debug-Log mit Feldname).
    /// </summary>
    public static class Optionen
    {
        public static readonly IReadOnlyDictionary<Einspeiseart, string> Einspeisung = new Dictionary<Einspeiseart, string>
        {
            [Einspeiseart.Teileinspeisung] = "", // Nachaufnahme
            [Einspeiseart.Volleinspeisung] = "", // Nachaufnahme
        };

        /// <summary>Katalognummer (<see cref="NetzeDuisburgMesskonzepte"/>) → Optionstext.</summary>
        public static readonly IReadOnlyDictionary<string, string> Messkonzept = new Dictionary<string, string>
        {
            [NetzeDuisburgMesskonzepte.Mk1] = "", // Nachaufnahme
            [NetzeDuisburgMesskonzepte.Mk2] = "", // Nachaufnahme
            [NetzeDuisburgMesskonzepte.Mk3] = "", // Nachaufnahme
            [NetzeDuisburgMesskonzepte.Mk8] = "", // Nachaufnahme
        };

        /// <summary>Anrede der Datenkarte (Groß/klein egal) → Optionstext. „Herr“ ist aufgenommen, „Frau“ analog.</summary>
        public static readonly IReadOnlyDictionary<string, string> Anrede = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Herr"] = "Herr",
            ["Frau"] = "Frau",
        };
    }

    /// <summary>Selektoren bis einschließlich Entwurf (Probelauf).</summary>
    private static IEnumerable<PortalLocator> RehearsalSelectors =>
    [
        Login.User, Login.Password, Login.Submit, Login.LoggedIn,
        Antrag.Netzanmeldung, Antrag.Weiter,
        Anlage.AdresseManuell, Anlage.Zaehlernummer, Anlage.Einspeisung, Anlage.Erzeugungsleistung, Anlage.Messkonzept,
        Adresse.PlzOrt, Adresse.Strasse,
        Personen.AnschlussnehmerTabelle, Personen.AnlagenbetreiberTabelle, Personen.ErrichterTabelle, Personen.Dialog,
        Personen.Anrede, Personen.Vorname, Personen.Nachname, Personen.Telefon, Personen.Email,
        Personen.Firma, Personen.Rechtsform, Personen.Uebernehmen,
        Entwurf.Speichern,
    ];

    /// <summary>Probelauf bis „Speichern &amp; beenden“ möglich (Absenden bleibt gesperrt).</summary>
    public static bool CanRehearse => RehearsalSelectors.All(s => s.IsSet);

    /// <summary>
    /// Versand möglich: <see cref="CanRehearse"/> plus Absenden, Vorgangsnummer, alle Upload-Zeilen und alle Optionstexte.
    /// TEMPORÄR <c>false</c> bis zur Nachaufnahme.
    /// </summary>
    public static bool CanSubmit =>
        CanRehearse
        && Absenden.Button.IsSet && Absenden.Vorgangsnummer.IsSet
        && Upload.Formulare.Values.All(s => s.IsSet) && Upload.Anhaenge.Values.All(s => s.IsSet)
        && Optionen.Einspeisung.Count == Enum.GetValues<Einspeiseart>().Length
        && Optionen.Einspeisung.Values.All(o => !string.IsNullOrWhiteSpace(o))
        && NetzeDuisburgMesskonzepte.Nummern.All(n => Optionen.Messkonzept.TryGetValue(n, out var o) && !string.IsNullOrWhiteSpace(o))
        && Optionen.Anrede.Values.All(o => !string.IsNullOrWhiteSpace(o));

    public static bool SupportsDraft => Entwurf.Speichern.IsSet;

    /// <summary>Datei-Input für ein Formular bzw. einen Anhang; <see cref="PortalLocator.None"/> = keine bekannte Zeile.</summary>
    public static PortalLocator UploadFor(NetzeDuisburgForm? form, DocumentKind? kind) =>
        form is { } f ? Upload.Formulare.GetValueOrDefault(f, PortalLocator.None)
        : kind is { } k ? Upload.Anhaenge.GetValueOrDefault(k, PortalLocator.None)
        : PortalLocator.None;
}
