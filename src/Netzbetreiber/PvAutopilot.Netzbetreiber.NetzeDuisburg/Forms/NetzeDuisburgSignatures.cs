namespace PvAutopilot.Netzbetreiber.NetzeDuisburg.Forms;

/// <summary>Rechteck auf einer Seite in PDF-Punkten (Ursprung unten links); <see cref="Page"/> ist 0-basiert.</summary>
internal readonly record struct SignatureSlot(int Page, double X, double Y, double Width, double Height);

/// <summary>
/// Wo das Unterschriftsbild des <b>Errichters</b> bzw. Installateurs/Fachplaners eingebettet wird (Entscheidung Martin, 09.12.2026).
/// Felder, in denen nur der Anlagenbetreiber/Anschlussnutzer unterschreibt, bleiben leer (E.8, Zählerantrag). Im Mantelbogen und
/// in E.1 unterschreibt der Errichter als Bevollmächtigter des Anschlussnehmers (Entscheidung Martin, 10.12.2026). E.2 und der
/// Messkonzept-Auswahlbogen haben keine Unterschrift. Die Rechtecke zentral hier; sie sind aus den Feldrechtecken bzw. den Linien
/// der Vorlagen abgeleitet (Stand der Vorlagen siehe <see cref="NetzeDuisburgFormFields"/>) und bei einer neuen Vorlagenversion zu prüfen.
/// </summary>
internal static class NetzeDuisburgSignatures
{
    public static IReadOnlyList<SignatureSlot> For(NetzeDuisburgForm form) => form switch
    {
        // Feld „E.1: Unterschrift des Anschlussnehmers“ (315,120)–(550,142), Linie bei y = 120. Der Errichter unterschreibt als
        // Bevollmächtigter (Entscheidung Martin, 10.12.2026); links daneben „Datum, Ort“.
        NetzeDuisburgForm.E1 => [new(0, 317, 121, 231, 21)],

        // Feld „E.3: Unterschrift Errichter“ (236,109)–(548,126), nach oben bis unter den Bestätigungstext erweitert.
        NetzeDuisburgForm.E3 => [new(0, 238, 110, 306, 22)],

        // Feld „E.8: Unterschrift Analgenerrichter“ (343,104)–(521,126); links daneben der Anlagenbetreiber (bleibt leer).
        NetzeDuisburgForm.E8 => [new(0, 345, 105, 174, 21)],

        // Zählerantrag: linke Spalte = Installateur („Unterschrift“ über der Beschriftung bei y = 57, Linie bei y = 62);
        // rechts der Anschlussnutzer (bleibt leer). Die Vorlage hat dort kein Formularfeld.
        NetzeDuisburgForm.Zaehlerantrag => [new(0, 36, 64, 114, 17)],

        // Mantelbogen, Seite 2: Feld „Unterschrift Anschlussnutzer/Beauftragter/Bevollmächtigter“. Der Errichter unterschreibt als
        // Bevollmächtigter (Entscheidung Martin, 10.12.2026). Zeile zwischen den Linien bei y = 554 und y = 608, rechts neben „Ort, Datum“.
        NetzeDuisburgForm.Mantelbogen => [new(1, 204, 572, 330, 30)],

        _ => [],
    };
}
