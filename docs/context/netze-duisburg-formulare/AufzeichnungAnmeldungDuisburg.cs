// Referenz: playwright codegen-Aufzeichnung (08.12.2026) der Netzanmeldung im PV-Anmeldeportal Netze Duisburg.
// Wird nicht kompiliert. Zugangsdaten und Testdaten durch Platzhalter <...> ersetzt.
// Umsetzung: src/Netzbetreiber/PvAutopilot.Netzbetreiber.NetzeDuisburg/Channels/Portal/

using Microsoft.Playwright;
using System;
using System.Threading.Tasks;

using var playwright = await Playwright.CreateAsync();
await using var browser = await playwright.Chromium.LaunchAsync(new()
{
    Headless = false,
});
var context = await browser.NewContextAsync(new()
{
    Locale = "de-DE",
    ViewportSize = new()
    {
        Height = 900,
        Width = 1280,
    },
});

var page = await context.NewPageAsync();
await page.GotoAsync("https://portal.netze-duisburg.de/sap/bc/ui5_ui5/sap/zumcui5_cg_m/index.html#/Logon");
await page.Locator("[id=\"__xmlview0--userName-inner\"]").ClickAsync();
await page.Locator("[id=\"__xmlview0--userName-inner\"]").FillAsync("<PORTAL_USER>");
await page.Locator("[id=\"__xmlview0--userName-inner\"]").PressAsync("Tab");
await page.Locator("[id=\"__xmlview0--PasswordInput-inner\"]").FillAsync("<PORTAL_PASSWORD>");
await page.GetByRole(AriaRole.Button, new() { Name = "Anmeldung" }).ClickAsync();
await page.GetByText("Anmeldung PV-Anlagen bis 25 kW", new() { Exact = true }).ClickAsync();
await page.GetByRole(AriaRole.Button, new() { Name = "Weiter" }).ClickAsync();
await page.GetByRole(AriaRole.Radio, new() { Name = "Adresse manuell eingeben" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "Zählernummer" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "Zählernummer" }).FillAsync("<ZAEHLERNUMMER>");
await page.GetByRole(AriaRole.Textbox, new() { Name = "PLZ / Ort" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "PLZ / Ort" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "PLZ / Ort" }).FillAsync("<PLZ>");
await page.GetByRole(AriaRole.Textbox, new() { Name = "PLZ / Ort" }).PressAsync("Tab");
await page.Locator("[id=\"__xmlview2--streetInput-inner\"]").FillAsync("<STRASSE>");
await page.Locator("[id=\"__xmlview2--streetInput-inner\"]").PressAsync("Tab");
await page.Locator("[id=\"__input2-inner\"]").FillAsync("<HAUSNUMMER>");
await page.GetByRole(AriaRole.Combobox, new() { Name = "Einspeisung" }).ClickAsync();
await page.GetByRole(AriaRole.Combobox, new() { Name = "Einspeisung" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "Erzeugungsleistung in kW" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "Erzeugungsleistung in kW" }).FillAsync("11");
await page.Locator("#idStepPhotovoltaicGeneral--MeasuringConcept-labelText").ClickAsync();
await page.GetByRole(AriaRole.Combobox, new() { Name = "Messkonzept" }).ClickAsync();
await page.GetByRole(AriaRole.Button, new() { Name = "Weiter" }).ClickAsync();
await page.GetByRole(AriaRole.Table, new() { Name = "Anschlussnehmer (Eigentümer)" }).GetByTitle("Bearbeiten").ClickAsync();
await page.GetByRole(AriaRole.Combobox, new() { Name = "Anrede (Titel)" }).ClickAsync();
await page.GetByRole(AriaRole.Option, new() { Name = "Herr" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "Vorname" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "Vorname" }).FillAsync("<VORNAME>");
await page.GetByRole(AriaRole.Textbox, new() { Name = "Vorname" }).PressAsync("Tab");
await page.GetByRole(AriaRole.Textbox, new() { Name = "Nachname" }).FillAsync("<NACHNAME>");
await page.GetByRole(AriaRole.Textbox, new() { Name = "Nachname" }).PressAsync("Tab");
await page.GetByRole(AriaRole.Textbox, new() { Name = "Ergänzung" }).PressAsync("Tab");
await page.GetByRole(AriaRole.Textbox, new() { Name = "Telefonnummer" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "Telefonnummer" }).FillAsync("<TELEFON>");
await page.GetByRole(AriaRole.Textbox, new() { Name = "E-Mail" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "E-Mail" }).FillAsync("<EMAIL>");
await page.GetByRole(AriaRole.Textbox, new() { Name = "PLZ / Ort" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "PLZ / Ort" }).FillAsync("<PLZ>");
await page.GetByRole(AriaRole.Textbox, new() { Name = "PLZ / Ort" }).PressAsync("Tab");
await page.Locator("[id=\"__xmlview4--streetInput-inner\"]").ClickAsync();
await page.Locator("[id=\"__xmlview4--streetInput-inner\"]").FillAsync("<STRASSE>");
await page.Locator("[id=\"__xmlview4--streetInput-inner\"]").PressAsync("Tab");
await page.Locator("[id=\"__input10-inner\"]").FillAsync("<HAUSNUMMER>");
await page.GetByRole(AriaRole.Button, new() { Name = "Übernehmen" }).ClickAsync();
await page.GetByRole(AriaRole.Table, new() { Name = "Anlagenbetreiber" }).GetByTitle("Bearbeiten").ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "Vorname" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "Vorname" }).FillAsync("<VORNAME>");
await page.GetByRole(AriaRole.Combobox, new() { Name = "Anrede (Titel)" }).ClickAsync();
await page.GetByRole(AriaRole.Combobox, new() { Name = "Anrede (Titel)" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "Nachname" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "Nachname" }).FillAsync("<NACHNAME>");
await page.GetByRole(AriaRole.Textbox, new() { Name = "Telefonnummer" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "Telefonnummer" }).FillAsync("<TELEFON>");
await page.Locator("[id=\"__container17--Grid\"] > div:nth-child(6)").ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "E-Mail" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "E-Mail" }).FillAsync("<EMAIL>");
await page.GetByRole(AriaRole.Textbox, new() { Name = "PLZ / Ort" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "PLZ / Ort" }).FillAsync("<PLZ>");
await page.GetByRole(AriaRole.Textbox, new() { Name = "PLZ / Ort" }).PressAsync("Tab");
await page.Locator("[id=\"__xmlview6--selectCity-hiddenSelect\"]").PressAsync("Tab");
await page.Locator("[id=\"__xmlview6--streetInput-inner\"]").FillAsync("<STRASSE>");
await page.Locator("[id=\"__xmlview6--streetInput-inner\"]").PressAsync("Tab");
await page.Locator("[id=\"__input18-inner\"]").FillAsync("<HAUSNUMMER>");
await page.GetByRole(AriaRole.Button, new() { Name = "Übernehmen" }).ClickAsync();
await page.GetByRole(AriaRole.Table, new() { Name = "Anlagenerrichter" }).GetByTitle("Bearbeiten").ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "Firma" }).FillAsync("reinsolar GmbH");
await page.GetByRole(AriaRole.Combobox, new() { Name = "Rechtsform" }).ClickAsync();
await page.GetByRole(AriaRole.Option, new() { Name = "GmbH", Exact = true }).ClickAsync();
await page.GetByRole(AriaRole.Combobox, new() { Name = "Anrede (Titel)" }).ClickAsync();
await page.GetByRole(AriaRole.Combobox, new() { Name = "Anrede (Titel)" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "Vorname" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "Vorname" }).FillAsync("<ANSPRECHPARTNER_VORNAME>");
await page.GetByRole(AriaRole.Textbox, new() { Name = "Vorname" }).PressAsync("Tab");
await page.GetByRole(AriaRole.Textbox, new() { Name = "Nachname" }).FillAsync("<ANSPRECHPARTNER_NACHNAME>");
await page.GetByRole(AriaRole.Textbox, new() { Name = "Telefonnummer" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "Telefonnummer" }).FillAsync("<TELEFON>");
await page.GetByRole(AriaRole.Textbox, new() { Name = "E-Mail" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "E-Mail" }).FillAsync("<EMAIL>");
await page.Locator("[id=\"__data162\"]").ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "PLZ / Ort" }).ClickAsync();
await page.GetByRole(AriaRole.Textbox, new() { Name = "PLZ / Ort" }).FillAsync("<PLZ>");
await page.Locator("[id=\"__input26-inner\"]").ClickAsync();
await page.Locator("[id=\"__xmlview8--streetInput-inner\"]").ClickAsync();
await page.Locator("[id=\"__xmlview8--streetInput-inner\"]").FillAsync("<STRASSE>");
await page.Locator("[id=\"__xmlview8--streetInput-inner\"]").PressAsync("ArrowRight");
await page.Locator("[id=\"__xmlview8--streetInput-inner\"]").PressAsync("Tab");
await page.Locator("[id=\"__input26-inner\"]").FillAsync("<HAUSNUMMER>");
await page.GetByRole(AriaRole.Button, new() { Name = "Übernehmen" }).ClickAsync();
await page.GetByRole(AriaRole.Button, new() { Name = "Weiter" }).ClickAsync();
await page.Locator("[id=\"__uploader0-__table1-0-fu\"]").SetInputFilesAsync(new[] { "<ZEILE0>.pdf" });
await page.Locator("[id=\"__uploader0-__table1-1-fu\"]").SetInputFilesAsync(new[] { "E.1_Antragstellung_4105__002_.pdf" });
await page.Locator("[id=\"__uploader0-__table1-2-fu\"]").SetInputFilesAsync(new[] { "E.2_Datenblatt_für_Erzeugungsanlagen_4105.pdf" });
await page.Locator("[id=\"__uploader0-__table1-4-fu\"]").SetInputFilesAsync(new[] { "2026_Netze_Duisburg_Messkonzepte_nicht_barrierefrei.pdf" });
await page.GetByRole(AriaRole.Button, new() { Name = "Weiter" }).ClickAsync();
await page.GetByRole(AriaRole.Row, new() { Name = "Antrag auf Zählermontage" }).ClickAsync();
await page.GetByRole(AriaRole.Button, new() { Name = "Speichern & beenden" }).ClickAsync();
