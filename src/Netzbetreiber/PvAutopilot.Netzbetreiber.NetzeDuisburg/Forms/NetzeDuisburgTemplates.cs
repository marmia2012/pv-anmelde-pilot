namespace PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms;

/// <summary>Ausfüllbare Formulare von Netze Duisburg.</summary>
public enum NetzeDuisburgForm
{
    /// <summary>E.1 Antragstellung.</summary>
    E1,

    /// <summary>E.2 Datenblatt für Erzeugungsanlagen.</summary>
    E2,

    /// <summary>E.3 Datenblatt für Speicher.</summary>
    E3,

    /// <summary>E.8 Inbetriebsetzungsprotokoll.</summary>
    E8,

    /// <summary>Antrag auf Zählermontage – Netznutzung Strom.</summary>
    Zaehlerantrag,

    /// <summary>
    /// Mantelbogen „steuerbare Verbrauchseinrichtungen“ (Stand 01/2024): nötig, wenn die Wallbox-Leistung über
    /// <see cref="NetzeDuisburgOptions.MantelbogenWallboxKw"/> liegt (§ 14a EnWG).
    /// </summary>
    Mantelbogen,
}

/// <summary>
/// Vorlagen als eingebettete Ressourcen (<c>Forms/Templates/</c>). Messkonzept-Auswahlblatt, E.6 und E.7
/// werden nicht ausgefüllt (Auswahl steht in E.2 „Bemerkungen“ bzw. Herstellerdokumente) und sind deshalb nicht eingebettet.
/// </summary>
internal static class NetzeDuisburgTemplates
{
    private const string Prefix = "NetzeDuisburg.Templates.";

    public static string FileName(NetzeDuisburgForm form) => form switch
    {
        NetzeDuisburgForm.E1 => "E1_Antragstellung.pdf",
        NetzeDuisburgForm.E2 => "E2_Datenblatt_Erzeugungsanlage.pdf",
        NetzeDuisburgForm.E3 => "E3_Datenblatt_Speicher.pdf",
        NetzeDuisburgForm.E8 => "E8_Inbetriebsetzungsprotokoll.pdf",
        NetzeDuisburgForm.Zaehlerantrag => "Zaehlerantrag.pdf",
        NetzeDuisburgForm.Mantelbogen => "Mantelbogen_steuerbare_Verbrauchseinrichtung.pdf",
        _ => throw new ArgumentOutOfRangeException(nameof(form), form, null),
    };

    /// <summary>
    /// Formular eines erzeugten Dokuments anhand seines Dateinamens (<see cref="FileName"/> bzw. <c>Zaehlerantrag_{n}.pdf</c>,
    /// siehe <see cref="NetzeDuisburgFormGenerator"/>); <c>null</c> = kein Netze-Duisburg-Formular. Die Namen enthalten keine
    /// personenbezogenen Daten.
    /// </summary>
    public static NetzeDuisburgForm? FormOf(string fileName)
    {
        foreach (var form in Enum.GetValues<NetzeDuisburgForm>())
        {
            if (string.Equals(fileName, FileName(form), StringComparison.OrdinalIgnoreCase))
                return form;
        }
        return fileName.StartsWith("Zaehlerantrag_", StringComparison.OrdinalIgnoreCase) ? NetzeDuisburgForm.Zaehlerantrag : null;
    }

    public static Stream Open(NetzeDuisburgForm form)
    {
        var name = Prefix + FileName(form);
        return typeof(NetzeDuisburgTemplates).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Vorlage {name} ist nicht eingebettet.");
    }
}
