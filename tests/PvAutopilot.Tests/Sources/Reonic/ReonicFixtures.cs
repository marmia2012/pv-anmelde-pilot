namespace PvAutopilot.Tests.Sources.Reonic;

/// <summary>
/// API-Antworten nach dem Schema der Reonic-OpenAPI-Spezifikation v3 (inkl. Feldern, die der Adapter nicht liest).
/// Nur fiktive Daten.
/// </summary>
internal static class ReonicFixtures
{
    public const string ProjectId = "11111111-1111-4111-8111-111111111111";
    public const string VariantId = "22222222-2222-4222-8222-222222222222";

    public static string SignatureRequests(string status = "signed", string? variantId = VariantId) => $$"""
        { "data": [ { "id": "sig-1", "status": "{{status}}", "signedVariantId": {{Json(variantId)}}, "signedPdfUrl": null, "signedAt": "2026-11-09T10:00:00Z" } ] }
        """;

    public static string Project(string? primaryVariantId = VariantId, string? meterNumber = " 1ESY0000000099 ") => $$"""
        {
          "id": "{{ProjectId}}",
          "name": "Testprojekt",
          "stage": "offer",
          "latLng": { "lat": 51.43, "lng": 6.76 },
          "address": { "street": "Musterstraße", "houseNumber": "1", "zip": "47051", "city": "Duisburg", "country": "DE" },
          "customerContact": null,
          "primaryOfferVariantId": {{Json(primaryVariantId)}},
          "offerVariantIds": ["{{VariantId}}"],
          "variantIds": ["{{VariantId}}"],
          "existingSystems": { "solar": null, "heating": null, "batteryStorage": null, "evCharger": null },
          "offerNumber": "A-2026-001",
          "meterNumber": {{Json(meterNumber)}},
          "integrations": { "hubspotDealId": "123456" }
        }
        """;

    public static string Variant(bool bundleSelected = true) => $$"""
        {
          "id": "{{VariantId}}",
          "name": "Hauptvariante",
          "isPrimary": true,
          "totalPrice": { "net": 20000, "gross": 20000, "vat": 0 },
          "totalPriceOverride": null,
          "systems": {
            "solar": {
              "net": 15000, "gross": 15000, "vat": 0,
              "lineItems": [
                {{LineItem("comp-module", "ver-module", "module", "Modul 450", "Hersteller A", 12)}},
                {{LineItem("comp-module", "ver-module", "module", "Modul 450", "Hersteller A", 8)}},
                {{LineItem("comp-inverter", "ver-inverter", "inverter", "WR 8K", "Hersteller B", 1)}},
                {{LineItem("comp-optimizer", "ver-optimizer", "optimizer", "Optimierer", "Hersteller G", 20)}}
              ]
            },
            "batteryStorage": {
              "net": 5000, "gross": 5000, "vat": 0,
              "lineItems": [ {{LineItem("comp-battery", "ver-battery", "batteryStorage", "Speicher 2.56", "Hersteller C", 4)}} ]
            },
            "heating": { "net": 0, "gross": 0, "vat": 0, "lineItems": [] },
            "evCharger": { "net": 0, "gross": 0, "vat": 0, "lineItems": [] },
            "additional": { "net": 0, "gross": 0, "vat": 0, "lineItems": [] }
          },
          "optionalBundles": [
            {
              "id": "bundle-wallbox", "name": "Wallbox", "description": null, "selected": {{(bundleSelected ? "true" : "false")}},
              "net": 1000, "gross": 1000, "vat": 0,
              "lineItems": [ {{LineItem("comp-wallbox", "ver-wallbox", "evCharger", "Wallbox 11", "Hersteller D", 1)}} ]
            },
            {
              "id": "bundle-extra-battery", "name": "Zweiter Speicher", "description": null, "selected": false,
              "net": 3000, "gross": 3000, "vat": 0,
              "lineItems": [ {{LineItem("comp-battery-2", "ver-battery-2", "batteryStorage", "Speicher XL", "Hersteller C", 1)}} ]
            }
          ]
        }
        """;

    private static string LineItem(string componentId, string versionId, string type, string name, string brand, decimal quantity) => $$"""
        {
          "componentId": "{{componentId}}", "componentVersionId": "{{versionId}}", "componentType": "{{type}}",
          "name": "{{name}}", "description": null, "brand": "{{brand}}", "articleNumber": null, "gtin": null,
          "quantity": {{quantity}}, "visibleToCustomer": true,
          "unitSalesPrice": { "net": 1, "gross": 1, "vat": 0, "vatRate": 0 },
          "totalSalesPrice": { "net": 1, "gross": 1, "vat": 0 },
          "unitPurchasePrice": null, "totalPurchasePrice": null, "purchasePriceOverridden": false,
          "margin": { "total": 0, "rate": null }
        }
        """;

    public static string Component(string id, string versionId, string type, string name, string brand, string attributes) => $$"""
        {
          "id": "{{id}}", "versionId": "{{versionId}}", "name": "{{name}}", "description": null, "articleNumber": "ZEREZ-{{id}}", "brand": "{{brand}}",
          "salesPrice": 100, "vatRate": 0, "purchasePrice": null, "quantityUnit": "item", "imageUrl": null,
          "datasheetUrl": "https://files.example/{{id}}.pdf", "warrantyUrl": null, "instructionsUrl": null,
          "createdAt": "2026-01-01T00:00:00.000Z", "updatedAt": null, "archivedAt": null,
          "componentType": "{{type}}",
          "attributes": {{attributes}}
        }
        """;

    public static readonly IReadOnlyDictionary<string, string> Components = new Dictionary<string, string>
    {
        ["components/comp-module/versions/ver-module"] = Component("comp-module", "ver-module", "module", "Modul 450", "Hersteller A",
            """{ "moduleType": "SiMono", "wattPeak": 450, "bypassDiodeCount": 3, "width": 1134, "height": 1722, "depth": 30, "weight": 21.5 }"""),
        ["components/comp-inverter/versions/ver-inverter"] = Component("comp-inverter", "ver-inverter", "inverter", "WR 8K", "Hersteller B",
            """{ "nominalOutputPower": 8000, "outputVoltage": 400, "nominalInputPower": 12000, "efficiency": 98.2, "numberOfPhases": 3 }"""),
        ["components/comp-battery/versions/ver-battery"] = Component("comp-battery", "ver-battery", "batteryStorage", "Speicher 2.56", "Hersteller C",
            """{ "capacity": 2560, "maxChargingPower": 5000, "maxDischargingPower": 5000, "chargingEfficiency": null, "dischargingEfficiency": null, "numberOfPhases": 3 }"""),
        ["components/comp-wallbox/versions/ver-wallbox"] = Component("comp-wallbox", "ver-wallbox", "evCharger", "Wallbox 11", "Hersteller D",
            """{ "maxChargingPower": 11000, "cableLength": 5, "hasApp": true }"""),
        ["components/comp-optimizer/versions/ver-optimizer"] = Component("comp-optimizer", "ver-optimizer", "optimizer", "Optimierer", "Hersteller G", "{}"),
    };

    /// <summary>Vorlage „Beratung“ (Version 15), aus der die Netzanmeldungsdaten gelesen werden.</summary>
    public const string ChecklistTemplateId = "0b10b277-5aed-4193-9f74-a91155c959f1";

    public static string ChecklistPath(string projectId) => $"checklists/{projectId}/{ChecklistTemplateId}";

    /// <summary>
    /// Antwort von <c>GET /checklists/{projectId}/{templateId}</c> (Typen selection/freetext/files, <c>visible</c>), nur fiktive Werte.
    /// Zuordnung über die Titel (kein <c>[key: …]</c>). Zähler 2 ist nur ausgefüllt, wenn <paramref name="zaehler2Aktion"/> gesetzt ist,
    /// sonst ausgeblendet; <paramref name="zaehler2Nummer"/> <c>null</c> = Zählernummer leer.
    /// </summary>
    public static string Checklist(string? zaehler2Aktion = null, string? zaehler2Nummer = null) => $$"""
        {
          "data": {
            "blocks": [
              {
                "name": "Beratung", "visible": true,
                "segments": [
                  {
                    "name": "Dach", "visible": true,
                    "items": [
                      { "type": "selection", "title": "Dachneigung", "visible": true, "selectedOptionId": "o1",
                        "options": [ { "id": "o1", "title": "30°" }, { "id": "o2", "title": "45°" } ] },
                      { "type": "freetext", "title": "Bemerkung Dach", "visible": true, "text": "steil" }
                    ]
                  }
                ]
              },
              {
                "name": "Netzanmeldung", "visible": true,
                "segments": [
                  {
                    "name": "Netzanmeldung – Zähler und Messkonzept", "visible": true,
                    "items": [
                      { "type": "files", "title": "Fotos Zähleranlage", "visible": true, "slots": [
                        {{Slot("Foto Hauptstromzähler (Nummer lesbar)", "image", "https://files.example/hz.jpg")}},
                        {{Slot("Foto Zählerschrank (geöffnet, komplett)", "image", "https://files.example/zs.jpg")}},
                        {{Slot("Foto Hausanschlusskasten (HAK) mit Sicherungen", "image", "https://files.example/hak.jpg")}}
                      ] },
                      {{Selection("Bestandszähler 1 – Was versorgt er derzeit?", "Wohnung", "Wohnung", "Allgemeinstrom (Haus)")}},
                      {{Text("Bestandszähler 1 – Zählernummer", "1ESY0000000099")}},
                      {{Text("Bestandszähler 1 – Genaue Bezeichnung", null)}},
                      {{Selection("Bestandszähler 1 – Was passiert mit dem bisherigen Zähler?", "Wird gewechselt", "Bleibt bestehen", "Wird gewechselt", "Wird abgemeldet und ausgebaut", "Noch zu prüfen")}},
                      {{Selection("Gibt es einen zweiten Netzbetreiberzähler?", zaehler2Aktion is null ? "Nein" : "Ja", "Ja", "Nein")}},
                      {{Hide(zaehler2Aktion is null, Text("Bestandszähler 2 – Zählernummer", zaehler2Nummer))}},
                      {{Hide(zaehler2Aktion is null, Selection("Bestandszähler 2 – Was passiert mit dem bisherigen Zähler?", zaehler2Aktion, "Bleibt bestehen", "Wird gewechselt", "Wird abgemeldet und ausgebaut", "Noch zu prüfen"))}},
                      {{Selection("Ist eine Kaskadenschaltung geplant?", "Nein", "Ja", "Nein")}},
                      {{Selection("PV-Anlage: Neuerrichtung oder Erweiterung einer bestehenden PV-Anlage?", "Neuerrichtung", "Neuerrichtung", "Erweiterung einer bestehenden Anlage")}},
                      {{Selection("Geplantes Messkonzept", "Überschusseinspeisung (MK2)", "Volleinspeisung (MK1)", "Überschusseinspeisung (MK2)", "Kaskade mit Haushalt und Wärmepumpe bzw. steuerbarer Verbrauchseinrichtung (MK8)")}},
                      {{Text("Bemerkung Messkonzept", null)}},
                      { "type": "files", "title": "Unterlagen", "visible": true, "slots": [ {{Slot("Übersichtsschaltplan", "pdf", "https://files.example/schaltplan.pdf")}} ] }
                    ]
                  }
                ]
              }
            ]
          }
        }
        """;

    private static string Slot(string title, string type, string url) => $$"""
        { "title": "{{title}}", "attachments": [ { "attachmentType": "{{type}}", "url": "{{url}}" } ] }
        """;

    private static string Selection(string title, string? selected, params string[] options) => $$"""
        { "type": "selection", "title": "{{title}}", "visible": true,
          "selectedOptionId": {{Json(selected is null ? null : "o-" + selected)}},
          "options": [ {{string.Join(", ", options.Select(o => $$"""{ "id": "o-{{o}}", "title": "{{o}}" }"""))}} ] }
        """;

    private static string Text(string title, string? text) => $$"""
        { "type": "freetext", "title": "{{title}}", "visible": true, "text": {{Json(text)}} }
        """;

    private static string Hide(bool hidden, string item) => hidden ? item.Replace("\"visible\": true", "\"visible\": false") : item;

    private static string Json(string? value) => value is null ? "null" : $"\"{value}\"";
}
