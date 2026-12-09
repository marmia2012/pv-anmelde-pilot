using System.Text.Json.Nodes;

namespace PvAutopilot.Ai.OpenAi;

/// <summary>Festes JSON-Schema (Structured Outputs, strict) und Prompt für das Auslesen der Datenblätter.</summary>
internal static class DatasheetSchema
{
    public const string Name = "datasheet_values";

    public static readonly string[] Properties =
    [
        "scheinleistung_kva", "wirkleistung_kw", "bemessungsstrom_a", "verschiebungsfaktor", "phasen", "u_groesser_v",
        "nutzbare_kapazitaet_kwh", "kopplung", "inselnetzfaehig", "umrichter_hersteller", "umrichter_typ",
    ];

    /// <summary>Strict-Modus: alle Eigenschaften sind Pflicht, „nicht angegeben“ ist <c>null</c>; keine weiteren Eigenschaften.</summary>
    public static JsonObject Create()
    {
        static JsonObject Nullable(string type, string description) =>
            new() { ["type"] = new JsonArray(type, "null"), ["description"] = description };

        var kopplung = Nullable("string", "Kopplung des Speichers an die PV-Anlage: AC oder DC; null, wenn nicht angegeben.");
        kopplung["enum"] = new JsonArray("AC", "DC", null);

        var properties = new JsonObject
        {
            ["scheinleistung_kva"] = Nullable("number", "Maximale AC-Scheinleistung in kVA (Wechselrichter bzw. Umrichter des Speichers)."),
            ["wirkleistung_kw"] = Nullable("number", "Maximale AC-Wirkleistung in kW (Nennleistung AC)."),
            ["bemessungsstrom_a"] = Nullable("number", "AC-Bemessungsstrom (Nennstrom) in Ampere, je Phase."),
            ["verschiebungsfaktor"] = Nullable("number", "Kleinster einstellbarer Verschiebungsfaktor cos phi (z. B. 0.8)."),
            ["phasen"] = Nullable("integer", "Anzahl der Phasen des AC-Anschlusses (1 oder 3)."),
            ["u_groesser_v"] = Nullable("number", "Eingestellter Wert des Spannungssteigerungsschutzes U> in Volt, nur wenn angegeben."),
            ["nutzbare_kapazitaet_kwh"] = Nullable("number", "Nutzbare Speicherkapazität in kWh (nur Speicher)."),
            ["kopplung"] = kopplung,
            ["inselnetzfaehig"] = Nullable("boolean", "Ob das System Inselnetz-/Notstrom-/Ersatzstrombetrieb unterstützt (nur Speicher)."),
            ["umrichter_hersteller"] = Nullable("string", "Hersteller des Umrichters/Wechselrichters des Speichersystems (nur Speicher)."),
            ["umrichter_typ"] = Nullable("string", "Typbezeichnung des Umrichters/Wechselrichters des Speichersystems (nur Speicher)."),
        };

        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray(Properties.Select(p => (JsonNode?)p).ToArray()),
            ["additionalProperties"] = false,
        };
    }

    public const string Instructions =
        """
        Du liest das Datenblatt eines Geräts für die Netzanmeldung einer Photovoltaikanlage und gibst technische Werte als JSON aus.
        Regeln:
        - Verwende ausschließlich Angaben, die im Dokument stehen. Schätze nichts, leite nichts aus Erfahrung ab.
        - Ist ein Wert nicht angegeben oder nicht eindeutig, gib null zurück.
        - Rechne nur Einheiten um (z. B. W in kW, VA in kVA), sonst nichts.
        - Enthält das Dokument mehrere Gerätevarianten, nimm nur die Spalte oder Zeile, die zum genannten Modell passt; passt keine eindeutig, gib null zurück.
        - Alle Leistungs-, Strom- und Phasenwerte gelten für den AC-Netzanschluss, nicht für DC-Eingänge.
        - Bei Speichern gehören Scheinleistung, Wirkleistung, Bemessungsstrom, Verschiebungsfaktor und Phasen zum Umrichter des Speichersystems.
        - Gib keine Wechselrichterwerte als Speicherwerte aus und umgekehrt, wenn das Gerät nur eines von beiden ist: Felder, die nicht zur Geräteart passen, sind null.
        - Ist die Geräteart „Hybridgerät“ (Wechselrichter mit integriertem Batteriespeicher), sind alle Felder relevant: Lies Wechselrichter- und Speicherwerte; Leistungs-, Strom- und Phasenwerte gelten für den gemeinsamen AC-Anschluss, Umrichter Hersteller/Typ ist das Gerät selbst, sofern nicht anders angegeben.
        """;
}
